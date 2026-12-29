using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace BizTools.ArchitectureTests;

/// <summary>
/// Provjerava stroge granice modularnog monolita definisane u docs/02_Pravila_Programiranja.md:
/// - nijedan projekat u src/Modules/* ne smije referencirati drugi projekat iz src/Modules/*;
/// - moduli smiju referencirati isključivo BizTools.Core.Contracts;
/// - projekti jezgre (Core.*) poštuju slojevitu zavisnost i nikada ne referenciraju module.
/// </summary>
public sealed class ModuleBoundaryTests
{
    private const string ModulePrefix = "BizTools.Modules.";
    private const string ContractsName = "BizTools.Core.Contracts";

    [Fact]
    public void Modules_MustOnlyReferenceCoreContracts_InCsproj()
    {
        var repoRoot = FindRepositoryRoot();
        var modulesDir = Path.Combine(repoRoot, "src", "Modules");
        if (!Directory.Exists(modulesDir))
            return;

        var moduleCsprojs = Directory.GetFiles(modulesDir, "*.csproj", SearchOption.AllDirectories);

        foreach (var csprojPath in moduleCsprojs)
        {
            var projectName = Path.GetFileNameWithoutExtension(csprojPath);
            var referencedProjects = GetProjectReferenceNames(csprojPath);

            foreach (var referenced in referencedProjects)
            {
                Assert.False(
                    referenced.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase),
                    $"Modul '{projectName}' ne smije direktno referencirati drugi modul '{referenced}'. Koristite ugovore iz {ContractsName}.");

                Assert.True(
                    string.Equals(referenced, ContractsName, StringComparison.OrdinalIgnoreCase),
                    $"Modul '{projectName}' smije referencirati isključivo '{ContractsName}', a pronađena je zabranjena referenca '{referenced}'.");
            }
        }
    }

    [Fact]
    public void CoreProjects_MustRespectCleanLayering_InCsproj()
    {
        var repoRoot = FindRepositoryRoot();
        var coreDir = Path.Combine(repoRoot, "src", "Core");
        Assert.True(Directory.Exists(coreDir), "Direktorij src/Core mora postojati.");

        var allowedReferences = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["BizTools.Core.Contracts"] = new(StringComparer.OrdinalIgnoreCase),
            ["BizTools.Core.Domain"] = new(StringComparer.OrdinalIgnoreCase)
            {
                "BizTools.Core.Contracts"
            },
            ["BizTools.Core.Application"] = new(StringComparer.OrdinalIgnoreCase)
            {
                "BizTools.Core.Contracts",
                "BizTools.Core.Domain"
            },
            ["BizTools.Core.Infrastructure"] = new(StringComparer.OrdinalIgnoreCase)
            {
                "BizTools.Core.Contracts",
                "BizTools.Core.Domain",
                "BizTools.Core.Application"
            }
        };

        foreach (var (projectName, allowed) in allowedReferences)
        {
            var csprojPath = Path.Combine(coreDir, projectName, $"{projectName}.csproj");
            Assert.True(File.Exists(csprojPath), $"Očekivani Core projekat ne postoji: {csprojPath}");

            var actualRefs = GetProjectReferenceNames(csprojPath);
            foreach (var actual in actualRefs)
            {
                Assert.Contains(actual, allowed);
            }
        }
    }

    [Fact]
    public void LoadedAssemblies_MustEnforceModuleIsolation_ViaReflection()
    {
        var bizToolsAssemblies = LoadBizToolsAssembliesFromHost();

        var moduleAssemblies = bizToolsAssemblies
            .Where(a => (a.GetName().Name ?? string.Empty).StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var moduleAssembly in moduleAssemblies)
        {
            var moduleName = moduleAssembly.GetName().Name!;
            var referencedBizTools = moduleAssembly.GetReferencedAssemblies()
                .Select(r => r.Name ?? string.Empty)
                .Where(n => n.StartsWith("BizTools.", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var referenced in referencedBizTools)
            {
                Assert.False(
                    referenced.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase),
                    $"Sklop '{moduleName}' referencira drugi modul '{referenced}' (kršenje granica modula).");

                Assert.True(
                    string.Equals(referenced, ContractsName, StringComparison.OrdinalIgnoreCase),
                    $"Sklop '{moduleName}' smije referencirati isključivo '{ContractsName}', a pronađena je referenca '{referenced}'.");
            }
        }

        var coreAssemblies = bizToolsAssemblies
            .Where(a => (a.GetName().Name ?? string.Empty).StartsWith("BizTools.Core.", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var coreAssembly in coreAssemblies)
        {
            var coreName = coreAssembly.GetName().Name!;
            var moduleRefs = coreAssembly.GetReferencedAssemblies()
                .Select(r => r.Name ?? string.Empty)
                .Where(n => n.StartsWith(ModulePrefix, StringComparison.OrdinalIgnoreCase))
                .ToList();

            Assert.True(
                moduleRefs.Count == 0,
                $"Core sklop '{coreName}' ne smije referencirati module, a pronađeno je: {string.Join(", ", moduleRefs)}.");
        }
    }

    internal static IReadOnlyList<Assembly> LoadBizToolsAssembliesFromHost()
    {
        var hostAssembly = typeof(Program).Assembly;
        var visited = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<Assembly>();

        queue.Enqueue(hostAssembly);
        visited[hostAssembly.GetName().Name!] = hostAssembly;

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var reference in current.GetReferencedAssemblies())
            {
                if (reference.Name is null ||
                    !reference.Name.StartsWith("BizTools.", StringComparison.OrdinalIgnoreCase) ||
                    visited.ContainsKey(reference.Name))
                {
                    continue;
                }

                var loaded = Assembly.Load(reference);
                visited[reference.Name] = loaded;
                queue.Enqueue(loaded);
            }
        }

        return visited.Values.ToList();
    }

    private static IReadOnlyList<string> GetProjectReferenceNames(string csprojPath)
    {
        var doc = XDocument.Load(csprojPath);
        return doc.Descendants()
            .Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => e.Attribute("Include")?.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => Path.GetFileNameWithoutExtension(v!.Replace('\\', Path.DirectorySeparatorChar)))
            .ToList();
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BizTools.sln")))
                return dir.FullName;

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Nije pronađen BizTools.sln u nadređenim direktorijima.");
    }
}
