using System.Text.Json;
using Juice.Notifications.Data;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>What a JSON column gives back, on either database: the same document, the same hash (design D17: jsonb on PostgreSQL, nvarchar(max) on SQL Server).</summary>
    public sealed class JsonColumnsTests : IAsyncLifetime
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private readonly ScratchDatabase _database = new();

        public async ValueTask InitializeAsync()
        {
            if (!LocalStack.Available)
            {
                return;
            }
            await _database.InitializeAsync();
            await using var db = await _database.MigratedAsync();
        }

        public ValueTask DisposeAsync() => _database.DisposeAsync();

        [Fact]
        public async Task JsonColumns_StoredAsSent_SettingsAndSchemaHashEqualAcrossProviders()
        {
            LocalStack.RequireAvailable();
            // Spacing, key order and an escaped character: jsonb rewrites the first two, SQL Server keeps the text as sent.
            const string settings = """{ "b" : 2,"a":  [1, 2], "s": "café 😀" }""";
            const string schema = """{ "type" : "object", "properties": { "n": { "type":"integer" } } }""";
            var app = Seed.Application("json");
            var type = new NotificationType
            {
                ApplicationId = app.Id, Key = "json.thing", Version = 1, Name = "json", Category = "test", DisplayGroup = DisplayGroups.General, Priority = NotificationPriority.Normal,
                Schema = schema, SchemaHash = "h", Workflow = """[{"step":"send"}]""", DeclarationHash = "d", CreatedAt = Seed.Now,
            };
            var integration = Seed.Integration(TwoTenantDatabase.TenantA, "json-hook");
            integration.Settings = settings;
            await using (var db = _database.Context())
            {
                db.AddRange(app, type, integration);
                await db.SaveChangesAsync(Ct);
            }
            await using var read = _database.Context();
            var storedSettings = (await read.Integrations.AsNoTracking().SingleAsync(i => i.Id == integration.Id, Ct)).Settings;
            var storedSchema = (await read.Types.AsNoTracking().SingleAsync(t => t.Id == type.Id, Ct)).Schema;

            // The hash of what comes back is the hash of what went in, however the database spaces it.
            Assert.Equal(CanonicalJson.Hash(JsonDocument.Parse(settings).RootElement), CanonicalJson.Hash(JsonDocument.Parse(storedSettings).RootElement));
            Assert.Equal(CanonicalJson.Hash(JsonDocument.Parse(schema).RootElement), CanonicalJson.Hash(JsonDocument.Parse(storedSchema).RootElement));
            Assert.Equal(JsonSerializer.Serialize(JsonDocument.Parse(settings).RootElement.GetProperty("s")), JsonSerializer.Serialize(JsonDocument.Parse(storedSettings).RootElement.GetProperty("s")));
            if (LocalStack.IsSqlServer)
            {
                Assert.Equal(settings, storedSettings); // as sent, byte for byte
                Assert.Equal(schema, storedSchema);
            }
        }
    }
}
