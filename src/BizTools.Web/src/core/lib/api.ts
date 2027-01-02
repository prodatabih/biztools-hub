export interface ProblemDetails {
  status?: number;
  title?: string;
  detail?: string;
  code?: string;
  correlationId?: string;
}

export class ApiError extends Error {
  status: number;
  code: string;
  correlationId: string;

  constructor(status: number, message: string, code = 'unknown', correlationId = '') {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.correlationId = correlationId;
  }
}

let onSessionExpired: (() => void) | null = null;

export function registerSessionExpiredHandler(handler: () => void) {
  onSessionExpired = handler;
}

export async function apiRequest<T>(
  url: string,
  options: RequestInit = {},
  opts?: { suppressAuthRedirect?: boolean }
): Promise<T> {
  const headers = new Headers(options.headers);
  if (options.body && !(options.body instanceof FormData) && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }

  const response = await fetch(url, {
    ...options,
    credentials: 'same-origin',
    headers
  });

  const correlationId = response.headers.get('X-Correlation-Id') ?? '';

  if (response.status === 204) {
    return undefined as T;
  }

  const contentType = response.headers.get('Content-Type') ?? '';
  const isJson = contentType.includes('json');
  const payload = isJson ? await response.json().catch(() => null) : null;

  if (!response.ok) {
    if (response.status === 401 && !opts?.suppressAuthRedirect && onSessionExpired) {
      onSessionExpired();
    }
    const problem = payload as ProblemDetails | null;
    const message =
      problem?.detail ||
      problem?.title ||
      (response.status === 401
        ? 'Sesija je istekla — prijavite se ponovo.'
        : response.status === 403
          ? 'Nemate dozvolu za ovu radnju.'
          : response.status === 404
            ? 'Traženi zapis nije pronađen.'
            : 'Došlo je do greške pri komunikaciji sa serverom.');

    throw new ApiError(
      response.status,
      message,
      problem?.code ?? `http.${response.status}`,
      problem?.correlationId ?? correlationId
    );
  }

  return payload as T;
}

// --- Shared Core Types ---

export type Jurisdiction = 'FBiH' | 'RS' | 'BrckoDistrikt';
export type EntitySizeCategory = 'Micro' | 'Small' | 'Medium' | 'Large';
export type TenantAccessLevel = 'ReadOnly' | 'Full';
export type AccountNaturalSide = 'Debit' | 'Credit';
export type AccountCategory = 'Asset' | 'Liability' | 'Equity' | 'Revenue' | 'Expense' | 'OffBalance';
export type RegulatoryRateCategory = 'StatutoryInterest' | 'Vat' | 'PayrollContribution' | 'IncomeTax' | 'Other';
export type NotificationSeverity = 'Info' | 'Success' | 'Warning' | 'Error';

export interface AuthUser {
  id: string;
  email: string;
  fullName: string;
  mustChangePassword: boolean;
  isLinkedToProfile: boolean;
  maxTenantsAllowed: number;
  permissions: string[];
  allowedTenantIds: string[];
}

export interface ModuleDescriptor {
  moduleKey: string;
  displayName: string;
  description: string;
  isPublicAvailable: boolean;
  defaultEnabledForNewTenants: boolean;
  permissions: string[];
}

export interface TenantModuleStatus {
  moduleKey: string;
  displayName: string;
  description: string;
  isPublicAvailable: boolean;
  isEnabled: boolean;
}

export interface TenantSummary {
  id: string;
  code: string;
  name: string;
  taxIdJib: string;
  jurisdiction: Jurisdiction;
  sizeCategory: EntitySizeCategory;
  isVatPayer: boolean;
  currency: string;
  city?: string | null;
  isVip: boolean;
  isActive: boolean;
  enabledModules: string[];
}

export interface TenantDetail {
  id: string;
  code: string;
  name: string;
  taxIdJib: string;
  jurisdiction: Jurisdiction;
  sizeCategory: EntitySizeCategory;
  isVatPayer: boolean;
  currency: string;
  address?: string | null;
  city?: string | null;
  registrationNumberMb?: string | null;
  activityCodeKd?: string | null;
  municipality?: string | null;
  directorName?: string | null;
  accountantName?: string | null;
  accountantLicenseNumber?: string | null;
  bankAccountNumber?: string | null;
  isVip: boolean;
  isActive: boolean;
  internalNotes?: string | null;
  createdAt: string;
  modules: TenantModuleStatus[];
}

