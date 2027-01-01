using BizTools.Core.Contracts.Platform;

namespace BizTools.Core.Infrastructure.Security;

public sealed record BackgroundUserSnapshot(
    Guid UserId,
    string Email,
    string FullName,
    IReadOnlySet<string> Permissions,
    IReadOnlySet<Guid> AllowedTenantIds,
    string CorrelationId);

/// <summary>
/// AsyncLocal nosilac identiteta korisnika za pozadinske poslove (BackgroundService),
/// tako da RLS, ITenantScopeGuard i IPlatformFileInbox rade identično kao u HTTP/MCP zahtjevu.
/// </summary>
public sealed class BackgroundExecutionContext : IBackgroundExecutionContext
{
    private static readonly AsyncLocal<BackgroundUserSnapshot?> CurrentLocal = new();

    public BackgroundUserSnapshot? Current => CurrentLocal.Value;

    public IDisposable BeginScope(
        Guid userId,
        string email,
        string fullName,
        IReadOnlySet<string> permissions,
        IReadOnlySet<Guid> allowedTenantIds,
        string? correlationId = null)
    {
        var previous = CurrentLocal.Value;
        CurrentLocal.Value = new BackgroundUserSnapshot(
            userId,
            email,
            fullName,
            permissions,
            allowedTenantIds,
            string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("N") : correlationId);
        return new ScopeHandle(previous);
    }

    private sealed class ScopeHandle(BackgroundUserSnapshot? previous) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CurrentLocal.Value = previous;
        }
    }
}
