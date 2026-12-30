using System.Text.Json;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Application.Services;

public sealed class AuditService(
    ICoreDbContext db,
    ICurrentUser currentUser) : IAuditWriter
{
    public async Task WriteAsync(
        string moduleKey,
        string action,
        string entityType,
        string? entityId,
        string summary,
        Guid? tenantId = null,
        string? reason = null,
        object? metadata = null,
        CancellationToken ct = default)
    {
        var entry = new AuditLog
        {
            OccurredAt = DateTimeOffset.UtcNow,
            UserId = currentUser.UserId,
            UserEmail = currentUser.Email ?? "sistem",
            TenantId = tenantId,
            ModuleKey = string.IsNullOrWhiteSpace(moduleKey) ? "core" : moduleKey.Trim().ToLowerInvariant(),
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Summary = summary,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            MetadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata),
            CorrelationId = currentUser.CorrelationId
        };

        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AuditLogDto>> QueryAuditLogsAsync(AuditLogFilter filter, CancellationToken ct = default)
    {
        var limit = Math.Clamp(filter.Limit, 1, 500);
        var query = db.AuditLogs.AsNoTracking().AsQueryable();

        if (filter.TenantId.HasValue)
            query = query.Where(x => x.TenantId == filter.TenantId.Value);

        if (!string.IsNullOrWhiteSpace(filter.ModuleKey))
        {
            var mk = filter.ModuleKey.Trim().ToLowerInvariant();
            query = query.Where(x => x.ModuleKey == mk);
        }

        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            var act = filter.Action.Trim();
            query = query.Where(x => x.Action.Contains(act));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(x =>
                x.Summary.ToLower().Contains(term) ||
                x.UserEmail.ToLower().Contains(term) ||
                x.EntityType.ToLower().Contains(term) ||
                (x.Reason != null && x.Reason.ToLower().Contains(term)));
        }

        if (filter.From.HasValue)
            query = query.Where(x => x.OccurredAt >= filter.From.Value);

        if (filter.To.HasValue)
            query = query.Where(x => x.OccurredAt <= filter.To.Value);

        return await query
            .OrderByDescending(x => x.OccurredAt)
            .Take(limit)
            .Select(x => new AuditLogDto(
                x.Id,
                x.OccurredAt,
                x.UserId,
                x.UserEmail,
                x.TenantId,
                x.ModuleKey,
                x.Action,
                x.EntityType,
                x.EntityId,
                x.Summary,
                x.Reason,
                x.CorrelationId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<McpCallLogDto>> QueryMcpCallsAsync(McpCallLogFilter filter, CancellationToken ct = default)
    {
        var limit = Math.Clamp(filter.Limit, 1, 500);
        var query = db.McpCallLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.ToolName))
        {
            var tool = filter.ToolName.Trim().ToLowerInvariant();
            query = query.Where(x => x.ToolName.ToLower().Contains(tool));
        }

        if (!string.IsNullOrWhiteSpace(filter.UserEmail))
        {
            var email = filter.UserEmail.Trim().ToLowerInvariant();
            query = query.Where(x => x.UserEmail.ToLower().Contains(email));
        }

        if (!string.IsNullOrWhiteSpace(filter.Outcome))
        {
            var outcome = filter.Outcome.Trim().ToLowerInvariant();
            query = query.Where(x => x.Outcome.ToLower().Contains(outcome));
        }

        if (filter.From.HasValue)
            query = query.Where(x => x.CalledAt >= filter.From.Value);

        if (filter.To.HasValue)
            query = query.Where(x => x.CalledAt <= filter.To.Value);

        return await query
            .OrderByDescending(x => x.CalledAt)
            .Take(limit)
            .Select(x => new McpCallLogDto(
                x.Id,
                x.CalledAt,
                x.UserId,
                x.UserEmail,
                x.TokenName,
                x.ToolName,
                x.ArgumentsJson,
                x.DurationMs,
                x.RowCount,
                x.Outcome,
                x.CorrelationId))
            .ToListAsync(ct);
    }
}

