# 01 — Roadmap i plan realizacije (`BizTools OS`)

> **Status: PLAN REALIZACIJE — definiše redoslijed, strukturu projekta i faze isporuke.**
>
> **Veza sa ostalim dokumentima:**
> - **Šta** sistem i moduli rade definiše [00_Specifikacija_BizTools_OS.md](./00_Specifikacija_BizTools_OS.md).
> - **Kako** se piše kod, strukturiraju moduli, štiti baza i testira MCP paritet definiše [02_Pravila_Programiranja.md](./02_Pravila_Programiranja.md).
> - Ovaj dokument definiše **kojim redom** spajamo postojeće aplikacije (`FinIzv` i `RateLedger`) u jedinstveni **BizTools OS**, kako ih povezujemo i kako isporučujemo platformu na `https://biztools.ba`.

---

## 1. Ciljna struktura repozitorija i Solution-a

Svi moduli i platformska jezgra žive u **jednom repozitoriju** i **jednom Visual Studio Solution-u** (`BizTools.sln`), uz strogo odvojene projekte i PostgreSQL sheme po modulu:

```text
BizTools/
├── docs/
│   ├── 00_Specifikacija_BizTools_OS.md      # Izvor istine ("šta")
│   ├── 01_Roadmap.md                        # Ovaj dokument ("kojim redom")
│   ├── 02_Pravila_Programiranja.md          # Tehnički i UI/MCP standard ("kako")
│   └── modules/                             # Kratke specifikacije za buduće module (03_Plate.md, 04_Racuni.md...)
├── src/
│   ├── Core/
│   │   ├── BizTools.Core.Contracts/         # Jedina dozvoljena tačka komunikacije među modulima (interfejsi, DTO, eventi)
│   │   ├── BizTools.Core.Domain/            # Tenant, Partner, AppUser, Role, RegulatoryRate, Holiday, Audit, Mcp, Notification
│   │   ├── BizTools.Core.Application/       # Core servisi, EventBus, Search/Dashboard agregatori, ModuleRegistry, RBAC
│   │   └── BizTools.Core.Infrastructure/    # CoreDbContext (schema: core), RLS interceptor, Identity, Email/SMTP, Seeder
│   ├── Modules/
│   │   ├── BizTools.Modules.Bilans/         # Modul 1 — Analiza bilansa i BI/Controlling (migrirani FinIzv, schema: bilans)
│   │   └── BizTools.Modules.Kamate/         # Modul 2 — Kamatni list i Planer kredita (migrirani RateLedger, schema: kamate)
│   ├── BizTools.Api/                        # Tanki Host: Program.cs, Core kontroleri, Unified /mcp, wwwroot (React SPA)
│   └── BizTools.Web/                        # Jedan React 19 + TypeScript + Vite + Tailwind 4 App Shell (skill-neapp)
│       └── src/
│           ├── core/                        # Layout, TenantSwitcher, Auth, ui.tsx, DateInput, Dashboard, Search, Admin, MCP
│           ├── public/                      # Javna naslovnica biztools.ba i shell za javne kalkulatore
│           └── modules/
│               ├── index.ts                 # Registar modula (1 linija po modulu)
│               ├── bilans/                  # Ekrani, API klijent, manifest.ts i widgeti Modula 1
│               └── kamate/                  # Ekrani (javni + workspace), API klijent, manifest.ts i widgeti Modula 2
├── tests/
│   ├── BizTools.ArchitectureTests/          # Zabrana cross-module referenci + globalni MCP Parity Test
│   ├── BizTools.Core.Tests/                 # RLS izolacija, RBAC, Partners, Module Entitlements, Unified MCP
│   ├── BizTools.Modules.Bilans.Tests/       # Preneseni FinIzv unit + integracioni testovi + IOpenItemsProvider
│   └── BizTools.Modules.Kamate.Tests/       # Preneseni RateLedger unit + integracioni testovi + uvoz iz IOpenItemsProvider
├── Dockerfile                               # Multi-stage non-root (.NET 8 + Node 22 build)
├── docker-compose.yml                       # Lokalni razvoj (PostgreSQL 16)
├── docker-compose.prod.yml                  # Contabo produkcija (web_proxy + biztools_internal, bez host portova)
├── .github/workflows/
│   ├── ci.yml                               # Build + svi testovi (uključujući Architecture & MCP Parity)
│   └── deploy.yml                           # Automatski SSH deploy na Contabo VPS pri push-u na main
└── BizTools.sln
```

