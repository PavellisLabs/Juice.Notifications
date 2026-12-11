using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>The SQL Server provider against a real server (phase 4b): its own scratch database; skipped unless the run is on SQL Server.</summary>
    public sealed class SqlServerLiveTests : IAsyncLifetime
    {
        private static readonly Guid A = TwoTenantDatabase.TenantA;
        private static readonly Guid B = TwoTenantDatabase.TenantB;
        private readonly ScratchDatabase _database = new();
        private readonly SqlServerSql _sql = new();
        private Guid _app;
        private Guid _type;
        private Guid _integrationA;
        private CancellationToken Ct => TestContext.Current.CancellationToken;

        public async ValueTask InitializeAsync()
        {
            if (!LocalStack.Available || !LocalStack.IsSqlServer)
            {
                return;
            }
            await _database.InitializeAsync();
            await using var db = await _database.MigratedAsync();
            var app = Seed.Application("live");
            var type = Seed.Type(app.Id, "live.thing");
            var integration = Seed.Integration(A);
            db.AddRange(app, type, integration, Seed.Integration(B),
                new ApplicationTenant { ApplicationId = app.Id, TenantId = A, LinkedAt = Seed.Now },
                new ApplicationTenant { ApplicationId = app.Id, TenantId = B, LinkedAt = Seed.Now });
            await db.SaveChangesAsync();
            (_app, _type, _integrationA) = (app.Id, type.Id, integration.Id);
        }

        public ValueTask DisposeAsync() => _database.DisposeAsync();

        private Guid _subscriber;

        /// <summary>An id made of a two-digit prefix and the round: the same one in the statement, in the setup and in the count.</summary>
        private static Guid Key(string prefix, int n) => Guid.Parse($"0193f0{prefix}-0000-7000-8000-{n:D12}");

        private async Task EnsureSubscriberAsync()
        {
            if (_subscriber != default)
            {
                return;
            }
            await using var db = _database.Context();
            var person = new Subscriber { TenantId = A, Source = "local", ExternalId = "live-person" };
            db.Add(person);
            await db.SaveChangesAsync(Ct);
            _subscriber = person.Id;
        }

        /// <summary>What the rows a case's statement points at need first (a person, a delivery, an item): made once for the round, before the two race.</summary>
        private async Task PrepareAsync(string name, int n)
        {
            await EnsureSubscriberAsync();
            await using var db = _database.Context();
            Delivery MakeDelivery(Guid id) => new()
            {
                Id = id, TenantId = A, Channel = Channels.Webhook, IntegrationId = _integrationA, DestinationKey = "prep", DestinationSnapshot = "s", Locale = "en", RendererVersion = "t",
                Content = "{}", CreatedAt = Seed.Now,
            };
            switch (name)
            {
                case "verification code":
                    await _sql.ChatContactPointUpsertAsync(db, A, Key("ee", n), _subscriber, "telegram", "enc", "vp" + n, "k1", "m", Seed.Now, "chat-link", "Ok", Ct);
                    break;
                case "inbox item":
                    db.Add(MakeDelivery(Key("d1", n)));
                    await db.SaveChangesAsync(Ct);
                    break;
                case "inbox interaction":
                    db.Add(MakeDelivery(Key("d2", n)));
                    await db.SaveChangesAsync(Ct);
                    await _sql.InboxItemInsertAsync(db, A, Key("a1", n), _subscriber, Key("d2", n), "type", "t", "b", null, null, false, "Normal", Seed.Now, Ct);
                    break;
                case "roles":
                    db.Add(new Subscriber { Id = Key("5b", n), TenantId = A, Source = "local", ExternalId = "role-person-" + n });
                    await db.SaveChangesAsync(Ct);
                    break;
            }
        }

        private async Task<T> ScalarAsync<T>(string sql, params SqlParameter[] parameters)
        {
            await using var connection = new SqlConnection(_database.ConnectionString);
            await connection.OpenAsync(Ct);
            await using var command = new SqlCommand(sql, connection);
            command.Parameters.AddRange(parameters);
            var value = await command.ExecuteScalarAsync(Ct);
            return value is T same ? same : (T)Convert.ChangeType(value ?? default(T)!, typeof(T));
        }

        private static SqlServerClaimStore Claims(NotificationsDbContext db) => new(db);

        // ------------------------------------------------------------------ migrations

        [Fact]
        public async Task Migrate_EmptyDatabase_HistoryInNotificationsSchema()
        {
            LocalStack.RequireSqlServer();
            await using var db = _database.Context();
            Assert.Equal(db.Database.GetMigrations().Count(), await ScalarAsync<int>("SELECT COUNT(*) FROM notifications.__ef_migrations_history"));
            Assert.Equal(0, await ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = '__EFMigrationsHistory'"));
            Assert.Equal(1, await ScalarAsync<int>("SELECT COUNT(*) FROM sys.objects WHERE name = 'inbox_group' AND type = 'FN'"));
        }

        [Fact]
        public async Task Migrate_TwoReplicasAtOnce_OneApplies()
        {
            LocalStack.RequireSqlServer();
            await using var other = new ScratchDatabase();
            await other.InitializeAsync();
            await using var first = other.Context();
            await using var second = other.Context();
            await Task.WhenAll(first.Database.MigrateAsync(Ct), second.Database.MigrateAsync(Ct));
            await using var check = other.Context();
            Assert.Equal(check.Database.GetMigrations(), await check.Database.GetAppliedMigrationsAsync(Ct));
        }

        [Fact]
        public async Task StartWithoutRcsi_FailsWithMessage()
        {
            LocalStack.RequireSqlServer();
            var name = "notifications_norcsi_" + Guid.NewGuid().ToString("N")[..8];
            await using (var master = new SqlConnection(LocalStack.ServerConnectionString("master")))
            {
                await master.OpenAsync(Ct);
                await using var create = new SqlCommand($"CREATE DATABASE [{name}]", master);
                await create.ExecuteNonQueryAsync(Ct);
            }
            try
            {
                var options = new DbContextOptionsBuilder<NotificationsDbContext>();
                LocalStack.Database.Configure(options, LocalStack.ServerConnectionString(name));
                // The migration says so, before it makes anything.
                await using var db = new NotificationsDbContext(options.Options);
                var failure = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.MigrateAsync(Ct));
                Assert.Contains("READ_COMMITTED_SNAPSHOT", failure.ToString());
                // And the host's start check does too.
                var services = new ServiceCollection().AddLogging();
                services.AddScoped(_ => new NotificationsDbContext(options.Options));
                await using var provider = services.BuildServiceProvider();
                var check = new ReadCommittedSnapshotCheck(provider, NullLogger<ReadCommittedSnapshotCheck>.Instance);
                var start = await Assert.ThrowsAsync<InvalidOperationException>(() => check.StartingAsync(Ct));
                Assert.Contains("READ_COMMITTED_SNAPSHOT", start.Message);
                Assert.Contains(name, start.Message);
            }
            finally
            {
                SqlConnection.ClearAllPools();
                await using var master = new SqlConnection(LocalStack.ServerConnectionString("master"));
                await master.OpenAsync(Ct);
                await using var drop = new SqlCommand($"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]", master);
                await drop.ExecuteNonQueryAsync(Ct);
            }
        }

        // ------------------------------------------------------------------ times, ids, text

        [Fact]
        public async Task DateTimeOffset_Plus0700_SameInstant_StoredUtc()
        {
            LocalStack.RequireSqlServer();
            var instant = new DateTimeOffset(2026, 11, 29, 17, 30, 15, TimeSpan.FromHours(7)).AddTicks(1234);
            var key = "tz-" + Guid.NewGuid().ToString("N")[..8];
            await using (var db = _database.Context())
            {
                db.Add(new Application { Key = key, Name = key, ClientId = key + "-c", CreatedAt = instant, UpdatedAt = instant });
                await db.SaveChangesAsync(Ct);
            }
            Assert.Equal(0, await ScalarAsync<int>("SELECT DATEPART(TZOFFSET, created_at) FROM notifications.applications WHERE [key] = @k", new SqlParameter("k", key)));
            await using var read = _database.Context();
            Assert.Equal(instant, (await read.Applications.AsNoTracking().SingleAsync(a => a.Key == key, Ct)).CreatedAt);
        }

        [Fact]
        public async Task NewestFirstPaging_ByIdDescending_IsCreationOrderReversed()
        {
            LocalStack.RequireSqlServer();
            var start = DateTimeOffset.UtcNow;
            var ids = Enumerable.Range(0, 60).Select(i => Guid.CreateVersion7(start.AddMilliseconds(i * 5))).ToList();
            await using (var db = _database.Context())
            {
                db.AddRange(ids.Select(id => new Delivery
                {
                    Id = id, TenantId = A, Channel = Channels.Webhook, IntegrationId = _integrationA, DestinationKey = "k", DestinationSnapshot = "s", Locale = "en",
                    RendererVersion = "t", Content = "{}", CreatedAt = Seed.Now,
                }));
                await db.SaveChangesAsync(Ct);
            }
            await using var read = _database.Context();
            var page = await read.Deliveries.AsNoTracking().Where(d => d.TenantId == A && ids.Contains(d.Id)).OrderByDescending(d => d.Id).Take(25).Select(d => d.Id).ToListAsync(Ct);
            Assert.Equal(Enumerable.Reverse(ids).Take(25), page);
            // The keyset: the next page, after the last of this one.
            var last = page[^1];
            var next = await read.Deliveries.AsNoTracking().Where(d => d.TenantId == A && ids.Contains(d.Id) && d.Id < last).OrderByDescending(d => d.Id).Take(5).Select(d => d.Id).ToListAsync(Ct);
            Assert.Equal(Enumerable.Reverse(ids).Skip(25).Take(5), next);
        }

        [Fact]
        public async Task Keys_OpsVsOPS_BothAllowed_AsPostgres()
        {
            LocalStack.RequireSqlServer();
            await using var db = _database.Context();
            db.AddRange(Seed.Integration(A, "Ops"), Seed.Integration(A, "OPS"), Seed.Integration(A, "ops"));
            await db.SaveChangesAsync(Ct);
            Assert.Equal(3, await db.Integrations.CountAsync(i => i.TenantId == A && (i.Key == "Ops" || i.Key == "OPS" || i.Key == "ops"), Ct));
            Assert.Equal(1, await db.Integrations.CountAsync(i => i.TenantId == A && i.Key == "OPS", Ct));
        }

        [Fact]
        public async Task Keys_TrailingSpace_SameAnswerAsPostgres()
        {
            LocalStack.RequireSqlServer();
            // SQL Server compares 'ops' and 'ops ' as equal, PostgreSQL does not. The keys people name things by (printable, no spaces) never reach it:
            Assert.True(Intake.RequestRules.IsKey("ops"));
            Assert.False(Intake.RequestRules.IsKey("ops "));
            Assert.False(Intake.RequestRules.IsKey(" ops"));
            // A person's id is refused with surrounding space too (owner decision, 29 Nov): the API's answer is the same 400 on both databases
            // (PeopleApiTests). Below that rule the database's own comparison shows: one subscriber, one row of the unique identity, where
            // PostgreSQL would have two. So no such id gets this far.
            Assert.False(Intake.RequestRules.IsRecipientId("ann "));
            Assert.False(Intake.RequestRules.IsRecipientId(" ann"));
            Assert.False(Intake.RequestRules.IsRecipientId("ann "));
            Assert.True(Intake.RequestRules.IsRecipientId("ann smith"));
            await using var db = _database.Context();
            await _sql.SubscribersUpsertAsync(db, A, Seed.Now, [Guid.CreateVersion7()], ["local"], ["ann"], ["Ann"], [null], [null], Ct);
            await _sql.SubscribersUpsertAsync(db, A, Seed.Now, [Guid.CreateVersion7()], ["local"], ["ann "], ["Ann again"], [null], [null], Ct);
            Assert.Equal(1, await ScalarAsync<int>("SELECT COUNT(*) FROM notifications.subscribers WHERE tenant_id = @t AND external_id LIKE 'ann%'", Parameter(A)));
        }

        [Fact]
        public async Task Text_NulAndLoneSurrogate_RefusedAsOnPostgres_SupplementaryRoundTrips()
        {
            LocalStack.RequireSqlServer();
            // Refused before the database, whichever it is: SQL Server would store a NUL, so the validation is the only guard.
            Assert.False(Intake.RequestRules.IsRecipientId("a\0b"));
            Assert.False(Intake.RequestRules.IsRecipientId("half\ud83d"));
            Assert.False(Intake.RequestRules.IsWellFormed("\ude00 alone"));
            Assert.True(Intake.RequestRules.IsWellFormed("😀 pair"));
            // A supplementary character (an emoji, outside the BMP) is stored and read back whole, and is one character to the collation.
            var key = "sup-" + Guid.NewGuid().ToString("N")[..6];
            const string name = "face 😀 and 𝔸";
            await using (var db = _database.Context())
            {
                db.Add(new Application { Key = key, Name = name, ClientId = key + "-c", CreatedAt = Seed.Now, UpdatedAt = Seed.Now });
                await db.SaveChangesAsync(Ct);
            }
            await using var read = _database.Context();
            Assert.Equal(name, (await read.Applications.AsNoTracking().SingleAsync(a => a.Key == key, Ct)).Name);
            Assert.Equal(1, await read.Applications.CountAsync(a => a.Name == name, Ct));
        }

        [Fact]
        public async Task ProviderCallback_LatestDelivery_SameAsPostgres()
        {
            LocalStack.RequireSqlServer();
            var message = "msg-" + Guid.NewGuid().ToString("N");
            var start = DateTimeOffset.UtcNow;
            var ids = Enumerable.Range(0, 5).Select(i => Guid.CreateVersion7(start.AddMilliseconds(i * 10))).ToList();
            await using (var db = _database.Context())
            {
                // Written in a scrambled order: "latest" is by id (time), not by when the row was inserted.
                foreach (var id in ids.OrderBy(_ => Random.Shared.Next()))
                {
                    db.Add(new Delivery
                    {
                        Id = id, TenantId = A, Channel = Channels.Webhook, IntegrationId = _integrationA, DestinationKey = "cb", DestinationSnapshot = "s", Locale = "en",
                        RendererVersion = "t", Content = "{}", CreatedAt = Seed.Now, ProviderMessageId = message,
                    });
                }
                await db.SaveChangesAsync(Ct);
            }
            await using var read = _database.Context();
            // As ProviderCallbacks reads it.
            var latest = await read.Deliveries.Where(d => d.TenantId == A && d.ProviderMessageId == message && d.IntegrationId == _integrationA)
                .OrderByDescending(d => d.Id).FirstOrDefaultAsync(Ct);
            Assert.Equal(ids[^1], latest!.Id);
        }

        private async Task<(Guid Correlation, Guid Held, Guid Free)> SeedEscalationsAsync(Guid tenant)
        {
            await using var db = _database.Context();
            var correlation = new Correlation { TenantId = tenant, ApplicationId = _app, Key = "esc-" + Guid.NewGuid().ToString("N")[..6], CreatedAt = Seed.Now, LastRequestAt = Seed.Now, UpdatedAt = Seed.Now };
            var request = Seed.Request(tenant, _app, _type, Guid.NewGuid().ToString("N"));
            var notification = Seed.Notification(tenant, request.Id);
            db.AddRange(correlation, request, notification);
            await db.SaveChangesAsync(Ct);
            Escalation Make(DateTimeOffset? heldAt) => new()
            {
                TenantId = tenant, NotificationId = notification.Id, CorrelationId = correlation.Id, PolicyId = Guid.CreateVersion7(), State = EscalationState.Running,
                NextAt = heldAt is null ? Seed.Now : null, HeldAt = heldAt, ClaimedBy = "w", LeaseUntil = Seed.Now.AddMinutes(5), CreatedAt = Seed.Now, UpdatedAt = Seed.Now,
            };
            var held = Make(Seed.Now);
            // One escalation per notification: the free one has a notification of its own.
            await using var more = _database.Context();
            var otherRequest = Seed.Request(tenant, _app, _type, Guid.NewGuid().ToString("N"));
            var otherNotification = Seed.Notification(tenant, otherRequest.Id);
            more.AddRange(otherRequest, otherNotification);
            await more.SaveChangesAsync(Ct);
            var freeEscalation = new Escalation
            {
                TenantId = tenant, NotificationId = otherNotification.Id, CorrelationId = correlation.Id, PolicyId = Guid.CreateVersion7(), State = EscalationState.Running,
                NextAt = Seed.Now, ClaimedBy = "w", LeaseUntil = Seed.Now.AddMinutes(5), CreatedAt = Seed.Now, UpdatedAt = Seed.Now,
            };
            more.AddRange(held, freeEscalation);
            await more.SaveChangesAsync(Ct);
            return (correlation.Id, held.Id, freeEscalation.Id);
        }

        [Fact]
        public async Task HoldRelease_SameRowsAsPostgres()
        {
            LocalStack.RequireSqlServer();
            var (correlation, held, free) = await SeedEscalationsAsync(A);
            var (otherCorrelation, otherHeld, _) = await SeedEscalationsAsync(B);
            var running = EscalationState.Running.ToString();
            await using var db = _database.Context();
            // A hold's save fences every running escalation: claims cleared, versions moved on, both rows, this correlation's only.
            Assert.Equal(2, await _sql.CorrelationEscalationsFenceAsync(db, A, correlation, running, Seed.Now.AddHours(1), Ct));
            // A release makes the parked one due now, and only that one.
            Assert.Equal(1, await _sql.CorrelationEscalationsResumeAsync(db, A, correlation, running, Seed.Now.AddHours(2), Ct));
            await using var read = _database.Context();
            var rows = await read.Escalations.AsNoTracking().Where(e => e.TenantId == A && e.CorrelationId == correlation).ToDictionaryAsync(e => e.Id, Ct);
            Assert.Equal((Seed.Now.AddHours(2), null, null, 2), (rows[held].NextAt, rows[held].HeldAt, rows[held].ClaimedBy, rows[held].Version));
            Assert.Equal((Seed.Now, null, 1), (rows[free].NextAt, rows[free].ClaimedBy, rows[free].Version));
            // The other tenant's correlation was never named: untouched, claim and hold kept.
            var theirs = await read.Escalations.AsNoTracking().SingleAsync(e => e.TenantId == B && e.Id == otherHeld, Ct);
            Assert.Equal(("w", 0), (theirs.ClaimedBy, theirs.Version));
            Assert.NotNull(theirs.HeldAt);
            Assert.Equal(0, await _sql.CorrelationEscalationsFenceAsync(db, A, otherCorrelation, running, Seed.Now, Ct)); // a tenant's name for another's id
        }

        [Fact]
        public async Task EscalationFence_StaleWriteLoses()
        {
            LocalStack.RequireSqlServer();
            var (correlation, _, free) = await SeedEscalationsAsync(A);
            await using var worker = _database.Context();
            var stale = await worker.Escalations.SingleAsync(e => e.TenantId == A && e.Id == free, Ct);
            await using (var fence = _database.Context())
            {
                await _sql.CorrelationEscalationsFenceAsync(fence, A, correlation, EscalationState.Running.ToString(), Seed.Now, Ct);
            }
            // The worker that read the row before the fence saves its step: the version it holds is gone, so it affects nothing.
            stale.NextStep = 3;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => worker.SaveChangesAsync(Ct));
        }

        [Fact]
        public async Task Cancel_StatementInFlight_IsACancellation_NotASqlException()
        {
            LocalStack.RequireSqlServer();
            var key = "cancel-" + Guid.NewGuid().ToString("N")[..8];
            await using var holder = _database.Context();
            await using var transaction = await holder.Database.BeginTransactionAsync(Ct);
            // The key's range is held, uncommitted: the next upsert of it waits.
            await _sql.CorrelationUpsertAsync(holder, A, Guid.CreateVersion7(), _app, key, "Open", Seed.Now, Ct);
            await using var other = _database.Context();
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            // As a stopping host cancels a stage's statement: a cancellation, which every loop of the pipeline treats as stopping; SqlClient's own
            // error for it ("Operation cancelled by user", a SqlException) would stop a host whose background service doesn't catch it.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _sql.CorrelationUpsertAsync(other, A, Guid.CreateVersion7(), _app, key, "Open", Seed.Now, cancel.Token));
            await transaction.RollbackAsync(Ct);

            // And a lock waited for (sp_getapplock, through EF): the same.
            await using var first = _database.Context();
            await using var firstTransaction = await first.Database.BeginTransactionAsync(Ct);
            await _sql.Locks.LockAsync(first, LockSpace.Throttle, key, shared: false, Ct);
            await using var second = _database.Context();
            await using var secondTransaction = await second.Database.BeginTransactionAsync(Ct);
            using var cancelLock = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _sql.Locks.LockAsync(second, LockSpace.Throttle, key, shared: false, cancelLock.Token));
            await secondTransaction.RollbackAsync(Ct);
            await firstTransaction.RollbackAsync(Ct);
        }

        [Fact]
        public async Task Collate_C_UTF16UnitOrder_SupplementaryBeforeU_E000_DocumentedDifference()
        {
            LocalStack.RequireSqlServer();
            // "C" (code point order on PostgreSQL) is a binary collation here: UTF-16 code unit order, StringComparer.Ordinal's. The same for ASCII,
            // accents and the BMP up to U+D7FF; a supplementary character (a surrogate pair) sorts before U+E000..U+FFFF, where code points put it after.
            var keys = new[] { "k-b", "k-B", "k-é", "k-Ａ", "k-😀", "k-a" };
            foreach (var key in keys)
            {
                await ScalarAsync<int>("INSERT INTO notifications.applications (id, [key], name, client_id, enabled, created_at, updated_at) VALUES (@i, @k, @k, @c, 1, SYSUTCDATETIME(), SYSUTCDATETIME()); SELECT 1",
                    new SqlParameter("i", System.Data.SqlDbType.Binary, 16) { Value = SqlServerIds.Param(Guid.CreateVersion7()) }, new SqlParameter("k", key), new SqlParameter("c", "c-" + key));
            }
            await using var db = _database.Context();
            var ordered = await db.Applications.AsNoTracking().Where(a => keys.Contains(a.Key)).OrderBy(a => Microsoft.EntityFrameworkCore.EF.Functions.Collate(a.Key, "C")).Select(a => a.Key).ToListAsync(Ct);
            Assert.Equal(keys.Order(StringComparer.Ordinal), ordered); // as C# orders them
            Assert.True(ordered.IndexOf("k-😀") < ordered.IndexOf("k-Ａ")); // PostgreSQL: after
            Assert.True(ordered.IndexOf("k-B") < ordered.IndexOf("k-a")); // upper before lower, as bytes
        }

        [Fact]
        public async Task Tenancy_CrossTenantCompositeFk_Rejected()
        {
            LocalStack.RequireSqlServer();
            // A delivery of tenant A through tenant B's integration: the composite key (tenant_id, integration_id) has no such row.
            var integrationOfB = await ScalarAsync<byte[]>("SELECT TOP (1) id FROM notifications.integrations WHERE tenant_id = @t", Parameter(B));
            await using var db = _database.Context();
            db.Add(new Delivery
            {
                TenantId = A, Channel = Channels.Webhook, IntegrationId = SqlServerIds.Read(integrationOfB), DestinationKey = "x", DestinationSnapshot = "s", Locale = "en",
                RendererVersion = "t", Content = "{}", CreatedAt = Seed.Now,
            });
            var failure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
            Assert.Equal(new DbConflict(ConflictKind.ForeignKey, Constraints.DeliveryIntegration), DbConflicts.Classify(failure));
        }

        // ------------------------------------------------------------------ claims

        private async Task<List<Guid>> SeedNotificationsAsync(int count)
        {
            await using var db = _database.Context();
            var ids = new List<Guid>();
            for (var i = 0; i < count; i++)
            {
                var request = Seed.Request(A, _app, _type, Guid.NewGuid().ToString("N"));
                var notification = Seed.Notification(A, request.Id);
                db.AddRange(request, notification);
                ids.Add(notification.Id);
            }
            await db.SaveChangesAsync(Ct);
            return ids;
        }

        [Fact]
        public async Task Lease_OnDatabaseClock_StoredUtc()
        {
            LocalStack.RequireSqlServer();
            await SeedNotificationsAsync(1);
            await using var db = _database.Context();
            var claimed = await Claims(db).ClaimAsync<Notification>("w1", 10, TimeSpan.FromMinutes(5), Seed.Now.AddDays(30), Ct);
            Assert.NotEmpty(claimed);
            var offset = await ScalarAsync<int>("SELECT TOP (1) DATEPART(TZOFFSET, lease_until) FROM notifications.notifications WHERE claimed_by = 'w1'");
            var seconds = await ScalarAsync<int>("SELECT TOP (1) DATEDIFF(SECOND, SYSUTCDATETIME(), lease_until) FROM notifications.notifications WHERE claimed_by = 'w1'");
            Assert.Equal(0, offset);
            Assert.InRange(seconds, 280, 300);
        }

        [Fact]
        public async Task Claim_DeliveriesByPriorityThenDue()
        {
            LocalStack.RequireSqlServer();
            var due = Seed.Now;
            var rows = new[]
            {
                (NotificationPriority.Low, due), (NotificationPriority.Critical, due.AddMinutes(5)), (NotificationPriority.Normal, due), (NotificationPriority.Critical, due),
                (NotificationPriority.High, due.AddMinutes(-5)),
            }.Select(r => new Delivery
            {
                TenantId = A, Channel = Channels.Webhook, IntegrationId = _integrationA, DestinationKey = "prio", DestinationSnapshot = "s", Locale = "en", RendererVersion = "t",
                Content = "{}", CreatedAt = Seed.Now, Priority = r.Item1, NextAt = r.Item2, Status = DeliveryStatus.Pending,
            }).ToList();
            await using (var db = _database.Context())
            {
                db.AddRange(rows);
                await db.SaveChangesAsync(Ct);
            }
            await using var claimDb = _database.Context();
            var order = new List<Guid>();
            for (var i = 0; i < rows.Count; i++)
            {
                order.AddRange((await Claims(claimDb).ClaimAsync<Delivery>("prio", 1, TimeSpan.FromMinutes(1), due.AddHours(1), Ct)).Select(c => c.Id));
            }
            // Critical (due first), Critical, High, Normal, Low.
            Assert.Equal([rows[3].Id, rows[1].Id, rows[4].Id, rows[2].Id, rows[0].Id], order);
        }

        [Fact]
        public async Task Release_40Failures_NoOverflow_CappedAtMax()
        {
            LocalStack.RequireSqlServer();
            await SeedNotificationsAsync(1);
            await using var db = _database.Context();
            var store = Claims(db);
            var now = Seed.Now.AddDays(40);
            var claim = (await store.ClaimAsync<Notification>("fail", 1, TimeSpan.FromMinutes(1), now, Ct)).Single();
            Released? released = null;
            for (var failures = 0; failures < 40; failures++)
            {
                released = await store.ReleaseAsync<Notification>(claim, null, new FailureBackoff(now, TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5)), Ct);
                Assert.NotNull(released);
                Assert.Equal(failures + 1, released!.StepFailures);
                var expected = now + TimeSpan.FromSeconds(Math.Min(5 * Math.Pow(2, Math.Min(failures, 20)), 300));
                Assert.Equal(expected, released.NextAt);
                claim = (await store.ClaimAsync<Notification>("fail", 1, TimeSpan.FromMinutes(1), released.NextAt!.Value.AddSeconds(1), Ct)).Single();
            }
            Assert.Equal(now + TimeSpan.FromMinutes(5), released!.NextAt);
        }

        // ------------------------------------------------------------------ upserts

        [Fact]
        public async Task Upserts_TwoConcurrent_SameKey_OneRow_NoError()
        {
            LocalStack.RequireSqlServer();
            var cases = new List<(string Name, Func<NotificationsDbContext, int, Task> Run, string Count)>
            {
                ("correlation", (db, n) => _sql.CorrelationUpsertAsync(db, A, Guid.CreateVersion7(), _app, "k" + n, "Open", Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.correlations WHERE [key] = 'k{n}'"),
                ("application link", (db, n) => _sql.ApplicationTenantLinkAsync(db, _app, Guid.Parse($"0193f0cc-0000-7000-8000-{n:D12}"), Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.application_tenants WHERE tenant_id = CONVERT(binary(16), '0193f0cc000070008000{N12}', 2)"),
                ("route minute", (db, n) => _sql.StormMinuteCountAsync(db, A, "r" + n, Seed.Now, 1, Ct),
                    "SELECT COUNT(*) FROM notifications.route_minutes WHERE route_key = 'r{n}'"),
                ("storm", (db, n) => _sql.StormStartAsync(db, A, Guid.CreateVersion7(), "s" + n, Seed.Now, 5, 1, Ct),
                    "SELECT COUNT(*) FROM notifications.storms WHERE route_key = 's{n}' AND ended_at IS NULL"),
                ("inbox integration", (db, n) => _sql.InboxIntegrationEnsureAsync(db, A, Guid.CreateVersion7(), "inbox" + n, "inbox", "inbox", "{}", "service", Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.integrations WHERE [key] = 'inbox{n}'"),
                ("subscribers", (db, n) => _sql.SubscribersUpsertAsync(db, A, Seed.Now, [Guid.CreateVersion7()], ["local"], ["u" + n], ["Ann"], [null], [null], Ct),
                    "SELECT COUNT(*) FROM notifications.subscribers WHERE external_id = 'u{n}'"),
                ("display groups", (db, n) => _sql.InboxGroupsSeedAsync(db, Guid.Parse($"0193f0dd-0000-7000-8000-{n:D12}"), Seed.Now, [Guid.CreateVersion7()], ["general"], ["General"], [10], Ct),
                    "SELECT COUNT(*) FROM notifications.display_groups WHERE tenant_id = CONVERT(binary(16), '0193f0dd000070008000{N12}', 2)"),
                ("application", (db, n) => _sql.ApplicationEnsureAsync(db, Guid.CreateVersion7(), "ens" + n, "n", "ens" + n + "-c", Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.applications WHERE [key] = 'ens{n}'"),
                ("chat contact point", (db, n) => _sql.ChatContactPointUpsertAsync(db, A, Guid.CreateVersion7(), _subscriber, "telegram", "enc", "chat" + n, "k1", "m", Seed.Now, "chat-link", "Ok", Ct),
                    "SELECT COUNT(*) FROM notifications.contact_points WHERE address_hash = 'chat{n}'"),
                ("verification code", (db, n) => _sql.VerificationCodeUpsertAsync(db, A, Key("ee", n), "h", Seed.Now, Seed.Now.AddMinutes(10), Seed.Now.AddMinutes(-1), Ct),
                    "SELECT COUNT(*) FROM notifications.contact_verifications WHERE contact_point_id = {ID:ee}"),
                ("device", (db, n) => _sql.DeviceRegisterAsync(db, A, Guid.CreateVersion7(), _subscriber, "fcm", "app", "tok", "dev" + n, "k1", null, Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.device_registrations WHERE token_hash = 'dev{n}'"),
                ("resolver", (db, n) => _sql.ResolverEnsureAsync(db, A, Guid.CreateVersion7(), "res" + n, ["user"], "{}", true, "service", "h", Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.recipient_resolvers WHERE [key] = 'res{n}'"),
                ("contact points", (db, n) => _sql.ContactPointsStoreAsync(db, A, "k1", Seed.Now, "Ok", [Guid.CreateVersion7()], [_subscriber], ["email"], ["enc"], ["cps" + n], [false],
                        ["src"], ["m"], 100, Ct),
                    "SELECT COUNT(*) FROM notifications.contact_points WHERE address_hash = 'cps{n}'"),
                ("inbox item", (db, n) => _sql.InboxItemInsertAsync(db, A, Guid.CreateVersion7(), _subscriber, Key("d1", n), "type", "t", "b", null, null, false, "Normal", Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.inbox_items WHERE delivery_id = {ID:d1}"),
                ("inbox interaction", (db, n) => _sql.InboxInteractionInsertAsync(db, A, Guid.CreateVersion7(), Key("a1", n), Key("d2", n), null, _subscriber, "click", "a", Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.interactions WHERE inbox_item_id = {ID:a1}"),
                ("roles", (db, n) => _sql.SubscriberRolesRecordAsync(db, A, Key("5b", n), ["admin", "ops"], Seed.Now, Ct),
                    "SELECT COUNT(*) FROM notifications.subscriber_roles WHERE subscriber_id = {ID:5b}"),
            };
            var expected = new Dictionary<string, int> { ["roles"] = 2 };
            foreach (var (name, run, count) in cases)
            {
                for (var n = 0; n < 20; n++)
                {
                    await PrepareAsync(name, n);
                    await using var first = _database.Context();
                    await using var second = _database.Context();
                    var results = await Task.WhenAll(Settle(run(first, n)), Settle(run(second, n)));
                    Assert.True(results.All(r => r is null), $"{name} round {n}: {string.Join(" | ", results.Select(r => r?.Message))}");
                    var sql = System.Text.RegularExpressions.Regex.Replace(count, @"\{ID:(\w\w)\}", m => "0x" + SqlServerIds.Hex(Key(m.Groups[1].Value, n)));
                    Assert.Equal(expected.GetValueOrDefault(name, 1), await ScalarAsync<int>(sql.Replace("{n}", n.ToString("D")).Replace("{N12}", n.ToString("D12"))));
                }
            }

            static async Task<Exception?> Settle(Task task)
            {
                try
                {
                    await task;
                    return null;
                }
                catch (Exception ex)
                {
                    return ex;
                }
            }
        }

        [Fact]
        public async Task StormOpen_ConcurrentStarts_OneOpen()
        {
            LocalStack.RequireSqlServer();
            var writes = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
            {
                await using var db = _database.Context();
                return await _sql.StormStartAsync(db, A, Guid.CreateVersion7(), "open-route", Seed.Now, 9, 1, Ct);
            }));
            Assert.Equal(1, writes.Sum());
            Assert.Equal(1, await ScalarAsync<int>("SELECT COUNT(*) FROM notifications.storms WHERE route_key = 'open-route' AND ended_at IS NULL"));
        }

        // ------------------------------------------------------------------ locks

        [Fact]
        public async Task XactLock_NoTransaction_Throws()
        {
            LocalStack.RequireSqlServer();
            await using var db = _database.Context();
            await Assert.ThrowsAsync<InvalidOperationException>(() => _sql.Locks.LockAsync(db, LockSpace.Catalog, "k", false, Ct));
            Assert.Throws<InvalidOperationException>(() => _sql.Locks.Lock(db, LockSpace.Digest, "k"));
        }

        [Fact]
        public async Task XactLock_Deadlock_IsAborted_RetryPathRuns()
        {
            LocalStack.RequireSqlServer();
            var (k1, k2) = ("dead-" + Guid.NewGuid().ToString("N"), "lock-" + Guid.NewGuid().ToString("N"));
            using var gate = new Barrier(2);
            async Task<Exception?> TakeAsync(string first, string second)
            {
                await using var db = _database.Context();
                await using var transaction = await db.Database.BeginTransactionAsync(Ct);
                try
                {
                    await _sql.Locks.LockAsync(db, LockSpace.Throttle, first, false, Ct);
                    gate.SignalAndWait(TimeSpan.FromSeconds(10));
                    await _sql.Locks.LockAsync(db, LockSpace.Throttle, second, false, Ct);
                    await transaction.CommitAsync(Ct);
                    return null;
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return ex;
                }
            }
            var results = await Task.WhenAll(Task.Run(() => TakeAsync(k1, k2), Ct), Task.Run(() => TakeAsync(k2, k1), Ct));
            var failed = Assert.Single(results, r => r is not null);
            Assert.Equal(ConflictKind.Aborted, DbConflicts.Classify(failed!)?.Kind);
        }

        [Fact]
        public async Task Throttle_KeysDifferingByTrailingSpace_ShareOneLock_LimitOneHolds()
        {
            LocalStack.RequireSqlServer();
            // The throttle counts rows by key (e.Key == key), and SQL Server compares 'k' and 'k ' as equal: the lock must name them as one, or two
            // requests whose keys differ by a trailing space both count 0 and both pass a limit of 1. Intake refuses such a label value; this is the
            // defence below it.
            var (typeKey, key) = ("t", "thr-" + Guid.NewGuid().ToString("N")[..8]);
            var windowStart = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            await using var seed = _database.Context();
            var (request, otherRequest) = (Seed.Request(A, _app, _type, "thr-" + Guid.NewGuid().ToString("N")[..8]), Seed.Request(A, _app, _type, "thr-" + Guid.NewGuid().ToString("N")[..8]));
            seed.AddRange(request, otherRequest);
            await seed.SaveChangesAsync(Ct);
            var (first, second) = (Seed.Notification(A, request.Id), Seed.Notification(A, otherRequest.Id));
            seed.AddRange(first, second);
            await seed.SaveChangesAsync(Ct);

            async Task<bool> PassesAsync(NotificationsDbContext db, Notification notification, string throttleKey, CancellationToken ct)
            {
                // What WorkflowRunner.ThrottleAsync does under its lock, with a limit of 1.
                await _sql.Locks.LockAsync(db, LockSpace.Throttle, $"{A}:{typeKey}:{throttleKey}", shared: false, ct);
                var count = await db.ThrottleEntries.CountAsync(e => e.TenantId == A && e.TypeKey == typeKey && e.Key == throttleKey && e.WindowStart == windowStart, ct);
                if (count >= 1)
                {
                    return false;
                }
                await _sql.WorkflowThrottleEntryInsertAsync(db, A, notification.Id, 0, typeKey, throttleKey, windowStart, ct);
                return true;
            }

            await using var one = _database.Context();
            await using var oneTransaction = await one.Database.BeginTransactionAsync(Ct);
            Assert.True(await PassesAsync(one, first, key, Ct));
            await using var two = _database.Context();
            await using var twoTransaction = await two.Database.BeginTransactionAsync(Ct);
            using var wait = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            // The other request's key has a trailing space: it waits for the first's lock rather than counting past it.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PassesAsync(two, second, key + " ", wait.Token));
            await twoTransaction.RollbackAsync(Ct);
            await oneTransaction.CommitAsync(Ct);

            await using var three = _database.Context();
            await using var threeTransaction = await three.Database.BeginTransactionAsync(Ct);
            Assert.False(await PassesAsync(three, second, key + " ", Ct));
            await threeTransaction.RollbackAsync(Ct);
        }

        [Fact]
        public async Task XactLock_Shared_vs_Exclusive_CatalogSemantics()
        {
            LocalStack.RequireSqlServer();
            var key = Guid.NewGuid().ToString();
            await using var one = _database.Context();
            await using var two = _database.Context();
            await using var three = _database.Context();
            await using var t1 = await one.Database.BeginTransactionAsync(Ct);
            await using var t2 = await two.Database.BeginTransactionAsync(Ct);
            await using var t3 = await three.Database.BeginTransactionAsync(Ct);
            await _sql.Locks.LockAsync(one, LockSpace.Catalog, key, shared: true, Ct);
            await _sql.Locks.LockAsync(two, LockSpace.Catalog, key, shared: true, Ct); // shared with shared: at once
            var exclusive = _sql.Locks.LockAsync(three, LockSpace.Catalog, key, shared: false, Ct);
            await Task.Delay(500, Ct);
            Assert.False(exclusive.IsCompleted); // exclusive waits for both
            await t1.CommitAsync(Ct);
            await Task.Delay(300, Ct);
            Assert.False(exclusive.IsCompleted);
            await t2.CommitAsync(Ct);
            await exclusive.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            await t3.CommitAsync(Ct);
        }

        [Fact]
        public async Task ItemLock_CancelledRequest_PooledConnectionHoldsNoAppLock()
        {
            LocalStack.RequireSqlServer();
            var name = "notifications.interaction:" + Guid.NewGuid();
            await using (var holder = _database.Context())
            {
                await holder.Database.OpenConnectionAsync(Ct);
                Assert.True(await _sql.Locks.TryLockSessionAsync(holder, name, Ct));
                await using (var other = _database.Context())
                {
                    await other.Database.OpenConnectionAsync(Ct);
                    Assert.False(await _sql.Locks.TryLockSessionAsync(other, name, Ct)); // not waited for
                    await _sql.Locks.ReleaseAllSessionAsync(other);
                    await other.Database.CloseConnectionAsync();
                }
                // As a cancelled request's cleanup does, before the connection goes back to the pool.
                await _sql.Locks.ReleaseAllSessionAsync(holder);
                await holder.Database.CloseConnectionAsync();
            }
            // Every pooled connection of the database: none holds an application lock.
            Assert.Equal(0, await ScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = 'APPLICATION' AND resource_database_id = DB_ID()"));
            // The lock is free for the next.
            await using var next = _database.Context();
            await next.Database.OpenConnectionAsync(Ct);
            Assert.True(await _sql.Locks.TryLockSessionAsync(next, name, Ct));
            await _sql.Locks.ReleaseSessionAsync(next, name);
        }

        // ------------------------------------------------------------------ statements

        [Fact]
        public async Task InboxGroup_TenantChoice_LatestVersion_Missing_MixedCaseKeys_SameAsPostgres()
        {
            LocalStack.RequireSqlServer();
            await using var db = _database.Context();
            var type = "group." + Guid.NewGuid().ToString("N")[..6];
            Assert.Equal("general", await _sql.InboxGroupForAsync(db, A, type, Ct)); // nothing declared
            // Raw: two groups whose keys differ only by case (the change tracker's key comparison is not the database's).
            foreach (var (key, position) in new[] { ("ops", 10), ("OPS", 20) })
            {
                await ScalarAsync<int>("INSERT INTO notifications.display_groups (tenant_id, id, [key], name, position, built_in, updated_at) VALUES (@t, @i, @k, @k, @p, 0, SYSUTCDATETIME()); SELECT 1",
                    Parameter(A), new SqlParameter("i", System.Data.SqlDbType.Binary, 16) { Value = SqlServerIds.Param(Guid.CreateVersion7()) },
                    new SqlParameter("k", key), new SqlParameter("p", position));
            }
            db.Add(new NotificationType
            {
                ApplicationId = _app, Key = type, Version = 1, Name = "v1", Category = "c", DisplayGroup = "ops", Priority = NotificationPriority.Normal, Schema = "{}", SchemaHash = "h",
                Workflow = "[]", DeclarationHash = "d1", CreatedAt = Seed.Now,
            });
            db.Add(new NotificationType
            {
                ApplicationId = _app, Key = type, Version = 2, Name = "v2", Category = "c", DisplayGroup = "OPS", Priority = NotificationPriority.Normal, Schema = "{}", SchemaHash = "h",
                Workflow = "[]", DeclarationHash = "d2", CreatedAt = Seed.Now,
            });
            await db.SaveChangesAsync(Ct);
            Assert.Equal("OPS", await _sql.InboxGroupForAsync(db, A, type, Ct)); // the latest version's, and its case
            Assert.Equal("general", await _sql.InboxGroupForAsync(db, B, type, Ct)); // tenant B has neither group
            db.Add(new TypeDisplayGroup { TenantId = A, TypeKey = type, GroupKey = "ops", UpdatedAt = Seed.Now });
            await db.SaveChangesAsync(Ct);
            var place = await _sql.InboxPlaceAsync(db, A, type, Ct);
            Assert.Equal(("ops", true), (place.Group, place.Chosen)); // the tenant's choice beats the type's, case kept
            Assert.False((await _sql.InboxPlaceAsync(db, B, type, Ct)).Chosen);
        }

        [Fact]
        public async Task AnyArray_2500Ids_NoParameterLimit()
        {
            LocalStack.RequireSqlServer();
            await using var db = _database.Context();
            var real = new List<Delivery>();
            for (var i = 0; i < 3; i++)
            {
                real.Add(new Delivery
                {
                    TenantId = A, Channel = Channels.Webhook, IntegrationId = _integrationA, DestinationKey = "arr", DestinationSnapshot = "s", Locale = "en", RendererVersion = "t",
                    Content = "{}", CreatedAt = Seed.Now,
                });
            }
            db.AddRange(real);
            await db.SaveChangesAsync(Ct);
            Guid[] ids = [.. Enumerable.Range(0, 2500).Select(_ => Guid.CreateVersion7()), .. real.Select(d => d.Id)];
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            Assert.Equal(real.Select(d => d.Id).Order(), (await _sql.RetryLockDeliveriesAsync(db, A, ids.Order().ToArray(), Ct)).Order());
            await _sql.RetryLockRecipientsAsync(db, A, ids, Ct);
            await _sql.RetryLockRequestsAsync(db, A, ids, Ct);
            Assert.Equal(0, await _sql.RouteTargetsReleaseStaleAsync(db, A, ids, Ct));
            Assert.Empty(await _sql.FailureEventLockRecipientsAsync(db, A, ids.Order().ToArray(), Ct));
            await tx.CommitAsync(Ct);
        }

        [Fact]
        public async Task Tenancy_OtherTenantsRows_NeverTouchedByMovedStatements()
        {
            LocalStack.RequireSqlServer();
            await using var db = _database.Context();
            var group = new DisplayGroup { TenantId = B, Key = "general", Name = "General", Position = 10, UpdatedAt = Seed.Now };
            var open = Guid.CreateVersion7();
            db.AddRange(group, new Subscriber { TenantId = B, Source = "local", ExternalId = "bee", Name = "Bee", Version = 0 });
            db.Add(new Storm { TenantId = B, RouteKey = "tenant-route", StartedAt = Seed.Now, LastHighAt = Seed.Now, Peak = 1, Digested = 1 });
            await db.SaveChangesAsync(Ct);
            // Tenant A's calls, with tenant B's names.
            await _sql.StormStartAsync(db, A, open, "tenant-route", Seed.Now, 5, 5, Ct);
            await _sql.SubscribersUpsertAsync(db, A, Seed.Now, [Guid.CreateVersion7()], ["local"], ["bee"], ["Other"], [null], [null], Ct);
            await _sql.InboxGroupsSeedAsync(db, A, Seed.Now, [Guid.CreateVersion7()], ["general"], ["Other general"], [99], Ct);
            await _sql.InboxRehomeAsync(db, A, "general", null, Ct);
            Assert.Equal(1, await ScalarAsync<int>("SELECT COUNT(*) FROM notifications.subscribers WHERE external_id = 'bee' AND tenant_id = @t AND name = 'Bee'", Parameter(B)));
            Assert.Equal(1, await ScalarAsync<int>("SELECT COUNT(*) FROM notifications.display_groups WHERE tenant_id = @t AND name = 'General'", Parameter(B)));
            Assert.Equal(1, await ScalarAsync<int>("SELECT COUNT(*) FROM notifications.storms WHERE tenant_id = @t AND route_key = 'tenant-route' AND peak = 1", Parameter(B)));
            Assert.Equal(1, await ScalarAsync<int>("SELECT COUNT(*) FROM notifications.storms WHERE tenant_id = @t AND route_key = 'tenant-route'", Parameter(A)));
        }

        private static SqlParameter Parameter(Guid tenant) => new("t", System.Data.SqlDbType.Binary, 16) { Value = SqlServerIds.Param(tenant) };

        // ------------------------------------------------------------------ concurrency and errors

        [Fact]
        public async Task CorrelationRowVersion_RawResolveVsEfSave_OneWins()
        {
            LocalStack.RequireSqlServer();
            var key = "rv-" + Guid.NewGuid().ToString("N")[..6];
            var correlation = new Correlation { TenantId = A, ApplicationId = _app, Key = key, CreatedAt = Seed.Now, LastRequestAt = Seed.Now, UpdatedAt = Seed.Now };
            await using (var setup = _database.Context())
            {
                setup.Add(correlation);
                await setup.SaveChangesAsync(Ct);
            }
            await using var loaded = _database.Context();
            var mine = await loaded.Correlations.SingleAsync(c => c.Key == key, Ct);
            // Someone else's statement touches the row after the read: its version moves.
            await ScalarAsync<int>("UPDATE notifications.correlations SET updated_at = SYSUTCDATETIME() WHERE [key] = @k; SELECT 1", new SqlParameter("k", key));
            mine.UpdatedAt = Seed.Now.AddHours(1);
            var failure = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => loaded.SaveChangesAsync(Ct));
            Assert.Equal(ConflictKind.RowGone, DbConflicts.Classify(failure)?.Kind);
        }

        [Fact]
        public async Task DatabaseDown_IsAConnectionFailure_NotAStepFailure()
        {
            LocalStack.RequireSqlServer();
            DbConflicts.Register(new SqlServerErrorClassifier());
            await using var connection = new SqlConnection("Server=127.0.0.1,1;Database=x;User Id=x;Password=x;Connect Timeout=3");
            var failure = await Assert.ThrowsAnyAsync<SqlException>(() => connection.OpenAsync(Ct));
            Assert.True(DbConflicts.IsConnectionFailure(failure));
            Assert.Null(DbConflicts.Classify(failure));
        }
    }
}
