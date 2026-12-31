using BizTools.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Application.Abstractions;

/// <summary>
/// Aplikacijska apstrakcija CoreDbContext-a (shema core).
/// </summary>
public interface ICoreDbContext
{
    DbSet<AppUser> Users { get; }
    DbSet<Tenant> Tenants { get; }
    DbSet<UserTenantAccess> UserTenantAccesses { get; }
    DbSet<TenantModuleEntitlement> TenantModuleEntitlements { get; }
    DbSet<Partner> Partners { get; }
    DbSet<PartnerBankAccount> PartnerBankAccounts { get; }
    DbSet<ChartOfAccountsTemplate> ChartOfAccountsTemplates { get; }
    DbSet<CompanyAccount> CompanyAccounts { get; }
    DbSet<RegulatoryRate> RegulatoryRates { get; }
    DbSet<PublicHoliday> PublicHolidays { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<UserPermissionOverride> UserPermissionOverrides { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<McpToken> McpTokens { get; }
    DbSet<McpCallLog> McpCallLogs { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<McpOAuthClient> McpOAuthClients { get; }
    DbSet<McpOAuthAuthorizationCode> McpOAuthAuthorizationCodes { get; }
    DbSet<McpOAuthRefreshToken> McpOAuthRefreshTokens { get; }
    DbSet<AiPlatformSetting> AiPlatformSettings { get; }
    DbSet<TenantAiSetting> TenantAiSettings { get; }
    DbSet<AiChatSession> AiChatSessions { get; }
    DbSet<AiChatMessage> AiChatMessages { get; }
    DbSet<ChatUploadedFile> ChatUploadedFiles { get; }
    DbSet<ChatUploadToken> ChatUploadTokens { get; }
    DbSet<AiChatPendingAction> AiChatPendingActions { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Kontrolisani RLS bypass scope isključivo za sistemske operacije (kreiranje novog tenanta, seed, migracije).
/// </summary>
public interface IRlsBypassAccessor
{
    IDisposable BeginBypass();
    bool IsBypassActive { get; }
}
