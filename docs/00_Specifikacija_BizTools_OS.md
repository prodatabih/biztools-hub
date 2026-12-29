# 00 — Specifikacija platforme i modula (`BizTools OS`)

> **Status: REFERENTNI DOKUMENT — izvor istine za funkcionalne i platformske zahtjeve.**
>
> **Kako se koristi u ovom projektu:**
> - Kada tokom razvoja postoji nejasnoća oko toga *šta* platforma, jezgra ili neki modul treba da rade — konsultuje se ovaj dokument.
> - Ovaj dokument se **ne mijenja** ad-hoc tokom razvoja. Ako se ispostavi da nešto treba promijeniti ili dopuniti, promjena se prvo dogovara sa vlasnikom projekta, a zatim evidentira u sekciji **„Promjene i dopune (log)“** na kraju dokumenta.
> - Redoslijed i faze implementacije/migracije definiše **`01_Roadmap.md`**, a arhitekturne i koderske standarde (uključujući `skill-neapp`, RLS, ugovore modula i MCP paritet) definiše **`02_Pravila_Programiranja.md`**. Ovaj dokument odgovara na pitanje **„šta“**, ne „kako“ i ne „kojim redom“.

---

## BizTools OS — Specifikacija poslovne platforme (`biztools.ba`)
### Izgradnja jedinstvenog modularnog poslovnog operativnog sistema za BiH i regiju

**Koncept:** Izgraditi **BizTools OS** na domeni `https://biztools.ba` — jednu integrisanu poslovnu platformu koja okuplja praktične finansijske, računovodstvene i poslovne alate (module) na jednom mjestu, uz zajedničku jezgru podataka, jedinstveno korisničko iskustvo i nativnu povezanost među modulima.

Suština platforme je u tome da moduli funkcionišu kao **jedna cjelina**, a ne kao skup izolovanih alata sa dupliranim nalozima i šifarnicima:
- analitičke kartice iz **Analize bilansa** (a u budućnosti i modul **Računi i uplate**) mogu bez prepisivanja hraniti **Kamatni list** otvorenim računima i uplatama;
- obračunat kreditni plan iz **Planera kredita** može projektovati buduće obaveze i troškove kamata u **Analizu bilansa**;
- budući **Kalkulator plata** koristi istu firmu i poreske stope iz jezgre, a obračunati trošak plata može poslati u budžet ili *What-If* simulator;
- korisnik preko jedne prijave i jednog MCP tokena upravlja svim modulima za koje ima dozvolu.

### Hibridni model pristupa (Javni alati + Radni prostor)
Platforma podržava dva jasno razdvojena režima rada na istoj domeni:
1. **Javni režim (bez prijave):** Odabrani alati i kalkulatori (npr. brzi kalkulator zatezne kamate, brzi kalkulator kredita/EKS-a, budući kalkulator plata) dostupni su javno posjetiocima `biztools.ba` bez registracije — za SEO, nulti otpor pri prvom korištenju i trenutni deterministički obračun bez trajnog čuvanja podataka.
2. **Radni prostor / Workspace (sa prijavom):** Prijavljeni korisnici (računovodstveni servisi, firme, konsultanti) dobijaju puni multi-tenant sistem sa firmama, zajedničkim šifarnikom partnera, trajnim čuvanjem predmeta i analiza, međusobnim povezivanjem modula, PDF/XLSX izvozima, obavještenjima, revizorskim tragom i MCP pristupom iz AI klijenata.

---

## 1. Jezgra platforme (`BizTools Core`) — Zajednički servisi

Svi moduli se oslanjaju na zajedničku jezgru koja obezbjeđuje infrastrukturu i osnovne poslovne entitete bez dupliranja.

### 1.1. Komandna tabla (Dashboard)
- Početni ekran prijavljenog korisnika za trenutno odabranu firmu (ili zbirni pregled za sve dodijeljene firme računovođe).
- Dinamički sastavljen od **widgeta koje registruju aktivni moduli** za koje korisnik ima prava (npr. semafor ključnih pokazatelja i aktivne anomalije iz *Analize bilansa*, aktivni kamatni listovi i zbir dospjelih potraživanja iz *Kamatnog lista*, sažetak aktivnih kreditnih planova, predstojeći podsjetnici).
- Brze akcije (*Quick Actions*) za pokretanje najčešćih radnji bez duboke navigacije (novi kamatni list, novi kreditni plan, uvoz bruto bilansa, novi partner).

