using BizTools.Core.Application.Abstractions;
using BizTools.Core.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Infrastructure.Persistence;

/// <summary>
/// Centralni EF Core kontekst platformske jezgre u izolovanoj PostgreSQL shemi 'core'.
/// </summary>
public sealed class CoreDbContext(DbContextOptions<CoreDbContext> options)
    : IdentityDbContext<AppUser, AppRole, Guid>(options), ICoreDbContext
{
    public const string Schema = "core";

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<UserTenantAccess> UserTenantAccesses => Set<UserTenantAccess>();
    public DbSet<TenantModuleEntitlement> TenantModuleEntitlements => Set<TenantModuleEntitlement>();
    public DbSet<Partner> Partners => Set<Partner>();
    public DbSet<PartnerBankAccount> PartnerBankAccounts => Set<PartnerBankAccount>();
    public DbSet<ChartOfAccountsTemplate> ChartOfAccountsTemplates => Set<ChartOfAccountsTemplate>();
    public DbSet<CompanyAccount> CompanyAccounts => Set<CompanyAccount>();
    public DbSet<RegulatoryRate> RegulatoryRates => Set<RegulatoryRate>();
    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserPermissionOverride> UserPermissionOverrides => Set<UserPermissionOverride>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<McpToken> McpTokens => Set<McpToken>();
    public DbSet<McpCallLog> McpCallLogs => Set<McpCallLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<McpOAuthClient> McpOAuthClients => Set<McpOAuthClient>();
    public DbSet<McpOAuthAuthorizationCode> McpOAuthAuthorizationCodes => Set<McpOAuthAuthorizationCode>();
    public DbSet<McpOAuthRefreshToken> McpOAuthRefreshTokens => Set<McpOAuthRefreshToken>();
    public DbSet<AiPlatformSetting> AiPlatformSettings => Set<AiPlatformSetting>();
    public DbSet<TenantAiSetting> TenantAiSettings => Set<TenantAiSetting>();
    public DbSet<AiChatSession> AiChatSessions => Set<AiChatSession>();
    public DbSet<AiChatMessage> AiChatMessages => Set<AiChatMessage>();
    public DbSet<ChatUploadedFile> ChatUploadedFiles => Set<ChatUploadedFile>();
    public DbSet<ChatUploadToken> ChatUploadTokens => Set<ChatUploadToken>();
    public DbSet<AiChatPendingAction> AiChatPendingActions => Set<AiChatPendingAction>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);

        // Identity tabele u 'core' shemi
        builder.Entity<AppUser>(b =>
        {
            b.ToTable("users");
            b.Property(u => u.FullName).HasMaxLength(200).IsRequired();
            b.HasIndex(u => u.CreatedByUserId);
        });
        builder.Entity<AppRole>(b =>
        {
            b.ToTable("roles");
            b.Property(r => r.Description).HasMaxLength(500);
        });
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");

        builder.Entity<RolePermission>(b =>
        {
            b.ToTable("role_permissions");
            b.HasKey(x => new { x.RoleId, x.Permission });
            b.Property(x => x.Permission).HasMaxLength(120);
            b.HasOne(x => x.Role)
                .WithMany(r => r.RolePermissions)
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserPermissionOverride>(b =>
        {
            b.ToTable("user_permission_overrides");
            b.HasKey(x => new { x.UserId, x.Permission });
            b.Property(x => x.Permission).HasMaxLength(120);
            b.HasOne(x => x.User)
                .WithMany(u => u.PermissionOverrides)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Tenant>(b =>
        {
            b.ToTable("tenants");
            b.HasKey(t => t.Id);
            b.Property(t => t.Code).HasMaxLength(32).IsRequired();
            b.Property(t => t.Name).HasMaxLength(200).IsRequired();
            b.Property(t => t.TaxIdJib).HasMaxLength(20).IsRequired();
            b.Property(t => t.Currency).HasMaxLength(8).IsRequired();
            b.Property(t => t.Address).HasMaxLength(300);
            b.Property(t => t.City).HasMaxLength(100);
            b.Property(t => t.RegistrationNumberMb).HasMaxLength(32);
            b.Property(t => t.ActivityCodeKd).HasMaxLength(16);
            b.Property(t => t.Municipality).HasMaxLength(120);
            b.Property(t => t.DirectorName).HasMaxLength(160);
            b.Property(t => t.AccountantName).HasMaxLength(160);
            b.Property(t => t.AccountantLicenseNumber).HasMaxLength(64);
            b.Property(t => t.BankAccountNumber).HasMaxLength(64);
            b.Property(t => t.InternalNotes).HasMaxLength(2000);
            b.HasIndex(t => t.Code).IsUnique();
        });

        builder.Entity<UserTenantAccess>(b =>
        {
            b.ToTable("user_tenant_accesses");
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.UserId, x.TenantId }).IsUnique();
            b.HasOne(x => x.User).WithMany(u => u.TenantAccesses).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Tenant).WithMany(t => t.UserAccesses).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TenantModuleEntitlement>(b =>
        {
            b.ToTable("tenant_module_entitlements");
            b.HasKey(x => x.Id);
            b.Property(x => x.ModuleKey).HasMaxLength(64).IsRequired();
            b.HasIndex(x => new { x.TenantId, x.ModuleKey }).IsUnique();
            b.HasOne(x => x.Tenant).WithMany(t => t.ModuleEntitlements).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Partner>(b =>
        {
            b.ToTable("partners");
            b.HasKey(p => p.Id);
            b.Property(p => p.Code).HasMaxLength(32).IsRequired();
            b.Property(p => p.Name).HasMaxLength(200).IsRequired();
            b.Property(p => p.TaxIdJib).HasMaxLength(20);
            b.Property(p => p.VatNumber).HasMaxLength(20);
            b.Property(p => p.Address).HasMaxLength(300);
            b.Property(p => p.City).HasMaxLength(100);
            b.Property(p => p.Country).HasMaxLength(80);
            b.Property(p => p.Email).HasMaxLength(200);
            b.Property(p => p.Phone).HasMaxLength(64);
            b.Property(p => p.ExternalErpCode).HasMaxLength(64);
            b.Property(p => p.InternalNotes).HasMaxLength(2000);
            b.HasIndex(p => new { p.TenantId, p.Code }).IsUnique();
            b.HasIndex(p => new { p.TenantId, p.TaxIdJib })
                .IsUnique()
                .HasFilter("\"TaxIdJib\" IS NOT NULL AND \"TaxIdJib\" <> ''");
            b.HasOne(p => p.Tenant).WithMany(t => t.Partners).HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<PartnerBankAccount>(b =>
        {
            b.ToTable("partner_bank_accounts");
            b.HasKey(x => x.Id);
            b.Property(x => x.BankName).HasMaxLength(160).IsRequired();
            b.Property(x => x.AccountNumber).HasMaxLength(64).IsRequired();
            b.Property(x => x.Iban).HasMaxLength(40);
            b.Property(x => x.Swift).HasMaxLength(20);
            b.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            b.HasIndex(x => new { x.TenantId, x.PartnerId });
            b.HasOne(x => x.Partner).WithMany(p => p.BankAccounts).HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ChartOfAccountsTemplate>(b =>
        {
            b.ToTable("chart_of_accounts_templates");
            b.HasKey(x => x.Id);
            b.Property(x => x.AccountCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(250).IsRequired();
            b.Property(x => x.GroupCode).HasMaxLength(10).IsRequired();
            b.HasIndex(x => new { x.Jurisdiction, x.AccountCode }).IsUnique();
        });

        builder.Entity<CompanyAccount>(b =>
        {
            b.ToTable("company_accounts");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(250).IsRequired();
            b.Property(x => x.GroupCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.ParentCode).HasMaxLength(20);
            b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            b.HasOne(x => x.Tenant).WithMany(t => t.Accounts).HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RegulatoryRate>(b =>
        {
            b.ToTable("regulatory_rates");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(64).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.RatePct).HasPrecision(18, 6);
            b.Property(x => x.FixedAmount).HasPrecision(18, 2);
            b.Property(x => x.LegalBasis).HasMaxLength(500).IsRequired();
            b.HasIndex(x => new { x.Jurisdiction, x.Category, x.EffectiveFrom });
        });

        builder.Entity<PublicHoliday>(b =>
        {
            b.ToTable("public_holidays");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.HasIndex(x => x.Date);
        });

        builder.Entity<AuditLog>(b =>
        {
            b.ToTable("audit_logs");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserEmail).HasMaxLength(256).IsRequired();
            b.Property(x => x.ModuleKey).HasMaxLength(64).IsRequired();
            b.Property(x => x.Action).HasMaxLength(120).IsRequired();
            b.Property(x => x.EntityType).HasMaxLength(120).IsRequired();
            b.Property(x => x.EntityId).HasMaxLength(120);
            b.Property(x => x.Summary).HasMaxLength(1000).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(1000);
            b.Property(x => x.CorrelationId).HasMaxLength(100).IsRequired();
            b.HasIndex(x => x.OccurredAt);
            b.HasIndex(x => new { x.TenantId, x.OccurredAt });
        });

        builder.Entity<McpToken>(b =>
        {
            b.ToTable("mcp_tokens");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(120).IsRequired();
            b.Property(x => x.TokenPrefix).HasMaxLength(32).IsRequired();
            b.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.HasOne(x => x.User).WithMany(u => u.McpTokens).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<McpCallLog>(b =>
        {
            b.ToTable("mcp_call_logs");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserEmail).HasMaxLength(256).IsRequired();
            b.Property(x => x.TokenName).HasMaxLength(120);
            b.Property(x => x.ToolName).HasMaxLength(120).IsRequired();
            b.Property(x => x.ArgumentsJson).HasMaxLength(4000).IsRequired();
            b.Property(x => x.Outcome).HasMaxLength(120).IsRequired();
            b.Property(x => x.CorrelationId).HasMaxLength(100).IsRequired();
            b.HasIndex(x => x.CalledAt);
        });

        builder.Entity<Notification>(b =>
        {
            b.ToTable("notifications");
            b.HasKey(x => x.Id);
            b.Property(x => x.ModuleKey).HasMaxLength(64).IsRequired();
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.Property(x => x.Message).HasMaxLength(1000).IsRequired();
            b.Property(x => x.LinkUrl).HasMaxLength(300);
            b.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });
        });

        builder.Entity<McpOAuthClient>(b =>
        {
            b.ToTable("mcp_oauth_clients");
            b.HasKey(x => x.ClientId);
            b.Property(x => x.ClientId).HasMaxLength(512);
            b.Property(x => x.ClientName).HasMaxLength(200).IsRequired();
            b.Property(x => x.ClientSecretHash).HasMaxLength(128);
            b.Property(x => x.RedirectUrisJson).HasMaxLength(4000).IsRequired();
        });

        builder.Entity<McpOAuthAuthorizationCode>(b =>
        {
            b.ToTable("mcp_oauth_codes");
            b.HasKey(x => x.Id);
            b.Property(x => x.CodeHash).HasMaxLength(128).IsRequired();
            b.Property(x => x.ClientId).HasMaxLength(512).IsRequired();
            b.Property(x => x.RedirectUri).HasMaxLength(1000).IsRequired();
            b.Property(x => x.CodeChallenge).HasMaxLength(256).IsRequired();
            b.Property(x => x.CodeChallengeMethod).HasMaxLength(16).IsRequired();
            b.Property(x => x.Scope).HasMaxLength(256).IsRequired();
            b.Property(x => x.Resource).HasMaxLength(512);
            b.HasIndex(x => x.CodeHash).IsUnique();
            b.HasIndex(x => x.ExpiresAt);
        });

        builder.Entity<McpOAuthRefreshToken>(b =>
        {
            b.ToTable("mcp_oauth_refresh_tokens");
            b.HasKey(x => x.Id);
            b.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            b.Property(x => x.ClientId).HasMaxLength(512).IsRequired();
            b.Property(x => x.ClientName).HasMaxLength(200).IsRequired();
            b.Property(x => x.Scope).HasMaxLength(256).IsRequired();
            b.Property(x => x.Resource).HasMaxLength(512);
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.HasIndex(x => new { x.UserId, x.ClientId });
        });

        builder.Entity<AiPlatformSetting>(b =>
        {
            b.ToTable("ai_platform_settings");
            b.HasKey(x => x.Key);
            b.Property(x => x.Key).HasMaxLength(64);
            b.Property(x => x.Provider).HasMaxLength(32).IsRequired();
            b.Property(x => x.EncryptedApiKey).HasMaxLength(4000);
            b.Property(x => x.ApiKeyLast4).HasMaxLength(16);
            b.Property(x => x.Model).HasMaxLength(120);
            b.Property(x => x.BaseUrl).HasMaxLength(512);
            b.Property(x => x.UpdatedByEmail).HasMaxLength(256);
        });

        builder.Entity<TenantAiSetting>(b =>
        {
            b.ToTable("tenant_ai_settings");
            b.HasKey(x => x.TenantId);
            b.Property(x => x.Provider).HasMaxLength(32).IsRequired();
            b.Property(x => x.EncryptedApiKey).HasMaxLength(4000);
            b.Property(x => x.ApiKeyLast4).HasMaxLength(16);
            b.Property(x => x.Model).HasMaxLength(120);
            b.Property(x => x.BaseUrl).HasMaxLength(512);
            b.Property(x => x.UpdatedByEmail).HasMaxLength(256);
            b.HasOne(x => x.Tenant)
                .WithOne()
                .HasForeignKey<TenantAiSetting>(x => x.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AiChatSession>(b =>
        {
            b.ToTable("ai_chat_sessions");
            b.HasKey(x => x.Id);
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.HasIndex(x => new { x.UserId, x.UpdatedAt });
        });

        builder.Entity<AiChatMessage>(b =>
        {
            b.ToTable("ai_chat_messages");
            b.HasKey(x => x.Id);
            b.Property(x => x.Role).HasMaxLength(32).IsRequired();
            b.Property(x => x.Content).IsRequired();
            b.Property(x => x.ToolsUsedJson).HasMaxLength(4000);
            b.Property(x => x.Provider).HasMaxLength(32);
            b.Property(x => x.Model).HasMaxLength(120);
            b.HasIndex(x => new { x.SessionId, x.CreatedAt });
            b.HasOne(x => x.Session)
                .WithMany(s => s.Messages)
                .HasForeignKey(x => x.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ChatUploadedFile>(b =>
        {
            b.ToTable("chat_uploaded_files");
            b.HasKey(x => x.Id);
            b.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            b.Property(x => x.ContentType).HasMaxLength(160).IsRequired();
            b.Property(x => x.ProcessingSummary).HasMaxLength(500);
            b.HasIndex(x => new { x.OwnerUserId, x.UploadedAt });
            b.HasIndex(x => x.ChatSessionId);
            b.HasIndex(x => x.ExpiresAt);
        });

        builder.Entity<ChatUploadToken>(b =>
        {
            b.ToTable("chat_upload_tokens");
            b.HasKey(x => x.Id);
            b.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            b.Property(x => x.PurposeHint).HasMaxLength(300);
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.HasIndex(x => x.ExpiresAt);
        });

        builder.Entity<AiChatPendingAction>(b =>
        {
            b.ToTable("ai_chat_pending_actions");
            b.HasKey(x => x.Id);
            b.Property(x => x.ToolName).HasMaxLength(120).IsRequired();
            b.Property(x => x.ToolTitle).HasMaxLength(200).IsRequired();
            b.Property(x => x.ArgumentsJson).IsRequired();
            b.Property(x => x.Summary).HasMaxLength(1000).IsRequired();
            b.Property(x => x.Status).HasMaxLength(32).IsRequired();
            b.HasIndex(x => new { x.SessionId, x.CreatedAt });
            b.HasIndex(x => new { x.UserId, x.Status });
            b.HasOne(x => x.Session)
                .WithMany()
                .HasForeignKey(x => x.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
