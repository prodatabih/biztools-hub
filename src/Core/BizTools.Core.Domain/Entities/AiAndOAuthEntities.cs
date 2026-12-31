namespace BizTools.Core.Domain.Entities;

/// <summary>
/// Registrovani OAuth 2.1 klijent za /mcp (Dynamic Client Registration RFC 7591 ili CIMD).
/// </summary>
public sealed class McpOAuthClient
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientName { get; set; } = string.Empty;
    public string? ClientSecretHash { get; set; }
    public string RedirectUrisJson { get; set; } = "[]";
    public bool IsMetadataDocument { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedAt { get; set; }
}

/// <summary>
/// Jednokratni OAuth 2.1 autorizacijski kod (PKCE S256, rok 5 minuta, čuva se samo SHA-256 hash).
/// </summary>
public sealed class McpOAuthAuthorizationCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CodeHash { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public Guid UserId { get; set; }
    public string RedirectUri { get; set; } = string.Empty;
    public string CodeChallenge { get; set; } = string.Empty;
    public string CodeChallengeMethod { get; set; } = "S256";
    public string Scope { get; set; } = "mcp:access";
    public string? Resource { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

/// <summary>
/// OAuth 2.1 refresh token sa rotacijom (čuva se samo SHA-256 hash; rok 30 dana klizno, 90 dana apsolutno).
/// </summary>
public sealed class McpOAuthRefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientName { get; set; } = string.Empty;
    public Guid UserId { get; set; }
    public string Scope { get; set; } = "mcp:access";
    public string? Resource { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset AbsoluteExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? ReplacedByTokenId { get; set; }

    public bool IsActive(DateTimeOffset now) =>
        RevokedAt is null && ExpiresAt > now && AbsoluteExpiresAt > now;
}

/// <summary>
/// Centralna AI konfiguracija platforme (singleton red "default").
/// API ključ se čuva šifrovan putem ASP.NET Core DataProtection i nikada se ne vraća u otvorenom tekstu.
/// </summary>
public sealed class AiPlatformSetting
{
    public const string DefaultKey = "default";

    public string Key { get; set; } = DefaultKey;
    public string Provider { get; set; } = "Mock"; // Mock | Gemini | OpenAI | Anthropic
    public string? EncryptedApiKey { get; set; }
    public string? ApiKeyLast4 { get; set; }
    public string? Model { get; set; }
    public string? BaseUrl { get; set; }
    public bool IsChatEnabled { get; set; } = true;
    public int DailyMessageLimitPerUser { get; set; } = 100;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByEmail { get; set; }
}

/// <summary>
/// AI podešenja na nivou pojedinačne firme (vlastiti šifrovani API ključ i model, te odobrenje zajedničkog AI-ja od Glavnog administratora).
/// </summary>
public sealed class TenantAiSetting
{
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public string Provider { get; set; } = "Mock"; // Mock | Gemini | OpenAI | Anthropic
    public string? EncryptedApiKey { get; set; }
    public string? ApiKeyLast4 { get; set; }
    public string? Model { get; set; }
    public string? BaseUrl { get; set; }
    public bool IsChatEnabled { get; set; } = true;
    public bool AllowSharedPlatformAi { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByEmail { get; set; }
}

/// <summary>
/// Sesija ugrađenog AI asistenta (sinhronizovana po korisniku na svim uređajima).
/// </summary>
public sealed class AiChatSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public string Title { get; set; } = "Novi razgovor";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<AiChatMessage> Messages { get; set; } = [];
}

/// <summary>
/// Pojedinačna poruka u sesiji ugrađenog AI asistenta.
/// </summary>
public sealed class AiChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public AiChatSession Session { get; set; } = null!;
    public string Role { get; set; } = "user"; // user | assistant
    public string Content { get; set; } = string.Empty;
    public string? ToolsUsedJson { get; set; }
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Privremeno učitani fajl iz ugrađenog AI asistenta ili jednokratnog upload linka za vanjski MCP chat.
/// </summary>
public sealed class ChatUploadedFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerUserId { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? ChatSessionId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? ProcessingSummary { get; set; }
}

/// <summary>
/// Jednokratni kriptografski token (SHA-256 hash) za učitavanje fajla iz vanjskog AI chata (Gemini, ChatGPT, Claude).
/// </summary>
public sealed class ChatUploadToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = string.Empty;
    public Guid OwnerUserId { get; set; }
    public Guid? TenantId { get; set; }
    public string? PurposeHint { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public Guid? UploadedFileId { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

/// <summary>
/// Pripremljena akcija upisa/izmjene u ugrađenom AI asistentu koja čeka izričitu potvrdu korisnika (Human-in-the-loop).
/// </summary>
public sealed class AiChatPendingAction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public AiChatSession Session { get; set; } = null!;
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public string ToolName { get; set; } = string.Empty;
    public string ToolTitle { get; set; } = string.Empty;
    public bool IsDestructive { get; set; }
    public string ArgumentsJson { get; set; } = "{}";
    public string Summary { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending"; // Pending | Executed | Cancelled | Failed
    public string? ResultJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
}
