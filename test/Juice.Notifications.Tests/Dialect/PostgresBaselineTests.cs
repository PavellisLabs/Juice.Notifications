using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
        /// <summary>The last migration of release 0; later ones add to what it left.</summary>
        private const string LastRelease0Migration = "20261128072259_AddSubscriberRoles";

        /// <summary>The SHA-256 of the migration script up to <see cref="LastRelease0Migration"/>, without the EF version each history row records
        /// (an EF patch release changes it, not the schema).</summary>
        private const string MigrationScriptHash = "CC9539D90C141B8C16A2C275820935C0E7ACE6505A691980113503B827201138";

        /// <summary>The SHA-256 of the sorted registrations of the default embedded host at release 0 (without <c>INotificationsSql</c>, which is new), type names without assembly versions (the same at 0.1.0 and 0.2.0).</summary>
        private const string EmbeddedRegistrationsHash = "0417913CEBDF6D0E866C513C90DBD19FDCFF1DAA00075F5E8BA7E15619354013";

        private static NotificationsDbContext Context()
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            NotificationsDbContext.Configure(options, "Host=model-only;Database=none");
            return new NotificationsDbContext(options.Options);
        }

        /// <summary>A type's name without assembly versions: <c>FullName</c> of a generic type carries its arguments' assembly-qualified names,
        /// so the hash would change with every package version.</summary>
        private static string Name(Type type) => type.IsGenericType && !type.IsGenericTypeDefinition
            ? $"{type.GetGenericTypeDefinition().FullName}[{string.Join(",", type.GetGenericArguments().Select(Name))}]"
            : type.FullName ?? type.Name;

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
            var script = Regex.Replace(db.GetService<IMigrator>().GenerateScript(toMigration: LastRelease0Migration), @"(?m)^(VALUES \('\d{14}_\w+', ')[^']+('\);)", "$1$2");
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
                $"{Name(d.ServiceType)}|{(d.ImplementationType is { } t ? Name(t) : d.ImplementationInstance is not null ? "instance:" + Name(d.ImplementationInstance.GetType()) : "factory")}|{d.Lifetime}|{d.IsKeyedService}")
                .Order(StringComparer.Ordinal).ToList();
            var hash = Sha256(string.Join("\n", lines));
            Assert.True(EmbeddedRegistrationsHash == hash, $"The embedded host's registrations changed ({lines.Count} of them). Their hash is {hash}.");
        }
    }
}
