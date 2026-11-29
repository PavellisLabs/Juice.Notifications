using System.Data;
using System.Data.Common;
using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Juice.Notifications.Embedded;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Juice.Notifications.Tests.Dialect
{
    public sealed class DialectContractTests
    {
        // ---- Provider choice

        private sealed class Named(string name) : INotificationsDatabase
        {
            public string Name => name;
            public void Configure(DbContextOptionsBuilder o, string connectionString, string? migrationsAssembly = null) => throw new NotSupportedException();
            public void Configure(DbContextOptionsBuilder o, DbConnection hostConnection, string? migrationsAssembly = null) => throw new NotSupportedException();
            public void AddServices(IServiceCollection s)
            {
            }
        }

        private static readonly INotificationsDatabase[] Known = [new Named("PostgreSQL"), new Named("SqlServer")];

        private static IConfiguration Section(string? value)
            => new ConfigurationBuilder().AddInMemoryCollection(value is null ? [] : new Dictionary<string, string?> { ["Database:Provider"] = value }).Build();

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ProviderChoice_MissingOrEmpty_Postgres(string? value)
            => Assert.Equal("PostgreSQL", NotificationsDatabaseChoice.Resolve(Section(value), Known).Name);

        [Theory]
        [InlineData(" sqlserver\r")]
        [InlineData("SQLSERVER")]
        [InlineData("SqlServer")]
        public void ProviderChoice_TrimmedAndCaseInsensitive_SqlServer(string value)
            => Assert.Equal("SqlServer", NotificationsDatabaseChoice.Resolve(Section(value), Known).Name);

        [Fact]
        public void ProviderChoice_Rejects_Postgres_SQLServerWithSpace_Semicolon_Nul_200Chars_EchoEscapedAndCut()
        {
            foreach (var value in new[] { "Postgres", "SQL Server", "SqlServer;", "Sql\0Server", "SqlServer\nx", new string('x', 200) })
            {
                var ex = Assert.Throws<InvalidOperationException>(() => NotificationsDatabaseChoice.Resolve(Section(value), Known));
                Assert.Contains("PostgreSQL, SqlServer", ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain('\0', ex.Message);
                Assert.DoesNotContain('\n', ex.Message);
                Assert.DoesNotContain('\r', ex.Message);
            }
            var long200 = Assert.Throws<InvalidOperationException>(() => NotificationsDatabaseChoice.Resolve(Section(new string('x', 200)), Known));
            Assert.Contains(new string('x', 64), long200.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(new string('x', 65), long200.Message, StringComparison.Ordinal);
            var nul = Assert.Throws<InvalidOperationException>(() => NotificationsDatabaseChoice.Resolve(Section("Sql\0Server"), Known));
            Assert.Contains("Sql\\u0000Server", nul.Message, StringComparison.Ordinal);
        }

        // ---- Errors

        private sealed class FakeDbException : Exception;

        private sealed class FakeClassifier : IDbErrorClassifier
        {
            public static int Calls;

            public DbConflict? Classify(Exception ex)
            {
                Interlocked.Increment(ref Calls);
                return ex is FakeDbException ? new DbConflict(ConflictKind.Unique, "fake") : null;
            }

            public bool IsConnectionFailure(Exception ex) => ex is FakeDbException;
        }

        [Fact]
        public void DbConflicts_RegisterTwice_NoOp_PostgresClassificationUnchanged()
        {
            DbConflicts.Register(new FakeClassifier());
            DbConflicts.Register(new FakeClassifier());
            Interlocked.Exchange(ref FakeClassifier.Calls, 0);
            Assert.Equal(new DbConflict(ConflictKind.Unique, "fake"), DbConflicts.Classify(new FakeDbException()));
            Assert.Equal(1, FakeClassifier.Calls); // once registered, not twice
            Assert.True(DbConflicts.IsConnectionFailure(new DbUpdateException("x", new FakeDbException())));
            var pg = new PostgresException("failed", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: Constraints.ApplicationKey);
            Interlocked.Exchange(ref FakeClassifier.Calls, 0);
            Assert.Equal(new DbConflict(ConflictKind.Unique, Constraints.ApplicationKey), DbConflicts.Classify(pg));
            Assert.Equal(0, FakeClassifier.Calls); // PostgreSQL's own check answers first
        }

        [Fact]
        public void DbConflicts_UnknownException_Null()
        {
            Assert.Null(DbConflicts.Classify(new InvalidOperationException("nothing to do with the database")));
            Assert.False(DbConflicts.IsConnectionFailure(new InvalidOperationException("nothing to do with the database")));
        }

        // ---- The model hook

        [Fact]
        public void ModelCache_FakeProviderExtension_DistinctModel_PostgresModelUnaffected()
        {
            static NotificationsDbContext Postgres()
            {
                var options = new DbContextOptionsBuilder<NotificationsDbContext>();
                NotificationsDbContext.Configure(options, "Host=model-only;Database=none");
                return new NotificationsDbContext(options.Options);
            }

            static NotificationsDbContext Fake()
            {
                var options = new DbContextOptionsBuilder<NotificationsDbContext>();
                NotificationsDbContext.Configure(options, "Host=model-only;Database=none");
                ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                    new NotificationsModelExtension("Fake", model => model.Ignore<ThrottleEntry>()));
                return new NotificationsDbContext(options.Options);
            }

            using (var before = Postgres())
            {
                Assert.NotNull(before.Model.FindEntityType(typeof(ThrottleEntry)));
            }
            using (var fake = Fake())
            {
                Assert.Null(fake.Model.FindEntityType(typeof(ThrottleEntry)));
            }
            using (var after = Postgres())
            {
                Assert.NotNull(after.Model.FindEntityType(typeof(ThrottleEntry)));
            }
            using (var again = Fake())
            {
                Assert.Null(again.Model.FindEntityType(typeof(ThrottleEntry)));
            }
        }

        // ---- PostgreSQL's database and the embedded host's choice

        private sealed class OtherConnection : DbConnection
        {
            [System.Diagnostics.CodeAnalysis.AllowNull]
            public override string ConnectionString { get; set; } = "";
            public override string Database => "";
            public override string DataSource => "";
            public override string ServerVersion => "";
            public override ConnectionState State => ConnectionState.Closed;
            public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
            public override void Close()
            {
            }
            public override void Open() => throw new NotSupportedException();
            protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
            protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
        }

        [Fact]
        public void Embedded_HostConnectionOfOtherType_ThrowsNamingBoth()
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                PostgresNotificationsDatabase.Instance.Configure(new DbContextOptionsBuilder<NotificationsDbContext>(), new OtherConnection()));
            Assert.Contains(typeof(OtherConnection).FullName!, ex.Message, StringComparison.Ordinal);
            Assert.Contains(typeof(NpgsqlConnection).FullName!, ex.Message, StringComparison.Ordinal);
            using var own = new NpgsqlConnection("Host=model-only;Database=none");
            PostgresNotificationsDatabase.Instance.Configure(new DbContextOptionsBuilder<NotificationsDbContext>(), own);
        }

        private static void Embedded(IServiceCollection services, IConfiguration configuration, INotificationsDatabase? database = null)
            => services.AddJuiceNotificationsEmbedded(configuration, o =>
            {
                o.ConnectionString = "Host=localhost;Database=none";
                o.TenantId = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
                o.ApplicationKey = "host";
                o.ApplicationName = "The host";
                o.Database = database;
            });

        [Fact]
        public void Embedded_Default_RegistersPostgresClaimStoreAndSql()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            Embedded(services, Section(null));
            Assert.Contains(services, d => d.ServiceType == typeof(IClaimStore) && d.ImplementationType == typeof(PostgresClaimStore) && d.Lifetime == ServiceLifetime.Scoped);
            Assert.Contains(services, d => d.ServiceType == typeof(INotificationsSql) && d.Lifetime == ServiceLifetime.Singleton);
            using var provider = services.BuildServiceProvider();
            Assert.IsType<PostgresSql>(provider.GetRequiredService<INotificationsSql>());
        }

        [Fact]
        public void Embedded_ProviderInConfigurationThatDisagrees_FailsAtStart()
        {
            Assert.Throws<InvalidOperationException>(() => Embedded(new ServiceCollection(), Section("SqlServer")));
            Assert.Throws<InvalidOperationException>(() => Embedded(new ServiceCollection(), Section("PostgreSQL"), new Named("SqlServer")));
            Embedded(new ServiceCollection(), Section("postgresql"));
            Embedded(new ServiceCollection(), Section(" sqlserver\r"), new Named("SqlServer"));
        }
    }
}
