using System.ComponentModel;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Kamate.Api;
using BizTools.Modules.Kamate.Application.Dtos;
using BizTools.Modules.Kamate.Application.Services;
using BizTools.Modules.Kamate.Domain;
using ModelContextProtocol.Server;

namespace BizTools.Modules.Kamate.Mcp;

[McpServerToolType]
[RequiresModule(KamatePermissions.ModuleKey)]
public sealed class McpKamateTools(
    IMcpToolRunner runner,
    InterestCaseService service)
{
    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.List))]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    [McpServerTool(Name = "kamate_predmeti", ReadOnly = true, Title = "Predmeti kamatnog lista")]
    [Description("Lista predmeta kamatnih listova za firmu sa ukupno fakturisanim i uplaćenim iznosima (u valuti predmeta).")]
    public Task<string> KamatePredmeti(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Opciona pretraga po broju predmeta, nazivu ili partneru.")] string? pretraga = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_predmeti", new { firmaId, pretraga }, () => service.ListCasesAsync(firmaId, pretraga, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.GetById))]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    [McpServerTool(Name = "kamate_predmet_detalji", ReadOnly = true, Title = "Detalji kamatnog lista")]
    [Description("Detalji predmeta kamatnog lista sa svim računima, uplatama i troškovima.")]
    public Task<string> KamatePredmetDetalji(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_predmet_detalji", new { firmaId, predmetId }, () => service.GetCaseAsync(firmaId, predmetId, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.Create))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_kreiraj_predmet", ReadOnly = false, Title = "Kreiraj kamatni list")]
    [Description("Kreira novi predmet kamatnog lista. Prije poziva pokaži korisniku sve parametre predmeta i traži izričitu potvrdu.")]
    public Task<string> KamateKreirajPredmet(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Broj predmeta (npr. KL-2026-001).")] string brojPredmeta,
        [Description("Naziv predmeta.")] string naziv,
        [Description("Opcioni UUID partnera iz centralnog šifarnika.")] Guid? partnerId = null,
        [Description("Naziv dužnika/partnera (obavezno ako partnerId nije naveden).")] string? nazivPartnera = null,
        [Description("JIB dužnika (opciono).")] string? jibPartnera = null,
        [Description("Datum obračuna (ISO yyyy-MM-dd).")] DateOnly? datumObracuna = null,
        [Description("Režim stope: StatutoryFBiH, StatutoryRS, StatutoryBrcko ili ContractualFixed.")] InterestRateType tipStope = InterestRateType.StatutoryFBiH,
        [Description("Ugovorna godišnja stopa (%) ako je ContractualFixed.")] decimal? ugovornaStopaPct = null,
        [Description("Metod: Proportional ili Conformal.")] InterestCalculationMethod metod = InterestCalculationMethod.Proportional,
        [Description("Konvencija dana: ActualActual, Actual365 ili Actual360.")] DayCountConvention brojanjeDana = DayCountConvention.ActualActual,
        [Description("Redoslijed zatvaranja uplata: LegalZoo313, PrincipalFirst ili LinkedInvoiceThenFifo.")] PaymentAllocationOrder redoslijedUplata = PaymentAllocationOrder.PrincipalFirst,
        [Description("Ograniči kamatu na visinu glavnice (čl. 3. FBiH).")] bool ograniciKamateNaGlavnicu = true,
        [Description("Valuta (npr. BAM).")] string valuta = "BAM",
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_kreiraj_predmet", new { firmaId, brojPredmeta, naziv, tipStope }, () =>
            service.CreateCaseAsync(firmaId, new SaveInterestCaseRequest(
                brojPredmeta, naziv, partnerId, nazivPartnera, jibPartnera, null, valuta,
                datumObracuna, tipStope, ugovornaStopaPct, metod, brojanjeDana, redoslijedUplata, ograniciKamateNaGlavnicu), ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.Update))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_izmijeni_predmet", ReadOnly = false, Title = "Izmijeni kamatni list")]
    [Description("Mijenja parametre postojećeg predmeta kamatnog lista. Prije poziva pokaži korisniku staro i novo stanje i traži izričitu potvrdu.")]
    public Task<string> KamateIzmijeniPredmet(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Broj predmeta.")] string brojPredmeta,
        [Description("Naziv predmeta.")] string naziv,
        [Description("Opcioni UUID partnera.")] Guid? partnerId = null,
        [Description("Naziv dužnika.")] string? nazivPartnera = null,
        [Description("Datum obračuna (ISO yyyy-MM-dd).")] DateOnly? datumObracuna = null,
        [Description("Režim stope.")] InterestRateType tipStope = InterestRateType.StatutoryFBiH,
        [Description("Ugovorna stopa (%).")] decimal? ugovornaStopaPct = null,
        [Description("Metod obračuna.")] InterestCalculationMethod metod = InterestCalculationMethod.Proportional,
        [Description("Konvencija dana.")] DayCountConvention brojanjeDana = DayCountConvention.ActualActual,
        [Description("Redoslijed zatvaranja uplata.")] PaymentAllocationOrder redoslijedUplata = PaymentAllocationOrder.PrincipalFirst,
        [Description("Ograniči kamatu na visinu glavnice.")] bool ograniciKamateNaGlavnicu = true,
        [Description("Valuta.")] string valuta = "BAM",
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_izmijeni_predmet", new { firmaId, predmetId, brojPredmeta, naziv }, () =>
            service.UpdateCaseAsync(firmaId, predmetId, new SaveInterestCaseRequest(
                brojPredmeta, naziv, partnerId, nazivPartnera, null, null, valuta,
                datumObracuna, tipStope, ugovornaStopaPct, metod, brojanjeDana, redoslijedUplata, ograniciKamateNaGlavnicu), ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.Delete))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_obrisi_predmet", ReadOnly = false, Destructive = true, Title = "Obriši kamatni list")]
    [Description("Trajno briše predmet kamatnog lista sa svim računima i uplatama. Prije poziva pokaži korisniku naziv predmeta i traži izričitu potvrdu.")]
    public Task<string> KamateObrisiPredmet(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("kamate_obrisi_predmet", new { firmaId, predmetId }, () => service.DeleteCaseAsync(firmaId, predmetId, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.AddInvoice))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_dodaj_racun", ReadOnly = false, Title = "Dodaj račun u kamatni list")]
    [Description("Dodaje račun/fakturu u predmet kamatnog lista. Prije poziva pokaži korisniku broj računa, dospijeće i iznos i traži izričitu potvrdu.")]
    public Task<string> KamateDodajRacun(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Broj računa.")] string brojRacuna,
        [Description("Datum izdavanja (ISO yyyy-MM-dd).")] DateOnly datumIzdavanja,
        [Description("Datum dospijeća (ISO yyyy-MM-dd).")] DateOnly datumDospijeca,
        [Description("Iznos računa.")] decimal iznos,
        [Description("Opis (opciono).")] string? opis = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_dodaj_racun", new { firmaId, predmetId, brojRacuna, iznos }, () =>
            service.AddInvoiceAsync(firmaId, predmetId, new SaveInterestInvoiceRequest(brojRacuna, datumIzdavanja, datumDospijeca, iznos, opis), ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.DeleteInvoice))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_obrisi_racun", ReadOnly = false, Destructive = true, Title = "Obriši račun iz kamatnog lista")]
    [Description("Briše račun iz predmeta kamatnog lista. Prije poziva pokaži korisniku koji račun se briše i traži izričitu potvrdu.")]
    public Task<string> KamateObrisiRacun(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Identifikator računa (UUID).")] Guid racunId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("kamate_obrisi_racun", new { firmaId, predmetId, racunId }, () => service.DeleteInvoiceAsync(firmaId, predmetId, racunId, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.AddPayment))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_dodaj_uplatu", ReadOnly = false, Title = "Dodaj uplatu u kamatni list")]
    [Description("Dodaje uplatu u predmet kamatnog lista. Prije poziva pokaži korisniku datum i iznos uplate i traži izričitu potvrdu.")]
    public Task<string> KamateDodajUplatu(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Broj izvoda / referenca.")] string referenca,
        [Description("Datum uplate (ISO yyyy-MM-dd).")] DateOnly datumUplate,
        [Description("Iznos uplate.")] decimal iznos,
        [Description("Opcioni UUID vezanog računa.")] Guid? vezaniRacunId = null,
        [Description("Opis (opciono).")] string? opis = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_dodaj_uplatu", new { firmaId, predmetId, referenca, iznos }, () =>
            service.AddPaymentAsync(firmaId, predmetId, new SaveInterestPaymentRequest(referenca, datumUplate, iznos, vezaniRacunId, opis), ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.DeletePayment))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_obrisi_uplatu", ReadOnly = false, Destructive = true, Title = "Obriši uplatu iz kamatnog lista")]
    [Description("Briše uplatu iz predmeta kamatnog lista. Prije poziva pokaži korisniku koju uplatu brišete i traži izričitu potvrdu.")]
    public Task<string> KamateObrisiUplatu(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Identifikator uplate (UUID).")] Guid uplataId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("kamate_obrisi_uplatu", new { firmaId, predmetId, uplataId }, () => service.DeletePaymentAsync(firmaId, predmetId, uplataId, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.AddExpense))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_dodaj_trosak", ReadOnly = false, Title = "Dodaj trošak opomene/postupka")]
    [Description("Dodaje trošak opomene ili postupka u kamatni list. Prije poziva pokaži korisniku datum, opis i iznos i traži izričitu potvrdu.")]
    public Task<string> KamateDodajTrosak(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Datum troška (ISO yyyy-MM-dd).")] DateOnly datumTroska,
        [Description("Iznos troška.")] decimal iznos,
        [Description("Opis troška.")] string opis,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_dodaj_trosak", new { firmaId, predmetId, datumTroska, iznos }, () =>
            service.AddExpenseAsync(firmaId, predmetId, new SaveInterestExpenseRequest(datumTroska, iznos, opis), ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.DeleteExpense))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_obrisi_trosak", ReadOnly = false, Destructive = true, Title = "Obriši trošak iz kamatnog lista")]
    [Description("Briše trošak iz predmeta kamatnog lista. Prije poziva pokaži korisniku koji trošak se briše i traži izričitu potvrdu.")]
    public Task<string> KamateObrisiTrosak(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Identifikator troška (UUID).")] Guid trosakId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("kamate_obrisi_trosak", new { firmaId, predmetId, trosakId }, () => service.DeleteExpenseAsync(firmaId, predmetId, trosakId, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.Calculate))]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    [McpServerTool(Name = "kamate_obracun", ReadOnly = true, Title = "Deterministički obračun kamatnog lista")]
    [Description("Izvršava tačan deterministički obračun zatezne ili ugovorne kamate na zadati datum (po stopama iz core.regulatory_rates).")]
    public Task<string> KamateObracun(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Opcioni datum obračuna (ISO yyyy-MM-dd). Ako se izostavi, koristi datum sa predmeta.")] DateOnly? datumObracuna = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_obracun", new { firmaId, predmetId, datumObracuna }, () => service.CalculateCaseAsync(firmaId, predmetId, datumObracuna, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.ListOpenItemsProviders))]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    [McpServerTool(Name = "kamate_izvori_otvorenih_stavki", ReadOnly = true, Title = "Dostupni izvori otvorenih stavki")]
    [Description("Vraća popis aktivnih modula iz kojih kamatni list može automatski povući otvorene račune i uplate.")]
    public Task<string> KamateIzvoriOtvorenihStavki(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_izvori_otvorenih_stavki", new { firmaId }, () => service.ListAvailableOpenItemsProvidersAsync(firmaId, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.PreviewOpenItems))]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    [McpServerTool(Name = "kamate_pregled_otvorenih_stavki", ReadOnly = true, Title = "Pregled otvorenih stavki iz povezanog modula")]
    [Description("Prikazuje pronađene račune i uplate iz povezanog modula (uz oznaku već uvezenih stavki) prije uvoza u kamatni list.")]
    public Task<string> KamatePregledOtvorenihStavki(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Ključ izvornog modula (npr. bilans, racuni).")] string izvorniModul,
        [Description("Opcioni UUID partnera.")] Guid? partnerId = null,
        [Description("Opcioni JIB partnera.")] string? jibPartnera = null,
        [Description("Period od (ISO yyyy-MM-dd).")] DateOnly? od = null,
        [Description("Period do (ISO yyyy-MM-dd).")] DateOnly? @do = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_pregled_otvorenih_stavki", new { firmaId, predmetId, izvorniModul }, () =>
            service.PreviewOpenItemsFromProviderAsync(firmaId, predmetId, izvorniModul, partnerId, jibPartnera, od, @do, ct), ct);

    [McpMirrors(typeof(InterestCasesController), nameof(InterestCasesController.ImportOpenItems))]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [McpServerTool(Name = "kamate_uvezi_otvorene_stavke", ReadOnly = false, Title = "Uvezi otvorene stavke iz povezanog modula")]
    [Description("Idempotentno uvozi nove račune i uplate iz povezanog modula u predmet kamatnog lista bez dupliranja. Prije poziva pokaži korisniku pronađene stavke i traži izričitu potvrdu.")]
    public Task<string> KamateUveziOtvoreneStavke(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator predmeta (UUID).")] Guid predmetId,
        [Description("Ključ izvornog modula.")] string izvorniModul,
        [Description("Opcioni UUID partnera.")] Guid? partnerId = null,
        [Description("Opcioni JIB partnera.")] string? jibPartnera = null,
        [Description("Period od (ISO yyyy-MM-dd).")] DateOnly? od = null,
        [Description("Period do (ISO yyyy-MM-dd).")] DateOnly? @do = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kamate_uvezi_otvorene_stavke", new { firmaId, predmetId, izvorniModul }, () =>
            service.ImportOpenItemsFromProviderAsync(firmaId, predmetId, new ImportFromProviderRequest(izvorniModul, partnerId, jibPartnera, od, @do), ct), ct);
}

