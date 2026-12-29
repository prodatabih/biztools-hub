namespace BizTools.Modules.Kamate.Domain;

/// <summary>
/// Permisije Modula 2 (Kamatni list i Planer kredita).
/// Konvencija: oblast.opseg.radnja.
/// </summary>
public static class KamatePermissions
{
    public const string ModuleKey = "kamate";

    public const string InterestAssignedRead = "kamate.assigned.read";
    public const string InterestAssignedWrite = "kamate.assigned.write";
    public const string InterestAssignedExport = "kamate.assigned.export";
    public const string InterestAllRead = "kamate.all.read";
    public const string InterestAllWrite = "kamate.all.write";

    public const string LoansAssignedRead = "krediti.assigned.read";
    public const string LoansAssignedWrite = "krediti.assigned.write";
    public const string LoansAssignedExport = "krediti.assigned.export";
    public const string LoansAllRead = "krediti.all.read";
    public const string LoansAllWrite = "krediti.all.write";

    public static readonly IReadOnlyCollection<string> All =
    [
        InterestAssignedRead,
        InterestAssignedWrite,
        InterestAssignedExport,
        InterestAllRead,
        InterestAllWrite,
        LoansAssignedRead,
        LoansAssignedWrite,
        LoansAssignedExport,
        LoansAllRead,
        LoansAllWrite
    ];
}
