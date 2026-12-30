using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BizTools.Core.Infrastructure.Ai;

/// <summary>
/// Jedinstveni platformski AI klijent za Gemini, OpenAI i Anthropic sa podrškom za:
/// - centralno podešavanje u bazi (šifrovano putem ASP.NET Core DataProtection) uz fallback na env varijable (Ai:*),
/// - obično dovršavanje teksta (CompleteAsync) za 5 Bilans AI funkcija,
/// - višestepeni tool-calling (ChatWithToolsAsync) za ugrađeni AI asistent uz Zero-Hallucination Math.
/// </summary>
public sealed class PlatformAiClient(
    IServiceScopeFactory scopeFactory,
    IDataProtectionProvider dataProtectionProvider,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    ILogger<PlatformAiClient> logger) : IPlatformAiClient
{
    internal const string ApiKeyProtectionPurpose = "BizTools.AiSettings.ApiKey.v1";
    private const int MaxToolRounds = 6;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private IDataProtector Protector => dataProtectionProvider.CreateProtector(ApiKeyProtectionPurpose);

    private sealed record ResolvedConfig(
        string Provider,
        string? ApiKey,
        string Model,
        string? BaseUrl,
        bool IsChatEnabled,
        string Source);

    public async Task<AiEffectiveConfigInfo> GetEffectiveConfigInfoAsync(Guid? tenantId = null, CancellationToken ct = default)
    {
        var cfg = await ResolveConfigAsync(tenantId, ct);
        var isConfigured = !string.Equals(cfg.Provider, "Mock", StringComparison.OrdinalIgnoreCase)
                           && !string.IsNullOrWhiteSpace(cfg.ApiKey);
        return new AiEffectiveConfigInfo(cfg.Provider, cfg.Model, isConfigured, cfg.IsChatEnabled, cfg.Source);
    }

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, Guid? tenantId = null, CancellationToken ct = default)
    {
        var cfg = await ResolveConfigAsync(tenantId, ct);
        if (string.Equals(cfg.Provider, "Mock", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(cfg.ApiKey))
        {
            return tenantId.HasValue
                ? $"[AI nije konfigurisan za firmu] Unesite API ključ u postavkama firme ili zatražite odobrenje zajedničkog AI-ja. (Zahtjev dužine {userPrompt.Length} znakova.)"
                : $"[Mock AI odgovor] Primljen zahtjev dužine {userPrompt.Length} znakova. Konfigurišite AI provajdera i API ključ na ekranu AI postavke.";
        }

        return cfg.Provider.ToLowerInvariant() switch
        {
            "gemini" => await CompleteGeminiAsync(cfg, systemPrompt, userPrompt, ct),
            "openai" => await CompleteOpenAiAsync(cfg, systemPrompt, userPrompt, ct),
            "anthropic" => await CompleteAnthropicAsync(cfg, systemPrompt, userPrompt, ct),
            _ => throw DomainException.Validation("ai.unsupported_provider", $"Nepoznat AI provajder: {cfg.Provider}")
        };
    }

    public async Task<AiChatCompletionResult> ChatWithToolsAsync(
        string systemPrompt,
        IReadOnlyList<AiConversationTurn> history,
        IReadOnlyList<AiToolDefinition> tools,
        Func<string, string, CancellationToken, Task<string>> executeToolAsync,
        Guid? tenantId = null,
        CancellationToken ct = default)
    {
        var cfg = await ResolveConfigAsync(tenantId, ct);
        if (string.Equals(cfg.Provider, "Mock", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(cfg.ApiKey))
        {
            throw DomainException.PreconditionFailed(
                "ai.not_configured",
                tenantId.HasValue
                    ? "Za aktivnu firmu AI još nije uključen. U ekranu „Firme i moduli → AI podešenja“ unesite API ključ firme ili zatražite od glavnog administratora da uključi zajednički AI."
                    : "AI asistent još nije povezan sa API ključem. Glavni administrator može unijeti Google Gemini, OpenAI ili Anthropic ključ na ekranu „AI postavke“.");
        }

        return cfg.Provider.ToLowerInvariant() switch
        {
            "gemini" => await ChatGeminiWithToolsAsync(cfg, systemPrompt, history, tools, executeToolAsync, ct),
            "openai" => await ChatOpenAiWithToolsAsync(cfg, systemPrompt, history, tools, executeToolAsync, ct),
            "anthropic" => await ChatAnthropicWithToolsAsync(cfg, systemPrompt, history, tools, executeToolAsync, ct),
            _ => throw DomainException.Validation("ai.unsupported_provider", $"Nepoznat AI provajder: {cfg.Provider}")
        };
    }

    public async Task<AiConnectionTestResult> TestConnectionAsync(
        string provider,
        string? apiKeyOverride,
        string? model,
        string? baseUrl,
        Guid? tenantId = null,
        CancellationToken ct = default)
    {
        var normalized = NormalizeProvider(provider);
        var effectiveModel = ResolveDefaultModel(normalized, model);

        if (normalized == "Mock")
            return new AiConnectionTestResult(true, "Mock", "mock", "AI provajder je trenutno isključen.");

        var resolvedKey = apiKeyOverride?.Trim();
        if (string.IsNullOrWhiteSpace(resolvedKey))
        {
            resolvedKey = await ResolveOwnSavedApiKeyAsync(normalized, tenantId, ct);
        }

        if (string.IsNullOrWhiteSpace(resolvedKey))
            return new AiConnectionTestResult(false, normalized, effectiveModel, "API ključ nije unesen.");

        var cfg = new ResolvedConfig(normalized, resolvedKey, effectiveModel, baseUrl?.Trim(), true, "Test");
        try
        {
            var reply = normalized switch
            {
                "Gemini" => await CompleteGeminiAsync(cfg, "Odgovori kratko na bosanskom.", "Napiši samo: Veza sa Gemini je aktivna.", ct),
                "OpenAI" => await CompleteOpenAiAsync(cfg, "Odgovori kratko na bosanskom.", "Napiši samo: Veza sa OpenAI je aktivna.", ct),
                "Anthropic" => await CompleteAnthropicAsync(cfg, "Odgovori kratko na bosanskom.", "Napiši samo: Veza sa Anthropic je aktivna.", ct),
                _ => throw new InvalidOperationException("Nepoznat provajder.")
            };
            return new AiConnectionTestResult(true, normalized, effectiveModel, $"Uspješno povezano ({effectiveModel}): {reply.Trim()}");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Test AI veze nije uspio za provajdera {Provider}", normalized);
            return new AiConnectionTestResult(false, normalized, effectiveModel, $"Povezivanje nije uspjelo: {ex.Message}");
        }
    }

    public async Task<AiModelsListResult> ListModelsAsync(
        string provider,
        string? apiKeyOverride,
        string? baseUrl,
        Guid? tenantId = null,
        CancellationToken ct = default)
    {
        var normalized = NormalizeProvider(provider);
        if (normalized == "Mock")
            return new AiModelsListResult(true, "Mock", "Default", GetDefaultModels("Mock"), "AI je isključen.");

        var resolvedKey = apiKeyOverride?.Trim();
        if (string.IsNullOrWhiteSpace(resolvedKey))
        {
            resolvedKey = await ResolveOwnSavedApiKeyAsync(normalized, tenantId, ct);
        }

        if (string.IsNullOrWhiteSpace(resolvedKey))
        {
            return new AiModelsListResult(
                Ok: true,
                Provider: normalized,
                Source: "Default",
                Models: GetDefaultModels(normalized),
                Message: "Prikazani su preporučeni aktivni modeli. Unesite API ključ za učitavanje pune liste dostupnih modela za vaš nalog.");
        }

        try
        {
            var liveModels = normalized switch
            {
                "Gemini" => await FetchGeminiModelsAsync(resolvedKey, baseUrl, ct),
                "OpenAI" => await FetchOpenAiModelsAsync(resolvedKey, baseUrl, ct),
                "Anthropic" => await FetchAnthropicModelsAsync(resolvedKey, baseUrl, ct),
                _ => GetDefaultModels(normalized)
            };

            if (liveModels.Count == 0)
            {
                return new AiModelsListResult(
                    Ok: true,
                    Provider: normalized,
                    Source: "Default",
                    Models: GetDefaultModels(normalized),
                    Message: "Provajder nije vratio modele za chat; prikazani su podrazumijevani modeli.");
            }

            return new AiModelsListResult(
                Ok: true,
                Provider: normalized,
                Source: "LiveApi",
                Models: liveModels,
                Message: $"Učitano {liveModels.Count} dostupnih modela direktno sa {normalized} API-ja.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Dohvatanje liste modela nije uspjelo za provajdera {Provider}", normalized);
            return new AiModelsListResult(
                Ok: false,
                Provider: normalized,
                Source: "Default",
                Models: GetDefaultModels(normalized),
                Message: $"Nije uspjelo učitavanje modela: {ex.Message}");
        }
    }

    private async Task<string?> ResolveOwnSavedApiKeyAsync(string normalizedProvider, Guid? tenantId, CancellationToken ct)
    {
        if (tenantId.HasValue)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
                var bypass = scope.ServiceProvider.GetRequiredService<IRlsBypassAccessor>();
                using (bypass.BeginBypass())
                {
                    var ts = await db.TenantAiSettings
                        .AsNoTracking()
                        .FirstOrDefaultAsync(x => x.TenantId == tenantId.Value, ct);
                    if (ts is not null &&
                        string.Equals(NormalizeProvider(ts.Provider), normalizedProvider, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(ts.EncryptedApiKey))
                    {
                        return TryUnprotect(ts.EncryptedApiKey);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Čitanje tenant_ai_settings za {TenantId} nije uspjelo.", tenantId);
            }
            return null;
        }

        var shared = await ResolveSharedPlatformConfigAsync(ct);
        return string.Equals(shared.Provider, normalizedProvider, StringComparison.OrdinalIgnoreCase)
            ? shared.ApiKey
            : null;
    }

    private async Task<ResolvedConfig> ResolveConfigAsync(Guid? tenantId, CancellationToken ct)
    {
        if (tenantId.HasValue)
        {
            TenantAiSetting? ts = null;
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
                var bypass = scope.ServiceProvider.GetRequiredService<IRlsBypassAccessor>();
                using (bypass.BeginBypass())
                {
                    ts = await db.TenantAiSettings
                        .AsNoTracking()
                        .FirstOrDefaultAsync(x => x.TenantId == tenantId.Value, ct);
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Čitanje core.tenant_ai_settings nije uspjelo za {TenantId}.", tenantId);
            }

            // 1. Vlastiti API ključ firme ima najveći prioritet
            if (ts is not null)
            {
                var tenantProvider = NormalizeProvider(ts.Provider);
                var tenantKey = TryUnprotect(ts.EncryptedApiKey);
                if (!string.Equals(tenantProvider, "Mock", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(tenantKey))
                {
                    return new ResolvedConfig(
                        tenantProvider,
                        tenantKey,
                        ResolveDefaultModel(tenantProvider, ts.Model),
                        ts.BaseUrl,
                        ts.IsChatEnabled,
                        "Tenant");
                }
            }

            // 2. Zajednički platformski AI — isključivo ako je Glavni administrator uključio AllowSharedPlatformAi za ovu firmu
            if (ts?.AllowSharedPlatformAi == true)
            {
                var shared = await ResolveSharedPlatformConfigAsync(ct);
                if (!string.Equals(shared.Provider, "Mock", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(shared.ApiKey))
                {
                    return shared with
                    {
                        IsChatEnabled = shared.IsChatEnabled && ts.IsChatEnabled,
                        Source = "SharedPlatform"
                    };
                }
            }

            return new ResolvedConfig("Mock", null, "mock", null, ts?.IsChatEnabled ?? true, "TenantNotConfigured");
        }

        return await ResolveSharedPlatformConfigAsync(ct);
    }

    private async Task<ResolvedConfig> ResolveSharedPlatformConfigAsync(CancellationToken ct)
    {
        AiPlatformSetting? dbSetting = null;
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var bypass = scope.ServiceProvider.GetRequiredService<IRlsBypassAccessor>();
            using (bypass.BeginBypass())
            {
                dbSetting = await db.AiPlatformSettings
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Key == AiPlatformSetting.DefaultKey, ct);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Čitanje core.ai_platform_settings nije uspjelo; koristi se IConfiguration fallback.");
        }

        if (dbSetting is not null)
        {
            var provider = NormalizeProvider(dbSetting.Provider);
            var decryptedKey = TryUnprotect(dbSetting.EncryptedApiKey);
            if (!string.Equals(provider, "Mock", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(decryptedKey))
            {
                return new ResolvedConfig(
                    provider,
                    decryptedKey,
                    ResolveDefaultModel(provider, dbSetting.Model),
                    dbSetting.BaseUrl,
                    dbSetting.IsChatEnabled,
                    "Database");
            }
        }

        var envProvider = NormalizeProvider(configuration["Ai:Provider"] ?? "Mock");
        var envKey = configuration["Ai:ApiKey"];
        var envModel = ResolveDefaultModel(envProvider, configuration["Ai:Model"]);
        var envBaseUrl = configuration["Ai:BaseUrl"];
        var chatEnabled = dbSetting?.IsChatEnabled ?? true;

        if (!string.Equals(envProvider, "Mock", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(envKey))
        {
            return new ResolvedConfig(envProvider, envKey, envModel, envBaseUrl, chatEnabled, "Environment");
        }

        return new ResolvedConfig("Mock", null, "mock", null, chatEnabled, "Mock");
    }

    private string? TryUnprotect(string? encrypted)
    {
        if (string.IsNullOrWhiteSpace(encrypted))
            return null;
        try
        {
            return Protector.Unprotect(encrypted);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Dešifrovanje AI API ključa iz baze nije uspjelo.");
            return null;
        }
    }

    // ─── GEMINI (generateContent + functionDeclarations) ──────────────────────────────────

    private async Task<string> CompleteGeminiAsync(ResolvedConfig cfg, string systemPrompt, string userPrompt, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(cfg.BaseUrl)
            ? "https://generativelanguage.googleapis.com/v1beta"
            : cfg.BaseUrl.TrimEnd('/');

        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(60);

        using var req = new HttpRequestMessage(
            HttpMethod.Post,
            $"{baseUrl}/models/{Uri.EscapeDataString(cfg.Model)}:generateContent");
        req.Headers.Add("x-goog-api-key", cfg.ApiKey!);

        var payload = new
        {
            systemInstruction = new { parts = new[] { new { text = systemPrompt } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = userPrompt } } } }
        };
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new DomainException("ai.provider_error", ExtractProviderError("Gemini", (int)resp.StatusCode, body), 502);

        using var doc = JsonDocument.Parse(body);
        return ExtractGeminiText(doc.RootElement);
    }

    private async Task<AiChatCompletionResult> ChatGeminiWithToolsAsync(
        ResolvedConfig cfg,
        string systemPrompt,
        IReadOnlyList<AiConversationTurn> history,
        IReadOnlyList<AiToolDefinition> tools,
        Func<string, string, CancellationToken, Task<string>> executeToolAsync,
        CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(cfg.BaseUrl)
            ? "https://generativelanguage.googleapis.com/v1beta"
            : cfg.BaseUrl.TrimEnd('/');

        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(90);

        var contents = new List<object>();
        foreach (var turn in history)
        {
            contents.Add(new
            {
                role = string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "model" : "user",
                parts = new object[] { new { text = turn.Content } }
            });
        }

        object[]? geminiTools = tools.Count > 0
            ?
            [
                new
                {
                    functionDeclarations = tools.Select(t => new
                    {
                        name = t.Name,
                        description = t.Description,
                        parameters = t.ParametersSchema
                    }).ToArray()
                }
            ]
            : null;

        var toolsUsed = new List<string>();

        for (var round = 0; round < MaxToolRounds; round++)
        {
            var payloadDict = new Dictionary<string, object>
            {
                ["systemInstruction"] = new { parts = new[] { new { text = systemPrompt } } },
                ["contents"] = contents
            };
            if (geminiTools is not null)
                payloadDict["tools"] = geminiTools;

            using var req = new HttpRequestMessage(
                HttpMethod.Post,
                $"{baseUrl}/models/{Uri.EscapeDataString(cfg.Model)}:generateContent");
            req.Headers.Add("x-goog-api-key", cfg.ApiKey!);
            req.Content = new StringContent(JsonSerializer.Serialize(payloadDict), Encoding.UTF8, "application/json");

            using var resp = await client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new DomainException("ai.provider_error", ExtractProviderError("Gemini", (int)resp.StatusCode, body), 502);

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
                return new AiChatCompletionResult("Gemini nije vratio odgovor. Pokušajte preformulisati pitanje.", toolsUsed, cfg.Provider, cfg.Model);

            var contentEl = candidates[0].GetProperty("content");
            var partsEl = contentEl.GetProperty("parts");

            var functionCalls = new List<(string Name, string ArgsJson)>();
            var textParts = new List<string>();

            foreach (var part in partsEl.EnumerateArray())
            {
                if (part.TryGetProperty("functionCall", out var fc))
                {
                    var name = fc.GetProperty("name").GetString() ?? "";
                    var argsJson = fc.TryGetProperty("args", out var argsEl) ? argsEl.GetRawText() : "{}";
                    functionCalls.Add((name, argsJson));
                }
                else if (part.TryGetProperty("text", out var txt))
                {
                    var s = txt.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                        textParts.Add(s);
                }
            }

            if (functionCalls.Count == 0)
            {
                var finalText = string.Join("\n\n", textParts).Trim();
                if (string.IsNullOrEmpty(finalText))
                    finalText = "Odgovor je prazan. Pokušajte ponovo.";
                return new AiChatCompletionResult(finalText, toolsUsed.Distinct().ToList(), cfg.Provider, cfg.Model);
            }

            // Sačuvaj modelov zahtjev (uključujući thoughtSignature ako postoji) u konverzaciju
            contents.Add(JsonSerializer.Deserialize<JsonElement>(contentEl.GetRawText()));

            // Izvrši sve tražene alate deterministički na backendu
            var responseParts = new List<object>();
            foreach (var (name, argsJson) in functionCalls)
            {
                toolsUsed.Add(name);
                var toolResultJson = await executeToolAsync(name, argsJson, ct);
                object wrappedResponse;
                try
                {
                    using var parsed = JsonDocument.Parse(toolResultJson);
                    wrappedResponse = parsed.RootElement.ValueKind == JsonValueKind.Object
                        ? JsonSerializer.Deserialize<JsonElement>(toolResultJson)
                        : new { result = JsonSerializer.Deserialize<JsonElement>(toolResultJson) };
                }
                catch
                {
                    wrappedResponse = new { result = toolResultJson };
                }

                responseParts.Add(new
                {
                    functionResponse = new
                    {
                        name,
                        response = wrappedResponse
                    }
                });
            }

            contents.Add(new { role = "user", parts = responseParts });
        }

        return new AiChatCompletionResult(
            "Dostignut je maksimalan broj koraka obrade za jedno pitanje. Pokušajte suziti upit.",
            toolsUsed.Distinct().ToList(),
            cfg.Provider,
            cfg.Model);
    }

    // ─── OPENAI (/chat/completions + tools) ───────────────────────────────────────────────

    private async Task<string> CompleteOpenAiAsync(ResolvedConfig cfg, string systemPrompt, string userPrompt, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(cfg.BaseUrl) ? "https://api.openai.com/v1" : cfg.BaseUrl.TrimEnd('/');
        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(60);

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
        var payload = new
        {
            model = cfg.Model,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new DomainException("ai.provider_error", ExtractProviderError("OpenAI", (int)resp.StatusCode, body), 502);

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
    }

    private async Task<AiChatCompletionResult> ChatOpenAiWithToolsAsync(
        ResolvedConfig cfg,
        string systemPrompt,
        IReadOnlyList<AiConversationTurn> history,
        IReadOnlyList<AiToolDefinition> tools,
        Func<string, string, CancellationToken, Task<string>> executeToolAsync,
        CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(cfg.BaseUrl) ? "https://api.openai.com/v1" : cfg.BaseUrl.TrimEnd('/');
        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(90);

        var messages = new List<object> { new { role = "system", content = systemPrompt } };
        foreach (var turn in history)
        {
            messages.Add(new
            {
                role = string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                content = turn.Content
            });
        }

        var openAiTools = tools.Select(t => new
        {
            type = "function",
            function = new
            {
                name = t.Name,
                description = t.Description,
                parameters = t.ParametersSchema
            }
        }).ToArray();

        var toolsUsed = new List<string>();

        for (var round = 0; round < MaxToolRounds; round++)
        {
            var payloadDict = new Dictionary<string, object>
            {
                ["model"] = cfg.Model,
                ["messages"] = messages
            };
            if (openAiTools.Length > 0)
                payloadDict["tools"] = openAiTools;

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(payloadDict), Encoding.UTF8, "application/json");

            using var resp = await client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new DomainException("ai.provider_error", ExtractProviderError("OpenAI", (int)resp.StatusCode, body), 502);

            using var doc = JsonDocument.Parse(body);
            var msgEl = doc.RootElement.GetProperty("choices")[0].GetProperty("message");

            if (msgEl.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array && toolCalls.GetArrayLength() > 0)
            {
                messages.Add(JsonSerializer.Deserialize<JsonElement>(msgEl.GetRawText()));

                foreach (var call in toolCalls.EnumerateArray())
                {
                    var callId = call.GetProperty("id").GetString() ?? "";
                    var fn = call.GetProperty("function");
                    var name = fn.GetProperty("name").GetString() ?? "";
                    var argsJson = fn.TryGetProperty("arguments", out var a) ? (a.GetString() ?? "{}") : "{}";
                    toolsUsed.Add(name);
                    var toolResult = await executeToolAsync(name, argsJson, ct);
                    messages.Add(new { role = "tool", tool_call_id = callId, content = toolResult });
                }
                continue;
            }

            var content = msgEl.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
            return new AiChatCompletionResult(content.Trim(), toolsUsed.Distinct().ToList(), cfg.Provider, cfg.Model);
        }

        return new AiChatCompletionResult(
            "Dostignut je maksimalan broj koraka obrade za jedno pitanje.",
            toolsUsed.Distinct().ToList(),
            cfg.Provider,
            cfg.Model);
    }

    // ─── ANTHROPIC (/messages + tools) ────────────────────────────────────────────────────

    private async Task<string> CompleteAnthropicAsync(ResolvedConfig cfg, string systemPrompt, string userPrompt, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(cfg.BaseUrl) ? "https://api.anthropic.com/v1" : cfg.BaseUrl.TrimEnd('/');
        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(60);

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/messages");
        req.Headers.Add("x-api-key", cfg.ApiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        var payload = new
        {
            model = cfg.Model,
            max_tokens = 2048,
            system = systemPrompt,
            messages = new[] { new { role = "user", content = userPrompt } }
        };
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new DomainException("ai.provider_error", ExtractProviderError("Anthropic", (int)resp.StatusCode, body), 502);

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("content")[0].GetProperty("text").GetString() ?? string.Empty;
    }

    private async Task<AiChatCompletionResult> ChatAnthropicWithToolsAsync(
        ResolvedConfig cfg,
        string systemPrompt,
        IReadOnlyList<AiConversationTurn> history,
        IReadOnlyList<AiToolDefinition> tools,
        Func<string, string, CancellationToken, Task<string>> executeToolAsync,
        CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(cfg.BaseUrl) ? "https://api.anthropic.com/v1" : cfg.BaseUrl.TrimEnd('/');
        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(90);

        var messages = new List<object>();
        foreach (var turn in history)
        {
            messages.Add(new
            {
                role = string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                content = turn.Content
            });
        }

        var anthropicTools = tools.Select(t => new
        {
            name = t.Name,
            description = t.Description,
            input_schema = t.ParametersSchema
        }).ToArray();

        var toolsUsed = new List<string>();

        for (var round = 0; round < MaxToolRounds; round++)
        {
            var payloadDict = new Dictionary<string, object>
            {
                ["model"] = cfg.Model,
                ["max_tokens"] = 4096,
                ["system"] = systemPrompt,
                ["messages"] = messages
            };
            if (anthropicTools.Length > 0)
                payloadDict["tools"] = anthropicTools;

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/messages");
            req.Headers.Add("x-api-key", cfg.ApiKey);
            req.Headers.Add("anthropic-version", "2023-06-01");
            req.Content = new StringContent(JsonSerializer.Serialize(payloadDict), Encoding.UTF8, "application/json");

            using var resp = await client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new DomainException("ai.provider_error", ExtractProviderError("Anthropic", (int)resp.StatusCode, body), 502);

            using var doc = JsonDocument.Parse(body);
            var contentBlocks = doc.RootElement.GetProperty("content");
            var toolUses = new List<(string Id, string Name, string InputJson)>();
            var textParts = new List<string>();

            foreach (var block in contentBlocks.EnumerateArray())
            {
                var type = block.GetProperty("type").GetString();
                if (type == "tool_use")
                {
                    toolUses.Add((
                        block.GetProperty("id").GetString() ?? "",
                        block.GetProperty("name").GetString() ?? "",
                        block.TryGetProperty("input", out var inp) ? inp.GetRawText() : "{}"));
                }
                else if (type == "text" && block.TryGetProperty("text", out var t))
                {
                    var s = t.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) textParts.Add(s);
                }
            }

            if (toolUses.Count == 0)
                return new AiChatCompletionResult(string.Join("\n\n", textParts).Trim(), toolsUsed.Distinct().ToList(), cfg.Provider, cfg.Model);

            messages.Add(new { role = "assistant", content = JsonSerializer.Deserialize<JsonElement>(contentBlocks.GetRawText()) });
            var toolResults = new List<object>();
            foreach (var (id, name, inputJson) in toolUses)
            {
                toolsUsed.Add(name);
                var resultJson = await executeToolAsync(name, inputJson, ct);
                toolResults.Add(new { type = "tool_result", tool_use_id = id, content = resultJson });
            }
            messages.Add(new { role = "user", content = toolResults });
        }

        return new AiChatCompletionResult(
            "Dostignut je maksimalan broj koraka obrade za jedno pitanje.",
            toolsUsed.Distinct().ToList(),
            cfg.Provider,
            cfg.Model);
    }

    private static string ExtractGeminiText(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var cands) || cands.GetArrayLength() == 0)
            return string.Empty;
        var parts = cands[0].GetProperty("content").GetProperty("parts");
        var sb = new StringBuilder();
        foreach (var p in parts.EnumerateArray())
        {
            if (p.TryGetProperty("text", out var t))
                sb.Append(t.GetString());
        }
        return sb.ToString();
    }

    private static string ExtractProviderError(string provider, int statusCode, string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var msg))
                    return $"{provider} ({statusCode}): {msg.GetString()}";
                if (err.ValueKind == JsonValueKind.String)
                    return $"{provider} ({statusCode}): {err.GetString()}";
            }
        }
        catch { }

        return $"{provider} je vratio grešku HTTP {statusCode}. Provjerite API ključ i naziv modela.";
    }

    // ─── LIVE DOHVATANJE DOSTUPNIH MODELA OD PROVAJDERA ───────────────────────────────────

    private static readonly string[] ExcludedGeminiModelMarkers =
    [
        "embedding", "imagen", "veo", "tts", "lyria", "robotics", "aqa",
        "image", "native-audio", "live", "bison", "gecko", "vision"
    ];

    private async Task<List<AiModelOption>> FetchGeminiModelsAsync(string apiKey, string? baseUrlOverride, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(baseUrlOverride)
            ? "https://generativelanguage.googleapis.com/v1beta"
            : baseUrlOverride.TrimEnd('/');

        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(20);

        var items = new List<AiModelOption>();
        string? pageToken = null;

        for (var page = 0; page < 4; page++)
        {
            var url = $"{baseUrl}/models?pageSize=100" +
                      (string.IsNullOrEmpty(pageToken) ? "" : $"&pageToken={Uri.EscapeDataString(pageToken)}");
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("x-goog-api-key", apiKey);

            using var resp = await client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new DomainException("ai.provider_error", ExtractProviderError("Gemini", (int)resp.StatusCode, body), 502);

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("models", out var modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in modelsEl.EnumerateArray())
                {
                    var rawName = m.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
                    var id = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                        ? rawName["models/".Length..]
                        : rawName;
                    if (string.IsNullOrWhiteSpace(id)) continue;

                    // Mora podržavati generateContent (tekst/chat)
                    var supportsChat = false;
                    if (m.TryGetProperty("supportedGenerationMethods", out var methodsEl) && methodsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var method in methodsEl.EnumerateArray())
                        {
                            if (string.Equals(method.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
                            {
                                supportsChat = true;
                                break;
                            }
                        }
                    }
                    if (!supportsChat) continue;

                    var lower = id.ToLowerInvariant();
                    if (!lower.Contains("gemini") && !lower.Contains("gemma")) continue;
                    if (ExcludedGeminiModelMarkers.Any(ex => lower.Contains(ex))) continue;

                    var displayName = m.TryGetProperty("displayName", out var dn) && !string.IsNullOrWhiteSpace(dn.GetString())
                        ? dn.GetString()!.Trim()
                        : id;
                    var desc = m.TryGetProperty("description", out var d) ? d.GetString()?.Trim() : null;
                    if (desc is { Length: > 140 }) desc = desc[..137] + "…";

                    items.Add(new AiModelOption(id, displayName, desc));
                }
            }

            pageToken = doc.RootElement.TryGetProperty("nextPageToken", out var nextEl) ? nextEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(pageToken))
                break;
        }

        return items
            .DistinctBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(m => ScoreGeminiModel(m.Id))
            .ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int ScoreGeminiModel(string id)
    {
        var l = id.ToLowerInvariant();
        if (l.Contains("helium")) return 100;
        if (l.Contains("gemini-4")) return 90;
        if (l.Contains("gemini-3.8")) return 85;
        if (l.Contains("gemini-3.6") || l.Contains("gemini-3.5")) return 80;
        if (l.Contains("gemini-3")) return 75;
        if (l.Contains("gemini-2.5")) return 50;
        if (l.Contains("gemini-2.0")) return 30;
        if (l.Contains("gemini-1.5")) return 10;
        return 20;
    }

    private static readonly string[] ExcludedOpenAiModelMarkers =
    [
        "audio", "realtime", "tts", "transcribe", "image", "search",
        "embedding", "moderation", "instruct", "whisper", "dall-e", "sora", "codex"
    ];

    private async Task<List<AiModelOption>> FetchOpenAiModelsAsync(string apiKey, string? baseUrlOverride, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(baseUrlOverride) ? "https://api.openai.com/v1" : baseUrlOverride.TrimEnd('/');
        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(20);

        using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/models");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new DomainException("ai.provider_error", ExtractProviderError("OpenAI", (int)resp.StatusCode, body), 502);

        using var doc = JsonDocument.Parse(body);
        var raw = new List<(string Id, long Created)>();
        if (doc.RootElement.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in dataEl.EnumerateArray())
            {
                var id = m.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(id)) continue;
                var lower = id.ToLowerInvariant();
                var isChat = lower.StartsWith("gpt-") || lower.StartsWith("o1") || lower.StartsWith("o3")
                             || lower.StartsWith("o4") || lower.StartsWith("o5") || lower.StartsWith("chatgpt-");
                if (!isChat) continue;
                if (ExcludedOpenAiModelMarkers.Any(ex => lower.Contains(ex))) continue;
                var created = m.TryGetProperty("created", out var cEl) && cEl.TryGetInt64(out var ts) ? ts : 0L;
                raw.Add((id, created));
            }
        }

        return raw
            .DistinctBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => x.Created)
            .ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .Select(x => new AiModelOption(x.Id, x.Id))
            .ToList();
    }

    private async Task<List<AiModelOption>> FetchAnthropicModelsAsync(string apiKey, string? baseUrlOverride, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(baseUrlOverride) ? "https://api.anthropic.com/v1" : baseUrlOverride.TrimEnd('/');
        var client = httpClientFactory.CreateClient("AiClient");
        client.Timeout = TimeSpan.FromSeconds(20);

        using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/models?limit=100");
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new DomainException("ai.provider_error", ExtractProviderError("Anthropic", (int)resp.StatusCode, body), 502);

        using var doc = JsonDocument.Parse(body);
        var items = new List<AiModelOption>();
        if (doc.RootElement.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in dataEl.EnumerateArray())
            {
                var id = m.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(id)) continue;
                var displayName = m.TryGetProperty("display_name", out var dn) && !string.IsNullOrWhiteSpace(dn.GetString())
                    ? dn.GetString()!.Trim()
                    : id;
                items.Add(new AiModelOption(id, displayName));
            }
        }

        return items.DistinctBy(x => x.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<AiModelOption> GetDefaultModels(string provider) =>
        NormalizeProvider(provider) switch
        {
            "Gemini" =>
            [
                new AiModelOption("gemini-helium", "Gemini Helium (preporučeno — brz i precizan)"),
                new AiModelOption("gemini-3.8-flash", "Gemini 3.8 Flash"),
                new AiModelOption("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite (najpovoljniji)"),
                new AiModelOption("gemini-4-neon", "Gemini 4 Neon"),
                new AiModelOption("gemini-4-carbon", "Gemini 4 Carbon (duboka analiza)")
            ],
            "OpenAI" =>
            [
                new AiModelOption("gpt-4.1-mini", "GPT-4.1 mini (brz i povoljan)"),
                new AiModelOption("gpt-4.1", "GPT-4.1"),
                new AiModelOption("gpt-4o-mini", "GPT-4o mini"),
                new AiModelOption("gpt-4o", "GPT-4o"),
                new AiModelOption("o4-mini", "o4-mini (razmišljanje)")
            ],
            "Anthropic" =>
            [
                new AiModelOption("claude-sonnet-5-6", "Claude Sonnet 5.6 (preporučeno)"),
                new AiModelOption("claude-haiku-5-5", "Claude Haiku 5.5 (najbrži i najpovoljniji)"),
                new AiModelOption("claude-opus-5-6", "Claude Opus 5.6 (složene analize)"),
                new AiModelOption("claude-fable-5-2", "Claude Fable 5.2")
            ],
            _ => [new AiModelOption("mock", "Isključeno")]
        };

    public static string NormalizeProvider(string? provider) =>
        (provider?.Trim().ToLowerInvariant()) switch
        {
            "gemini" => "Gemini",
            "openai" => "OpenAI",
            "anthropic" => "Anthropic",
            _ => "Mock"
        };

    public static string ResolveDefaultModel(string provider, string? model)
    {
        if (!string.IsNullOrWhiteSpace(model))
            return model.Trim();

        return provider switch
        {
            "Gemini" => "gemini-helium",
            "OpenAI" => "gpt-4.1-mini",
            "Anthropic" => "claude-sonnet-5-6",
            _ => "mock"
        };
    }
}
