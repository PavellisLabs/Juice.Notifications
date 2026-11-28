using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Juice.Notifications.Api.Contracts;
using Juice.Notifications.Data;
using Juice.Notifications.Inbox;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using static Juice.Notifications.IntegrationTests.EmbeddedInboxTests;
using static Juice.Notifications.IntegrationTests.InboxTestHost;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// M56: a producer's handler decides an inbox item's action or acknowledgement in the host's own process. The inbox checks first (own item,
    /// action id, open correlation), a repeat never reaches the handler, a refusal goes back as it is with nothing recorded, and an embedded type
    /// no handler names is refused.
    /// </summary>
    [Trait("Milestone", "M56")]
    public sealed class InboxInteractionTests : IAsyncLifetime
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private readonly ScratchDatabase _database = new();

        public ValueTask InitializeAsync() => _database.InitializeAsync();

        public ValueTask DisposeAsync() => _database.DisposeAsync();

        private sealed class HandlerProbe
        {
            public ConcurrentQueue<InboxInteraction> Calls { get; } = new();

            public string[] Types { get; init; } = [ApprovalType];

            public Func<InboxInteraction, IResult?> Decide { get; set; } = _ => null;

            public TimeSpan Delay { get; init; }

            /// <summary>What a handler that uses the database does (it takes a connection from the host's pool).</summary>
            public Func<Task>? Work { get; set; }
        }

        private sealed class FakeHandler(HandlerProbe probe) : IInboxInteractionHandler
        {
            public IReadOnlyCollection<string> Types => probe.Types;

            public async Task<IResult?> DecideAsync(InboxInteraction interaction, HttpContext http, CancellationToken ct)
            {
                probe.Calls.Enqueue(interaction);
                if (probe.Delay > TimeSpan.Zero)
                {
                    await Task.Delay(probe.Delay, ct);
                }
                if (probe.Work is { } work)
                {
                    await work();
                }
                return probe.Decide(interaction);
            }
        }

        private sealed class OtherHandler : IInboxInteractionHandler
        {
            public IReadOnlyCollection<string> Types => [ApprovalType];

            public Task<IResult?> DecideAsync(InboxInteraction interaction, HttpContext http, CancellationToken ct) => Task.FromResult<IResult?>(null);
        }

        private Task<InboxTestHost> StartAsync(HandlerProbe? probe, Action<IServiceCollection>? more = null)
            => InboxTestHost.StartAsync(_database.ConnectionString, new InboxTestHost.Options
            {
                Interactions = true,
                RunStages = true,
                Services = services =>
                {
                    if (probe is not null)
                    {
                        services.AddSingleton(probe);
                        services.AddScoped<IInboxInteractionHandler, FakeHandler>();
                    }
                    more?.Invoke(services);
                },
            });

        /// <summary>An approval request to the operators, and the item of <paramref name="sub"/>.</summary>
        private async Task<Guid> ItemAsync(InboxTestHost host, string sub, string? correlationKey = "approval:1", string type = ApprovalType)
        {
            (await host.SignInAsync(sub, "operator", sub)).EnsureSuccessStatusCode();
            // The item this send makes: one that wasn't there before it.
            async Task<List<Guid>> ItemsAsync()
            {
                await using var db = _database.Context();
                return await db.InboxItems.AsNoTracking().Where(x => x.TenantId == Tenant && x.TypeKey == type
                    && db.Subscribers.Any(s => s.TenantId == Tenant && s.Id == x.SubscriberId && s.ExternalId == sub)).Select(x => x.Id).ToListAsync(Ct);
            }
            var before = await ItemsAsync();
            await host.SendAsync($"k-{Guid.NewGuid():N}", [Role("operator")], correlationKey, type);
            for (var i = 0; i < 150; i++)
            {
                var found = (await ItemsAsync()).Except(before).ToList();
                if (found.Count > 0)
                {
                    return found[0];
                }
                await Task.Delay(100, Ct);
            }
            throw new TimeoutException("The item was not delivered.");
        }

        private async Task<int> InteractionRowsAsync(Guid item, string? kind = null)
        {
            await using var db = _database.Context();
            return await db.Interactions.CountAsync(i => i.InboxItemId == item && (kind == null || i.Kind == kind), Ct);
        }

        private static async Task<(HttpStatusCode Status, string Body, string Code)> AnswerAsync(Task<HttpResponseMessage> call)
        {
            using var response = await call;
            var body = await response.Content.ReadAsStringAsync(Ct);
            var code = "";
            if (body.Length > 0 && response.Content.Headers.ContentType?.MediaType?.Contains("json") == true)
            {
                using var json = JsonDocument.Parse(body);
                code = json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
            }
            return (response.StatusCode, body, code);
        }

        private static string Act(Guid item, string action = "approve") => $"{Me()}/inbox/{item}/actions/{action}";

        [Fact]
        public async Task Interaction_HandlerRefuses_ProblemPassedThroughByteEqual_NothingRecorded_NoHubEvent_ItemStillActionable()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe { Decide = _ => Results.Problem(statusCode: 403, title: "Needs a second admin", detail: "Ask another admin.",
                extensions: new Dictionary<string, object?> { ["code"] = "second_person" }) };
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            var told = Channel.CreateUnbounded<InboxChangedMessage>();
            await using var session = Hub(host, "ann", "operator", Tenant);
            session.On<InboxChangedMessage>("inboxChanged", message => told.Writer.TryWrite(message));
            await session.StartAsync(Ct);
            using var ann = host.Client("ann", "operator", "Ann");

            var first = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));
            var second = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));

            Assert.Equal((HttpStatusCode.Forbidden, "second_person"), (first.Status, first.Code));
            using (var json = JsonDocument.Parse(first.Body))
            {
                Assert.Equal(("Needs a second admin", "Ask another admin."), (json.RootElement.GetProperty("title").GetString(), json.RootElement.GetProperty("detail").GetString()));
            }
            Assert.Equal(first.Body, second.Body);
            Assert.Equal(2, probe.Calls.Count);
            Assert.Equal(0, await InteractionRowsAsync(item));
            Assert.False(told.Reader.TryRead(out _));
            var view = (await host.GetAsync<InboxItemResponse>(ann, $"{Me()}/inbox/{item}"))!;
            Assert.Null(view.ReadAt);
            Assert.True(view.Actionable);
            Assert.Equal(CorrelationState.Open, view.Correlation!.State);
        }

        [Fact]
        public async Task Interaction_HandlerAccepts_RecordedOnce_ItemRead_HubToldAfterCommit()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            var told = Channel.CreateUnbounded<InboxChangedMessage>();
            await using var session = Hub(host, "ann", "operator", Tenant);
            session.On<InboxChangedMessage>("inboxChanged", message => told.Writer.TryWrite(message));
            await session.StartAsync(Ct);
            using var ann = host.Client("ann", "operator", "Ann");

            var answer = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));

            Assert.Equal(HttpStatusCode.OK, answer.Status);
            await ToldAsync(told.Reader, "changed", item);
            Assert.Single(probe.Calls);
            Assert.Equal(1, await InteractionRowsAsync(item, InteractionKinds.Action));
            var view = (await host.GetAsync<InboxItemResponse>(ann, $"{Me()}/inbox/{item}"))!;
            Assert.NotNull(view.ReadAt);
            Assert.Contains(view.Interactions!, i => i is { Kind: "action", ActionId: "approve" });
        }

        [Fact]
        public async Task Interaction_Repeat_HandlerNotCalled_SameView()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            using var ann = host.Client("ann", "operator", "Ann");

            var first = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));
            var again = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));

            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.Status, again.Status));
            Assert.Equal(first.Body, again.Body);
            Assert.Single(probe.Calls);
            Assert.Equal(1, await InteractionRowsAsync(item, InteractionKinds.Action));
        }

        [Fact]
        public async Task Interaction_HandlerThrows_500_NothingRecorded()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe { Decide = _ => throw new InvalidOperationException("boom") };
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            using var ann = host.Client("ann", "operator", "Ann");

            var answer = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));

            Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
            Assert.DoesNotContain("boom", answer.Body);
            Assert.Equal(0, await InteractionRowsAsync(item));
        }

        [Fact]
        public async Task Interaction_ClosedCorrelation_409_HandlerNotCalled()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann", "approval:2");
            await host.InTransactionAsync(client => client.ResolveAsync("approval:2", "Approved by bob", "bob", Ct));
            using var ann = host.Client("ann", "operator", "Ann");

            var answer = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));

            Assert.Equal((HttpStatusCode.Conflict, ErrorCodes.CorrelationClosed), (answer.Status, answer.Code));
            Assert.Empty(probe.Calls);
            Assert.Equal(0, await InteractionRowsAsync(item));
        }

        [Fact]
        public async Task Interaction_OtherPersonsItem_404_HandlerNotCalled()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            (await host.SignInAsync("ben", "operator", "Ben")).EnsureSuccessStatusCode();
            using var ben = host.Client("ben", "operator", "Ben");

            var action = await AnswerAsync(ben.PostAsync(Act(item), null, Ct));
            var acknowledge = await AnswerAsync(ben.PostAsync($"{Me()}/inbox/{item}/acknowledge", null, Ct));

            Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (action.Status, acknowledge.Status));
            Assert.Empty(probe.Calls);
            Assert.Equal(0, await InteractionRowsAsync(item));
        }

        [Fact]
        public async Task Interaction_ActionIdNonCanonical_404_HandlerNotCalled()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            using var ann = host.Client("ann", "operator", "Ann");

            foreach (var action in new[] { "Approve", "approve%20", "approve%00", "ap%2Fprove", new string('a', 64) })
            {
                if (action.EndsWith("%00", StringComparison.Ordinal))
                {
                    // The test server refuses a null in the path itself; Kestrel answers 400. Either way the request never reaches the handler.
                    await Assert.ThrowsAsync<InvalidOperationException>(() => AnswerAsync(ann.PostAsync(Act(item, action), null, Ct)));
                    continue;
                }
                var answer = await AnswerAsync(ann.PostAsync(Act(item, action), null, Ct));
                Assert.True(answer.Status == HttpStatusCode.NotFound, $"{action}: {answer.Status}");
            }
            Assert.Empty(probe.Calls);
            Assert.Equal(0, await InteractionRowsAsync(item));
        }

        [Fact]
        public async Task Interaction_HandlerReceives_ExactTypeKeyAndCorrelationKey()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe { Types = [ApprovalType, InboxTestHost.Type] };
            await using var host = await StartAsync(probe);
            var approval = await ItemAsync(host, "ann", "approval:7");
            var alert = await ItemAsync(host, "ann", "alert:7", InboxTestHost.Type);
            using var ann = host.Client("ann", "operator", "Ann");

            (await AnswerAsync(ann.PostAsync(Act(approval, "reject"), null, Ct))).Status.ToString().Should200();
            (await AnswerAsync(ann.PostAsync($"{Me()}/inbox/{alert}/acknowledge", null, Ct))).Status.ToString().Should200();

            var calls = probe.Calls.ToList();
            Assert.Equal(2, calls.Count);
            var a = calls[0];
            Assert.Equal((Tenant, approval, ApprovalType, "approval:7", InteractionKinds.Action, "reject"), (a.TenantId, a.ItemId, a.TypeKey, a.CorrelationKey, a.Kind, a.ActionId));
            var b = calls[1];
            Assert.Equal((alert, InboxTestHost.Type,"alert:7", InteractionKinds.Acknowledged, (string?)null), (b.ItemId, b.TypeKey, b.CorrelationKey, b.Kind, b.ActionId));
            Assert.Equal(a.SubscriberId, b.SubscriberId);
        }

        [Fact]
        public async Task Embedded_OtherTenantInPath_403_HandlerNotCalled()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            using var ann = host.Client("ann", "operator", "Ann");

            var answer = await AnswerAsync(ann.PostAsync($"{Me(OtherTenant)}/inbox/{item}/actions/approve", null, Ct));

            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.TenantForbidden), (answer.Status, answer.Code));
            Assert.Empty(probe.Calls);
            Assert.Equal(0, await InteractionRowsAsync(item));
        }

        [Fact]
        public async Task Embedded_TypeWithoutHandler_409InteractionUnhandled_NothingRecorded()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe { Types = ["inboxhost.other"] };
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            using var ann = host.Client("ann", "operator", "Ann");

            var answer = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));

            Assert.Equal((HttpStatusCode.Conflict, ErrorCodes.InteractionUnhandled), (answer.Status, answer.Code));
            Assert.Empty(probe.Calls);
            Assert.Equal(0, await InteractionRowsAsync(item));
            var view = (await host.GetAsync<InboxItemResponse>(ann, $"{Me()}/inbox/{item}"))!;
            Assert.Null(view.ReadAt);
        }

        [Fact]
        public async Task Registration_TwoHandlersSameType_Throws()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            var error = await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await using var host = await StartAsync(probe, services => services.AddScoped<IInboxInteractionHandler, OtherHandler>());
            });
            Assert.Contains(ApprovalType, error.ToString());
        }

        [Fact]
        public async Task Interaction_TwoConcurrentPostsSamePerson_OneInteractionRow_NoError()
        {
            LocalStack.RequireAvailable();
            // A slow handler, so the posts overlap: the second to sixth wait for the first, then see its record.
            var probe = new HandlerProbe { Delay = TimeSpan.FromMilliseconds(300) };
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            using var ann = host.Client("ann", "operator", "Ann");

            var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => AnswerAsync(ann.PostAsync(Act(item), null, Ct))));

            Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.Status));
            Assert.Single(answers.Select(a => a.Body).Distinct());
            Assert.Single(probe.Calls);
            Assert.Equal(1, await InteractionRowsAsync(item, InteractionKinds.Action));
        }

        private Task<InboxTestHost> StartSmallPoolAsync(HandlerProbe probe)
            => InboxTestHost.StartAsync($"{_database.ConnectionString.TrimEnd(';')};Maximum Pool Size=4;Timeout=5", new InboxTestHost.Options
            {
                Interactions = true,
                Migrate = false,
                Services = services =>
                {
                    services.AddSingleton(probe);
                    services.AddScoped<IInboxInteractionHandler, FakeHandler>();
                },
            });

        /// <summary>
        /// The granted advisory locks of this item's key (as <c>LockAsync</c> builds it) in this database. Not all advisory locks: the background
        /// stages take short ones of their own in the same database. A bigint key is split in <c>classid</c> (high 32 bits) and <c>objid</c> (low).
        /// </summary>
        private async Task<int> AdvisoryLocksAsync(Guid item)
        {
            await using var db = _database.Context();
            var name = $"notifications.interaction:{Tenant:D}:{item:D}";
            return await db.Database.SqlQuery<int>($"""
                SELECT count(*)::int AS "Value" FROM pg_locks l, (SELECT hashtextextended({name}, 0) AS h) k
                WHERE l.locktype = 'advisory' AND l.granted
                  AND l.database = (SELECT oid FROM pg_database WHERE datname = current_database())
                  AND l.classid = ((k.h >> 32) & 4294967295)::oid AND l.objid = (k.h & 4294967295)::oid AND l.objsubid = 1
                """).SingleAsync(Ct);
        }

        /// <summary>
        /// A pool of 4, a handler that uses the database, and 10 posts at once for one item: waiters hold no connection while they wait, so the
        /// holder's handler gets one. No pool exhaustion: each answer is the decision, its repeat view, or a told-to-wait 409.
        /// </summary>
        [Fact]
        public async Task Interaction_SmallPool_DbHandler_ConcurrentPosts_NoPoolExhaustion_HandlerOnce()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var setup = await StartAsync(new HandlerProbe());
            var item = await ItemAsync(setup, "ann");
            await using var host = await StartSmallPoolAsync(probe);
            var connection = $"{_database.ConnectionString.TrimEnd(';')};Maximum Pool Size=4;Timeout=5";
            probe.Work = async () =>
            {
                await using var db = new Npgsql.NpgsqlConnection(connection);
                await db.OpenAsync(Ct);
                await using var command = new Npgsql.NpgsqlCommand("SELECT pg_sleep(0.3)", db);
                await command.ExecuteNonQueryAsync(Ct);
            };
            using var ann = host.Client("ann", "operator", "Ann");

            var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => AnswerAsync(ann.PostAsync(Act(item), null, Ct))));

            Assert.All(answers, a => Assert.True(a.Status is HttpStatusCode.OK or HttpStatusCode.Conflict, $"{a.Status}: {a.Body}"));
            Assert.All(answers.Where(a => a.Status == HttpStatusCode.Conflict), a => Assert.Equal(ErrorCodes.InteractionInProgress, a.Code));
            Assert.Contains(answers, a => a.Status == HttpStatusCode.OK);
            Assert.Single(probe.Calls);
            Assert.Equal(1, await InteractionRowsAsync(item, InteractionKinds.Action));
        }

        /// <summary>Someone else's item is refused by the checks before any lock is asked for: a non-owner can't queue on it.</summary>
        [Fact]
        public async Task Interaction_NonOwner_NeverTakesTheLock_OwnersHandlerUnaffected()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe { Delay = TimeSpan.FromSeconds(1.5) };
            await using var setup = await StartAsync(new HandlerProbe());
            var item = await ItemAsync(setup, "ann");
            (await setup.SignInAsync("ben", "operator", "Ben")).EnsureSuccessStatusCode();
            await using var host = await StartSmallPoolAsync(probe);
            using var ann = host.Client("ann", "operator", "Ann");
            using var ben = host.Client("ben", "operator", "Ben");

            var owner = AnswerAsync(ann.PostAsync(Act(item), null, Ct));
            while (probe.Calls.IsEmpty)
            {
                await Task.Delay(20, Ct);
            }
            var others = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => AnswerAsync(ben.PostAsync(Act(item), null, Ct))));

            Assert.All(others, a => Assert.Equal(HttpStatusCode.NotFound, a.Status));
            Assert.Equal(1, await AdvisoryLocksAsync(item));
            Assert.Equal(HttpStatusCode.OK, (await owner).Status);
            Assert.Single(probe.Calls);
        }

        /// <summary>Approve and reject at the same moment from one person take turns on the item: one decision, the other is refused.</summary>
        [Fact]
        public async Task Interaction_ApproveAndReject_SameMoment_OneDecision()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe { Delay = TimeSpan.FromMilliseconds(300) };
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann", "approval:ar");
            // The first decision closes the correlation, as an approver's would.
            probe.Decide = _ =>
            {
                host.InTransactionAsync(client => client.ResolveAsync("approval:ar", "decided", "ann", Ct)).GetAwaiter().GetResult();
                return null;
            };
            using var ann = host.Client("ann", "operator", "Ann");

            var both = await Task.WhenAll(AnswerAsync(ann.PostAsync(Act(item, "approve"), null, Ct)), AnswerAsync(ann.PostAsync(Act(item, "reject"), null, Ct)));

            Assert.Single(both, a => a.Status == HttpStatusCode.OK);
            Assert.Single(both, a => a.Status == HttpStatusCode.Conflict && a.Code == ErrorCodes.CorrelationClosed);
            Assert.Single(probe.Calls);
            Assert.Equal(1, await InteractionRowsAsync(item, InteractionKinds.Action));
        }

        /// <summary>The session lock never outlives its request: after a success, a refusal and a handler that throws, no advisory lock is held.</summary>
        [Fact]
        public async Task Interaction_AdvisoryLock_FreeAfterSuccessRefusalAndHandlerException()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var host = await StartAsync(probe);
            using var ann = host.Client("ann", "operator", "Ann");
            var modes = new Func<InboxInteraction, IResult?>[]
            {
                _ => Results.Problem(statusCode: 403, title: "no"),
                _ => throw new InvalidOperationException("boom"),
                _ => null,
            };
            foreach (var decide in modes)
            {
                probe.Decide = decide;
                var item = await ItemAsync(host, "ann", $"approval:{Guid.NewGuid():N}");
                await AnswerAsync(ann.PostAsync(Act(item), null, Ct));
                Assert.Equal(0, await AdvisoryLocksAsync(item));
                // And the same interaction can be taken again at once (no wait on a lock a pooled connection kept).
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                await ann.PostAsync(Act(item), null, timeout.Token);
            }
        }

        [Fact]
        public async Task Interaction_HandlerCancelsItself_RequestLive_500_NothingRecorded()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe { Decide = _ => throw new OperationCanceledException() };
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            using var ann = host.Client("ann", "operator", "Ann");

            var answer = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));

            Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
            Assert.Equal(0, await InteractionRowsAsync(item));
        }

        [Fact]
        public async Task Interaction_Repeat_ItemMarkedUnreadMeanwhile_ReadAgain_HandlerNotCalled_HubToldOnce()
        {
            LocalStack.RequireAvailable();
            var probe = new HandlerProbe();
            await using var host = await StartAsync(probe);
            var item = await ItemAsync(host, "ann");
            using var ann = host.Client("ann", "operator", "Ann");
            (await AnswerAsync(ann.PostAsync(Act(item), null, Ct))).Status.ToString().Should200();
            (await AnswerAsync(ann.DeleteAsync($"{Me()}/inbox/{item}/read", Ct))).Status.ToString().Should200();
            var told = Channel.CreateUnbounded<InboxChangedMessage>();
            await using var session = Hub(host, "ann", "operator", Tenant);
            session.On<InboxChangedMessage>("inboxChanged", message => told.Writer.TryWrite(message));
            await session.StartAsync(Ct);

            var again = await AnswerAsync(ann.PostAsync(Act(item), null, Ct));

            Assert.Equal(HttpStatusCode.OK, again.Status);
            await ToldAsync(told.Reader, "changed", item);
            Assert.NotNull((await host.GetAsync<InboxItemResponse>(ann, $"{Me()}/inbox/{item}"))!.ReadAt);
            Assert.Single(probe.Calls);
        }

        /// <summary>
        /// With no handler registered, the service a central host maps (<see cref="PersonInboxEditor.ActAsync"/> and
        /// <see cref="PersonInboxEditor.AcknowledgeAsync"/>) records and raises the producer event as alpha.63 did: one row and one
        /// <c>notification.interaction</c> event each, none for a repeat. (An embedded host's endpoint refuses with no handler, so the editor is called.)
        /// </summary>
        [Fact]
        public async Task Service_NoHandler_ActAndAcknowledge_AsAlpha63_ProducerEventRaised()
        {
            LocalStack.RequireAvailable();
            await using var host = await InboxTestHost.StartAsync(_database.ConnectionString, new InboxTestHost.Options
            {
                Interactions = true,
                RunStages = true,
                Settings = new() { ["Events:Enabled"] = "true" },
            });
            await using (var setup = _database.Context())
            {
                await setup.Applications.Where(a => a.Key == "inboxhost").ExecuteUpdateAsync(s => s.SetProperty(a => a.BrokerUser, "inboxhost-broker"), Ct);
            }
            var item = await ItemAsync(host, "ann");
            Guid subscriber;
            await using (var db = _database.Context())
            {
                subscriber = (await db.InboxItems.AsNoTracking().SingleAsync(i => i.Id == item, Ct)).SubscriberId;
            }

            await using (var scope = host.Services.CreateAsyncScope())
            {
                var editor = scope.ServiceProvider.GetRequiredService<PersonInboxEditor>();
                Assert.Equal(OutcomeKind.Ok, (await editor.ActAsync(Tenant, subscriber, item, "approve", Ct)).Kind);
                Assert.Equal(OutcomeKind.Ok, (await editor.AcknowledgeAsync(Tenant, subscriber, item, Ct)).Kind);
                // Again: recorded once, so no second event.
                Assert.Equal(OutcomeKind.Ok, (await editor.ActAsync(Tenant, subscriber, item, "approve", Ct)).Kind);
            }

            Assert.Equal(1, await InteractionRowsAsync(item, InteractionKinds.Action));
            Assert.Equal(1, await InteractionRowsAsync(item, InteractionKinds.Acknowledged));
            await using var check = _database.Context();
            var events = (await check.ProducerEvents.AsNoTracking().Select(e => e.Payload).ToListAsync(Ct)).Select(Events.ProducerEvents.Read).ToList();
            Assert.Equal(["acknowledged", "action", "read"], events.Where(e => e.EventName.EndsWith(".notification.interaction", StringComparison.Ordinal))
                .Select(e => e.Kind!).Order());
        }

        [Fact]
        public async Task Registration_TwoHandlersSameType_ThrowsWhenHostStarts_NoEndpointsMapped()
        {
            var probe = new HandlerProbe();
            using var host = new HostBuilder().ConfigureServices(services =>
            {
                services.AddSingleton(probe);
                services.AddScoped<IInboxInteractionHandler, FakeHandler>();
                services.AddScoped<IInboxInteractionHandler, OtherHandler>();
                services.AddJuiceNotificationsInbox();
            }).Build();

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
            Assert.Contains(ApprovalType, error.Message);
        }
    }

    internal static class StatusAssert
    {
        public static void Should200(this string status) => Assert.Equal("OK", status);
    }
}