export interface PartnerBankAccount {
  id: string;
  bankName: string;
  accountNumber: string;
  iban?: string | null;
  swift?: string | null;
  currency: string;
  isPrimary: boolean;
  isActive: boolean;
}

export interface PartnerSummary {
  id: string;
  tenantId: string;
  code: string;
  name: string;
  taxIdJib?: string | null;
  vatNumber?: string | null;
  isCustomer: boolean;
  isSupplier: boolean;
  isBank: boolean;
  isInstitution: boolean;
  city?: string | null;
  country?: string | null;
  defaultPaymentTermsDays?: number | null;
  externalErpCode?: string | null;
  isActive: boolean;
}

export interface PartnerDetail extends PartnerSummary {
  address?: string | null;
  email?: string | null;
  phone?: string | null;
  internalNotes?: string | null;
  createdAt: string;
  bankAccounts: PartnerBankAccount[];
}

export interface CompanyAccount {
  id: string;
  tenantId: string;
  code: string;
  name: string;
  classDigit: number;
  groupCode: string;
  parentCode?: string | null;
  naturalSide: AccountNaturalSide;
  category: AccountCategory;
  isSynthetic: boolean;
  isFromTemplate: boolean;
  isActive: boolean;
}

export interface RegulatoryRate {
  id: string;
  jurisdiction: Jurisdiction;
  category: RegulatoryRateCategory;
  code: string;
  name: string;
  effectiveFrom: string;
  effectiveTo?: string | null;
  ratePct?: number | null;
  fixedAmount?: number | null;
  legalBasis: string;
  isSystem: boolean;
}

export interface PublicHoliday {
  id: string;
  date: string;
  name: string;
  jurisdiction?: Jurisdiction | null;
  isSystem: boolean;
}

export interface ChartOfAccountsTemplate {
  id: string;
  jurisdiction: Jurisdiction;
  accountCode: string;
  name: string;
  classDigit: number;
  groupCode: string;
  naturalSide: AccountNaturalSide;
  category: AccountCategory;
}

export interface DashboardSummary {
  tenantId?: string | null;
  tenantName?: string | null;
  totalTenants: number;
  activePartners: number;
  companyAccountsCount: number;
  unreadNotifications: number;
  enabledModules: string[];
  widgets: {
    moduleKey: string;
    widgetKey: string;
    title: string;
    subtitle?: string | null;
    sortOrder: number;
    linkUrl?: string | null;
    linkLabel?: string | null;
    metrics: { label: string; value: string; tone: string }[];
  }[];
  quickActions: {
    key: string;
    label: string;
    description: string;
    routeUrl: string;
    moduleKey: string;
  }[];
}

export interface NotificationItem {
  id: string;
  tenantId?: string | null;
  moduleKey: string;
  title: string;
  message: string;
  severity: NotificationSeverity;
  linkUrl?: string | null;
  isRead: boolean;
  createdAt: string;
  readAt?: string | null;
}

export interface SearchHit {
  moduleKey: string;
  entityType: string;
  entityId: string;
  title: string;
  subtitle?: string | null;
  routeUrl: string;
}

export interface AdminUser {
  id: string;
  email: string;
  fullName: string;
  isActive: boolean;
  mustChangePassword: boolean;
  isLinkedToProfile: boolean;
  maxTenantsAllowed: number;
  emailNotificationsEnabled: boolean;
  createdAt: string;
  roles: string[];
  permissionOverrides: { permission: string; isGranted: boolean }[];
  tenantAssignments: {
    tenantId: string;
    tenantCode: string;
    tenantName: string;
    accessLevel: TenantAccessLevel;
    allowedFiscalYear?: number | null;
  }[];
}

export interface RoleItem {
  id: string;
  name: string;
  description: string;
  isSystem: boolean;
  permissions: string[];
}

export interface AuditLogItem {
  id: string;
  occurredAt: string;
  userId?: string | null;
  userEmail: string;
  tenantId?: string | null;
  moduleKey: string;
  action: string;
  entityType: string;
  entityId?: string | null;
  summary: string;
  reason?: string | null;
  correlationId: string;
}

