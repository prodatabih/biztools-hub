using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Platform;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BizTools.Core.Infrastructure.Persistence;

/// <summary>
/// Centralni inicijalni seed BizTools OS jezgre:
/// - EF migracija sheme 'core' + idempotentne PostgreSQL RLS politike (ENABLE + FORCE)
/// - Globalni registri BiH (zakonski kontni okviri FBiH/RS/BD, zakonske stope, praznici BiH)
/// - Dinamičke sistemske uloge i permisije (uključujući permisije svih registrovanih modula)
/// - Podrazumijevani administrator admin@biztools.ba (po biztools-platform-standards)
/// </summary>
public static class CoreDbSeeder
{
    public const string DefaultAdminEmail = "admin@biztools.ba";
    public const string AdminRoleName = "Administrator";
    public const string CompanyAdminRoleName = "Administrator firme";
    public const string AccountantRoleName = "Računovođa";
    public const string ViewerRoleName = "Pregledač";
    public const string SelfServiceRoleName = "Samostalni korisnik";

    public static async Task MigrateAndSeedAllAsync(
        IServiceProvider serviceProvider,
        bool isDevelopment,
        CancellationToken ct = default)
    {
        using var scope = serviceProvider.CreateScope();
        var sp = scope.ServiceProvider;
        var configuration = sp.GetRequiredService<IConfiguration>();
        var rlsBypass = sp.GetRequiredService<IRlsBypassAccessor>();
        var permissionRegistry = sp.GetRequiredService<PermissionRegistry>();

        // 1. Migracije i RLS nad 'core' shemom (koristi MigrationConnection ako je definisan)
        var migrationConn = configuration.GetConnectionString("MigrationConnection");
        var defaultConn = configuration.GetConnectionString("DefaultConnection");
        var effectiveMigrationConn = !string.IsNullOrWhiteSpace(migrationConn) ? migrationConn : defaultConn;

        if (!string.IsNullOrWhiteSpace(effectiveMigrationConn))
        {
            await EnsurePostgresDatabaseAndSchemaAsync(effectiveMigrationConn, ct);

            var migOpts = new DbContextOptionsBuilder<CoreDbContext>()
                .UseNpgsql(effectiveMigrationConn, npgsql =>
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreDbContext.Schema))
                .Options;

            await using var migDb = new CoreDbContext(migOpts);
            await migDb.Database.MigrateAsync(ct);
            await EnsurePostgresRlsAndGrantsAsync(migDb, ct);
        }

