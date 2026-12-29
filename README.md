# BizTools OS (`biztools.ba`)

Modularna poslovna web platforma za Bosnu i Hercegovinu i regiju — jedna integrisana aplikacija na `https://biztools.ba` sa zajedničkom jezgrom (`BizTools.Core`), hibridnim pristupom (javni brzi kalkulatori + zaštićeni multi-tenant Workspace), PostgreSQL 16 RLS izolacijom i jedinstvenim MCP serverom (`/mcp`).

---

## Obavezna dokumentacija (izvor istine)

Prije početka bilo kakvog razvoja pročitati sva četiri dokumenta ovim redoslijedom:

1. **[`docs/00_Specifikacija_BizTools_OS.md`](docs/00_Specifikacija_BizTools_OS.md)** — Referentna funkcionalna specifikacija (*„šta“*): jezgra platforme, globalni vs. registri firme, dvoslojni kontni plan, partneri, Modul 1 (`bilans`), Modul 2 (`kamate`) i ugovori za buduće module.
2. **[`docs/01_Roadmap.md`](docs/01_Roadmap.md)** — Plan realizacije po fazama (*„kojim redom“*): ciljna `BizTools.sln` struktura i Faze 0–6 sa *Definition of Done* kriterijima.
3. **[`docs/02_Pravila_Programiranja.md`](docs/02_Pravila_Programiranja.md)** — Obavezujući arhitekturni i koderski standard (*„kako“*): modularni monolit, zabrana cross-module referenci, PostgreSQL sheme + RLS, *Zero-Hallucination Math*, promocija registara (*Pravilo dvojke*) i MCP paritet.
4. **[`docs/SKILL.md`](docs/SKILL.md)** — Potpuni `skill-neapp` standard dizajna (svijetla/tamna tema, tokeni, `ui.tsx`, `DateInput`) i MCP pariteta.

---

## Izvorni repozitoriji za migraciju inicijalnih modula

- **Modul 1 — Analiza bilansa i BI/Controlling (`bilans`):** `https://github.com/prodatabih/FinansijskoIzvjestavanje.git`
- **Modul 2 — Kamatni list i Planer kredita (`kamate`):** `https://github.com/prodatabih/RateLedger.git`

---

## Napomena o produkcijskom deploymentu (`main` grana)

Trenutni `index.html`, `nginx.conf`, `Dockerfile`, `docker-compose.yml` i `.github/workflows/deploy.yml` opslužuju živu naslovnicu `https://biztools.ba` na Contabo VPS-u.  
Tokom Faza 0–4 razvoj nove `BizTools OS` platforme treba voditi bez rušenja postojeće live naslovnice (npr. na razvojnoj grani ili tako da postojeći `Dockerfile` ostane funkcionalan sve do Faze 5 — prelaska na produkcijski `BizTools OS` kontejner).