> **Napomena o postojećim folderima `bilans/` i `hub/`:** Tokom migracije (Faze 1–4) postojeći kod u `bilans/` i klonirani `RateLedger` služe kao referentni izvori iz kojih se prenosi provjerena poslovna logika i testovi. Nakon uspješnog deploya novog `BizTools OS` sistema u Fazi 5, stari `hub/` i samostalni `bilans/` se arhiviraju ili uklanjaju.

---

## 2. Faze realizacije

### Faza 0 — Postavka temelja repozitorija i CI cjevovoda
**Cilj:** Čist, prazan, ali potpuno kompajlabilan i testabilan kostur `BizTools.sln` spreman za modularni razvoj.

1. Kreiranje `BizTools.sln` sa svim projektima (`Core.*`, `BizTools.Api`, `BizTools.Web`, `BizTools.ArchitectureTests`, `BizTools.Core.Tests`).
2. Podešavanje lokalnog `docker-compose.yml` sa `PostgreSQL 16`, `.env.example`, `.gitignore`, `.dockerignore` i automatskog MSBuild frontend builda (kao u `FinIzv`).
3. Postavka prvog `BizTools.ArchitectureTests` projekta (pravilo: nijedan projekat u `Modules/*` ne smije referencirati drugi projekat iz `Modules/*`; svaki kontroler mora proći MCP paritet).
4. Postavka `.github/workflows/ci.yml` i prvi inicijalni commit + push na GitHub.

**Definition of Done (Faza 0):** `dotnet build`, `dotnet test` i `npm run build` prolaze lokalno i na GitHub Actions CI-ju bez grešaka.

---

### Faza 1 — `BizTools.Core` (Platformska jezgra i App Shell)
**Cilj:** Funkcionalna, prazna platforma (`biztools.ba`) u koju se moduli mogu priključivati bez pisanja infrastrukture.

1. **`BizTools.Core.Contracts`:**
   - Definicija manifesta i registracije modula: `IBizToolsModule`, `ModuleDescriptor`, `RequiresModuleAttribute`.
   - Definicija komunikacionih i šifarničkih ugovora: `IDomainEvent`, `IEventBus` (in-process sa podrškom za asinhronu obradu), `IPartnerService`, `IPartnerResolver`, `IChartOfAccountsService`, `IOpenItemsProvider`, `ILoanScheduleProvider`, `IBudgetProjectionConsumer`, `ISearchProvider`, `IDashboardWidgetProvider`.
2. **`BizTools.Core.Domain` i `BizTools.Core.Infrastructure` (PostgreSQL shema `core`):**
   - **Globalni registri (bez `TenantId`):** `ChartOfAccountsTemplate` (zakonski sintetički kontni okviri za FBiH, RS i Brčko distrikt), `RegulatoryRate` (zakonske stope zatezne kamate FBiH/RS/BD sa istorijom + proširivost za stope doprinosa/poreza) i `PublicHoliday` (neradni dani BiH za `DateInput`).
   - **Registri firme (obavezan `TenantId` + RLS):**
     - Objedinjeni `Tenant` (spoj svih polja iz `FinIzv` i `RateLedger`) + `UserTenantAccess` (sa `AccessLevel` i `AllowedFiscalYear`).
     - Centralni **`Partner`** (`TenantId`, `Code`, `Name`, `TaxIdJib` jedinstven po firmi, `VatNumber`, multi-role zastavice `IsCustomer`/`IsSupplier`/`IsBank`/`IsInstitution`, `Address`, `City`, `Country`, `Email`, `Phone`, `DefaultPaymentTermsDays`, `ExternalErpCode`, `IsActive`) + **`PartnerBankAccount`** (IBAN / žiro računi).
     - Centralni **Analitički kontni plan firme (`CompanyAccount`)** — automatski nasljeđuje zakonski okvir jurisdikcije firme pri kreiranju, podržava ručni unos i auto-registraciju novih analitičkih konta pri uvozu iz ERP-a.
     - `TenantModuleEntitlement` (koji su moduli aktivni za koju firmu).
   - ASP.NET Core Identity (`AppUser`, `AppRole`, dinamičke permisije + pojedinačne dodjele/oduzimanja), `AuditLog`, `McpToken`, `McpCallLog`, `Notification` i SMTP `EmailSenderService`.
   - Centralni `PostgresRlsConnectionInterceptor` i automatsko pokretanje migracija i seed-a pri startu aplikacije.