export interface McpTokenItem {
  id: string;
  userId: string;
  userEmail: string;
  name: string;
  tokenPrefix: string;
  createdAt: string;
  expiresAt: string;
  revokedAt?: string | null;
  lastUsedAt?: string | null;
  status: string;
}

export interface CreatedMcpToken {
  token: McpTokenItem;
  plaintextToken: string;
}

export interface AvailableMcpTool {
  name: string;
  title: string;
  description: string;
  readOnly: boolean;
  destructive: boolean;
}

export interface McpCallLogItem {
  id: string;
  calledAt: string;
  userId: string;
  userEmail: string;
  tokenName?: string | null;
  toolName: string;
  argumentsJson: string;
  durationMs: number;
  rowCount: number;
  outcome: string;
  correlationId: string;
}

export const coreApi = {
  // Auth
  me: () => apiRequest<AuthUser>('/api/v1/auth/me', {}, { suppressAuthRedirect: true }),
  login: (body: { email: string; password: string; rememberMe: boolean }) =>
    apiRequest<AuthUser>('/api/v1/auth/login', { method: 'POST', body: JSON.stringify(body) }, { suppressAuthRedirect: true }),
  register: (body: { email: string; fullName: string; password: string }) =>
    apiRequest<AuthUser>('/api/v1/auth/register', { method: 'POST', body: JSON.stringify(body) }, { suppressAuthRedirect: true }),
  logout: () => apiRequest<{ ok: boolean }>('/api/v1/auth/logout', { method: 'POST' }),
  changePassword: (body: { currentPassword: string; newPassword: string }) =>
    apiRequest<AuthUser>('/api/v1/auth/change-password', { method: 'POST', body: JSON.stringify(body) }),
  forgotPassword: (email: string) =>
    apiRequest<{ message: string }>('/api/v1/auth/forgot-password', { method: 'POST', body: JSON.stringify({ email }) }, { suppressAuthRedirect: true }),
  resetPassword: (body: { email: string; token: string; newPassword: string }) =>
    apiRequest<{ ok: boolean }>('/api/v1/auth/reset-password', { method: 'POST', body: JSON.stringify(body) }, { suppressAuthRedirect: true }),

  // Public
  publicModules: () => apiRequest<ModuleDescriptor[]>('/api/v1/public/modules', {}, { suppressAuthRedirect: true }),
  publicHolidays: (year?: number) =>
    apiRequest<PublicHoliday[]>(`/api/v1/public/holidays${year ? `?year=${year}` : ''}`, {}, { suppressAuthRedirect: true }),

  // Tenants & Modules
  listTenants: (includeInactive = false) =>
    apiRequest<TenantSummary[]>(`/api/v1/tenants?includeInactive=${includeInactive}`),
  getTenant: (id: string) => apiRequest<TenantDetail>(`/api/v1/tenants/${id}`),
  createTenant: (body: Record<string, unknown>) =>
    apiRequest<TenantDetail>('/api/v1/tenants', { method: 'POST', body: JSON.stringify(body) }),
  updateTenant: (id: string, body: Record<string, unknown>) =>
    apiRequest<TenantDetail>(`/api/v1/tenants/${id}`, { method: 'PUT', body: JSON.stringify(body) }),
  getTenantModules: (id: string) => apiRequest<TenantModuleStatus[]>(`/api/v1/tenants/${id}/modules`),
  setTenantModule: (id: string, body: { moduleKey: string; isEnabled: boolean; reason?: string }) =>
    apiRequest<TenantModuleStatus[]>(`/api/v1/tenants/${id}/modules`, { method: 'PUT', body: JSON.stringify(body) }),

  // Partners
  listPartners: (tenantId: string, params?: Record<string, string | boolean | undefined>) => {
    const qs = new URLSearchParams();
    if (params) {
      for (const [k, v] of Object.entries(params)) {
        if (v !== undefined && v !== '') qs.set(k, String(v));
      }
    }
    const query = qs.toString();
    return apiRequest<PartnerSummary[]>(`/api/v1/tenants/${tenantId}/partners${query ? `?${query}` : ''}`);
  },
  getPartner: (tenantId: string, partnerId: string) =>
    apiRequest<PartnerDetail>(`/api/v1/tenants/${tenantId}/partners/${partnerId}`),
  findPartnerByJib: (tenantId: string, jib: string) =>
    apiRequest<PartnerSummary | null>(`/api/v1/tenants/${tenantId}/partners/by-jib/${encodeURIComponent(jib)}`),
  createPartner: (tenantId: string, body: Record<string, unknown>) =>
    apiRequest<PartnerDetail>(`/api/v1/tenants/${tenantId}/partners`, { method: 'POST', body: JSON.stringify(body) }),
  updatePartner: (tenantId: string, partnerId: string, body: Record<string, unknown>) =>
    apiRequest<PartnerDetail>(`/api/v1/tenants/${tenantId}/partners/${partnerId}`, { method: 'PUT', body: JSON.stringify(body) }),
  deactivatePartner: (tenantId: string, partnerId: string) =>
    apiRequest<void>(`/api/v1/tenants/${tenantId}/partners/${partnerId}`, { method: 'DELETE' }),
  addPartnerBankAccount: (tenantId: string, partnerId: string, body: Record<string, unknown>) =>
    apiRequest<PartnerBankAccount>(`/api/v1/tenants/${tenantId}/partners/${partnerId}/bank-accounts`, { method: 'POST', body: JSON.stringify(body) }),
  removePartnerBankAccount: (tenantId: string, partnerId: string, bankAccountId: string) =>
    apiRequest<void>(`/api/v1/tenants/${tenantId}/partners/${partnerId}/bank-accounts/${bankAccountId}`, { method: 'DELETE' }),

  // Accounts
  listAccounts: (tenantId: string, params?: Record<string, string | number | boolean | undefined>) => {
    const qs = new URLSearchParams();
    if (params) {
      for (const [k, v] of Object.entries(params)) {
        if (v !== undefined && v !== '') qs.set(k, String(v));
      }
    }
    const query = qs.toString();
    return apiRequest<CompanyAccount[]>(`/api/v1/tenants/${tenantId}/accounts${query ? `?${query}` : ''}`);
  },
  createAccount: (tenantId: string, body: Record<string, unknown>) =>
    apiRequest<CompanyAccount>(`/api/v1/tenants/${tenantId}/accounts`, { method: 'POST', body: JSON.stringify(body) }),
  updateAccount: (tenantId: string, accountId: string, body: Record<string, unknown>) =>
    apiRequest<CompanyAccount>(`/api/v1/tenants/${tenantId}/accounts/${accountId}`, { method: 'PUT', body: JSON.stringify(body) }),
  deactivateAccount: (tenantId: string, accountId: string) =>
    apiRequest<void>(`/api/v1/tenants/${tenantId}/accounts/${accountId}`, { method: 'DELETE' }),

  // Regulatory
  listRates: (jurisdiction?: string, category?: string) => {
    const qs = new URLSearchParams();
    if (jurisdiction) qs.set('jurisdiction', jurisdiction);
    if (category) qs.set('category', category);
    const q = qs.toString();
    return apiRequest<RegulatoryRate[]>(`/api/v1/regulatory/rates${q ? `?${q}` : ''}`);
  },
  createRate: (body: Record<string, unknown>) =>
    apiRequest<RegulatoryRate>('/api/v1/regulatory/rates', { method: 'POST', body: JSON.stringify(body) }),
  listHolidays: (year?: number) =>
    apiRequest<PublicHoliday[]>(`/api/v1/regulatory/holidays${year ? `?year=${year}` : ''}`),
  createHoliday: (body: Record<string, unknown>) =>
    apiRequest<PublicHoliday>('/api/v1/regulatory/holidays', { method: 'POST', body: JSON.stringify(body) }),
  listChartTemplates: (jurisdiction?: string) =>
    apiRequest<ChartOfAccountsTemplate[]>(`/api/v1/regulatory/chart-templates${jurisdiction ? `?jurisdiction=${jurisdiction}` : ''}`),

  // Dashboard & Search
  dashboard: (tenantId?: string) =>
    apiRequest<DashboardSummary>(`/api/v1/dashboard${tenantId ? `?tenantId=${tenantId}` : ''}`),
  listNotifications: (unreadOnly = false, limit = 20) =>
    apiRequest<NotificationItem[]>(`/api/v1/dashboard/notifications?unreadOnly=${unreadOnly}&limit=${limit}`),
  markNotificationRead: (notificationId: string) =>
    apiRequest<void>(`/api/v1/dashboard/notifications/${notificationId}/read`, { method: 'POST' }),
  search: (q: string, tenantId?: string) => {
    const qs = new URLSearchParams({ q });
    if (tenantId) qs.set('tenantId', tenantId);
    return apiRequest<SearchHit[]>(`/api/v1/search?${qs.toString()}`);
  },

  // Admin
  listUsers: () => apiRequest<AdminUser[]>('/api/v1/admin/users'),
  createUser: (body: Record<string, unknown>) =>
    apiRequest<AdminUser>('/api/v1/admin/users', { method: 'POST', body: JSON.stringify(body) }),
  updateUser: (userId: string, body: Record<string, unknown>) =>
    apiRequest<AdminUser>(`/api/v1/admin/users/${userId}`, { method: 'PUT', body: JSON.stringify(body) }),
  assignUserTenant: (userId: string, body: Record<string, unknown>) =>
    apiRequest<void>(`/api/v1/admin/users/${userId}/tenants`, { method: 'POST', body: JSON.stringify(body) }),
  removeUserTenant: (userId: string, tenantId: string) =>
    apiRequest<void>(`/api/v1/admin/users/${userId}/tenants/${tenantId}`, { method: 'DELETE' }),
  listRoles: () => apiRequest<RoleItem[]>('/api/v1/admin/roles'),
  createRole: (body: Record<string, unknown>) =>
    apiRequest<RoleItem>('/api/v1/admin/roles', { method: 'POST', body: JSON.stringify(body) }),
  updateRole: (roleId: string, body: Record<string, unknown>) =>
    apiRequest<RoleItem>(`/api/v1/admin/roles/${roleId}`, { method: 'PUT', body: JSON.stringify(body) }),
  listPermissions: () => apiRequest<string[]>('/api/v1/admin/permissions'),

  // Audit & MCP
  listAuditLogs: (params?: Record<string, string | undefined>) => {
    const qs = new URLSearchParams();
    if (params) {
      for (const [k, v] of Object.entries(params)) {
        if (v) qs.set(k, v);
      }
    }
    const q = qs.toString();
    return apiRequest<AuditLogItem[]>(`/api/v1/audit/logs${q ? `?${q}` : ''}`);
  },
  listMcpCalls: (params?: Record<string, string | undefined>) => {
    const qs = new URLSearchParams();
    if (params) {
      for (const [k, v] of Object.entries(params)) {
        if (v) qs.set(k, v);
      }
    }
    const q = qs.toString();
    return apiRequest<McpCallLogItem[]>(`/api/v1/audit/mcp-calls${q ? `?${q}` : ''}`);
  },
  listMcpTokens: (allUsers = false) =>
    apiRequest<McpTokenItem[]>(`/api/v1/mcp/tokens?allUsers=${allUsers}`),
  createMcpToken: (name: string) =>
    apiRequest<CreatedMcpToken>('/api/v1/mcp/tokens', { method: 'POST', body: JSON.stringify({ name }) }),
  revokeMcpToken: (tokenId: string) =>
    apiRequest<void>(`/api/v1/mcp/tokens/${tokenId}`, { method: 'DELETE' }),
  listAvailableMcpTools: () => apiRequest<AvailableMcpTool[]>('/api/v1/mcp/tools'),

  // AI postavke (globalne + po firmi) i ugrađeni AI asistent
  getAiSettings: () => apiRequest<AiSettingsDto>('/api/v1/admin/ai-settings'),
  saveAiSettings: (body: SaveAiSettingsRequest) =>
    apiRequest<AiSettingsDto>('/api/v1/admin/ai-settings', { method: 'PUT', body: JSON.stringify(body) }),
  testAiConnection: (body: { provider: string; apiKey?: string | null; model?: string | null; baseUrl?: string | null }) =>
    apiRequest<AiConnectionTestResult>('/api/v1/admin/ai-settings/test', { method: 'POST', body: JSON.stringify(body) }),
  listAiModels: (body: { provider: string; apiKey?: string | null; baseUrl?: string | null }) =>
    apiRequest<AiModelsListResult>('/api/v1/admin/ai-settings/models', { method: 'POST', body: JSON.stringify(body) }),

  getTenantAiSettings: (tenantId: string) =>
    apiRequest<TenantAiSettingsDto>(`/api/v1/tenants/${tenantId}/ai-settings`),
  saveTenantAiSettings: (tenantId: string, body: SaveTenantAiSettingsRequest) =>
    apiRequest<TenantAiSettingsDto>(`/api/v1/tenants/${tenantId}/ai-settings`, { method: 'PUT', body: JSON.stringify(body) }),
  testTenantAiConnection: (tenantId: string, body: { provider: string; apiKey?: string | null; model?: string | null; baseUrl?: string | null }) =>
    apiRequest<AiConnectionTestResult>(`/api/v1/tenants/${tenantId}/ai-settings/test`, { method: 'POST', body: JSON.stringify(body) }),
  listTenantAiModels: (tenantId: string, body: { provider: string; apiKey?: string | null; baseUrl?: string | null }) =>
    apiRequest<AiModelsListResult>(`/api/v1/tenants/${tenantId}/ai-settings/models`, { method: 'POST', body: JSON.stringify(body) }),

  getAiChatStatus: (tenantId?: string | null) =>
    apiRequest<AiChatStatusDto>(`/api/v1/ai/chat/status${tenantId ? `?tenantId=${encodeURIComponent(tenantId)}` : ''}`),
  listAiChatSessions: () => apiRequest<AiChatSessionSummary[]>('/api/v1/ai/chat/sessions'),
  createAiChatSession: (body: { tenantId?: string | null; title?: string | null }) =>
    apiRequest<AiChatSessionDetail>('/api/v1/ai/chat/sessions', { method: 'POST', body: JSON.stringify(body) }),
  getAiChatSession: (sessionId: string) =>
    apiRequest<AiChatSessionDetail>(`/api/v1/ai/chat/sessions/${sessionId}`),
  sendAiChatMessage: (sessionId: string, body: { content: string; tenantId?: string | null; fileIds?: string[] }) =>
    apiRequest<AiChatMessage>(`/api/v1/ai/chat/sessions/${sessionId}/messages`, {
      method: 'POST',
      body: JSON.stringify(body)
    }),
  confirmAiChatAction: (sessionId: string, actionId: string) =>
    apiRequest<AiChatPendingAction>(`/api/v1/ai/chat/sessions/${sessionId}/actions/${actionId}/confirm`, {
      method: 'POST'
    }),
  cancelAiChatAction: (sessionId: string, actionId: string) =>
    apiRequest<AiChatPendingAction>(`/api/v1/ai/chat/sessions/${sessionId}/actions/${actionId}/cancel`, {
      method: 'POST'
    }),
  deleteAiChatSession: (sessionId: string) =>
    apiRequest<void>(`/api/v1/ai/chat/sessions/${sessionId}`, { method: 'DELETE' }),

  // Sandučić fajlova za AI asistent i vanjski MCP chat
  listChatFiles: (tenantId?: string | null, chatSessionId?: string | null) => {
    const qs = new URLSearchParams();
    if (tenantId) qs.set('tenantId', tenantId);
    if (chatSessionId) qs.set('chatSessionId', chatSessionId);
    const q = qs.toString();
    return apiRequest<ChatUploadedFileInfo[]>(`/api/v1/chat-files${q ? `?${q}` : ''}`);
  },
  uploadChatFile: (file: File, tenantId?: string | null, chatSessionId?: string | null) => {
    const fd = new FormData();
    fd.append('file', file);
    if (tenantId) fd.append('tenantId', tenantId);
    if (chatSessionId) fd.append('chatSessionId', chatSessionId);
    return apiRequest<ChatUploadedFileInfo>('/api/v1/chat-files', { method: 'POST', body: fd });
  },
  deleteChatFile: (fileId: string) =>
    apiRequest<void>(`/api/v1/chat-files/${fileId}`, { method: 'DELETE' }),
  getPublicChatUploadStatus: (token: string) =>
    apiRequest<ChatUploadTokenStatus>(`/api/v1/public/chat-upload/${encodeURIComponent(token)}`, {}, { suppressAuthRedirect: true }),
  uploadPublicChatFile: (token: string, file: File) => {
    const fd = new FormData();
    fd.append('file', file);
    return apiRequest<ChatUploadedFileInfo>(
      `/api/v1/public/chat-upload/${encodeURIComponent(token)}`,
      { method: 'POST', body: fd },
      { suppressAuthRedirect: true }
    );
  }
};

