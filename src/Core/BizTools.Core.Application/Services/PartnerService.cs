using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Partners;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Application.Services;

/// <summary>
/// Centralni servis za poslovne partnere firme (core.partners) i automatsko uparivanje pri uvozu iz ERP-a.
/// </summary>
public sealed class PartnerService(
    ICoreDbContext db,
    TenantScopeService scopeService,
    IAuditWriter audit) : IPartnerService, IPartnerResolver
{
    public async Task<IReadOnlyList<PartnerSummaryDto>> ListAsync(
        Guid tenantId,
        PartnerFilter? filter = null,
        CancellationToken ct = default)
    {
        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var query = db.Partners
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId);

        if (filter is null || !filter.IncludeInactive)
            query = query.Where(p => p.IsActive);

        if (filter?.IsCustomer == true) query = query.Where(p => p.IsCustomer);
        if (filter?.IsSupplier == true) query = query.Where(p => p.IsSupplier);
        if (filter?.IsBank == true) query = query.Where(p => p.IsBank);
        if (filter?.IsInstitution == true) query = query.Where(p => p.IsInstitution);

        if (!string.IsNullOrWhiteSpace(filter?.Search))
        {
            var term = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(p =>
                p.Name.ToLower().Contains(term) ||
                p.Code.ToLower().Contains(term) ||
                (p.TaxIdJib != null && p.TaxIdJib.ToLower().Contains(term)) ||
                (p.City != null && p.City.ToLower().Contains(term)) ||
                (p.ExternalErpCode != null && p.ExternalErpCode.ToLower().Contains(term)));
        }

        return await query
            .OrderBy(p => p.Name)
            .Select(p => MapSummary(p))
            .ToListAsync(ct);
    }

    public async Task<PartnerDetailDto> GetByIdAsync(Guid tenantId, Guid partnerId, CancellationToken ct = default)
    {
        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var partner = await db.Partners
            .AsNoTracking()
            .Include(p => p.BankAccounts)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == partnerId, ct)
            ?? throw DomainException.NotFound("partner.not_found", "Poslovni partner nije pronađen.");

        return MapDetail(partner);
    }

    public async Task<PartnerSummaryDto?> FindByJibAsync(Guid tenantId, string taxIdJib, CancellationToken ct = default)
    {
        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var jib = NormalizeOptional(taxIdJib);
        if (jib is null) return null;

        var partner = await db.Partners
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.TaxIdJib == jib, ct);

        return partner is null ? null : MapSummary(partner);
    }

    public async Task<PartnerDetailDto> CreateAsync(Guid tenantId, SavePartnerRequest request, CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);
        ValidatePartnerRequest(request);

        var code = request.Code.Trim().ToUpperInvariant();
        var jib = NormalizeOptional(request.TaxIdJib);

        if (await db.Partners.AnyAsync(p => p.TenantId == tenantId && p.Code == code, ct))
            throw DomainException.Conflict("partner.code_exists", $"Šifra partnera '{code}' već postoji u ovoj firmi — izaberite drugu.");

        if (jib is not null && await db.Partners.AnyAsync(p => p.TenantId == tenantId && p.TaxIdJib == jib, ct))
            throw DomainException.Conflict("partner.jib_exists", $"Partner sa JIB-om '{jib}' već postoji u ovoj firmi — otvorite postojećeg partnera i dopunite njegove uloge.");

        var entity = new Partner
        {
            TenantId = tenantId,
            Code = code,
            Name = request.Name.Trim(),
            TaxIdJib = jib,
            VatNumber = NormalizeOptional(request.VatNumber),
            IsCustomer = request.IsCustomer,
            IsSupplier = request.IsSupplier,
            IsBank = request.IsBank,
            IsInstitution = request.IsInstitution,
            Address = NormalizeOptional(request.Address),
            City = NormalizeOptional(request.City),
            Country = NormalizeOptional(request.Country) ?? "BiH",
            Email = NormalizeOptional(request.Email),
            Phone = NormalizeOptional(request.Phone),
            DefaultPaymentTermsDays = request.DefaultPaymentTermsDays,
            ExternalErpCode = NormalizeOptional(request.ExternalErpCode),
            InternalNotes = NormalizeOptional(request.InternalNotes),
            IsActive = request.IsActive,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Partners.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "partner.created",
            "Partner",
            entity.Id.ToString(),
            $"Kreiran poslovni partner '{entity.Name}' ({entity.Code}).",
            tenantId: tenantId,
            ct: ct);

        return MapDetail(entity);
    }

    public async Task<PartnerDetailDto> UpdateAsync(
        Guid tenantId,
        Guid partnerId,
        SavePartnerRequest request,
        CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);
        ValidatePartnerRequest(request);

        var entity = await db.Partners
            .Include(p => p.BankAccounts)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == partnerId, ct)
            ?? throw DomainException.NotFound("partner.not_found", "Poslovni partner nije pronađen.");

        var code = request.Code.Trim().ToUpperInvariant();
        var jib = NormalizeOptional(request.TaxIdJib);

        if (!string.Equals(entity.Code, code, StringComparison.OrdinalIgnoreCase) &&
            await db.Partners.AnyAsync(p => p.TenantId == tenantId && p.Code == code && p.Id != partnerId, ct))
        {
            throw DomainException.Conflict("partner.code_exists", $"Šifra partnera '{code}' već postoji u ovoj firmi — izaberite drugu.");
        }

        if (jib is not null &&
            !string.Equals(entity.TaxIdJib, jib, StringComparison.OrdinalIgnoreCase) &&
            await db.Partners.AnyAsync(p => p.TenantId == tenantId && p.TaxIdJib == jib && p.Id != partnerId, ct))
        {
            throw DomainException.Conflict("partner.jib_exists", $"Partner sa JIB-om '{jib}' već postoji u ovoj firmi.");
        }

        entity.Code = code;
        entity.Name = request.Name.Trim();
        entity.TaxIdJib = jib;
        entity.VatNumber = NormalizeOptional(request.VatNumber);
        entity.IsCustomer = request.IsCustomer;
        entity.IsSupplier = request.IsSupplier;
        entity.IsBank = request.IsBank;
        entity.IsInstitution = request.IsInstitution;
        entity.Address = NormalizeOptional(request.Address);
        entity.City = NormalizeOptional(request.City);
        entity.Country = NormalizeOptional(request.Country) ?? "BiH";
        entity.Email = NormalizeOptional(request.Email);
        entity.Phone = NormalizeOptional(request.Phone);
        entity.DefaultPaymentTermsDays = request.DefaultPaymentTermsDays;
        entity.ExternalErpCode = NormalizeOptional(request.ExternalErpCode);
        entity.InternalNotes = NormalizeOptional(request.InternalNotes);
        entity.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "partner.updated",
            "Partner",
            entity.Id.ToString(),
            $"Ažuriran poslovni partner '{entity.Name}' ({entity.Code}).",
            tenantId: tenantId,
            ct: ct);

        return MapDetail(entity);
    }

    public async Task DeactivateAsync(Guid tenantId, Guid partnerId, CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);

        var entity = await db.Partners
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == partnerId, ct)
            ?? throw DomainException.NotFound("partner.not_found", "Poslovni partner nije pronađen.");

        entity.IsActive = false;
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "partner.deactivated",
            "Partner",
            entity.Id.ToString(),
            $"Deaktiviran poslovni partner '{entity.Name}' ({entity.Code}).",
            tenantId: tenantId,
            ct: ct);
    }

    public async Task<PartnerBankAccountDto> AddBankAccountAsync(
        Guid tenantId,
        Guid partnerId,
        SavePartnerBankAccountRequest request,
        CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);

        if (string.IsNullOrWhiteSpace(request.BankName))
            throw DomainException.Validation("partner.bank_name_required", "Naziv banke je obavezan.");

        if (string.IsNullOrWhiteSpace(request.AccountNumber))
            throw DomainException.Validation("partner.account_number_required", "Broj žiro računa je obavezan.");

        var partner = await db.Partners
            .Include(p => p.BankAccounts)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == partnerId, ct)
            ?? throw DomainException.NotFound("partner.not_found", "Poslovni partner nije pronađen.");

        if (request.IsPrimary)
        {
            foreach (var existing in partner.BankAccounts)
                existing.IsPrimary = false;
        }

        var bankAccount = new PartnerBankAccount
        {
            TenantId = tenantId,
            PartnerId = partnerId,
            BankName = request.BankName.Trim(),
            AccountNumber = request.AccountNumber.Trim(),
            Iban = NormalizeOptional(request.Iban),
            Swift = NormalizeOptional(request.Swift),
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant(),
            IsPrimary = request.IsPrimary || partner.BankAccounts.Count == 0,
            IsActive = true
        };

        db.PartnerBankAccounts.Add(bankAccount);
        await db.SaveChangesAsync(ct);

        return MapBankAccount(bankAccount);
    }

    public async Task RemoveBankAccountAsync(Guid tenantId, Guid partnerId, Guid bankAccountId, CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);

        var bankAccount = await db.PartnerBankAccounts
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.PartnerId == partnerId && b.Id == bankAccountId, ct)
            ?? throw DomainException.NotFound("partner.bank_account_not_found", "Bankovni račun partnera nije pronađen.");

        db.PartnerBankAccounts.Remove(bankAccount);
        await db.SaveChangesAsync(ct);
    }

    public async Task<PartnerSummaryDto?> ResolveAsync(Guid tenantId, ResolvePartnerRequest request, CancellationToken ct = default)
    {
        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var jib = TruncateOptional(request.TaxIdJib, 20);
        var erpCode = TruncateOptional(request.ExternalErpCode, 64);
        var name = TruncateOptional(request.Name, 200);

        if (jib is null && erpCode is null && name is null)
            return null;

        Partner? found = null;

        // 1. Prioritet: JIB
        if (jib is not null)
            found = await db.Partners.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.TaxIdJib == jib, ct);

        // 2. Prioritet: ExternalErpCode ili šifra partnera
        if (found is null && erpCode is not null)
            found = await db.Partners.FirstOrDefaultAsync(p => p.TenantId == tenantId && (p.ExternalErpCode == erpCode || p.Code == erpCode), ct);

        // 3. Prioritet: tačan naziv (case-insensitive)
        if (found is null && name is not null)
        {
            var lowered = name.ToLowerInvariant();
            found = await db.Partners.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Name.ToLower() == lowered, ct);
        }

        if (found is not null)
        {
            // Ako je partner ranije kreiran samo na osnovu šifre (npr. "Partner 1042"), a sada imamo pravi naziv ili ERP šifru, dopuni zapis
            if (request.CreateIfMissing)
            {
                var changed = false;
                if (name is not null && found.Name.StartsWith("Partner ", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Partner ", StringComparison.OrdinalIgnoreCase))
                {
                    found.Name = name;
                    changed = true;
                }
                if (erpCode is not null && string.IsNullOrWhiteSpace(found.ExternalErpCode))
                {
                    found.ExternalErpCode = erpCode;
                    changed = true;
                }
                if (request.IsCustomer && !found.IsCustomer)
                {
                    found.IsCustomer = true;
                    changed = true;
                }
                if (request.IsSupplier && !found.IsSupplier)
                {
                    found.IsSupplier = true;
                    changed = true;
                }
                if (changed)
                    await db.SaveChangesAsync(ct);
            }

            return MapSummary(found);
        }

        if (!request.CreateIfMissing)
            return null;

        var effectiveName = name ?? (jib is not null ? $"Partner {jib}" : $"Partner {erpCode}");

        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);

        var generatedCode = await GenerateNextCodeAsync(tenantId, ct);
        var created = await CreateAsync(tenantId, new SavePartnerRequest(
            Code: generatedCode,
            Name: effectiveName,
            TaxIdJib: jib,
            VatNumber: null,
            IsCustomer: request.IsCustomer || !request.IsSupplier,
            IsSupplier: request.IsSupplier,
            IsBank: false,
            IsInstitution: false,
            Address: null,
            City: null,
            Country: "BiH",
            Email: null,
            Phone: null,
            DefaultPaymentTermsDays: null,
            ExternalErpCode: erpCode,
            InternalNotes: null,
            IsActive: true), ct);

        return new PartnerSummaryDto(
            created.Id, created.TenantId, created.Code, created.Name, created.TaxIdJib, created.VatNumber,
            created.IsCustomer, created.IsSupplier, created.IsBank, created.IsInstitution,
            created.City, created.Country, created.DefaultPaymentTermsDays, created.ExternalErpCode, created.IsActive);
    }

    public async Task<IReadOnlyDictionary<string, PartnerSummaryDto>> ResolveBatchAsync(
        Guid tenantId,
        IReadOnlyList<ResolvePartnerBatchItem> items,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, PartnerSummaryDto>(StringComparer.OrdinalIgnoreCase);
        if (items.Count == 0)
            return result;

        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var needsWrite = items.Any(x => x.CreateIfMissing);
        if (needsWrite)
            await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);

        // 1 SQL upit: učitaj sve postojeće partnere firme u memoriju
        var existing = await db.Partners
            .Where(p => p.TenantId == tenantId)
            .ToListAsync(ct);

        var byJib = new Dictionary<string, Partner>(StringComparer.Ordinal);
        var byErp = new Dictionary<string, Partner>(StringComparer.OrdinalIgnoreCase);
        var byCode = new Dictionary<string, Partner>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, Partner>(StringComparer.OrdinalIgnoreCase);
        var usedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in existing)
        {
            usedCodes.Add(p.Code);
            if (!string.IsNullOrWhiteSpace(p.TaxIdJib)) byJib.TryAdd(p.TaxIdJib, p);
            if (!string.IsNullOrWhiteSpace(p.ExternalErpCode)) byErp.TryAdd(p.ExternalErpCode, p);
            byCode.TryAdd(p.Code, p);
            if (!string.IsNullOrWhiteSpace(p.Name)) byName.TryAdd(p.Name.Trim(), p);
        }

        var nextSeq = existing.Count + 1;
        string NextCode()
        {
            while (true)
            {
                var candidate = $"P-{nextSeq:D4}";
                nextSeq++;
                if (usedCodes.Add(candidate))
                    return candidate;
            }
        }

        var createdCount = 0;
        var updatedCount = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var item in items)
        {
            if (result.ContainsKey(item.Key))
                continue;

            var jib = TruncateOptional(item.TaxIdJib, 20);
            var erpCode = TruncateOptional(item.ExternalErpCode, 64);
            var name = TruncateOptional(item.Name, 200);
            if (jib is null && erpCode is null && name is null)
                continue;

            Partner? found = null;
            if (jib is not null) byJib.TryGetValue(jib, out found);
            if (found is null && erpCode is not null)
            {
                if (!byErp.TryGetValue(erpCode, out found))
                    byCode.TryGetValue(erpCode, out found);
            }
            if (found is null && name is not null)
                byName.TryGetValue(name, out found);

            if (found is not null)
            {
                if (item.CreateIfMissing)
                {
                    var changed = false;
                    if (name is not null &&
                        found.Name.StartsWith("Partner ", StringComparison.OrdinalIgnoreCase) &&
                        !name.StartsWith("Partner ", StringComparison.OrdinalIgnoreCase))
                    {
                        found.Name = name;
                        byName.TryAdd(name, found);
                        changed = true;
                    }
                    if (erpCode is not null && string.IsNullOrWhiteSpace(found.ExternalErpCode))
                    {
                        found.ExternalErpCode = erpCode;
                        byErp.TryAdd(erpCode, found);
                        changed = true;
                    }
                    if (item.IsCustomer && !found.IsCustomer) { found.IsCustomer = true; changed = true; }
                    if (item.IsSupplier && !found.IsSupplier) { found.IsSupplier = true; changed = true; }
                    if (changed) updatedCount++;
                }

                result[item.Key] = MapSummary(found);
                continue;
            }

            if (!item.CreateIfMissing)
                continue;

            var effectiveName = name ?? (jib is not null ? $"Partner {jib}" : $"Partner {erpCode}");
            var created = new Partner
            {
                TenantId = tenantId,
                Code = NextCode(),
                Name = effectiveName,
                TaxIdJib = jib,
                VatNumber = null,
                IsCustomer = item.IsCustomer || !item.IsSupplier,
                IsSupplier = item.IsSupplier,
                IsBank = false,
                IsInstitution = false,
                Country = "BiH",
                ExternalErpCode = erpCode,
                IsActive = true,
                CreatedAt = now
            };
            db.Partners.Add(created);
            createdCount++;

            if (jib is not null) byJib.TryAdd(jib, created);
            if (erpCode is not null) byErp.TryAdd(erpCode, created);
            byCode.TryAdd(created.Code, created);
            byName.TryAdd(created.Name, created);

            result[item.Key] = MapSummary(created);
        }

        if (createdCount > 0 || updatedCount > 0)
        {
            await db.SaveChangesAsync(ct);

            if (createdCount > 0)
            {
                await audit.WriteAsync(
                    "core",
                    "partner.batch_created",
                    "Partner",
                    null,
                    $"Masovno dodato {createdCount} partnera (dopunjeno: {updatedCount}) pri uvozu glavne knjige.",
                    tenantId: tenantId,
                    ct: ct);
            }
        }

        return result;
    }

    private static string? TruncateOptional(string? value, int maxLen)
    {
        var t = NormalizeOptional(value);
        if (t is null) return null;
        if (t is "-" or "—" or "–" or "0" or "00" or "000" or "N/A" or "n/a")
            return null;
        return t.Length > maxLen ? t[..maxLen] : t;
    }

    private async Task<string> GenerateNextCodeAsync(Guid tenantId, CancellationToken ct)
    {
        var count = await db.Partners.AsNoTracking().CountAsync(p => p.TenantId == tenantId, ct);
        for (var i = count + 1; i < count + 1000; i++)
        {
            var candidate = $"P-{i:D4}";
            if (!await db.Partners.AsNoTracking().AnyAsync(p => p.TenantId == tenantId && p.Code == candidate, ct))
                return candidate;
        }
        return $"P-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }

    private static void ValidatePartnerRequest(SavePartnerRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Code) || r.Code.Trim().Length > 32)
            throw DomainException.Validation("partner.invalid_code", "Šifra partnera je obavezna (maksimalno 32 znaka).");

        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 200)
            throw DomainException.Validation("partner.invalid_name", "Naziv partnera je obavezan (maksimalno 200 znakova).");

        if (!r.IsCustomer && !r.IsSupplier && !r.IsBank && !r.IsInstitution)
            throw DomainException.Validation("partner.role_required", "Odaberite bar jednu ulogu partnera (Kupac, Dobavljač, Banka ili Institucija).");

        if (r.DefaultPaymentTermsDays is < 0 or > 3650)
            throw DomainException.Validation("partner.invalid_terms", "Podrazumijevani rok plaćanja mora biti između 0 i 3650 dana.");
    }

    private static PartnerSummaryDto MapSummary(Partner p) => new(
        p.Id, p.TenantId, p.Code, p.Name, p.TaxIdJib, p.VatNumber,
        p.IsCustomer, p.IsSupplier, p.IsBank, p.IsInstitution,
        p.City, p.Country, p.DefaultPaymentTermsDays, p.ExternalErpCode, p.IsActive);

    private static PartnerBankAccountDto MapBankAccount(PartnerBankAccount b) => new(
        b.Id, b.BankName, b.AccountNumber, b.Iban, b.Swift, b.Currency, b.IsPrimary, b.IsActive);

    private static PartnerDetailDto MapDetail(Partner p) => new(
        p.Id, p.TenantId, p.Code, p.Name, p.TaxIdJib, p.VatNumber,
        p.IsCustomer, p.IsSupplier, p.IsBank, p.IsInstitution,
        p.Address, p.City, p.Country, p.Email, p.Phone,
        p.DefaultPaymentTermsDays, p.ExternalErpCode, p.InternalNotes,
        p.IsActive, p.CreatedAt,
        p.BankAccounts.OrderByDescending(b => b.IsPrimary).ThenBy(b => b.BankName).Select(MapBankAccount).ToList());

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
