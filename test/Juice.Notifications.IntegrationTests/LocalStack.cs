using System.Net.Http.Json;
using System.Text.Json;
using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Juice.Notifications.Data.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// The running <c>deploy/local</c> stack: its generated secrets, scratch databases on its PostgreSQL, and Keycloak tokens. Tests call
    /// <see cref="RequireAvailable"/> first and are skipped when the stack isn't up.
    /// </summary>
    public static class LocalStack
    {
        /// <summary>The issuer tokens carry: the shared Keycloak's (dev-infra), as PUBLIC_HOST in deploy/local/.env names it (KC_HOSTNAME).</summary>
        public static string KeycloakRealm => $"http://{Env.Value.GetValueOrDefault("PUBLIC_HOST", "localhost")}:8080/realms/juice";

        private static readonly Lazy<Dictionary<string, string>> Env = new(() =>
        {
            var folder = ResolveDeployFolder(AppContext.BaseDirectory, Environment.GetEnvironmentVariable, GitCommonDir);
            return folder is null ? [] : File.ReadAllLines(Path.Combine(folder, ".env")).Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith('#') && l.Contains('='))
                .Select(l => l.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);
        });

        /// <summary>Names the folder to use for <c>deploy/local</c> (with <c>.env</c> and <c>secrets/</c>) instead of the checkout's own one.</summary>
        public const string DeployFolderVariable = "JUICE_LOCAL_DEPLOY_NOTIFICATIONS";

        /// <summary>
        /// The <c>deploy/local</c> folder that holds <c>.env</c>: the checkout's own, else the folder <see cref="DeployFolderVariable"/> names,
        /// else the main worktree's (so a new git worktree needs no copies). Null when none has one, as before.
        /// </summary>
        public static string? ResolveDeployFolder(string startDir, Func<string, string?> getVariable, Func<string, string?> gitCommonDir)
        {
            static bool Has(string? folder) => !string.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder, ".env"));

            for (var dir = new DirectoryInfo(startDir); dir is not null; dir = dir.Parent)
            {
                var own = Path.Combine(dir.FullName, "deploy", "local");
                if (Has(own))
                {
                    return own;
                }
            }
            var named = getVariable(DeployFolderVariable);
            if (Has(named))
            {
                return named;
            }
            var common = gitCommonDir(startDir);
            if (!string.IsNullOrWhiteSpace(common))
            {
                // The main worktree's checkout holds the .git folder the worktrees share.
                var main = Path.GetDirectoryName(Path.GetFullPath(common).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                var candidate = main is null ? null : Path.Combine(main, "deploy", "local");
                if (Has(candidate))
                {
                    return candidate;
                }
            }
            return null;
        }

        private static string? GitCommonDir(string startDir)
        {
            try
            {
                var info = new System.Diagnostics.ProcessStartInfo("git", "rev-parse --path-format=absolute --git-common-dir")
                {
                    WorkingDirectory = startDir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                };
                using var process = System.Diagnostics.Process.Start(info);
                var output = process?.StandardOutput.ReadToEnd().Trim();
                process?.WaitForExit(5000);
                return process?.ExitCode == 0 ? output : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The environment variable that picks the database the tests run on: <c>PostgreSQL</c> (the default) or <c>SqlServer</c>.</summary>
        public const string ProviderVariable = "JUICE_NOTIFICATIONS_TEST_PROVIDER";

        /// <summary>The database this run is on.</summary>
        public static INotificationsDatabase Database { get; } = SelectDatabase();

        public static bool IsSqlServer => Database.Name == SqlServerNotificationsDatabase.Instance.Name;

        private static INotificationsDatabase SelectDatabase()
        {
            var name = Environment.GetEnvironmentVariable(ProviderVariable);
            return string.IsNullOrWhiteSpace(name) ? PostgresNotificationsDatabase.Instance
                : NotificationsDatabaseChoice.Resolve(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Provider"] = name }).Build(),
                    PostgresNotificationsDatabase.Instance, SqlServerNotificationsDatabase.Instance);
        }

        /// <summary>Skips the calling test on SQL Server: it is PostgreSQL by nature (a PostgreSQL migration upgrade, Npgsql, <c>pg_*</c> views, <c>xmin</c>).</summary>
        public static void RequirePostgres(string reason, [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerMemberName] string test = "")
        {
            RequireAvailable(file, test);
            if (IsSqlServer)
            {
                Assert.Skip("PostgreSQL only: " + reason);
            }
        }

        /// <summary>Skips the calling test on PostgreSQL: it is about SQL Server.</summary>
        public static void RequireSqlServer([System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerMemberName] string test = "")
        {
            RequireAvailable(file, test);
            if (!IsSqlServer)
            {
                Assert.Skip("SQL Server only (" + ProviderVariable + "=SqlServer).");
            }
        }

        private static readonly Lazy<bool> Up = new(() =>
        {
            try
            {
                if (IsSqlServer)
                {
                    using var sql = new SqlConnection(ServerConnectionString("master"));
                    sql.Open();
                    return true;
                }
                if (!Env.Value.ContainsKey("POSTGRES_PASSWORD"))
                {
                    return false;
                }
                using var connection = new NpgsqlConnection(ServerConnectionString("notifications"));
                connection.Open();
                return true;
            }
            catch (Exception ex) when (ex is NpgsqlException or SqlException or KeyNotFoundException)
            {
                return false;
            }
        });

        /// <summary>Whether the stack is up. Fixtures check this and do nothing when it isn't: xunit v3 reports a skip thrown from a fixture as a failure.</summary>
        public static bool Available => Up.Value;

        /// <summary>
        /// <see cref="Available"/> for the calling class: false on SQL Server for a class that is PostgreSQL by nature (<see cref="PostgresOnly"/>), so its
        /// fixture builds nothing (a host's Npgsql context on a SQL Server connection string) and each test is skipped with the reason.
        /// </summary>
        public static bool UsableHere([System.Runtime.CompilerServices.CallerFilePath] string file = "")
            => Up.Value && !(IsSqlServer && PostgresOnly.ContainsKey(Path.GetFileNameWithoutExtension(file)));

        /// <summary>Skips the calling test when the stack isn't up. Call it first in every test, never from a fixture.</summary>
        public static void RequireAvailable([System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerMemberName] string test = "")
        {
            if (!Up.Value)
            {
                Assert.Skip("The local stack isn't up: deploy/local/scripts/init.sh, then docker compose up -d --wait.");
            }
            if (IsSqlServer && PostgresOnlyReason(Path.GetFileNameWithoutExtension(file), test) is { } reason)
            {
                Assert.Skip("PostgreSQL only: " + reason);
            }
        }

        /// <summary>
        /// Why a test is PostgreSQL by nature (the spec's <c>RequirePostgres("reason")</c>), by test class (the file's name) or by class and test
        /// (<c>Class.Test</c>): it is skipped on SQL Server, with the reason. Everything not listed runs on both. QA lists these.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> PostgresOnly = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // The embedded host's own DbContext, tables and DDL in these are Npgsql's (uuid, text, CREATE SCHEMA IF NOT EXISTS); the embedded host
            // on SQL Server is covered by EmbeddedSqlServerTests.
            ["EmbeddedHostTests"] = "the host's own tables and context are PostgreSQL's (Npgsql, uuid DDL)",
            ["EmbeddedAdminTests"] = "the host's own tables and context are PostgreSQL's (Npgsql, uuid DDL)",
            ["EmbeddedInboxTests"] = "the host's own context is Npgsql's",
            ["EmbeddedOccurredAtTests"] = "the host's own tables and context are PostgreSQL's (Npgsql, uuid DDL)",
            ["EmbeddedProvisioningGuardTests"] = "counts tables through information_schema over Npgsql",
            ["CoexistenceTests"] = "a host's own PostgreSQL context beside the pipeline's",
            // Upgrade paths from a PostgreSQL migration to the next: SQL Server has one baseline migration and no deployments.
            ["HoldsAndDryRunMigrationTests"] = "migrates a PostgreSQL database back to an earlier migration (Npgsql)",
            ["RecipientDryStampMigrationTests"] = "migrates a PostgreSQL database back to an earlier migration (PostgreSQL migration ids)",
        };

        private static string? PostgresOnlyReason(string cls, string test)
            => PostgresOnly.TryGetValue(cls + "." + test, out var one) ? one : PostgresOnly.GetValueOrDefault(cls);

        private static readonly Lazy<bool> RedisUp = new(() =>
        {
            try
            {
                using var tcp = new System.Net.Sockets.TcpClient();
                return tcp.ConnectAsync("127.0.0.1", RedisPort).Wait(TimeSpan.FromSeconds(2)) && tcp.Connected;
            }
            catch (Exception)
            {
                return false;
            }
        });

        public const int RedisPort = 6380;

        /// <summary>The stack's Redis, for the inbox hub's backplane (phase-2-plan M15).</summary>
        public static string Redis => $"127.0.0.1:{RedisPort}";

        /// <summary>Skips the calling test when the stack or its Redis isn't up (a stack created before M15 has none: docker compose up -d --wait).</summary>
        public static void RequireRedis([System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerMemberName] string test = "")
        {
            RequireAvailable(file, test);
            if (!RedisUp.Value)
            {
                Assert.Skip("The local stack has no Redis on " + Redis + ": docker compose up -d --wait.");
            }
        }

        /// <summary>A secret of the stack: the process's environment first (a run that has no <c>.env</c> entry for it), then <c>.env</c>.</summary>
        public static string Secret(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } fromEnvironment ? fromEnvironment : Env.Value[name];

        public const int SqlServerPort = 1435;

        public static string ServerConnectionString(string database)
            => IsSqlServer
                ? $"Server=127.0.0.1,{SqlServerPort};Database={database};User Id=sa;Password={Secret("SQLSERVER_SA_PASSWORD")};TrustServerCertificate=True;Max Pool Size={MaxPoolSize};Min Pool Size=0;Connect Timeout=15"
                : $"Host=127.0.0.1;Port=5434;Database={database};Username=notifications;Password={Env.Value["POSTGRES_PASSWORD"]};Maximum Pool Size={MaxPoolSize};Minimum Pool Size=0;Connection Idle Lifetime=10";

        /// <summary>
        /// Every test host and scratch database has its own pool, and a full run builds hundreds of them against a server that allows 300
        /// connections (and is shared with other runs): the default of 100 each can exhaust it ("too many clients", 53300, deferred #56). Idle connections of finished classes are the likelier build-up, so pools also drop them after 10 s.
        /// </summary>
        public const int MaxPoolSize = 50;

        /// <summary>A client-credentials token from the local Keycloak.</summary>
        public static async Task<string> TokenAsync(string clientId, string secretName)
        {
            using var http = new HttpClient();
            using var response = await http.PostAsync($"{KeycloakServer}/realms/juice/protocol/openid-connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials", ["client_id"] = clientId, ["client_secret"] = Secret(secretName),
            }));
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            return body.GetProperty("access_token").GetString()!;
        }

        public static Task<string> AdminTokenAsync() => TokenAsync("notifications-admin", "NOTIFICATIONS_ADMIN_CLIENT_SECRET");

        public static Task<string> ProducerTokenAsync() => TokenAsync("sample-producer", "SAMPLE_PRODUCER_CLIENT_SECRET");

        /// <summary>
        /// A person's token (the realm's person accounts <c>ann</c> and <c>ben</c>, signed in through <c>people-test</c>), a member of
        /// <see cref="ProducerApp.Tenant"/>: the person's API (<c>me</c>) refuses a client's own token.
        /// </summary>
        public static async Task<string> PersonTokenAsync(string username = "ann")
        {
            using var http = new HttpClient();
            using var response = await http.PostAsync($"{KeycloakServer}/realms/juice/protocol/openid-connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password", ["client_id"] = "people-test", ["username"] = username, ["password"] = Secret("PEOPLE_TEST_PASSWORD"),
            }));
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            return body.GetProperty("access_token").GetString()!;
        }

        /// <summary>An admin of <see cref="ProducerApp.Tenant"/> only (the realm's tenant-admin client).</summary>
        public static Task<string> TenantAdminTokenAsync() => TokenAsync("tenant-admin", "TENANT_ADMIN_CLIENT_SECRET");

        /// <summary>The variable the identity directory's secret reference names; set in this process from .env.</summary>
        public const string DirectorySecretVariable = "NOTIFICATIONS_DIRECTORY_CLIENT_SECRET";

        public const string KeycloakServer = "http://127.0.0.1:8080";

        private static readonly Lazy<bool> DirectoryUp = new(() =>
        {
            if (!Up.Value || !Env.Value.ContainsKey(DirectorySecretVariable))
            {
                return false;
            }
            try
            {
                // The shared realm (dev-infra/keycloak/juice-realm.json, M16): the directory client, and cara in the other tenant.
                return KeycloakUserIdAsync("cara").GetAwaiter().GetResult() is not null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // Not up to date or not answering: a skip, not an exception the Lazy would rethrow to every test.
                return false;
            }
        });

        /// <summary>
        /// Skips the calling test unless the realm has the identity directory's client and people (phase-2-plan M16): the shared dev
        /// infrastructure's realm has them (dev-infra: scripts/init.sh, docker compose up -d).
        /// </summary>
        public static void RequireDirectory([System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerMemberName] string test = "")
        {
            RequireAvailable(file, test);
            if (!DirectoryUp.Value)
            {
                Assert.Skip("The local Keycloak has no identity directory: start the shared one (dev-infra: scripts/init.sh, docker compose up -d).");
            }
        }

        /// <summary>
        /// Settings for a directory named <paramref name="name"/> on the local realm (through <paramref name="server"/>, the local Keycloak unless a
        /// test puts something in between), its secret in this process's environment.
        /// </summary>
        public static Dictionary<string, string> DirectorySettings(string name, string server = KeycloakServer)
        {
            if (Env.Value.TryGetValue(DirectorySecretVariable, out var secret))
            {
                Environment.SetEnvironmentVariable(DirectorySecretVariable, secret);
            }
            return new()
            {
                [$"Identity:Directories:{name}:BaseUrl"] = server,
                [$"Identity:Directories:{name}:Realm"] = "juice",
                [$"Identity:Directories:{name}:ClientId"] = "notifications-directory",
                [$"Identity:Directories:{name}:ClientSecretRef"] = "env:" + DirectorySecretVariable,
            };
        }

        /// <summary>A realm user's id (the subject of their tokens), read as the directory client; null when there is none.</summary>
        public static async Task<string?> KeycloakUserIdAsync(string username)
        {
            var token = await TokenAsync("notifications-directory", DirectorySecretVariable);
            using var http = new HttpClient();
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            var users = await http.GetFromJsonAsync<JsonElement>($"{KeycloakServer}/admin/realms/juice/users?username={Uri.EscapeDataString(username)}&exact=true");
            return users.ValueKind == JsonValueKind.Array && users.GetArrayLength() == 1 ? users[0].GetProperty("id").GetString() : null;
        }
    }

    /// <summary>An empty database on the local PostgreSQL, created for one test class and dropped after it.</summary>
    public sealed class ScratchDatabase : IAsyncLifetime
    {
        public string Name { get; } = "notifications_test_" + Guid.NewGuid().ToString("N")[..12];
        public string ConnectionString => LocalStack.ServerConnectionString(Name);

        private static readonly Lazy<IServiceProvider> SqlServices = new(() =>
        {
            var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            LocalStack.Database.AddServices(services);
            return Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        });
        private bool _created;

        public async ValueTask InitializeAsync()
        {
            if (!LocalStack.Available)
            {
                return;
            }
            if (LocalStack.IsSqlServer)
            {
                // The pipeline needs row versioning (owner decision 4): the database is made with it, as a host's must be.
                await using var server = new SqlConnection(LocalStack.ServerConnectionString("master"));
                await server.OpenAsync();
                await using var create = new SqlCommand($"CREATE DATABASE [{Name}]; ALTER DATABASE [{Name}] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;", server);
                await create.ExecuteNonQueryAsync();
                _created = true;
                return;
            }
            await using var connection = new NpgsqlConnection(LocalStack.ServerConnectionString("notifications"));
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{Name}\"", connection);
            await command.ExecuteNonQueryAsync();
            _created = true;
        }

        /// <summary>The scratch database, migrated.</summary>
        public async Task<NotificationsDbContext> MigratedAsync()
        {
            var db = Context();
            await db.Database.MigrateAsync();
            return db;
        }

        public NotificationsDbContext Context()
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            LocalStack.Database.Configure(options, ConnectionString);
            if (LocalStack.IsSqlServer)
            {
                // A context made by hand has no container to find the database's statements in (db.Sql()): this one has them.
                options.UseApplicationServiceProvider(SqlServices.Value);
            }
            return new NotificationsDbContext(options.Options);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_created)
            {
                return;
            }
            if (LocalStack.IsSqlServer)
            {
                using (var own = new SqlConnection(ConnectionString))
                {
                    SqlConnection.ClearPool(own);
                }
                await using var server = new SqlConnection(LocalStack.ServerConnectionString("master"));
                await server.OpenAsync();
                await using var drop = new SqlCommand($"IF DB_ID(N'{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END", server);
                await drop.ExecuteNonQueryAsync();
                return;
            }
            // Pooled connections to the scratch database would hold it open; FORCE ends them, clearing its pool stops them coming back.
            // Only this database's pool: ClearAllPools is process-wide and would drop the idle connections of every class running beside it.
            using (var own = new NpgsqlConnection(ConnectionString))
            {
                NpgsqlConnection.ClearPool(own);
            }
            await using var connection = new NpgsqlConnection(LocalStack.ServerConnectionString("notifications"));
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
