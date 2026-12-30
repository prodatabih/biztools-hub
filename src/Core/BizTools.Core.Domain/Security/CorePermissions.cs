namespace BizTools.Core.Domain.Security;

/// <summary>
/// Centralne permisije platformske jezgre (konvencija: oblast.opseg.radnja).
/// Moduli dodaju svoje permisije putem IBizToolsModule.Permissions, a sve se objedinjuje u PermissionRegistry.
/// </summary>
public static class CorePermissions
{
    public const string ClaimType = "permission";
    public const string AllowedTenantClaimType = "allowed_tenant";

    // Firme (Tenants)
    public const string TenantsAssignedRead = "tenants.assigned.read";
    public const string TenantsAssignedWrite = "tenants.assigned.write";
    public const string TenantsAllRead = "tenants.all.read";
    public const string TenantsAllWrite = "tenants.all.write";

    // Poslovni partneri (Partners)
    public const string PartnersAssignedRead = "partners.assigned.read";
    public const string PartnersAssignedWrite = "partners.assigned.write";
    public const string PartnersAllRead = "partners.all.read";
    public const string PartnersAllWrite = "partners.all.write";

    // Analitički kontni plan firme (Company Accounts)
    public const string AccountsAssignedRead = "accounts.assigned.read";
    public const string AccountsAssignedWrite = "accounts.assigned.write";
    public const string AccountsAllRead = "accounts.all.read";
    public const string AccountsAllWrite = "accounts.all.write";

    // Globalni regulatorni registri (stope, praznici, zakonski kontni okviri)
    public const string RegulatoryAllRead = "regulatory.all.read";
    public const string RegulatoryAllWrite = "regulatory.all.write";

    // Upravljanje modulima po firmi (Module Entitlements)
    public const string ModulesAssignedRead = "modules.assigned.read";
    public const string ModulesAllManage = "modules.all.manage";

    // Administracija korisnika i uloga (RBAC)
    public const string AdminUsersRead = "admin.users.read";
    public const string AdminUsersWrite = "admin.users.write";
    public const string AdminOwnUsersRead = "admin.own_users.read";
    public const string AdminOwnUsersWrite = "admin.own_users.write";
    public const string AdminRolesRead = "admin.roles.read";
    public const string AdminRolesWrite = "admin.roles.write";

    // Revizorski trag i MCP log
    public const string AuditAllRead = "audit.all.read";

    // Pristup iz chata (MCP)
    public const string McpUse = "mcp.use";

    public static readonly IReadOnlyList<string> All =
    [
        TenantsAssignedRead,
        TenantsAssignedWrite,
        TenantsAllRead,
        TenantsAllWrite,
        PartnersAssignedRead,
        PartnersAssignedWrite,
        PartnersAllRead,
        PartnersAllWrite,
        AccountsAssignedRead,
        AccountsAssignedWrite,
        AccountsAllRead,
        AccountsAllWrite,
        RegulatoryAllRead,
        RegulatoryAllWrite,
        ModulesAssignedRead,
        ModulesAllManage,
        AdminUsersRead,
        AdminUsersWrite,
        AdminOwnUsersRead,
        AdminOwnUsersWrite,
        AdminRolesRead,
        AdminRolesWrite,
        AuditAllRead,
        McpUse
    ];

    public static readonly IReadOnlyList<string> AllReadOnly =
    [
        TenantsAssignedRead,
        PartnersAssignedRead,
        AccountsAssignedRead,
        RegulatoryAllRead,
        ModulesAssignedRead,
        McpUse
    ];
}
