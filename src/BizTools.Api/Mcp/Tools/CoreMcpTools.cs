using System.ComponentModel;
using BizTools.Api.Controllers;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Application.Platform;
using BizTools.Core.Application.Services;
using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Partners;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;

namespace BizTools.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpGeneralTools(
    McpToolRunner runner,
    ICurrentUser currentUser,
    ModuleRegistry moduleRegistry,
    DashboardService dashboardService,
    SearchService searchService,
    NotificationService notificationService)
{
    [McpOwn("Informativni alat koji AI klijentu vraća identitet korisnika, današnji datum, prava i registrovane module.")]
    [Authorize]
    [McpServerTool(Name = "ko_sam_ja", ReadOnly = true, Title = "Ko sam ja")]
    [Description("Vraća podatke o prijavljenom korisniku, današnji datum (ISO), dodijeljene permisije i popis registrovanih modula platforme.")]
    public Task<string> KoSamJa(CancellationToken ct = default) =>
        runner.RunAsync("ko_sam_ja", null, () => Task.FromResult(new
        {
            danasnjiDatum = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"),
            korisnik = new
            {
                email = currentUser.Email,
                imeIPrezime = currentUser.FullName,
                tokenNaziv = currentUser.McpTokenName
            },
            permisije = currentUser.Permissions.OrderBy(p => p).ToList(),
            moduli = moduleRegistry.All.Select(m => new { m.ModuleKey, m.DisplayName }).ToList()
        }), ct);

    [McpMirrors(typeof(DashboardController), nameof(DashboardController.GetSummary))]
    [Authorize]
    [McpServerTool(Name = "komandna_tabla", ReadOnly = true, Title = "Komandna tabla")]
    [Description("Vraća sažetak komandne table za odabranu firmu (uključujući widgete aktivnih modula i broj nepročitanih obavještenja).")]
    public Task<string> KomandnaTabla(
        [Description("Opcioni identifikator firme (UUID). Ako nije naveden, uzima se prva dostupna firma.")] Guid? firmaId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("komandna_tabla", new { firmaId }, () => dashboardService.GetSummaryAsync(firmaId, ct), ct);

    [McpMirrors(typeof(DashboardController), nameof(DashboardController.ListModules))]
    [Authorize]
    [McpServerTool(Name = "moduli_platforme", ReadOnly = true, Title = "Moduli platforme")]
    [Description("Vraća katalog svih registrovanih modula BizTools OS platforme.")]
    public Task<string> ModuliPlatforme(CancellationToken ct = default) =>
        runner.RunAsync("moduli_platforme", null, () => Task.FromResult(moduleRegistry.All), ct);

    [McpMirrors(typeof(SearchController), nameof(SearchController.Search))]
    [Authorize]
    [McpServerTool(Name = "pretraga", ReadOnly = true, Title = "Univerzalna pretraga")]
    [Description("Pretražuje firme, poslovne partnere, kontni plan i aktivne module jednim upitom (najmanje 2 znaka).")]
    public Task<string> Pretraga(
        [Description("Pojam za pretragu (najmanje 2 znaka).")] string upit,
        [Description("Opcioni identifikator firme (UUID) za sužavanje pretrage.")] Guid? firmaId = null,
        [Description("Maksimalan broj rezultata (podrazumijevano 30).")] int maksRezultata = 30,
        CancellationToken ct = default) =>
        runner.RunAsync("pretraga", new { upit, firmaId, maksRezultata }, () => searchService.SearchAsync(firmaId, upit, maksRezultata, ct), ct);

    [McpMirrors(typeof(DashboardController), nameof(DashboardController.ListNotifications))]
    [Authorize]
    [McpServerTool(Name = "obavjestenja", ReadOnly = true, Title = "Moja obavještenja")]
    [Description("Vraća in-app obavještenja za prijavljenog korisnika.")]
    public Task<string> Obavjestenja(
        [Description("Ako je true, vraća samo nepročitana obavještenja.")] bool samoNeprocitana = false,
        [Description("Maksimalan broj zapisa (do 200).")] int limit = 100,
        CancellationToken ct = default) =>
        runner.RunAsync("obavjestenja", new { samoNeprocitana, limit }, () => notificationService.ListMineAsync(samoNeprocitana, limit, ct), ct);

    [McpMirrors(typeof(DashboardController), nameof(DashboardController.MarkNotificationRead))]
    [Authorize]
    [McpServerTool(Name = "oznaci_obavjestenje_procitanim", ReadOnly = false, Title = "Označi obavještenje pročitanim")]
    [Description("Označava odabrano obavještenje pročitanim. Prije poziva pokaži korisniku koje obavještenje se označava i traži izričitu potvrdu.")]
    public Task<string> OznaciObavjestenjeProcitanim(
        [Description("Identifikator obavještenja (UUID).")] Guid obavjestenjeId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("oznaci_obavjestenje_procitanim", new { obavjestenjeId }, () => notificationService.MarkAsReadAsync(obavjestenjeId, ct), ct);
}

[McpServerToolType]
public sealed class McpTenantTools(
    McpToolRunner runner,
    TenantService tenantService)
{
    [McpMirrors(typeof(TenantsController), nameof(TenantsController.List))]
    [HasAnyPermission(CorePermissions.TenantsAssignedRead, CorePermissions.TenantsAllRead)]
    [McpServerTool(Name = "firme", ReadOnly = true, Title = "Firme")]
    [Description("Lista dostupnih firmi (klijenata) sa jurisdikcijom (FBiH/RS/BrckoDistrikt) i aktivnim modulima.")]
    public Task<string> Firme(
        [Description("Uključi i neaktivne firme.")] bool ukljuciNeaktivne = false,
        CancellationToken ct = default) =>
        runner.RunAsync("firme", new { ukljuciNeaktivne }, () => tenantService.ListAsync(ukljuciNeaktivne, ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.GetById))]
    [HasAnyPermission(CorePermissions.TenantsAssignedRead, CorePermissions.TenantsAllRead)]
    [McpServerTool(Name = "firma_detalji", ReadOnly = true, Title = "Detalji firme")]
    [Description("Detaljni podaci jedne firme uključujući status aktivnih modula (interne napomene se ne vraćaju).")]
    public Task<string> FirmaDetalji(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("firma_detalji", new { firmaId }, () => tenantService.GetByIdAsync(firmaId, ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.Create))]
    [HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite)]
    [McpServerTool(Name = "kreiraj_firmu", ReadOnly = false, Title = "Kreiraj firmu")]
    [Description("Kreira novu firmu i automatski nasljeđuje zakonski kontni okvir njene jurisdikcije. Prije poziva pokaži korisniku sve podatke nove firme i traži izričitu potvrdu.")]
    public Task<string> KreirajFirmu(
        [Description("Jedinstvena šifra firme (npr. ALFA).")] string sifra,
        [Description("Pun naziv pravnog lica.")] string naziv,
        [Description("Jedinstveni identifikacioni broj (JIB).")] string jib,
        [Description("Jurisdikcija: FBiH, RS ili BrckoDistrikt.")] Jurisdiction jurisdikcija = Jurisdiction.FBiH,
        [Description("Veličina: Micro, Small, Medium ili Large.")] EntitySizeCategory velicina = EntitySizeCategory.Small,
        [Description("Da li je firma PDV obveznik.")] bool pdvObveznik = true,
        [Description("Valuta (podrazumijevano BAM).")] string valuta = "BAM",
        [Description("Adresa sjedišta.")] string? adresa = null,
        [Description("Grad.")] string? grad = null,
        [Description("Matični broj (MB).")] string? maticniBroj = null,
        [Description("Šifra djelatnosti (KD BiH, npr. 46.90).")] string? sifraDjelatnosti = null,
        [Description("Općina / Kanton / Distrikt.")] string? opcina = null,
        [Description("Ovlašteno lice / direktor.")] string? direktor = null,
        [Description("Certificirani računovođa (ime i prezime).")] string? racunovodja = null,
        [Description("Broj licence / certifikata računovođe.")] string? licencaRacunovodje = null,
        [Description("Glavni transakcijski (žiro) račun.")] string? transakcijskiRacun = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_firmu", new { sifra, naziv, jib, jurisdikcija }, () =>
            tenantService.CreateAsync(new SaveTenantRequest(
                sifra, naziv, jib, jurisdikcija, velicina, pdvObveznik, valuta, adresa, grad,
                false, true, null, maticniBroj, sifraDjelatnosti, opcina, direktor, racunovodja, licencaRacunovodje, transakcijskiRacun), 100, ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.Update))]
    [HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite)]
    [McpServerTool(Name = "izmijeni_firmu", ReadOnly = false, Title = "Izmijeni firmu")]
    [Description("Ažurira osnovne i zakonske zaglavne podatke postojeće firme (MB, KD BiH, općina, direktor, certificirani računovođa, licenca, žiro račun). Prije poziva pokaži korisniku staro i novo stanje i traži izričitu potvrdu.")]
    public Task<string> IzmijeniFirmu(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Šifra firme.")] string sifra,
        [Description("Naziv firme.")] string naziv,
        [Description("JIB firme.")] string jib,
        [Description("Jurisdikcija: FBiH, RS ili BrckoDistrikt.")] Jurisdiction jurisdikcija,
        [Description("Veličina: Micro, Small, Medium ili Large.")] EntitySizeCategory velicina = EntitySizeCategory.Small,
        [Description("PDV obveznik.")] bool pdvObveznik = true,
        [Description("Valuta (npr. BAM).")] string valuta = "BAM",
        [Description("Adresa.")] string? adresa = null,
        [Description("Grad.")] string? grad = null,
        [Description("Aktivna firma.")] bool aktivna = true,
        [Description("Matični broj (MB).")] string? maticniBroj = null,
        [Description("Šifra djelatnosti (KD BiH, npr. 46.90).")] string? sifraDjelatnosti = null,
        [Description("Općina / Kanton / Distrikt.")] string? opcina = null,
        [Description("Ovlašteno lice / direktor.")] string? direktor = null,
        [Description("Certificirani računovođa (ime i prezime).")] string? racunovodja = null,
        [Description("Broj licence / certifikata računovođe.")] string? licencaRacunovodje = null,
        [Description("Glavni transakcijski (žiro) račun.")] string? transakcijskiRacun = null,
        CancellationToken ct = default) =>
        runner.RunAsync("izmijeni_firmu", new { firmaId, sifra, naziv }, () =>
            tenantService.UpdateAsync(firmaId, new SaveTenantRequest(
                sifra, naziv, jib, jurisdikcija, velicina, pdvObveznik, valuta, adresa, grad, false, aktivna, null,
                maticniBroj, sifraDjelatnosti, opcina, direktor, racunovodja, licencaRacunovodje, transakcijskiRacun), ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.GetModules))]
    [HasAnyPermission(CorePermissions.ModulesAssignedRead, CorePermissions.ModulesAllManage)]
    [McpServerTool(Name = "moduli_firme", ReadOnly = true, Title = "Moduli firme")]
    [Description("Vraća status aktivacije svih modula za odabranu firmu.")]
    public Task<string> ModuliFirme(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("moduli_firme", new { firmaId }, () => tenantService.GetModulesAsync(firmaId, ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.SetModuleEnabled))]
    [HasPermission(CorePermissions.ModulesAllManage)]
    [McpServerTool(Name = "postavi_modul_firme", ReadOnly = false, Title = "Uključi ili isključi modul firme")]
    [Description("Uključuje ili isključuje modul za konkretnu firmu. Prije poziva pokaži korisniku tačnu promjenu i traži izričitu potvrdu.")]
    public Task<string> PostaviModulFirme(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Ključ modula (npr. bilans, kamate).")] string kljucModula,
        [Description("True za uključenje, false za isključenje.")] bool ukljucen,
        [Description("Obrazloženje izmjene za revizorski trag.")] string? obrazlozenje = null,
        CancellationToken ct = default) =>
        runner.RunAsync("postavi_modul_firme", new { firmaId, kljucModula, ukljucen }, () =>
            tenantService.SetModuleEnabledAsync(firmaId, new UpdateTenantModuleRequest(kljucModula, ukljucen, obrazlozenje), ct), ct);
}

