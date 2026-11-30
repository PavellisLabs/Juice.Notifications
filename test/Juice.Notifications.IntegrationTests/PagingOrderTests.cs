using Juice.Notifications.Data;
using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// Newest first, a page at a time, as the inbox, the history, the mutes and the investigation page (design §9, phase-2/4 paging): ids are
    /// UUIDv7, so id order is time order. Written in a scrambled order, read back in pages by the cursor the pages use (<c>Id.CompareTo(last) &lt; 0</c>,
    /// ordered by id descending): the same order on both databases, which is the order the rows were made in.
    /// </summary>
    public sealed class PagingOrderTests : IAsyncLifetime
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private static readonly Guid Tenant = TwoTenantDatabase.TenantA;
        private const int Count = 40;
        private const int Page = 15;
        private readonly ScratchDatabase _database = new();
        private Guid _app;
        private Guid _type;
        private Guid _integration;
        private Guid _subscriber;

        public async ValueTask InitializeAsync()
        {
            if (!LocalStack.Available)
            {
                return;
            }
            await _database.InitializeAsync();
            await using var db = await _database.MigratedAsync();
            var app = Seed.Application("paging");
            var type = Seed.Type(app.Id, "paging.thing");
            var integration = Seed.Integration(Tenant);
            var subscriber = new Subscriber { TenantId = Tenant, Source = "local", ExternalId = "pager" };
            db.AddRange(app, type, integration, subscriber, new ApplicationTenant { ApplicationId = app.Id, TenantId = Tenant, LinkedAt = Seed.Now });
            await db.SaveChangesAsync();
            (_app, _type, _integration, _subscriber) = (app.Id, type.Id, integration.Id, subscriber.Id);
        }

        public ValueTask DisposeAsync() => _database.DisposeAsync();

        /// <summary>Ids over a few seconds, in time order, by version 7's own clock; and the order they are written in.</summary>
        private static (List<Guid> Created, List<Guid> Written) Ids()
        {
            var start = DateTimeOffset.UtcNow.AddMinutes(-5);
            var created = Enumerable.Range(0, Count).Select(i => Guid.CreateVersion7(start.AddMilliseconds(i * 25))).ToList();
            return (created, [.. created.OrderBy(_ => Random.Shared.Next())]);
        }

        /// <summary>Pages of <see cref="Page"/> by the cursor, the way the services page: the last id of a page is the next one's <c>before</c>.</summary>
        private static async Task<List<Guid>> PagesAsync(Func<Guid?, Task<List<Guid>>> page)
        {
            var all = new List<Guid>();
            Guid? before = null;
            while (true)
            {
                var rows = await page(before);
                all.AddRange(rows);
                if (rows.Count < Page)
                {
                    return all;
                }
                before = rows[^1];
            }
        }

        [Fact]
        public async Task NewestFirstPaging_InboxHistoryMutesInvestigation_SameOrderBothProviders()
        {
            LocalStack.RequireAvailable();
            var (history, historyOrder) = Ids();
            var (inbox, _) = Ids();
            var (mutes, mutesOrder) = Ids();
            var (investigation, investigationOrder) = Ids();
            await using (var db = _database.Context())
            {
                // History: deliveries. Inbox: one item per delivery, ids of its own. Mutes: the tenant's. Investigation: requests (and their correlations).
                foreach (var id in historyOrder)
                {
                    db.Add(new Delivery
                    {
                        Id = id, TenantId = Tenant, Channel = Channels.Webhook, IntegrationId = _integration, DestinationKey = "p", DestinationSnapshot = "s", Locale = "en",
                        RendererVersion = "t", Content = "{}", CreatedAt = Seed.Now,
                    });
                }
                await db.SaveChangesAsync(Ct);
                for (var i = 0; i < Count; i++)
                {
                    db.Add(new InboxItem
                    {
                        Id = inbox[i], TenantId = Tenant, SubscriberId = _subscriber, DeliveryId = history[i], TypeKey = "paging.thing", GroupKey = "general", Title = "t", Body = "b",
                        CreatedAt = Seed.Now,
                    });
                }
                foreach (var id in mutesOrder)
                {
                    db.Add(new Mute { Id = id, TenantId = Tenant, Match = "{}", StartsAt = Seed.Now, CreatedAt = Seed.Now });
                }
                foreach (var id in investigationOrder)
                {
                    var request = Seed.Request(Tenant, _app, _type, "idem-" + id.ToString("N"));
                    db.Add(new NotificationRequest
                    {
                        Id = id, TenantId = Tenant, ApplicationId = _app, IdempotencyKey = request.IdempotencyKey, TypeId = _type, TypeKey = "t", TypeVersion = 1, SchemaHash = "h",
                        Data = "{}", Recipients = "[]", AcceptedAt = Seed.Now, Actor = "ann",
                    });
                    db.Add(new Correlation { Id = id, TenantId = Tenant, ApplicationId = _app, Key = "c-" + id.ToString("N"), CreatedAt = Seed.Now, LastRequestAt = Seed.Now, UpdatedAt = Seed.Now });
                }
                await db.SaveChangesAsync(Ct);
            }

            await using var read = _database.Context();
            // A page by the cursor (Id.CompareTo(before) < 0), newest first, the way each service reads it.
            var historyRead = await PagesAsync(before => read.Deliveries.AsNoTracking().Where(d => d.TenantId == Tenant && (before == null || d.Id.CompareTo(before.Value) < 0))
                .OrderByDescending(d => d.Id).Take(Page).Select(d => d.Id).ToListAsync(Ct));
            var inboxRead = await PagesAsync(before => read.InboxItems.AsNoTracking().Where(i => i.TenantId == Tenant && i.SubscriberId == _subscriber && i.ArchivedAt == null
                    && (before == null || i.Id < before.Value)).OrderByDescending(i => i.Id).Take(Page).Select(i => i.Id).ToListAsync(Ct));
            var mutesRead = await PagesAsync(before => read.Mutes.AsNoTracking().Where(m => m.TenantId == Tenant && m.CancelledAt == null && (before == null || m.Id.CompareTo(before.Value) < 0))
                .OrderByDescending(m => m.Id).Take(Page).Select(m => m.Id).ToListAsync(Ct));
            var requestsRead = await PagesAsync(before => read.Requests.AsNoTracking().Where(r => r.TenantId == Tenant && (before == null || r.Id.CompareTo(before.Value) < 0))
                .OrderByDescending(r => r.Id).Take(Page).Select(r => r.Id).ToListAsync(Ct));
            var correlationsRead = await PagesAsync(before => read.Correlations.AsNoTracking().Where(c => c.TenantId == Tenant && (before == null || c.Id.CompareTo(before.Value) < 0))
                .OrderByDescending(c => c.Id).Take(Page).Select(c => c.Id).ToListAsync(Ct));

            Assert.Equal(Enumerable.Reverse(history), historyRead);
            Assert.Equal(Enumerable.Reverse(inbox), inboxRead);
            Assert.Equal(Enumerable.Reverse(mutes), mutesRead);
            Assert.Equal(Enumerable.Reverse(investigation), requestsRead);
            Assert.Equal(Enumerable.Reverse(investigation), correlationsRead);
            // And the recipients of a notification, the other way (the investigation's "after" cursor): oldest first.
            var request2 = Seed.Request(Tenant, _app, _type, "rec");
            var notification = Seed.Notification(Tenant, request2.Id);
            var (recipients, recipientsOrder) = Ids();
            await using (var db = _database.Context())
            {
                db.AddRange(request2, notification);
                await db.SaveChangesAsync(Ct);
                foreach (var id in recipientsOrder)
                {
                    db.Add(new NotificationRecipient
                    {
                        Id = id, TenantId = Tenant, NotificationId = notification.Id, Kind = RecipientKind.External, Channel = Channels.Webhook, Address = "https://example.com/" + id.ToString("N"),
                        Resolver = "address", NamedAs = "address:" + id.ToString("N"), CreatedAt = Seed.Now,
                    });
                }
                await db.SaveChangesAsync(Ct);
            }
            var ascending = new List<Guid>();
            Guid? after = null;
            while (true)
            {
                var rows = await read.Recipients.AsNoTracking().Where(r => r.TenantId == Tenant && r.NotificationId == notification.Id && (after == null || r.Id.CompareTo(after.Value) > 0))
                    .OrderBy(r => r.Id).Take(Page).Select(r => r.Id).ToListAsync(Ct);
                ascending.AddRange(rows);
                if (rows.Count < Page)
                {
                    break;
                }
                after = rows[^1];
            }
            Assert.Equal(recipients, ascending);
        }
    }
}