### 1.2. Univerzalna pretraga i Komandna paleta
- Centralna pretraga na nivou cijele platforme: jednim upitom pretražuje firme, partnere, predmete kamatnih listova, kreditne planove, fiskalne periode, izvještaje i sačuvane analize (u okviru prava i aktivnih firmi korisnika).
- Brzo prebacivanje aktivne firme (*Tenant Switcher*) dostupno sa svakog ekrana u radnom prostoru.

### 1.3. Zajednički šifarnici i registri (Master Data — bez dupliranja)
Svi zajednički registri u `BizTools Core` strogo se dijele u **dvije kategorije**:

#### A) Globalni / Sistemski registri (zajednički za cijelu platformu, bez `TenantId`)
Verzionisani po jurisdikcijama BiH (`FBiH`, `RS`, `Brčko distrikt`), održavaju se centralno:
- **Zakonski kontni okviri BiH (`Chart of Accounts Templates`):** Službeni sintetički kontni okviri za FBiH, RS i Brčko distrikt (klase `0–9`, grupe, sintetička konta, prirodni saldo `Duguje/Potražuje`, kategorija pozicije).
- **Regulatorni registar stopa (`Regulatory Registry`):** Zakonske stope zateznih kamata po periodima sa pravnim osnovom, AOP šeme za finansijsko izvještavanje, te pripremljena struktura za buduće stope doprinosa, poreza na plate i PDV-a.
- **Kalendar praznika BiH (`Public Holidays`):** Neradni dani i praznici koje koristi centralni `DateInput` i obračuni rokova.
- *(Otvoreno za buduće globalne registre po odluci vlasnika: opštine, šifre javnih prihoda, valute/kursne liste i dr.)*

#### B) Registri firme (strogo izolovani po firmi uz `TenantId` + PostgreSQL RLS, zajednički za SVE module te firme)
- **Firme / Klijenti (`Tenants`):** Jedinstveni registar pravnih lica koji objedinjuje potrebe svih modula (`Šifra`, `Naziv`, `JIB`, `Jurisdikcija` FBiH / RS / Brčko distrikt, `Veličina pravnog lica`, `PDV status`, `Valuta`, `Adresa`, `Grad`, `VIP oznaka`, `Aktivna`, interne napomene). Firma se unosi jednom i odmah je dostupna u svim uključenim modulima.
- **Poslovni partneri (`Partners` + `Partner Bank Accounts`):** Jedan centralni šifarnik poslovnih partnera firme sa višestrukim ulogama (`IsCustomer`, `IsSupplier`, `IsBank`, `IsInstitution`), jedinstvenim `JIB`-om po firmi (sprečava duplikate kada isti partner nastupa npr. kao dobavljač u *Kasi* i kupac u *Fakturisanju*), `PDV brojem`, adresom, kontaktima, žiro računima, podrazumijevanim rokom plaćanja i `ExternalErpCode` poljem za uparivanje pri uvozu.
  - Forma partnera postoji **samo jednom** u `Core`-u (ekran `/partneri` + centralni `<PartnerPicker />` sa brzim unosom i prepoznavanjem postojećeg JIB-a).
  - Ako neki modul ima svoja specifična polja za partnera (npr. rabat % ili kreditni limit u *Fakturisanju*, konto blagajničkog troška u *Kasi*), modul ih čuva u svojoj tabeli proširenja i registruje kao **sekciju/tab na centralnom ekranu partnera** — bez kopiranja forme partnera.
  - Dokumenti u modulima čuvaju `PartnerId` plus tekstualni snimak naziva/JIB-a/adrese u trenutku nastanka dokumenta radi pravne nepromjenjivosti.