3. **`BizTools.Api` Host:**
   - Core kontroleri: `HealthController`, `AuthController`, `TenantsController`, `PartnersController`, `AccountsController` (kontni plan), `RegulatoryController`, `AdminController`, `AuditController`, `DashboardController`, `SearchController`, `McpController`.
   - Jedinstveni Stateless Streamable HTTP `/mcp` server sa `McpToolRunner`, `McpOutput`, `McpTokenAuthenticationHandler` i core MCP alatima (`ko_sam_ja`, firme, partneri, kontni plan, administracija, audit).
   - Middleware sloj: `CorrelationIdMiddleware`, `DomainExceptionMiddleware` (RFC 7807), `MustChangePasswordMiddleware`, `TenantModuleGuardMiddleware` (odbija pristup ako modul nije uključen za firmu).
4. **`BizTools.Web` App Shell (`skill-neapp`):**
   - Javna naslovnica `biztools.ba/` (dinamički generisane kartice iz registrovanih modula: aktivni javni alati + prijava u radni prostor).
   - Core UI biblioteka (`ui.tsx`, `DateInput.tsx` povezan sa BiH praznicima, `PartnerPicker.tsx` sa ugrađenim `QuickPartnerModal` i prepoznavanjem postojećeg JIB-a, `AccountPicker.tsx`, `theme.tsx`, `format.ts`, `api.ts`).
   - Workspace ljuska (`Layout.tsx`) sa `TenantSwitcher`-om, dinamičkim menijem filtriranim po permisijama i aktivnim modulima firme, globalnom pretragom i Dashboard-om koji iscrtava registrovane widgete.
   - Core ekrani: Prijava, Promjena/Reset lozinke, Firme, **Partneri (`/partneri` + detalji `/partneri/:id` sa slotom za modulske sekcije/tabove)**, **Kontni plan (`/kontni-plan`)**, Korisnici i uloge, Aktivacija modula, Audit log, Pristup iz chata (`/mcp`), Log MCP poziva, Pomoć i `/dizajn`.

**Definition of Done (Faza 1):** Korisnik se prijavljuje, kreira firmu i partnere, uključuje/isključuje module po firmi, pretraga i Dashboard rade, `/mcp` prolazi integracione i parity testove, RLS test potvrđuje strogu izolaciju između dvije firme.

---

### Faza 2 — Migracija Modula 2: Kamatni list i Planer kredita (`BizTools.Modules.Kamate`)
**Cilj:** Prvi kompletan poslovni modul na novoj platformi — idealan za validaciju hibridnog pristupa (javni kalkulatori + Workspace) i konzumacije `Core` šifarnika.

1. **Backend (`BizTools.Modules.Kamate`, shema `kamate`):**
   - Prenos provjerenih determinističkih engine-a iz `RateLedger`: `InterestStatementEngine` i `LoanPlannerEngine` (bez mijenjanja provjerene finansijske matematike).
   - Prenos entiteta (`InterestCase`, `InterestInvoice`, `InterestPayment`, `InterestExpense`, `LoanPlan`, `LoanExtraPayment`, `LoanRatePhase`) u vlastiti `KamateDbContext` (shema `kamate`, RLS na svim tabelama).
   - Nadogradnja modela za platformsku integraciju:
     - `InterestCase` dobija opcioni `PartnerId` (veza na `core.partners` uz zadržavanje snimka naziva/JIB-a na predmetu).
     - `InterestInvoice` i `InterestPayment` dobijaju `SourceModule` i `SourceDocumentId` (idempotentnost pri povlačenju iz drugih modula).
     - Zakonske stope se čitaju iz centralnog `core.regulatory_rates`.
   - **Javni stateless endpointi (`/api/v1/public/kamate/*`):** brzi obračun zatezne kamate, simulacija kredita/EKS-a i obrnuti izračun iz EKS-a/rate (sa rate-limitingom, bez pristupa tenant podacima).
   - Workspace kontroleri (`InterestCasesController`, `LoanPlansController`), PDF/Excel izvozi (`QuestPDF`, `ClosedXML`), Excel/CSV uvoz i šablon.
   - Registracija `KamateModule : IBizToolsModule`: permisije, MCP alati (`kamate_*`, `kredit_*`), Dashboard widget (aktivni predmeti i krediti), `ISearchProvider` i `ILoanScheduleProvider`.
   - Priprema servisa za konzumaciju `IEnumerable<IOpenItemsProvider>` (u ovoj fazi kolekcija može biti prazna — verifikacija *graceful degradation*).
