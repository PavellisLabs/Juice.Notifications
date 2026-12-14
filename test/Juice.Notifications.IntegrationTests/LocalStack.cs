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

[assembly: Xunit.AssemblyFixture(typeof(Juice.Notifications.IntegrationTests.ScratchDatabaseCensus))]

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// The running <c>deploy/local</c> stack: its generated secrets, scratch databases on its PostgreSQL, and Keycloak tokens. Tests call
    /// <see cref="RequireAvailable"/> first and are skipped when the stack isn't up.
    /// </summary>
    public static class LocalStack
    {
        /// <summary>The issuer tokens carry: the shared Keycloak's (dev-infra), as PUBLIC_HOST in deploy/local/.env names it (KC_HOSTNAME).</summary>
        public static string KeycloakRealm => Shared.Value is { } shared ? shared.Keycloak + "/realms/juice"
            : $"http://{Env.Value.GetValueOrDefault("PUBLIC_HOST", "localhost")}:8080/realms/juice";

        public const string PostgresVariable = "PAVELLIS_TEST_POSTGRES";
        public const string SqlServerVariable = "PAVELLIS_TEST_SQLSERVER";
        public const string RabbitMqVariable = "PAVELLIS_TEST_RABBITMQ";
        public const string KeycloakVariable = "PAVELLIS_TEST_KEYCLOAK";

        /// <summary>The shared test infrastructure's endpoints (<c>infra.sh run</c>); <see cref="SqlServer"/> is only there when the run asked for <c>--sql</c>.</summary>
        public sealed record SharedBase(string Postgres, string? SqlServer, string RabbitMq, string Keycloak);

        private static readonly Lazy<SharedBase?> Shared = new(() => ResolveShared(Environment.GetEnvironmentVariable));

        /// <summary>
        /// The shared base the environment names, or null when it names none (then <c>deploy/local</c> is used, as before). PostgreSQL, RabbitMQ and
        /// Keycloak go together: some of them without the others would mix the base's ports with the stack's.
        /// </summary>
        public static SharedBase? ResolveShared(Func<string, string?> getVariable)
        {
            string[] together = [PostgresVariable, RabbitMqVariable, KeycloakVariable];
            var missing = together.Where(name => string.IsNullOrWhiteSpace(getVariable(name))).ToArray();
            var sql = getVariable(SqlServerVariable);
            var sqlSet = !string.IsNullOrWhiteSpace(sql);
            if (missing.Length == together.Length && !sqlSet)
            {
                return null;
            }
            if (missing.Length > 0)
            {
                throw new InvalidOperationException($"{string.Join(", ", missing)} not set, but {string.Join(", ", together.Except(missing).Concat(sqlSet ? [SqlServerVariable] : []))} is: the shared test infrastructure sets all of {string.Join(", ", together)} (infra.sh run).");
            }
            return new(getVariable(PostgresVariable)!, sqlSet ? sql : null, getVariable(RabbitMqVariable)!, getVariable(KeycloakVariable)!.TrimEnd('/'));
        }

        /// <summary>The broker the tests use: its AMQP address and user, and the management API (on the AMQP port + 1 on the shared base).</summary>
        public sealed record BrokerSettings(string Host, int Port, string User, string Password, string ManagementUrl);

        // Without the stack the tests are skipped, but their fixtures still build the settings: a placeholder password then.
        private static readonly Lazy<BrokerSettings> RabbitSettings = new(() => ResolveBroker(Shared.Value, name => Available ? Secret(name) : "unused"));

        public static BrokerSettings Rabbit => RabbitSettings.Value;

        /// <summary>Whether this run is on the shared test infrastructure.</summary>
        public static bool UsesSharedBase => Shared.Value is not null;

        public static BrokerSettings ResolveBroker(SharedBase? shared, Func<string, string> secret)
        {
            if (shared is null)
            {
                return new("127.0.0.1", 5673, "notifications", secret("RABBITMQ_PASSWORD"), "http://127.0.0.1:15673/api/");
            }
            var uri = new Uri(shared.RabbitMq);
            var credentials = uri.UserInfo.Split(':', 2);
            return new(uri.Host, uri.Port, Uri.UnescapeDataString(credentials[0]), Uri.UnescapeDataString(credentials[1]), $"http://{uri.Host}:{uri.Port + 1}/api/");
        }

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

        /// <summary>A host's own context on the database of this run (the embedded tests' <c>HostDbContext</c>).</summary>
        public static DbContextOptionsBuilder<T> UseHostDatabase<T>(DbContextOptionsBuilder<T> options, string connectionString) where T : DbContext
        {
            if (IsSqlServer)
            {
                options.UseSqlServer(connectionString);
            }
            else
            {
                options.UseNpgsql(connectionString);
            }
            return options;
        }

        /// <summary>Ditto, for <c>AddDbContext</c>.</summary>
        public static void UseHostDatabase(DbContextOptionsBuilder options, string connectionString)
        {
            if (IsSqlServer)
            {
                options.UseSqlServer(connectionString);
            }
            else
            {
                options.UseNpgsql(connectionString);
            }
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
                    // The run asked for SQL Server by name: a missing password is a setup error, not a stack that's down, so fail instead of skipping everything.
                    if (Shared.Value is null && Environment.GetEnvironmentVariable("SQLSERVER_SA_PASSWORD") is not { Length: > 0 } && !Env.Value.ContainsKey("SQLSERVER_SA_PASSWORD"))
                    {
                        throw new InvalidOperationException(ProviderVariable + "=SqlServer, but SQLSERVER_SA_PASSWORD is in neither the environment nor deploy/local/.env: run deploy/local/scripts/init.sh, which adds it.");
                    }
                    using var sql = new SqlConnection(ServerConnectionString("master"));
                    sql.Open();
                    return true;
                }
                if (Shared.Value is null && !Env.Value.ContainsKey("POSTGRES_PASSWORD"))
                {
                    return false;
                }
                using var connection = new NpgsqlConnection(ServerConnectionString("notifications"));
                connection.Open();
                return true;
            }
            catch (Exception ex) when (Shared.Value is null && ex is NpgsqlException or SqlException or KeyNotFoundException)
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
            ["RetireAliasTests"] = "migrates a PostgreSQL database back to an earlier migration (PostgreSQL migration ids)",
            ["PipelineHealthQaTests"] = "EXPLAIN ANALYZE plans and PostgreSQL migrations over Npgsql",
            ["InboxInteractionTests"] = "the host's pool and lock probes are Npgsql (pg_sleep, pg_locks)",
            // Single tests: raw PostgreSQL statements or Npgsql in the test itself (now(), ::casts, pg_stat_activity, hashtext, xmin, '{}' arrays, EXPLAIN).
            ["ApplicationApiTests.Unlinking_while_a_request_for_the_tenant_is_accepted_answers_tenant_in_use"] = "waits on a PostgreSQL lock over Npgsql",
            ["AuditTests.A_change_reaches_the_audit_service"] = "the audit host stores in PostgreSQL",
            ["CorrelationHoldApiTests.A_hold_or_release_racing_another_change_is_409_concurrent_change_and_asking_again_answers"] = "now() and pg_stat_activity",
            ["CorrelationHoldReadTests.The_hold_fields_are_read_back_under_their_own_names_by_the_producer_the_admin_and_the_list"] = "raw PostgreSQL insert",
            ["CorrelationHoldTests.A_release_and_a_resolve_at_once_commit_one_and_refuse_the_other"] = "pg_stat_activity and casts",
            ["CorrelationHoldTests.A_resolve_that_commits_before_a_release_leaves_nothing_to_send"] = "pg_stat_activity and casts",
            ["CorrelationHoldTests.Two_releases_at_once_plan_the_step_once"] = "pg_stat_activity and casts",
            ["DigestTests.A_digest_given_up_while_open_takes_the_joining_lock_and_fails_every_member"] = "takes the PostgreSQL advisory lock (hashtext) itself",
            ["PipelineHealthTests.Each_read_is_a_limit_over_its_due_index_without_a_sort"] = "EXPLAIN (FORMAT JSON) plans",
            ["PipelineHealthTests.An_always_failing_provider_through_the_real_dispatcher_and_one_success_after"] = "compares a timespan to the microsecond, as PostgreSQL stores it (SQL Server keeps 100 ns)",
            ["PipelineHealthTests.The_counts_stop_at_ten_thousand"] = "gen_random_uuid() in the seeding SQL",
            ["PipelineHealthTests.The_failing_count_reads_its_partial_index"] = "EXPLAIN (FORMAT JSON) plans",
            ["PipelineHealthTests.The_send_reads_use_their_indexes"] = "EXPLAIN (FORMAT JSON) plans",
            ["ProducerEventRowsTests.A_drain_pages_past_a_held_batch_and_takes_the_recipients_whose_check_waited"] = "locks rows with FOR UPDATE in the test",
            ["ProducerEventRowsTests.A_held_recipient_is_passed_over_and_its_delivery_keeps_the_mark"] = "locks rows with FOR UPDATE in the test",
            ["ProvisioningTests.Loading_the_same_file_again_writes_nothing"] = "reads xmin over Npgsql",
            ["ProvisioningTests.Provisioning_RowChangedUnderTheStart_FailsAsConcurrentChange_NothingApplied_NextStartReconciles"] = "an Npgsql interceptor in the test",
            ["RouteTargetTests.A_route_keeps_its_targets_rows_in_step"] = "PostgreSQL array literals over Npgsql",
            ["RouteTargetTests.A_route_put_leaves_a_stale_row_to_its_release_instead_of_failing"] = "PostgreSQL array literals over Npgsql",
            ["RouteTargetTests.Missing_rows_are_repaired_and_a_late_target_is_held_like_any_other"] = "PostgreSQL array literals over Npgsql",
            ["SignedInResolverTests.AdminApi_PutSignedInResolver_RefusedServiceManaged"] = "the host's own Npgsql context",
            ["SignedInResolverTests.Embedded_InboxOff_HostsOwnSignedInResolver_StartsAndRowIsUntouched"] = "the host's own Npgsql context",
            ["SignedInResolverTests.Embedded_InboxOff_RoleRecipient_RefusedAtIntake"] = "the host's own Npgsql context",
            ["SignedInResolverTests.Embedded_InboxOn_RoleRecipient_PlannedToInbox_OneItemPerPerson"] = "the host's own Npgsql context",
            ["SignedInResolverTests.Embedded_InboxTurnedOff_ResolverRowDisabled_PendingRoleRecipient_SkippedWithWarning"] = "the host's own Npgsql context",
            ["SignedInResolverTests.Embedded_ProvisioningFileNamingSignedIn_StartsTwice_RowStaysServiceManaged"] = "the host's own Npgsql context",
            ["SignedInResolverTests.Embedded_ProvisioningFile_DoesNotDisableServiceRow"] = "the host's own Npgsql context",
            ["SignedInResolverTests.Embedded_SchemaNotMigrated_InboxEndpoints_AnswerAsAdminDoes"] = "migrates a PostgreSQL database to an earlier migration",
            ["SignedInResolverTests.Embedded_TwoReplicasStart_OneResolverRow"] = "the host's own Npgsql context",
            ["SignedInResolverTests.Migration_AddSubscriberRoles_OnAlpha60Schema_WithExistingSubscribers_Passes"] = "migrates a PostgreSQL database to an earlier migration",
            ["SignedInResolverTests.SignedIn_RoleRecipients_PlannedInByteOrder_BoundedAndRecordedAsTruncated"] = "the host's own Npgsql context",
            ["TenantHoldTests.A_held_delivery_that_expires_while_the_tenant_is_inactive_has_its_flag_cleared"] = "now() in the test's SQL",
            ["TenantSettingsVersionTests.Upgrade_existing_settings_rows_read_version_0_and_accept_it"] = "now() and a PostgreSQL migration",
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

        public static string ServerConnectionString(string database) => ConnectionString(database, IsSqlServer, Shared.Value, StackSecret);

        /// <summary>The <c>deploy/local</c> stack's own database even on the shared base, for reading what its containers (the audit host, the App) write.</summary>
        public static string StackConnectionString(string database) => ConnectionString(database, IsSqlServer, null, StackSecret);

        // The stack's PostgreSQL password is read from .env only, as before.
        private static string StackSecret(string name) => name == "POSTGRES_PASSWORD" ? Env.Value[name] : Secret(name);

        /// <summary>
        /// On the shared base, the login owns its home database (PostgreSQL's default for the user name) in place of the stack's <c>notifications</c>
        /// one, so that name leaves <c>Database</c> out.
        /// </summary>
        public static string ConnectionString(string database, bool sqlServer, SharedBase? shared, Func<string, string> secret)
        {
            if (shared is null)
            {
                return sqlServer
                    ? $"Server=127.0.0.1,{SqlServerPort};Database={database};User Id=sa;Password={secret("SQLSERVER_SA_PASSWORD")};TrustServerCertificate=True;Max Pool Size={MaxPoolSize};Min Pool Size=0;Connect Timeout=15"
                    : $"Host=127.0.0.1;Port=5434;Database={database};Username=notifications;Password={secret("POSTGRES_PASSWORD")};Maximum Pool Size={MaxPoolSize};Minimum Pool Size=0;Connection Idle Lifetime=10";
            }
            if (sqlServer)
            {
                var sql = new SqlConnectionStringBuilder(shared.SqlServer ?? throw new InvalidOperationException(
                    ProviderVariable + "=SqlServer on the shared test infrastructure needs " + SqlServerVariable + ": run it as infra.sh run --sql."))
                {
                    InitialCatalog = database, MaxPoolSize = MaxPoolSize, MinPoolSize = 0, ConnectTimeout = 15,
                };
                return sql.ConnectionString;
            }
            var postgres = new NpgsqlConnectionStringBuilder(shared.Postgres) { MaxPoolSize = MaxPoolSize, MinPoolSize = 0, ConnectionIdleLifetime = 10 };
            if (database != "notifications")
            {
                postgres.Database = database;
            }
            return postgres.ConnectionString;
        }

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

        public static string KeycloakServer => Shared.Value?.Keycloak ?? "http://127.0.0.1:8080";

        /// <summary>Where <see cref="KeycloakServer"/> listens, for a <see cref="TcpGate"/> in front of it.</summary>
        public static System.Net.IPEndPoint KeycloakEndpoint => new(System.Net.IPAddress.Loopback, new Uri(KeycloakServer).Port);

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
        public static Dictionary<string, string> DirectorySettings(string name, string? server = null)
        {
            server ??= KeycloakServer;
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

    /// <summary>
    /// The run's check on its scratch databases (SQL Server): at the start the ones earlier runs left (killed, or failed half way) over half an hour
    /// old are dropped, and the count taken; at the end, once every class has dropped its own, the count must be back to it. Leftovers are not harmless:
    /// 88 of them wedged the 2 GB local container, and with it every later run's stages (their claims timed out) until the volume was made again.
    /// </summary>
    public sealed class ScratchDatabaseCensus : IAsyncLifetime
    {
        private int _start;

        private static async Task<List<string>> NamesAsync(string where = "")
        {
            await using var server = new SqlConnection(LocalStack.ServerConnectionString("master"));
            await server.OpenAsync();
            await using var command = new SqlCommand($"SELECT name FROM sys.databases WHERE name LIKE 'notifications[_]test[_]%' AND owner_sid = SUSER_SID() {where}", server);
            var names = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                names.Add(reader.GetString(0));
            }
            return names;
        }

        public async ValueTask InitializeAsync()
        {
            if (!LocalStack.Available || !LocalStack.IsSqlServer)
            {
                return;
            }
            foreach (var stale in await NamesAsync("AND create_date < DATEADD(MINUTE, -30, SYSDATETIME())"))
            {
                await using var server = new SqlConnection(LocalStack.ServerConnectionString("master"));
                await server.OpenAsync();
                await using var drop = new SqlCommand($"ALTER DATABASE [{stale}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{stale}];", server);
                await drop.ExecuteNonQueryAsync();
            }
            _start = (await NamesAsync()).Count;
        }

        public async ValueTask DisposeAsync()
        {
            if (!LocalStack.Available || !LocalStack.IsSqlServer)
            {
                return;
            }
            // Drops are queued behind each other (two at a time): give the last ones their time.
            List<string> left = [];
            for (var i = 0; i < 60; i++)
            {
                left = await NamesAsync();
                if (left.Count <= _start)
                {
                    return;
                }
                await Task.Delay(1000);
            }
            throw new InvalidOperationException($"The run left {left.Count - _start} scratch database(s) behind ({left.Count} on the server, {_start} at the start): " + string.Join(", ", left.Take(10)));
        }
    }

    /// <summary>An empty database on the local PostgreSQL, created for one test class and dropped after it.</summary>
    public sealed class ScratchDatabase : IAsyncLifetime
    {
        public string Name { get; } = "notifications_test_" + Guid.NewGuid().ToString("N")[..12];
        public string ConnectionString => LocalStack.ServerConnectionString(Name);

        /// <summary>
        /// A database made or dropped writes and flushes its files, and on the local container (2 GB, one volume) every other test's commits and logins wait
        /// behind it: dozens at once made the storm test's claims time out ("Connection Timeout Expired ... post-login", "Execution Timeout Expired"). At most six at a time (two made the suite take 19 minutes).
        /// </summary>
        private static readonly SemaphoreSlim Ddl = new(6);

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
                // Dropped by DisposeAsync whether this succeeds or not: a create that failed half way (cancelled, timed out) may have left the database.
                _created = true;
                await Ddl.WaitAsync();
                try
                {
                    await create.ExecuteNonQueryAsync();
                }
                finally
                {
                    Ddl.Release();
                }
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
                await Ddl.WaitAsync();
                try
                {
                    await drop.ExecuteNonQueryAsync();
                }
                finally
                {
                    Ddl.Release();
                }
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
            try
            {
                await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)", connection);
                await command.ExecuteNonQueryAsync();
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                // A non-superuser (the shared base's login) may not terminate an autovacuum worker on the database; a plain DROP cancels it itself,
                // once the run's own leftover sessions (killed apps, unpooled hosts), which it may terminate, are gone.
                await using (var terminate = new NpgsqlCommand("SELECT pg_terminate_backend(pid, 5000) FROM pg_stat_activity WHERE datname = @name AND usename = current_user AND pid <> pg_backend_pid()", connection))
                {
                    terminate.Parameters.AddWithValue("name", Name);
                    await terminate.ExecuteNonQueryAsync();
                }
                await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Name}\"", connection);
                await command.ExecuteNonQueryAsync();
            }
        }
    }
}
