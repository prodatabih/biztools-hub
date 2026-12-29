using BizTools.Core.Contracts.Common;

namespace BizTools.Core.Contracts.Platform;

/// <summary>
/// Kontekst trenutno prijavljenog korisnika (cookie ili MCP token) dostupan Core servisima i modulima.
/// </summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    string? Email { get; }
    string? FullName { get; }
    bool IsAuthenticated { get; }
    bool IsMcpRequest { get; }
    Guid? McpTokenId { get; }
    string? McpTokenName { get; }
    string CorrelationId { get; }
    IReadOnlySet<string> Permissions { get; }
    IReadOnlySet<Guid> AllowedTenantIds { get; }

    bool HasPermission(string permission);
    bool HasAnyPermission(params string[] permissions);
    bool HasAllTenantsAccess();
}

/// <summary>
/// Provjera da li je modul uključen za firmu (TenantModuleEntitlement).
/// </summary>
public interface IModuleEntitlementService
{
    Task<bool> IsModuleEnabledAsync(Guid tenantId, string moduleKey, CancellationToken ct = default);
    Task<IReadOnlySet<string>> GetEnabledModuleKeysAsync(Guid tenantId, CancellationToken ct = default);
}

/// <summary>
/// Upis u jedinstveni revizorski trag platforme (core.audit_logs).
/// </summary>
public interface IAuditWriter
{
    Task WriteAsync(
        string moduleKey,
        string action,
        string entityType,
        string? entityId,
        string summary,
        Guid? tenantId = null,
        string? reason = null,
        object? metadata = null,
        CancellationToken ct = default);
}

/// <summary>
/// Kreiranje in-app obavještenja za korisnike iz jezgre ili modula.
/// </summary>
public interface INotificationWriter
{
    Task NotifyUserAsync(
        Guid userId,
        string moduleKey,
        string title,
        string message,
        NotificationSeverity severity = NotificationSeverity.Info,
        Guid? tenantId = null,
        string? linkUrl = null,
        CancellationToken ct = default);
}

/// <summary>
/// Centralni e-mail servis platforme (SMTP).
/// </summary>
public interface IEmailSender
{
    Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default);
}