2. **Frontend (`BizTools.Web/src/modules/kamate/`):**
   - Javni ekrani bez prijave: `/kamate/kalkulator` i `/kamate/kredit-kalkulator`.
   - Workspace ekrani: `/kamate/predmeti`, `/kamate/krediti`, `/kamate/poredjenje`, `/kamate/stope` (povezano na centralni `Partners` odabir + brzo dodavanje partnera u letu).
   - `manifest.ts` registracija u `modules/index.ts`.

**Definition of Done (Faza 2):** Svi preneseni `RateLedger` unit i integracioni testovi prolaze; javni kalkulatori rade bez prijave; Workspace predmeti koriste centralne firme, partnere i zakonske stope; MCP paritet i RLS testovi su 100% zeleni.

---

### Faza 3 — Migracija Modula 1: Analiza bilansa i BI/Controlling (`BizTools.Modules.Bilans`)
**Cilj:** Prenos kompletnog `FinIzv` sistema (Faze 1–5) kao ravnopravnog modula unutar `BizTools OS`.

1. **Backend (`BizTools.Modules.Bilans`, shema `bilans`):**
   - Prenos svih `FinIzv` entiteta (fiskalni periodi, politike, bruto bilansi, analitičke kartice, ERP šabloni, AOP mapiranja, snimci izvještaja, sačuvane analize, budžeti, dimenzije, alokacije, anomalije, forecast/what-if scenariji) u `BilansDbContext` (shema `bilans`, RLS na svim tabelama).
   - Prenos determinističkih engine-a, parsera (`TrialBalance`, `Ledger`, `Budget`, `DocumentText`), izvoza (`Statement`, `Phase2`, `BoardPack`) i `ConfigurableAiClient` servisa.
   - Povezivanje sa centralnim šifarnicima jezgre:
     - `LedgerEntry` se povezuje sa `core.partners` (automatsko/opciono uparivanje pri uvozu kartica preko `IPartnerResolver`: `JIB` → `ExternalErpCode` → naziv).
     - Pri uvozu bruto bilansa i kartica nova analitička konta se automatski registruju u `core.company_accounts` preko `IChartOfAccountsService` (dok AOP mapiranja i Management P&L grupe ostaju u `bilans` shemi).
   - Registracija `BilansModule : IBizToolsModule`: permisije, svi postojeći MCP alati + promptovi/resursi na jedinstveni `/mcp`, Dashboard widgeti (Executive KPI semafor + otvorene anomalije) i `ISearchProvider`.
2. **Frontend (`BizTools.Web/src/modules/bilans/`):**
   - Prenos svih `FinIzv` stranica pod rute `/bilans/*` koristeći centralni `Layout`, `TenantSwitcher`, `ui.tsx` i `DateInput`.
   - `manifest.ts` registracija u `modules/index.ts`.

**Definition of Done (Faza 3):** Svi preneseni `FinIzv` unit, integracioni (Faze 1–5) i MCP paritet testovi prolaze bez ikakve funkcionalne regresije.

---

### Faza 4 — Prva međumodulska integracija (`Bilans ↔ Kamate`) i Podsjetnici
**Cilj:** Dokazati punu snagu platformskog dizajna — saradnju modula bez direktnih zavisnosti.

1. **`Bilans` implementira `IOpenItemsProvider`:**
   - Na osnovu uvezenih analitičkih kartica konta kupaca/dobavljača (`LedgerEntry`), modul izlaže standardizovane račune (zaduženja sa datumom dospijeća) i uplate (razduženja) za odabranog partnera i period.
