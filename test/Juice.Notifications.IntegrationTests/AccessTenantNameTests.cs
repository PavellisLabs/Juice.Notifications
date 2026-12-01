using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Juice.MultiTenant.AspNetCore;
using Juice.MultiTenant.Testing;
using Juice.Notifications.Api;
using Juice.Notifications.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// The tenant names in <c>GET /api/v1/access</c> (n-batch 0.2.0 prep, t3): under <c>Tenancy:Directory=Configured</c> each permitted tenant
    /// carries the directory's name, verbatim, and only permitted tenants are looked up. A failing directory gives null names, never a 500.
    /// The host is built like <see cref="TenancyTests"/>, with the directory wrapped to count (and, when told, fail) its lookups.
    /// </summary>
    public sealed class AccessTenantNameTests : IAsyncLifetime
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private static readonly string TenantAdminRole = new AuthOptions().TenantAdminRole;
        /// <summary>A second active tenant, with its own admin.</summary>
        private static readonly Guid D = Guid.Parse("0193f0aa-0000-7000-8000-00000000d3d3");
        /// <summary>Linked to an application, but missing from the directory.</summary>
        private static readonly Guid Missing = Guid.Parse("0193f0aa-0000-7000-8000-00000000d3ff");

        private readonly DirectoryProbe _probe = new();
        private NotificationsApp? _app;

        public ValueTask InitializeAsync() => ValueTask.CompletedTask;

        public async ValueTask DisposeAsync()
        {
            if (_app is not null)
            {
                await _app.DisposeAsync();
            }
        }

        private static readonly (Guid Id, string Status, string? Name)[] Named =
        [
            (TestTenants.A, "Active", "Local tenant"),
            (TestTenants.B, "Suspended", "Suspended tenant"),
            (TestTenants.C, "Initializing", "Starting tenant"),
            (D, "Active", "Second tenant"),
        ];

        /// <summary>The host, its directory <paramref name="tenants"/> (Configured), and every tenant in it plus <see cref="Missing"/> linked.</summary>
        private async Task<NotificationsApp> HostAsync((Guid Id, string Status, string? Name)[]? tenants = null, Action<IServiceCollection>? more = null)
        {
            tenants ??= Named;
            var probe = _probe;
            _app = new NotificationsApp(host =>
            {
                host.UseSetting("Tenancy:Directory", "Configured");
                for (var i = 0; i < tenants.Length; i++)
                {
                    host.UseSetting($"Tenancy:Tenants:{i}:Id", tenants[i].Id.ToString());
                    host.UseSetting($"Tenancy:Tenants:{i}:Status", tenants[i].Status);
                    if (tenants[i].Name is { } name)
                    {
                        host.UseSetting($"Tenancy:Tenants:{i}:Name", name);
                    }
                }
                host.ConfigureLogging(logging => logging.AddProvider(probe));
                host.ConfigureTestServices(services =>
                {
                    services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestCallerAuthentication>(TestCallerAuthentication.Scheme, null);
                    services.PostConfigure<AuthenticationOptions>(o =>
                    {
                        o.DefaultScheme = TestCallerAuthentication.Scheme;
                        o.DefaultAuthenticateScheme = TestCallerAuthentication.Scheme;
                        o.DefaultChallengeScheme = TestCallerAuthentication.Scheme;
                    });
                    // The directory, counted: the last registration is the one resolved.
                    var inner = services.Last(d => d.ServiceType == typeof(ITenantDirectory));
                    services.Remove(inner);
                    services.Add(new ServiceDescriptor(typeof(ITenantDirectory), sp => new CountingDirectory(Resolve(inner, sp), probe), inner.Lifetime));
                    // The names hook, recorded: the ids of each call.
                    var hook = services.Last(d => d.ServiceType == typeof(Admin.INotificationsTenantNames));
                    services.Remove(hook);
                    services.Add(new ServiceDescriptor(typeof(Admin.INotificationsTenantNames), sp => new RecordingNames(Resolve(hook, sp), probe), hook.Lifetime));
                    services.AddSingleton<IStartupFilter>(new AccessCompletion(probe));
                    more?.Invoke(services);
                });
            });
            await _app.InitializeAsync();
            if (LocalStack.Available)
            {
                await using var db = _app.Database.Context();
                var application = Seed.Application("names" + Guid.NewGuid().ToString("N")[..8]);
                db.Add(application);
                foreach (var tenant in tenants.Select(t => t.Id).Append(Missing).Distinct())
                {
                    db.Add(new ApplicationTenant { ApplicationId = application.Id, TenantId = tenant, LinkedAt = Seed.Now });
                }
                await db.SaveChangesAsync(Ct);
            }
            _probe.Reset();
            return _app;
        }

        private static object Resolve(ServiceDescriptor descriptor, IServiceProvider services)
            => descriptor.ImplementationInstance ?? descriptor.ImplementationFactory?.Invoke(services)
                ?? ActivatorUtilities.CreateInstance(services, descriptor.ImplementationType!);

        private static HttpClient Client(NotificationsApp app, TestCaller caller)
        {
            var client = app.Client();
            client.DefaultRequestHeaders.Add(TestCaller.HeaderName, caller.Header);
            return client;
        }

        private static TestCaller TenantAdmin(Guid tenant) => TestCaller.Member(tenant, TenantAdminRole);

        private static TestCaller PlatformAdmin => TestCaller.Unbound(Roles.PlatformAdmin);

        private static async Task<(Guid Id, JsonElement Name)[]> TenantsAsync(HttpClient client)
        {
            using var response = await client.GetAsync("/api/v1/access", Ct);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode} {body}");
            return JsonElement.Parse(body).GetProperty("tenants").EnumerateArray()
                .Select(t => (t.GetProperty("id").GetGuid(), t.GetProperty("name").Clone())).ToArray();
        }

        private static string? Text(JsonElement name) => name.ValueKind == JsonValueKind.Null ? null : name.GetString();

        [Fact]
        public async Task A_tenant_admin_sees_their_tenants_name()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            using var client = Client(app, TenantAdmin(TestTenants.A));
            var tenant = Assert.Single(await TenantsAsync(client));
            Assert.Equal(TestTenants.A, tenant.Id);
            Assert.Equal("Local tenant", Text(tenant.Name));
        }

        [Fact]
        public async Task A_platform_admin_sees_each_listed_tenants_name()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            using var client = Client(app, PlatformAdmin);
            var tenants = (await TenantsAsync(client)).ToDictionary(t => t.Id, t => Text(t.Name));
            Assert.Equal(new Dictionary<Guid, string?>
            {
                [TestTenants.A] = "Local tenant",
                [TestTenants.B] = "Suspended tenant",
                [TestTenants.C] = "Starting tenant",
                [D] = "Second tenant",
                [Missing] = null,
            }, tenants);
            // Each listed tenant is looked up once for its name.
            Assert.All(tenants.Keys, id => Assert.Equal(1, _probe.Lookups.Count(l => l == id)));
            // One call to the names hook, with exactly the listed tenants.
            Assert.Equal(tenants.Keys.Order(), Assert.Single(_probe.Calls).Order());
        }

        [Fact]
        public async Task A_tenant_admin_never_learns_another_tenants_name()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            using var client = Client(app, TenantAdmin(TestTenants.A));
            using var response = await client.GetAsync("/api/v1/access", Ct);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Local tenant", body);
            foreach (var (id, _, name) in Named.Where(t => t.Id != TestTenants.A))
            {
                Assert.DoesNotContain(id.ToString(), body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(name!, body);
            }
            Assert.DoesNotContain(Missing.ToString(), body, StringComparison.OrdinalIgnoreCase);
            // The directory was asked about the caller's own tenant only.
            Assert.Equal([TestTenants.A], Assert.Single(_probe.Calls));
            Assert.NotEmpty(_probe.Lookups);
            Assert.All(_probe.Lookups, id => Assert.Equal(TestTenants.A, id));
        }

        /// <summary>An access that lists every tenant but grants a right in A only: the others are neither answered nor looked up.</summary>
        private sealed class OnlyAAccess : Admin.INotificationsAdminAccess
        {
            public ValueTask<Admin.AdminRights> RightsAsync(System.Security.Claims.ClaimsPrincipal user, Guid tenantId, CancellationToken ct = default)
                => ValueTask.FromResult(tenantId == TestTenants.A ? Admin.AdminRights.Read : Admin.AdminRights.None);

            public ValueTask<Admin.AdminTenants> TenantsAsync(System.Security.Claims.ClaimsPrincipal user, CancellationToken ct = default)
                => ValueTask.FromResult(new Admin.AdminTenants(true, []));
        }

        [Fact]
        public async Task Names_are_looked_up_only_for_tenants_with_a_right()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync(more: services => services.AddScoped<Admin.INotificationsAdminAccess, OnlyAAccess>());
            using var client = Client(app, PlatformAdmin);
            var tenant = Assert.Single(await TenantsAsync(client));
            Assert.Equal((TestTenants.A, "Local tenant"), (tenant.Id, Text(tenant.Name)));
            Assert.Equal([TestTenants.A], _probe.Lookups);
            Assert.Equal([TestTenants.A], Assert.Single(_probe.Calls));
        }

        [Fact]
        public async Task A_caller_with_no_rights_gets_no_names_and_no_lookups()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            // A caller whose token names no tenant and who has no admin role: no tenant to check, none administered.
            using var client = Client(app, TestCaller.Unbound());
            Assert.Empty(await TenantsAsync(client));
            Assert.Empty(_probe.Lookups);
            Assert.Empty(_probe.Calls);
        }

        [Fact]
        public async Task A_suspended_tenants_name_is_still_shown_to_its_admin()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            using var client = Client(app, PlatformAdmin);
            var suspended = Assert.Single(await TenantsAsync(client), t => t.Id == TestTenants.B);
            Assert.Equal("Suspended tenant", Text(suspended.Name));
        }

        [Fact]
        public async Task Names_pass_through_verbatim()
        {
            LocalStack.RequireAvailable();
            var names = new[]
            {
                "<b>&\"'</b>",
                "bell\u0007here",
                "Công ty",
                new string('x', 255) + "y",
                "  padded  ",
                "",
                "   ",
            };
            var tenants = names.Select((name, i) => (Guid.Parse($"0193f0aa-0000-7000-8000-0000000e{i:x4}"), "Active", (string?)name)).ToArray();
            var app = await HostAsync(tenants);
            using var client = Client(app, PlatformAdmin);
            var answered = (await TenantsAsync(client)).ToDictionary(t => t.Id, t => Text(t.Name));
            for (var i = 0; i < names.Length; i++)
            {
                var expected = string.IsNullOrWhiteSpace(names[i]) ? null : names[i];
                Assert.Equal(expected, answered[tenants[i].Item1]);
            }
            Assert.Equal(256, answered[tenants[3].Item1]!.Length);
        }

        [Fact]
        public async Task A_directory_that_throws_gives_null_names_not_500()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            _probe.Fail = true;
            using var client = Client(app, PlatformAdmin);
            var tenants = await TenantsAsync(client);
            Assert.NotEmpty(tenants);
            Assert.All(tenants, t => Assert.Equal(JsonValueKind.Null, t.Name.ValueKind));
            // One warning for the one call, naming the tenants.
            Assert.Contains(TestTenants.A.ToString(), Assert.Single(_probe.Warnings), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A hook that ignores its token and never answers.</summary>
        private sealed class DeafNames : Admin.INotificationsTenantNames
        {
            public ValueTask<IReadOnlyDictionary<Guid, string?>> NamesAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default)
                => new(new TaskCompletionSource<IReadOnlyDictionary<Guid, string?>>().Task);
        }

        [Fact]
        public async Task A_hook_that_ignores_its_token_still_gives_null_names_after_the_deadline()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync(more: services => services.AddScoped<Admin.INotificationsTenantNames, DeafNames>());
            using var client = Client(app, PlatformAdmin);
            // Without the deadline the request never ends: fail it, not the run.
            client.Timeout = AccessEndpoints.NamesTimeout + TimeSpan.FromSeconds(15);
            var started = System.Diagnostics.Stopwatch.StartNew();
            var tenants = await TenantsAsync(client);
            Assert.True(started.Elapsed < AccessEndpoints.NamesTimeout + TimeSpan.FromSeconds(10), $"answered after {started.Elapsed}");
            Assert.NotEmpty(tenants);
            Assert.All(tenants, t => Assert.Equal(JsonValueKind.Null, t.Name.ValueKind));
            Assert.Contains("longer than", Assert.Single(_probe.Warnings));
        }

        [Fact]
        public async Task A_directory_that_hangs_gives_null_names_after_the_deadline()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            _probe.Hang = true;
            using var client = Client(app, PlatformAdmin);
            client.Timeout = AccessEndpoints.NamesTimeout + TimeSpan.FromSeconds(15);
            var started = System.Diagnostics.Stopwatch.StartNew();
            var tenants = await TenantsAsync(client);
            Assert.True(started.Elapsed < AccessEndpoints.NamesTimeout + TimeSpan.FromSeconds(10), $"answered after {started.Elapsed}");
            Assert.NotEmpty(tenants);
            Assert.All(tenants, t => Assert.Equal(JsonValueKind.Null, t.Name.ValueKind));
            Assert.Contains("longer than", Assert.Single(_probe.Warnings));
        }

        [Fact]
        public async Task A_cancelled_request_still_cancels()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            _probe.Hang = true;
            using var client = Client(app, PlatformAdmin);
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var call = client.GetAsync("/api/v1/access", cancel.Token);
            await _probe.Hanging.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
            // The server side ended with the cancellation, not with an answer of null names, and logged no directory warning.
            var outcome = await _probe.Completed.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            // (The host maps the cancellation to 499; an answer with null names would be 200.)
            Assert.NotEqual("status 200", outcome);
            Assert.Empty(_probe.Warnings);
        }

        [Fact]
        public async Task Concurrent_access_reads_are_consistent()
        {
            LocalStack.RequireAvailable();
            var app = await HostAsync();
            using var a = Client(app, TenantAdmin(TestTenants.A));
            using var d = Client(app, TenantAdmin(D));
            var reads = Enumerable.Range(0, 20).Select(async i =>
            {
                var (client, tenant, name) = i % 2 == 0 ? (a, TestTenants.A, "Local tenant") : (d, D, "Second tenant");
                var answered = Assert.Single(await TenantsAsync(client));
                Assert.Equal((tenant, name), (answered.Id, Text(answered.Name)));
            });
            await Task.WhenAll(reads);
            // One call per request, each with the caller's own tenant only.
            Assert.Equal(20, _probe.Calls.Count);
            Assert.All(_probe.Calls, ids => Assert.True(ids is [var id] && (id == TestTenants.A || id == D), string.Join(",", ids)));
        }

        /// <summary>What the wrapped directory was asked, the warnings logged, and how the access request ended.</summary>
        private sealed class DirectoryProbe : ILoggerProvider
        {
            public ConcurrentQueue<Guid> Lookups { get; private set; } = new();
            public ConcurrentQueue<Guid[]> Calls { get; private set; } = new();
            public ConcurrentQueue<string> Warnings { get; private set; } = new();
            public volatile bool Fail;
            public volatile bool Hang;
            public TaskCompletionSource Hanging { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<string> Completed { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void Reset()
            {
                Lookups = new();
                Calls = new();
                Warnings = new();
                Hanging = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

            public void Dispose()
            {
            }

            private sealed class Logger(DirectoryProbe probe, string category) : ILogger
            {
                public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

                public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning && category.StartsWith("Juice.Notifications", StringComparison.Ordinal);

                public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                {
                    if (IsEnabled(logLevel))
                    {
                        probe.Warnings.Enqueue($"{category}: {formatter(state, exception)}");
                    }
                }
            }
        }

        private sealed class RecordingNames(object inner, DirectoryProbe probe) : Admin.INotificationsTenantNames
        {
            public ValueTask<IReadOnlyDictionary<Guid, string?>> NamesAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default)
            {
                probe.Calls.Enqueue([.. tenantIds]);
                return ((Admin.INotificationsTenantNames)inner).NamesAsync(tenantIds, ct);
            }
        }

        private sealed class CountingDirectory(object inner, DirectoryProbe probe) : ITenantDirectory
        {
            private readonly ITenantDirectory _inner = (ITenantDirectory)inner;

            public async ValueTask<TenantRecord?> FindAsync(Guid id, CancellationToken ct = default)
            {
                probe.Lookups.Enqueue(id);
                if (probe.Hang)
                {
                    probe.Hanging.TrySetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                }
                if (probe.Fail)
                {
                    throw new InvalidOperationException("The directory is down.");
                }
                return await _inner.FindAsync(id, ct);
            }

            public ValueTask<TenantRecord?> FindByIdentifierAsync(string identifier, CancellationToken ct = default) => _inner.FindByIdentifierAsync(identifier, ct);
        }

        /// <summary>Records how each access request ended: null for an answer, or the exception it ended with.</summary>
        private sealed class AccessCompletion(DirectoryProbe probe) : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use(async (HttpContext http, RequestDelegate call) =>
                {
                    if (!http.Request.Path.StartsWithSegments("/api/v1/access"))
                    {
                        await call(http);
                        return;
                    }
                    try
                    {
                        await call(http);
                        probe.Completed.TrySetResult($"status {http.Response.StatusCode}");
                    }
                    catch (Exception e)
                    {
                        probe.Completed.TrySetResult(e.GetType().Name);
                        throw;
                    }
                });
                next(app);
            };
        }
    }
}
