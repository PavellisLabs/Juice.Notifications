using System.Data;
using System.Reflection;
using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Juice.Notifications.Data.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.Tests.SqlServer
{
    public sealed class SqlServerSqlTests
    {
        private sealed class Stop : Exception;

        private static NotificationsDbContext Context()
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            SqlServerNotificationsDatabase.Instance.Configure(options, "Server=127.0.0.1,1;Database=none;User Id=x;Password=x");
            return new NotificationsDbContext(options.Options);
        }

        private static object? Value(Type type) => type switch
        {
            _ when type == typeof(NotificationsDbContext) => null,
            _ when type == typeof(CancellationToken) => CancellationToken.None,
            _ when type == typeof(Guid) => Guid.CreateVersion7(),
            _ when type == typeof(Guid[]) => new[] { Guid.CreateVersion7(), Guid.CreateVersion7() },
            _ when type == typeof(string) => "text",
            _ when type == typeof(string[]) => new[] { "a", "b" },
            _ when type == typeof(string[]) => new[] { "a", "b" },
            _ when type == typeof(int[]) => new[] { 1, 2 },
            _ when type == typeof(bool[]) => new[] { true, false },
            _ when type == typeof(int) => 1,
            _ when type == typeof(bool) => true,
            _ when type == typeof(DateTimeOffset) => DateTimeOffset.Parse("2026-11-29T10:00:00+07:00"),
            _ when type == typeof(DateTimeOffset?) => DateTimeOffset.Parse("2026-11-29T10:00:00+07:00"),
            _ when type == typeof(Guid?) => Guid.CreateVersion7(),
            _ when type == typeof(string) => "text",
            _ when type.IsArray && type.GetElementType() == typeof(string) => new[] { "a", "b" },
            _ => type.IsValueType ? Activator.CreateInstance(type) : null,
        };

        /// <summary>Calls every statement of <see cref="INotificationsSql"/> and records its commands, stopping each before it reaches a server.</summary>
        private static async Task<List<(string Method, SqlCommand Command)>> RecordAsync()
        {
            var recorded = new List<(string, SqlCommand)>();
            var method = "";
            SqlServerSql.Observer = command =>
            {
                recorded.Add((method, command));
                throw new Stop();
            };
            try
            {
                var sql = new SqlServerSql();
                using var db = Context();
                foreach (var m in typeof(INotificationsSql).GetMethods().Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(NotificationsDbContext))))
                {
                    if (m.Name == nameof(INotificationsSql.ProducerEventsLockBatchAsync))
                    {
                        continue; // an entity query: EF's own parameters
                    }
                    method = m.Name;
                    var args = m.GetParameters().Select(p => p.ParameterType == typeof(NotificationsDbContext) ? db : Value(p.ParameterType)).ToArray();
                    try
                    {
                        var result = m.Invoke(sql, args);
                        if (result is Task task)
                        {
                            await task;
                        }
                    }
                    catch (Exception ex) when (ex is Stop or TargetInvocationException { InnerException: Stop })
                    {
                    }
                }
            }
            finally
            {
                SqlServerSql.Observer = null;
            }
            return recorded;
        }

        [Fact]
        public async Task SqlServerSql_NoGuidTypedParameter()
        {
            var recorded = await RecordAsync();
            Assert.True(recorded.Count >= 40, $"only {recorded.Count} statements were reached");
            foreach (var (method, command) in recorded)
            {
                foreach (SqlParameter parameter in command.Parameters)
                {
                    Assert.NotEqual(SqlDbType.UniqueIdentifier, parameter.SqlDbType);
                    Assert.NotEqual(DbType.Guid, parameter.DbType);
                    Assert.False(parameter.Value is Guid, $"{method} @{parameter.ParameterName}");
                    if (parameter.SqlDbType == SqlDbType.Binary)
                    {
                        Assert.Equal(16, parameter.Size);
                    }
                    if (parameter.Value is DateTimeOffset at)
                    {
                        Assert.Equal(TimeSpan.Zero, at.Offset);
                    }
                }
            }
        }

        [Fact]
        public async Task SqlServerSql_EveryParameterTheStatementNames_IsGiven_AndTheStatementKeepsItsTenant()
        {
            var recorded = await RecordAsync();
            foreach (var (method, command) in recorded)
            {
                var named = System.Text.RegularExpressions.Regex.Matches(command.CommandText, @"(?<![@\w])@(\w+)").Select(m => m.Groups[1].Value).ToHashSet();
                var given = command.Parameters.Cast<SqlParameter>().Select(p => p.ParameterName.TrimStart('@')).ToHashSet();
                Assert.True(named.SetEquals(given), $"{method}: names {string.Join(",", named)} vs given {string.Join(",", given)}");
            }
            // Every statement of a tenant's rows names the tenant (design §12). The ones without are platform-wide by nature.
            var platformWide = new[]
            {
                nameof(INotificationsSql.ApplicationEnsureAsync), nameof(INotificationsSql.ApplicationRenameAsync), nameof(INotificationsSql.DeviceSweepAsync),
                nameof(INotificationsSql.FailureEventDueRecipientsAsync), nameof(INotificationsSql.FailureEventMarkedDeliveriesAsync), nameof(INotificationsSql.ApplicationTenantLinkAsync), nameof(INotificationsSql.EmbeddedApplicationTenantLinkAsync),
            };
            foreach (var (method, command) in recorded.Where(r => !platformWide.Contains(r.Method)))
            {
                Assert.Contains("tenant", command.Parameters.Cast<SqlParameter>().Select(p => p.ParameterName), StringComparer.Ordinal);
            }
        }

        [Fact]
        public void SqlServerSql_AGuidParameter_IsRefusedBeforeItRuns()
        {
            var command = new SqlCommand { };
            command.Parameters.Add(new SqlParameter("id", SqlDbType.UniqueIdentifier) { Value = Guid.NewGuid() });
            SqlServerSql.Observer = null;
            using var db = Context();
            var guard = typeof(SqlServerSql).GetMethod("Command", BindingFlags.NonPublic | BindingFlags.Static)!;
            var ex = Assert.Throws<TargetInvocationException>(() => guard.Invoke(null, [db, db.Database.GetDbConnection(), "SELECT 1", command.Parameters.Cast<SqlParameter>().ToArray()]));
            Assert.IsType<InvalidOperationException>(ex.InnerException);
        }

        [Fact]
        public void SqlServer_AddServices_RegistersTheClaimStoreSqlAndClassifier_WithoutReplacingAHosts()
        {
            var services = new ServiceCollection();
            SqlServerNotificationsDatabase.Instance.AddServices(services);
            SqlServerNotificationsDatabase.Instance.AddServices(services); // twice: the same
            Assert.Equal(typeof(SqlServerClaimStore), Assert.Single(services, d => d.ServiceType == typeof(IClaimStore)).ImplementationType);
            Assert.Equal(typeof(SqlServerSql), Assert.Single(services, d => d.ServiceType == typeof(INotificationsSql)).ImplementationType);
            Assert.Equal(typeof(SqlServerErrorClassifier), Assert.Single(services, d => d.ServiceType == typeof(IDbErrorClassifier)).ImplementationType);
            Assert.Equal(ServiceLifetime.Scoped, services.Single(d => d.ServiceType == typeof(IClaimStore)).Lifetime);

            var host = new ServiceCollection();
            host.AddScoped<IClaimStore, FakeClaims>();
            SqlServerNotificationsDatabase.Instance.AddServices(host);
            Assert.Equal(typeof(FakeClaims), host.Single(d => d.ServiceType == typeof(IClaimStore)).ImplementationType);
        }

        [Fact]
        public void MixedProviders_BothDatabasesServices_RefusedNamingBoth_InEitherOrder()
        {
            // A host that called AddPostgresClaimStore() and then chose SQL Server.
            var postgresFirst = new ServiceCollection();
            postgresFirst.AddPostgresClaimStore();
            var ex = Assert.Throws<InvalidOperationException>(() => SqlServerNotificationsDatabase.Instance.AddServices(postgresFirst));
            Assert.Contains("SqlServer", ex.Message);
            Assert.Contains("PostgreSQL", ex.Message);

            // And the other way round.
            var sqlServerFirst = new ServiceCollection();
            SqlServerNotificationsDatabase.Instance.AddServices(sqlServerFirst);
            ex = Assert.Throws<InvalidOperationException>(() => sqlServerFirst.AddPostgresClaimStore());
            Assert.Contains("PostgreSQL", ex.Message);
            Assert.Contains("SQL Server", ex.Message);

            // One database's own, repeated, is fine; a host's own claim store is left alone.
            var host = new ServiceCollection();
            host.AddScoped<IClaimStore, FakeClaims>();
            SqlServerNotificationsDatabase.Instance.AddServices(host);
            SqlServerNotificationsDatabase.Instance.AddServices(host);
            Assert.Equal(typeof(FakeClaims), Assert.Single(host, d => d.ServiceType == typeof(IClaimStore)).ImplementationType);
        }

        [Fact]
        public void MixedProviders_FactoryRegistration_RefusedAtStart_NamingBoth()
        {
            // The type behind a factory isn't known until it is built: checked when the host starts.
            var factory = new ServiceCollection();
            factory.AddScoped<IClaimStore>(_ => (IClaimStore)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PostgresClaimStore)));
            SqlServerNotificationsDatabase.Instance.AddServices(factory);
            var sqlServerCheck = factory.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)).Select(d => d.ImplementationType).OfType<Type>()
                .Single(t => t == typeof(SqlServerProviderCheck));
            Assert.NotNull(sqlServerCheck);
            // Only the factory's claim store is registered here: the SQL Server one needs a context, which this container doesn't have.
            var provider = new ServiceCollection();
            provider.AddScoped<IClaimStore>(_ => (IClaimStore)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PostgresClaimStore)));
            using var built = provider.BuildServiceProvider();
            var ex = Assert.Throws<InvalidOperationException>(() => SqlServerProviderMix.Verify(built));
            Assert.Contains("SqlServer", ex.Message);
            Assert.Contains("PostgreSQL", ex.Message);
            Assert.Contains(nameof(PostgresClaimStore), ex.Message);

            // A container with nothing of the other database's passes.
            using var clean = new ServiceCollection().AddScoped<IClaimStore, FakeClaims>().BuildServiceProvider();
            SqlServerProviderMix.Verify(clean);
        }

        private sealed class FakeClaims : IClaimStore
        {
            public Task<IReadOnlyList<Claim>> ClaimAsync<T>(string worker, int batch, TimeSpan lease, DateTimeOffset now, CancellationToken ct) where T : Claimable, ITenantOwned
                => throw new NotSupportedException();

            public Task<bool> RenewAsync<T>(Claim claim, TimeSpan lease, CancellationToken ct) where T : Claimable, ITenantOwned => throw new NotSupportedException();

            public Task<Released?> ReleaseAsync<T>(Claim claim, DateTimeOffset? nextAt, FailureBackoff? failure, CancellationToken ct) where T : Claimable, ITenantOwned
                => throw new NotSupportedException();
        }

        [Fact]
        public void SqlServer_HostConnectionOfAnotherType_ThrowsNamingBoth()
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            var ex = Assert.Throws<InvalidOperationException>(() => SqlServerNotificationsDatabase.Instance.Configure(options, new Npgsql.NpgsqlConnection("Host=x")));
            Assert.Contains("Npgsql.NpgsqlConnection", ex.Message);
            Assert.Contains("Microsoft.Data.SqlClient.SqlConnection", ex.Message);
        }

        [Theory]
        [InlineData("SqlServer")]
        [InlineData(" sqlserver\r")]
        [InlineData("SQLSERVER")]
        public void SqlServer_ProviderChoice_ByName_IgnoringCase(string value)
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Provider"] = value }).Build();
            Assert.Same(SqlServerNotificationsDatabase.Instance, NotificationsDatabaseChoice.Resolve(configuration, new FakeDatabase(), SqlServerNotificationsDatabase.Instance));
        }

        private sealed class FakeDatabase : INotificationsDatabase
        {
            public string Name => "PostgreSQL";

            public void Configure(DbContextOptionsBuilder options, string connectionString, string? migrationsAssembly = null) => throw new NotSupportedException();

            public void Configure(DbContextOptionsBuilder options, System.Data.Common.DbConnection hostConnection, string? migrationsAssembly = null) => throw new NotSupportedException();

            public void AddServices(IServiceCollection services) => throw new NotSupportedException();
        }

        [Fact]
        public void SqlServer_Configure_UsesItsOwnHistoryTableAndMigrationsAssembly()
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            SqlServerNotificationsDatabase.Instance.Configure(options, "Server=127.0.0.1,1;Database=none");
            using var db = new NotificationsDbContext(options.Options);
            var assembly = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsAssembly>();
            Assert.Equal("Juice.Notifications.EF.SqlServer", assembly.Assembly.GetName().Name);
            // The baseline comes first; later migrations add to it.
            Assert.Contains("SqlServerBaseline", assembly.Migrations.Keys.First());
            var history = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IHistoryRepository>();
            Assert.Contains("[notifications].[__ef_migrations_history]", history.GetCreateScript());
        }
    }
}
