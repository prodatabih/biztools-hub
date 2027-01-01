using System.Security.Cryptography;
using System.Text;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Infrastructure.Services;

public sealed record ChatUploadTokenStatusDto(
    bool IsValid,
    bool IsConsumed,
    bool IsExpired,
    string? PurposeHint,
    string? TenantName,
    string? UploadedFileName,
    DateTimeOffset? ExpiresAt,
    string? ExpiresAtLocal = null,
    int? ExpiresInMinutes = null);

/// <summary>
/// Centralni privremeni sandučić za fajlove (Excel, CSV, XML, PDF) učitane iz ugrađenog AI asistenta
/// ili preko jednokratnog upload linka za vanjski MCP chat (Gemini, ChatGPT, Claude).
/// </summary>
public sealed class ChatFileInboxService(
    CoreDbContext db,
    IRlsBypassAccessor rlsBypass,
    ICurrentUser currentUser,
    ITenantScopeGuard tenantScopeGuard,
    IAuditWriter audit) : IPlatformFileInbox
{
    public const long MaxFileSizeBytes = 100L * 1024 * 1024;
    private static readonly TimeSpan FileRetention = TimeSpan.FromHours(24);
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(60);
    private static readonly TimeZoneInfo SarajevoTz = ResolveSarajevoTimeZone();

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xlsx", ".xls", ".csv", ".xml", ".pdf", ".txt", ".json"
    };

    public async Task<ChatUploadedFileInfo> SaveFileAsync(
        Guid? tenantId,
        Guid? chatSessionId,
        string fileName,
        string contentType,
        Stream content,
        CancellationToken ct = default)
    {
        var userId = RequireUserId();
        if (tenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(tenantId.Value, ct);

        var (safeName, safeContentType, bytes) = await ReadAndValidateFileAsync(fileName, contentType, content, ct);
        var now = DateTimeOffset.UtcNow;

        var entity = new ChatUploadedFile
        {
            OwnerUserId = userId,
            TenantId = tenantId,
            ChatSessionId = chatSessionId,
            FileName = safeName,
            ContentType = safeContentType,
            SizeBytes = bytes.LongLength,
            Content = bytes,
            UploadedAt = now,
            ExpiresAt = now.Add(FileRetention)
        };

        using (rlsBypass.BeginBypass())
        {
            await CleanupExpiredAsync(now, ct);
            db.ChatUploadedFiles.Add(entity);
            await db.SaveChangesAsync(ct);
        }

        await audit.WriteAsync(
            "core",
            "chat_file.uploaded",
            "ChatUploadedFile",
            entity.Id.ToString(),
            $"Učitan fajl '{safeName}' ({bytes.LongLength:N0} B) u AI sandučić.",
            tenantId: tenantId,
            ct: ct);

        return MapInfo(entity);
    }

    public async Task<IReadOnlyList<ChatUploadedFileInfo>> ListMyFilesAsync(
        Guid? tenantId = null,
        Guid? chatSessionId = null,
        CancellationToken ct = default)
    {
        var userId = RequireUserId();
        if (tenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(tenantId.Value, ct);

        var now = DateTimeOffset.UtcNow;
        using (rlsBypass.BeginBypass())
        {
            var query = db.ChatUploadedFiles
                .AsNoTracking()
                .Where(f => f.OwnerUserId == userId && f.ExpiresAt > now);

            if (tenantId.HasValue)
                query = query.Where(f => f.TenantId == null || f.TenantId == tenantId.Value);

            if (chatSessionId.HasValue)
                query = query.Where(f => f.ChatSessionId == chatSessionId.Value);

            var rows = await query
                .OrderByDescending(f => f.UploadedAt)
                .Take(50)
                .Select(f => new
                {
                    f.Id,
                    f.TenantId,
                    f.ChatSessionId,
                    f.FileName,
                    f.ContentType,
                    f.SizeBytes,
                    f.UploadedAt,
                    f.ExpiresAt,
                    f.ProcessedAt,
                    f.ProcessingSummary
                })
                .ToListAsync(ct);

            return rows.Select(f => new ChatUploadedFileInfo(
                f.Id,
                f.TenantId,
                f.ChatSessionId,
                f.FileName,
                f.ContentType,
                f.SizeBytes,
                f.UploadedAt,
                f.ExpiresAt,
                f.ProcessedAt,
                f.ProcessingSummary,
                FormatSarajevoLocal(f.ExpiresAt),
                Math.Max(0, (int)Math.Ceiling((f.ExpiresAt - now).TotalMinutes)))).ToList();
        }
    }

    public async Task<ChatUploadedFileContent> OpenReadAsync(
        Guid fileId,
        Guid? expectedTenantId = null,
        CancellationToken ct = default)
    {
        var userId = RequireUserId();
        if (expectedTenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(expectedTenantId.Value, ct);

        var now = DateTimeOffset.UtcNow;
        using (rlsBypass.BeginBypass())
        {
            var entity = await db.ChatUploadedFiles
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == fileId && f.OwnerUserId == userId && f.ExpiresAt > now, ct)
                ?? throw DomainException.NotFound(
                    "chat_file.not_found",
                    "Učitani fajl nije pronađen ili je istekao rok čuvanja (24h). Učitajte fajl ponovo.");

            if (entity.TenantId.HasValue && expectedTenantId.HasValue && entity.TenantId.Value != expectedTenantId.Value)
            {
                throw DomainException.Forbidden(
                    "chat_file.tenant_mismatch",
                    "Ovaj fajl je vezan za drugu firmu i ne može se uvesti u odabranu firmu.");
            }

            return new ChatUploadedFileContent(MapInfo(entity), entity.Content);
        }
    }

    public async Task MarkProcessedAsync(Guid fileId, string summary, CancellationToken ct = default)
    {
        var userId = RequireUserId();
        using (rlsBypass.BeginBypass())
        {
            var entity = await db.ChatUploadedFiles
                .FirstOrDefaultAsync(f => f.Id == fileId && f.OwnerUserId == userId, ct);
            if (entity is null) return;

            entity.ProcessedAt = DateTimeOffset.UtcNow;
            entity.ProcessingSummary = string.IsNullOrWhiteSpace(summary)
                ? "Obrađeno"
                : (summary.Length > 500 ? summary[..500] : summary);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task DeleteAsync(Guid fileId, CancellationToken ct = default)
    {
        var userId = RequireUserId();
        using (rlsBypass.BeginBypass())
        {
            var entity = await db.ChatUploadedFiles
                .FirstOrDefaultAsync(f => f.Id == fileId && f.OwnerUserId == userId, ct)
                ?? throw DomainException.NotFound("chat_file.not_found", "Fajl nije pronađen.");

            db.ChatUploadedFiles.Remove(entity);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<ChatUploadLinkDto> CreateUploadLinkAsync(
        Guid? tenantId,
        string? purposeHint,
        string baseUrl,
        CancellationToken ct = default)
    {
        var userId = RequireUserId();
        if (tenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(tenantId.Value, ct);

        var rawBytes = RandomNumberGenerator.GetBytes(32);
        var plaintext = "bt_up_" + Convert.ToBase64String(rawBytes)
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var tokenHash = ComputeSha256Hex(plaintext);
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.Add(TokenLifetime);

        var tokenEntity = new ChatUploadToken
        {
            TokenHash = tokenHash,
            OwnerUserId = userId,
            TenantId = tenantId,
            PurposeHint = string.IsNullOrWhiteSpace(purposeHint)
                ? null
                : (purposeHint.Trim().Length > 300 ? purposeHint.Trim()[..300] : purposeHint.Trim()),
            CreatedAt = now,
            ExpiresAt = expiresAt
        };

        using (rlsBypass.BeginBypass())
        {
            await CleanupExpiredAsync(now, ct);
            db.ChatUploadTokens.Add(tokenEntity);
            await db.SaveChangesAsync(ct);
        }

        var cleanBase = string.IsNullOrWhiteSpace(baseUrl) ? "https://biztools.ba" : baseUrl.TrimEnd('/');
        return new ChatUploadLinkDto(
            UploadUrl: $"{cleanBase}/ucitaj-fajl/{plaintext}",
            ExpiresAt: expiresAt,
            TenantId: tenantId,
            PurposeHint: tokenEntity.PurposeHint,
            ExpiresAtLocal: FormatSarajevoLocal(expiresAt),
            ExpiresInMinutes: Math.Max(1, (int)Math.Round((expiresAt - now).TotalMinutes)));
    }

    public async Task<ChatUploadTokenStatusDto> GetUploadTokenStatusAsync(string plaintextToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(plaintextToken))
            return new ChatUploadTokenStatusDto(false, false, false, null, null, null, null);

        var hash = ComputeSha256Hex(plaintextToken.Trim());
        var now = DateTimeOffset.UtcNow;

        using (rlsBypass.BeginBypass())
        {
            var token = await db.ChatUploadTokens.AsNoTracking()
                .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (token is null)
                return new ChatUploadTokenStatusDto(false, false, false, null, null, null, null);

            string? tenantName = null;
            if (token.TenantId.HasValue)
            {
                tenantName = await db.Tenants.AsNoTracking()
                    .Where(t => t.Id == token.TenantId.Value)
                    .Select(t => t.Name)
                    .FirstOrDefaultAsync(ct);
            }

            string? uploadedFileName = null;
            if (token.UploadedFileId.HasValue)
            {
                uploadedFileName = await db.ChatUploadedFiles.AsNoTracking()
                    .Where(f => f.Id == token.UploadedFileId.Value)
                    .Select(f => f.FileName)
                    .FirstOrDefaultAsync(ct);
            }

            var isConsumed = token.ConsumedAt.HasValue;
            var isExpired = token.ExpiresAt <= now;
            var remMinutes = isExpired ? 0 : Math.Max(1, (int)Math.Ceiling((token.ExpiresAt - now).TotalMinutes));
            return new ChatUploadTokenStatusDto(
                IsValid: !isConsumed && !isExpired,
                IsConsumed: isConsumed,
                IsExpired: isExpired,
                PurposeHint: token.PurposeHint,
                TenantName: tenantName,
                UploadedFileName: uploadedFileName,
                ExpiresAt: token.ExpiresAt,
                ExpiresAtLocal: FormatSarajevoLocal(token.ExpiresAt),
                ExpiresInMinutes: remMinutes);
        }
    }

    public async Task<ChatUploadedFileInfo> UploadViaTokenAsync(
        string plaintextToken,
        string fileName,
        string contentType,
        Stream content,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(plaintextToken))
            throw DomainException.NotFound("upload_token.invalid", "Link za učitavanje nije ispravan.");

        var hash = ComputeSha256Hex(plaintextToken.Trim());
        var now = DateTimeOffset.UtcNow;

        var (safeName, safeContentType, bytes) = await ReadAndValidateFileAsync(fileName, contentType, content, ct);

        using (rlsBypass.BeginBypass())
        {
            var token = await db.ChatUploadTokens
                .FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
                ?? throw DomainException.NotFound("upload_token.invalid", "Link za učitavanje nije pronađen ili je istekao.");

            if (token.ConsumedAt.HasValue)
                throw DomainException.Conflict("upload_token.consumed", "Ovaj link za učitavanje je već iskorišten. Zatražite novi link u chatu.");

            if (token.ExpiresAt <= now)
                throw DomainException.PreconditionFailed("upload_token.expired", "Link za učitavanje je istekao (važi 60 minuta). Zatražite novi link u chatu.");

            var file = new ChatUploadedFile
            {
                OwnerUserId = token.OwnerUserId,
                TenantId = token.TenantId,
                FileName = safeName,
                ContentType = safeContentType,
                SizeBytes = bytes.LongLength,
                Content = bytes,
                UploadedAt = now,
                ExpiresAt = now.Add(FileRetention)
            };

            db.ChatUploadedFiles.Add(file);
            token.ConsumedAt = now;
            token.UploadedFileId = file.Id;
            await db.SaveChangesAsync(ct);

            return MapInfo(file);
        }
    }

    private async Task CleanupExpiredAsync(DateTimeOffset now, CancellationToken ct)
    {
        var expiredFiles = await db.ChatUploadedFiles
            .Where(f => f.ExpiresAt <= now)
            .Take(50)
            .ToListAsync(ct);
        if (expiredFiles.Count > 0)
            db.ChatUploadedFiles.RemoveRange(expiredFiles);

        var oldTokens = await db.ChatUploadTokens
            .Where(t => t.ExpiresAt <= now.AddHours(-2))
            .Take(50)
            .ToListAsync(ct);
        if (oldTokens.Count > 0)
            db.ChatUploadTokens.RemoveRange(oldTokens);
    }

    private static async Task<(string SafeName, string SafeContentType, byte[] Bytes)> ReadAndValidateFileAsync(
        string fileName,
        string contentType,
        Stream content,
        CancellationToken ct)
    {
        var safeName = Path.GetFileName(fileName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(safeName))
            throw DomainException.Validation("chat_file.invalid_name", "Naziv fajla je obavezan.");
        if (safeName.Length > 250)
            safeName = safeName[..250];

        var ext = Path.GetExtension(safeName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
        {
            throw DomainException.Validation(
                "chat_file.unsupported_type",
                "Podržani su fajlovi formata: .xlsx, .xls, .csv, .xml, .pdf, .txt i .json.");
        }

        await using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await content.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
        {
            total += read;
            if (total > MaxFileSizeBytes)
                throw DomainException.Validation("chat_file.too_large", "Fajl je prevelik (maksimalno 100 MB).");
            ms.Write(buffer, 0, read);
        }

        if (total == 0)
            throw DomainException.Validation("chat_file.empty", "Odabrani fajl je prazan.");

        var safeContentType = string.IsNullOrWhiteSpace(contentType)
            ? "application/octet-stream"
            : (contentType.Length > 150 ? contentType[..150] : contentType);

        return (safeName, safeContentType, ms.ToArray());
    }

    private Guid RequireUserId() =>
        currentUser.UserId ?? throw DomainException.Forbidden("chat_file.auth_required", "Prijava je obavezna.");

    private static string ComputeSha256Hex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();

    private static TimeZoneInfo ResolveSarajevoTimeZone()
    {
        foreach (var id in new[] { "Europe/Sarajevo", "Central European Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("CET", TimeSpan.FromHours(1), "CET", "CET");
    }

    public static string FormatSarajevoLocal(DateTimeOffset utc)
    {
        var local = TimeZoneInfo.ConvertTime(utc, SarajevoTz);
        var label = SarajevoTz.IsDaylightSavingTime(local) ? "CEST" : "CET";
        return $"{local:dd.MM.yyyy. HH:mm} {label}";
    }

    private static ChatUploadedFileInfo MapInfo(ChatUploadedFile f)
    {
        var rem = Math.Max(0, (int)Math.Ceiling((f.ExpiresAt - DateTimeOffset.UtcNow).TotalMinutes));
        return new(
            f.Id, f.TenantId, f.ChatSessionId, f.FileName, f.ContentType, f.SizeBytes,
            f.UploadedAt, f.ExpiresAt, f.ProcessedAt, f.ProcessingSummary,
            FormatSarajevoLocal(f.ExpiresAt), rem);
    }
}