        // 2. Seed globalnih registara, uloga i administratora kroz RlsBypassScope
        using (rlsBypass.BeginBypass())
        {
            var db = sp.GetRequiredService<CoreDbContext>();
            var userManager = sp.GetRequiredService<UserManager<AppUser>>();
            var roleManager = sp.GetRequiredService<RoleManager<AppRole>>();

            await SeedChartOfAccountsTemplatesAsync(db, ct);
            await SeedRegulatoryRatesAsync(db, ct);
            await SeedPublicHolidaysAsync(db, ct);

            var moduleDefaultRead = sp.GetServices<IBizToolsModule>()
                .SelectMany(m => m.DefaultReadPermissions)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var moduleAssignedAll = permissionRegistry.All
                .Where(p => !CorePermissions.All.Contains(p) && p.Contains(".assigned.", StringComparison.Ordinal))
                .Concat(moduleDefaultRead)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var moduleAssignedReadExport = moduleAssignedAll
                .Where(p => p.EndsWith(".read", StringComparison.Ordinal) || p.EndsWith(".export", StringComparison.Ordinal))
                .ToList();

            await EnsureRoleAsync(db, roleManager, AdminRoleName,
                "Puni pristup svim firmama, modulima, šifarnicima, korisnicima, ulogama i revizijskom logu.",
                permissionRegistry.All, ct);

            await EnsureRoleAsync(db, roleManager, AccountantRoleName,
                "Operativni rad za dodijeljene firme (partneri, kontni plan, aktivni moduli i MCP pristup).",
                new[]
                {
                    CorePermissions.TenantsAssignedRead,
                    CorePermissions.PartnersAssignedRead,
                    CorePermissions.PartnersAssignedWrite,
                    CorePermissions.AccountsAssignedRead,
                    CorePermissions.AccountsAssignedWrite,
                    CorePermissions.RegulatoryAllRead,
                    CorePermissions.ModulesAssignedRead,
                    CorePermissions.McpUse
                }.Concat(moduleAssignedAll), ct);

            await EnsureRoleAsync(db, roleManager, ViewerRoleName,
                "Read-only pregled dodijeljenih firmi, partnera, kontnog plana i modula.",
                new[]
                {
                    CorePermissions.TenantsAssignedRead,
                    CorePermissions.PartnersAssignedRead,
                    CorePermissions.AccountsAssignedRead,
                    CorePermissions.RegulatoryAllRead,
                    CorePermissions.ModulesAssignedRead
                }.Concat(moduleAssignedReadExport), ct);

            await EnsureRoleAsync(db, roleManager, CompanyAdminRoleName,
                "Administrator firme: otvara i uređuje svoje firme, podešava AI svojih firmi, otvara svoje korisnike i veže ih isključivo za svoje firme.",
                new[]
                {
                    CorePermissions.TenantsAssignedRead,
                    CorePermissions.TenantsAssignedWrite,
                    CorePermissions.AdminOwnUsersRead,
                    CorePermissions.AdminOwnUsersWrite,
                    CorePermissions.AdminRolesRead,
                    CorePermissions.PartnersAssignedRead,
                    CorePermissions.PartnersAssignedWrite,
                    CorePermissions.AccountsAssignedRead,
                    CorePermissions.AccountsAssignedWrite,
                    CorePermissions.RegulatoryAllRead,
                    CorePermissions.ModulesAssignedRead,
                    CorePermissions.McpUse
                }.Concat(moduleAssignedAll), ct);

            await EnsureRoleAsync(db, roleManager, SelfServiceRoleName,
                "Samostalni korisnik: upravlja isključivo svojim firmama, partnerima, kontnim planom i modulima.",
                new[]
                {
                    CorePermissions.TenantsAssignedRead,
                    CorePermissions.TenantsAssignedWrite,
                    CorePermissions.PartnersAssignedRead,
                    CorePermissions.PartnersAssignedWrite,
                    CorePermissions.AccountsAssignedRead,
                    CorePermissions.AccountsAssignedWrite,
                    CorePermissions.RegulatoryAllRead,
                    CorePermissions.ModulesAssignedRead,
                    CorePermissions.McpUse
                }.Concat(moduleAssignedAll), ct);

            await SeedConfiguredAdminAsync(userManager, configuration);

            // Postojećoj produkcijskoj firmi FIRMA (JIB 1234567890123) podrazumijevano odobri zajednički AI ako nema podešenja
            var existingOwnerTenant = await db.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Code == "FIRMA" && t.TaxIdJib == "1234567890123", ct);
            if (existingOwnerTenant is not null &&
                !await db.TenantAiSettings.AnyAsync(x => x.TenantId == existingOwnerTenant.Id, ct))
            {
                db.TenantAiSettings.Add(new TenantAiSetting
                {
                    TenantId = existingOwnerTenant.Id,
                    Provider = "Mock",
                    AllowSharedPlatformAi = true,
                    IsChatEnabled = true,
                    UpdatedAt = DateTimeOffset.UtcNow,
                    UpdatedByEmail = DefaultAdminEmail
                });
                await db.SaveChangesAsync(ct);
            }

