export const CorePermissions = {
  TenantsAssignedRead: 'tenants.assigned.read',
  TenantsAssignedWrite: 'tenants.assigned.write',
  TenantsAllRead: 'tenants.all.read',
  TenantsAllWrite: 'tenants.all.write',

  PartnersAssignedRead: 'partners.assigned.read',
  PartnersAssignedWrite: 'partners.assigned.write',
  PartnersAllRead: 'partners.all.read',
  PartnersAllWrite: 'partners.all.write',

  AccountsAssignedRead: 'accounts.assigned.read',
  AccountsAssignedWrite: 'accounts.assigned.write',
  AccountsAllRead: 'accounts.all.read',
  AccountsAllWrite: 'accounts.all.write',

  RegulatoryAllRead: 'regulatory.all.read',
  RegulatoryAllWrite: 'regulatory.all.write',

  ModulesAssignedRead: 'modules.assigned.read',
  ModulesAllManage: 'modules.all.manage',

  AdminUsersRead: 'admin.users.read',
  AdminUsersWrite: 'admin.users.write',
  AdminOwnUsersRead: 'admin.own_users.read',
  AdminOwnUsersWrite: 'admin.own_users.write',
  AdminRolesRead: 'admin.roles.read',
  AdminRolesWrite: 'admin.roles.write',

  AuditAllRead: 'audit.all.read',
  McpUse: 'mcp.use'
} as const;
