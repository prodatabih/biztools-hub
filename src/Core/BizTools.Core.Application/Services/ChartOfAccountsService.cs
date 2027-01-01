using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Application.Services;

/// <summary>
/// Centralni servis za analitički kontni plan firme (dvoslojni model: Sloj 1 zakonski okvir + Sloj 2 analitika firme).
/// </summary>
public sealed class ChartOfAccountsService(
    ICoreDbContext db,
    TenantScopeService scopeService,
    IAuditWriter audit,
    IEventBus eventBus) : IChartOfAccountsService
{
    public async Task<IReadOnlyList<CompanyAccountDto>> ListAsync(
        Guid tenantId,
        AccountFilter? filter = null,
        CancellationToken ct = default)
    {
        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var query = db.CompanyAccounts
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId);

        if (filter is null || !filter.IncludeInactive)
            query = query.Where(a => a.IsActive);

        if (filter?.ClassDigit.HasValue == true)
            query = query.Where(a => a.ClassDigit == filter.ClassDigit.Value);

        if (!string.IsNullOrWhiteSpace(filter?.CodePrefix))
        {
            var prefix = filter.CodePrefix.Trim();
            query = query.Where(a => a.Code.StartsWith(prefix));
        }

        if (filter?.IsSynthetic.HasValue == true)
            query = query.Where(a => a.IsSynthetic == filter.IsSynthetic.Value);

        if (!string.IsNullOrWhiteSpace(filter?.Search))
        {
            var term = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(a => a.Code.ToLower().Contains(term) || a.Name.ToLower().Contains(term));
        }

        return await query
            .OrderBy(a => a.Code)
            .Select(a => MapDto(a))
            .ToListAsync(ct);
    }

    public async Task<CompanyAccountDto> CreateAsync(Guid tenantId, SaveCompanyAccountRequest request, CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);
        var code = ValidateAccountCode(request.Code);

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 250)
            throw DomainException.Validation("account.invalid_name", "Naziv konta je obavezan (maksimalno 250 znakova).");

        if (await db.CompanyAccounts.AnyAsync(a => a.TenantId == tenantId && a.Code == code, ct))
            throw DomainException.Conflict("account.code_exists", $"Konto '{code}' već postoji u kontnom planu firme.");

        var (classDigit, groupCode, parentCode, inferredSide, inferredCategory) = InferFromCode(code);

        var entity = new CompanyAccount
        {
            TenantId = tenantId,
            Code = code,
            Name = request.Name.Trim(),
            ClassDigit = classDigit,
            GroupCode = groupCode,
            ParentCode = parentCode,
            NaturalSide = request.NaturalSide ?? inferredSide,
            Category = request.Category ?? inferredCategory,
            IsSynthetic = request.IsSynthetic || code.Length <= 3,
            IsFromTemplate = false,
            IsActive = request.IsActive,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.CompanyAccounts.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "account.created",
            "CompanyAccount",
            entity.Id.ToString(),
            $"Dodano konto '{entity.Code} — {entity.Name}'.",
            tenantId: tenantId,
            ct: ct);

        return MapDto(entity);
    }

    public async Task<CompanyAccountDto> UpdateAsync(
        Guid tenantId,
        Guid accountId,
        SaveCompanyAccountRequest request,
        CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);
        var code = ValidateAccountCode(request.Code);

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 250)
            throw DomainException.Validation("account.invalid_name", "Naziv konta je obavezan (maksimalno 250 znakova).");

        var entity = await db.CompanyAccounts
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == accountId, ct)
            ?? throw DomainException.NotFound("account.not_found", "Konto nije pronađeno.");

        if (!string.Equals(entity.Code, code, StringComparison.Ordinal) &&
            await db.CompanyAccounts.AnyAsync(a => a.TenantId == tenantId && a.Code == code && a.Id != accountId, ct))
        {
            throw DomainException.Conflict("account.code_exists", $"Konto '{code}' već postoji u kontnom planu firme.");
        }

        var (classDigit, groupCode, parentCode, inferredSide, inferredCategory) = InferFromCode(code);

        var oldName = entity.Name;
        entity.Code = code;
        entity.Name = request.Name.Trim();
        entity.ClassDigit = classDigit;
        entity.GroupCode = groupCode;
        entity.ParentCode = parentCode;
        entity.NaturalSide = request.NaturalSide ?? inferredSide;
        entity.Category = request.Category ?? inferredCategory;
        entity.IsSynthetic = request.IsSynthetic;
        entity.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);

        if (!string.Equals(oldName, entity.Name, StringComparison.Ordinal))
        {
            await eventBus.PublishAsync(
                new CompanyAccountNameUpdatedEvent(tenantId, entity.Code, entity.Name, DateTimeOffset.UtcNow), ct);
        }

        await audit.WriteAsync(
            "core",
            "account.updated",
            "CompanyAccount",
            entity.Id.ToString(),
            $"Ažurirano konto '{entity.Code} — {entity.Name}'.",
            tenantId: tenantId,
            ct: ct);

        return MapDto(entity);
    }

    public async Task DeactivateAsync(Guid tenantId, Guid accountId, CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);

        var entity = await db.CompanyAccounts
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == accountId, ct)
            ?? throw DomainException.NotFound("account.not_found", "Konto nije pronađeno.");

        entity.IsActive = false;
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "account.deactivated",
            "CompanyAccount",
            entity.Id.ToString(),
            $"Deaktivirano konto '{entity.Code} — {entity.Name}'.",
            tenantId: tenantId,
            ct: ct);
    }

    public async Task<int> EnsureAccountsExistAsync(
        Guid tenantId,
        IEnumerable<RegisterImportedAccountItem> accounts,
        CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);

        var incoming = accounts
            .Where(a => !string.IsNullOrWhiteSpace(a.Code))
            .GroupBy(a => a.Code.Trim(), StringComparer.Ordinal)
            .Select(g =>
                g.FirstOrDefault(x => !IsPlaceholderAccountName(x.Code, x.Name)) ?? g.First())
            .ToList();

        if (incoming.Count == 0)
            return 0;

        var incomingCodes = incoming.Select(a => a.Code.Trim()).ToList();
        var existingByCode = await db.CompanyAccounts
            .Where(a => a.TenantId == tenantId && incomingCodes.Contains(a.Code))
            .ToDictionaryAsync(a => a.Code, StringComparer.Ordinal, ct);

        var added = 0;
        var updatedNames = new List<(string Code, string Name)>();
        foreach (var item in incoming)
        {
            var code = item.Code.Trim();
            if (code.Length > 20 || !char.IsDigit(code[0]))
                continue;

            var cleanName = string.IsNullOrWhiteSpace(item.Name)
                ? $"Konto {code}"
                : (item.Name.Trim().Length > 200 ? item.Name.Trim()[..200] : item.Name.Trim());

            if (existingByCode.TryGetValue(code, out var existing))
            {
                if (IsPlaceholderAccountName(code, existing.Name) && !IsPlaceholderAccountName(code, cleanName))
                {
                    existing.Name = cleanName;
                    updatedNames.Add((code, cleanName));
                }
                continue;
            }

            var (classDigit, groupCode, parentCode, inferredSide, inferredCategory) = InferFromCode(code);
            var created = new CompanyAccount
            {
                TenantId = tenantId,
                Code = code,
                Name = cleanName,
                ClassDigit = classDigit,
                GroupCode = groupCode,
                ParentCode = parentCode,
                NaturalSide = item.NaturalSide ?? inferredSide,
                Category = item.Category ?? inferredCategory,
                IsSynthetic = code.Length <= 3,
                IsFromTemplate = false,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.CompanyAccounts.Add(created);
            existingByCode[code] = created;
            added++;
        }

        if (added > 0 || updatedNames.Count > 0)
            await db.SaveChangesAsync(ct);

        var now = DateTimeOffset.UtcNow;
        foreach (var (code, newName) in updatedNames)
        {
            await eventBus.PublishAsync(new CompanyAccountNameUpdatedEvent(tenantId, code, newName, now), ct);
        }

        return added;
    }

    private static bool IsPlaceholderAccountName(string code, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        var n = name.Trim();
        var c = code.Trim();
        return n.Equals(c, StringComparison.OrdinalIgnoreCase)
               || n.Equals($"Konto {c}", StringComparison.OrdinalIgnoreCase);
    }

    private static string ValidateAccountCode(string rawCode)
    {
        var code = rawCode?.Trim() ?? string.Empty;
        if (code.Length is < 2 or > 20 || !code.All(char.IsDigit))
            throw DomainException.Validation("account.invalid_code", "Broj konta mora sadržavati između 2 i 20 cifara.");

        return code;
    }

    public static (int ClassDigit, string GroupCode, string? ParentCode, AccountNaturalSide Side, AccountCategory Category) InferFromCode(string code)
    {
        var classDigit = code[0] - '0';
        var groupCode = code.Length >= 2 ? code[..2] : code;
        string? parentCode = code.Length > 3 ? code[..3] : (code.Length > 2 ? code[..2] : null);

        var (side, category) = classDigit switch
        {
            0 => (AccountNaturalSide.Debit, AccountCategory.Asset),
            1 => (AccountNaturalSide.Debit, AccountCategory.Asset),
            2 => (AccountNaturalSide.Debit, AccountCategory.Asset),
            3 => (AccountNaturalSide.Credit, AccountCategory.Equity),
            4 => (AccountNaturalSide.Credit, AccountCategory.Liability),
            5 => (AccountNaturalSide.Debit, AccountCategory.Expense),
            6 => (AccountNaturalSide.Credit, AccountCategory.Revenue),
            7 => (AccountNaturalSide.Credit, AccountCategory.Equity),
            8 => (AccountNaturalSide.Debit, AccountCategory.OffBalance),
            _ => (AccountNaturalSide.Debit, AccountCategory.OffBalance)
        };

        return (classDigit, groupCode, parentCode, side, category);
    }

    private static CompanyAccountDto MapDto(CompanyAccount a) => new(
        a.Id, a.TenantId, a.Code, a.Name, a.ClassDigit, a.GroupCode,
        a.ParentCode, a.NaturalSide, a.Category, a.IsSynthetic, a.IsFromTemplate, a.IsActive);
}
