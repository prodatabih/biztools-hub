using System.ComponentModel;
using BizTools.Modules.Bilans.Api;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Common;
using BizTools.Modules.Bilans.Domain;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Contracts.Security;

using ModelContextProtocol.Server;

namespace BizTools.Modules.Bilans.Mcp;

[McpServerToolType]
[RequiresModule(BilansPermissions.ModuleKey)]
public sealed class McpTrialBalanceTools(IMcpToolRunner runner, TrialBalanceService trialBalance, IPlatformFileInbox fileInbox)
{
    [McpMirrors(typeof(TrialBalanceController), nameof(TrialBalanceController.GetActive))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    [McpServerTool(Name = "bruto_bilans", ReadOnly = true, Title = "Bruto bilans")]
    [Description("Vraća aktivni bruto bilans (sažetak ravnoteže, upozorenja i stavke konta u valuti firme) za firmu i fiskalni period. Opciono filtrira po prefiksu konta i nul-saldima.")]
    public Task<string> BrutoBilans(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opcioni prefiks konta (npr. '20', '432', '60').")] string? prefiksKonta = null,
        [Description("Uključi konta sa zaključnim saldom 0 (podrazumijevano true).")] bool ukljuciNulSalda = true,
        CancellationToken ct = default) =>
        runner.RunAsync("bruto_bilans", new { firmaId, periodId, prefiksKonta, ukljuciNulSalda },
            () => trialBalance.GetActiveAsync(firmaId, periodId, prefiksKonta, ukljuciNulSalda, ct), ct);

    [McpMirrors(typeof(TrialBalanceController), nameof(TrialBalanceController.ListImports))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    [McpServerTool(Name = "uvozi_bruto_bilansa", ReadOnly = true, Title = "Istorija uvoza bruto bilansa")]
    [Description("Vraća istoriju svih verzija uvezenih bruto bilansa za firmu i period sa statusom ravnoteže i validacije.")]
    public Task<string> UvoziBrutoBilansa(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        CancellationToken ct = default) =>
        runner.RunAsync("uvozi_bruto_bilansa", new { firmaId, periodId },
            () => trialBalance.ListImportsAsync(firmaId, periodId, ct), ct);

    [McpMirrors(typeof(TrialBalanceController), nameof(TrialBalanceController.ImportRows))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [McpServerTool(Name = "uvezi_bruto_bilans", ReadOnly = false, Title = "Uvezi bruto bilans (ručni redovi)")]
    [Description("Uvozi ručno zadate stavke bruto bilansa. VAŽNO: za Excel (.xlsx), CSV ili XML fajlove NIKADA ne čitaj fajl u Pythonu — pozovi moji_ucitani_fajlovi ili kreiraj_link_za_ucitavanje_fajla, pa zatim uvezi_ucitani_bruto_bilans!")]
    public Task<string> UveziBrutoBilans(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Naziv izvora/fajla (npr. bruto_2025.csv).")] string nazivFajla,
        [Description("Lista stavki bruto bilansa (AccountCode, AccountName, OpenDebit, OpenCredit, PeriodDebit, PeriodCredit, CloseDebit, CloseCredit).")] IReadOnlyList<ParsedTrialBalanceRow> stavke,
        [Description("Način uvoza: Cumulative ili Periodic.")] TrialBalanceImportMode nacin = TrialBalanceImportMode.Cumulative,
        CancellationToken ct = default) =>
        runner.RunAsync("uvezi_bruto_bilans", new { firmaId, periodId, nazivFajla, brojStavki = stavke.Count, nacin },
            () => trialBalance.ImportRowsAsync(new ImportTrialBalanceRowsRequest(firmaId, periodId, nazivFajla, nacin, stavke), ct), ct);

    [McpMirrors(typeof(TrialBalanceController), nameof(TrialBalanceController.ImportFromUploadedFile))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [McpServerTool(Name = "uvezi_ucitani_bruto_bilans", ReadOnly = false, Title = "Uvezi bruto bilans iz Excel/CSV/XML fajla")]
    [Description("Deterministički parsira i uvozi Excel (.xlsx/.xls), CSV ili XML fajl bruto bilansa koji je korisnik učitao u BizTools sandučić (fajlId iz moji_ucitani_fajlovi ili priloga poruke). Ako fajl još nije učitan, prvo pozovi kreiraj_link_za_ucitavanje_fajla.")]
    public Task<string> UveziUcitaniBrutoBilans(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Id učitanog fajla (GUID) iz moji_ucitani_fajlovi ili priloga poruke.")] Guid fajlId,
        [Description("Opcioni Id šablona mapiranja kolona (GUID).")] Guid? sablonId = null,
        [Description("Način uvoza: Cumulative ili Periodic.")] TrialBalanceImportMode nacin = TrialBalanceImportMode.Cumulative,
        CancellationToken ct = default) =>
        runner.RunAsync("uvezi_ucitani_bruto_bilans", new { firmaId, periodId, fajlId, sablonId, nacin }, async () =>
        {
            var file = await fileInbox.OpenReadAsync(fajlId, firmaId, ct);
            await using var stream = new MemoryStream(file.Content, writable: false);
            var summary = await trialBalance.ImportFromFileAsync(firmaId, periodId, stream, file.Info.FileName, sablonId, nacin, ct);
            await fileInbox.MarkProcessedAsync(fajlId, $"Uvezen bruto bilans ({summary.PeriodLabel}, ravnoteža: {(summary.IsBalanced ? "DA" : "NE")}).", ct);
            return summary;
        }, ct);
}