[McpServerToolType]
public sealed class McpPartnerTools(
    McpToolRunner runner,
    IPartnerService partnerService)
{
    [McpMirrors(typeof(PartnersController), nameof(PartnersController.List))]
    [HasAnyPermission(CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead)]
    [McpServerTool(Name = "partneri", ReadOnly = true, Title = "Poslovni partneri")]
    [Description("Lista poslovnih partnera firme sa filtriranjem po pretrazi i ulogama (kupac, dobavljač, banka, institucija).")]
    public Task<string> Partneri(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Tekstualna pretraga po nazivu, šifri, JIB-u ili gradu.")] string? pretraga = null,
        [Description("Samo kupci.")] bool? kupac = null,
        [Description("Samo dobavljači.")] bool? dobavljac = null,
        [Description("Samo banke.")] bool? banka = null,
        [Description("Samo institucije.")] bool? institucija = null,
        [Description("Uključi neaktivne partnere.")] bool ukljuciNeaktivne = false,
        CancellationToken ct = default) =>
        runner.RunAsync("partneri", new { firmaId, pretraga, kupac, dobavljac }, () =>
            partnerService.ListAsync(firmaId, new PartnerFilter(pretraga, kupac, dobavljac, banka, institucija, ukljuciNeaktivne), ct), ct);

    [McpMirrors(typeof(PartnersController), nameof(PartnersController.GetById))]
    [HasAnyPermission(CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead)]
    [McpServerTool(Name = "partner_detalji", ReadOnly = true, Title = "Detalji partnera")]
    [Description("Detalji poslovnog partnera uključujući žiro račune (interne napomene se ne šalju).")]
    public Task<string> PartnerDetalji(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator partnera (UUID).")] Guid partnerId,
        CancellationToken ct = default) =>
        runner.RunAsync("partner_detalji", new { firmaId, partnerId }, () => partnerService.GetByIdAsync(firmaId, partnerId, ct), ct);

    [McpMirrors(typeof(PartnersController), nameof(PartnersController.FindByJib))]
    [HasAnyPermission(CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead)]
    [McpServerTool(Name = "pronadji_partnera_po_jibu", ReadOnly = true, Title = "Pronađi partnera po JIB-u")]
    [Description("Provjerava da li poslovni partner sa zadanim JIB-om već postoji u firmi.")]
    public Task<string> PronadjiPartneraPoJibu(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("JIB partnera.")] string jib,
        CancellationToken ct = default) =>
        runner.RunAsync("pronadji_partnera_po_jibu", new { firmaId, jib }, () => partnerService.FindByJibAsync(firmaId, jib, ct), ct);

    [McpMirrors(typeof(PartnersController), nameof(PartnersController.Create))]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    [McpServerTool(Name = "kreiraj_partnera", ReadOnly = false, Title = "Kreiraj partnera")]
    [Description("Dodaje novog poslovnog partnera u centralni šifarnik firme. Prije poziva pokaži korisniku podatke partnera i traži izričitu potvrdu.")]
    public Task<string> KreirajPartnera(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Šifra partnera.")] string sifra,
        [Description("Naziv partnera.")] string naziv,
        [Description("JIB (jedinstven po firmi).")] string? jib = null,
        [Description("PDV broj.")] string? pdvBroj = null,
        [Description("Uloga kupac.")] bool kupac = true,
        [Description("Uloga dobavljač.")] bool dobavljac = false,
        [Description("Uloga banka.")] bool banka = false,
        [Description("Uloga institucija.")] bool institucija = false,
        [Description("Adresa.")] string? adresa = null,
        [Description("Grad.")] string? grad = null,
        [Description("Država.")] string? drzava = "BiH",
        [Description("E-mail.")] string? email = null,
        [Description("Telefon.")] string? telefon = null,
        [Description("Podrazumijevani rok plaćanja u danima.")] int? rokPlacanjaDana = null,
        [Description("Eksterna ERP šifra.")] string? erpSifra = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_partnera", new { firmaId, sifra, naziv, jib }, () =>
            partnerService.CreateAsync(firmaId, new SavePartnerRequest(
                sifra, naziv, jib, pdvBroj, kupac, dobavljac, banka, institucija,
                adresa, grad, drzava, email, telefon, rokPlacanjaDana, erpSifra, null, true), ct), ct);

    [McpMirrors(typeof(PartnersController), nameof(PartnersController.Update))]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    [McpServerTool(Name = "izmijeni_partnera", ReadOnly = false, Title = "Izmijeni partnera")]
    [Description("Ažurira podatke postojećeg poslovnog partnera. Prije poziva pokaži korisniku staro i novo stanje i traži izričitu potvrdu.")]
    public Task<string> IzmijeniPartnera(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator partnera (UUID).")] Guid partnerId,
        [Description("Šifra partnera.")] string sifra,
        [Description("Naziv partnera.")] string naziv,
        [Description("JIB.")] string? jib = null,
        [Description("PDV broj.")] string? pdvBroj = null,
        [Description("Uloga kupac.")] bool kupac = true,
        [Description("Uloga dobavljač.")] bool dobavljac = false,
        [Description("Uloga banka.")] bool banka = false,
        [Description("Uloga institucija.")] bool institucija = false,
        [Description("Adresa.")] string? adresa = null,
        [Description("Grad.")] string? grad = null,
        [Description("Država.")] string? drzava = "BiH",
        [Description("E-mail.")] string? email = null,
        [Description("Telefon.")] string? telefon = null,
        [Description("Rok plaćanja u danima.")] int? rokPlacanjaDana = null,
        [Description("Eksterna ERP šifra.")] string? erpSifra = null,
        [Description("Aktivan.")] bool aktivan = true,
        CancellationToken ct = default) =>
        runner.RunAsync("izmijeni_partnera", new { firmaId, partnerId, sifra, naziv }, () =>
            partnerService.UpdateAsync(firmaId, partnerId, new SavePartnerRequest(
                sifra, naziv, jib, pdvBroj, kupac, dobavljac, banka, institucija,
                adresa, grad, drzava, email, telefon, rokPlacanjaDana, erpSifra, null, aktivan), ct), ct);

    [McpMirrors(typeof(PartnersController), nameof(PartnersController.Deactivate))]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    [McpServerTool(Name = "deaktiviraj_partnera", ReadOnly = false, Destructive = true, Title = "Deaktiviraj partnera")]
    [Description("Deaktivira poslovnog partnera u šifarniku firme. Prije poziva pokaži korisniku o kojem partneru se radi i traži izričitu potvrdu.")]
    public Task<string> DeaktivirajPartnera(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator partnera (UUID).")] Guid partnerId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("deaktiviraj_partnera", new { firmaId, partnerId }, () => partnerService.DeactivateAsync(firmaId, partnerId, ct), ct);

    [McpMirrors(typeof(PartnersController), nameof(PartnersController.AddBankAccount))]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    [McpServerTool(Name = "dodaj_racun_partnera", ReadOnly = false, Title = "Dodaj žiro račun partnera")]
    [Description("Dodaje bankovni/žiro račun poslovnom partneru. Prije poziva pokaži korisniku broj računa i banku i traži izričitu potvrdu.")]
    public Task<string> DodajRacunPartnera(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator partnera (UUID).")] Guid partnerId,
        [Description("Naziv banke.")] string nazivBanke,
        [Description("Broj računa.")] string brojRacuna,
        [Description("IBAN (opciono).")] string? iban = null,
        [Description("SWIFT/BIC (opciono).")] string? swift = null,
        [Description("Valuta (npr. BAM, EUR).")] string valuta = "BAM",
        [Description("Primarni račun.")] bool primarni = false,
        CancellationToken ct = default) =>
        runner.RunAsync("dodaj_racun_partnera", new { firmaId, partnerId, nazivBanke, brojRacuna }, () =>
            partnerService.AddBankAccountAsync(firmaId, partnerId, new SavePartnerBankAccountRequest(nazivBanke, brojRacuna, iban, swift, valuta, primarni), ct), ct);

    [McpMirrors(typeof(PartnersController), nameof(PartnersController.RemoveBankAccount))]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    [McpServerTool(Name = "ukloni_racun_partnera", ReadOnly = false, Destructive = true, Title = "Ukloni žiro račun partnera")]
    [Description("Uklanja bankovni račun poslovnog partnera. Prije poziva pokaži korisniku koji račun se uklanja i traži izričitu potvrdu.")]
    public Task<string> UkloniRacunPartnera(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator partnera (UUID).")] Guid partnerId,
        [Description("Identifikator bankovnog računa (UUID).")] Guid racunId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("ukloni_racun_partnera", new { firmaId, partnerId, racunId }, () => partnerService.RemoveBankAccountAsync(firmaId, partnerId, racunId, ct), ct);
}

[McpServerToolType]
public sealed class McpAccountTools(
    McpToolRunner runner,
    IChartOfAccountsService accountsService)
{
    [McpMirrors(typeof(AccountsController), nameof(AccountsController.List))]
    [HasAnyPermission(CorePermissions.AccountsAssignedRead, CorePermissions.AccountsAllRead)]
    [McpServerTool(Name = "kontni_plan", ReadOnly = true, Title = "Kontni plan firme")]
    [Description("Vraća dvoslojni kontni plan firme (zakonska sintetička + analitička konta) uz filter po klasi, prefiksu ili pretrazi.")]
    public Task<string> KontniPlan(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Pretraga po broju ili nazivu konta.")] string? pretraga = null,
        [Description("Klasa konta (0–9).")] int? klasa = null,
        [Description("Prefiks konta (npr. 211, 432).")] string? prefiks = null,
        [Description("Samo sintetička (true) ili analitička (false) konta.")] bool? sinteticko = null,
        [Description("Uključi neaktivna konta.")] bool ukljuciNeaktivna = false,
        CancellationToken ct = default) =>
        runner.RunAsync("kontni_plan", new { firmaId, pretraga, klasa, prefiks }, () =>
            accountsService.ListAsync(firmaId, new AccountFilter(pretraga, klasa, prefiks, sinteticko, ukljuciNeaktivna), ct), ct);

    [McpMirrors(typeof(AccountsController), nameof(AccountsController.Create))]
    [HasAnyPermission(CorePermissions.AccountsAssignedWrite, CorePermissions.AccountsAllWrite)]
    [McpServerTool(Name = "kreiraj_konto", ReadOnly = false, Title = "Kreiraj konto")]
    [Description("Dodaje novo analitičko ili sintetičko konto u kontni plan firme. Prije poziva pokaži korisniku broj i naziv konta i traži izričitu potvrdu.")]
    public Task<string> KreirajKonto(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Broj konta (2–20 cifara, npr. 2110).")] string brojKonta,
        [Description("Naziv konta.")] string naziv,
        [Description("Prirodna strana (Debit ili Credit). Ako se izostavi, izvodi se iz klase.")] AccountNaturalSide? prirodnaStrana = null,
        [Description("Kategorija pozicije (Asset, Liability, Equity, Revenue, Expense, OffBalance).")] AccountCategory? kategorija = null,
        [Description("Sintetičko konto.")] bool sinteticko = false,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_konto", new { firmaId, brojKonta, naziv }, () =>
            accountsService.CreateAsync(firmaId, new SaveCompanyAccountRequest(brojKonta, naziv, prirodnaStrana, kategorija, sinteticko, true), ct), ct);

    [McpMirrors(typeof(AccountsController), nameof(AccountsController.Update))]
    [HasAnyPermission(CorePermissions.AccountsAssignedWrite, CorePermissions.AccountsAllWrite)]
    [McpServerTool(Name = "izmijeni_konto", ReadOnly = false, Title = "Izmijeni konto")]
    [Description("Mijenja naziv ili osobine konta u kontnom planu firme. Prije poziva pokaži korisniku staro i novo stanje i traži izričitu potvrdu.")]
    public Task<string> IzmijeniKonto(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator konta (UUID).")] Guid kontoId,
        [Description("Broj konta.")] string brojKonta,
        [Description("Naziv konta.")] string naziv,
        [Description("Prirodna strana (Debit ili Credit).")] AccountNaturalSide? prirodnaStrana = null,
        [Description("Kategorija.")] AccountCategory? kategorija = null,
        [Description("Sintetičko konto.")] bool sinteticko = false,
        [Description("Aktivno konto.")] bool aktivno = true,
        CancellationToken ct = default) =>
        runner.RunAsync("izmijeni_konto", new { firmaId, kontoId, brojKonta, naziv }, () =>
            accountsService.UpdateAsync(firmaId, kontoId, new SaveCompanyAccountRequest(brojKonta, naziv, prirodnaStrana, kategorija, sinteticko, aktivno), ct), ct);

    [McpMirrors(typeof(AccountsController), nameof(AccountsController.Deactivate))]
    [HasAnyPermission(CorePermissions.AccountsAssignedWrite, CorePermissions.AccountsAllWrite)]
    [McpServerTool(Name = "deaktiviraj_konto", ReadOnly = false, Destructive = true, Title = "Deaktiviraj konto")]
    [Description("Deaktivira konto iz kontnog plana firme. Prije poziva pokaži korisniku koje konto se deaktivira i traži izričitu potvrdu.")]
    public Task<string> DeaktivirajKonto(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator konta (UUID).")] Guid kontoId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("deaktiviraj_konto", new { firmaId, kontoId }, () => accountsService.DeactivateAsync(firmaId, kontoId, ct), ct);
}

[McpServerToolType]
public sealed class McpRegulatoryTools(
    McpToolRunner runner,
    RegulatoryService regulatoryService)
{
    [McpMirrors(typeof(RegulatoryController), nameof(RegulatoryController.ListRates))]
    [HasPermission(CorePermissions.RegulatoryAllRead)]
    [McpServerTool(Name = "regulatorne_stope", ReadOnly = true, Title = "Regulatorne stope")]
    [Description("Vraća globalne zakonske stope (zatezne kamate FBiH/RS/BD, PDV, doprinosi, porezi) u procentima.")]
    public Task<string> RegulatorneStope(
        [Description("Opciona jurisdikcija: FBiH, RS ili BrckoDistrikt.")] Jurisdiction? jurisdikcija = null,
        [Description("Opciona kategorija: StatutoryInterest, Vat, PayrollContribution, IncomeTax, Other.")] RegulatoryRateCategory? kategorija = null,
        CancellationToken ct = default) =>
        runner.RunAsync("regulatorne_stope", new { jurisdikcija, kategorija }, () => regulatoryService.ListRatesAsync(jurisdikcija, kategorija, ct), ct);

    [McpMirrors(typeof(RegulatoryController), nameof(RegulatoryController.CreateRate))]
    [HasPermission(CorePermissions.RegulatoryAllWrite)]
    [McpServerTool(Name = "dodaj_regulatornu_stopu", ReadOnly = false, Title = "Dodaj regulatornu stopu")]
    [Description("Dodaje novu zakonsku/regulatornu stopu u globalni registar. Prije poziva pokaži korisniku sve parametre i pravni osnov i traži izričitu potvrdu.")]
    public Task<string> DodajRegulatornuStopu(
        [Description("Jurisdikcija: FBiH, RS ili BrckoDistrikt.")] Jurisdiction jurisdikcija,
        [Description("Kategorija stope.")] RegulatoryRateCategory kategorija,
        [Description("Šifra stope.")] string sifra,
        [Description("Naziv stope.")] string naziv,
        [Description("Datum početka važenja (ISO: yyyy-MM-dd).")] DateOnly vaziOd,
        [Description("Pravni osnov (npr. Službene novine).")] string pravniOsnov,
        [Description("Datum prestanka važenja (ISO: yyyy-MM-dd, opciono).")] DateOnly? vaziDo = null,
        [Description("Procentualna stopa (npr. 10.0).")] decimal? stopaPct = null,
        [Description("Fiksni iznos u KM (opciono).")] decimal? fiksniIznos = null,
        CancellationToken ct = default) =>
        runner.RunAsync("dodaj_regulatornu_stopu", new { jurisdikcija, kategorija, sifra, vaziOd, stopaPct }, () =>
            regulatoryService.CreateRateAsync(new SaveRegulatoryRateRequest(jurisdikcija, kategorija, sifra, naziv, vaziOd, vaziDo, stopaPct, fiksniIznos, pravniOsnov), ct), ct);

    [McpMirrors(typeof(RegulatoryController), nameof(RegulatoryController.ListHolidays))]
    [HasPermission(CorePermissions.RegulatoryAllRead)]
    [McpServerTool(Name = "praznici", ReadOnly = true, Title = "Kalendar praznika BiH")]
    [Description("Vraća službene neradne dane i praznike u BiH za zadatu godinu i jurisdikciju.")]
    public Task<string> Praznici(
        [Description("Godina (npr. 2026).")] int? godina = null,
        [Description("Jurisdikcija (FBiH, RS, BrckoDistrikt).")] Jurisdiction? jurisdikcija = null,
        CancellationToken ct = default) =>
        runner.RunAsync("praznici", new { godina, jurisdikcija }, () => regulatoryService.ListHolidaysAsync(godina, jurisdikcija, ct), ct);

    [McpMirrors(typeof(RegulatoryController), nameof(RegulatoryController.CreateHoliday))]
    [HasPermission(CorePermissions.RegulatoryAllWrite)]
    [McpServerTool(Name = "dodaj_praznik", ReadOnly = false, Title = "Dodaj praznik")]
    [Description("Dodaje neradni dan u globalni kalendar praznika BiH. Prije poziva pokaži korisniku datum i naziv praznika i traži izričitu potvrdu.")]
    public Task<string> DodajPraznik(
        [Description("Datum praznika (ISO: yyyy-MM-dd).")] DateOnly datum,
        [Description("Naziv praznika.")] string naziv,
        [Description("Jurisdikcija (prazno za cijelu BiH).")] Jurisdiction? jurisdikcija = null,
        CancellationToken ct = default) =>
        runner.RunAsync("dodaj_praznik", new { datum, naziv, jurisdikcija }, () =>
            regulatoryService.CreateHolidayAsync(new SavePublicHolidayRequest(datum, naziv, jurisdikcija), ct), ct);

    [McpMirrors(typeof(RegulatoryController), nameof(RegulatoryController.ListChartTemplates))]
    [HasPermission(CorePermissions.RegulatoryAllRead)]
    [McpServerTool(Name = "zakonski_kontni_okvir", ReadOnly = true, Title = "Zakonski kontni okvir BiH")]
    [Description("Vraća službeni sintetički kontni okvir za FBiH, RS ili Brčko distrikt (Sloj 1).")]
    public Task<string> ZakonskiKontniOkvir(
        [Description("Jurisdikcija: FBiH, RS ili BrckoDistrikt.")] Jurisdiction? jurisdikcija = null,
        CancellationToken ct = default) =>
        runner.RunAsync("zakonski_kontni_okvir", new { jurisdikcija }, () => regulatoryService.ListChartTemplatesAsync(jurisdikcija, ct), ct);
}

[McpServerToolType]
public sealed class McpAdminTools(
    McpToolRunner runner,
    IAdminService adminService)
{
    [McpMirrors(typeof(AdminController), nameof(AdminController.ListUsers))]
    [HasAnyPermission(CorePermissions.AdminUsersRead, CorePermissions.AdminOwnUsersRead)]
    [McpServerTool(Name = "korisnici", ReadOnly = true, Title = "Korisnici")]
    [Description("Vraća popis korisnika (svih za glavnog administratora ili vlastitih za administratora firme), njihovih uloga i dodijeljenih firmi.")]
    public Task<string> Korisnici(CancellationToken ct = default) =>
        runner.RunAsync("korisnici", null, () => adminService.ListUsersAsync(ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.CreateUser))]
    [HasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite)]
    [McpServerTool(Name = "kreiraj_korisnika", ReadOnly = false, Title = "Kreiraj korisnika")]
    [Description("Kreira novog korisnika sa privremenom lozinkom (obavezna promjena pri prvoj prijavi). Prije poziva pokaži korisniku e-mail, ime i uloge i traži izričitu potvrdu.")]
    public Task<string> KreirajKorisnika(
        [Description("E-mail adresa.")] string email,
        [Description("Ime i prezime.")] string imeIPrezime,
        [Description("Privremena lozinka (min. 8 znakova, veliko, malo slovo i cifra).")] string privremenaLozinka,
        [Description("Lista naziva uloga (npr. Računovođa).")] string[] uloge,
        [Description("Maksimalan broj firmi.")] int maksFirmi = 5,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_korisnika", new { email, imeIPrezime, uloge }, () =>
            adminService.CreateUserAsync(new CreateAdminUserRequest(email, imeIPrezime, privremenaLozinka, uloge, maksFirmi), ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.UpdateUser))]
    [HasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite)]
    [McpServerTool(Name = "izmijeni_korisnika", ReadOnly = false, Title = "Izmijeni korisnika")]
    [Description("Ažurira status, uloge i kvotu firmi postojećeg korisnika. Prije poziva pokaži korisniku tačne promjene i traži izričitu potvrdu.")]
    public Task<string> IzmijeniKorisnika(
        [Description("Identifikator korisnika (UUID).")] Guid korisnikId,
        [Description("Ime i prezime.")] string imeIPrezime,
        [Description("Aktivan nalog.")] bool aktivan,
        [Description("Obavezna promjena lozinke.")] bool obaveznaPromjenaLozinke,
        [Description("Maksimalan broj firmi.")] int maksFirmi,
        [Description("Lista uloga.")] string[] uloge,
        CancellationToken ct = default) =>
        runner.RunAsync("izmijeni_korisnika", new { korisnikId, imeIPrezime, aktivan, uloge }, () =>
            adminService.UpdateUserAsync(korisnikId, new UpdateAdminUserRequest(imeIPrezime, aktivan, obaveznaPromjenaLozinke, maksFirmi, uloge, []), ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.AssignTenant))]
    [HasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite)]
    [McpServerTool(Name = "dodijeli_firmu_korisniku", ReadOnly = false, Title = "Dodijeli firmu korisniku")]
    [Description("Dodjeljuje korisniku pristup firmi (ReadOnly ili Full, uz opciono ograničenje fiskalne godine). Prije poziva pokaži korisniku detalje dodjele i traži izričitu potvrdu.")]
    public Task<string> DodijeliFirmuKorisniku(
        [Description("Identifikator korisnika (UUID).")] Guid korisnikId,
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Nivo pristupa: ReadOnly ili Full.")] TenantAccessLevel nivoPristupa = TenantAccessLevel.Full,
        [Description("Opciono ograničenje na fiskalnu godinu (npr. za revizora).")] int? dozvoljenaGodina = null,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("dodijeli_firmu_korisniku", new { korisnikId, firmaId, nivoPristupa, dozvoljenaGodina }, () =>
            adminService.AssignTenantAsync(korisnikId, new AssignUserTenantRequest(firmaId, nivoPristupa, dozvoljenaGodina), ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.RemoveTenantAssignment))]
    [HasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite)]
    [McpServerTool(Name = "ukloni_firmu_korisniku", ReadOnly = false, Destructive = true, Title = "Ukloni pristup firmi")]
    [Description("Uklanja korisniku pristup odabranoj firmi. Prije poziva pokaži korisniku o kojem korisniku i firmi se radi i traži izričitu potvrdu.")]
    public Task<string> UkloniFirmuKorisniku(
        [Description("Identifikator korisnika (UUID).")] Guid korisnikId,
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("ukloni_firmu_korisniku", new { korisnikId, firmaId }, () => adminService.RemoveTenantAssignmentAsync(korisnikId, firmaId, ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.ListRoles))]
    [HasPermission(CorePermissions.AdminRolesRead)]
    [McpServerTool(Name = "uloge", ReadOnly = true, Title = "Uloge i permisije")]
    [Description("Vraća sve uloge u sistemu sa pridruženim permisijama.")]
    public Task<string> Uloge(CancellationToken ct = default) =>
        runner.RunAsync("uloge", null, () => adminService.ListRolesAsync(ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.CreateRole))]
    [HasPermission(CorePermissions.AdminRolesWrite)]
    [McpServerTool(Name = "kreiraj_ulogu", ReadOnly = false, Title = "Kreiraj ulogu")]
    [Description("Kreira novu ulogu sa izabranim permisijama. Prije poziva pokaži korisniku naziv uloge i permisije i traži izričitu potvrdu.")]
    public Task<string> KreirajUlogu(
        [Description("Naziv uloge.")] string naziv,
        [Description("Opis uloge.")] string opis,
        [Description("Lista permisija.")] string[] permisije,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_ulogu", new { naziv, permisije }, () => adminService.CreateRoleAsync(new SaveRoleRequest(naziv, opis, permisije), ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.UpdateRole))]
    [HasPermission(CorePermissions.AdminRolesWrite)]
    [McpServerTool(Name = "izmijeni_ulogu", ReadOnly = false, Title = "Izmijeni ulogu")]
    [Description("Mijenja opis i skup permisija postojeće uloge. Prije poziva pokaži korisniku tačne promjene i traži izričitu potvrdu.")]
    public Task<string> IzmijeniUlogu(
        [Description("Identifikator uloge (UUID).")] Guid ulogaId,
        [Description("Naziv uloge.")] string naziv,
        [Description("Opis uloge.")] string opis,
        [Description("Novi skup permisija.")] string[] permisije,
        CancellationToken ct = default) =>
        runner.RunAsync("izmijeni_ulogu", new { ulogaId, naziv, permisije }, () => adminService.UpdateRoleAsync(ulogaId, new SaveRoleRequest(naziv, opis, permisije), ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.ListPermissions))]
    [HasPermission(CorePermissions.AdminRolesRead)]
    [McpServerTool(Name = "sve_permisije", ReadOnly = true, Title = "Sve registrovane permisije")]
    [Description("Vraća potpuni katalog svih registrovanih permisija jezgre i modula.")]
    public Task<string> SvePermisije(CancellationToken ct = default) =>
        runner.RunAsync("sve_permisije", null, () => Task.FromResult(adminService.ListAllRegisteredPermissions()), ct);
}

