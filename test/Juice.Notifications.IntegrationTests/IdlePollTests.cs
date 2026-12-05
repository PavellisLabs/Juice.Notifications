using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Juice.Messaging;
using Juice.Messaging.Diagnostics;
using Juice.Messaging.Outbox;
using Juice.Notifications.Data;
using Juice.Notifications.Data.PostgreSQL;
using Juice.Notifications.Delivering;
using Juice.Notifications.Events;
using Juice.Notifications.People;
using Juice.Notifications.Retention;
using Juice.Notifications.Stages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// What a test sees of the polling loops (Juice 10.17 <c>Polling.PollAsync</c>): the spans that would be exported by a host that traces the
    /// database (the Npgsql source, a parent-based sampler that records roots) and the <c>poll.cycles</c> measurements. Only what the calling test's
    /// own async flow records is kept (async-local), so hosts running in other tests of this process don't count.
    /// </summary>
    internal sealed class PollProbe : IDisposable
    {
        private static readonly AsyncLocal<PollProbe?> Mine = new();
        private readonly ActivityListener _spans;
        private readonly MeterListener _meter = new();

        public ConcurrentQueue<Activity> Spans { get; } = new();
        public ConcurrentQueue<(string Worker, string Result, string? ErrorType)> Cycles { get; } = new();

        public PollProbe()
        {
            Mine.Value = this;
            _spans = new ActivityListener
            {
                ShouldListenTo = source => source.Name is "Npgsql" or Telemetry.Name or JuiceActivitySource.Name,
                // The SDK's default sampler, parent-based over always-on: a root is recorded, a child follows its parent's flag.
                Sample = (ref ActivityCreationOptions<ActivityContext> options) => options.Parent.TraceId == default
                    || options.Parent.TraceFlags.HasFlag(ActivityTraceFlags.Recorded)
                        ? ActivitySamplingResult.AllDataAndRecorded : ActivitySamplingResult.None,
                ActivityStopped = activity => { if (Mine.Value == this) Spans.Enqueue(activity); },
            };
            ActivitySource.AddActivityListener(_spans);
            _meter.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == JuiceMeter.Name && instrument.Name == "juice.messaging.poll.cycles")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _meter.SetMeasurementEventCallback<long>((_, _, tags, _) =>
            {
                if (Mine.Value != this)
                {
                    return;
                }
                string? worker = null, result = null, error = null;
                foreach (var tag in tags)
                {
                    switch (tag.Key)
                    {
                        case "juice.worker": worker = tag.Value as string; break;
                        case "result": result = tag.Value as string; break;
                        case "error.type": error = tag.Value as string; break;
                    }
                }
                Cycles.Enqueue((worker!, result!, error));
            });
            _meter.Start();
        }

        /// <summary>The database spans (Npgsql) seen.</summary>
        public List<Activity> Database => Spans.Where(a => a.Source.Name == "Npgsql").ToList();

        public void Dispose()
        {
            _spans.Dispose();
            _meter.Dispose();
        }
    }

    /// <summary>Takes the batch and does nothing with it.</summary>
    internal sealed class CountingOutbox : IOutboxService<NotificationsDbContext>
    {
        public int Added;
        public ValueTask AddEventAsync(IMessage message)
        {
            Interlocked.Increment(ref Added);
            return default;
        }

        public ValueTask SaveEventsAsync(Guid? transactionId, CancellationToken cancellationToken = default) => default;

        public IReadOnlyList<Guid> GetPendingDeliveryIds(Guid messageId, string publisherKey) => [];
    }

    /// <summary>A step that starts its span as the pipeline's stages do, and says whose it is.</summary>
    public sealed class TracedStage : IStage<Notification>
    {
        public static string? TraceParent { get; set; }

        public string Name => "traced";

        public Task ExecuteAsync(StageContext context, Notification row, CancellationToken ct)
        {
            using var activity = Telemetry.StartStep("test.step", TraceParent);
            row.WorkflowStep++;
            context.Done(row, null);
            return Task.CompletedTask;
        }

        public void GiveUp(StageContext context, Notification row, string error) => context.Done(row, null);
    }

    /// <summary>
    /// An idle poll of each loop leaves no trace and counts once as <c>empty</c>; one that finds work counts as <c>work</c> and its steps keep the
    /// producer's trace; one that fails leaves one error span and the loop goes on (Juice 10.17 <c>Polling.PollAsync</c>, docs/operations).
    /// </summary>
    public sealed class IdlePollTests : IAsyncLifetime
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private static readonly StageOptions Options = new() { Batch = 20, Lease = TimeSpan.FromSeconds(30) };
        private const string Unreachable = "Host=127.0.0.1;Port=1;Database=none;Username=x;Password=x;Timeout=2";
        private readonly ScratchDatabase _database = new();
        private readonly CountingOutbox _outbox = new();
        private ServiceProvider? _services;
        private (Guid App, Guid Type) _seed;

        public async ValueTask InitializeAsync()
        {
            await _database.InitializeAsync();
            if (!LocalStack.Available || LocalStack.IsSqlServer)
            {
                return;
            }
            await using var db = await _database.MigratedAsync();
            var app = Seed.Application("polls");
            var type = Seed.Type(app.Id, "polls.thing");
            db.AddRange(app, type, new ApplicationTenant { ApplicationId = app.Id, TenantId = TwoTenantDatabase.TenantA, LinkedAt = Seed.Now });
            await db.SaveChangesAsync();
            _seed = (app.Id, type.Id);
            _services = Services(_database.ConnectionString);
        }

        public async ValueTask DisposeAsync()
        {
            if (_services is not null)
            {
                await _services.DisposeAsync();
            }
            await _database.DisposeAsync();
        }

        private ServiceProvider Services(string connectionString)
        {
            var services = new ServiceCollection().AddLogging();
            services.AddDbContext<NotificationsDbContext>(options => LocalStack.Database.Configure(options, connectionString));
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IOutboxService<NotificationsDbContext>>(_outbox);
            services.AddPostgresClaimStore();
            services.AddStage<Notification, MarkStage>(Options, runWorkers: false);
            services.AddStage<Notification, TracedStage>(Options, runWorkers: false);
            return services.BuildServiceProvider();
        }

        private IServiceScopeFactory Scopes => _services!.GetRequiredService<IServiceScopeFactory>();

        private ProducerEventRelay Relay(IServiceScopeFactory? scopes = null, ILogger<ProducerEventRelay>? logger = null)
            => new(scopes ?? Scopes, Microsoft.Extensions.Options.Options.Create(new EventsOptions { Poll = TimeSpan.FromMilliseconds(50) }), logger ?? NullLogger<ProducerEventRelay>.Instance);

        private static void OnlyEmpty(PollProbe probe, string worker, int cycles = 1)
        {
            Assert.Equal(Enumerable.Repeat((worker, "empty", (string?)null), cycles), probe.Cycles);
            Assert.Empty(probe.Spans);
        }

        /// <summary>The probe sees what it should: a database call outside a poll is a root span of its own, so the empty ones below mean something.</summary>
        [Fact]
        public async Task A_database_call_outside_a_poll_is_a_root_span_the_probe_sees()
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            using var probe = new PollProbe();
            await using var scope = Scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Requests.CountAsync(Ct);
            Assert.NotEmpty(probe.Database);
            Assert.All(probe.Database, a => Assert.Equal(default, a.ParentSpanId));
        }

        [Fact]
        public async Task An_idle_relay_leaves_no_span_and_counts_one_empty_cycle()
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            using var probe = new PollProbe();

            Assert.Equal(0, await Relay().RelayOnceAsync(Ct));

            OnlyEmpty(probe, Polls.ProducerEvents);
        }

        [Fact]
        public async Task A_relay_that_finds_events_counts_work_and_moves_them_in_one_transaction()
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            var evt = new NotificationEvent { Event = ProducerEventNames.Interaction, Application = "polls", NotificationTenantId = TwoTenantDatabase.TenantA, OccurredAt = Seed.Now };
            await using (var db = _database.Context())
            {
                db.ProducerEvents.Add(new ProducerEvent
                {
                    TenantId = TwoTenantDatabase.TenantA, ApplicationId = _seed.App, Event = evt.Event, CreatedAt = Seed.Now,
                    Payload = JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                });
                await db.SaveChangesAsync(Ct);
            }
            using var probe = new PollProbe();

            Assert.Equal(1, await Relay().RelayOnceAsync(Ct));

            Assert.Equal([(Polls.ProducerEvents, "work", (string?)null)], probe.Cycles);
            Assert.Equal(1, _outbox.Added);
            await using var after = _database.Context();
            Assert.Equal(0, await after.ProducerEvents.CountAsync(Ct)); // deleted with the same transaction that took it, and committed
        }

        [Fact]
        public async Task An_idle_delivery_failed_check_leaves_no_span_and_counts_a_cycle_per_query()
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            var failures = new FailureEvents(Scopes, new ProducerEvents(Microsoft.Extensions.Options.Options.Create(new EventsOptions { Enabled = true })), TimeProvider.System,
                NullLogger<FailureEvents>.Instance);
            using var probe = new PollProbe();

            await failures.DrainAsync(Ct); // the marked deliveries, then the settled recipients

            OnlyEmpty(probe, Polls.FailureEvents, cycles: 2);
        }

        [Fact]
        public async Task An_idle_stage_claim_leaves_no_span_and_counts_one_empty_cycle()
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            using var probe = new PollProbe();

            var pass = await _services!.GetRequiredService<StageRunner<Notification, MarkStage>>().RunOnceAsync("w", Options, Ct);

            Assert.Equal(0, pass.Claimed);
            OnlyEmpty(probe, Polls.Stage("mark"));
        }

        [Fact]
        public async Task The_backlog_count_the_redaction_pick_and_the_device_sweep_leave_no_span_when_idle()
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            var backlog = new BacklogMonitor(Scopes, TimeProvider.System, NullLogger<BacklogMonitor>.Instance);
            var retention = new RetentionWorker(Scopes, Microsoft.Extensions.Options.Options.Create(new RetentionOptions()), TimeProvider.System, NullLogger<RetentionWorker>.Instance);
            var sweep = new DeviceSweep(Scopes, Microsoft.Extensions.Options.Options.Create(new DeviceOptions()), TimeProvider.System, NullLogger<DeviceSweep>.Instance);
            using var probe = new PollProbe();

            await backlog.CountAsync(Ct);
            await retention.RedactAsync(Ct);
            await sweep.SweepAsync(Ct); // the devices, then the verification codes

            Assert.Equal([(Polls.Backlog, "empty", (string?)null), (Polls.Retention, "empty", null), (Polls.DeviceSweep, "empty", null), (Polls.DeviceSweep, "empty", null)],
                probe.Cycles);
            Assert.Empty(probe.Spans);
        }

        /// <summary>A step runs outside the claim's poll: it continues its producer's trace, and with none it is a root, not a child of the poll's unrecorded span.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task A_claimed_step_keeps_its_producers_trace_outside_the_poll(bool withTraceParent)
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            var trace = ActivityTraceId.CreateRandom();
            var producerSpan = ActivitySpanId.CreateRandom();
            TracedStage.TraceParent = withTraceParent ? $"00-{trace}-{producerSpan}-01" : null;
            await using (var db = _database.Context())
            {
                var request = Seed.Request(TwoTenantDatabase.TenantA, _seed.App, _seed.Type, Guid.NewGuid().ToString("N"));
                var notification = Seed.Notification(TwoTenantDatabase.TenantA, request.Id);
                notification.NextAt = DateTimeOffset.UtcNow.AddMinutes(-1);
                db.AddRange(request, notification);
                await db.SaveChangesAsync(Ct);
            }
            using var probe = new PollProbe();

            var pass = await _services!.GetRequiredService<StageRunner<Notification, TracedStage>>().RunOnceAsync("w", Options, Ct);

            Assert.Equal(1, pass.Completed);
            Assert.Equal([(Polls.Stage("traced"), "work", (string?)null)], probe.Cycles);
            var step = Assert.Single(probe.Spans, a => a.OperationName == "test.step");
            if (withTraceParent)
            {
                Assert.Equal((trace, producerSpan), (step.TraceId, step.ParentSpanId));
            }
            else
            {
                Assert.Equal(default, step.ParentSpanId);
            }
        }

        [Fact]
        public async Task A_purge_with_nothing_to_delete_leaves_no_span()
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            await using (var db = _database.Context())
            {
                db.Add(Seed.Request(TwoTenantDatabase.TenantA, _seed.App, _seed.Type, Guid.NewGuid().ToString("N"))); // a tenant with a request that is not old enough
                await db.SaveChangesAsync(Ct);
            }
            var retention = new RetentionWorker(Scopes, Microsoft.Extensions.Options.Options.Create(new RetentionOptions()), TimeProvider.System, NullLogger<RetentionWorker>.Instance);
            using var probe = new PollProbe();

            Assert.Equal((0, 0, 0), await retention.PurgeAsync(Ct));

            Assert.Empty(probe.Spans);
            Assert.All(probe.Cycles, c => Assert.Equal(Polls.Retention, c.Worker));
            Assert.Equal(1, probe.Cycles.Count(c => c.Result == "work")); // the pick found the tenant
            Assert.True(probe.Cycles.Count(c => c.Result == "empty") >= 7, "each delete of the tenant, and the link codes, polled empty");
        }

        [Fact]
        public async Task A_poll_that_fails_leaves_one_error_span_and_the_loop_goes_on()
        {
            LocalStack.RequirePostgres("the probe listens to Npgsql");
            await using var down = Services(Unreachable);
            var logs = new ConcurrentQueue<string>();
            var relay = Relay(down.GetRequiredService<IServiceScopeFactory>(), new Capture<ProducerEventRelay>(logs));
            using var probe = new PollProbe();

            await relay.StartAsync(Ct);
            for (var i = 0; i < 100 && logs.Count < 3; i++)
            {
                await Task.Delay(100, Ct);
            }
            await relay.StopAsync(Ct);

            Assert.True(logs.Count >= 3, "the relay polled again after a failure");
            Assert.All(probe.Cycles, c => Assert.Equal((Polls.ProducerEvents, "error"), (c.Worker, c.Result)));
            Assert.DoesNotContain(probe.Cycles, c => c.ErrorType!.Contains("OperationCanceled") || c.ErrorType.Contains("TaskCanceled")); // stopping is quiet
            var polls = probe.Spans.Where(a => a.OperationName.StartsWith("poll ", StringComparison.Ordinal)).ToList();
            Assert.Equal(probe.Cycles.Count, polls.Count);
            Assert.All(polls, a => Assert.Equal(("poll " + Polls.ProducerEvents, ActivityStatusCode.Error), (a.OperationName, a.Status)));
            // One warning for each failure; a poll that failed as the stop landed may have none (the loop's filter sees the stop), but none for the stop itself.
            Assert.InRange(probe.Cycles.Count - logs.Count, 0, 1);
            Assert.Empty(probe.Database); // nothing else was exported
        }

        private sealed class Capture<T>(ConcurrentQueue<string> warnings) : ILogger<T>
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= LogLevel.Warning)
                {
                    warnings.Enqueue(formatter(state, exception));
                }
            }
        }
    }
}
