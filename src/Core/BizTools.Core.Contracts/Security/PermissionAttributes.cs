using Microsoft.AspNetCore.Authorization;

namespace BizTools.Core.Contracts.Security;

/// <summary>
/// Traži tačno navedenu permisiju na akciji kontrolera ili MCP alatu.
/// Kod nikada ne provjerava naziv uloge, isključivo permisiju.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasPermissionAttribute : AuthorizeAttribute
{
    public const string PolicyPrefix = "Perm:";

    public string Permission { get; }

    public HasPermissionAttribute(string permission)
    {
        if (string.IsNullOrWhiteSpace(permission))
            throw new ArgumentException("Naziv permisije ne smije biti prazan.", nameof(permission));

        Permission = permission;
        Policy = $"{PolicyPrefix}{permission}";
    }
}

/// <summary>
/// Traži bar jednu od navedenih permisija (logičko ILI). Više atributa na istom članu je logičko I.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasAnyPermissionAttribute : AuthorizeAttribute
{
    public const string PolicyPrefix = "AnyPerm:";

    public IReadOnlyList<string> PermissionsList { get; }

    public HasAnyPermissionAttribute(params string[] permissions)
    {
        if (permissions is null || permissions.Length == 0 || permissions.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Potrebno je navesti bar jednu ispravnu permisiju.", nameof(permissions));

        PermissionsList = permissions;
        Policy = $"{PolicyPrefix}{string.Join(',', permissions)}";
    }
}