export interface AiSettingsDto {
  provider: string;
  model: string;
  baseUrl?: string | null;
  hasSavedApiKey: boolean;
  apiKeyMasked?: string | null;
  isChatEnabled: boolean;
  dailyMessageLimitPerUser: number;
  effectiveSource: string;
  isEffectiveConfigured: boolean;
  updatedAt?: string | null;
  updatedByEmail?: string | null;
}

export interface SaveAiSettingsRequest {
  provider: string;
  apiKey?: string | null;
  clearApiKey: boolean;
  model?: string | null;
  baseUrl?: string | null;
  isChatEnabled: boolean;
  dailyMessageLimitPerUser: number;
}

export interface TenantAiSettingsDto {
  tenantId: string;
  provider: string;
  model: string;
  baseUrl?: string | null;
  hasSavedApiKey: boolean;
  apiKeyMasked?: string | null;
  isChatEnabled: boolean;
  allowSharedPlatformAi: boolean;
  canManageSharedPlatformAi: boolean;
  sharedPlatformAiAvailable: boolean;
  effectiveSource: string;
  effectiveProvider: string;
  effectiveModel: string;
  isEffectiveConfigured: boolean;
  updatedAt?: string | null;
  updatedByEmail?: string | null;
}

export interface SaveTenantAiSettingsRequest {
  provider: string;
  apiKey?: string | null;
  clearApiKey: boolean;
  model?: string | null;
  baseUrl?: string | null;
  isChatEnabled: boolean;
  allowSharedPlatformAi?: boolean | null;
}

