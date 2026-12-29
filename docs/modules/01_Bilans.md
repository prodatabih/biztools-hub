# Modul 1 — Analiza bilansa i BI/Kontroling (`BizTools.Modules.Bilans`)

## 1. Pregled i granice modula
- **Ključ modula (`ModuleKey`):** `bilans`
- **Javna dostupnost (`IsPublicAvailable`):** `false` (isključivo Workspace režim)
- **Podrazumijevano uključen (`DefaultEnabledForNewTenants`):** `true`
- **Reference:** isključivo `BizTools.Core.Contracts` (verifikovano putem `BizTools.ArchitectureTests`)
- **Integracija sa centralnim šifarnicima (`core`):**
  - Pri uvozu bruto bilansa i analitičkih kartica, otkrivena analitička konta se automatski idempotentno registruju u `core.company_accounts` putem `IChartOfAccountsService.EnsureAccountsExistAsync`.
  - Pri uvozu analitičkih kartica konta (`LedgerEntry`), partneri se automatski uparuju sa `core.partners` putem `IPartnerResolver` (`JIB` → `ExternalErpCode` → naziv) i čuvaju vezu u `CorePartnerId`.

## 2. Baza podataka i sigurnost (PostgreSQL shema `bilans`)
- **DbContext:** `BilansDbContext`, tabela historije migracija `bilans."__EFMigrationsHistory"`.
- **Tabele pod `ENABLE` + `FORCE ROW LEVEL SECURITY`:**
  - Strogo tenant-izolovane (`TenantId NOT NULL`): `fiscal_periods`, `trial_balance_imports`, `trial_balance_lines`, `report_snapshots`, `accounting_policies`, `ledger_entries`, `financial_notes`, `saved_analyses`, `management_pnl_rules`, `anomaly_reviews`, `kpi_threshold_configs`, `budget_versions`, `budget_lines`, `what_if_scenarios`, `controlling_dimensions`, `overhead_allocation_rules`.
  - Sa opcionim sistemskim pravilima (`TenantId IS NULL` čitljivo svim firmama, pisanje strogo po firmi): `import_templates`, `account_mappings`.
  - Globalni referentni AOP katalozi: `report_schemas`, `report_schema_lines` (seedovani putem `AopSchemaSeeder` za FBiH FIA, RS APIF i BD).
- **Rola aplikacije:** `biztools_app` (non-superuser).

## 3. API rute (`/api/v1/bilans/*`, `[RequiresModule("bilans")]`)
- `periods`, `policies`, `trial-balance`, `mappings`, `reports`, `ledger`, `import-templates`, `analytics`, `management`, `budgets`, `controlling`.

## 4. MCP paritet (alati, promptovi i resursi na `/mcp`)
- 11 grupa alata (`McpPeriodTools`, `McpPolicyTools`, `McpTrialBalanceTools`, `McpMappingTools`, `McpReportTools`, `McpLedgerTools`, `McpImportTemplateTools`, `McpAnalyticsTools`, `McpManagementTools`, `McpBudgetTools`, `McpControllingTools`) sa `[RequiresModule("bilans")]`, `[McpMirrors]` i identičnim permisijama.
- Stručni promptovi (`BilansMcpPrompts`): `mjesecni_cfo_izvjestaj`, `godisnje_biljeske`, `analiza_rizika_potrazivanja`.
- Resursi (`BilansMcpResources`): `firma://{firmaId}/politika/{godina}`, `firma://{firmaId}/izvjestaji/{periodId}/sazetak`.

## 5. Platformski doprinos i događaji
- **Događaji (`IEventBus`):** `TrialBalanceImportedEvent`, `LedgerImportedEvent`, `FiscalPeriodLockedEvent`, `AnomalyDetectedEvent`.
- **Dashboard i pretraga:** `BilansDashboardWidgetProvider` (Executive KPI semafor + otvorene anomalije), `BilansSearchProvider` (fiskalni periodi, sačuvane analize, budžeti).

## 6. Frontend rute (`src/BizTools.Web/src/modules/bilans/`)
- `/bilans/kontroling`, `/bilans/mjesecni`, `/bilans/izvjestaji`, `/bilans/budzet`, `/bilans/dimenzije`, `/bilans/analitika`, `/bilans/bruto-bilans`, `/bilans/kartice`, `/bilans/mapiranja`, `/bilans/politika`, `/bilans/periodi`.
