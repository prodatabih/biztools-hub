using System.ComponentModel;
using BizTools.Modules.Bilans.Api;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Bilans.Domain;

using ModelContextProtocol.Server;

namespace BizTools.Modules.Bilans.Mcp;

[McpServerToolType]
[RequiresModule(BilansPermissions.ModuleKey)]
public sealed class McpPeriodTools(IMcpToolRunner runner, FiscalPeriodService periods)
{
    [McpMirrors(typeof(FiscalPeriodsController), nameof(FiscalPeriodsController.List))]
    [HasPermission(BilansPermissions.PeriodsAssignedRead)]
    [McpServerTool(Name = "periodi", ReadOnly = true, Title = "Fiskalni periodi")]
    [Description("Vraća listu fiskalnih perioda (otvoreni/zaključani) za firmu i opciono filtrirano po godini. Mjesec 0 označava godišnji period.")]
    public Task<string> Periodi(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Opciona fiskalna godina (npr. 2025).")] int? godina = null,
        CancellationToken ct = default) =>
        runner.RunAsync("periodi", new { firmaId, godina }, () => periods.ListAsync(firmaId, godina, ct), ct);

    [McpMirrors(typeof(FiscalPeriodsController), nameof(FiscalPeriodsController.Create))]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    [McpServerTool(Name = "kreiraj_period", ReadOnly = false, Title = "Kreiraj fiskalni period")]
    [Description("Otvara novi fiskalni period za firmu (mjesec 0 za godišnji ili 1–12 za mjesečni). Prije poziva pokaži korisniku firmu, godinu i mjesec i traži izričitu potvrdu.")]
    public Task<string> KreirajPeriod(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Fiskalna godina (npr. 2025).")] int godina,
        [Description("Mjesec: 0 za godišnji izvještaj, 1–12 za mjesečni.")] int mjesec = 0,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_period", new { firmaId, godina, mjesec },
            () => periods.CreateAsync(new CreateFiscalPeriodRequest(firmaId, godina, mjesec), ct), ct);

    [McpMirrors(typeof(FiscalPeriodsController), nameof(FiscalPeriodsController.CreateBulk))]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    [McpServerTool(Name = "kreiraj_periode_masovno", ReadOnly = false, Title = "Masovno otvaranje fiskalnih perioda")]
    [Description("Masovno otvara više fiskalnih perioda odjednom (Annual/Godišnji, Monthly/Mjesečni ili Quarterly/Kvartalni) i preskače već postojeće. Prije poziva pokaži korisniku plan otvaranja i traži potvrdu.")]
    public Task<string> KreirajPeriodeMasovno(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Početna fiskalna godina (npr. 2025).")] int pocetnaGodina,
        [Description("Tip perioda: Annual (Godišnji), Monthly (Mjesečni) ili Quarterly (Kvartalni).")] string tip = "Monthly",
        [Description("Broj perioda za otvaranje (npr. 12 za mjesečne, 4 za kvartalne, 1 za godišnji).")] int brojPerioda = 12,
        [Description("Početni mjesec (1–12) ili kvartal (1–4).")] int pocetniPeriod = 1,
        [Description("Otvori i godišnji period za obuhvaćene godine.")] bool ukljuciGodisnji = false,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_periode_masovno", new { firmaId, pocetnaGodina, tip, brojPerioda, pocetniPeriod, ukljuciGodisnji },
            () => periods.CreateBulkAsync(new CreateBulkFiscalPeriodsRequest(firmaId, pocetnaGodina, tip, brojPerioda, pocetniPeriod, ukljuciGodisnji), ct), ct);

    [McpMirrors(typeof(FiscalPeriodsController), nameof(FiscalPeriodsController.Lock))]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    [McpServerTool(Name = "zakljucaj_period", ReadOnly = false, Title = "Zaključaj period")]
    [Description("Zaključava fiskalni period i sprječava nove uvoze bruto bilansa. Prije poziva pokaži korisniku koji period se zaključava i traži izričitu potvrdu.")]
    public Task<string> ZakljucajPeriod(
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        CancellationToken ct = default) =>
        runner.RunAsync("zakljucaj_period", new { periodId }, () => periods.LockAsync(periodId, ct), ct);

    [McpMirrors(typeof(FiscalPeriodsController), nameof(FiscalPeriodsController.Unlock))]
    [HasPermission(BilansPermissions.PeriodsAllUnlock)]
    [McpServerTool(Name = "otkljucaj_period", ReadOnly = false, Title = "Otključaj period")]
    [Description("Otključava zaključani fiskalni period uz obavezno obrazloženje (najmanje 5 znakova) koje ide u revizijski log. Prije poziva pokaži korisniku period i obrazloženje i traži izričitu potvrdu.")]
    public Task<string> OtkljucajPeriod(
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Obavezno obrazloženje otključavanja (najmanje 5 znakova).")] string obrazlozenje,
        CancellationToken ct = default) =>
        runner.RunAsync("otkljucaj_period", new { periodId, obrazlozenje },
            () => periods.UnlockAsync(periodId, obrazlozenje, ct), ct);

    [McpMirrors(typeof(FiscalPeriodsController), nameof(FiscalPeriodsController.Delete))]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    [McpServerTool(Name = "obrisi_period", ReadOnly = false, Destructive = true, Title = "Obriši fiskalni period")]
    [Description("Briše otvoren fiskalni period. Prazan period se briše odmah; ako period već sadrži uvezena knjiženja ili bruto bilans, potrebno je prinudno=true i obrazlozenje (min. 5 znakova). Zaključani periodi i periodi sa finalizovanim izvještajima se ne mogu obrisati. UVIJEK traži izričitu potvrdu korisnika prije brisanja.")]
    public Task<string> ObrisiPeriod(
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Ako je true, briše period zajedno sa uvezenim podacima (obavezno obrazloženje).")] bool prinudno = false,
        [Description("Obrazloženje brisanja (obavezno min. 5 znakova kada period sadrži podatke).")] string? obrazlozenje = null,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_period", new { periodId, prinudno, obrazlozenje },
            () => periods.DeleteAsync(periodId, prinudno, obrazlozenje, ct), ct);

    [McpMirrors(typeof(FiscalPeriodsController), nameof(FiscalPeriodsController.DeleteBulk))]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    [McpServerTool(Name = "obrisi_periode_masovno", ReadOnly = false, Destructive = true, Title = "Masovno brisanje fiskalnih perioda")]
    [Description("Briše više odabranih otvorenih fiskalnih perioda odjednom. Zaključani periodi i periodi sa finalizovanim izvještajima se preskaču. Ako neki period sadrži uvezene podatke, potrebno je prinudno=true i obrazlozenje (min. 5 znakova). UVIJEK prikaži listu perioda i traži izričitu potvrdu korisnika prije brisanja.")]
    public Task<string> ObrisiPeriodeMasovno(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Lista Id-eva fiskalnih perioda (GUID) za brisanje.")] Guid[] periodIds,
        [Description("Ako je true, briše i periode koji sadrže uvezene podatke (obavezno obrazloženje).")] bool prinudno = false,
        [Description("Obrazloženje masovnog brisanja (obavezno min. 5 znakova kada neki period sadrži podatke).")] string? obrazlozenje = null,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_periode_masovno", new { firmaId, periodIds, prinudno, obrazlozenje },
            () => periods.DeleteBulkAsync(new BulkDeleteFiscalPeriodsRequest(firmaId, periodIds, prinudno, obrazlozenje), ct), ct);
}