- **Analitički kontni plan firme (`Company Accounts` — dvoslojni model):** Pri kreiranju firma automatski nasljeđuje zakonski kontni okvir svoje jurisdikcije (Sloj 1), a u ovom registru vodi svoja analitička konta (Sloj 2 — npr. `2110`, `2111`, `4320`, `5200`…). Nova analitička konta mogu se dodavati ručno ili automatski registrovati pri uvozu bruto bilansa/kartica iz ERP-a. Svi moduli koriste isti centralni ekran `/kontni-plan` i `<AccountPicker />`, dok izvještajna mapiranja (AOP, Management P&L) ili modulske šeme knjiženja ostaju u tabelama pojedinih modula.
- **Evolucija registara (*Promocija u Core*):** Registri specifični za jedan modul (npr. *Načini plaćanja* u *Kasi*) prvo žive u tom modulu; tek kada zatrebaju drugom modulu promovišu se u `BizTools Core` očuvanjem postojećih `Guid` ID-eva (detaljna procedura u `02_Pravila_Programiranja.md`).

### 1.4. Korisnici, Dinamički RBAC i Upravljanje modulima
- Jedinstvena prijava, upravljanje korisnicima, obavezno mijenjanje lozinke i reset lozinke putem e-maila.
- **Dinamički RBAC:** Permisije su granularne (`oblast.opseg.radnja`), uloge su imenovani skupovi permisija uz podršku za pojedinačne dodjele i oduzimanja. Pristup podacima firme je strogo ograničen dodjelom firmi (`ReadOnly` / `Full` + opciono ograničenje fiskalne godine za revizora) i **PostgreSQL Row-Level Security (RLS)** politikama na nivou baze.
- **Aktivacija modula po firmi (Module Entitlements):** Mogućnost uključivanja ili isključivanja pojedinih modula za konkretnu firmu. Meni i komandna tabla prikazuju samo module koji su aktivni za odabranu firmu i za koje korisnik ima dozvolu — korisnik sa jednim modulom vidi čistu i jednostavnu aplikaciju, ne pretrpan ERP.

### 1.5. Podsjetnici, E-mail obavještenja i Revizorski trag (Audit Log)
- Centralni servis za in-app notifikacije i e-mail obavještenja (sistemski e-mailovi, podsjetnici za rokove, dospijeća, zaključavanje perioda, opcioni periodični zbirni pregled) sa individualnim podešavanjima po korisniku.
- Jedinstveni `AuditLog` koji bilježi ključne poslovne i sigurnosne radnje iz svih modula (ko, kada, nad kojom firmom, u kojem modulu, obrazloženje za osjetljive izmjene).

### 1.6. Jedinstveni MCP Gateway (`/mcp`)
- Jedan Stateless Streamable HTTP MCP server na nivou cijele platforme koji automatski izlaže alate svih registrovanih modula.
- Korisnik generiše lične API tokene na jednom ekranu (**Pristup iz chata**) i povezuje eksterne AI klijente (Claude, ChatGPT, Gemini) na jedan endpoint (`https://biztools.ba/mcp`).
- **Strogi MCP paritet:** Chat ima identična prava i RLS izolaciju kao korisnik u web aplikaciji, ni manje ni više, uz automatsku provjeru pariteta testovima i centralni log svih MCP poziva.

---

## 2. Specifikacija inicijalnih modula

### Modul 1: Analiza bilansa i Finansijski kontroling (`bilans`)
> **Polazna osnova:** Postojeća aplikacija `FinIzv` (Faze 1–5: zakonsko izvještavanje, BI/Controlling, Board Pack, AI analitika i MCP).  
> **Ruta:** `biztools.ba/bilans/*`  
> **Režim pristupa:** Radni prostor (zahtijeva prijavu i pristup firmi).

#### Funkcionalnosti modula
1. **Fiskalni periodi i kontrola zaključavanja:**
   - Upravljanje mjesečnim i godišnjim periodima po firmi (`Otvoren` / `Zaključan`).
   - Zaključavanje zamrzava podatke za reviziju; otključavanje zahtijeva višu permisiju i obavezno obrazloženje u revizorskom tragu.
