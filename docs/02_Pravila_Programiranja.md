# 02 — Pravila programiranja i arhitekturni standard (`BizTools OS`)

> **Status: OBAVEZUJUĆI TEHNIČKI STANDARD za sve programere i AI agente.**
>
> **Kako se koristi u ovom projektu:**
> - Prije početka rada na bilo kojem dijelu jezgre ili novog modula, programer ili AI agent **mora** pročitati [00_Specifikacija_BizTools_OS.md](./00_Specifikacija_BizTools_OS.md) i ovaj dokument.
> - Ovaj dokument kodifikuje arhitekturne granice, pravila baze podataka (PostgreSQL + RLS), sigurnost, determinističku matematiku, UI standard (`skill-neapp`) i MCP paritet.
> - Sva ključna pravila (zabrana zavisnosti među modulima, MCP paritet, RLS izolacija) **automatski su zaštićena CI testovima** — kod koji ih krši ne prolazi build.

---

## 1. Pravila modularne arhitekture (Modularni monolit)

### 1.1. Strogi graf zavisnosti
Platforma se sastoji od jezgre (`Core`), nezavisnih modula (`Modules/*`) i tankog ulaznog procesa (`BizTools.Api` + `BizTools.Web`).

```text
                ┌──────────────────────────┐
                │      BizTools.Api        │  (Tanki Host: spaja Core + Module)
                └──────┬───────────┬───────┘
                       │           │
         ┌─────────────▼───┐   ┌───▼─────────────────┐
         │  BizTools.Core  │   │ BizTools.Modules.X  │  (Bilans, Kamate, Plate...)
         └────────┬────────┘   └──────────┬──────────┘
                  │                       │
                  └───────────┬───────────┘
                              ▼
                 ┌─────────────────────────┐
                 │ BizTools.Core.Contracts │  (Jedina tačka dodira između modula)
                 └─────────────────────────┘
```

- **Dozvoljeno:** Modul `X` referencira isključivo `BizTools.Core.Contracts` (i zajedničke infrastrukturne/export pomoćne pakete jezgre koji ne izlažu interne entitete drugih modula).
- **STROGO ZABRANJENO:** Modul `X` **nikada** ne smije referencirati projekat Modula `Y` (npr. `Kamate` ne smije referencirati `Bilans` niti `Racuni`), niti smije direktno čitati ili pisati po PostgreSQL shemi drugog modula.
- **Zaštita u CI-ju:** `BizTools.ArchitectureTests` refleksijom provjerava sve `BizTools.Modules.*` sklopove i obara build čim se pojavi direktna referenca među modulima.

### 1.2. Komunikacija među modulima i *Graceful Degradation*
Moduli sarađuju isključivo na dva načina definisana u `BizTools.Core.Contracts`:
1. **Sinhroni ugovori (Provider/Consumer interfejsi):** npr. `IOpenItemsProvider`, `ILoanScheduleProvider`, `IBudgetProjectionConsumer`.
   - Konzument uvijek injektuje `IEnumerable<TProvider>` (nikada jedan konkretan servis), filtrira samo provajdere čiji je modul uključen za aktivnu firmu (`TenantId`) i **mora raditi potpuno stabilno kada je lista prazna**.
2. **Asinhroni domenski događaji (Event Bus):** Modul objavljuje `IDomainEvent` (npr. `LedgerImportedEvent`, `PaymentRecordedEvent`, `AnomalyDetectedEvent`), a drugi moduli ili Core servisi (npr. Podsjetnici/E-mail) reaguju bez da pošiljalac zna ko sluša.

### 1.3. Anatomija jednog modula (`IBizToolsModule`)
Svaki modul (backend + frontend) ima standardizovanu strukturu i registruje se na jednom mjestu:

