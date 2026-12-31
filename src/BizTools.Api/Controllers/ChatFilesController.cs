using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Controllers;

public sealed record CreateChatUploadLinkRequest(Guid? TenantId = null, string? PurposeHint = null);

/// <summary>
/// Centralni sandučić fajlova za ugrađeni AI asistent i vanjske MCP chat klijente (Gemini, ChatGPT, Claude).
/// </summary>
[ApiController]
[Route("api/v1/chat-files")]
[Authorize]
public sealed class ChatFilesController(ChatFileInboxService fileInbox, IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ChatUploadedFileInfo>>> List(
        [FromQuery] Guid? tenantId = null,
        [FromQuery] Guid? chatSessionId = null,
        CancellationToken ct = default) =>
        Ok(await fileInbox.ListMyFilesAsync(tenantId, chatSessionId, ct));

    [HttpPost]
    [NoMcp("Binarni multipart upload fajla vrši se iz web interfejsa (AI asistent 📎) ili preko jednokratnog linka iz alata kreiraj_link_za_ucitavanje_fajla.")]
    [RequestSizeLimit(ChatFileInboxService.MaxFileSizeBytes + 2 * 1024 * 1024)]
    public async Task<ActionResult<ChatUploadedFileInfo>> Upload(
        [FromForm] IFormFile file,
        [FromForm] Guid? tenantId = null,
        [FromForm] Guid? chatSessionId = null,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw DomainException.Validation("chat_file.empty", "Odaberite fajl (.xlsx, .csv, .xml, .pdf).");

        await using var stream = file.OpenReadStream();
        var saved = await fileInbox.SaveFileAsync(tenantId, chatSessionId, file.FileName, file.ContentType, stream, ct);
        return Created(string.Empty, saved);
    }

    [HttpPost("upload-link")]
    public async Task<ActionResult<ChatUploadLinkDto>> CreateUploadLink(
        [FromBody] CreateChatUploadLinkRequest? request,
        CancellationToken ct = default)
    {
        var baseUrl = ResolvePublicBaseUrl(HttpContext, configuration);
        var link = await fileInbox.CreateUploadLinkAsync(request?.TenantId, request?.PurposeHint, baseUrl, ct);
        return Ok(link);
    }

    [HttpDelete("{fileId:guid}")]
    public async Task<IActionResult> Delete(Guid fileId, CancellationToken ct = default)
    {
        await fileInbox.DeleteAsync(fileId, ct);
        return NoContent();
    }

    internal static string ResolvePublicBaseUrl(HttpContext? httpContext, IConfiguration configuration)
    {
        var configured = configuration["Platform:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.TrimEnd('/');

        if (httpContext?.Request is { Host.HasValue: true } req)
        {
            var scheme = req.Headers["X-Forwarded-Proto"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(scheme)) scheme = req.Scheme;
            return $"{scheme}://{req.Host}";
        }

        return "https://biztools.ba";
    }
}

/// <summary>
/// Javni jednokratni endpoint za učitavanje fajla iz vanjskog AI chata (token je kriptografski vezan za korisnika i važi 30 min).
/// </summary>
[ApiController]
[Route("api/v1/public/chat-upload")]
[AllowAnonymous]
public sealed class PublicChatUploadController(ChatFileInboxService fileInbox) : ControllerBase
{
    [HttpGet("{token}")]
    [NoMcp("Javna stranica jednokratnog upload linka koji se generiše alatom kreiraj_link_za_ucitavanje_fajla.")]
    public async Task<ActionResult<ChatUploadTokenStatusDto>> GetStatus(string token, CancellationToken ct = default) =>
        Ok(await fileInbox.GetUploadTokenStatusAsync(token, ct));

    [HttpPost("{token}")]
    [NoMcp("Javni binarni multipart upload putem kriptografski zaštićenog jednokratnog linka iz alata kreiraj_link_za_ucitavanje_fajla.")]
    [RequestSizeLimit(ChatFileInboxService.MaxFileSizeBytes + 2 * 1024 * 1024)]
    public async Task<ActionResult<ChatUploadedFileInfo>> Upload(
        string token,
        [FromForm] IFormFile file,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw DomainException.Validation("chat_file.empty", "Odaberite fajl za učitavanje.");

        await using var stream = file.OpenReadStream();
        var saved = await fileInbox.UploadViaTokenAsync(token, file.FileName, file.ContentType, stream, ct);
        return Created(string.Empty, saved);
    }
}
