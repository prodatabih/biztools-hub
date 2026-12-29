using BizTools.Core.Contracts.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Controllers;

/// <summary>
/// Tehnički endpoint za provjeru stanja BizTools OS platforme.
/// </summary>
[ApiController]
public sealed class HealthController : ControllerBase
{
    [HttpGet("/health")]
    [HttpGet("/api/v1/health")]
    [AllowAnonymous]
    [NoMcp("Tehnički endpoint za provjeru dostupnosti servisa i orkestraciju kontejnera.")]
    public IActionResult Get()
    {
        return Ok(new
        {
            status = "ok",
            service = "biztools-platform",
            utcTime = DateTimeOffset.UtcNow
        });
    }
}
