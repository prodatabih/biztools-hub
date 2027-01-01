using System.ComponentModel;
using BizTools.Modules.Bilans.Api;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Bilans.Domain;

using ModelContextProtocol.Server;

namespace BizTools.Modules.Bilans.Mcp;

[McpServerToolType]
[RequiresModule(BilansPermissions.ModuleKey)]
public sealed class McpLedgerTools(IMcpToolRunner runner, LedgerService ledger, IPlatformFileInbox fileInbox)
{
    [McpMirrors(typeof(LedgerController), nameof(LedgerController.Query))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    [McpServerTool(Name = "kartica_konta", ReadOnly = true, Title = "Analitička kartica konta")]
    [Description("Vraća stavke analitičke kartice konta (partner, datum knjiženja/valute, broj naloga, opis, duguje, potražuje, saldo). Datumi su u ISO formatu yyyy-MM-dd.")]
    public Task<string> KarticaKonta(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Opcioni Id fiskalnog perioda (GUID).")] Guid? periodId = null,
        [Description("Opcioni konto ili prefiks konta (npr. '211', '4320').")] string? konto = null,
        [Description("Opcioni početni datum knjiženja (ISO yyyy-MM-dd).")] DateOnly? od = null,
        [Description("Opcioni završni datum knjiženja (ISO yyyy-MM-dd).")] DateOnly? @do = null,
        [Description("Opcioni dio naziva partnera.")] string? partner = null,
        [Description("Maksimalan broj redova (1–10000, podrazumijevano 200).")] int limit = 200,
        CancellationToken ct = default) =>
        runner.RunAsync("kartica_konta", new { firmaId, periodId, konto, od, @do, partner, limit },
            () => ledger.QueryEntriesAsync(firmaId, periodId, konto, od, @do, partner, limit, ct), ct);

    [McpMirrors(typeof(LedgerController), nameof(LedgerController.Aging))]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    [McpServerTool(Name = "starosna_struktura", ReadOnly = true, Title = "Starosna struktura (Aging)")]
    [Description("Deterministički obračunava starosnu strukturu potraživanja (Receivables) ili obaveza (Payables) po razredima 0–30, 31–60, 61–90 i 90+ dana.")]
    public Task<string> StarosnaStruktura(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Strana: Receivables (kupci) ili Payables (dobavljači).")] string strana = "Receivables",
        [Description("Opcioni referentni datum presjeka (ISO yyyy-MM-dd).")] DateOnly? naDatum = null,
        CancellationToken ct = default) =>
        runner.RunAsync("starosna_struktura", new { firmaId, periodId, strana, naDatum },
            () => ledger.ComputeAgingAsync(firmaId, periodId, strana, naDatum, ct), ct);

    [McpMirrors(typeof(LedgerController), nameof(LedgerController.TopPartners))]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    [McpServerTool(Name = "top_partneri", ReadOnly = true, Title = "Top 10 kupaca ili dobavljača")]
    [Description("Vraća determinističku listu najvećih kupaca (Customers) ili dobavljača (Suppliers) iz analitičkih kartica konta.")]
    public Task<string> TopPartneri(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Strana: Customers ili Suppliers.")] string strana = "Customers",
        [Description("Broj partnera (1–50, podrazumijevano 10).")] int top = 10,
        CancellationToken ct = default) =>
        runner.RunAsync("top_partneri", new { firmaId, periodId, strana, top },
            () => ledger.GetTopPartnersAsync(firmaId, periodId, strana, top, ct), ct);

    [McpMirrors(typeof(LedgerController), nameof(LedgerController.ImportRows))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [McpServerTool(Name = "uvezi_karticu_konta", ReadOnly = false, Title = "Uvezi karticu konta (ručni redovi)")]
    [Description("Uvozi ručno zadate stavke analitičke kartice konta (samo za manje liste). VAŽNO: za Excel (.xlsx) ili veće CSV fajlove NIKADA ne čitaj fajl u Pythonu niti prepisuj stavke — umjesto toga pozovi moji_ucitani_fajlovi ili kreiraj_link_za_ucitavanje_fajla, a zatim uvezi_ucitanu_karticu_konta!")]
    public Task<string> UveziKarticuKonta(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Naziv izvora/fajla.")] string nazivFajla,
        [Description("Lista knjiženja kartice konta.")] IReadOnlyList<ParsedLedgerRow> stavke,
        [Description("Zamijeni postojeće stavke za ista konta u periodu (podrazumijevano true).")] bool zamijeniPostojece = true,
        [Description("Ako je true, glavna knjiga sadrži početno stanje pa aplikacija automatski generiše mjesečne i godišnji bruto bilans.")] bool ukljucujePocetnoStanje = false,
        CancellationToken ct = default) =>
        runner.RunAsync("uvezi_karticu_konta", new { firmaId, periodId, nazivFajla, brojStavki = stavke.Count, zamijeniPostojece, ukljucujePocetnoStanje },
            () => ledger.ImportRowsAsync(new ImportLedgerRowsRequest(firmaId, periodId, nazivFajla, zamijeniPostojece, stavke, ukljucujePocetnoStanje), ct), ct);

    [McpMirrors(typeof(LedgerController), nameof(LedgerController.ImportFromUploadedFile))]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [McpServerTool(Name = "uvezi_ucitanu_karticu_konta", ReadOnly = false, Title = "Uvezi glavnu knjigu / karticu konta iz Excel/CSV fajla")]
    [Description("Deterministički parsira i uvozi cijeli Excel (.xlsx/.xls) ili CSV fajl glavne knjige / kartice konta koji je korisnik učitao u BizTools sandučić (fajlId iz moji_ucitani_fajlovi ili prilog u ugrađenom chatu). Ako fajl još nije učitan, prvo pozovi kreiraj_link_za_ucitavanje_fajla.")]
    public Task<string> UveziUcitanuKarticuKonta(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Id učitanog fajla (GUID) iz moji_ucitani_fajlovi ili priloga poruke.")] Guid fajlId,
        [Description("Zamijeni postojeće stavke za ista konta u periodu (podrazumijevano true).")] bool zamijeniPostojece = true,
        [Description("Ako je true, fajl sadrži početno stanje (PS) pa aplikacija automatski generiše mjesečne i godišnji bruto bilans.")] bool ukljucujePocetnoStanje = false,
        CancellationToken ct = default) =>
        runner.RunAsync("uvezi_ucitanu_karticu_konta", new { firmaId, periodId, fajlId, zamijeniPostojece, ukljucujePocetnoStanje }, async () =>
        {
            var file = await fileInbox.OpenReadAsync(fajlId, firmaId, ct);
            await using var stream = new MemoryStream(file.Content, writable: false);
            var summary = await ledger.ImportFromFileAsync(firmaId, periodId, stream, file.Info.FileName, zamijeniPostojece, ukljucujePocetnoStanje, ct);
            await fileInbox.MarkProcessedAsync(fajlId, $"Uvezena kartica konta ({summary.ImportedCount} stavki, {summary.DistinctAccounts} konta).", ct);
            return summary;
        }, ct);
}