2. **Poslovna i računovodstvena politika:**
   - Upload dokumenata (`PDF`, `DOCX`, `MD`, `TXT`) ili direktni unos, verzionisano po firmi i fiskalnoj godini.
   - AI ekstrakcija strukturiranih pravila (amortizacija, zalihe, priznavanje prihoda, prag materijalnosti, posebna konta) koju računovođa pregleda i odobrava.
3. **Uvoz bruto bilansa i analitičkih kartica konta:**
   - Uvoz `XLSX`, `CSV`, `XML` fajlova sa sačuvanim ERP šablonima mapiranja kolona po klijentu.
   - Automatska validacija matematičke ravnoteže (`Duguje == Potražuje`), strukture konta i neprirodnih salda.
   - Podrška za dimenzije na stavkama glavne knjige (`Mjesto troška`, `Profitni centar`, `Projekat`) i povezivanje analitičkih partnera sa centralnim `core.partners` šifarnikom.
4. **AOP šeme i pametno mapiranje konta (Human-in-the-Loop):**
   - Verzionisane šeme za FBiH (FIA), RS (APIF) i Brčko distrikt iz centralnog regulatornog registra.
   - AI prijedlozi mapiranja nemapiranih konta uz obrazloženje; potvrđeno mapiranje postaje trajno determinističko pravilo. Blokada finalizacije ako postoje nemapirana konta sa saldom ili narušena ravnoteža `Aktiva == Pasiva`.
5. **Zakonski godišnji i periodični izvještaji:**
   - Deterministički obračun: **Bilans stanja**, **Bilans uspjeha**, **Izvještaj o novčanim tokovima** (indirektna i direktna metoda), **Izvještaj o promjenama na kapitalu** i **AI-asistirane Bilješke uz finansijske izvještaje**.
   - Verzionisani nepromjenjivi snimci (*snapshots*) odobrenih izvještaja i izvoz u `PDF`, `XLSX` i `XML/JSON`.
6. **BI / Controlling & Board Pack (Menadžersko izvještavanje):**
   - **Upravljački Bilans uspjeha (Management P&L):** Prihodi → COGS → Bruto dobit → grupisani OPEX → EBITDA → Amortizacija → EBIT → Finansijski/ostali rezultat → EBT → Neto dobit, uz kaskadni prikaz strukture troškova (*Cost Waterfall*).
   - **Periodične usporedbe i Budžeti:** `Actual vs. Budget` (unos i verzionisanje budžeta ručno ili `XLSX`/`CSV`), automatski `YoY`, `YTD`, `MoM` i `LTM`.
   - **Obrtni kapital i likvidnost:** `DSO`, `DPO`, `DIO`, `CCC = DSO + DIO − DPO`, `NWC` i FIFO starosna struktura potraživanja i obaveza (`0–30`, `31–60`, `61–90`, `90+` dana).
   - **Profitni i troškovni centri:** Matrični P&L po dimenzijama i alokacija zajedničkih troškova (*Overhead Allocation*) prije i poslije alokacije.
   - **Executive KPI Dashboard i Board Pack:** Semafori (`zeleno / žuto / crveno`) sa podesivim pragovima po firmi (`Current Ratio`, `Quick Ratio`, `NWC`, `Neto dug / EBITDA`, `D/E`, `ROE`, `ROA`, marže) i objedinjeni `PDF`/`XLSX` izvoz za upravu.
   - **Automatska detekcija anomalija i Drill-down:** Odstupanja od pomičnog prosjeka, neprirodna salda, status pregleda anomalije (`Otvoreno` / `Provjereno` + komentar) i direktan drill-down iz bilo koje pozicije P&L-a/BS-a do pojedinačnih stavki knjiženja.
   - **Rolling Forecast i What-If simulator:** Spajanje ostvarenih mjeseci sa korigovanim planom do kraja godine (`YTD + Forecast`) i interaktivna simulacija uticaja promjena prihoda, troškova, plata i `DSO`/`DPO` uz snimanje i poređenje scenarija.
