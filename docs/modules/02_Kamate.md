# Modul 2 — Kamatni list i Planer kredita (`BizTools.Modules.Kamate`)

## 1. Pregled i granice modula
- **Ključ modula (`ModuleKey`):** `kamate`
- **Javna dostupnost (`IsPublicAvailable`):** `true` (besplatni stateless kalkulatori bez prijave)
- **Podrazumijevano uključen (`DefaultEnabledForNewTenants`):** `true`
- **Reference:** isključivo `BizTools.Core.Contracts` (verifikovano putem `BizTools.ArchitectureTests`)
- **Centralni šifarnici:**
  - Zakonske stope zatezne kamate (FBiH, RS, BD) čitaju se isključivo iz `core.regulatory_rates` preko `IRegulatoryRateService` (nema hardkodiranih stopa).
  - Partneri (dužnici i banke) povezuju se na centralni šifarnik `core.partners` putem `PartnerId` / `BankPartnerId` uz snapshot naziv/JIB radi pravne postojanosti dokumenta.

## 2. Baza podataka i sigurnost (PostgreSQL shema `kamate`)
- **DbContext:** `KamateDbContext`, tabela historije migracija `kamate."__EFMigrationsHistory"`.
- **Tabele (sve pod `ENABLE` + `FORCE ROW LEVEL SECURITY` sa `kamate.*_rls_isolation` politikom):**
  - `kamate.interest_cases`
  - `kamate.interest_invoices` (parcijalni jedinstveni indeks na `(TenantId, InterestCaseId, SourceModule, SourceDocumentId)` za idempotentan uvoz)
  - `kamate.interest_payments` (parcijalni jedinstveni indeks na `(TenantId, InterestCaseId, SourceModule, SourceDocumentId)`)
  - `kamate.interest_expenses`
  - `kamate.loan_plans`
  - `kamate.loan_extra_payments`
  - `kamate.loan_rate_phases`
- **Rola aplikacije:** `biztools_app` (non-superuser) ima minimalne privilegije nad `kamate` shemom.

## 3. Permisije (`KamatePermissions`)
- Kamatni list: `kamate.assigned.read`, `kamate.assigned.write`, `kamate.assigned.export`, `kamate.all.read`, `kamate.all.write`
- Planer kredita: `krediti.assigned.read`, `krediti.assigned.write`, `krediti.assigned.export`, `krediti.all.read`, `krediti.all.write`

## 4. API rute
### Javne rute (bez prijave, rate-limit politika `"public-calc"`, 60 req/min po IP, `[NoMcp]`):
- `POST /api/v1/public/kamate/calculate` — brzi deterministički obračun zatezne/ugovorne kamate (FBiH/RS/BD)
- `POST /api/v1/public/kamate/loans/simulate` — brza simulacija kredita, stvarnog EKS-a (XIRR po FBA/ABRS) i stres-testa
- `POST /api/v1/public/kamate/loans/reverse-solve` — obrnuti izračun NKS iz bankarskog EKS-a ili mjesečne rate

### Workspace rute (JWT + `TenantScope` + `[RequiresModule("kamate")]`):
- `GET/POST /api/v1/tenants/{tenantId}/kamate/cases`
- `GET/PUT/DELETE /api/v1/tenants/{tenantId}/kamate/cases/{id}`
- `POST/DELETE .../cases/{id}/invoices`, `payments`, `expenses`, `POST .../cases/{id}/import` (Excel/CSV)
- `GET .../cases/{id}/calculate`, `.../export/pdf`, `.../export/xlsx`
- `GET .../cases/open-items-providers`, `GET .../cases/{id}/open-items/preview`, `POST .../cases/{id}/open-items/import`
- `GET/POST /api/v1/tenants/{tenantId}/kamate/loans`
- `GET/PUT/DELETE /api/v1/tenants/{tenantId}/kamate/loans/{id}`
- `GET .../loans/{id}/calculate`, `.../export/pdf`, `.../export/xlsx`
- `POST .../loans/simulate`, `.../loans/reverse-solve`, `.../loans/compare`

## 5. MCP alati (100% paritet sa Workspace API)
Svi alati su zaštićeni sa `[RequiresModule("kamate")]`, istim permisijama kao API i registrovani na `/mcp`:
- **Kamatni list (`McpKamateTools`):** `kamate_predmeti`, `kamate_predmet_detalji`, `kamate_kreiraj_predmet`, `kamate_izmijeni_predmet`, `kamate_obrisi_predmet`, `kamate_dodaj_racun`, `kamate_obrisi_racun`, `kamate_dodaj_uplatu`, `kamate_obrisi_uplatu`, `kamate_dodaj_trosak`, `kamate_obrisi_trosak`, `kamate_obracun`, `kamate_izvori_otvorenih_stavki`, `kamate_pregled_otvorenih_stavki`, `kamate_uvezi_otvorene_stavke`.
- **Planer kredita (`McpKreditTools`):** `kredit_planovi`, `kredit_plan_detalji`, `kredit_kreiraj_plan`, `kredit_izmijeni_plan`, `kredit_obrisi_plan`, `kredit_obracun`, `kredit_simulacija`, `kredit_obrnuti_izracun`, `kredit_poredjenje_ponuda`.

## 6. Cross-modul integracije i događaji (preko `BizTools.Core.Contracts`)
- **Konzumira `IEnumerable<IOpenItemsProvider>`:** na ekranu predmeta (`/kamate/predmeti`) prikazuje akciju *„Preuzmi račune i uplate iz modula…“* sa izborom izvora (npr. *Analiza bilansa — kartice konta*), partnera i perioda, pregledom sa oznakom `Već uvezeno` i idempotentnim uvozom putem `(SourceModule, SourceDocumentId)` (graceful degradation kada nijedan provajder nije uključen za firmu).
- **Izlaže `ILoanScheduleProvider`:** dostavlja otplatne planove aktivnih kredita (`IsApprovedActive = true`) modulu *Analiza bilansa* (za budžetiranje i projekciju novčanih tokova) i budućim modulima.
- **Događaji (`IEventBus`) i obavještenja (`KamateNotificationHandlers`):** `InterestCaseCalculatedEvent` (in-app + e-mail obavještenje o novom obračunu kamatnog lista), `LoanPlanSavedEvent` (in-app obavještenje o sačuvanom kreditnom planu).
- **Izlaže `IDashboardWidgetProvider` i `ISearchProvider`:** KPI kartice na početnom ekranu i globalna pretraga predmeta i kreditnih planova.

## 7. Frontend rute (`src/BizTools.Web/src/modules/kamate/`)
- Javne: `/kamate/kalkulator`, `/kamate/kredit-kalkulator`
- Workspace: `/kamate/predmeti`, `/kamate/krediti`, `/kamate/poredjenje`, `/kamate/stope`
