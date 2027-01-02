using System.Data.Common;
using BizTools.Core.Contracts.Common;

namespace BizTools.Core.Contracts.Platform;

/// <summary>
/// Osnovni zaglavni podaci firme (povjerioca/vlasnika) dostupni modulima bez direktnog pristupa core.tenants tabeli.
/// </summary>
public sealed record TenantHeaderDto(
    Guid Id,
    string Code,
    string Name,
    string TaxIdJib,
    string? Address,
    string? City,
    Jurisdiction Jurisdiction,
    string Currency,
    EntitySizeCategory SizeCategory = EntitySizeCategory.Small,
    bool IsVatPayer = true,
    bool IsVip = false,
    string? RegistrationNumberMb = null,
    string? ActivityCodeKd = null,
    string? Municipality = null,
    string? DirectorName = null,
    string? AccountantName = null,
    string? AccountantLicenseNumber = null,
    string? BankAccountNumber = null);

/// <summary>
/// Centralna provjera prava pristupa firmi i dohvat njenih osnovnih podataka za module.
/// </summary>
public interface ITenantScopeGuard
{
    Task EnsureCanReadTenantAsync(Guid tenantId, CancellationToken ct = default);
    Task EnsureCanReadTenantAsync(Guid tenantId, int? fiscalYear, CancellationToken ct = default);
    Task EnsureCanWriteTenantAsync(Guid tenantId, CancellationToken ct = default);
    Task<int?> GetAllowedFiscalYearAsync(Guid tenantId, CancellationToken ct = default);
    Task<TenantHeaderDto> GetTenantHeaderAsync(Guid tenantId, CancellationToken ct = default);
}

/// <summary>
/// Centralni PostgreSQL RLS kontekst koji svaki modul primjenjuje na konekciji svog DbContext-a.
/// </summary>
public interface IRlsContextProvider
{
    Task ApplyRlsContextAsync(DbConnection connection, CancellationToken ct = default);
    void ApplyRlsContext(DbConnection connection);
}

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

    Task NotifyTenantAsync(
        Guid tenantId,
        string moduleKey,
        string title,
        string message,
        NotificationSeverity severity = NotificationSeverity.Info,
        string? linkUrl = null,
        bool sendEmail = false,
        CancellationToken ct = default);
}

/// <summary>
/// Centralni e-mail servis platforme (SMTP).
/// </summary>
public interface IEmailSender
{
    Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default);
}

/// <summary>
/// Metapodaci o fajlu učitanom kroz ugrađeni AI asistent ili javni jednokratni upload link za vanjski chat (MCP).
/// </summary>
public sealed record ChatUploadedFileInfo(
    Guid Id,
    Guid? TenantId,
    Guid? ChatSessionId,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTimeOffset UploadedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ProcessedAt,
    string? ProcessingSummary,
    string? ExpiresAtLocal = null,
    int? ExpiresInMinutes = null);

/// <summary>
/// Sadržaj učitanog fajla za determinističko C# parsiranje u modulima.
/// </summary>
public sealed record ChatUploadedFileContent(
    ChatUploadedFileInfo Info,
    byte[] Content);

/// <summary>
/// Jednokratni vremenski ograničeni link za učitavanje fajla iz vanjskog chata (Gemini, ChatGPT, Claude).
/// </summary>
public sealed record ChatUploadLinkDto(
    string UploadUrl,
    DateTimeOffset ExpiresAt,
    Guid? TenantId,
    string? PurposeHint,
    string? ExpiresAtLocal = null,
    int ExpiresInMinutes = 60);

/// <summary>
/// Omogućava pozadinskim worker servisima (BackgroundService) da izvršavaju poslove u tačnom
/// sigurnosnom i RLS kontekstu korisnika koji je pokrenuo posao, bez slabljenja izolacije.
/// </summary>
public interface IBackgroundExecutionContext
{
    IDisposable BeginScope(
        Guid userId,
        string email,
        string fullName,
        IReadOnlySet<string> permissions,
        IReadOnlySet<Guid> allowedTenantIds,
        string? correlationId = null);
}

/// <summary>
/// Centralni privremeni sandučić za fajlove (Excel, CSV, XML, PDF) učitane kroz AI asistent ili vanjski MCP chat.
/// Svaki modul čita fajl isključivo preko ovog ugovora (stroga izolacija po vlasniku i firmi).
/// </summary>
public interface IPlatformFileInbox
{
    Task<ChatUploadedFileInfo> SaveFileAsync(
        Guid? tenantId,
        Guid? chatSessionId,
        string fileName,
        string contentType,
        Stream content,
        CancellationToken ct = default);

    Task<IReadOnlyList<ChatUploadedFileInfo>> ListMyFilesAsync(
        Guid? tenantId = null,
        Guid? chatSessionId = null,
        CancellationToken ct = default);

    Task<ChatUploadedFileContent> OpenReadAsync(
        Guid fileId,
        Guid? expectedTenantId = null,
        CancellationToken ct = default);

    Task MarkProcessedAsync(Guid fileId, string summary, CancellationToken ct = default);
    Task DeleteAsync(Guid fileId, CancellationToken ct = default);

    Task<ChatUploadLinkDto> CreateUploadLinkAsync(
        Guid? tenantId,
        string? purposeHint,
        string baseUrl,
        CancellationToken ct = default);
}
