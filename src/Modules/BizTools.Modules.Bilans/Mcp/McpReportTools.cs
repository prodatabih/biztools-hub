using System.ComponentModel;
using BizTools.Modules.Bilans.Api;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Common;
using BizTools.Modules.Bilans.Domain;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;

using ModelContextProtocol.Server;

namespace BizTools.Modules.Bilans.Mcp;

[McpServerToolType]
[RequiresModule(BilansPermissions.ModuleKey)]
public sealed class McpReportTools(
    IMcpToolRunner runner,
    AccountingEngineService engine,
    OfficialStatutoryReportService officialService)
{
    [McpMirrors(typeof(ReportsController), nameof(ReportsController.Compute))]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    [McpServerTool(Name = "finansijski_izvjestaj", ReadOnly = true, Title = "Finansijski izvještaj")]
    [Description("Deterministički izračunava Bilans stanja (BalanceSheet) ili Bilans uspjeha (IncomeStatement) za firmu i period, sa opcionim uporednim periodom, provjerom ravnoteže Aktiva=Pasiva, pred-predajnim upozorenjima i razradom po kontima u valuti firme.")]
    public Task<string> FinansijskiIzvjestaj(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Tip izvještaja: BalanceSheet ili IncomeStatement.")] StatementType tipIzvjestaja,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        [Description("Ako je true, negativan saldo bankovnih računa (overdraft) reklasifikuje iz gotovine u kratkoročne finansijske obaveze.")] bool? reklasifikujMinusGotovine = null,
        CancellationToken ct = default) =>
        runner.RunAsync("finansijski_izvjestaj", new { firmaId, periodId, tipIzvjestaja, uporedniPeriodId, reklasifikujMinusGotovine },
            () => engine.ComputeStatementAsync(firmaId, periodId, tipIzvjestaja, uporedniPeriodId, reklasifikujMinusGotovine, ct), ct);

    [McpMirrors(typeof(ReportsController), nameof(ReportsController.ComputeOfficial))]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    [McpServerTool(Name = "zvanicni_finansijski_izvjestaj", ReadOnly = true, Title = "Zvanični zakonski izvještaj (DFBD / FIA / APIF)")]
    [Description("Deterministički izračunava puni zvanični zakonski obrazac Bilansa stanja ili Bilansa uspjeha prema jurisdikciji firme: FBiH (FIA Sl. novine 81/21 i 102/22), Republika Srpska (APIF SG RS 59/22 i 129/22) ili Brčko distrikt BiH (DFBD), uključujući kolone Bruto/Ispravka vrijednosti/Neto/Prethodna, puno zakonsko zaglavlje i sve pred-predajne kontrole.")]
    public Task<string> ZvanicniFinansijskiIzvjestaj(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Tip izvještaja: BalanceSheet ili IncomeStatement.")] StatementType tipIzvjestaja,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        [Description("Ako je true, negativan saldo bankovnih računa (overdraft) reklasifikuje iz gotovine u kratkoročne finansijske obaveze.")] bool? reklasifikujMinusGotovine = null,
        CancellationToken ct = default) =>
        runner.RunAsync("zvanicni_finansijski_izvjestaj", new { firmaId, periodId, tipIzvjestaja, uporedniPeriodId, reklasifikujMinusGotovine },
            () => officialService.ComputeOfficialStatementAsync(firmaId, periodId, tipIzvjestaja, uporedniPeriodId, reklasifikujMinusGotovine, ct), ct);

    [McpMirrors(typeof(ReportsController), nameof(ReportsController.ListSnapshots))]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    [McpServerTool(Name = "sacuvani_izvjestaji", ReadOnly = true, Title = "Sačuvani izvještaji")]
    [Description("Vraća listu sačuvanih verzionisanih nacrta i finalizovanih finansijskih izvještaja za firmu.")]
    public Task<string> SacuvaniIzvjestaji(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Opcioni Id fiskalnog perioda (GUID).")] Guid? periodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvani_izvjestaji", new { firmaId, periodId },
            () => engine.ListSnapshotsAsync(firmaId, periodId, ct), ct);

    [McpMirrors(typeof(ReportsController), nameof(ReportsController.GenerateDraft))]
    [HasPermission(BilansPermissions.ReportsAssignedGenerate)]
    [McpServerTool(Name = "generisi_izvjestaj", ReadOnly = false, Title = "Sačuvaj nacrt izvještaja")]
    [Description("Kreira novu verzionisanu kopiju (nacrt) deterministički izračunatog izvještaja za firmu i period. Prije poziva pokaži korisniku firmu, period i tip izvještaja i traži izričitu potvrdu.")]
    public Task<string> GenerisiIzvjestaj(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Tip izvještaja: BalanceSheet ili IncomeStatement.")] StatementType tipIzvjestaja,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        [Description("Ako je true, negativan saldo bankovnih računa (overdraft) reklasifikuje u kratkoročne finansijske obaveze.")] bool? reklasifikujMinusGotovine = null,
        CancellationToken ct = default) =>
        runner.RunAsync("generisi_izvjestaj", new { firmaId, periodId, tipIzvjestaja, uporedniPeriodId, reklasifikujMinusGotovine },
            () => engine.CreateDraftSnapshotAsync(new GenerateSnapshotRequest(firmaId, periodId, tipIzvjestaja, uporedniPeriodId, reklasifikujMinusGotovine), ct), ct);

    [McpMirrors(typeof(ReportsController), nameof(ReportsController.DeleteSnapshot))]
    [HasPermission(BilansPermissions.ReportsAssignedGenerate)]
    [McpServerTool(Name = "obrisi_nacrt_izvjestaja", ReadOnly = false, Destructive = true, Title = "Obriši nacrt izvještaja")]
    [Description("Briše jedan sačuvani nacrt finansijskog izvještaja (status Draft). Finalizovani izvještaji su trajno zaštićeni i ne mogu se obrisati. UVIJEK traži izričitu potvrdu korisnika prije brisanja.")]
    public Task<string> ObrisiNacrtIzvjestaja(
        [Description("Id sačuvanog nacrta izvještaja (GUID).")] Guid izvjestajId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_nacrt_izvjestaja", new { izvjestajId }, () => engine.DeleteSnapshotAsync(izvjestajId, ct), ct);

    [McpMirrors(typeof(ReportsController), nameof(ReportsController.Finalize))]
    [HasPermission(BilansPermissions.ReportsAssignedApprove)]
    [McpServerTool(Name = "finalizuj_izvjestaj", ReadOnly = false, Title = "Finalizuj izvještaj")]
    [Description("Odobrava i finalizuje nacrt izvještaja (blokirano ako postoje nemapirana konta ili Aktiva != Pasiva). Prije poziva pokaži korisniku izvještaj i traži izričitu potvrdu.")]
    public Task<string> FinalizujIzvjestaj(
        [Description("Id sačuvanog izvještaja (GUID).")] Guid izvjestajId,
        CancellationToken ct = default) =>
        runner.RunAsync("finalizuj_izvjestaj", new { izvjestajId }, () => engine.FinalizeSnapshotAsync(izvjestajId, ct), ct);
}