2. **`Kamate` aktivira uvoz iz povezanih modula:**
   - Na ekranu predmeta kamatnog lista pojavljuje se akcija **„Preuzmi račune i uplate iz modula…“** (lista svih aktivnih `IOpenItemsProvider` izvora za tu firmu).
   - Korisnik bira izvor (*Analiza bilansa — kartice konta*), partnera i period, pregleda pronađene stavke (sa jasnom oznakom već ranije uvezenih stavki preko `SourceModule` + `SourceDocumentId`) i jednim klikom uvozi nove račune/uplate bez dupliranja.
3. **`Bilans` opciono čita `ILoanScheduleProvider`:**
   - Na ekranu za projekciju novčanih tokova / budžetiranje u `Bilans`-u korisnik može povući mjesečne obaveze rata i troškova kamata iz aktivnih kreditnih planova firme (ako je modul `Kamate` aktivan).
4. **Podsjetnici i E-mail obavještenja:**
   - Aktivacija in-app i e-mail obavještenja preko Event Bus-a (npr. detektovana kritična anomalija u Bilansu, podsjetnik na zaključavanje perioda, obavijest o novom obračunu).
5. **Cross-module integracioni i MCP testovi:**
   - Testiranje cijelog toka: uvoz kartice u `Bilans` → povlačenje otvorenih stavki u `Kamate` → obračun kamatnog lista → provjera idempotentnosti (ponovno povlačenje ne pravi duplikate) → isti tok kroz jedinstveni `/mcp` endpoint.

**Definition of Done (Faza 4):** Moduli razmjenjuju podatke bez ijedne međusobne projektne reference (`BizTools.ArchitectureTests` zelen), a kada se jedan od modula isključi za firmu, drugi nastavlja raditi bez greške.

---

### Faza 5 — Produkcijski deployment na Contabo VPS (`https://biztools.ba`)
**Cilj:** Čist produkcijski prelazak na `https://biztools.ba` uz očuvanje postojećih nepovezanih servisa na serveru (`sinteza-*`).

1. Priprema produkcijskog non-root `Dockerfile`, `docker-compose.prod.yml` (servisi `biztools-platform` + `biztools-postgres` na internoj mreži `biztools_internal`, samo `biztools-platform` na eksternoj mreži `web_proxy`, bez host portova) i `.github/workflows/deploy.yml`.
2. Postavka `/opt/biztools/platform` na Contabo VPS-u (`5.189.167.144`), kreiranje produkcijskog `.env` fajla i pokretanje stacka (`Up (healthy)`).
3. Zero-downtime ažuriranje `/opt/proxy/Caddyfile` (backup → usmjeravanje `biztools.ba` i `www.biztools.ba` na `biztools-platform:8080` → `caddy validate` → `caddy reload`). Gašenje starog statičkog `biztools-hub` i starog samostalnog `biztools-bilans` kontejnera tek nakon potvrde da nova platforma radi.
4. **Obavezna live verifikacija:**
   - `https://biztools.ba/` i `https://biztools.ba/health` → `200 OK`
   - `https://biztools.ba/kamate/kalkulator` (javno bez prijave) → `200 OK`
   - Prijava u Workspace → `/bilans` i `/kamate` → funkcionalna provjera + `/mcp` provjera
   - `https://sinteza.news/` i `https://api.sinteza.news/api/news/categories` → `200 OK` (potvrda da postojeći servisi nisu taknuti).

---

### Faza 6+ — Širenje ekosistema (Budući moduli)
Svaki naredni modul dodaje se po istom 5-koračnom šablonu bez izmjena na serveru, DNS-u ili Caddy-ju:
1. **Modul 3 — Kalkulator i obračun plata (`BizTools.Modules.Plate`, `/plate`):** Javni bruto/neto kalkulator FBiH/RS/BD + Workspace obračuni; koristi `core.regulatory_rates` i šalje projekciju troškova plata u `Bilans` (`IBudgetProjectionConsumer`).
2. **Modul 4 — Računi i uplate (`BizTools.Modules.Racuni`, `/racuni`):** Evidencija izlaznih/ulaznih faktura i uplata nad `core.partners`; implementira `IOpenItemsProvider` i automatski hrani **Kamatni list** bez ijedne izmjene na `BizTools.Modules.Kamate`.
3. **Naredni mali alati:** PDV kalkulator, putni nalozi, blagajna, evidencija ugovora/rokova.
