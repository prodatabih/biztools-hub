using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BizTools.Core.Contracts.Modules;

/// <summary>
/// Metapodaci o registrovanom BizTools OS modulu.
/// </summary>
public sealed record ModuleDescriptor(
    string ModuleKey,
    string DisplayName,
    string Description,
    bool IsPublicAvailable,
    bool DefaultEnabledForNewTenants,
    IReadOnlyCollection<string> Permissions);

/// <summary>
/// Jedinstveni ugovor za registraciju svakog poslovnog modula u BizTools OS platformi.
/// Moduli u src/Modules/* smiju referencirati isključivo BizTools.Core.Contracts.
/// </summary>
public interface IBizToolsModule
{
    string ModuleKey { get; }
    string DisplayName { get; }
    string Description { get; }
    bool IsPublicAvailable { get; }
    bool DefaultEnabledForNewTenants { get; }
    IReadOnlyCollection<string> Permissions { get; }
    IReadOnlyCollection<string> DefaultReadPermissions => [];
    IReadOnlyCollection<Type> McpToolTypes => [];
    IReadOnlyCollection<Type> McpPromptTypes => [];
    IReadOnlyCollection<Type> McpResourceTypes => [];

    void RegisterServices(IServiceCollection services, IConfiguration configuration);
    Task MigrateAndSeedAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default);
}

/// <summary>
/// Označava kontroler, akciju ili MCP alat koji zahtijeva da navedeni modul bude aktiviran za firmu (TenantModuleEntitlement).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequiresModuleAttribute : Attribute
{
    public string ModuleKey { get; }

    public RequiresModuleAttribute(string moduleKey)
    {
        if (string.IsNullOrWhiteSpace(moduleKey))
            throw new ArgumentException("Ključ modula ne smije biti prazan.", nameof(moduleKey));

        ModuleKey = moduleKey.Trim().ToLowerInvariant();
    }
}
