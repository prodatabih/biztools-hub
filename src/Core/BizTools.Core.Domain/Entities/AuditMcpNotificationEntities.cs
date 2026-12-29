using BizTools.Core.Contracts.Common;

namespace BizTools.Core.Domain.Entities;

/// <summary>
/// Jedinstveni revizorski trag svih modula i jezgre platforme.
/// </summary>
public sealed class AuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UserId { get; set; }
    public string UserEmail { get; set; } = string.Empty;
    public Guid? TenantId { get; set; }
    public string ModuleKey { get; set; } = "core";
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? MetadataJson { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// Lični MCP token korisnika (čuva isključivo SHA-256 hash; rok 90 dana, maks. 10 aktivnih po korisniku).
/// </summary>
public sealed class McpToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string TokenPrefix { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

/// <summary>
/// Centralni log svih MCP poziva iz AI klijenata (čuva se 90 dana).
/// </summary>
public sealed class McpCallLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CalledAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid UserId { get; set; }
    public string UserEmail { get; set; } = string.Empty;
    public Guid? McpTokenId { get; set; }
    public string? TokenName { get; set; }
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
    public int DurationMs { get; set; }
    public int RowCount { get; set; }
    public string Outcome { get; set; } = "ok";
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// Centralno in-app obavještenje za korisnika.
/// </summary>
public sealed class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public string ModuleKey { get; set; } = "core";
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public NotificationSeverity Severity { get; set; } = NotificationSeverity.Info;
    public string? LinkUrl { get; set; }
    public bool IsRead { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadAt { get; set; }
}