public sealed class NotificationService(
    ICoreDbContext db,
    ICurrentUser currentUser,
    IEmailSender emailSender,
    Microsoft.Extensions.Logging.ILogger<NotificationService> logger) : INotificationWriter
{
    public async Task NotifyUserAsync(
        Guid userId,
        string moduleKey,
        string title,
        string message,
        NotificationSeverity severity = NotificationSeverity.Info,
        Guid? tenantId = null,
        string? linkUrl = null,
        CancellationToken ct = default)
    {
        db.Notifications.Add(new Notification
        {
            UserId = userId,
            TenantId = tenantId,
            ModuleKey = string.IsNullOrWhiteSpace(moduleKey) ? "core" : moduleKey.Trim().ToLowerInvariant(),
            Title = title.Trim(),
            Message = message.Trim(),
            Severity = severity,
            LinkUrl = string.IsNullOrWhiteSpace(linkUrl) ? null : linkUrl.Trim(),
            IsRead = false,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(ct);
    }

    public async Task NotifyTenantAsync(
        Guid tenantId,
        string moduleKey,
        string title,
        string message,
        NotificationSeverity severity = NotificationSeverity.Info,
        string? linkUrl = null,
        bool sendEmail = false,
        CancellationToken ct = default)
    {
        var normalizedModule = string.IsNullOrWhiteSpace(moduleKey) ? "core" : moduleKey.Trim().ToLowerInvariant();
        var cleanTitle = title.Trim();
        var cleanMessage = message.Trim();
        var cleanLink = string.IsNullOrWhiteSpace(linkUrl) ? null : linkUrl.Trim();

        // Pronađi sve aktivne korisnike dodijeljene ovoj firmi
        var recipientIds = await db.UserTenantAccesses
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId)
            .Select(a => a.UserId)
            .Distinct()
            .ToListAsync(ct);

        if (currentUser.UserId.HasValue && !recipientIds.Contains(currentUser.UserId.Value))
        {
            recipientIds.Add(currentUser.UserId.Value);
        }

        if (recipientIds.Count == 0)
            return;

        var recipients = await db.Users
            .AsNoTracking()
            .Where(u => recipientIds.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, u.Email, u.FullName, u.EmailNotificationsEnabled })
            .ToListAsync(ct);

        if (recipients.Count == 0)
            return;

        var now = DateTimeOffset.UtcNow;
        foreach (var r in recipients)
        {
            db.Notifications.Add(new Notification
            {
                UserId = r.Id,
                TenantId = tenantId,
                ModuleKey = normalizedModule,
                Title = cleanTitle,
                Message = cleanMessage,
                Severity = severity,
                LinkUrl = cleanLink,
                IsRead = false,
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);

        if (!sendEmail)
            return;

        var tenantName = await db.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(ct);

        var subject = string.IsNullOrWhiteSpace(tenantName)
            ? $"[BizTools OS] {cleanTitle}"
            : $"[BizTools OS · {tenantName}] {cleanTitle}";

        var encodedTitle = System.Net.WebUtility.HtmlEncode(cleanTitle);
        var encodedMessage = System.Net.WebUtility.HtmlEncode(cleanMessage);
        var encodedTenant = string.IsNullOrWhiteSpace(tenantName) ? string.Empty : $"<p><strong>Firma:</strong> {System.Net.WebUtility.HtmlEncode(tenantName)}</p>";
        var htmlBody = $"""
            <div style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif; color: #1f2937; line-height: 1.5;">
              <h2 style="margin: 0 0 12px 0; font-size: 18px;">{encodedTitle}</h2>
              {encodedTenant}
              <p>{encodedMessage}</p>
              <p style="margin-top: 20px; font-size: 12px; color: #6b7280;">Ova poruka je automatski generisana iz BizTools OS platforme.</p>
            </div>
            """;

        foreach (var r in recipients)
        {
            if (!r.EmailNotificationsEnabled || string.IsNullOrWhiteSpace(r.Email))
                continue;

            try
            {
                await emailSender.SendAsync(r.Email, subject, htmlBody, ct);
            }
            catch (Exception ex)
            {
                Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(
                    logger,
                    ex,
                    "Slanje e-mail obavještenja za korisnika {UserId} ({Email}) nije uspjelo.",
                    r.Id,
                    r.Email);
            }
        }
    }

    public async Task<IReadOnlyList<NotificationDto>> ListMineAsync(bool unreadOnly = false, int limit = 100, CancellationToken ct = default)
    {
        if (currentUser.UserId is null)
            return [];

        var take = Math.Clamp(limit, 1, 200);
        var query = db.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == currentUser.UserId.Value);

        if (unreadOnly)
            query = query.Where(n => !n.IsRead);

        return await query
            .OrderByDescending(n => n.CreatedAt)
            .Take(take)
            .Select(n => new NotificationDto(
                n.Id,
                n.TenantId,
                n.ModuleKey,
                n.Title,
                n.Message,
                n.Severity,
                n.LinkUrl,
                n.IsRead,
                n.CreatedAt,
                n.ReadAt))
            .ToListAsync(ct);
    }

    public async Task MarkAsReadAsync(Guid notificationId, CancellationToken ct = default)
    {
        if (currentUser.UserId is null)
            throw DomainException.NotFound("notification.not_found", "Obavještenje nije pronađeno.");

        var entity = await db.Notifications
            .FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == currentUser.UserId.Value, ct)
            ?? throw DomainException.NotFound("notification.not_found", "Obavještenje nije pronađeno.");

        if (!entity.IsRead)
        {
            entity.IsRead = true;
            entity.ReadAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }
}
