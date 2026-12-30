using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using BizTools.Api.Mcp.Tools;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace BizTools.Api.Services;

public sealed record AiChatStatusDto(
    bool IsConfigured,
    bool IsChatEnabled,
    string Provider,
    string Model,
    string Source,
    int DailyLimit,
    int UsedToday,
    int AvailableReadToolsCount);

public sealed record AiChatSessionSummaryDto(
    Guid Id,
    Guid? TenantId,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int MessageCount);

public sealed record AiChatMessageDto(
    Guid Id,
    string Role,
    string Content,
    IReadOnlyList<string> ToolsUsed,
    string? Provider,
    string? Model,
    DateTimeOffset CreatedAt);

public sealed record AiChatSessionDetailDto(
    Guid Id,
    Guid? TenantId,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<AiChatMessageDto> Messages);

public sealed record CreateAiChatSessionRequest(Guid? TenantId, string? Title);
public sealed record SendAiChatMessageRequest(string Content, Guid? TenantId);

/// <summary>
/// Ugrađeni AI asistent (radi na računaru i telefonu direktno u biztools.ba):
/// - koristi centralni IPlatformAiClient po hijerarhiji (ključ firme -> odobreni zajednički AI),
/// - strogo provjerava prava logovanog korisnika, pristup firmi i uključene module (Zero-Hallucination Math),
/// - čuva istoriju razgovora u PostgreSQL bazi (sinhronizacija između uređaja).
/// </summary>
public sealed class AiChatService(
    CoreDbContext db,
    IRlsBypassAccessor rlsBypass,
    ICurrentUser currentUser,
    ITenantScopeGuard tenantScopeGuard,
    IPlatformAiClient aiClient,
    IModuleEntitlementService entitlementService,
    IEnumerable<IBizToolsModule> registeredModules,
    IServiceProvider serviceProvider,
    ILogger<AiChatService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static readonly Type[] CoreToolTypes =
    [
        typeof(McpGeneralTools),
        typeof(McpTenantTools),
        typeof(McpPartnerTools),
        typeof(McpAccountTools),
        typeof(McpRegulatoryTools),
        typeof(McpAdminTools),
        typeof(McpAuditTools)
    ];

    public async Task<AiChatStatusDto> GetStatusAsync(Guid? tenantId, CancellationToken ct = default)
    {
        var userId = RequireUserId();
        if (tenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(tenantId.Value, ct);

        // Korisnik bez izabrane firme može koristiti globalni AI samo ako je Glavni administrator
        var isGlobalAdmin = currentUser.HasPermission(CorePermissions.AdminUsersWrite);
        var cfg = (tenantId.HasValue || isGlobalAdmin)
            ? await aiClient.GetEffectiveConfigInfoAsync(tenantId, ct)
            : new AiEffectiveConfigInfo("Mock", "mock", false, true, "TenantNotConfigured");

        var (limit, usedToday) = await GetQuotaAsync(userId, ct);
        var tools = await DiscoverAuthorizedReadToolsAsync(tenantId, ct);

        return new AiChatStatusDto(
            IsConfigured: cfg.IsConfigured,
            IsChatEnabled: cfg.IsChatEnabled,
            Provider: cfg.Provider,
            Model: cfg.Model,
            Source: cfg.Source,
            DailyLimit: limit,
            UsedToday: usedToday,
            AvailableReadToolsCount: tools.Count);
    }

    public async Task<IReadOnlyList<AiChatSessionSummaryDto>> ListSessionsAsync(CancellationToken ct = default)
    {
        var userId = RequireUserId();
        using (rlsBypass.BeginBypass())
        {
            return await db.AiChatSessions
                .AsNoTracking()
                .Where(s => s.UserId == userId)
                .OrderByDescending(s => s.UpdatedAt)
                .Take(50)
                .Select(s => new AiChatSessionSummaryDto(
                    s.Id,
                    s.TenantId,
                    s.Title,
                    s.CreatedAt,
                    s.UpdatedAt,
                    s.Messages.Count))
                .ToListAsync(ct);
        }
    }

    public async Task<AiChatSessionDetailDto> CreateSessionAsync(CreateAiChatSessionRequest req, CancellationToken ct = default)
    {
        var userId = RequireUserId();
        if (req.TenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(req.TenantId.Value, ct);

        var now = DateTimeOffset.UtcNow;
        var title = string.IsNullOrWhiteSpace(req.Title) ? "Novi razgovor" : req.Title.Trim();
        if (title.Length > 200) title = title[..200];

        var entity = new AiChatSession
        {
            UserId = userId,
            TenantId = req.TenantId,
            Title = title,
            CreatedAt = now,
            UpdatedAt = now
        };

        using (rlsBypass.BeginBypass())
        {
            db.AiChatSessions.Add(entity);
            await db.SaveChangesAsync(ct);
        }

        return new AiChatSessionDetailDto(entity.Id, entity.TenantId, entity.Title, entity.CreatedAt, entity.UpdatedAt, []);
    }

    public async Task<AiChatSessionDetailDto> GetSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        var userId = RequireUserId();
        using (rlsBypass.BeginBypass())
        {
            var session = await db.AiChatSessions
                .AsNoTracking()
                .Include(s => s.Messages.OrderBy(m => m.CreatedAt))
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);

            if (session is null)
                throw DomainException.NotFound("ai.session_not_found", "Razgovor nije pronađen.");

            return MapSessionDetail(session);
        }
    }

    public async Task DeleteSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        var userId = RequireUserId();
        using (rlsBypass.BeginBypass())
        {
            var session = await db.AiChatSessions
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
            if (session is null)
                return;

            db.AiChatSessions.Remove(session);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<AiChatMessageDto> SendMessageAsync(
        Guid sessionId,
        SendAiChatMessageRequest req,
        CancellationToken ct = default)
    {
        var userId = RequireUserId();
        var prompt = req.Content?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(prompt))
            throw DomainException.Validation("ai.empty_message", "Poruka ne može biti prazna.");
        if (prompt.Length > 6000)
            throw DomainException.Validation("ai.message_too_long", "Poruka je preduga (najviše 6000 znakova).");

        if (req.TenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(req.TenantId.Value, ct);

        Guid? effectiveTenantId;
        using (rlsBypass.BeginBypass())
        {
            var existingSession = await db.AiChatSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct)
                ?? throw DomainException.NotFound("ai.session_not_found", "Razgovor nije pronađen.");
            effectiveTenantId = req.TenantId ?? existingSession.TenantId;
        }

        if (effectiveTenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(effectiveTenantId.Value, ct);

        var isGlobalAdmin = currentUser.HasPermission(CorePermissions.AdminUsersWrite);
        if (!effectiveTenantId.HasValue && !isGlobalAdmin)
            throw DomainException.PreconditionFailed("ai.tenant_required", "Odaberite aktivnu firmu na Komandnoj tabli prije slanja poruke.");

        var cfg = await aiClient.GetEffectiveConfigInfoAsync(effectiveTenantId, ct);
        if (!cfg.IsChatEnabled)
            throw DomainException.Forbidden("ai.chat_disabled", "Ugrađeni AI asistent je trenutno isključen u postavkama.");
        if (!cfg.IsConfigured)
            throw DomainException.PreconditionFailed(
                "ai.not_configured",
                effectiveTenantId.HasValue
                    ? "Za aktivnu firmu AI nije uključen. Unesite API ključ u „Firme i moduli → AI podešenja“ ili zatražite odobrenje zajedničkog AI-ja od glavnog administratora."
                    : "AI asistent nije konfigurisan. Glavni administrator treba unijeti API ključ na ekranu „AI postavke“.");

        var (limit, usedToday) = await GetQuotaAsync(userId, ct);
        if (usedToday >= limit)
            throw DomainException.PreconditionFailed(
                "ai.daily_limit_reached",
                $"Dostigli ste dnevni limit od {limit} AI poruka. Pokušajte ponovo sutra ili zatražite povećanje limita od administratora.");

        AiChatSession session;
        List<AiChatMessage> existingMessages;
        using (rlsBypass.BeginBypass())
        {
            session = await db.AiChatSessions
                .Include(s => s.Messages.OrderBy(m => m.CreatedAt))
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct)
                ?? throw DomainException.NotFound("ai.session_not_found", "Razgovor nije pronađen.");

            if (effectiveTenantId.HasValue && session.TenantId != effectiveTenantId)
                session.TenantId = effectiveTenantId;

            if (session.Messages.Count == 0 && (session.Title == "Novi razgovor" || string.IsNullOrWhiteSpace(session.Title)))
            {
                session.Title = prompt.Length <= 80 ? prompt : prompt[..77] + "…";
            }

            var userMsg = new AiChatMessage
            {
                SessionId = session.Id,
                Role = "user",
                Content = prompt,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.AiChatMessages.Add(userMsg);
            session.UpdatedAt = userMsg.CreatedAt;
            await db.SaveChangesAsync(ct);

            existingMessages = session.Messages.OrderBy(m => m.CreatedAt).ToList();
            if (!existingMessages.Any(m => m.Id == userMsg.Id))
                existingMessages.Add(userMsg);
        }

        // Kontekst aktivne firme za sistem prompt
        string tenantContext = "Nije odabrana aktivna firma.";
        if (effectiveTenantId.HasValue)
        {
            var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == effectiveTenantId.Value, ct);
            if (tenant is not null)
            {
                tenantContext = $"Aktivna firma: {tenant.Name} (šifra: {tenant.Code}, JIB: {tenant.TaxIdJib}, ID: {tenant.Id}, valuta: {tenant.Currency}).";
            }
        }

        var systemPrompt = $"""
            Ti si ugrađeni AI poslovni asistent u platformi BizTools (biztools.ba).
            Današnji datum: {DateOnly.FromDateTime(DateTime.UtcNow):dd.MM.yyyy.}
            Prijavljeni korisnik: {currentUser.Email ?? "korisnik"}
            {tenantContext}

            Stroga pravila:
            1. Odgovaraj jasno, koncizno i ljubazno na bosanskom jeziku (ijekavica).
            2. NIKADA ne izmišljaj niti ručno računaj finansijske iznose — uvijek pozovi odgovarajući alat (tool) da dobiješ tačne podatke iz baze ili determinističkog obračuna.
            3. Koristi ID aktivne firme iz konteksta kada alat traži tenantId, bez traženja UUID-a od korisnika.
            4. Ne prikazuj interne UUID identifikatore korisniku osim ako ih izričito ne zatraži.
            5. Ako korisnik traži izmjenu, kreiranje ili brisanje podataka, objasni mu kako to uraditi na odgovarajućem ekranu u BizTools aplikaciji (u ugrađenom chatu su dostupni samo alati za čitanje i analizu).
            6. Formatiraj brojeve pregledno (npr. 12.345,67 BAM) i koristi kratke liste ili tabele kada je preglednije.
            """;

        // Posljednjih 20 poruka istorije za kontekst
        var history = existingMessages
            .TakeLast(20)
            .Select(m => new AiConversationTurn(m.Role, m.Content))
            .ToList();

        var authorizedTools = await DiscoverAuthorizedReadToolsAsync(effectiveTenantId, ct);
        var toolMap = authorizedTools.ToDictionary(t => t.Definition.Name, StringComparer.Ordinal);
        var toolDefs = authorizedTools.Select(t => t.Definition).ToList();

        var completion = await aiClient.ChatWithToolsAsync(
            systemPrompt,
            history,
            toolDefs,
            async (toolName, argsJson, token) =>
            {
                if (!toolMap.TryGetValue(toolName, out var entry))
                    return JsonSerializer.Serialize(new { greska = $"Alat '{toolName}' nije dostupan." }, JsonOpts);

                return await InvokeMcpToolInProcessAsync(entry, argsJson, token);
            },
            effectiveTenantId,
            ct);

        var assistantMsg = new AiChatMessage
        {
            SessionId = session.Id,
            Role = "assistant",
            Content = completion.Content,
            ToolsUsedJson = completion.ToolsUsed.Count > 0 ? JsonSerializer.Serialize(completion.ToolsUsed, JsonOpts) : null,
            Provider = completion.Provider,
            Model = completion.Model,
            CreatedAt = DateTimeOffset.UtcNow
        };

        using (rlsBypass.BeginBypass())
        {
            db.AiChatMessages.Add(assistantMsg);
            var s = await db.AiChatSessions.FirstOrDefaultAsync(x => x.Id == session.Id, ct);
            if (s is not null) s.UpdatedAt = assistantMsg.CreatedAt;
            await db.SaveChangesAsync(ct);
        }

        return MapMessageDto(assistantMsg);
    }

    private sealed record BoundTool(AiToolDefinition Definition, Type DeclaringType, MethodInfo Method);

    private async Task<List<BoundTool>> DiscoverAuthorizedReadToolsAsync(Guid? activeTenantId, CancellationToken ct)
    {
        var enabledModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (activeTenantId.HasValue)
        {
            foreach (var mod in registeredModules)
            {
                if (await entitlementService.IsModuleEnabledAsync(activeTenantId.Value, mod.ModuleKey, ct))
                    enabledModules.Add(mod.ModuleKey);
            }
        }
        else
        {
            foreach (var mod in registeredModules)
                enabledModules.Add(mod.ModuleKey);
        }

        var allToolTypes = CoreToolTypes
            .Concat(registeredModules.SelectMany(m => m.McpToolTypes))
            .Distinct()
            .ToList();

        var result = new List<BoundTool>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var type in allToolTypes)
        {
            var typeModules = type.GetCustomAttributes<RequiresModuleAttribute>(true).Select(a => a.ModuleKey).ToList();
            if (typeModules.Any(m => !enabledModules.Contains(m)))
                continue;

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var toolAttr = method.GetCustomAttribute<McpServerToolAttribute>();
                if (toolAttr is null || !toolAttr.ReadOnly)
                    continue;

                var methodModules = method.GetCustomAttributes<RequiresModuleAttribute>(true).Select(a => a.ModuleKey).ToList();
                if (methodModules.Any(m => !enabledModules.Contains(m)))
                    continue;

                if (!UserSatisfiesPermissions(type, method))
                    continue;

                var name = toolAttr.Name ?? method.Name;
                if (!seenNames.Add(name))
                    continue;

                var desc = method.GetCustomAttribute<DescriptionAttribute>()?.Description ?? name;
                if (desc.Length > 400) desc = desc[..400];

                var schema = BuildGeminiSafeParametersSchema(method);
                result.Add(new BoundTool(new AiToolDefinition(name, desc, schema), type, method));
            }
        }

        return result;
    }

    private bool UserSatisfiesPermissions(Type type, MethodInfo method)
    {
        foreach (var attr in type.GetCustomAttributes<HasPermissionAttribute>(true)
                     .Concat(method.GetCustomAttributes<HasPermissionAttribute>(true)))
        {
            if (!currentUser.HasPermission(attr.Permission))
                return false;
        }

        foreach (var attr in type.GetCustomAttributes<HasAnyPermissionAttribute>(true)
                     .Concat(method.GetCustomAttributes<HasAnyPermissionAttribute>(true)))
        {
            if (!attr.PermissionsList.Any(currentUser.HasPermission))
                return false;
        }

        return true;
    }

    private async Task<string> InvokeMcpToolInProcessAsync(BoundTool entry, string argsJson, CancellationToken ct)
    {
        try
        {
            var instance = ActivatorUtilities.CreateInstance(serviceProvider, entry.DeclaringType);
            var parameters = entry.Method.GetParameters();
            var invokeArgs = new object?[parameters.Length];

            using var argsDoc = string.IsNullOrWhiteSpace(argsJson)
                ? JsonDocument.Parse("{}")
                : JsonDocument.Parse(argsJson);
            var root = argsDoc.RootElement;

            for (var i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                if (p.ParameterType == typeof(CancellationToken))
                {
                    invokeArgs[i] = ct;
                    continue;
                }

                if (root.ValueKind == JsonValueKind.Object &&
                    TryGetPropertyCaseInsensitive(root, p.Name ?? "", out var propVal) &&
                    propVal.ValueKind != JsonValueKind.Null)
                {
                    invokeArgs[i] = DeserializeArg(propVal, p.ParameterType);
                }
                else if (p.HasDefaultValue)
                {
                    invokeArgs[i] = p.DefaultValue;
                }
                else
                {
                    invokeArgs[i] = p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null;
                }
            }

            var rawResult = entry.Method.Invoke(instance, invokeArgs);
            if (rawResult is Task<string> stringTask)
                return await stringTask;
            if (rawResult is Task task)
            {
                await task;
                var resultProp = task.GetType().GetProperty("Result");
                return resultProp?.GetValue(task)?.ToString() ?? "{}";
            }
            return rawResult?.ToString() ?? "{}";
        }
        catch (TargetInvocationException tie) when (tie.InnerException is DomainException dex)
        {
            return JsonSerializer.Serialize(new { greska = dex.Message, kod = dex.Code }, JsonOpts);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Greška pri pozivu alata {Tool} iz ugrađenog AI asistenta.", entry.Definition.Name);
            return JsonSerializer.Serialize(new { greska = "Izvršavanje alata nije uspjelo. Provjerite parametre." }, JsonOpts);
        }
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
            return true;
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static object? DeserializeArg(JsonElement el, Type targetType)
    {
        var nonNullType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (nonNullType == typeof(string))
            return el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText();
        if (nonNullType == typeof(Guid))
            return el.ValueKind == JsonValueKind.String && Guid.TryParse(el.GetString(), out var g) ? g : Guid.Empty;
        if (nonNullType == typeof(DateOnly))
            return el.ValueKind == JsonValueKind.String && DateOnly.TryParse(el.GetString(), out var d) ? d : default;
        if (nonNullType.IsEnum)
            return el.ValueKind == JsonValueKind.String && Enum.TryParse(nonNullType, el.GetString(), true, out var e)
                ? e
                : Enum.ToObject(nonNullType, el.ValueKind == JsonValueKind.Number ? el.GetInt32() : 0);

        return JsonSerializer.Deserialize(el.GetRawText(), targetType, JsonOpts);
    }

    /// <summary>
    /// Gradi čist JSON Schema bez $schema, additionalProperties i oneOf radi 100% kompatibilnosti sa Google Gemini API.
    /// </summary>
    private static JsonElement BuildGeminiSafeParametersSchema(MethodInfo method)
    {
        var properties = new Dictionary<string, object>();
        var required = new List<string>();

        foreach (var p in method.GetParameters())
        {
            if (p.ParameterType == typeof(CancellationToken))
                continue;
            var name = p.Name;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            var desc = p.GetCustomAttribute<DescriptionAttribute>()?.Description;
            var nonNull = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
            var schemaObj = BuildTypeSchema(nonNull, desc);
            properties[name] = schemaObj;

            var isNullable = Nullable.GetUnderlyingType(p.ParameterType) is not null
                             || p.HasDefaultValue
                             || (!p.ParameterType.IsValueType && new NullabilityInfoContext().Create(p).ReadState == NullabilityState.Nullable);
            if (!isNullable)
                required.Add(name);
        }

        var root = new Dictionary<string, object>
        {
            ["type"] = "object",
            ["properties"] = properties
        };
        if (required.Count > 0)
            root["required"] = required;

        return JsonSerializer.SerializeToElement(root, JsonOpts);
    }

    private static Dictionary<string, object> BuildTypeSchema(Type type, string? description)
    {
        var dict = new Dictionary<string, object>();
        if (type == typeof(string) || type == typeof(Guid) || type == typeof(DateOnly) || type == typeof(DateTime) || type == typeof(DateTimeOffset))
        {
            dict["type"] = "string";
        }
        else if (type == typeof(bool))
        {
            dict["type"] = "boolean";
        }
        else if (type == typeof(int) || type == typeof(long) || type == typeof(short))
        {
            dict["type"] = "integer";
        }
        else if (type == typeof(decimal) || type == typeof(double) || type == typeof(float))
        {
            dict["type"] = "number";
        }
        else if (type.IsEnum)
        {
            dict["type"] = "string";
            dict["enum"] = Enum.GetNames(type);
        }
        else if (type.IsArray || (type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)))
        {
            var elemType = type.IsArray ? type.GetElementType()! : type.GetGenericArguments().FirstOrDefault() ?? typeof(string);
            dict["type"] = "array";
            dict["items"] = BuildTypeSchema(elemType, null);
        }
        else
        {
            dict["type"] = "string";
        }

        if (!string.IsNullOrWhiteSpace(description))
            dict["description"] = description.Length > 250 ? description[..250] : description;

        return dict;
    }

    private async Task<(int Limit, int UsedToday)> GetQuotaAsync(Guid userId, CancellationToken ct)
    {
        var startOfDay = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
        using (rlsBypass.BeginBypass())
        {
            var setting = await db.AiPlatformSettings.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Key == AiPlatformSetting.DefaultKey, ct);
            var limit = setting?.DailyMessageLimitPerUser ?? 100;

            var used = await db.AiChatMessages.AsNoTracking()
                .CountAsync(m => m.Role == "user" && m.CreatedAt >= startOfDay && m.Session.UserId == userId, ct);
            return (limit, used);
        }
    }

    private Guid RequireUserId() =>
        currentUser.UserId ?? throw DomainException.Forbidden("ai.auth_required", "Prijava je obavezna.");

    private static AiChatSessionDetailDto MapSessionDetail(AiChatSession s) =>
        new(
            s.Id,
            s.TenantId,
            s.Title,
            s.CreatedAt,
            s.UpdatedAt,
            s.Messages.OrderBy(m => m.CreatedAt).Select(MapMessageDto).ToList());

    private static AiChatMessageDto MapMessageDto(AiChatMessage m)
    {
        List<string> tools = [];
        if (!string.IsNullOrWhiteSpace(m.ToolsUsedJson))
        {
            try { tools = JsonSerializer.Deserialize<List<string>>(m.ToolsUsedJson, JsonOpts) ?? []; }
            catch { }
        }
        return new AiChatMessageDto(m.Id, m.Role, m.Content, tools, m.Provider, m.Model, m.CreatedAt);
    }
}
