using System.Diagnostics;
using System.Text.Json;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Infrastructure.Persistence;

namespace BizTools.Api.Mcp;

/// <summary>
/// Centralni izvršilac svih MCP alata (Core i moduli):
/// poziva servis iz Application sloja, prevodi DomainException u poruku na bosanskom,
/// primjenjuje McpOutput pravila i bilježi svaki poziv u core.mcp_call_logs.
/// </summary>
public sealed class McpToolRunner(
    ICurrentUser currentUser,
    IServiceScopeFactory scopeFactory,
    ILogger<McpToolRunner> logger) : IMcpToolRunner
{
    public async Task<string> RunAsync<T>(
        string toolName,
        object? arguments,
        Func<Task<T>> action,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var outcome = "ok";
        var rowCount = 0;

        try
        {
            var result = await action();
            var (payload, rows) = McpOutput.FormatResult(result);
            rowCount = rows;
            return payload;
        }
        catch (DomainException ex)
        {
            outcome = $"domain:{ex.Code}";
            return JsonSerializer.Serialize(new { greska = ex.Message, kod = ex.Code }, McpOutput.Json);
        }
        catch (Exception ex)
        {
            outcome = "error";
            var corrId = currentUser.CorrelationId;
            logger.LogError(ex, "Greška u MCP alatu {ToolName} ({CorrelationId})", toolName, corrId);
            return JsonSerializer.Serialize(new { greska = $"Greška na serveru. Oznaka: {corrId}" }, McpOutput.Json);
        }
        finally
        {
            sw.Stop();
            await TryWriteCallLogAsync(toolName, arguments, (int)sw.ElapsedMilliseconds, rowCount, outcome);
        }
    }

    public Task<string> RunVoidAsync(
        string toolName,
        object? arguments,
        Func<Task> action,
        CancellationToken ct = default) =>
        RunAsync(toolName, arguments, async () =>
        {
            await action();
            return new { ok = true };
        }, ct);

    private async Task TryWriteCallLogAsync(string toolName, object? arguments, int durationMs, int rowCount, string outcome)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var bypass = scope.ServiceProvider.GetRequiredService<IRlsBypassAccessor>();

            var argsJson = arguments is null ? "{}" : JsonSerializer.Serialize(arguments, McpOutput.Json);
            if (argsJson.Length > 4000)
                argsJson = argsJson[..4000];

            using (bypass.BeginBypass())
            {
                db.McpCallLogs.Add(new McpCallLog
                {
                    CalledAt = DateTimeOffset.UtcNow,
                    UserId = currentUser.UserId ?? Guid.Empty,
                    UserEmail = currentUser.Email ?? "nepoznat",
                    McpTokenId = currentUser.McpTokenId,
                    TokenName = currentUser.McpTokenName,
                    ToolName = toolName,
                    ArgumentsJson = argsJson,
                    DurationMs = durationMs,
                    RowCount = rowCount,
                    Outcome = outcome,
                    CorrelationId = currentUser.CorrelationId
                });

                await db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Nije uspio upis u core.mcp_call_logs za alat {ToolName}", toolName);
        }
    }
}
