using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Overflow.ChatService.Data;
using Testcontainers.PostgreSql;

namespace Overflow.IntegrationTests;

/// <summary>Runs the SQL of <c>k8s/scripts/db-roles.sh</c> against a real PostgreSQL that looks like the shared one.</summary>
public sealed class DatabaseRolesTests : IAsyncLifetime
{
    private const string Password = "0123456789abcdef0123456789abcdef";
    private const string ModelsDb = "shared_chat_models";

    private static readonly string[] Environments = ["staging", "production"];

    // Every object kind the script has to hand over, beyond what the EF migrations create.
    private const string ExtraObjects = """
        CREATE SCHEMA extra;
        CREATE TABLE extra.items (id serial PRIMARY KEY, n int GENERATED ALWAYS AS IDENTITY);
        CREATE SEQUENCE extra.loose_seq;
        CREATE VIEW extra.items_view AS SELECT id FROM extra.items;
        CREATE MATERIALIZED VIEW extra.items_count AS SELECT count(*) FROM extra.items;
        CREATE TYPE extra.mood AS ENUM ('ok');
        CREATE TYPE extra.pair AS (a int, b int);
        CREATE DOMAIN extra.positive AS int CHECK (VALUE > 0);
        CREATE FUNCTION extra.one() RETURNS int LANGUAGE sql AS 'SELECT 1';
        CREATE PROCEDURE extra.noop() LANGUAGE sql AS 'SELECT 1';
        """;

    private PostgreSqlContainer _postgres = null!;

    public async Task InitializeAsync()
    {
        _postgres = new PostgreSqlBuilder("postgres:18-alpine").WithUsername("postgres").Build();
        await _postgres.StartAsync();

        foreach (var env in Environments)
        foreach (var kind in new[] { "profiles", "stats", "chats", "estimations" })
        {
            await Execute(Superuser("postgres"), $"CREATE DATABASE {env}_{kind}");
            await Execute(Superuser($"{env}_{kind}"), ExtraObjects);
        }

        await Execute(Superuser("postgres"), $"CREATE DATABASE {ModelsDb}");
        await Migrate(new ChatDbContext(Options<ChatDbContext>(Superuser("staging_chats"))));
        await Migrate(new ModelsDbContext(Options<ModelsDbContext>(Superuser(ModelsDb))));
    }

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task Apply_HandsEveryExistingObjectToTheEnvironmentRole()
    {
        await RunScript("staging", "apply");
        await RunScript("staging", "apply"); // safe to run again

        Assert.Equal(0, await ForeignObjects("staging_chats", "overflow_staging"));
        Assert.Equal(0, await ForeignObjects("staging_stats", "overflow_staging"));
        Assert.Equal(0, await ForeignObjects(ModelsDb, "overflow_models"));

        var chats = Role("staging", "staging_chats");
        await Migrate(new ChatDbContext(Options<ChatDbContext>(chats)));
        await Execute(chats, """
            INSERT INTO extra.items DEFAULT VALUES;
            ALTER TABLE extra.items ADD COLUMN note text;
            REFRESH MATERIALIZED VIEW extra.items_count;
            ALTER TYPE extra.mood ADD VALUE 'fine';
            CREATE OR REPLACE FUNCTION extra.one() RETURNS int LANGUAGE sql AS 'SELECT 2';
            CREATE SCHEMA added_later;
            CREATE TABLE public.added_later (id int);
            """);
    }

    [Fact]
    public async Task Apply_GivesNoServerPrivilegesAndNoAccessToTheOtherEnvironment()
    {
        await RunScript("staging", "apply");
        await RunScript("production", "apply");

        var staging = Role("staging", "staging_chats");
        Assert.Equal(false, await Scalar(staging,
            "SELECT rolsuper OR rolcreatedb OR rolcreaterole FROM pg_roles WHERE rolname = current_user"));
        await AssertDenied(Role("staging", "production_chats"), "SELECT 1");
        await AssertDenied(Role("production", "staging_profiles"), "SELECT 1");
        await AssertDenied(staging, "CREATE DATABASE nope");

        // StatsService looks itself up in the maintenance database at startup.
        Assert.Equal(1, await Scalar(Role("staging", "postgres"), "SELECT 1 FROM pg_database WHERE datname = 'staging_stats'"));
    }

