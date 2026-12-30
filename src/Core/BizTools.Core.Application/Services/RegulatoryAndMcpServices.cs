using System.Security.Cryptography;
using System.Text;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Application.Services;

/// <summary>
/// Centralni servis za globalne regulatorne registre (zakonske stope, praznici BiH, zakonski kontni okviri).
/// </summary>
public sealed class RegulatoryService(
    ICoreDbContext db,
    IAuditWriter audit) : IRegulatoryRateService
{
    public async Task<IReadOnlyList<RegulatoryRateDto>> ListRatesAsync(
        Jurisdiction? jurisdiction = null,
        RegulatoryRateCategory? category = null,
        CancellationToken ct = default)
    {
        var query = db.RegulatoryRates.AsNoTracking().AsQueryable();

        if (jurisdiction.HasValue)
            query = query.Where(r => r.Jurisdiction == jurisdiction.Value);

        if (category.HasValue)
            query = query.Where(r => r.Category == category.Value);

        return await query
            .OrderBy(r => r.Category)
            .ThenBy(r => r.Jurisdiction)
            .ThenByDescending(r => r.EffectiveFrom)
            .Select(r => new RegulatoryRateDto(
                r.Id, r.Jurisdiction, r.Category, r.Code, r.Name,
                r.EffectiveFrom, r.EffectiveTo, r.RatePct, r.FixedAmount, r.LegalBasis, r.IsSystem))
            .ToListAsync(ct);
    }

    public async Task<RegulatoryRateDto> CreateRateAsync(SaveRegulatoryRateRequest request, CancellationToken ct = default)
    {
        ValidateRate(request);

        var entity = new RegulatoryRate
        {
            Jurisdiction = request.Jurisdiction,
            Category = request.Category,
            Code = request.Code.Trim().ToUpperInvariant(),
            Name = request.Name.Trim(),
            EffectiveFrom = request.EffectiveFrom,
            EffectiveTo = request.EffectiveTo,
            RatePct = request.RatePct,
            FixedAmount = request.FixedAmount,
            LegalBasis = request.LegalBasis.Trim(),
            IsSystem = false,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.RegulatoryRates.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "regulatory_rate.created",
            "RegulatoryRate",
            entity.Id.ToString(),
            $"Dodana regulatorna stopa '{entity.Name}' ({entity.Jurisdiction}, od {entity.EffectiveFrom:dd.MM.yyyy}).",
            ct: ct);

        return new RegulatoryRateDto(
            entity.Id, entity.Jurisdiction, entity.Category, entity.Code, entity.Name,
            entity.EffectiveFrom, entity.EffectiveTo, entity.RatePct, entity.FixedAmount, entity.LegalBasis, entity.IsSystem);
    }

    public async Task<IReadOnlyList<PublicHolidayDto>> ListHolidaysAsync(
        int? year = null,
        Jurisdiction? jurisdiction = null,
        CancellationToken ct = default)
    {
        var query = db.PublicHolidays.AsNoTracking().AsQueryable();

        if (year.HasValue)
        {
            var start = new DateOnly(year.Value, 1, 1);
            var end = new DateOnly(year.Value, 12, 31);
            query = query.Where(h => h.Date >= start && h.Date <= end);
        }

        if (jurisdiction.HasValue)
            query = query.Where(h => h.Jurisdiction == null || h.Jurisdiction == jurisdiction.Value);

        return await query
            .OrderBy(h => h.Date)
            .Select(h => new PublicHolidayDto(h.Id, h.Date, h.Name, h.Jurisdiction, h.IsSystem))
            .ToListAsync(ct);
    }

    public async Task<PublicHolidayDto> CreateHolidayAsync(SavePublicHolidayRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw DomainException.Validation("holiday.name_required", "Naziv praznika je obavezan.");

        var entity = new PublicHoliday
        {
            Date = request.Date,
            Name = request.Name.Trim(),
            Jurisdiction = request.Jurisdiction,
            IsSystem = false
        };

        db.PublicHolidays.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "holiday.created",
            "PublicHoliday",
            entity.Id.ToString(),
            $"Dodan praznik '{entity.Name}' ({entity.Date:dd.MM.yyyy}).",
            ct: ct);

        return new PublicHolidayDto(entity.Id, entity.Date, entity.Name, entity.Jurisdiction, entity.IsSystem);
    }

    public async Task<IReadOnlyList<ChartOfAccountsTemplateDto>> ListChartTemplatesAsync(
        Jurisdiction? jurisdiction = null,
        CancellationToken ct = default)
    {
        var query = db.ChartOfAccountsTemplates.AsNoTracking().AsQueryable();
        if (jurisdiction.HasValue)
            query = query.Where(t => t.Jurisdiction == jurisdiction.Value);

        return await query
            .OrderBy(t => t.Jurisdiction)
            .ThenBy(t => t.AccountCode)
            .Select(t => new ChartOfAccountsTemplateDto(
                t.Id, t.Jurisdiction, t.AccountCode, t.Name, t.ClassDigit, t.GroupCode, t.NaturalSide, t.Category))
            .ToListAsync(ct);
    }

    private static void ValidateRate(SaveRegulatoryRateRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Code) || r.Code.Trim().Length > 64)
            throw DomainException.Validation("regulatory.invalid_code", "Šifra stope je obavezna.");

        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 200)
            throw DomainException.Validation("regulatory.invalid_name", "Naziv stope je obavezan.");

        if (r.EffectiveTo.HasValue && r.EffectiveTo.Value < r.EffectiveFrom)
            throw DomainException.Validation("regulatory.invalid_period", "Datum završetka ne može biti prije datuma početka važenja.");

        if (r.RatePct is null && r.FixedAmount is null)
            throw DomainException.Validation("regulatory.value_required", "Unesite procentualnu stopu ili fiksni iznos.");

        if (string.IsNullOrWhiteSpace(r.LegalBasis))
            throw DomainException.Validation("regulatory.legal_basis_required", "Pravni osnov je obavezan.");
    }
}

