using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Domain.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BizTools.Core.Application.Platform;

/// <summary>
/// Centralni registar svih registrovanih BizTools OS modula.
/// </summary>
public sealed class ModuleRegistry
{
    private readonly Dictionary<string, ModuleDescriptor> _modules = new(StringComparer.OrdinalIgnoreCase);

    public ModuleRegistry(IEnumerable<IBizToolsModule> modules)
    {
        foreach (var module in modules)
        {
            var key = module.ModuleKey.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException($"Modul '{module.GetType().Name}' ima prazan ModuleKey.");

            if (_modules.ContainsKey(key))
                throw new InvalidOperationException($"Dupli ModuleKey '{key}' otkriven pri startu platforme.");

            _modules[key] = new ModuleDescriptor(
                key,
                module.DisplayName,
                module.Description,
                module.IsPublicAvailable,
                module.DefaultEnabledForNewTenants,
                module.Permissions);
        }
    }

    public IReadOnlyList<ModuleDescriptor> All => _modules.Values.OrderBy(m => m.ModuleKey, StringComparer.OrdinalIgnoreCase).ToList();

    public bool Exists(string moduleKey) =>
        !string.IsNullOrWhiteSpace(moduleKey) && _modules.ContainsKey(moduleKey.Trim());

    public ModuleDescriptor? Get(string moduleKey) =>
        string.IsNullOrWhiteSpace(moduleKey) ? null : _modules.GetValueOrDefault(moduleKey.Trim());
}

/// <summary>
/// Centralni registar svih permisija (Core + svi registrovani moduli).
/// Duplikat naziva permisije ruši start aplikacije (02_Pravila_Programiranja.md §3.1).
/// </summary>
public sealed class PermissionRegistry
{
    private readonly HashSet<string> _permissions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _ownerByPermission = new(StringComparer.Ordinal);

    public PermissionRegistry(IEnumerable<IBizToolsModule> modules)
    {
        foreach (var perm in CorePermissions.All)
        {
            Register("core", perm);
        }

        foreach (var module in modules)
        {
            foreach (var perm in module.Permissions)
            {
                Register(module.ModuleKey, perm);
            }
        }
    }

    private void Register(string owner, string permission)
    {
        if (string.IsNullOrWhiteSpace(permission))
            throw new InvalidOperationException($"Prazna permisija u '{owner}'.");

        if (!_permissions.Add(permission))
        {
            var existingOwner = _ownerByPermission[permission];
            throw new InvalidOperationException(
                $"Dupla permisija '{permission}' (već registrovana u '{existingOwner}', ponovo u '{owner}').");
        }

        _ownerByPermission[permission] = owner;
    }

    public IReadOnlyCollection<string> All => _permissions;

    public bool Exists(string permission) =>
        !string.IsNullOrWhiteSpace(permission) && _permissions.Contains(permission);
}

/// <summary>
/// Centralni in-process Event Bus sa podrškom za asinhronu obradu domenskih događaja.
/// </summary>
public sealed class InProcessEventBus(
    IServiceProvider serviceProvider,
    ILogger<InProcessEventBus> logger) : IEventBus
{
    public async Task PublishAsync<TEvent>(TEvent domainEvent, CancellationToken cancellationToken = default)
        where TEvent : IDomainEvent
    {
        var handlers = serviceProvider.GetServices<IDomainEventHandler<TEvent>>().ToList();
        if (handlers.Count == 0)
            return;

        foreach (var handler in handlers)
        {
            try
            {
                await handler.HandleAsync(domainEvent, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Greška pri obradi domenskog događaja {EventType} u handleru {HandlerType}.",
                    typeof(TEvent).Name,
                    handler.GetType().Name);
                throw;
            }
        }
    }
}
