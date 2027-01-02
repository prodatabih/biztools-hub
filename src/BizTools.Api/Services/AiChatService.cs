using System.ComponentModel;
using System.Reflection;
using System.Text;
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
    int AvailableReadToolsCount,
    int AvailableWriteToolsCount = 0);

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

public sealed record AiChatPendingActionDto(
    Guid Id,
    Guid SessionId,
    string ToolName,
    string ToolTitle,
    bool IsDestructive,
    string ArgumentsJson,
    string Summary,
    string Status,
    string? ResultJson,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ResolvedAt);

public sealed record AiChatSessionDetailDto(
    Guid Id,
    Guid? TenantId,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<AiChatMessageDto> Messages,
    IReadOnlyList<AiChatPendingActionDto> PendingActions,
    IReadOnlyList<ChatUploadedFileInfo> AttachedFiles);

public sealed record CreateAiChatSessionRequest(Guid? TenantId, string? Title);
public sealed record SendAiChatMessageRequest(string Content, Guid? TenantId, IReadOnlyList<Guid>? FileIds = null);

/// <summary>
/// Ugrađeni Chat-First ERP AI asistent (biztools.ba/ai-asistent):
/// - koristi centralni IPlatformAiClient po hijerarhiji (ključ firme -> odobreni zajednički AI),
/// - izlaže SVE alate za čitanje i pisanje na koje ulogovani korisnik ima pravo (100% MCP paritet),
/// - svaku akciju upisa/izmjene/brisanja zaustavlja na Human-in-the-loop kartici potvrde ('Potvrdi i izvrši'),
/// - podržava direktno prilaganje Excel/CSV/XML/PDF fajlova za deterministički C# uvoz bez halucinacija.
/// </summary>
public sealed class AiChatService(
    CoreDbContext db,
    IRlsBypassAccessor rlsBypass,
    ICurrentUser currentUser,
    ITenantScopeGuard tenantScopeGuard,
    IPlatformAiClient aiClient,
    IPlatformFileInbox fileInbox,
    IModuleEntitlementService entitlementService,
    IEnumerable<IBizToolsModule> registeredModules,
    IServiceProvider serviceProvider,
    ILogger<AiChatService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private const int MaxDirectToolsForLlm = 116;

    private static readonly Type[] CoreToolTypes =
    [
        typeof(McpGeneralTools),
        typeof(McpTenantTools),
        typeof(McpPartnerTools),
        typeof(McpAccountTools),
        typeof(McpRegulatoryTools),
        typeof(McpAdminTools),
        typeof(McpAuditTools),
        typeof(McpChatFileTools)
    ];

    private static readonly HashSet<string> PinnedToolNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ko_sam_ja", "lista_firmi", "detalji_firme", "kreiraj_firmu",
        "moji_ucitani_fajlovi", "kreiraj_link_za_ucitavanje_fajla",
        "lista_partnera", "kreiraj_partnera", "detalji_partnera",
        "kontni_plan", "pretraga", "komandna_tabla",
        "periodi", "kreiraj_period", "kreiraj_periode_masovno", "zakljucaj_period", "otkljucaj_period", "obrisi_period", "obrisi_periode_masovno",
        "kartica_konta", "uvezi_ucitanu_karticu_konta", "uvezi_karticu_konta",
        "bruto_bilans", "uvezi_ucitani_bruto_bilans", "uvezi_bruto_bilans",
        "status_uvoza", "lista_uvoza_poslova",
        "finansijski_izvjestaj", "zvanicni_finansijski_izvjestaj", "sacuvani_izvjestaji", "generisi_izvjestaj", "obrisi_nacrt_izvjestaja",
        "bilans_stanja", "bilans_uspjeha", "novcani_tok", "finansijski_pokazatelji",
        "lista_anomalija", "starosna_struktura", "top_partneri",
        "obracunaj_zateznu_kamatu", "lista_kamatnih_listova", "kreiraj_kamatni_list",
        "lista_kredita", "zakonske_stope"
    };

    public async Task<AiChatStatusDto> GetStatusAsync(Guid? tenantId, CancellationToken ct = default)
    {
        var userId = RequireUserId();
        if (tenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(tenantId.Value, ct);

        var isGlobalAdmin = currentUser.HasPermission(CorePermissions.AdminUsersWrite);
        var cfg = (tenantId.HasValue || isGlobalAdmin)
            ? await aiClient.GetEffectiveConfigInfoAsync(tenantId, ct)
            : new AiEffectiveConfigInfo("Mock", "mock", false, true, "TenantNotConfigured");

        var (limit, usedToday) = await GetQuotaAsync(userId, ct);
        var tools = await DiscoverAuthorizedToolsAsync(tenantId, ct);

        return new AiChatStatusDto(
            IsConfigured: cfg.IsConfigured,
            IsChatEnabled: cfg.IsChatEnabled,
            Provider: cfg.Provider,
            Model: cfg.Model,
            Source: cfg.Source,
            DailyLimit: limit,
            UsedToday: usedToday,
            AvailableReadToolsCount: tools.Count(t => t.IsReadOnly),
            AvailableWriteToolsCount: tools.Count(t => !t.IsReadOnly));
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

        return new AiChatSessionDetailDto(entity.Id, entity.TenantId, entity.Title, entity.CreatedAt, entity.UpdatedAt, [], [], []);
    }

    public async Task<AiChatSessionDetailDto> GetSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        var userId = RequireUserId();
        AiChatSession session;
        List<AiChatPendingAction> pendingActions;
        using (rlsBypass.BeginBypass())
        {
            session = await db.AiChatSessions
                .AsNoTracking()
                .Include(s => s.Messages.OrderBy(m => m.CreatedAt))
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct)
                ?? throw DomainException.NotFound("ai.session_not_found", "Razgovor nije pronađen.");

            pendingActions = await db.AiChatPendingActions
                .AsNoTracking()
                .Where(a => a.SessionId == sessionId && a.UserId == userId)
                .OrderByDescending(a => a.CreatedAt)
                .Take(20)
                .ToListAsync(ct);
        }

        var files = await fileInbox.ListMyFilesAsync(session.TenantId, sessionId, ct);
        return MapSessionDetail(session, pendingActions, files);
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

        // Poveži priložene fajlove sa ovom sesijom
        var attachedNames = new List<string>();
        if (req.FileIds is { Count: > 0 })
        {
            using (rlsBypass.BeginBypass())
            {
                var filesToAttach = await db.ChatUploadedFiles
                    .Where(f => req.FileIds.Contains(f.Id) && f.OwnerUserId == userId && f.ExpiresAt > DateTimeOffset.UtcNow)
                    .ToListAsync(ct);
                foreach (var f in filesToAttach)
                {
                    f.ChatSessionId = sessionId;
                    if (f.TenantId is null && effectiveTenantId.HasValue)
                        f.TenantId = effectiveTenantId;
                    attachedNames.Add(f.FileName);
                }
                await db.SaveChangesAsync(ct);
            }
        }

        var storedUserContent = attachedNames.Count > 0
            ? $"{prompt}\n\n[Priloženi fajlovi: {string.Join(", ", attachedNames)}]"
            : prompt;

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
                Content = storedUserContent,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.AiChatMessages.Add(userMsg);
            session.UpdatedAt = userMsg.CreatedAt;
            await db.SaveChangesAsync(ct);

            existingMessages = session.Messages.OrderBy(m => m.CreatedAt).ToList();
            if (!existingMessages.Any(m => m.Id == userMsg.Id))
                existingMessages.Add(userMsg);
        }

        // Kontekst aktivne firme + učitanih fajlova
        string tenantContext = "Nije odabrana aktivna firma.";
        if (effectiveTenantId.HasValue)
        {
            var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == effectiveTenantId.Value, ct);
            if (tenant is not null)
            {
                tenantContext = $"Aktivna firma: {tenant.Name} (šifra: {tenant.Code}, JIB: {tenant.TaxIdJib}, ID: {tenant.Id}, valuta: {tenant.Currency}).";
            }
        }

        var sessionFiles = await fileInbox.ListMyFilesAsync(effectiveTenantId, sessionId, ct);
        var recentFiles = sessionFiles.Count > 0
            ? sessionFiles
            : await fileInbox.ListMyFilesAsync(effectiveTenantId, null, ct);

        var fileLookup = recentFiles.ToDictionary(f => f.Id, f => f);
        var filesContext = BuildFilesContext(recentFiles);

        var authorizedTools = await DiscoverAuthorizedToolsAsync(effectiveTenantId, ct);
        var allToolMap = authorizedTools.ToDictionary(t => t.Definition.Name, StringComparer.Ordinal);
        var (selectedToolDefs, hasMetaSearch) = SelectToolsForLlm(authorizedTools, existingMessages);

        var metaHint = hasMetaSearch
            ? "8. Ako ti zatreba alat koji nije na početnoj listi, pozovi pronadji_alat(upit) i zatim pozovi_alat(nazivAlata, argumentiJson)."
            : "";

        var systemPrompt = $"""
            Ti si ugrađeni Chat-First ERP asistent u platformi BizTools (biztools.ba).
            Današnji datum: {DateOnly.FromDateTime(DateTime.UtcNow):dd.MM.yyyy.}
            Prijavljeni korisnik: {currentUser.Email ?? "korisnik"}
            {tenantContext}
            {filesContext}

            Stroga pravila:
            1. Odgovaraj jasno, koncizno i ljubazno na bosanskom jeziku (ijekavica).
            2. NIKADA ne izmišljaj niti ručno računaj finansijske iznose — uvijek pozovi odgovarajući alat (tool) da dobiješ tačne podatke iz baze ili determinističkog obračuna.
            3. Koristi ID aktivne firme iz konteksta kada alat traži firmaId/tenantId, bez traženja UUID-a od korisnika.
            4. Ne prikazuj interne UUID identifikatore korisniku osim ako ih izričito ne zatraži.
            5. Imaš pristup SVIM alatima za čitanje i pisanje na koje korisnik ima ovlaštenje. Kada korisnik zatraži kreiranje, uvoz, izmjenu ili brisanje, SLOBODNO pozovi odgovarajući alat — sistem će automatski kreirati karticu za potvrdu ('Potvrdi i izvrši') prije stvarnog upisa u bazu. Kada alat vrati CEKA_POTVRDU_KORISNIKA, ukratko objasni šta će akcija uraditi i pozovi korisnika da klikne dugme 'Potvrdi i izvrši'.
            6. Kada korisnik priloži Excel (.xlsx/.xls), CSV ili XML fajl za glavnu knjigu / karticu konta ili bruto bilans, OBAVEZNO koristi uvezi_ucitanu_karticu_konta ili uvezi_ucitani_bruto_bilans sa odgovarajućim fajlId iz liste priloženih fajlova (ako traženi fiskalni period još ne postoji, možeš ga prvo otvoriti alatom otvori_period).
            7. Formatiraj brojeve pregledno (npr. 12.345,67 BAM) i koristi kratke liste ili tabele kada je preglednije.
            {metaHint}
            """;

        var history = existingMessages
            .TakeLast(20)
            .Select(m => new AiConversationTurn(m.Role, m.Content))
            .ToList();

        var completion = await aiClient.ChatWithToolsAsync(
            systemPrompt,
            history,
            selectedToolDefs,
            async (toolName, argsJson, token) =>
                await HandleLlmToolCallAsync(sessionId, userId, effectiveTenantId, toolName, argsJson, allToolMap, fileLookup, token),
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

    public async Task<AiChatPendingActionDto> ConfirmPendingActionAsync(
        Guid sessionId,
        Guid actionId,
        CancellationToken ct = default)
    {
        var userId = RequireUserId();
        AiChatPendingAction action;
        using (rlsBypass.BeginBypass())
        {
            action = await db.AiChatPendingActions
                .FirstOrDefaultAsync(a => a.Id == actionId && a.SessionId == sessionId && a.UserId == userId, ct)
                ?? throw DomainException.NotFound("ai.action_not_found", "Akcija za potvrdu nije pronađena.");
        }

        if (!string.Equals(action.Status, "Pending", StringComparison.OrdinalIgnoreCase))
            throw DomainException.Conflict("ai.action_already_resolved", "Ova akcija je već obrađena.");

        if (action.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            using (rlsBypass.BeginBypass())
            {
                var tracked = await db.AiChatPendingActions.FirstOrDefaultAsync(a => a.Id == actionId, ct);
                if (tracked is not null)
                {
                    tracked.Status = "Cancelled";
                    tracked.ResolvedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(ct);
                }
            }
            throw DomainException.PreconditionFailed("ai.action_expired", "Rok za potvrdu ove akcije je istekao. Zatražite akciju ponovo u chatu.");
        }

        if (action.TenantId.HasValue)
            await tenantScopeGuard.EnsureCanReadTenantAsync(action.TenantId.Value, ct);

        // Ponovna provjera ovlaštenja i aktivnih modula u trenutku stvarnog izvršavanja!
        var authorizedTools = await DiscoverAuthorizedToolsAsync(action.TenantId, ct);
        var entry = authorizedTools.FirstOrDefault(t => string.Equals(t.Definition.Name, action.ToolName, StringComparison.Ordinal))
            ?? throw DomainException.Forbidden("ai.action_forbidden", $"Nemate ovlaštenje za izvršavanje akcije '{action.ToolTitle}'.");

        var rawResult = await InvokeMcpToolInProcessAsync(entry, action.ArgumentsJson, ct);
        var isError = IsToolErrorPayload(rawResult);
        var now = DateTimeOffset.UtcNow;

        using (rlsBypass.BeginBypass())
        {
            var tracked = await db.AiChatPendingActions.FirstOrDefaultAsync(a => a.Id == actionId, ct)!;
            tracked!.Status = isError ? "Failed" : "Executed";
            tracked.ResultJson = rawResult.Length > 16000 ? rawResult[..16000] : rawResult;
            tracked.ResolvedAt = now;

            var msgContent = isError
                ? $"✕ Akcija „{action.ToolTitle}“ nije uspjela:\n{FormatResultForChat(rawResult)}"
                : $"✓ Akcija „{action.ToolTitle}“ je uspješno izvršena.\n\n{FormatResultForChat(rawResult)}";

            db.AiChatMessages.Add(new AiChatMessage
            {
                SessionId = sessionId,
                Role = "assistant",
                Content = msgContent,
                ToolsUsedJson = JsonSerializer.Serialize(new[] { action.ToolName }, JsonOpts),
                Provider = "BizTools",
                Model = "izvršeno",
                CreatedAt = now
            });

            var session = await db.AiChatSessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct);
            if (session is not null) session.UpdatedAt = now;

            await db.SaveChangesAsync(ct);
            return MapPendingActionDto(tracked);
        }
    }

    public async Task<AiChatPendingActionDto> CancelPendingActionAsync(
        Guid sessionId,
        Guid actionId,
        CancellationToken ct = default)
    {
        var userId = RequireUserId();
        using (rlsBypass.BeginBypass())
        {
            var action = await db.AiChatPendingActions
                .FirstOrDefaultAsync(a => a.Id == actionId && a.SessionId == sessionId && a.UserId == userId, ct)
                ?? throw DomainException.NotFound("ai.action_not_found", "Akcija nije pronađena.");

            if (string.Equals(action.Status, "Pending", StringComparison.OrdinalIgnoreCase))
            {
                action.Status = "Cancelled";
                action.ResolvedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
            }

            return MapPendingActionDto(action);
        }
    }

    private async Task<string> HandleLlmToolCallAsync(
        Guid sessionId,
        Guid userId,
        Guid? effectiveTenantId,
        string toolName,
        string argsJson,
        Dictionary<string, BoundTool> allToolMap,
        Dictionary<Guid, ChatUploadedFileInfo> fileLookup,
        CancellationToken ct)
    {
        // Meta-alati za slučaj kada postoji >116 ovlaštenih alata
        if (string.Equals(toolName, "pronadji_alat", StringComparison.Ordinal))
        {
            return HandleSearchToolsMeta(argsJson, allToolMap);
        }

        if (string.Equals(toolName, "pozovi_alat", StringComparison.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
                var targetName = TryGetPropertyCaseInsensitive(doc.RootElement, "nazivAlata", out var n) ? n.GetString() ?? "" : "";
                var targetArgs = TryGetPropertyCaseInsensitive(doc.RootElement, "argumentiJson", out var a)
                    ? (a.ValueKind == JsonValueKind.String ? a.GetString() ?? "{}" : a.GetRawText())
                    : "{}";
                toolName = targetName;
                argsJson = targetArgs;
            }
            catch
            {
                return JsonSerializer.Serialize(new { greska = "Neispravni argumenti za pozovi_alat." }, JsonOpts);
            }
        }

        if (!allToolMap.TryGetValue(toolName, out var entry))
            return JsonSerializer.Serialize(new { greska = $"Alat '{toolName}' nije dostupan za vaše ovlaštenje." }, JsonOpts);

        // Read-only alati i kreiranje upload linka se izvršavaju odmah
        if (entry.IsReadOnly || string.Equals(toolName, "kreiraj_link_za_ucitavanje_fajla", StringComparison.Ordinal))
        {
            return await InvokeMcpToolInProcessAsync(entry, argsJson, ct);
        }

        // SVE akcije upisa, izmjene, uvoza ili brisanja idu na karticu potvrde (Human-in-the-loop)
        var normalizedArgs = string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson.Trim();
        var summary = BuildHumanActionSummary(entry, normalizedArgs, fileLookup);
        var now = DateTimeOffset.UtcNow;

        var pending = new AiChatPendingAction
        {
            SessionId = sessionId,
            UserId = userId,
            TenantId = effectiveTenantId,
            ToolName = entry.Definition.Name,
            ToolTitle = entry.Title,
            IsDestructive = entry.IsDestructive,
            ArgumentsJson = normalizedArgs,
            Summary = summary,
            Status = "Pending",
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(30)
        };

        using (rlsBypass.BeginBypass())
        {
            db.AiChatPendingActions.Add(pending);
            await db.SaveChangesAsync(ct);
        }

        return JsonSerializer.Serialize(new
        {
            status = "CEKA_POTVRDU_KORISNIKA",
            akcijaId = pending.Id,
            alat = pending.ToolName,
            naziv = pending.ToolTitle,
            destruktivno = pending.IsDestructive,
            sazetak = pending.Summary,
            poruka = "Akcija je pripremljena i korisniku je prikazana kartica potvrde sa dugmetom 'Potvrdi i izvrši'. Objasni ukratko šta će se izvršiti i pozovi korisnika da klikne 'Potvrdi i izvrši'."
        }, JsonOpts);
    }

    private static string HandleSearchToolsMeta(string argsJson, Dictionary<string, BoundTool> allToolMap)
    {
        var query = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
            if (TryGetPropertyCaseInsensitive(doc.RootElement, "upit", out var q))
                query = q.GetString() ?? string.Empty;
        }
        catch { }

        var tokens = Tokenize(query);
        var matches = allToolMap.Values
            .Select(t => new { Tool = t, Score = ScoreTool(t, tokens) })
            .Where(x => tokens.Count == 0 || x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Take(15)
            .Select(x => new
            {
                naziv = x.Tool.Definition.Name,
                naslov = x.Tool.Title,
                samoCitanje = x.Tool.IsReadOnly,
                destruktivno = x.Tool.IsDestructive,
                opis = x.Tool.Definition.Description,
                parametri = x.Tool.Definition.ParametersSchema
            })
            .ToList();

        return JsonSerializer.Serialize(new { pronadjeno = matches.Count, alati = matches }, JsonOpts);
    }

    private static (List<AiToolDefinition> Selected, bool HasMetaSearch) SelectToolsForLlm(
        List<BoundTool> authorizedTools,
        List<AiChatMessage> recentMessages)
    {
        if (authorizedTools.Count <= MaxDirectToolsForLlm)
            return (authorizedTools.Select(t => t.Definition).ToList(), false);

        var recentUserText = string.Join(" ", recentMessages
            .Where(m => m.Role == "user")
            .TakeLast(3)
            .Select(m => m.Content));
        var tokens = Tokenize(recentUserText);

        var selected = authorizedTools
            .OrderByDescending(t => PinnedToolNames.Contains(t.Definition.Name) ? 100 : 0)
            .ThenByDescending(t => ScoreTool(t, tokens))
            .ThenBy(t => t.Definition.Name, StringComparer.Ordinal)
            .Take(MaxDirectToolsForLlm)
            .Select(t => t.Definition)
            .ToList();

        // Dodaj 2 meta-alata da i preostali alati iznad limita 116 ostanu 100% dostupni
        var searchSchema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                upit = new { type = "string", description = "Ključne riječi za pretragu dodatnih BizTools alata (npr. 'budžet', 'kredit', 'šablon', 'korisnik')." }
            },
            required = new[] { "upit" }
        }, JsonOpts);

        var invokeSchema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                nazivAlata = new { type = "string", description = "Tačan naziv alata pronađenog putem pronadji_alat." },
                argumentiJson = new { type = "string", description = "JSON objekat sa parametrima za izabrani alat." }
            },
            required = new[] { "nazivAlata", "argumentiJson" }
        }, JsonOpts);

        selected.Add(new AiToolDefinition(
            "pronadji_alat",
            "Pretražuje dodatne ovlaštene BizTools alate ako traženi alat nije na početnoj listi.",
            searchSchema));
        selected.Add(new AiToolDefinition(
            "pozovi_alat",
            "Poziva bilo koji ovlašteni BizTools alat pronađen putem pronadji_alat (akcije upisa i dalje prolaze kroz potvrdu korisnika).",
            invokeSchema));

        return (selected, true);
    }

    private static List<string> Tokenize(string text) =>
        text.ToLowerInvariant()
            .Split([' ', '\t', '\r', '\n', ',', '.', ';', ':', '!', '?', '-', '_', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 3)
            .Distinct()
            .ToList();

    private static int ScoreTool(BoundTool tool, List<string> tokens)
    {
        if (tokens.Count == 0) return 0;
        var haystack = $"{tool.Definition.Name} {tool.Title} {tool.Definition.Description}".ToLowerInvariant();
        var score = 0;
        foreach (var tok in tokens)
        {
            if (haystack.Contains(tok, StringComparison.Ordinal))
                score += 10;
        }
        return score;
    }

    private static string BuildFilesContext(IReadOnlyList<ChatUploadedFileInfo> files)
    {
        if (files.Count == 0)
            return "Priloženi fajlovi: nema učitanih fajlova u ovom razgovoru.";

        var sb = new StringBuilder();
        sb.AppendLine("Priloženi fajlovi dostupni za deterministički C# uvoz:");
        foreach (var f in files.Take(10))
        {
            var sizeKb = Math.Max(1, f.SizeBytes / 1024);
            var status = f.ProcessedAt.HasValue ? $"već obrađen ({f.ProcessingSummary})" : "spreman za uvoz";
            sb.AppendLine($"- \"{f.FileName}\" (fajlId: {f.Id}, {sizeKb} KB, {status})");
        }
        return sb.ToString().TrimEnd();
    }

    private static string BuildHumanActionSummary(
        BoundTool entry,
        string argsJson,
        Dictionary<Guid, ChatUploadedFileInfo> fileLookup)
    {
        var parts = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Null) continue;
                    var key = prop.Name;

                    if (string.Equals(key, "fajlId", StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.ValueKind == JsonValueKind.String &&
                        Guid.TryParse(prop.Value.GetString(), out var fid) &&
                        fileLookup.TryGetValue(fid, out var fileInfo))
                    {
                        parts.Add($"Fajl: {fileInfo.FileName}");
                        continue;
                    }

                    // Sakrij sirove interne GUID-ove radi preglednosti
                    if (prop.Value.ValueKind == JsonValueKind.String && Guid.TryParse(prop.Value.GetString(), out _))
                        continue;

                    var valStr = prop.Value.ValueKind switch
                    {
                        JsonValueKind.String => prop.Value.GetString() ?? "",
                        JsonValueKind.True => "Da",
                        JsonValueKind.False => "Ne",
                        JsonValueKind.Array => $"{prop.Value.GetArrayLength()} stavki",
                        JsonValueKind.Object => "strukturirani podaci",
                        _ => prop.Value.GetRawText()
                    };

                    if (string.IsNullOrWhiteSpace(valStr)) continue;
                    if (valStr.Length > 80) valStr = valStr[..77] + "…";
                    parts.Add($"{key}: {valStr}");
                }
            }
        }
        catch { }

        var summary = parts.Count > 0 ? $"{entry.Title} ({string.Join(" · ", parts)})" : entry.Title;
        return summary.Length > 980 ? summary[..980] : summary;
    }

    private static bool IsToolErrorPayload(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                return doc.RootElement.TryGetProperty("greska", out _)
                       || doc.RootElement.TryGetProperty("error", out _)
                       || (doc.RootElement.TryGetProperty("ok", out var okProp) && okProp.ValueKind == JsonValueKind.False);
            }
        }
        catch { }
        return false;
    }

    private static string FormatResultForChat(string rawJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return rawJson.Length > 1500 ? rawJson[..1500] + "…" : rawJson;

            if (doc.RootElement.TryGetProperty("greska", out var g))
                return g.GetString() ?? rawJson;

            var lines = new List<string>();
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Null) continue;
                if (prop.Value.ValueKind == JsonValueKind.String && Guid.TryParse(prop.Value.GetString(), out _))
                    continue;
                if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    if (prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() <= 12)
                    {
                        var items = prop.Value.EnumerateArray()
                            .Where(x => x.ValueKind == JsonValueKind.String)
                            .Select(x => x.GetString())
                            .Where(x => !string.IsNullOrWhiteSpace(x))
                            .ToList();
                        if (items.Count > 0)
                            lines.Add($"• {prop.Name}: {string.Join(", ", items)}");
                    }
                    continue;
                }

                var v = prop.Value.ValueKind switch
                {
                    JsonValueKind.True => "Da",
                    JsonValueKind.False => "Ne",
                    JsonValueKind.String => prop.Value.GetString() ?? "",
                    _ => prop.Value.GetRawText()
                };
                if (!string.IsNullOrWhiteSpace(v))
                    lines.Add($"• {prop.Name}: {v}");
            }

            return lines.Count > 0 ? string.Join("\n", lines.Take(14)) : "Operacija je završena.";
        }
        catch
        {
            return rawJson.Length > 1200 ? rawJson[..1200] + "…" : rawJson;
        }
    }

    private sealed record BoundTool(
        AiToolDefinition Definition,
        Type DeclaringType,
        MethodInfo Method,
        string Title,
        bool IsReadOnly,
        bool IsDestructive);

    private async Task<List<BoundTool>> DiscoverAuthorizedToolsAsync(Guid? activeTenantId, CancellationToken ct)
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
                if (toolAttr is null)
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

                var title = string.IsNullOrWhiteSpace(toolAttr.Title) ? name : toolAttr.Title;
                var schema = BuildGeminiSafeParametersSchema(method);
                result.Add(new BoundTool(
                    new AiToolDefinition(name, desc, schema),
                    type,
                    method,
                    title,
                    toolAttr.ReadOnly,
                    toolAttr.Destructive));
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
        catch (DomainException dex)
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
    /// Gradi čist JSON Schema bez $schema, additionalProperties i oneOf radi 100% kompatibilnosti sa Google Gemini, OpenAI i Anthropic API.
    /// Podržava i kompleksne DTO objekte/rekorde rekurzivno do dubine 4.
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
            var schemaObj = BuildTypeSchema(nonNull, desc, depth: 0);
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

    private static Dictionary<string, object> BuildTypeSchema(Type type, string? description, int depth)
    {
        var nonNull = Nullable.GetUnderlyingType(type) ?? type;
        var dict = new Dictionary<string, object>();

        if (nonNull == typeof(string) || nonNull == typeof(Guid) || nonNull == typeof(DateOnly) || nonNull == typeof(DateTime) || nonNull == typeof(DateTimeOffset))
        {
            dict["type"] = "string";
        }
        else if (nonNull == typeof(bool))
        {
            dict["type"] = "boolean";
        }
        else if (nonNull == typeof(int) || nonNull == typeof(long) || nonNull == typeof(short))
        {
            dict["type"] = "integer";
        }
        else if (nonNull == typeof(decimal) || nonNull == typeof(double) || nonNull == typeof(float))
        {
            dict["type"] = "number";
        }
        else if (nonNull.IsEnum)
        {
            dict["type"] = "string";
            dict["enum"] = Enum.GetNames(nonNull);
        }
        else if (nonNull.IsArray || (nonNull.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(nonNull)))
        {
            var elemType = nonNull.IsArray ? nonNull.GetElementType()! : nonNull.GetGenericArguments().FirstOrDefault() ?? typeof(string);
            dict["type"] = "array";
            dict["items"] = BuildTypeSchema(elemType, null, depth + 1);
        }
        else if (depth < 3 && (nonNull.IsClass || (nonNull.IsValueType && !nonNull.IsPrimitive)))
        {
            var props = new Dictionary<string, object>();
            foreach (var prop in nonNull.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead) continue;
                var propName = JsonNamingPolicy.CamelCase.ConvertName(prop.Name);
                var propDesc = prop.GetCustomAttribute<DescriptionAttribute>()?.Description;
                props[propName] = BuildTypeSchema(prop.PropertyType, propDesc, depth + 1);
            }

            if (props.Count > 0)
            {
                dict["type"] = "object";
                dict["properties"] = props;
            }
            else
            {
                dict["type"] = "string";
            }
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

    private static AiChatSessionDetailDto MapSessionDetail(
        AiChatSession s,
        IReadOnlyList<AiChatPendingAction> pendingActions,
        IReadOnlyList<ChatUploadedFileInfo> attachedFiles) =>
        new(
            s.Id,
            s.TenantId,
            s.Title,
            s.CreatedAt,
            s.UpdatedAt,
            s.Messages.OrderBy(m => m.CreatedAt).Select(MapMessageDto).ToList(),
            pendingActions.Select(MapPendingActionDto).ToList(),
            attachedFiles);

    private static AiChatPendingActionDto MapPendingActionDto(AiChatPendingAction a) =>
        new(
            a.Id,
            a.SessionId,
            a.ToolName,
            a.ToolTitle,
            a.IsDestructive,
            a.ArgumentsJson,
            a.Summary,
            a.Status,
            a.ResultJson,
            a.CreatedAt,
            a.ExpiresAt,
            a.ResolvedAt);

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