/// <summary>
/// Upravljanje ličnim MCP tokenima (bt_mcp_..., 256 bita, SHA-256 hash, rok 90 dana, maks. 10 aktivnih).
/// </summary>
public sealed class McpTokenService(
    ICoreDbContext db,
    ICurrentUser currentUser,
    IAuditWriter audit)
{
    public const string TokenPrefixMarker = "bt_mcp_";
    public const string OAuthTokenPrefixMarker = "bt_oauth_";
    public const int MaxActiveTokensPerUser = 10;
    public const int TokenLifetimeDays = 90;

    public async Task<IReadOnlyList<McpTokenDto>> ListTokensAsync(bool allUsers = false, CancellationToken ct = default)
    {
        if (currentUser.UserId is null)
            return [];

        var canViewAll = allUsers && currentUser.HasPermission(CorePermissions.AdminUsersWrite);
        var now = DateTimeOffset.UtcNow;

        var query = db.McpTokens
            .AsNoTracking()
            .Include(t => t.User)
            .AsQueryable();

        if (!canViewAll)
            query = query.Where(t => t.UserId == currentUser.UserId.Value);

        var rows = await query.OrderByDescending(t => t.CreatedAt).ToListAsync(ct);

        return rows.Select(t => MapTokenDto(t, now)).ToList();
    }

    public async Task<CreatedMcpTokenDto> CreateTokenAsync(string name, CancellationToken ct = default)
    {
        if (currentUser.UserId is null)
            throw DomainException.Forbidden("mcp.auth_required", "Prijava je obavezna za kreiranje MCP tokena.");

        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length is < 2 or > 120)
            throw DomainException.Validation("mcp.invalid_token_name", "Naziv tokena mora imati između 2 i 120 znakova (npr. 'Laptop, Claude Desktop').");

        var now = DateTimeOffset.UtcNow;
        var activeCount = await db.McpTokens.CountAsync(
            t => t.UserId == currentUser.UserId.Value
                 && t.RevokedAt == null
                 && t.ExpiresAt > now
                 && !t.TokenPrefix.StartsWith(OAuthTokenPrefixMarker), ct);

        if (activeCount >= MaxActiveTokensPerUser)
        {
            throw DomainException.PreconditionFailed(
                "mcp.max_tokens_reached",
                $"Možete imati najviše {MaxActiveTokensPerUser} aktivnih ličnih MCP tokena. Opozovite neki postojeći token prije kreiranja novog.");
        }

        var randomBytes = RandomNumberGenerator.GetBytes(32); // 256 bita
        var plaintext = TokenPrefixMarker + Convert.ToHexString(randomBytes).ToLowerInvariant();
        var hash = ComputeSha256Hex(plaintext);
        var prefix = plaintext[..15];

        var entity = new McpToken
        {
            UserId = currentUser.UserId.Value,
            Name = trimmed,
            TokenPrefix = prefix,
            TokenHash = hash,
            CreatedAt = now,
            ExpiresAt = now.AddDays(TokenLifetimeDays)
        };

        db.McpTokens.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "mcp_token.created",
            "McpToken",
            entity.Id.ToString(),
            $"Kreiran MCP token '{entity.Name}' ({entity.TokenPrefix}…). Važi do {entity.ExpiresAt:dd.MM.yyyy}.",
            ct: ct);

        var dto = new McpTokenDto(
            entity.Id, entity.UserId, currentUser.Email ?? string.Empty,
            entity.Name, entity.TokenPrefix, entity.CreatedAt, entity.ExpiresAt,
            entity.RevokedAt, entity.LastUsedAt, "aktivan");

        return new CreatedMcpTokenDto(dto, plaintext);
    }

    public async Task RevokeTokenAsync(Guid tokenId, CancellationToken ct = default)
    {
        if (currentUser.UserId is null)
            throw DomainException.NotFound("mcp.token_not_found", "MCP token nije pronađen.");

        var token = await db.McpTokens
            .FirstOrDefaultAsync(t => t.Id == tokenId, ct)
            ?? throw DomainException.NotFound("mcp.token_not_found", "MCP token nije pronađen.");

        var isOwner = token.UserId == currentUser.UserId.Value;
        var canRevokeOthers = currentUser.HasPermission(CorePermissions.AdminUsersWrite);
        if (!isOwner && !canRevokeOthers)
            throw DomainException.NotFound("mcp.token_not_found", "MCP token nije pronađen.");

        if (token.RevokedAt is null)
        {
            token.RevokedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync(
                "core",
                "mcp_token.revoked",
                "McpToken",
                token.Id.ToString(),
                $"Opozvan MCP token '{token.Name}' ({token.TokenPrefix}…).",
                ct: ct);
        }
    }

    public static string ComputeSha256Hex(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static McpTokenDto MapTokenDto(McpToken t, DateTimeOffset now)
    {
        var status = t.RevokedAt is not null ? "opozvan" : (t.ExpiresAt <= now ? "istekao" : "aktivan");
        return new McpTokenDto(
            t.Id, t.UserId, t.User?.Email ?? string.Empty,
            t.Name, t.TokenPrefix, t.CreatedAt, t.ExpiresAt,
            t.RevokedAt, t.LastUsedAt, status);
    }
}
