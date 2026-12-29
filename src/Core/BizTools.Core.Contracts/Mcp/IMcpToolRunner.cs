namespace BizTools.Core.Contracts.Mcp;

/// <summary>
/// Centralni izvršilac MCP alata dostupan svim modulima kroz BizTools.Core.Contracts.
/// </summary>
public interface IMcpToolRunner
{
    Task<string> RunAsync<T>(
        string toolName,
        object? arguments,
        Func<Task<T>> action,
        CancellationToken ct = default);

    Task<string> RunVoidAsync(
        string toolName,
        object? arguments,
        Func<Task> action,
        CancellationToken ct = default);
}