[McpServerToolType]
[RequiresModule(KamatePermissions.ModuleKey)]
public sealed class McpKreditTools(
    IMcpToolRunner runner,
    LoanPlanService service)
{
    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.List))]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    [McpServerTool(Name = "kredit_planovi", ReadOnly = true, Title = "Kreditni planovi")]
    [Description("Lista sačuvanih kreditnih planova i bankarskih ponuda za firmu.")]
    public Task<string> KreditPlanovi(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("kredit_planovi", new { firmaId }, () => service.ListPlansAsync(firmaId, ct), ct);

    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.GetById))]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    [McpServerTool(Name = "kredit_plan_detalji", ReadOnly = true, Title = "Detalji kreditnog plana")]
    [Description("Detalji kreditnog plana uključujući naknade, vanredne uplate i faze kamatnih stopa.")]
    public Task<string> KreditPlanDetalji(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator plana (UUID).")] Guid planId,
        CancellationToken ct = default) =>
        runner.RunAsync("kredit_plan_detalji", new { firmaId, planId }, () => service.GetPlanAsync(firmaId, planId, ct), ct);

    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.Create))]
    [HasAnyPermission(KamatePermissions.LoansAssignedWrite, KamatePermissions.LoansAllWrite)]
    [McpServerTool(Name = "kredit_kreiraj_plan", ReadOnly = false, Title = "Kreiraj kreditni plan")]
    [Description("Čuva novi kreditni plan ili ponudu banke. Prije poziva pokaži korisniku glavnicu, rok, stopu i naknade i traži izričitu potvrdu.")]
    public Task<string> KreditKreirajPlan(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Naziv kreditnog plana / ponude.")] string naziv,
        [Description("Naziv banke.")] string banka,
        [Description("Iznos glavnice.")] decimal glavnica,
        [Description("Rok otplate u mjesecima.")] int rokMjeseci,
        [Description("Nominalna godišnja kamatna stopa (NKS %).")] decimal nksPct,
        [Description("Valuta (npr. BAM).")] string valuta = "BAM",
        [Description("Tip otplate: Annuity ili Linear.")] LoanRepaymentType tipOtplate = LoanRepaymentType.Annuity,
        [Description("Naknada za obradu (%).")] decimal obradaPct = 0m,
        [Description("Mjesečna naknada za vođenje računa.")] decimal mjesecnaNaknada = 0m,
        [Description("Jednokratni dodatni troškovi.")] decimal jednokratniTroskovi = 0m,
        [Description("EKS iz ponude banke (%).")] decimal? bankarskiEksPct = null,
        [Description("Odobren i aktivan kredit (uključuje se u projekcije novčanih tokova).")] bool aktivanKredit = false,
        CancellationToken ct = default) =>
        runner.RunAsync("kredit_kreiraj_plan", new { firmaId, naziv, banka, glavnica, rokMjeseci, nksPct }, () =>
            service.CreatePlanAsync(firmaId, new SaveLoanPlanRequest(
                naziv, null, banka, valuta, null, null, glavnica, rokMjeseci, nksPct, bankarskiEksPct,
                tipOtplate, obradaPct, 0m, LoanFeeHandling.DeductedUpfront, mjesecnaNaknada, jednokratniTroskovi,
                0m, 0m, 0m, 0, GracePeriodMode.InterestOnly, 0, aktivanKredit), ct), ct);

    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.Update))]
    [HasAnyPermission(KamatePermissions.LoansAssignedWrite, KamatePermissions.LoansAllWrite)]
    [McpServerTool(Name = "kredit_izmijeni_plan", ReadOnly = false, Title = "Izmijeni kreditni plan")]
    [Description("Ažurira parametre postojećeg kreditnog plana. Prije poziva pokaži korisniku staro i novo stanje i traži izričitu potvrdu.")]
    public Task<string> KreditIzmijeniPlan(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator plana (UUID).")] Guid planId,
        [Description("Naziv plana.")] string naziv,
        [Description("Naziv banke.")] string banka,
        [Description("Iznos glavnice.")] decimal glavnica,
        [Description("Rok u mjesecima.")] int rokMjeseci,
        [Description("Nominalna stopa (NKS %).")] decimal nksPct,
        [Description("Valuta.")] string valuta = "BAM",
        [Description("Tip otplate: Annuity ili Linear.")] LoanRepaymentType tipOtplate = LoanRepaymentType.Annuity,
        [Description("Naknada za obradu (%).")] decimal obradaPct = 0m,
        [Description("Mjesečna naknada.")] decimal mjesecnaNaknada = 0m,
        [Description("Jednokratni troškovi.")] decimal jednokratniTroskovi = 0m,
        [Description("Odobren i aktivan kredit.")] bool aktivanKredit = false,
        CancellationToken ct = default) =>
        runner.RunAsync("kredit_izmijeni_plan", new { firmaId, planId, naziv, glavnica }, () =>
            service.UpdatePlanAsync(firmaId, planId, new SaveLoanPlanRequest(
                naziv, null, banka, valuta, null, null, glavnica, rokMjeseci, nksPct, null,
                tipOtplate, obradaPct, 0m, LoanFeeHandling.DeductedUpfront, mjesecnaNaknada, jednokratniTroskovi,
                0m, 0m, 0m, 0, GracePeriodMode.InterestOnly, 0, aktivanKredit), ct), ct);

    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.Delete))]
    [HasAnyPermission(KamatePermissions.LoansAssignedWrite, KamatePermissions.LoansAllWrite)]
    [McpServerTool(Name = "kredit_obrisi_plan", ReadOnly = false, Destructive = true, Title = "Obriši kreditni plan")]
    [Description("Trajno briše kreditni plan. Prije poziva pokaži korisniku naziv plana i traži izričitu potvrdu.")]
    public Task<string> KreditObrisiPlan(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator plana (UUID).")] Guid planId,
        CancellationToken ct = default) =>
        runner.RunVoidAsync("kredit_obrisi_plan", new { firmaId, planId }, () => service.DeletePlanAsync(firmaId, planId, ct), ct);

    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.Calculate))]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    [McpServerTool(Name = "kredit_obracun", ReadOnly = true, Title = "Obračun otplatnog plana i EKS-a")]
    [Description("Računa kompletan otplatni plan, stvarni EKS (XIRR po FBA/ABRS), uštede vanrednih uplata i stres-test (+1/+2/+3 p.p.).")]
    public Task<string> KreditObracun(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Identifikator plana (UUID).")] Guid planId,
        CancellationToken ct = default) =>
        runner.RunAsync("kredit_obracun", new { firmaId, planId }, () => service.CalculatePlanAsync(firmaId, planId, ct), ct);

    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.Simulate))]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    [McpServerTool(Name = "kredit_simulacija", ReadOnly = false, Title = "Simulacija kredita i EKS-a")]
    [Description("Stateless simulacija kredita bez čuvanja u bazu (mjesečna rata, stvarni EKS, ukupna kamata i stres-test). Prije poziva potvrdi parametre sa korisnikom ako mijenjate scenarij.")]
    public Task<string> KreditSimulacija(
        [Description("Iznos kredita (glavnica).")] decimal glavnica,
        [Description("Rok u mjesecima.")] int rokMjeseci,
        [Description("Nominalna kamatna stopa (NKS %).")] decimal nksPct,
        [Description("Tip otplate: Annuity ili Linear.")] LoanRepaymentType tipOtplate = LoanRepaymentType.Annuity,
        [Description("Naknada za obradu (%).")] decimal obradaPct = 0m,
        [Description("Mjesečna naknada za vođenje računa.")] decimal mjesecnaNaknada = 0m,
        [Description("Jednokratni troškovi.")] decimal jednokratniTroskovi = 0m,
        [Description("Valuta.")] string valuta = "BAM",
        CancellationToken ct = default) =>
        runner.RunAsync("kredit_simulacija", new { glavnica, rokMjeseci, nksPct, obradaPct }, () =>
            Task.FromResult(service.Simulate(new SaveLoanPlanRequest(
                "Simulacija", null, "Banka", valuta, null, null, glavnica, rokMjeseci, nksPct, null,
                tipOtplate, obradaPct, 0m, LoanFeeHandling.DeductedUpfront, mjesecnaNaknada, jednokratniTroskovi))), ct);

    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.ReverseSolve))]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    [McpServerTool(Name = "kredit_obrnuti_izracun", ReadOnly = false, Title = "Obrnuti izračun NKS iz EKS-a ili rate")]
    [Description("Iz zadanog bankarskog EKS-a (FROM_EKS) ili mjesečne rate (FROM_INSTALLMENT) deterministički računa tačnu nominalnu kamatnu stopu (NKS). Prije poziva potvrdi ulazne parametre sa korisnikom.")]
    public Task<string> KreditObrnutiIzracun(
        [Description("Režim: FROM_EKS ili FROM_INSTALLMENT.")] string rezim,
        [Description("Ciljana vrijednost (EKS % ili iznos mjesečne rate).")] decimal ciljanaVrijednost,
        [Description("Iznos glavnice.")] decimal glavnica,
        [Description("Rok u mjesecima.")] int rokMjeseci,
        [Description("Naknada za obradu (%).")] decimal obradaPct = 0m,
        [Description("Mjesečna naknada.")] decimal mjesecnaNaknada = 0m,
        [Description("Jednokratni troškovi.")] decimal jednokratniTroskovi = 0m,
        [Description("Valuta.")] string valuta = "BAM",
        CancellationToken ct = default) =>
        runner.RunAsync("kredit_obrnuti_izracun", new { rezim, ciljanaVrijednost, glavnica, rokMjeseci }, () =>
            Task.FromResult(service.ReverseSolve(new LoanReverseSolveRequest(
                rezim, ciljanaVrijednost,
                new SaveLoanPlanRequest("Obrnuti izračun", null, "Banka", valuta, null, null, glavnica, rokMjeseci, 0m, null,
                    LoanRepaymentType.Annuity, obradaPct, 0m, LoanFeeHandling.DeductedUpfront, mjesecnaNaknada, jednokratniTroskovi)))), ct);

    [McpMirrors(typeof(LoanPlansController), nameof(LoanPlansController.Compare))]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    [McpServerTool(Name = "kredit_poredjenje_ponuda", ReadOnly = false, Title = "Poređenje bankarskih ponuda kredita")]
    [Description("Upoređuje sačuvane kreditne ponude firme po ukupnom trošku i stvarnom EKS-u uz automatsku preporuku najpovoljnije ponude. Prije poziva potvrdi listu ponuda za poređenje.")]
    public Task<string> KreditPoredjenjePonuda(
        [Description("Identifikator firme (UUID).")] Guid firmaId,
        [Description("Opciona lista UUID-ova planova (prazno = sve ponude firme).")] Guid[]? planIds = null,
        CancellationToken ct = default) =>
        runner.RunAsync("kredit_poredjenje_ponuda", new { firmaId, planIds }, () => service.ComparePlansAsync(firmaId, planIds ?? [], ct), ct);
}