- **Backend (`src/Modules/BizTools.Modules.<Naziv>/`):**
  - `Domain/` — entiteti, enumi, domenska pravila i konstante permisija modula.
  - `Application/` — deterministički engine-i, aplikacioni servisi, DTO-ovi, implementacije `Core.Contracts` interfejsa.
  - `Infrastructure/` — `<Naziv>DbContext` (vlastita PostgreSQL shema), EF konfiguracije, migracije, parseri, PDF/XLSX exporteri.
  - `Api/` — tanki kontroleri (rute `/api/v1/tenants/{tenantId:guid}/<modul>/*`, a javni kalkulatori pod `/api/v1/public/<modul>/*`).
  - `Mcp/` — klase MCP alata sa `[McpMirrors]` i istim permisijama kao kontroleri.
  - `<Naziv>Module.cs` — implementira `IBizToolsModule`:
    - `ModuleKey` (npr. `"bilans"`, `"kamate"`, `"plate"`), `DisplayName`, `Description`, `IsPublicAvailable`, `DefaultEnabledForNewTenants`.
    - `Permissions` (lista permisija koje modul unosi u centralni registar).
    - `RegisterServices(IServiceCollection, IConfiguration)` — registruje `DbContext`, servise, engine-e, provajdere (`IOpenItemsProvider`, `ISearchProvider`, `IDashboardWidgetProvider`), event handlere i MCP alate.
    - `MigrateAndSeedAsync(IServiceProvider, CancellationToken)` — izvršava EF migracije sheme modula i idempotentno postavlja RLS politike i eventualne početne šifarnike.
- **Registracija u Host-u:**
  - `BizTools.Api/Program.cs` — jedna linija: `builder.Services.AddBizToolsModule<PlateModule>(builder.Configuration);`
  - `BizTools.Web/src/modules/index.ts` — jedna linija: dodavanje `plateModule` (`ModuleManifest`: `key`, `routes`, `publicRoutes`, `menuItems`, `dashboardWidgets`, `publicCard`, te opcioni `partnerExtensionTabs` / `accountExtensionTabs` za modulske sekcije na centralnim ekranima šifarnika).

---

## 2. Baza podataka, sheme i PostgreSQL RLS

1. **Jedna baza, odvojena shema po modulu:**
   - Jezgra koristi shemu `core`.
   - Svaki modul koristi isključivo svoju shemu (`bilans`, `kamate`, `plate`, `racuni`...).
   - Svaki modul ima svoj `DbContext` sa vlastitom tabelom migracija unutar svoje sheme:
     ```csharp
     options.UseNpgsql(connectionString, npgsql =>
         npgsql.MigrationsHistoryTable("__EFMigrationsHistory", schema: "kamate"));
     ```
2. **Podjela registara u `core` shemi i zabrana dupliranja:**
   - **Globalni / Sistemski registri (bez `TenantId`):** zakonski kontni okviri BiH (`core.chart_of_accounts_templates`), regulatorne stope (`core.regulatory_rates`), praznici (`core.public_holidays`), zakonske AOP šeme (`core.report_schemas`) i budući globalni šifarnici po odluci vlasnika.
   - **Registri firme (obavezan `TenantId` + RLS):** firme (`core.tenants`), poslovni partneri (`core.partners` sa multi-role zastavicama `IsCustomer`/`IsSupplier`/`IsBank`/`IsInstitution` i jedinstvenim `JIB`-om po firmi + `core.partner_bank_accounts`), analitički kontni plan firme (`core.company_accounts`), korisnici/uloge, `core.audit_logs` i `core.mcp_tokens`.
   - **Modulske tabele proširenja (Extension Pattern):** Nijedan modul ne kopira tabelu ni UI formu partnera ili kontnog plana. Ako modul treba specifična polja (npr. rabat % kupca u *Fakturisanju* ili konto blagajne u *Kasi*), čuva ih u 1:1 tabeli u svojoj shemi (npr. `racuni.customer_profiles` sa `PartnerId`) i registruje samo malu UI sekciju (`partnerExtensionTabs`) koja se prikazuje unutar centralnog ekrana `/partneri/:id`.
   - **Istorijski snimak (*Snapshot*):** Dokumenti koji nose pravnu/računovodstvenu snagu (kamatni list, faktura, blagajnički nalog) čuvaju `PartnerId` (za povezanost među modulima) **i** tekstualni snimak naziva/JIB-a/adrese u trenutku nastanka dokumenta.
3. **Obavezan Row-Level Security (RLS):**
   - Svaka tabela koja pripada firmi **mora** imati `tenant_id uuid NOT NULL` i aktivnu PostgreSQL RLS politiku:
     - `ENABLE ROW LEVEL SECURITY` + `FORCE ROW LEVEL SECURITY`.
     - Politika čita `app.current_tenant_id` (koju na konekciji postavlja centralni `PostgresRlsConnectionInterceptor`) i dozvoljava pristup samo redovima aktivne firme (ili sistemski bypass isključivo tokom kontrolisanog seed-a/migracije).
   - Svaki novi modul **mora** imati integracioni test koji dokazuje da korisnik Firme A dobija `404` / prazan rezultat za podatke Firme B.