[McpServerToolType]
public sealed class McpAuditTools(
    McpToolRunner runner,
    AuditService auditService)
{
    [McpMirrors(typeof(AuditController), nameof(AuditController.QueryAuditLogs))]
    [HasPermission(CorePermissions.AuditAllRead)]
    [McpServerTool(Name = "revizijski_log", ReadOnly = true, Title = "Revizijski log")]
    [Description("Pregled jedinstvenog revizorskog traga platforme (ko, kada, nad kojom firmom i modulom).")]
    public Task<string> RevizijskiLog(
        [Description("Opcioni identifikator firme (UUID).")] Guid? firmaId = null,
        [Description("Opcioni ključ modula (npr. core, bilans, kamate).")] string? modul = null,
        [Description("Opcioni filter radnje.")] string? radnja = null,
        [Description("Tekstualna pretraga.")] string? pretraga = null,
        [Description("Maksimalan broj redova (do 500).")] int limit = 200,
        CancellationToken ct = default) =>
        runner.RunAsync("revizijski_log", new { firmaId, modul, radnja, pretraga, limit }, () =>
            auditService.QueryAuditLogsAsync(new AuditLogFilter(firmaId, modul, radnja, pretraga, null, null, limit), ct), ct);

    [McpMirrors(typeof(AuditController), nameof(AuditController.QueryMcpCalls))]
    [HasPermission(CorePermissions.AuditAllRead)]
    [McpServerTool(Name = "mcp_pozivi", ReadOnly = true, Title = "Log MCP poziva")]
    [Description("Pregled svih poziva MCP alata iz eksternih AI klijenata.")]
    public Task<string> McpPozivi(
        [Description("Opcioni naziv MCP alata.")] string? alat = null,
        [Description("Opcioni e-mail korisnika.")] string? email = null,
        [Description("Opcioni ishod (ok, error, domain:...).")] string? ishod = null,
        [Description("Maksimalan broj redova (do 500).")] int limit = 200,
        CancellationToken ct = default) =>
        runner.RunAsync("mcp_pozivi", new { alat, email, ishod, limit }, () =>
            auditService.QueryMcpCallsAsync(new McpCallLogFilter(alat, email, ishod, null, null, limit), ct), ct);
}