7. **Ad-hoc AI analitički prostor („Pitaj podatke“):**
   - Pitanja prirodnim jezikom prevedena u strogo read-only parametrizovane analitičke upite nad podacima firme, uz prikaz formule/konta i mogućnost čuvanja upita kao trajnog šablona.

#### Integracija modula sa platformom (Ugovori i događaji)
- **Izlaže podatke (`IOpenItemsProvider`):** Na osnovu uvezenih analitičkih kartica kupaca/dobavljača (npr. konta `211*`, `432*`) izlaže standardizovanu listu otvorenih stavki i uplata po partneru — što odmah omogućava da **Modul 2 (Kamatni list)** povuče račune i uplate direktno iz *Analize bilansa*.
- **Prima projekcije iz drugih modula:** Spreman za prihvatanje predloženih troškova plata (iz budućeg modula *Plate*) i troškova kamata/otplata (iz *Planera kredita*) kao ulaza u Budžet ili *What-If* scenarije.
- **Objavljuje događaje:** `TrialBalanceImported`, `LedgerImported`, `FiscalPeriodLocked`, `AnomalyDetected`.
- **Platformski doprinos:** Registruje Dashboard widgete (Executive KPI semafor, otvorene anomalije), pretragu (izvještaji, periodi, sačuvane analize) i svoj skup MCP alata.

---

### Modul 2: Kamatni list i Planer kredita (`kamate`)
> **Polazna osnova:** Postojeća aplikacija `RateLedger` (Kamatni list za FBiH/RS/BD + Planer kredita i EKS).  
> **Ruta:** `biztools.ba/kamate/*`  
> **Režim pristupa:** Hibridni — javni brzi kalkulatori (bez prijave) + puni Workspace režim (sa prijavom).

#### Funkcionalnosti modula

##### 2.1. Javni režim (bez prijave)
- **Brzi kalkulator zatezne kamate (`biztools.ba/kamate/kalkulator`):** Trenutni deterministički obračun zatezne/ugovorne kamate za jedan ili nekoliko ručno unesenih računa i uplata (po aktuelnim zakonskim stopama FBiH/RS/BD ili fiksnoj stopi), bez snimanja u bazu, uz jasan poziv na prijavu za čuvanje predmeta, masovni uvoz i povezivanje sa podacima firme.
- **Brzi kalkulator kredita i EKS-a (`biztools.ba/kamate/kredit-kalkulator`):** Brz izračun rate, ukupne kamate, stvarnog EKS-a (sa troškovima obrade i vođenja) i kratkog otplatnog plana bez prijave.

##### 2.2. Kamatni list — Radni prostor (`biztools.ba/kamate/predmeti`)
- Vođenje trajnih predmeta kamatnih listova po firmi i poslovnom partneru (vezano na centralni `core.partners` šifarnik, uz čuvanje snimka podataka partnera na predmetu).
- Korištenje centralnog šifarnika zakonskih stopa zateznih kamata za **FBiH**, **RS** i **Brčko distrikt** (uz ekran za pregled i ovlašteno ažuriranje stopa), kao i podrška za **ugovornu fiksnu stopu**.
- Deterministički obračun kamate sa potpunom kontrolom parametara:
  - **Metod obračuna:** Proporcionalni (prosti) i Konformni (složeni).
  - **Konvencija brojanja dana:** `Actual/Actual (365/366)`, `Actual/365` i `Actual/360`.
  - **Redoslijed zatvaranja uplata:** `ZOO čl. 313` (troškovi → kamata → glavnica), `Prvo glavnica (FIFO po dospijeću)`, ili `Vezani račun pa FIFO`.
  - **Zakonsko ograničenje kamate:** Opciono ograničenje da obračunata kamata ne prelazi iznos glavnice (čl. 3. Zakona o visini stope zatezne kamate FBiH).
