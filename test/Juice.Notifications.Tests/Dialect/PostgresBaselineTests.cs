using System.Security.Cryptography;
using System.Text;
using Juice.Notifications.Data;
using Juice.Notifications.Embedded;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Juice.Notifications.Tests.Dialect
{
    /// <summary>
    /// PostgreSQL is what it was before the dialect seam (P4b-A): the same model, the same migrations, the same configuration, the same
    /// registrations. The expected values were taken from release 0 (dbc383a) by running these same tests there. They never connect.
    /// </summary>
    public sealed class PostgresBaselineTests
    {
        /// <summary>The SHA-256 of <c>IMigrator.GenerateScript()</c> at release 0.</summary>
        private const string MigrationScriptHash = "439793F3AE40A2129FE6E3CEE708378D114DCE02B422EB2EDECAE814EA7EBF1F";

        /// <summary>The SHA-256 of the sorted registrations of the default embedded host at release 0 (without <c>INotificationsSql</c>, which is new).</summary>
        private const string EmbeddedRegistrationsHash = "C7755D41DCEEB53C68A52A805FC9290F6D641283FE0CC38AE1452DF3C42ECF5E";

        private static NotificationsDbContext Context()
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            NotificationsDbContext.Configure(options, "Host=model-only;Database=none");
            return new NotificationsDbContext(options.Options);
        }

        private static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n", StringComparison.Ordinal))));

        [Fact]
        public void PostgresModel_NoPendingChanges_SnapshotUnchanged()
        {
            using var db = Context();
            Assert.False(db.Database.HasPendingModelChanges(), "The model differs from the migrations' snapshot: a model change needs a migration.");
        }

        [Fact]
        public void PostgresMigrationScript_HashEqualsRelease0()
        {
            using var db = Context();
            var script = db.GetService<IMigrator>().GenerateScript();
            Assert.True(MigrationScriptHash == Sha256(script), $"The PostgreSQL migration script changed. Its hash is {Sha256(script)}.");
        }

        [Fact]
        public void Configure_StaticOverloads_StillNpgsql_SameMigrationsAssemblyAndHistoryTable()
        {
            var byString = new DbContextOptionsBuilder<NotificationsDbContext>();
            NotificationsDbContext.Configure(byString, "Host=model-only;Database=none");
            using var connection = new NpgsqlConnection("Host=model-only;Database=none");
            var byConnection = new DbContextOptionsBuilder<NotificationsDbContext>();
            NotificationsDbContext.Configure(byConnection, connection);
            foreach (var options in new[] { byString.Options, byConnection.Options })
            {
                var relational = options.Extensions.OfType<RelationalOptionsExtension>().Single();
                Assert.Equal("Juice.Notifications.EF.PostgreSQL", relational.MigrationsAssembly);
                Assert.Equal("__ef_migrations_history", relational.MigrationsHistoryTableName);
                Assert.Equal("notifications", relational.MigrationsHistoryTableSchema);
                using var db = new NotificationsDbContext((DbContextOptions<NotificationsDbContext>)options);
                Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", db.Database.ProviderName);
            }
        }

        [Fact]
        public void Embedded_Default_RegistrationsEqualRelease0()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddJuiceNotificationsEmbedded(new ConfigurationBuilder().Build(), o =>
            {
                o.ConnectionString = "Host=localhost;Database=none";
                o.TenantId = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
                o.ApplicationKey = "host";
                o.ApplicationName = "The host";
            });
            var lines = services.Where(d => d.ServiceType.Name != "INotificationsSql").Select(d =>
                $"{d.ServiceType.FullName}|{d.ImplementationType?.FullName ?? (d.ImplementationInstance is not null ? "instance:" + d.ImplementationInstance.GetType().FullName : "factory")}|{d.Lifetime}|{d.IsKeyedService}")
                .Order(StringComparer.Ordinal).ToList();
            var hash = Sha256(string.Join("\n", lines));
            Assert.True(EmbeddedRegistrationsHash == hash, $"The embedded host's registrations changed ({lines.Count} of them). Their hash is {hash}.");
        }
    }
}
