using System.Text.Json;
using Juice.Notifications.Embedded;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static Juice.Notifications.IntegrationTests.EmbeddedHostTests;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>The embedded host on SQL Server (design D17, owner decision 6): the host's own database, its own context, the pipeline's schema beside it.</summary>
    public sealed class EmbeddedSqlServerTests : IAsyncLifetime
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private readonly ScratchDatabase _database = new();

        private static NotificationToSend Notification(string key) => new("host.thing.happened", key) { Data = JsonSerializer.SerializeToElement(new { n = 1 }) };

        public async ValueTask InitializeAsync()
        {
            if (!LocalStack.Available || !LocalStack.IsSqlServer)
            {
                return;
            }
            await _database.InitializeAsync();
            // The host's own schema and table, beside the pipeline's: a host built on SQL Server before the pipeline came.
            await using var db = new HostDbContext(LocalStack.UseHostDatabase(new DbContextOptionsBuilder<HostDbContext>(), _database.ConnectionString).Options);
            await db.Database.ExecuteSqlRawAsync("EXEC('CREATE SCHEMA host'); CREATE TABLE host.things (id uniqueidentifier PRIMARY KEY, name nvarchar(200) NOT NULL);", Ct);
        }

        public ValueTask DisposeAsync() => _database.DisposeAsync();

        [Fact]
        public async Task Embedded_SqlServer_SendInHostTransaction_RollbackLeavesNothing()
        {
            LocalStack.RequireSqlServer();
            await using var host = await EmbeddedHost.StartAsync(_database.ConnectionString, runStages: false);

            await host.InTransactionAsync(async (db, client) =>
            {
                db.Things.Add(new Thing { Id = Guid.CreateVersion7(), Name = "rolled back" });
                await db.SaveChangesAsync(Ct);
                var accepted = await client.SendAsync(Notification("rollback-sql"), Ct);
                Assert.False(accepted.Duplicate);
                return false; // roll back
            });

            await using var notifications = _database.Context();
            Assert.Empty(await notifications.Requests.ToListAsync(Ct));
            Assert.Empty(await notifications.Notifications.ToListAsync(Ct));
            await using var check = host.HostContext();
            Assert.Empty(await check.Things.ToListAsync(Ct));

            // And a send committed is there, with the host's row.
            var id = await host.InTransactionAsync(async (db, client) =>
            {
                db.Things.Add(new Thing { Id = Guid.CreateVersion7(), Name = "committed" });
                await db.SaveChangesAsync(Ct);
                return (await client.SendAsync(Notification("commit-sql"), Ct)).Id;
            });
            await using var after = _database.Context();
            Assert.True(await after.Requests.AnyAsync(r => r.Id == id, Ct));
            await using var things = host.HostContext();
            Assert.Single(await things.Things.ToListAsync(Ct));
        }

        [Fact]
        public async Task NotMigrated_ProvisioningSaysSo_NothingProvisioned()
        {
            LocalStack.RequireSqlServer();
            const string own = "0193f0aa-0000-7000-8000-0000000e0b01";
            var file = $$"""
                { "tenants": { "{{own}}": {
                    "integrations": { "own": { "channel": "webhook", "kind": "webhook", "secretRef": "{{TestHooks.SecretRef}}",
                                               "targets": { "own-t": { "address": "https://hooks.example.com/own" } } } },
                    "routes": { "own": { "match": { "type": "host.*" }, "targets": ["own-t"] } }
                } } }
                """;
            var failed = await Assert.ThrowsAsync<InvalidOperationException>(
                () => EmbeddedHost.StartAsync(_database.ConnectionString, runStages: false, provisioning: file, migrate: false));
            // Said in words, not as a missing table, and nothing was created.
            Assert.Contains("isn't migrated", failed.Message);
            Assert.Contains("Database:Migrate", failed.Message);
            await using var connection = new SqlConnection(_database.ConnectionString);
            await connection.OpenAsync(Ct);
            await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = 'notifications'", connection);
            Assert.Equal(0, (int)(await command.ExecuteScalarAsync(Ct))!);
        }

        [Fact]
        public async Task Embedded_SqlServer_MigratesAfterHost_OwnHistoryTable()
        {
            LocalStack.RequireSqlServer();
            await using (var host = await EmbeddedHost.StartAsync(_database.ConnectionString, runStages: false))
            {
            }
            await using var connection = new SqlConnection(_database.ConnectionString);
            await connection.OpenAsync(Ct);
            async Task<int> Count(string sql)
            {
                await using var command = new SqlCommand(sql, connection);
                return (int)(await command.ExecuteScalarAsync(Ct))!;
            }
            // The pipeline's tables and its own history are in its schema; the host's table and schema are as the host made them.
            await using var db = _database.Context();
            var migrations = db.Database.GetMigrations().Count();
            Assert.Equal(migrations, await Count("SELECT COUNT(*) FROM notifications.__ef_migrations_history"));
            Assert.Equal(1, await Count("SELECT COUNT(*) FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = 'host' AND t.name = 'things'"));
            Assert.Equal(0, await Count("SELECT COUNT(*) FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = 'host' AND t.name <> 'things'"));
            Assert.Equal(0, await Count("SELECT COUNT(*) FROM sys.tables WHERE name = '__EFMigrationsHistory'"));
            // A second start finds it migrated and applies nothing.
            await using (var again = await EmbeddedHost.StartAsync(_database.ConnectionString, runStages: false))
            {
            }
            Assert.Equal(migrations, await Count("SELECT COUNT(*) FROM notifications.__ef_migrations_history"));
        }
    }
}
