using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Mcp;

namespace BizTools.Core.Application.Dtos;

// --- Tenants & Modules ---

public sealed record TenantModuleStatusDto(
    string ModuleKey,
    string DisplayName,
    string Description,
    bool IsPublicAvailable,
    bool IsEnabled);

public sealed record TenantSummaryDto(
    Guid Id,
    string Code,
    string Name,
    string TaxIdJib,
    Jurisdiction Jurisdiction,
    EntitySizeCategory SizeCategory,
    bool IsVatPayer,
    string Currency,
    string? City,
    bool IsVip,
    bool IsActive,
    IReadOnlyList<string> EnabledModules);

public sealed record TenantDetailDto(
    Guid Id,
    string Code,
    string Name,
    string TaxIdJib,
    Jurisdiction Jurisdiction,
    EntitySizeCategory SizeCategory,
    bool IsVatPayer,
    string Currency,
    string? Address,
    string? City,
    bool IsVip,
    bool IsActive,
    [property: NotForChat] string? InternalNotes,
    DateTimeOffset CreatedAt,
    IReadOnlyList<TenantModuleStatusDto> Modules,
    string? RegistrationNumberMb = null,
    string? ActivityCodeKd = null,
    string? Municipality = null,
    string? DirectorName = null,
    string? AccountantName = null,
    string? AccountantLicenseNumber = null,
    string? BankAccountNumber = null);

public sealed record SaveTenantRequest(
    string Code,
    string Name,
    string TaxIdJib,
    Jurisdiction Jurisdiction,
    EntitySizeCategory SizeCategory = EntitySizeCategory.Small,
    bool IsVatPayer = true,
    string Currency = "BAM",
    string? Address = null,
    string? City = null,
    bool IsVip = false,
    bool IsActive = true,
    string? InternalNotes = null,
    string? RegistrationNumberMb = null,
    string? ActivityCodeKd = null,
    string? Municipality = null,
    string? DirectorName = null,
    string? AccountantName = null,
    string? AccountantLicenseNumber = null,
    string? BankAccountNumber = null);

public sealed record UpdateTenantModuleRequest(
    string ModuleKey,
    bool IsEnabled,
    string? Reason = null);

// --- Regulatory ---

public sealed record SaveRegulatoryRateRequest(
    Jurisdiction Jurisdiction,
    RegulatoryRateCategory Category,
    string Code,
    string Name,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    decimal? RatePct,
    decimal? FixedAmount,
    string LegalBasis);

public sealed record SavePublicHolidayRequest(
    DateOnly Date,
    string Name,
    Jurisdiction? Jurisdiction);

// --- Admin (Users, Roles, Tenant Assignments) ---

public sealed record UserTenantAssignmentDto(
    Guid TenantId,
    string TenantCode,
    string TenantName,
    TenantAccessLevel AccessLevel,
    int? AllowedFiscalYear);

public sealed record UserPermissionOverrideDto(
    string Permission,
    bool IsGranted);

public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string FullName,
    bool IsActive,
    bool MustChangePassword,
    bool IsLinkedToProfile,
    int MaxTenantsAllowed,
    bool EmailNotificationsEnabled,
    DateTimeOffset CreatedAt,
    IReadOnlyList<string> Roles,
    IReadOnlyList<UserPermissionOverrideDto> PermissionOverrides,
    IReadOnlyList<UserTenantAssignmentDto> TenantAssignments);

public sealed record CreateAdminUserRequest(
    string Email,
    string FullName,
    string TemporaryPassword,
    IReadOnlyList<string> Roles,
    int MaxTenantsAllowed = 5);

public sealed record UpdateAdminUserRequest(
    string FullName,
    bool IsActive,
    bool MustChangePassword,
    int MaxTenantsAllowed,
    IReadOnlyList<string> Roles,
    IReadOnlyList<UserPermissionOverrideDto> PermissionOverrides);

public sealed record AssignUserTenantRequest(
    Guid TenantId,
    TenantAccessLevel AccessLevel = TenantAccessLevel.Full,
    int? AllowedFiscalYear = null);

public sealed record RoleDto(
    Guid Id,
    string Name,
    string Description,
    bool IsSystem,
    IReadOnlyList<string> Permissions);

public sealed record SaveRoleRequest(
    string Name,
    string Description,
    IReadOnlyList<string> Permissions);

// --- Audit, MCP, Notifications, Dashboard ---

public sealed record AuditLogDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    Guid? UserId,
    string UserEmail,
    Guid? TenantId,
    string ModuleKey,
    string Action,
    string EntityType,
    string? EntityId,
    string Summary,
    string? Reason,
    string CorrelationId);

public sealed record AuditLogFilter(
    Guid? TenantId = null,
    string? ModuleKey = null,
    string? Action = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int Limit = 200);

public sealed record McpTokenDto(
    Guid Id,
    Guid UserId,
    string UserEmail,
    string Name,
    string TokenPrefix,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt,
    DateTimeOffset? LastUsedAt,
    string Status); // aktivan | opozvan | istekao

public sealed record CreatedMcpTokenDto(
    McpTokenDto Token,
    string PlaintextToken);

public sealed record McpCallLogDto(
    Guid Id,
    DateTimeOffset CalledAt,
    Guid UserId,
    string UserEmail,
    string? TokenName,
    string ToolName,
    string ArgumentsJson,
    int DurationMs,
    int RowCount,
    string Outcome,
    string CorrelationId);

public sealed record McpCallLogFilter(
    string? ToolName = null,
    string? UserEmail = null,
    string? Outcome = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int Limit = 200);

public sealed record NotificationDto(
    Guid Id,
    Guid? TenantId,
    string ModuleKey,
    string Title,
    string Message,
    NotificationSeverity Severity,
    string? LinkUrl,
    bool IsRead,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

public sealed record QuickActionDto(
    string Key,
    string Label,
    string Description,
    string RouteUrl,
    string ModuleKey);

public sealed record DashboardSummaryDto(
    Guid? TenantId,
    string? TenantName,
    int TotalTenants,
    int ActivePartners,
    int CompanyAccountsCount,
    int UnreadNotifications,
    IReadOnlyList<string> EnabledModules,
    IReadOnlyList<BizTools.Core.Contracts.Integration.DashboardWidgetDto> Widgets,
    IReadOnlyList<QuickActionDto> QuickActions);