    [Fact]
    public async Task SharedModelCatalog_IsUsableByBothEnvironments_WhicheverMigratesFirst()
    {
        await RunScript("staging", "apply");

        // Production still on the superuser adds a table: staging must be able to use it.
        await Execute(Superuser(ModelsDb), "CREATE TABLE added_by_superuser (id serial)");
        await Execute(Role("staging", ModelsDb), "INSERT INTO added_by_superuser DEFAULT VALUES");

        await RunScript("production", "apply");
        await Execute(Role("staging", ModelsDb), "CREATE TABLE added_by_staging (id serial)");
        await Execute(Role("production", ModelsDb), "ALTER TABLE added_by_staging ADD COLUMN note text");
        await Execute(Role("production", ModelsDb), "ALTER TABLE chat_models ADD COLUMN probe text");
        await Migrate(new ModelsDbContext(Options<ModelsDbContext>(Role("production", ModelsDb))));
    }

    [Fact]
    public async Task Rollback_ReturnsTheDatabasesToTheSuperuser()
    {
        await RunScript("staging", "apply");
        await Execute(Role("staging", "staging_chats"), "CREATE TABLE public.written_by_role (id serial)");

        await RunScript("staging", "rollback");

        Assert.Equal(0, await ForeignObjects("staging_chats", "postgres"));
        Assert.Equal("postgres", await Scalar(Superuser("postgres"),
            "SELECT pg_get_userbyid(datdba)::text FROM pg_database WHERE datname = 'staging_chats'"));
        await Execute(Superuser("staging_chats"), "INSERT INTO public.written_by_role DEFAULT VALUES");
    }

    private static async Task AssertDenied(string connectionString, string sql)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => Execute(connectionString, sql));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    private Task<object?> ForeignObjects(string database, string owner) => Scalar(Superuser(database), $"""
        SELECT count(*)::int FROM (
            SELECT relowner AS owner, relnamespace AS ns FROM pg_class
            UNION ALL SELECT proowner, pronamespace FROM pg_proc
            UNION ALL SELECT typowner, typnamespace FROM pg_type
            UNION ALL SELECT nspowner, oid FROM pg_namespace WHERE nspname <> 'public'
        ) o JOIN pg_namespace n ON n.oid = o.ns
        WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema' AND pg_get_userbyid(o.owner) <> '{owner}'
        """);

    private async Task RunScript(string environment, string action)
    {
        var start = new ProcessStartInfo("bash") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { ScriptPath(), environment, action, "--print" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var sql = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);

        await _postgres.CopyAsync(System.Text.Encoding.UTF8.GetBytes($"\\set role_password '{Password}'\n{sql}"), "/tmp/roles.sql");
        var result = await _postgres.ExecAsync(
            ["psql", "-X", "-q", "-o", "/dev/null", "-U", "postgres", "-d", "postgres", "-v", "ON_ERROR_STOP=1", "-f", "/tmp/roles.sql"]);
        Assert.True(result.ExitCode == 0, result.Stderr);
    }

    private static string ScriptPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Overflow.slnx")))
            directory = directory.Parent;
        return Path.Combine(directory!.FullName, "k8s", "scripts", "db-roles.sh");
    }

    private string Superuser(string database) =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database, Pooling = false }.ToString();

    private string Role(string environment, string database) =>
        new NpgsqlConnectionStringBuilder(Superuser(database)) { Username = $"overflow_{environment}", Password = Password }.ToString();

    private static DbContextOptions<TContext> Options<TContext>(string connectionString) where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>().UseNpgsql(connectionString).Options;

    private static async Task Migrate(DbContext context)
    {
        await using (context)
            await context.Database.MigrateAsync();
    }

    private static async Task Execute(string connectionString, string sql) => await Scalar(connectionString, sql);

    private static async Task<object?> Scalar(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }
}