4. **Idempotentnost međumodulskog uvoza:**
   - Svaka stavka uvezena iz drugog modula (npr. račun/uplata u Kamatnom listu povučena iz `IOpenItemsProvider`) mora čuvati par `(SourceModule, SourceDocumentId)` sa jedinstvenim parcijalnim indeksom po predmetu/firmi kako ponovno povlačenje nikada ne bi kreiralo duplikate.
5. **Promocija lokalnog registra u `BizTools.Core` (*Pravilo dvojke*):**
   - Registar koji treba samo jednom modulu (npr. *Načini plaćanja* u *Kasi*) prvo živi u shemi tog modula. Svaki takav lokalni šifarnik **obavezno koristi `Guid Id` (nikad `int` auto-increment)** i standardna polja (`TenantId`, `Code`, `Name`, `IsActive`), a dokumenti ga referenciraju isključivo po `Guid Id`-u.
   - Čim isti registar zatreba **drugom modulu**, radi se promocija u `core` shemu: (1) kreira se tabela, servis, ekran i `<*Picker />` u `Core`-u; (2) jedna transakcijska SQL migracija prekopira postojeće redove u `core` **zadržavajući identične `Guid` ID-eve** (svi stari dokumenti ostaju validni bez izmjene); (3) stari modul prelazi na Core servis/picker (zadržavajući eventualna modul-specifična polja u svojoj 1:1 tabeli proširenja); (4) novi modul koristi Core od prvog dana; (5) stara tabela u modulu se briše.

---

## 3. Sigurnost, Dinamički RBAC i Hibridni pristup

1. **Konvencija permisija:**
   - Jedinstveni oblik `oblast.opseg.radnja` (sa jasnim prefiksom modula za nove module, npr. `plate.assigned.read`, `plate.assigned.write`, `plate.assigned.export`).
   - Sve permisije svih registrovanih modula agregira centralni `PermissionRegistry` (validacija postojanja i jedinstvenosti pri startu — duplikat naziva permisije ruši start aplikacije).
   - **Kod nikada ne provjerava naziv uloge**, već isključivo permisiju (`[HasPermission(P.X)]` / `[HasAnyPermission(P.X, P.Y)]`).
2. **Dvostruka brana na API-ju za Workspace module:**
   - Svaki kontroler modula nosi atribut `[RequiresModule("<moduleKey>")]` (odbija zahtjev sa `403` ako modul nije uključen za traženi `tenantId`) **i** eksplicitni atribut permisije.
   - Opseg podataka (kojim firmama i kojoj fiskalnoj godini korisnik ima pristup) uvijek provjerava servis i RLS na serveru. Frontend koristi permisije isključivo da sakrije dugmad i stavke menija.
   - Pristup tuđem zapisu bez prava vraća isti odgovor kao nepostojeći zapis (`404`), bez otkrivanja postojanja zapisa.
3. **Strogi režim za javne kalkulatore (`[AllowAnonymous]`):**
   - Rute javnih kalkulatora stoje isključivo pod `/api/v1/public/<modul>/*`.
   - Javni endpointi su **strogo stateless**: nikada ne čitaju niti upisuju tenant podatke u bazu (smiju čitati samo javne referentne podatke iz `core.regulatory_rates` / `core.public_holidays`).
   - Obavezan je strogi rate-limiting po IP adresi (npr. 60 zahtjeva/min) i validacija veličine ulaza (npr. ograničenje broja stavki/mjeseci u javnom obračunu).
   - Javni endpointi nose `[NoMcp("Javni kalkulator bez prijave — autentifikovani AI klijenti koriste odgovarajući MCP alat modula.")]`.

---

## 4. Deterministička matematika (*Zero-Hallucination Math*) i zabrana prečica

1. **Isključivo deterministički backend obračuni:**
   - Sve finansijske, računovodstvene, kamatne, kreditne i poreske formule izvršavaju se na backendu u C# (`Application/Engine`) koristeći `decimal` tip (`numeric(18,2)` u bazi za iznose, `numeric(18,6)` za stope i koeficijente) uz jasno definisano zaokruživanje (`MidpointRounding.AwayFromZero`).
   - Frontend nikada nije jedini izvor istine za poslovne kalkulacije — prikazuje rezultate koje vrati backend.
   - AI / LLM sloj nikada ne sabira, ne oduzima i ne računa finansijske pozicije; koristi se samo za semantiku, prijedloge mapiranja, narativne sažetke i sigurne read-only analitičke upite.
