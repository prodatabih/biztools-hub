# Uputstvo za AI agente i programere (`BizTools OS`)

Prije bilo kakvog pisanja koda ili planiranja u ovom repozitoriju **obavezno pročitaj**:

1. `docs/00_Specifikacija_BizTools_OS.md` — funkcionalni izvor istine („šta“). Ne mijenjaj bez izričitog odobrenja vlasnika; promjene se upisuju u sekciju „Promjene i dopune (log)“.
2. `docs/01_Roadmap.md` — redoslijed faza („kojim redom“). Kreni od prve nezavršene faze (Faza 0).
3. `docs/02_Pravila_Programiranja.md` — tehnički i arhitekturni standard („kako“).
4. `docs/SKILL.md` — `skill-neapp` UI/UX i MCP standard.

## Stroga pravila rada

- **Nema prečica ni sakrivanja problema:** zabranjeni su lažni fallback podaci, maskiranje grešaka nulom, hardkodiranje zakonskih stopa i gašenje testova.
- **Poslovne, funkcionalne i UX odluke:** nikada ne odlučuj samostalno — iznesi analizu i prijedlog, a konačnu odluku uvijek donosi vlasnik projekta.
- **Granice modula:** moduli u `src/Modules/*` smiju referencirati samo `BizTools.Core.Contracts`, nikada jedni druge.
- **Bez dupliranja jezgre:** `Tenants`, `Partners`, `CompanyAccounts`, `RegulatoryRates`, `Users/RBAC`, `Audit`, `MCP` i komponente `ui.tsx`, `DateInput`, `PartnerPicker`, `AccountPicker` postoje isključivo u `BizTools.Core` / `src/core/`.
- **Deterministička matematika (*Zero-Hallucination Math*) i 100% MCP paritet:** svi finansijski proračuni su u C# (`decimal`) sa unit testovima; svaki API endpoint ima `[McpMirrors]` ili opravdan `[NoMcp]`; `BizTools.ArchitectureTests` mora biti zelen.
- **Zaštita live `biztools.ba`:** ne mijenjaj postojeći `Dockerfile` / `index.html` / `deploy.yml` na `main` grani dok Faza 5 nije eksplicitno odobrena od strane vlasnika; za implementaciju Faza 0–4 koristi razvojnu granu (npr. `dev` ili `feat/faza-0-...`) i PR-ove.