export interface AiConnectionTestResult {
  ok: boolean;
  provider: string;
  model: string;
  message: string;
}

export interface AiModelOption {
  id: string;
  displayName: string;
  description?: string | null;
}

export interface AiModelsListResult {
  ok: boolean;
  provider: string;
  source: 'LiveApi' | 'Default' | string;
  models: AiModelOption[];
  message?: string | null;
}

export interface AiChatStatusDto {
  isConfigured: boolean;
  isChatEnabled: boolean;
  provider: string;
  model: string;
  source: string;
  dailyLimit: number;
  usedToday: number;
  availableReadToolsCount: number;
  availableWriteToolsCount?: number;
}

export interface AiChatSessionSummary {
  id: string;
  tenantId?: string | null;
  title: string;
  createdAt: string;
  updatedAt: string;
  messageCount: number;
}

export interface AiChatMessage {
  id: string;
  role: 'user' | 'assistant';
  content: string;
  toolsUsed: string[];
  provider?: string | null;
  model?: string | null;
  createdAt: string;
}

export interface AiChatPendingAction {
  id: string;
  sessionId: string;
  toolName: string;
  toolTitle: string;
  isDestructive: boolean;
  argumentsJson: string;
  summary: string;
  status: 'Pending' | 'Executed' | 'Cancelled' | 'Failed' | string;
  resultJson?: string | null;
  createdAt: string;
  expiresAt: string;
  resolvedAt?: string | null;
}

export interface ChatUploadedFileInfo {
  id: string;
  tenantId?: string | null;
  chatSessionId?: string | null;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  uploadedAt: string;
  expiresAt: string;
  processedAt?: string | null;
  processingSummary?: string | null;
  expiresAtLocal?: string | null;
  expiresInMinutes?: number;
}

export interface ChatUploadTokenStatus {
  isValid: boolean;
  isConsumed: boolean;
  isExpired: boolean;
  purposeHint?: string | null;
  tenantName?: string | null;
  uploadedFileName?: string | null;
  expiresAt?: string | null;
  expiresAtLocal?: string | null;
  expiresInMinutes?: number;
}

export interface AiChatSessionDetail {
  id: string;
  tenantId?: string | null;
  title: string;
  createdAt: string;
  updatedAt: string;
  messages: AiChatMessage[];
  pendingActions?: AiChatPendingAction[];
  attachedFiles?: ChatUploadedFileInfo[];
}
