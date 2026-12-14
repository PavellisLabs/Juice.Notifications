namespace Juice.Notifications.IntegrationTests
{
    /// <summary>Where <see cref="LocalStack"/> finds <c>deploy/local</c>: own checkout, then the environment variable, then the main worktree. Needs no stack.</summary>
    public sealed class LocalStackResolutionTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "localstack-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }

        private string Deploy(string checkout, bool withEnv = true)
        {
            var folder = Path.Combine(_root, checkout, "deploy", "local");
            Directory.CreateDirectory(folder);
            if (withEnv)
            {
                File.WriteAllText(Path.Combine(folder, ".env"), "POSTGRES_PASSWORD=x");
            }
            return folder;
        }

        private string Start(string checkout)
        {
            var dir = Path.Combine(_root, checkout, "test", "bin");
            Directory.CreateDirectory(dir);
            return dir;
        }

        [Fact]
        public void The_checkouts_own_folder_wins_over_the_variable_and_the_main_worktree()
        {
            var own = Deploy("wt");
            var named = Deploy("named");
            var main = Deploy("main");
            var found = LocalStack.ResolveDeployFolder(Start("wt"), _ => named, _ => Path.Combine(_root, "main", ".git"));
            Assert.Equal(own, found);
        }

        [Fact]
        public void The_variable_wins_over_the_main_worktree()
        {
            Deploy("wt", withEnv: false);
            var named = Deploy("named");
            Deploy("main");
            var found = LocalStack.ResolveDeployFolder(Start("wt"), name => name == LocalStack.DeployFolderVariable ? named : null, _ => Path.Combine(_root, "main", ".git"));
            Assert.Equal(named, found);
        }

        [Fact]
        public void A_variable_naming_a_folder_without_env_is_ignored()
        {
            var empty = Deploy("empty", withEnv: false);
            var main = Deploy("main");
            var found = LocalStack.ResolveDeployFolder(Start("wt"), _ => empty, _ => Path.Combine(_root, "main", ".git") + Path.DirectorySeparatorChar);
            Assert.Equal(main, found);
        }

        [Fact]
        public void The_main_worktree_is_used_last()
        {
            var main = Deploy("main");
            var found = LocalStack.ResolveDeployFolder(Start("wt"), _ => null, _ => Path.Combine(_root, "main", ".git"));
            Assert.Equal(main, found);
        }

        private static readonly Dictionary<string, string> Base = new()
        {
            [LocalStack.PostgresVariable] = "Host=127.0.0.1;Port=55432;Username=t_run;Password=pg",
            [LocalStack.SqlServerVariable] = "Server=127.0.0.1,56433;User Id=t_run;Password=sql;TrustServerCertificate=true",
            [LocalStack.RabbitMqVariable] = "amqp://test:p%40ss@127.0.0.1:55672/t_run",
            [LocalStack.KeycloakVariable] = "http://localhost:58080",
        };

        private static Func<string, string?> Env(params string[] without) => name => without.Contains(name) ? null : Base.GetValueOrDefault(name);

        private static string Secret(string name) => name + "-from-env";

        [Fact]
        public void With_the_shared_base_set_its_values_are_used()
        {
            var shared = LocalStack.ResolveShared(Env());
            Assert.NotNull(shared);

            var postgres = new Npgsql.NpgsqlConnectionStringBuilder(LocalStack.ConnectionString("notifications_test_x", false, shared, Secret));
            Assert.Equal(("127.0.0.1", 55432, "t_run", "notifications_test_x"), (postgres.Host, postgres.Port, postgres.Username, postgres.Database));
            Assert.Equal(LocalStack.MaxPoolSize, postgres.MaxPoolSize);

            var sql = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(LocalStack.ConnectionString("master", true, shared, Secret));
            Assert.Equal(("127.0.0.1,56433", "t_run", "master"), (sql.DataSource, sql.UserID, sql.InitialCatalog));

            Assert.Equal(new("127.0.0.1", 55672, "test", "p@ss", "http://127.0.0.1:55673/api/"), LocalStack.ResolveBroker(shared, Secret));
        }

        [Fact]
        public void The_stacks_admin_database_is_the_logins_home_database_on_the_base()
        {
            var postgres = new Npgsql.NpgsqlConnectionStringBuilder(LocalStack.ConnectionString("notifications", false, LocalStack.ResolveShared(Env()), Secret));
            Assert.True(string.IsNullOrEmpty(postgres.Database), "Npgsql then defaults the database to the user name");
        }

        [Fact]
        public void Without_the_shared_base_the_stacks_values_are_used_as_before()
        {
            Assert.Null(LocalStack.ResolveShared(_ => null));
            Assert.Equal($"Host=127.0.0.1;Port=5434;Database=d;Username=notifications;Password=POSTGRES_PASSWORD-from-env;Maximum Pool Size={LocalStack.MaxPoolSize};Minimum Pool Size=0;Connection Idle Lifetime=10",
                LocalStack.ConnectionString("d", false, null, Secret));
            Assert.Equal($"Server=127.0.0.1,1435;Database=master;User Id=sa;Password=SQLSERVER_SA_PASSWORD-from-env;TrustServerCertificate=True;Max Pool Size={LocalStack.MaxPoolSize};Min Pool Size=0;Connect Timeout=15",
                LocalStack.ConnectionString("master", true, null, Secret));
            Assert.Equal(new("127.0.0.1", 5673, "notifications", "RABBITMQ_PASSWORD-from-env", "http://127.0.0.1:15673/api/"), LocalStack.ResolveBroker(null, Secret));
        }

        [Theory]
        [InlineData(LocalStack.PostgresVariable)]
        [InlineData(LocalStack.RabbitMqVariable)]
        [InlineData(LocalStack.KeycloakVariable)]
        public void Part_of_the_base_set_fails_instead_of_mixing_it_with_the_stack(string missing)
        {
            var ex = Assert.Throws<InvalidOperationException>(() => LocalStack.ResolveShared(Env(missing)));
            Assert.Contains(missing, ex.Message);
        }

        [Fact]
        public void Only_the_SQL_Server_variable_set_fails_like_any_part_of_the_base()
            => Assert.Contains(LocalStack.PostgresVariable, Assert.Throws<InvalidOperationException>(
                () => LocalStack.ResolveShared(name => name == LocalStack.SqlServerVariable ? Base[name] : null)).Message);

        [Fact]
        public void SQL_Server_on_the_base_without_its_variable_fails_clearly()
        {
            var shared = LocalStack.ResolveShared(Env(LocalStack.SqlServerVariable));
            Assert.Contains(LocalStack.SqlServerVariable, Assert.Throws<InvalidOperationException>(() => LocalStack.ConnectionString("master", true, shared, Secret)).Message);
        }

        [Theory]
        [InlineData("http://localhost:58080")]
        [InlineData("http://localhost:58080/")]
        public void The_Keycloak_address_has_no_trailing_slash_with_or_without_one_set(string value)
        {
            var shared = LocalStack.ResolveShared(name => name == LocalStack.KeycloakVariable ? value : Base[name]);
            Assert.Equal("http://localhost:58080", shared!.Keycloak);
        }

        [Fact]
        public void Nothing_found_is_null_so_CI_skips()
        {
            Assert.Null(LocalStack.ResolveDeployFolder(Start("wt"), _ => null, _ => null));
            Assert.Null(LocalStack.ResolveDeployFolder(Start("wt"), _ => null, _ => Path.Combine(_root, "nowhere", ".git")));
        }
    }
}