2. **Nula prečica i lažnih podataka:**
   - Strogo su zabranjeni lažni fallback podaci, sakrivanje grešaka vraćanjem `0` (nemjerljiv pokazatelj je `null` → prikaz `n/a`, nikad `0 %`), te hardkodiranje zakonskih stopa u kodu (sve stope idu iz `core.regulatory_rates` uz verzionisanu migraciju/seed).
   - Svaki novi obračunski engine mora imati sveobuhvatne unit testove uključujući rubne slučajeve (prestupne godine, djelimične uplate, nulta/negativna osnovica, promjena stope usred perioda, granice zaokruživanja).

---

## 5. Vizuelni i UX standard (`skill-neapp`)

Svi ekrani platforme i svih modula (osim marketing hero sekcije javne naslovnice, koja ipak poštuje istu paletu i tamnu/svijetlu temu) moraju strogo poštovati **`skill-neapp`** standard:

1. **Samo semantički tokeni:** Koriste se isključivo tokeni iz `src/index.css` (`bg-ground`, `bg-surface`, `bg-surface-2`, `text-ink`, `text-ink-soft`, `text-ink-faint`, `border-rule`, `accent`, `good/warn/bad` i njihovi `*-wash` parovi). Sirove boje (`#fff`, `text-white`, `bg-gray-100`) su **zabranjene**.
2. **Boja nosi značenje, nikad ukras:** Stanje se nikad ne prikazuje samo bojom — uz boju uvijek ide tekst ili simbol.
3. **Teme i štampa:** Svaki ekran mora raditi besprijekorno u **svijetloj**, **tamnoj** (izbor `Sistem / Svijetla / Tamna` bez bljeska pri učitavanju) i **štampa** (`@media print` uvijek svijetla, bez menija i zaglavlja) varijanti, te bez vodoravnog skrola na mobilnoj širini (`390px`).
4. **Zajedničke komponente (`src/core/components/`):**
   - Koriste se isključivo centralne komponente (`Button`, `Field`, `Input`, `Select`, `Checkbox`, `Badge`, `Notice`, `Card`, `Toolbar`, `Table`, `EmptyState`, `Spinner`, `ErrorNotice`, `Modal`, `ConfirmDialog`, `ReasonDialog`), te centralni šifarnički selektori **`<PartnerPicker />`** (sa brzim unosom i provjerom duplog JIB-a) i **`<AccountPicker />`** (izbor konta iz kontnog plana firme). Zabranjeno je programirati vlastitu formu partnera ili kontnog plana u modulima.
   - **Nativni `<input type="date">` je zabranjen.** Svi datumi idu kroz centralni `DateInput` (`dd.mm.gggg`) sa vlastitim kalendarom i označenim praznicima iz `core.public_holidays`.
   - Jedno primarno dugme po ekranu/dijalogu; klik van `Modal`-a ne zatvara dijalog; nepovratne radnje idu kroz `ConfirmDialog`, a izmjene zaključanih/revidiranih brojeva kroz `ReasonDialog` (min. 5 znakova obrazloženja za audit log).
5. **Četiri obavezna stanja ekrana:** Učitavanje (`Spinner`), Greška (`ErrorNotice` sa `correlationId` i „Pokušaj ponovo“), Prazno (`EmptyState` sa konkretnim izlazom/dugmetom) i Podaci. Ishodi akcija prikazuju se kao inline `Notice`, nikad kao nestajući toast.
6. **Jezik i formati (`src/core/lib/format.ts`):**
   - Svi ekrani, poruke grešaka, meniji i MCP opisi su na **bosanskom jeziku (ijekavica)**. Imena u kodu su na engleskom, komentari na bosanskom.
   - Datum: `dd.MM.yyyy`, datum/vrijeme: `dd.MM.yyyy. HH:mm`, decimale sa zarezom i tačkom za hiljade (`1.234,56`), brojevi u tabelama desno poravnati uz `.tabular`, prazna vrijednost `—`, nemjerljiva `n/a`.

---

## 6. Jedinstveni MCP standard i Automatski test pariteta