            if (isDevelopment)
            {
                await SeedDevelopmentDemoTenantsAsync(db, ct);
            }
        }

        // 3. Pokreni migracije i seed za sve registrovane poslovne module
        var modules = sp.GetServices<IBizToolsModule>();
        foreach (var module in modules)
        {
            await module.MigrateAndSeedAsync(sp, ct);
        }
    }

    private static async Task EnsurePostgresDatabaseAndSchemaAsync(string connStr, CancellationToken ct)
    {
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connStr);
        var targetDb = builder.Database;

        if (!string.IsNullOrWhiteSpace(targetDb) &&
            !string.Equals(targetDb, "postgres", StringComparison.OrdinalIgnoreCase) &&
            targetDb.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
        {
            var postgresBuilder = new Npgsql.NpgsqlConnectionStringBuilder(connStr)
            {
                Database = "postgres",
                Pooling = false
            };

            try
            {
                await using var adminConn = new Npgsql.NpgsqlConnection(postgresBuilder.ConnectionString);
                await adminConn.OpenAsync(ct);

                await using var checkCmd = adminConn.CreateCommand();
                checkCmd.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name;";
                checkCmd.Parameters.AddWithValue("name", targetDb);
                var exists = await checkCmd.ExecuteScalarAsync(ct);

                if (exists is null)
                {
                    await using var createCmd = adminConn.CreateCommand();
                    createCmd.CommandText = $"CREATE DATABASE \"{targetDb}\";";
                    await createCmd.ExecuteNonQueryAsync(ct);
                }
            }
            catch (Npgsql.PostgresException ex) when (ex.SqlState == "42501")
            {
                // Korisnik nema pristup sistemskoj bazi postgres — nastavi ako baza već postoji
            }
        }

        await using var targetConn = new Npgsql.NpgsqlConnection(connStr);
        await targetConn.OpenAsync(ct);
        await using var schemaCmd = targetConn.CreateCommand();
        schemaCmd.CommandText = $"CREATE SCHEMA IF NOT EXISTS \"{CoreDbContext.Schema}\";";
        await schemaCmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task EnsurePostgresRlsAndGrantsAsync(CoreDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
            return;

        const string sql = """
            -- Omogući i FORSIRAJ Row-Level Security na svim tenant tabelama u shemi 'core'
            ALTER TABLE core.tenants ENABLE ROW LEVEL SECURITY;
            ALTER TABLE core.tenants FORCE ROW LEVEL SECURITY;

            ALTER TABLE core.tenant_module_entitlements ENABLE ROW LEVEL SECURITY;
            ALTER TABLE core.tenant_module_entitlements FORCE ROW LEVEL SECURITY;

            ALTER TABLE core.partners ENABLE ROW LEVEL SECURITY;
            ALTER TABLE core.partners FORCE ROW LEVEL SECURITY;

            ALTER TABLE core.partner_bank_accounts ENABLE ROW LEVEL SECURITY;
            ALTER TABLE core.partner_bank_accounts FORCE ROW LEVEL SECURITY;

            ALTER TABLE core.company_accounts ENABLE ROW LEVEL SECURITY;
            ALTER TABLE core.company_accounts FORCE ROW LEVEL SECURITY;

            ALTER TABLE core.tenant_ai_settings ENABLE ROW LEVEL SECURITY;
            ALTER TABLE core.tenant_ai_settings FORCE ROW LEVEL SECURITY;

            DO $$
            DECLARE
                tbl text;
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_policies
                    WHERE schemaname = 'core' AND tablename = 'tenants' AND policyname = 'tenants_rls_isolation'
                ) THEN
                    CREATE POLICY tenants_rls_isolation ON core.tenants
                        USING (
                            current_setting('app.all_tenants', true) = 'true'
                            OR "Id"::text = ANY (string_to_array(coalesce(current_setting('app.allowed_tenants', true), ''), ','))
                        )
                        WITH CHECK (
                            current_setting('app.all_tenants', true) = 'true'
                            OR "Id"::text = ANY (string_to_array(coalesce(current_setting('app.allowed_tenants', true), ''), ','))
                        );
                END IF;

                FOREACH tbl IN ARRAY ARRAY[
                    'tenant_module_entitlements',
                    'partners',
                    'partner_bank_accounts',
                    'company_accounts',
                    'tenant_ai_settings'
                ]
                LOOP
                    IF NOT EXISTS (
                        SELECT 1 FROM pg_policies
                        WHERE schemaname = 'core' AND tablename = tbl AND policyname = tbl || '_rls_isolation'
                    ) THEN
                        EXECUTE format(
                            'CREATE POLICY %I ON core.%I USING (current_setting(''app.all_tenants'', true) = ''true'' OR ("TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')) AND (coalesce(current_setting(''app.current_tenant_id'', true), '''') = '''' OR "TenantId"::text = current_setting(''app.current_tenant_id'', true)))) WITH CHECK (current_setting(''app.all_tenants'', true) = ''true'' OR "TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')))',
                            tbl || '_rls_isolation', tbl
                        );
                    END IF;
                END LOOP;

                -- Osiguraj prava non-superuser aplikacijske uloge biztools_app nad tabelama u shemi core
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'biztools_app') THEN
                    GRANT USAGE ON SCHEMA core TO biztools_app;
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA core TO biztools_app;
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA core TO biztools_app;
                END IF;
            END
            $$;
            """;

        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }

    private static async Task SeedChartOfAccountsTemplatesAsync(CoreDbContext db, CancellationToken ct)
    {
        // Službena sintetička konta za FBiH, RS i Brčko distrikt BiH (klase 0-8)
        var commonSynthetic = new (string Code, string Name, AccountNaturalSide Side, AccountCategory Cat)[]
        {
            ("010", "Ulaganja u razvoj i nematerijalna stalna sredstva", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("020", "Zemljište", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("022", "Građevinski objekti", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("023", "Postrojenja i oprema", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("029", "Ispravka vrijednosti stalnih materijalnih sredstava", AccountNaturalSide.Credit, AccountCategory.Asset),
            ("040", "Dugoročni finansijski plasmani", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("101", "Sirovine i materijal", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("110", "Proizvodnja u toku", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("120", "Gotovi proizvodi", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("132", "Trgovačka roba u skladištu", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("220", "Potraživanja za više plaćene poreze i doprinose", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("270", "PDV u primljenim fakturama (ulazni PDV)", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("280", "Aktivna vremenska razgraničenja (AVR)", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("300", "Osnovni kapital", AccountNaturalSide.Credit, AccountCategory.Equity),
            ("320", "Zakonske rezerve", AccountNaturalSide.Credit, AccountCategory.Equity),
            ("340", "Neraspoređena dobit ranijih godina", AccountNaturalSide.Credit, AccountCategory.Equity),
            ("350", "Gubitak ranijih godina", AccountNaturalSide.Debit, AccountCategory.Equity),
            ("400", "Dugoročna rezervisanja", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("414", "Dugoročni krediti u zemlji", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("422", "Kratkoročni krediti u zemlji", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("432", "Obaveze prema dobavljačima u zemlji", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("433", "Obaveze prema dobavljačima u inostranstvu", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("450", "Obaveze za neto plate i naknade plata", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("451", "Obaveze za porez na dohodak iz plata", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("452", "Obaveze za doprinose na i iz plata", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("470", "Obaveze za PDV po izdatim fakturama (izlazni PDV)", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("479", "Obaveze za PDV po razlici (uplata UIO)", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("481", "Obaveze za porez na dobit", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("490", "Pasivna vremenska razgraničenja (PVR)", AccountNaturalSide.Credit, AccountCategory.Liability),
            ("501", "Nabavna vrijednost prodate robe (COGS)", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("511", "Troškovi materijala za izradu", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("512", "Troškovi ostalog materijala", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("513", "Troškovi goriva i energije", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("520", "Troškovi bruto plata", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("521", "Troškovi doprinosa na teret poslodavca", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("529", "Ostali lični rashodi i naknade zaposlenima", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("530", "Troškovi proizvodnih i stručnih usluga", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("532", "Troškovi usluga održavanja", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("533", "Troškovi zakupnina", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("535", "Troškovi reklame i sponzorstava", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("539", "Troškovi ostalih usluga", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("540", "Troškovi amortizacije", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("550", "Troškovi neproizvodnih usluga", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("553", "Troškovi platnog prometa i bankarskih provizija", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("555", "Troškovi poreza, taksi i članarina", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("562", "Rashodi kamata", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("570", "Ostali rashodi", AccountNaturalSide.Debit, AccountCategory.Expense),
            ("600", "Prihodi od prodaje robe na domaćem tržištu", AccountNaturalSide.Credit, AccountCategory.Revenue),
            ("601", "Prihodi od prodaje robe na inostranom tržištu", AccountNaturalSide.Credit, AccountCategory.Revenue),
            ("610", "Prihodi od prodaje proizvoda i usluga na domaćem tržištu", AccountNaturalSide.Credit, AccountCategory.Revenue),
            ("611", "Prihodi od prodaje proizvoda i usluga na inostranom tržištu", AccountNaturalSide.Credit, AccountCategory.Revenue),
            ("650", "Prihodi od zakupnina i ostali poslovni prihodi", AccountNaturalSide.Credit, AccountCategory.Revenue),
            ("662", "Prihodi od kamata", AccountNaturalSide.Credit, AccountCategory.Revenue),
            ("670", "Ostali prihodi", AccountNaturalSide.Credit, AccountCategory.Revenue),
            ("700", "Otvaranje glavne knjige", AccountNaturalSide.Credit, AccountCategory.Equity),
            ("710", "Rashodi i prihodi (prenos rezultata)", AccountNaturalSide.Credit, AccountCategory.Equity),
            ("720", "Dobit ili gubitak tekuće godine", AccountNaturalSide.Credit, AccountCategory.Equity),
            ("880", "Vanbilansna aktiva", AccountNaturalSide.Debit, AccountCategory.OffBalance),
            ("890", "Vanbilansna pasiva", AccountNaturalSide.Credit, AccountCategory.OffBalance)
        };

        // Klasa 2 se razlikuje između FBiH/BD (20* gotovina, 21* kupci) i RS (20* kupci, 24* gotovina)
        var fbihAndBdClass2 = new (string Code, string Name, AccountNaturalSide Side, AccountCategory Cat)[]
        {
            ("200", "Blagajna", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("201", "Transakcijski računi u domaćoj valuti", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("205", "Devizni računi", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("211", "Potraživanja od kupaca u zemlji", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("212", "Potraživanja od kupaca u inostranstvu", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("219", "Ispravka vrijednosti potraživanja od kupaca", AccountNaturalSide.Credit, AccountCategory.Asset)
        };

        var rsClass2 = new (string Code, string Name, AccountNaturalSide Side, AccountCategory Cat)[]
        {
            ("201", "Potraživanja od kupaca u zemlji", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("202", "Potraživanja od kupaca u inostranstvu", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("209", "Ispravka vrijednosti potraživanja od kupaca", AccountNaturalSide.Credit, AccountCategory.Asset),
            ("240", "Blagajna", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("241", "Tekući (poslovni) računi u domaćoj valuti", AccountNaturalSide.Debit, AccountCategory.Asset),
            ("244", "Devizni računi", AccountNaturalSide.Debit, AccountCategory.Asset)
        };

        if (await db.ChartOfAccountsTemplates.AnyAsync(ct))
        {
            // Idempotentna korekcija starijih RS šablona koji su naslijedili FBiH klasu 2 (200 Blagajna / 211 Kupci)
            var legacyRs = await db.ChartOfAccountsTemplates
                .Where(t => t.Jurisdiction == Jurisdiction.RS && t.IsSystem &&
                            (t.AccountCode == "200" || t.AccountCode == "201" || t.AccountCode == "205" ||
                             t.AccountCode == "211" || t.AccountCode == "212" || t.AccountCode == "219"))
                .ToListAsync(ct);

            var hasLegacyFbihClass2InRs = legacyRs.Any(t => t.AccountCode == "200" && t.Name == "Blagajna");
            if (hasLegacyFbihClass2InRs)
            {
                db.ChartOfAccountsTemplates.RemoveRange(legacyRs);
                var existingRsCodes = (await db.ChartOfAccountsTemplates
                    .Where(t => t.Jurisdiction == Jurisdiction.RS)
                    .Select(t => t.AccountCode)
                    .ToListAsync(ct))
                    .Except(legacyRs.Select(x => x.AccountCode))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var (code, name, side, cat) in rsClass2)
                {
                    if (!existingRsCodes.Contains(code))
                    {
                        db.ChartOfAccountsTemplates.Add(new ChartOfAccountsTemplate
                        {
                            Jurisdiction = Jurisdiction.RS,
                            AccountCode = code,
                            Name = name,
                            ClassDigit = code[0] - '0',
                            GroupCode = code[..2],
                            NaturalSide = side,
                            Category = cat,
                            IsSystem = true
                        });
                    }
                }
                await db.SaveChangesAsync(ct);
            }
            return;
        }

        var jurisdictions = new[] { Jurisdiction.FBiH, Jurisdiction.RS, Jurisdiction.BrckoDistrikt };
        foreach (var j in jurisdictions)
        {
            var specific = j == Jurisdiction.RS ? rsClass2 : fbihAndBdClass2;
            foreach (var (code, name, side, cat) in commonSynthetic.Concat(specific))
            {
                db.ChartOfAccountsTemplates.Add(new ChartOfAccountsTemplate
                {
                    Jurisdiction = j,
                    AccountCode = code,
                    Name = name,
                    ClassDigit = code[0] - '0',
                    GroupCode = code[..2],
                    NaturalSide = side,
                    Category = cat,
                    IsSystem = true
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedRegulatoryRatesAsync(CoreDbContext db, CancellationToken ct)
    {
        if (await db.RegulatoryRates.AnyAsync(ct))
            return;

        db.RegulatoryRates.AddRange(
            // Zakonske stope zatezne kamate — Federacija BiH
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.FBiH,
                Category = RegulatoryRateCategory.StatutoryInterest,
                Code = "ZATEZNA_KAMATA_FBIH",
                Name = "Zakonska zatezna kamata FBiH (raniji period)",
                EffectiveFrom = new DateOnly(2004, 6, 16),
                EffectiveTo = new DateOnly(2020, 2, 26),
                RatePct = 12.000000m,
                LegalBasis = "Zakon o visini stope zatezne kamate FBiH (Sl. novine FBiH 27/01, 51/01, 101/16)",
                IsSystem = true
            },
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.FBiH,
                Category = RegulatoryRateCategory.StatutoryInterest,
                Code = "ZATEZNA_KAMATA_FBIH",
                Name = "Zakonska zatezna kamata FBiH",
                EffectiveFrom = new DateOnly(2020, 2, 27),
                EffectiveTo = null,
                RatePct = 10.000000m,
                LegalBasis = "Zakon o visini stope zatezne kamate FBiH (Sl. novine FBiH 18/20)",
                IsSystem = true
            },
            // Zakonske stope zatezne kamate — Republika Srpska
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.RS,
                Category = RegulatoryRateCategory.StatutoryInterest,
                Code = "ZATEZNA_KAMATA_RS",
                Name = "Zakonska zatezna kamata RS (raniji period)",
                EffectiveFrom = new DateOnly(2010, 1, 1),
                EffectiveTo = new DateOnly(2021, 12, 31),
                RatePct = 12.000000m,
                LegalBasis = "Zakon o visini stope zatezne kamate RS (raniji period)",
                IsSystem = true
            },
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.RS,
                Category = RegulatoryRateCategory.StatutoryInterest,
                Code = "ZATEZNA_KAMATA_RS",
                Name = "Zakonska zatezna kamata RS (2022–2023)",
                EffectiveFrom = new DateOnly(2022, 1, 1),
                EffectiveTo = new DateOnly(2023, 12, 31),
                RatePct = 8.000000m,
                LegalBasis = "Zakon o visini stope zatezne kamate RS (Sl. glasnik RS 109/21 — bazna stopa + 8%)",
                IsSystem = true
            },
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.RS,
                Category = RegulatoryRateCategory.StatutoryInterest,
                Code = "ZATEZNA_KAMATA_RS",
                Name = "Zakonska zatezna kamata RS (aktuelna referentna)",
                EffectiveFrom = new DateOnly(2024, 1, 1),
                EffectiveTo = null,
                RatePct = 10.000000m,
                LegalBasis = "Zakon o visini stope zatezne kamate RS (aktuelna referentna stopa — uredljivo u šifarniku)",
                IsSystem = true
            },
            // Zakonske stope zatezne kamate — Brčko distrikt BiH
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.BrckoDistrikt,
                Category = RegulatoryRateCategory.StatutoryInterest,
                Code = "ZATEZNA_KAMATA_BD",
                Name = "Zakonska zatezna kamata Brčko distrikt (raniji period)",
                EffectiveFrom = new DateOnly(2004, 1, 1),
                EffectiveTo = new DateOnly(2020, 12, 31),
                RatePct = 12.000000m,
                LegalBasis = "Zakon o visini stope zatezne kamate Brčko distrikta BiH (raniji period)",
                IsSystem = true
            },
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.BrckoDistrikt,
                Category = RegulatoryRateCategory.StatutoryInterest,
                Code = "ZATEZNA_KAMATA_BD",
                Name = "Zakonska zatezna kamata Brčko distrikt",
                EffectiveFrom = new DateOnly(2021, 1, 1),
                EffectiveTo = null,
                RatePct = 10.000000m,
                LegalBasis = "Zakon o visini stope zatezne kamate Brčko distrikta BiH",
                IsSystem = true
            },
            // Jedinstvena stopa PDV-a u BiH (17%)
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.FBiH,
                Category = RegulatoryRateCategory.Vat,
                Code = "PDV_STANDARD",
                Name = "Opća stopa PDV-a u BiH",
                EffectiveFrom = new DateOnly(2006, 1, 1),
                EffectiveTo = null,
                RatePct = 17.000000m,
                LegalBasis = "Zakon o porezu na dodatu vrijednost BiH (Sl. glasnik BiH 9/05)",
                IsSystem = true
            },
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.RS,
                Category = RegulatoryRateCategory.Vat,
                Code = "PDV_STANDARD",
                Name = "Opća stopa PDV-a u BiH",
                EffectiveFrom = new DateOnly(2006, 1, 1),
                EffectiveTo = null,
                RatePct = 17.000000m,
                LegalBasis = "Zakon o porezu na dodatu vrijednost BiH (Sl. glasnik BiH 9/05)",
                IsSystem = true
            },
            new RegulatoryRate
            {
                Jurisdiction = Jurisdiction.BrckoDistrikt,
                Category = RegulatoryRateCategory.Vat,
                Code = "PDV_STANDARD",
                Name = "Opća stopa PDV-a u BiH",
                EffectiveFrom = new DateOnly(2006, 1, 1),
                EffectiveTo = null,
                RatePct = 17.000000m,
                LegalBasis = "Zakon o porezu na dodatu vrijednost BiH (Sl. glasnik BiH 9/05)",
                IsSystem = true
            }
        );

        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedPublicHolidaysAsync(CoreDbContext db, CancellationToken ct)
    {
        if (await db.PublicHolidays.AnyAsync(ct))
            return;

        var years = new[] { 2025, 2026, 2027 };
        foreach (var year in years)
        {
            db.PublicHolidays.AddRange(
                new PublicHoliday { Date = new DateOnly(year, 1, 1), Name = "Nova godina", Jurisdiction = null, IsSystem = true },
                new PublicHoliday { Date = new DateOnly(year, 1, 2), Name = "Nova godina (drugi dan)", Jurisdiction = null, IsSystem = true },
                new PublicHoliday { Date = new DateOnly(year, 3, 1), Name = "Dan nezavisnosti BiH", Jurisdiction = Jurisdiction.FBiH, IsSystem = true },
                new PublicHoliday { Date = new DateOnly(year, 3, 8), Name = "Dan uspostavljanja Brčko distrikta BiH", Jurisdiction = Jurisdiction.BrckoDistrikt, IsSystem = true },
                new PublicHoliday { Date = new DateOnly(year, 5, 1), Name = "Međunarodni praznik rada", Jurisdiction = null, IsSystem = true },
                new PublicHoliday { Date = new DateOnly(year, 5, 2), Name = "Međunarodni praznik rada (drugi dan)", Jurisdiction = null, IsSystem = true },
                new PublicHoliday { Date = new DateOnly(year, 5, 9), Name = "Dan pobjede nad fašizmom", Jurisdiction = Jurisdiction.RS, IsSystem = true },
                new PublicHoliday { Date = new DateOnly(year, 11, 21), Name = "Dan uspostavljanja Općeg okvirnog sporazuma za mir u BiH", Jurisdiction = Jurisdiction.RS, IsSystem = true },
                new PublicHoliday { Date = new DateOnly(year, 11, 25), Name = "Dan državnosti BiH", Jurisdiction = Jurisdiction.FBiH, IsSystem = true }
            );
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task EnsureRoleAsync(
        CoreDbContext db,
        RoleManager<AppRole> roleManager,
        string name,
        string description,
        IEnumerable<string> permissions,
        CancellationToken ct)
    {
        var role = await roleManager.FindByNameAsync(name);
        if (role is null)
        {
            role = new AppRole
            {
                Name = name,
                Description = description,
                IsSystem = true
            };
            var result = await roleManager.CreateAsync(role);
            if (!result.Succeeded)
                throw new InvalidOperationException($"Kreiranje role '{name}' nije uspjelo: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }

        var existing = await db.RolePermissions
            .Where(rp => rp.RoleId == role.Id)
            .Select(rp => rp.Permission)
            .ToListAsync(ct);
        var existingSet = existing.ToHashSet(StringComparer.Ordinal);

        var added = false;
        foreach (var perm in permissions.Distinct(StringComparer.Ordinal))
        {
            if (existingSet.Add(perm))
            {
                db.RolePermissions.Add(new RolePermission { RoleId = role.Id, Permission = perm });
                added = true;
            }
        }

        if (added)
            await db.SaveChangesAsync(ct);
    }

    private static async Task SeedConfiguredAdminAsync(
        UserManager<AppUser> userManager,
        IConfiguration configuration)
    {
        var configuredEmail = configuration["Seed:AdminEmail"]?.Trim();
        var email = string.IsNullOrWhiteSpace(configuredEmail) ? DefaultAdminEmail : configuredEmail;
        var password = configuration["Seed:AdminPassword"];

        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null)
        {
            if (!await userManager.IsInRoleAsync(existing, AdminRoleName))
                await userManager.AddToRoleAsync(existing, AdminRoleName);

            if (await userManager.IsInRoleAsync(existing, SelfServiceRoleName))
                await userManager.RemoveFromRoleAsync(existing, SelfServiceRoleName);

            var changed = false;
            if (!existing.IsActive) { existing.IsActive = true; changed = true; }
            if (existing.MaxTenantsAllowed < 100) { existing.MaxTenantsAllowed = 100; changed = true; }
            if (changed) await userManager.UpdateAsync(existing);
            return;
        }

        if (string.IsNullOrWhiteSpace(password))
            return;

        var fullName = configuration["Seed:AdminFullName"];
        var admin = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = string.IsNullOrWhiteSpace(fullName) ? "Administrator sistema" : fullName.Trim(),
            IsActive = true,
            MustChangePassword = true,
            IsLinkedToProfile = true,
            MaxTenantsAllowed = 100
        };

        var created = await userManager.CreateAsync(admin, password);
        if (!created.Succeeded)
            throw new InvalidOperationException($"Kreiranje administratora nije uspjelo: {string.Join(", ", created.Errors.Select(e => e.Description))}");

        var roleResult = await userManager.AddToRoleAsync(admin, AdminRoleName);
        if (!roleResult.Succeeded)
            throw new InvalidOperationException($"Dodjela role '{AdminRoleName}' administratoru nije uspjela.");
    }

    private static async Task SeedDevelopmentDemoTenantsAsync(CoreDbContext db, CancellationToken ct)
    {
        if (await db.Tenants.AnyAsync(ct))
            return;

        var alfa = new Tenant
        {
            Code = "ALFA",
            Name = "Firma Alfa d.o.o.",
            TaxIdJib = "4200000000001",
            Jurisdiction = Jurisdiction.FBiH,
            SizeCategory = EntitySizeCategory.Medium,
            IsVatPayer = true,
            Currency = "BAM",
            Address = "Poslovna zona 1",
            City = "Sarajevo",
            IsActive = true
        };

        db.Tenants.Add(alfa);

        var templates = await db.ChartOfAccountsTemplates
            .AsNoTracking()
            .Where(t => t.Jurisdiction == Jurisdiction.FBiH)
            .ToListAsync(ct);

        foreach (var tpl in templates)
        {
            db.CompanyAccounts.Add(new CompanyAccount
            {
                TenantId = alfa.Id,
                Code = tpl.AccountCode,
                Name = tpl.Name,
                ClassDigit = tpl.ClassDigit,
                GroupCode = tpl.GroupCode,
                ParentCode = tpl.AccountCode.Length > 2 ? tpl.AccountCode[..2] : null,
                NaturalSide = tpl.NaturalSide,
                Category = tpl.Category,
                IsSynthetic = true,
                IsFromTemplate = true,
                IsActive = true
            });
        }

        db.Partners.AddRange(
            new Partner
            {
                TenantId = alfa.Id,
                Code = "P-0001",
                Name = "Primjer Kupac d.o.o.",
                TaxIdJib = "4201000000001",
                VatNumber = "201000000001",
                IsCustomer = true,
                City = "Tuzla",
                Country = "BiH",
                DefaultPaymentTermsDays = 30
            },
            new Partner
            {
                TenantId = alfa.Id,
                Code = "P-0002",
                Name = "Primjer Dobavljač d.o.o.",
                TaxIdJib = "4201000000002",
                VatNumber = "201000000002",
                IsSupplier = true,
                City = "Mostar",
                Country = "BiH",
                DefaultPaymentTermsDays = 45
            }
        );

        await db.SaveChangesAsync(ct);
    }
}
