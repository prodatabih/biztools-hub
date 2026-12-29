using System.Reflection;

namespace BizTools.Modules.Bilans.Domain;

/// <summary>
/// Permisije Modula 1 (Analiza bilansa i BI/Kontroling).
/// Konvencija: oblast.opseg.radnja.
/// </summary>
public static class BilansPermissions
{
    public const string ModuleKey = "bilans";

    // Fiskalni periodi
    public const string PeriodsAssignedRead = "periods.assigned.read";
    public const string PeriodsAssignedLock = "periods.assigned.lock";
    public const string PeriodsAllUnlock = "periods.all.unlock";

    // Uvoz podataka (bruto bilans, kartice, ERP šabloni)
    public const string ImportsAssignedRead = "imports.assigned.read";
    public const string ImportsAssignedWrite = "imports.assigned.write";
    public const string ImportsAllRead = "imports.all.read";
    public const string ImportsAllWrite = "imports.all.write";

    // Poslovne politike
    public const string PoliciesAssignedRead = "policies.assigned.read";
    public const string PoliciesAssignedWrite = "policies.assigned.write";
    public const string PoliciesAssignedApprove = "policies.assigned.approve";

    // AOP šeme i mapiranje konta
    public const string SchemasAllRead = "schemas.all.read";
    public const string SchemasAllWrite = "schemas.all.write";
    public const string MappingsAssignedRead = "mappings.assigned.read";
    public const string MappingsAssignedWrite = "mappings.assigned.write";
    public const string MappingsAssignedApprove = "mappings.assigned.approve";

    // Finansijski izvještaji
    public const string ReportsAssignedRead = "reports.assigned.read";
    public const string ReportsAssignedGenerate = "reports.assigned.generate";
    public const string ReportsAssignedApprove = "reports.assigned.approve";
    public const string ReportsAssignedExport = "reports.assigned.export";

    // Ad-hoc AI analitika
    public const string AnalyticsAssignedQuery = "analytics.assigned.query";
    public const string AnalyticsAssignedSave = "analytics.assigned.save";

    // BI / Kontroling, budžeti, forecast i dimenzije
    public const string ControllingAssignedRead = "controlling.assigned.read";
    public const string ControllingAssignedWrite = "controlling.assigned.write";
    public const string BudgetsAssignedWrite = "budgets.assigned.write";
    public const string BudgetsAssignedApprove = "budgets.assigned.approve";

    private static readonly HashSet<string> AllSet = typeof(BilansPermissions)
        .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
        .Where(f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(string) && f.Name != nameof(ModuleKey))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToHashSet(StringComparer.Ordinal);

    public static IReadOnlyCollection<string> All => AllSet;

    public static bool Exists(string permission) =>
        !string.IsNullOrWhiteSpace(permission) && AllSet.Contains(permission);
}
