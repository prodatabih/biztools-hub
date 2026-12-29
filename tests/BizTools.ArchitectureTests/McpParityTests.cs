using System.Reflection;
using System.Text.RegularExpressions;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using ModelContextProtocol.Server;
using Xunit;

namespace BizTools.ArchitectureTests;

/// <summary>
/// Globalni refleksijski test MCP pariteta (docs/SKILL.md §4.9 i docs/02_Pravila_Programiranja.md §6).
/// Automatski skenira BizTools.Api i sve registrovane BizTools.Modules.* sklopove.
/// </summary>
public sealed partial class McpParityTests
{
    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SnakeCaseToolNameRegex();

    [Fact]
    public void EveryControllerAction_MustHaveMatchingMcpTool_OrValidNoMcpJustification()
    {
        var targetAssemblies = ModuleBoundaryTests.LoadBizToolsAssembliesFromHost()
            .Where(a =>
            {
                var name = a.GetName().Name ?? string.Empty;
                return string.Equals(name, "BizTools.Api", StringComparison.OrdinalIgnoreCase)
                       || name.StartsWith("BizTools.Modules.", StringComparison.OrdinalIgnoreCase);
            })
            .ToList();

        Assert.NotEmpty(targetAssemblies);

        var controllers = targetAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
            .ToList();

        var toolTypes = targetAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsAbstract && t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .ToList();

        var toolMethods = toolTypes
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .ToList();

        var mirrorsByAction = new Dictionary<(Type Controller, string ActionName), List<MethodInfo>>();

        // 1. Provjeri svaki MCP alat
        foreach (var toolMethod in toolMethods)
        {
            var toolAttr = toolMethod.GetCustomAttribute<McpServerToolAttribute>()!;
            var toolName = toolAttr.Name ?? toolMethod.Name;

            Assert.True(
                SnakeCaseToolNameRegex().IsMatch(toolName),
                $"MCP alat '{toolName}' ({toolMethod.DeclaringType?.Name}.{toolMethod.Name}) mora koristiti mala slova u snake_case obliku.");

            var mirrors = toolMethod.GetCustomAttributes<McpMirrorsAttribute>().ToList();
            var mcpOwn = toolMethod.GetCustomAttribute<McpOwnAttribute>();

            Assert.True(
                mirrors.Count > 0 || mcpOwn is not null,
                $"MCP alat '{toolName}' mora imati bar jedan [McpMirrors(...)] ili [McpOwn(\"razlog\")].");

            if (mcpOwn is not null)
            {
                Assert.True(
                    mcpOwn.Reason.Trim().Length >= 10,
                    $"MCP alat '{toolName}' — razlog u [McpOwn] mora biti rečenica (najmanje 10 znakova).");
            }

            foreach (var mirror in mirrors)
            {
                var actionMethod = mirror.ControllerType.GetMethod(
                    mirror.ActionName,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

                Assert.True(
                    actionMethod is not null,
                    $"'{toolName}' — zrcali {mirror.ControllerType.Name}.{mirror.ActionName}, a ta akcija ne postoji.");

                // Javna akcija se ne smije zrcaliti
                var isAnonymous = actionMethod!.GetCustomAttribute<AllowAnonymousAttribute>() is not null
                                  || mirror.ControllerType.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
                Assert.False(
                    isAnonymous,
                    $"'{toolName}' zrcali {mirror.ControllerType.Name}.{mirror.ActionName}, ali javne akcije se označe sa [NoMcp].");

                // ReadOnly == akcija je GET
                var isHttpGet = actionMethod.GetCustomAttributes<HttpGetAttribute>().Any();
                Assert.True(
                    toolAttr.ReadOnly == isHttpGet,
                    $"'{toolName}' — ReadOnly = {toolAttr.ReadOnly}, a {mirror.ControllerType.Name}.{mirror.ActionName} {(isHttpGet ? "je GET" : "nije GET")}.");

                // Destructive == true za DELETE akcije
                var isHttpDelete = actionMethod.GetCustomAttributes<HttpDeleteAttribute>().Any();
                if (isHttpDelete)
                {
                    Assert.True(
                        toolAttr.Destructive,
                        $"'{toolName}' zrcali DELETE akciju {mirror.ControllerType.Name}.{mirror.ActionName}, pa mora imati Destructive = true.");
                }

                // Skup prava alata == skup prava akcije
                var actionPerms = ExtractNormalizedPermissionGroups(mirror.ControllerType, actionMethod);
                var toolPerms = ExtractNormalizedPermissionGroups(toolMethod.DeclaringType!, toolMethod);

                Assert.True(
                    PermissionSetsEqual(actionPerms, toolPerms),
                    $"'{toolName}' — prava [{FormatGroups(toolPerms)}], a {mirror.ControllerType.Name}.{mirror.ActionName} traži [{FormatGroups(actionPerms)}]. Kopirajte atribut prava sa akcije.");

                // [RequiresModule] paritet između alata i akcije
                var actionModules = ExtractRequiredModules(mirror.ControllerType, actionMethod);
                var toolModules = ExtractRequiredModules(toolMethod.DeclaringType!, toolMethod);

                Assert.True(
                    actionModules.SetEquals(toolModules),
                    $"'{toolName}' — RequiresModule [{string.Join(", ", toolModules)}], a {mirror.ControllerType.Name}.{mirror.ActionName} traži [{string.Join(", ", actionModules)}].");

                var key = (mirror.ControllerType, mirror.ActionName);
                if (!mirrorsByAction.TryGetValue(key, out var list))
                {
                    list = [];
                    mirrorsByAction[key] = list;
                }
                list.Add(toolMethod);
            }
        }

        // 2. Provjeri svaku akciju svakog kontrolera
        foreach (var controller in controllers)
        {
            var actions = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .ToList();

            foreach (var action in actions)
            {
                var noMcp = action.GetCustomAttribute<NoMcpAttribute>();
                var hasMirror = mirrorsByAction.ContainsKey((controller, action.Name));

                Assert.True(
                    hasMirror || noMcp is not null,
                    $"{controller.Name}.{action.Name} — dodajte MCP alat sa [McpMirrors(…)] ili [NoMcp(\"razlog\")].");

                if (noMcp is not null)
                {
                    Assert.True(
                        noMcp.Reason.Trim().Length >= 10,
                        $"{controller.Name}.{action.Name} — Razlog izuzeća mora biti rečenica (najmanje 10 znakova).");
                }
            }
        }
    }

    private static List<HashSet<string>> ExtractNormalizedPermissionGroups(Type type, MethodInfo method)
    {
        var groups = new List<HashSet<string>>();

        void Collect(MemberInfo member)
        {
            foreach (var p in member.GetCustomAttributes<HasPermissionAttribute>(inherit: true))
                groups.Add(new HashSet<string>(StringComparer.Ordinal) { p.Permission });

            foreach (var any in member.GetCustomAttributes<HasAnyPermissionAttribute>(inherit: true))
                groups.Add(new HashSet<string>(any.PermissionsList, StringComparer.Ordinal));
        }

        Collect(type);
        Collect(method);

        return groups;
    }

    private static HashSet<string> ExtractRequiredModules(Type type, MethodInfo method)
    {
        var modules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var attr in type.GetCustomAttributes<RequiresModuleAttribute>(inherit: true))
            modules.Add(attr.ModuleKey);

        foreach (var attr in method.GetCustomAttributes<RequiresModuleAttribute>(inherit: true))
            modules.Add(attr.ModuleKey);

        return modules;
    }

    private static bool PermissionSetsEqual(List<HashSet<string>> a, List<HashSet<string>> b)
    {
        if (a.Count != b.Count)
            return false;

        var normA = a.Select(g => string.Join('|', g.OrderBy(x => x))).OrderBy(x => x).ToList();
        var normB = b.Select(g => string.Join('|', g.OrderBy(x => x))).OrderBy(x => x).ToList();
        return normA.SequenceEqual(normB, StringComparer.Ordinal);
    }

    private static string FormatGroups(List<HashSet<string>> groups) =>
        string.Join(" I ", groups.Select(g => string.Join(",", g.OrderBy(x => x))));
}