- **Evidencija stavki predmeta (Računi, Uplate, Troškovi opomena/postupka) na tri ravnopravna načina:**
  1. Ručni unos i uređivanje pojedinačnih stavki.
  2. Masovni **Excel/CSV uvoz** (uz gotov šablon za preuzimanje).
  3. **Nativno povlačenje iz povezanih modula platforme (`IOpenItemsProvider`):** Korisnik odabire dostupan izvor podataka (danas *Analiza bilansa — kartice konta*, a u budućnosti automatski *Računi i uplate*), bira partnera i period, pregleda pronađene račune i uplate i jednim klikom ih uvozi u predmet. Svaka uvezena stavka čuva metapodatak porijekla (`SourceModule`, `SourceDocumentId`) kako bi se spriječilo duplo povlačenje i omogućilo naknadno osvježavanje novih uplata.
- Izračun na bilo koji zadani datum obračuna, detaljna tabela kretanja duga po periodima i stopama, te izvoz u brendirani `PDF`, `XLSX` i štampa.

##### 2.3. Planer kredita, EKS i Poređenje ponuda (`biztools.ba/kamate/krediti`)
- Kreiranje, čuvanje i upravljanje kreditnim planovima i ponudama banaka po firmi.
- Podrška za **anuitetnu** (jednaki anuiteti) i **linearnu** (jednake glavnice) otplatu.
- Deterministički obračun **stvarnog EKS-a (XIRR po metodologiji FBA/ABRS)** uključujući sve realne troškove kredita:
  - naknada za obradu (% i/ili fiksni iznos, odbijena unaprijed ili kapitalizovana u glavnicu);
  - mjesečna naknada za vođenje kreditnog računa;
  - jednokratni troškovi (mjenice, procjena, hipoteka, notarski troškovi);
  - osiguranje kredita (jednokratno, mjesečno, godišnje);
  - grejs period (plaćanje samo kamate ili kapitalizacija kamate) i interkalarna kamata.
- **Obrnuti izračun (`ReverseSolve`):** Izračun tačne nominalne kamatne stope (NKS) kada je poznata samo mjesečna rata ili bankarski EKS iz ponude, uz poređenje sa bankarskim EKS-om.
- **Napredne simulacije:**
  - Vanredne / prijevremene uplate (sa naknadom za prijevremenu otplatu) i izborom efekta: skraćivanje roka ili smanjenje rate, uz tačan prikaz uštede na kamati.
  - Višefazne kamatne stope (promjena stope od određenog mjeseca).
  - Stres-test kamatnog rizika (`+1 / +2 / +3 p.p.`).
- **Uporedni pregled ponuda banaka:** Poređenje više kreditnih ponuda jedna pored druge sa automatskom preporukom najpovoljnije ponude po ukupnom trošku i EKS-u.
- Izvoz kompletnog otplatnog plana u `PDF` i `XLSX`.

#### Integracija modula sa platformom (Ugovori i događaji)
- **Konzumira (`IOpenItemsProvider`):** Radi potpuno stabilno i samostalno kada nijedan eksterni modul nije aktivan (ručni unos + Excel/CSV), a čim postoji bar jedan registrovani provider (npr. *Analiza bilansa* ili budući *Računi i uplate*), automatski nudi akciju **„Preuzmi račune i uplate“** — bez ikakvih izmjena na kodu modula *Kamatni list*.
- **Izlaže (`ILoanScheduleProvider`):** Izlaže mjesečne projektovane obaveze glavnice i troškova kamata za odobrene/aktivne kredite firme, koje *Analiza bilansa* može uključiti u projekciju novčanih tokova i budžet.
- **Objavljuje događaje:** `InterestCaseCalculated`, `InterestCaseUpdated`, `LoanPlanSaved`.
- **Platformski doprinos:** Registruje Dashboard widgete (aktivni kamatni listovi sa zbirom potraživanja i kamate, aktivni kreditni planovi), pretragu (predmeti, brojevi računa, kreditne ponude) i svoj skup MCP alata.

---

## 3. Planirani budući moduli (kontekst za dizajn ugovora)

Sljedeći moduli nisu predmet prve faze implementacije, ali služe kao obavezni test da su ugovori jezgre ispravno postavljeni od prvog dana:

| Redoslijed (okvirno) | Modul | Ruta | Ključne veze sa postojećom jezgrom i modulima |
|---|---|---|---|
| **Modul 3** | **Kalkulator i obračun plata (FBiH / RS / BD)** | `biztools.ba/plate` | Javni bruto/neto kalkulator + Workspace evidencija; čita jurisdikciju iz `Tenants` i stope doprinosa/poreza iz `Regulatory Registry`; može poslati mjesečni trošak plata u budžet / *What-If* u modulu **Analiza bilansa**. |
| **Budući modul** | **Računi i uplate (Otvorene stavke / Fakturisanje)** | `biztools.ba/racuni` | Koristi centralne `Tenants` i `Partners`; implementira `IOpenItemsProvider` i emituje `InvoiceIssued` / `PaymentRecorded` — čime **automatski hrani Kamatni list** bez izmjene njegovog koda, te pokreće podsjetnike za dospjele fakture. |
| **Budući mali alati** | **PDV kalkulator, Putni nalozi, Blagajna, Evidencija ugovora/rokova** | `biztools.ba/<alat>` | Svaki alat koristi zajedničku prijavu, firme, partnere, podsjetnike, pretragu, Dashboard i MCP bez dupliranja. |

---

## 4. Proširivost — Arhitektura i principi platforme

Čitav sistem je zamišljen kao dugoročna poslovna platforma. Prva dva modula predstavljaju početni temelj, a svaki naredni modul (koji razvija programer ili AI agent) mora se besprijekorno uklopiti po sljedećim pravilima:

### 4.1. Novi moduli su ravnopravni građani
- Novi modul se registruje kroz jedinstveni manifest/interfejs platforme (`IBizToolsModule`), bez potrebe za hakovanjem ili prepravljanjem postojećih modula.
- Registracijom automatski dobija svoje mjesto u navigaciji, rutiranju, sistemu dozvola, komandnoj tabli (widgeti), univerzalnoj pretrazi, revizorskom tragu i MCP serveru.
- Modul se može uključiti ili isključiti po firmi (ili ukloniti sa platforme) čisto i bez lomljenja ostatka sistema.

### 4.2. Gradite na postojećem — bez dupliranja
- Nijedan modul ne smije kreirati vlastite tabele korisnika, firmi, uloga, MCP tokena ili duplirane šifarnike poslovnih partnera.
- Zajedničke resurse (`Tenants`, `Partners`, `Regulatory Registry`, `Notifications/Email`, `Audit`, `MCP`, `DateInput/UI Shell`) pruža isključivo `BizTools Core`.

### 4.3. Kooperacija bez direktne zavisnosti
- Moduli se **nikada** ne referenciraju direktno jedan na drugi (npr. modul `Kamate` ne smije poznavati interne tabele modula `Bilans` ili `Računi`).
- Sva međumodulska komunikacija ide isključivo kroz:
  1. **Stabilne ugovore u `BizTools.Core.Contracts`** (npr. `IOpenItemsProvider`, `ILoanScheduleProvider`, `IBudgetProjectionInput`);
  2. **Domenske događaje (Event Bus)** na koje se drugi moduli mogu pretplatiti bez da pošiljalac zna ko sluša.
- Svaki modul mora raditi stabilno i korisno čak i kada nijedan drugi modul nije instaliran ili aktivan za tu firmu (*graceful degradation*).

### 4.4. Postojeći moduli kao dobri građani platforme
- Svaki modul mora izložiti svoje ključne podatke, akcije i događaje kroz stabilne ugovore i poštovati postojeće ugovore bez naknadnog lomljenja (*breaking changes*).
- Svi finansijski, poreski i kamatni obračuni u svim modulima podliježu pravilu **Zero-Hallucination Math**: obračune isključivo izvršava deterministički backend kod nad preciznim tipovima (`decimal`), nikada AI/LLM sloj.

### 4.5. Sigurnost, izolacija i privatnost podataka
- Podaci svake firme izolovani su na nivou baze putem **PostgreSQL Row-Level Security (RLS)** politika i odvojenih baza-shema po modulu (`core`, `bilans`, `kamate`, `plate`...).
- Svaka radnja zaštićena je na serveru eksplicitnom permisijom; MCP alati nasljeđuju identična prava i odbijaju cookie autentifikaciju.
- Polja označena za zaštitu privatnosti (`[NotForChat]`) nikada se ne šalju eksternim AI klijentima.

