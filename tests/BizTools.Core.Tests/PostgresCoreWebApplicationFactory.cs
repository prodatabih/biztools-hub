using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace BizTools.Core.Tests;

/// <summary>
/// Dijeljena testna fabrika nad stvarnom PostgreSQL 16 bazom podataka.
/// Kreira izolovanu testnu bazu i non-superuser ulogu 'biztools_app' kako bi PostgreSQL FORCE RLS bio stvarno testiran.
/// </summary>
public sealed class PostgresCoreWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _adminBaseConn;
    private readonly string _testDbName = $"biztools_core_test_{Guid.NewGuid():N}"[..32];

    public string AdminConnectionString { get; }
    public string AppConnectionString { get; }

    public PostgresCoreWebApplicationFactory()
    {
        _adminBaseConn = Environment.GetEnvironmentVariable("BIZTOOLS_TEST_ADMIN_CONN")
            ?? "Host=localhost;Port=5432;Database=postgres;Username=biztools_admin;Password=biztools_dev_password";

        var adminBuilder = new NpgsqlConnectionStringBuilder(_adminBaseConn) { Database = _testDbName };
        AdminConnectionString = adminBuilder.ConnectionString;

        var appBuilder = new NpgsqlConnectionStringBuilder(_adminBaseConn)
        {
            Database = _testDbName,
            Username = "biztools_app",
            Password = "biztools_app_password"
        };
        AppConnectionString = appBuilder.ConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = AppConnectionString,
                ["ConnectionStrings:MigrationConnection"] = AdminConnectionString,
                ["Seed:AdminEmail"] = "admin@biztools.ba",
                ["Seed:AdminPassword"] = "AdminTest123!",
                ["Startup:SkipMigrationAndSeed"] = "false",
                ["Ai:Provider"] = "Mock"
            });
        });
    }

    public async Task InitializeAsync()
    {
        var ddlConn = new NpgsqlConnectionStringBuilder(_adminBaseConn) { Pooling = false, CommandTimeout = 60 }.ConnectionString;
        await using var conn = new NpgsqlConnection(ddlConn);
        await conn.OpenAsync();

        // Osiguraj non-superuser ulogu biztools_app (bitno za GitHub Actions CI gdje init.sql nije montiran)
        await using (var roleCmd = conn.CreateCommand())
        {
            roleCmd.CommandTimeout = 60;
            roleCmd.CommandText = """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'biztools_app') THEN
                        CREATE ROLE biztools_app LOGIN PASSWORD 'biztools_app_password' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
                    END IF;
                EXCEPTION WHEN duplicate_object OR unique_violation THEN
                    NULL;
                END
                $$;
                """;
            await roleCmd.ExecuteNonQueryAsync();
        }

        await using (var dbCmd = conn.CreateCommand())
        {
            dbCmd.CommandTimeout = 60;
            dbCmd.CommandText = $"CREATE DATABASE \"{_testDbName}\" OWNER biztools_admin;";
            await dbCmd.ExecuteNonQueryAsync();
        }

        await using var targetConn = new NpgsqlConnection(AdminConnectionString);
        await targetConn.OpenAsync();
        await using (var grantCmd = targetConn.CreateCommand())
        {
            grantCmd.CommandText = $"""
                CREATE SCHEMA IF NOT EXISTS core;
                GRANT CONNECT ON DATABASE "{_testDbName}" TO biztools_app;
                GRANT USAGE ON SCHEMA core TO biztools_app;
                """;
            await grantCmd.ExecuteNonQueryAsync();
        }
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();

        try
        {
            await using var conn = new NpgsqlConnection(_adminBaseConn);
            await conn.OpenAsync();
            await using var termCmd = conn.CreateCommand();
            termCmd.CommandText = $"""
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = '{_testDbName}' AND pid <> pg_backend_pid();
                DROP DATABASE IF EXISTS "{_testDbName}";
                """;
            await termCmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // Ignoriši grešku čišćenja test baze na kraju testova
        }
    }
}

[CollectionDefinition("PostgresCore")]
public sealed class PostgresCoreCollection : ICollectionFixture<PostgresCoreWebApplicationFactory>;