1. **Jedan MCP server za sve module:**
   - Radi u istom procesu na `/mcp` (Streamable HTTP, stateless), autentifikacija isključivo preko `Authorization: Bearer bt_mcp_...` (SHA-256 hash u bazi, rok 90 dana, maks. 10 aktivnih tokena po korisniku, rate-limit 60 poziva/min).
   - **Cookie sesija na `/mcp` je strogo zabranjena.**
2. **Pravilo 100% pariteta (za svaki modul):**
   - Svaka akcija svakog kontrolera u platformi mora imati odgovarajući MCP alat označen sa `[McpMirrors(typeof(XController), nameof(XController.Akcija))]` **ili** eksplicitno izuzeće `[NoMcp("Rečenica objašnjenja od najmanje 10 znakova.")]`.
   - Dozvoljeni razlozi za `[NoMcp]`: autentifikacija/lozinke, upravljanje MCP tokenima, javni anonimni endpointi, binarni upload/download fajlova kada isti strukturisani podaci već postoje kao MCP alat, tehnički endpointi (`/health`).
   - MCP alat nosi **identičan** atribut permisija i `[RequiresModule]` kao akcija koju zrcali, ima `ReadOnly = true` ako i samo ako je akcija `GET`, a `Destructive = true` za brisanje.
   - Tijelo MCP alata je samo tanak poziv `McpToolRunner.RunAsync(...)` ka istom servisu iz `Application` sloja koji zove i kontroler.
3. **Imenovanje i zaštita izlaza:**
   - Imena alata su na bosanskom, malim slovima, u `snake_case`, sa prefiksom modula radi izbjegavanja kolizija među modulima (npr. `bilans_izvjestaj`, `kamate_predmeti`, `kredit_simulacija`, `plate_obracun`).
   - Polja osjetljivih/ličnih/internih podataka na DTO-ovima označavaju se atributom `[NotForChat]` i automatski izbacuju u `McpOutput` serializeru.
   - Limiti odgovora: maks. 500 redova po listi i 90.000 znakova po odgovoru.
   - Svaki alat za upis/izmjenu/brisanje u svom `[Description]` opisu obavezno sadrži zahtjev da AI klijent prije poziva prikaže korisniku tačnu promjenu i zatraži izričitu potvrdu.
4. **Automatska CI provjera:**
   - `BizTools.ArchitectureTests` sadrži refleksijski **McpParityTests** koji automatski skenira `BizTools.Api` i **sve registrovane module**, plus integracioni MCP test sa generičkim korisnicima (`citac`, `radnik`, `bez.chata`).

---

## 7. Greške, revizija, testovi i Git disciplina

- **Greške (RFC 7807):** Svaka API greška vraća `ProblemDetails` sa semantičkim `code` poljem i `correlationId` (`X-Correlation-Id` zaglavlje). `DomainException` vraća odgovarajući `4xx` sa razumljivom porukom na bosanskom; neuhvaćene greške vraćaju `500` bez stack trace-a.
- **Test piramida (obavezno za svaki modul):**
  1. Unit testovi determinističkih formula/engine-a;
  2. Architecture & MCP Parity testovi;
  3. Integracioni testovi na stvarnoj PostgreSQL 16 test bazi (uključujući RLS izolaciju, `TenantModuleEntitlement` i cross-module ugovore);
  4. Frontend `tsc --noEmit` + `npm run build`.
- **Testni podaci:** Zabranjeno je korištenje stvarnih imena ljudi, pravih firmi ili podataka iz produkcije u kodu, testovima i dokumentaciji.
- **Tajne i konfiguracija:** Lozinke, API ključevi i konekcioni stringovi nikada ne idu u Git — samo `.env.example` u repozitoriju i stvarni `.env` isključivo na serveru/lokalno.

---

## 8. Kontrolna lista za dodavanje novog modula (Definition of Done)

Svaki PR / zadatak koji dodaje novi modul u **BizTools OS** smije se spojiti na `main` tek kada su ispunjene sve stavke:

- [ ] Kreiran je zaseban projekat `src/Modules/BizTools.Modules.<Naziv>` sa vlastitom PostgreSQL shemom i `DbContext`-om (bez direktnih referenci na druge module).
- [ ] Modul implementira `IBizToolsModule` (backend) i `ModuleManifest` (frontend) te je registrovan u Host-u (`Program.cs` i `modules/index.ts`).
- [ ] Modul koristi isključivo `core.tenants`, `core.partners`, `core.company_accounts`, `core.regulatory_rates` i zajedničke komponente (`ui.tsx`, `DateInput`, `<PartnerPicker />`, `<AccountPicker />`) — bez kopiranja formi zajedničkih šifarnika.
- [ ] Svaki novi lokalni šifarnik u modulu koristi `Guid Id` i standardna polja (`TenantId`, `Code`, `Name`, `IsActive`) radi eventualne buduće promocije u `Core`.
- [ ] Sve tenant tabele imaju `TenantId` + aktivne PostgreSQL RLS politike, provjerene integracionim testom.
- [ ] Svi Workspace endpointi imaju `[RequiresModule]` + `[HasPermission]`, a eventualni javni kalkulatori su pod `/api/v1/public/<modul>/*`, strogo *stateless* i rate-limitirani.
- [ ] Sva finansijska/poreska matematika je deterministička na backendu (`decimal`) sa unit testovima.
- [ ] Modul radi stabilno i kada nijedan drugi modul nije aktivan (*graceful degradation*).
- [ ] Svi ekrani su provjereni u svijetloj i tamnoj temi, štampi i na širini `390px`, sa sva 4 stanja ekrana.
- [ ] Svaki endpoint ima MCP alat sa identičnim pravima ili obrazložen `[NoMcp]`, osjetljiva polja imaju `[NotForChat]`, a `BizTools.ArchitectureTests` i svi testovi prolaze na CI-ju.
- [ ] Dopunjena je kratka dokumentacija modula u `docs/modules/` i zabilježena dopuna u `00_Specifikacija_BizTools_OS.md`.

---

## 9. Standard za višemilionski promet (*High-Volume ERP Scale*)

Svaki dalji razvoj postojećih i novih modula u **BizTools OS** projektuje se unaprijed za **višemilionski broj knjiženja / transakcija** i rad kroz **AI chat (MCP + ugrađeni asistent) i web aplikaciju**:

1. **Streaming parsiranje fajlova:** za velike Excel/CSV fajlove zabranjeni su DOM parseri (`ClosedXML` za desetine hiljada redova); koristiti streaming SAX (`DocumentFormat.OpenXml.OpenXmlReader`) i čitanje iz `Stream`-a bez base64 inflacije (multipart upload do `100 MB`).
2. **RLS-sigurni bulk upisi i brisanja:** za transakcijske tabele zabranjeni su `AddRange` + `SaveChangesAsync` i `RemoveRange` na hiljadama redova; koristiti `ExecuteDeleteAsync` / `ExecuteUpdateAsync` i batchirani PostgreSQL `INSERT ... SELECT * FROM unnest(...)` (5.000 redova po batchu, potpuno kompatibilan sa `FORCE ROW LEVEL SECURITY` unutar atomske transakcije).
3. **Nula N+1 upita:** rješavanje partnera, konta i šifarnika vršiti skupno (`ResolveBatchAsync`, `EnsureAccountsExistAsync`) — 1 `SELECT` + in-memory match + 1 bulk upis + 1 sumarni audit.
4. **Hibridni asinhroni poslovi za operacije duže od nekoliko sekundi:** svaka masovna operacija ide kroz `ImportJob` / `BackgroundService` sa `BackgroundExecutionContext` (puni PostgreSQL RLS i prava pokretača nezavisno od HTTP/MCP timeout-a), idempotentnim spajanjem na aktivan posao, hibridnim čekanjem (`≤ 12s`) i status pollingom (`status_uvoza`, `lista_uvoza_poslova`).
5. **100% Chat-First paritet:** svaka nova akcija u web aplikaciji ima jednakopravnu podršku kroz ugrađeni AI asistent i vanjske MCP klijente (Gemini, ChatGPT, Claude) sa identičnim pravima korisnika.
6. **Desktop ergonomija za masovni unos podataka:** svi ekrani i dijalogi podržavaju brz unos bez miša putem globalnog `useDesktopEnterNavigation()` (`Enter` prelazi na sljedeće polje i automatski selektuje sadržaj, `Shift+Enter` vraća na prethodno polje, `Ctrl+Enter` odmah izvršava primarno snimanje; pomoćna ikona-dugmad poput kalendara na `DateInput` imaju `tabIndex={-1}`).


