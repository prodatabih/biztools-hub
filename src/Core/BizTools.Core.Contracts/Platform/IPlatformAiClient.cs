using System.Text.Json;

namespace BizTools.Core.Contracts.Platform;

/// <summary>
/// Jedinstveni platformski AI klijent (Gemini / OpenAI / Anthropic / Mock) dostupan jezgri i svim modulima.
/// Podržava i osnovno tekstualno dovršavanje i deterministički tool-calling (function calling).
/// </summary>
public interface IPlatformAiClient
{
    Task<AiEffectiveConfigInfo> GetEffectiveConfigInfoAsync(Guid? tenantId = null, CancellationToken ct = default);

    Task<string> CompleteAsync(string systemPrompt, string userPrompt, Guid? tenantId = null, CancellationToken ct = default);

    Task<AiChatCompletionResult> ChatWithToolsAsync(
        string systemPrompt,
        IReadOnlyList<AiConversationTurn> history,
        IReadOnlyList<AiToolDefinition> tools,
        Func<string, string, CancellationToken, Task<string>> executeToolAsync,
        Guid? tenantId = null,
        CancellationToken ct = default);

    Task<AiConnectionTestResult> TestConnectionAsync(
        string provider,
        string? apiKeyOverride,
        string? model,
        string? baseUrl,
        Guid? tenantId = null,
        CancellationToken ct = default);

    Task<AiModelsListResult> ListModelsAsync(
        string provider,
        string? apiKeyOverride,
        string? baseUrl,
        Guid? tenantId = null,
        CancellationToken ct = default);
}

public sealed record AiEffectiveConfigInfo(
    string Provider,
    string Model,
    bool IsConfigured,
    bool IsChatEnabled,
    string Source); // "Tenant" | "SharedPlatform" | "Database" | "Environment" | "TenantNotConfigured" | "Mock"

public sealed record AiConversationTurn(
    string Role, // "user" | "assistant"
    string Content);

public sealed record AiToolDefinition(
    string Name,
    string Description,
    JsonElement ParametersSchema);

public sealed record AiChatCompletionResult(
    string Content,
    IReadOnlyList<string> ToolsUsed,
    string Provider,
    string Model);

public sealed record AiConnectionTestResult(
    bool Ok,
    string Provider,
    string Model,
    string Message);

public sealed record AiModelOption(
    string Id,
    string DisplayName,
    string? Description = null);

public sealed record AiModelsListResult(
    bool Ok,
    string Provider,
    string Source, // "LiveApi" | "Default"
    IReadOnlyList<AiModelOption> Models,
    string? Message = null);