### 4.6. Smjernice za AI agente i razvojne inženjere
1. **Počni od jezgre:** Prije uvođenja novog entiteta provjeri postoji li već u `BizTools Core` ili u `BizTools.Core.Contracts`.
2. **Nativna integracija:** Svaki novi modul mora registrovati navigaciju, permisije, bar jedan Dashboard widget (ako ima Workspace režim), pretragu i MCP alate (uz obavezan prolaz testa pariteta).
3. **Nizak otpor pri unosu:** Gdje god je moguće, ponudi javni brzi kalkulator i povlačenje postojećih podataka firme umjesto ručnog prepisivanja.
4. **Jedinstven izgled (`skill-neapp`):** Svi moduli koriste iste semantičke tokene, komponente, svijetlu/tamnu temu, `DateInput` i bosanski jezik (ijekavica).

---

## 5. Potvrđene strateške i tehničke odluke (kontekst)

Ove odluke situiraju funkcionalnu specifikaciju u potvrđeni tehnički kontekst za izradu `01_Roadmap.md` i `02_Pravila_Programiranja.md`:

| Oblast | Potvrđena odluka |
|---|---|
| **Domena i URL struktura** | Jedinstvena domena `https://biztools.ba` sa rutama po modulu (`/bilans`, `/kamate`, `/plate`...) radi prirodnog osjećaja jedne aplikacije i jedinstvene sesije |
| **Status migracije** | Aplikacija je u fazi razvoja, nema postojećih produkcijskih klijenata — nije potrebna legacy kompatibilnost sa starim `bilans.biztools.ba` |
| **Arhitekturni stil** | **Modularni monolit** sa striktnim granicama modula (`BizTools.Core`, `BizTools.Core.Contracts`, `BizTools.Modules.Bilans`, `BizTools.Modules.Kamate`...) |
| **Backend** | ASP.NET Core **8.0 LTS** (`net8.0`), EF Core 8, ASP.NET Core Identity, Stateless Streamable HTTP MCP server (`/mcp`) |
| **Baza podataka** | **PostgreSQL 16** — jedna baza sa odvojenim schemama po modulu (`core`, `bilans`, `kamate`, ...) i nativnim **Row-Level Security (RLS)** politikama |
| **Frontend** | Jedan **React 19 + TypeScript + Vite + Tailwind CSS 4 + TanStack Query** App Shell, po jedinstvenom **`skill-neapp`** dizajnerskom standardu (svijetla/tamna tema + štampa) |
| **Pristup aplikaciji** | **Hibridni model:** javni brzi kalkulatori bez prijave + zaštićeni multi-tenant Workspace za firme |
| **Infrastruktura i CI/CD** | Contabo VPS (`5.189.167.144`), Docker Compose, Caddy reverse proxy (`web_proxy`, bez host portova), GitHub Actions deploy |
| **Dokumentacija** | Trodijelna struktura u `BizTools/docs/`: `00_Specifikacija_BizTools_OS.md`, `01_Roadmap.md`, `02_Pravila_Programiranja.md` |

---

## 6. Promjene i dopune (log)

- **[Inicijalna verzija — 2026-12-29]** Kreirana referentna specifikacija **BizTools OS** platforme na osnovu analize postojećih aplikacija `FinIzv` (`bilans`) i `RateLedger` (`kamate`) te potvrđenih arhitekturnih i poslovnih odluka vlasnika projekta.
- **[Dopuna — 2026-12-29]** Precizirana sekcija `1.3`: jasna podjela na **Globalne / Sistemske registre** (zakonski kontni okviri, regulatorne stope, praznici, AOP šeme) i **Registre firme sa RLS izolacijom** (`Tenants`, `Partners` sa multi-role oznakama i modulskim sekcijama proširenja bez dupliranja UI formi, te **dvoslojni Kontni plan firme** `Company Accounts`), uz definisanje principa promocije lokalnog registra u `Core` (*Pravilo dvojke*).
