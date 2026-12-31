using BizTools.Api.Services;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Security;
using BizTools.Core.Infrastructure.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Controllers;

/// <summary>
/// Administratorsko upravljanje AI provajderom i šifrovanim API ključem (Gemini / OpenAI / Anthropic).
/// </summary>
[ApiController]
[Route("api/v1/admin/ai-settings")]
[Authorize]
public sealed class AiSettingsController(AiSettingsService settingsService) : ControllerBase
{
    [HttpGet]
    [HasPermission(CorePermissions.AdminUsersWrite)]
    [NoMcp("Administratorska konfiguracija AI provajdera i tajnog API ključa ne izlaže se eksternom MCP chatu.")]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        Ok(await settingsService.GetSettingsAsync(ct));

    [HttpPut]
    [HasPermission(CorePermissions.AdminUsersWrite)]
    [NoMcp("Izmjena tajnog AI API ključa je dozvoljena isključivo kroz web interfejs administratora.")]
    public async Task<IActionResult> Save([FromBody] SaveAiSettingsRequest req, CancellationToken ct) =>
        Ok(await settingsService.SaveSettingsAsync(req, ct));

    [HttpPost("test")]
    [HasPermission(CorePermissions.AdminUsersWrite)]
    [NoMcp("Testiranje konekcije ka eksternom LLM provajderu iz administratorske forme.")]
    public async Task<IActionResult> Test([FromBody] TestAiConnectionRequest req, CancellationToken ct) =>
        Ok(await settingsService.TestConnectionAsync(req, ct));

    [HttpPost("models")]
    [HasPermission(CorePermissions.AdminUsersWrite)]
    [NoMcp("Dohvatanje liste trenutno aktivnih modela od odabranog AI provajdera iz administratorske forme.")]
    public async Task<IActionResult> ListModels([FromBody] ListAiModelsRequest req, CancellationToken ct) =>
        Ok(await settingsService.ListModelsAsync(req, ct));
}

/// <summary>
/// Podešavanje AI provajdera i API ključa za pojedinačnu firmu (Administrator firme i Glavni administrator).
/// Samo Glavni administrator može uključiti opciju korištenja zajedničkog AI platforme.
/// </summary>
[ApiController]
[Route("api/v1/tenants/{tenantId:guid}/ai-settings")]
[Authorize]
public sealed class TenantAiSettingsController(AiSettingsService settingsService) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite)]
    [NoMcp("AI podešenja i maskirani API ključ firme uređuju se isključivo kroz web interfejs.")]
    public async Task<IActionResult> Get(Guid tenantId, CancellationToken ct) =>
        Ok(await settingsService.GetTenantSettingsAsync(tenantId, ct));

    [HttpPut]
    [HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite)]
    [NoMcp("Snimanje šifrovanog AI API ključa firme dozvoljeno je isključivo kroz web interfejs.")]
    public async Task<IActionResult> Save(Guid tenantId, [FromBody] SaveTenantAiSettingsRequest req, CancellationToken ct) =>
        Ok(await settingsService.SaveTenantSettingsAsync(tenantId, req, ct));

    [HttpPost("test")]
    [HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite)]
    [NoMcp("Testiranje konekcije AI ključa firme iz forme postavki firme.")]
    public async Task<IActionResult> Test(Guid tenantId, [FromBody] TestAiConnectionRequest req, CancellationToken ct) =>
        Ok(await settingsService.TestTenantConnectionAsync(tenantId, req, ct));

    [HttpPost("models")]
    [HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite)]
    [NoMcp("Dohvatanje liste aktivnih modela za API ključ firme iz forme postavki firme.")]
    public async Task<IActionResult> ListModels(Guid tenantId, [FromBody] ListAiModelsRequest req, CancellationToken ct) =>
        Ok(await settingsService.ListTenantModelsAsync(tenantId, req, ct));
}

/// <summary>
/// Ugrađeni AI asistent unutar web aplikacije (dostupan sa računara i telefona bez instalacije).
/// </summary>
[ApiController]
[Route("api/v1/ai/chat")]
[Authorize]
public sealed class AiChatController(AiChatService chatService) : ControllerBase
{
    [HttpGet("status")]
    [NoMcp("Status ugrađenog web AI asistenta; eksterni AI klijenti već komuniciraju direktno preko /mcp.")]
    public async Task<IActionResult> Status([FromQuery] Guid? tenantId, CancellationToken ct) =>
        Ok(await chatService.GetStatusAsync(tenantId, ct));

    [HttpGet("sessions")]
    [NoMcp("Lista razgovora ugrađenog web AI asistenta; eksterni klijenti čuvaju vlastitu istoriju chata.")]
    public async Task<IActionResult> ListSessions(CancellationToken ct) =>
        Ok(await chatService.ListSessionsAsync(ct));

    [HttpPost("sessions")]
    [NoMcp("Otvaranje novog razgovora u ugrađenom web AI asistentu.")]
    public async Task<IActionResult> CreateSession([FromBody] CreateAiChatSessionRequest req, CancellationToken ct) =>
        Ok(await chatService.CreateSessionAsync(req, ct));

    [HttpGet("sessions/{sessionId:guid}")]
    [NoMcp("Pregled poruka jednog razgovora u ugrađenom web AI asistentu.")]
    public async Task<IActionResult> GetSession(Guid sessionId, CancellationToken ct) =>
        Ok(await chatService.GetSessionAsync(sessionId, ct));

    [HttpPost("sessions/{sessionId:guid}/messages")]
    [NoMcp("Slanje poruke ugrađenom web AI asistentu koji poziva LLM API.")]
    public async Task<IActionResult> SendMessage(
        Guid sessionId,
        [FromBody] SendAiChatMessageRequest req,
        CancellationToken ct) =>
        Ok(await chatService.SendMessageAsync(sessionId, req, ct));

    [HttpPost("sessions/{sessionId:guid}/actions/{actionId:guid}/confirm")]
    [NoMcp("Korisnička potvrda pripremljene akcije upisa u ugrađenom web AI asistentu (Human-in-the-loop).")]
    public async Task<IActionResult> ConfirmAction(Guid sessionId, Guid actionId, CancellationToken ct) =>
        Ok(await chatService.ConfirmPendingActionAsync(sessionId, actionId, ct));

    [HttpPost("sessions/{sessionId:guid}/actions/{actionId:guid}/cancel")]
    [NoMcp("Otkazivanje pripremljene akcije upisa u ugrađenom web AI asistentu.")]
    public async Task<IActionResult> CancelAction(Guid sessionId, Guid actionId, CancellationToken ct) =>
        Ok(await chatService.CancelPendingActionAsync(sessionId, actionId, ct));

    [HttpDelete("sessions/{sessionId:guid}")]
    [NoMcp("Brisanje razgovora ugrađenog web AI asistenta.")]
    public async Task<IActionResult> DeleteSession(Guid sessionId, CancellationToken ct)
    {
        await chatService.DeleteSessionAsync(sessionId, ct);
        return NoContent();
    }
}
