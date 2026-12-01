using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Juice.Notifications.Admin;
using Juice.Notifications.Api.Contracts;
using Juice.Notifications.Embedded;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Juice.Notifications.IntegrationTests.EmbeddedHostTests;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// The tenant-admin API in a host that embeds the pipeline (phase-5 M44-3; m44-architecture §3.4, §5.4, §9): mapped under the host's prefix,
    /// behind the host's authentication, with the host's roles as rights (Admin: all; Operator: read and operate; Viewer: none), only the
    /// embedded pages, only the host's tenant, and the admin's own JSON whatever the host's options are.
    /// </summary>
    public sealed class EmbeddedAdminTests : IAsyncLifetime
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private static readonly Guid Tenant = Guid.Parse("0193f0aa-0000-7000-8000-0000000ad301");
        private const string Prefix = "/notifications";
        private static readonly string Api = $"{Prefix}/api/v1/tenants/{Tenant}";
        private readonly ScratchDatabase _database = new();

        public ValueTask InitializeAsync() => _database.InitializeAsync();

        public ValueTask DisposeAsync() => _database.DisposeAsync();

        /// <summary>The host's sign-in: the role in the <c>X-Role</c> header, a user named in <c>X-User</c>; none is anonymous.</summary>
        private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
            : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
        {
            public const string Name = "host";

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                if (Request.Headers["X-Role"].ToString() is not { Length: > 0 } role)
                {
                    return Task.FromResult(AuthenticateResult.NoResult());
                }
                var user = Request.Headers["X-User"].ToString() is { Length: > 0 } name ? name : "alice";
                var identity = new ClaimsIdentity([new Claim("preferred_username", user), new Claim(ClaimTypes.Role, role)], Name);
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Name)));
            }
        }

        /// <summary>The host's roles as rights (p5-d6), for its one tenant.</summary>
        private sealed class RoleAccess() : SingleTenantAdminAccess(Tenant)
        {
            protected override ValueTask<AdminRights> RightsAsync(ClaimsPrincipal user, CancellationToken ct)
                => ValueTask.FromResult(user.IsInRole("Admin") ? AdminRights.All
                    : user.IsInRole("Operator") ? AdminRights.Read | AdminRights.Operate
                    // One right alone (QA M44-3: the route matrix).
                    : user.IsInRole("Read") ? AdminRights.Read
                    : user.IsInRole("Operate") ? AdminRights.Operate
                    : user.IsInRole("Configure") ? AdminRights.Configure
                    : AdminRights.None);
        }

        /// <summary>A faulty access that grants everything everywhere: the embedded tenant check must still hold.</summary>
        private sealed class EverywhereAccess : INotificationsAdminAccess
        {
            public ValueTask<AdminRights> RightsAsync(ClaimsPrincipal user, Guid tenantId, CancellationToken ct = default) => ValueTask.FromResult(AdminRights.All);

            public ValueTask<AdminTenants> TenantsAsync(ClaimsPrincipal user, CancellationToken ct = default) => ValueTask.FromResult(new AdminTenants(true, []));
        }

        private static IServiceCollection Embedded(IServiceCollection services, string connectionString, bool runStages = false,
            Action<NotificationsEmbeddedOptions>? configure = null, string? provisioningPath = null)
            => services.AddJuiceNotificationsEmbedded(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Provisioning:Path"] = provisioningPath,
                ["Database:Migrate"] = "true",
                ["Stages:Run"] = runStages ? "true" : "false",
                ["Stages:Planner:Poll"] = "00:00:00.2",
                ["Stages:DeliveryPlanner:Poll"] = "00:00:00.2",
                ["Stages:Dispatcher:Poll"] = "00:00:00.2",
                // The receiver is plain http on this machine's private address, allowlisted through the admin.
                ["Delivery:AllowHttpToAllowlisted"] = "true",
            }).Build(), o =>
            {
                EmbeddedHost.Configure(connectionString)(o);
                o.TenantId = Tenant;
                o.ApplicationKey = "adminhost";
                configure?.Invoke(o);
                o.Types.Clear();
                o.Types.Add(new Types.TypeDeclaration("adminhost.thing", "A thing", "things", null, null, null, null,
                    JsonSerializer.SerializeToElement(new { type = "object" }), CorrelationRules.Optional, null, null,
                    JsonSerializer.SerializeToElement(new { webhook = "passthrough" })));
            });

        /// <summary>
        /// A minimal host: its own authentication and PascalCase JSON, the embedded pipeline, the admin mapped under the prefix; and, for a request
        /// with <c>X-Host-Transaction: rollback</c>, a transaction of the host's own open around it and rolled back after (a unit-of-work host).
        /// </summary>
        private async Task<WebApplication> HostAsync(bool everywhere = false, bool runStages = false, Action<NotificationsEmbeddedOptions>? configure = null,
            string? provisioning = null, Action<IServiceCollection>? services = null)
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddAuthentication(HeaderAuthentication.Name).AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>(HeaderAuthentication.Name, null);
            builder.Services.AddAuthorization();
            // The host's own API writes PascalCase: the admin's answers must not follow it.
            builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = null);
            builder.Services.AddSingleton<RecordingSink>();
            builder.Services.AddSingleton<INotificationsAuditSink>(sp => sp.GetRequiredService<RecordingSink>());
            // The host's own context and transaction, as EmbeddedHostTests' host has them: the client writes in it.
            builder.Services.AddDbContext<HostDbContext>(o => o.UseNpgsql(_database.ConnectionString));
            builder.Services.AddSingleton<EmbeddedHost.Committed>();
            builder.Services.AddScoped<HostTransaction>();
            builder.Services.AddScoped<INotificationTransaction>(sp => sp.GetRequiredService<HostTransaction>());
            string? provisioningPath = null;
            if (provisioning is not null)
            {
                provisioningPath = Path.Combine(Path.GetTempPath(), $"embedded-admin-provisioning-{Guid.NewGuid():N}.json");
                await File.WriteAllTextAsync(provisioningPath, provisioning, Ct);
            }
            Embedded(builder.Services, _database.ConnectionString, runStages, configure, provisioningPath);
            builder.Services.AddJuiceNotificationsAdmin();
            services?.Invoke(builder.Services);
            if (everywhere)
            {
                builder.Services.AddScoped<INotificationsAdminAccess, EverywhereAccess>();
            }
            else
            {
                builder.Services.AddScoped<INotificationsAdminAccess, RoleAccess>();
            }
            var app = builder.Build();
            app.Use(async (http, next) =>
            {
                if (http.Request.Headers["X-Host-Transaction"] != "rollback")
                {
                    await next(http);
                    return;
                }
                var host = http.RequestServices.GetRequiredService<HostDbContext>();
                await using var transaction = await host.Database.BeginTransactionAsync(http.RequestAborted);
                host.Things.Add(new Thing { Id = Guid.CreateVersion7(), Name = "rolled back with the request" });
                await host.SaveChangesAsync(http.RequestAborted);
                await next(http);
                await transaction.RollbackAsync(CancellationToken.None);
            });
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapJuiceNotificationsAdmin(Prefix);
            await app.StartAsync(Ct);
            return app;
        }

        /// <summary>The host's schema and table, beside the pipeline's (as EmbeddedHostTests creates them).</summary>
        private async Task HostSchemaAsync()
        {
            await using var db = new HostDbContext(new DbContextOptionsBuilder<HostDbContext>().UseNpgsql(_database.ConnectionString).Options);
            await db.Database.ExecuteSqlRawAsync("CREATE SCHEMA IF NOT EXISTS host; CREATE TABLE IF NOT EXISTS host.things (id uuid PRIMARY KEY, name text NOT NULL);", Ct);
        }

        private static HttpClient Client(WebApplication app, string? role, string? user = null)
        {
            var client = app.GetTestClient();
            if (role is not null)
            {
                client.DefaultRequestHeaders.Add("X-Role", role);
            }
            if (user is not null)
            {
                client.DefaultRequestHeaders.Add("X-User", user);
            }
            return client;
        }

        private static async Task<(HttpStatusCode Status, string Code)> ProblemAsync(Task<HttpResponseMessage> call)
        {
            using var response = await call;
            var body = await response.Content.ReadAsStringAsync(Ct);
            if (body.Length == 0)
            {
                return (response.StatusCode, "");
            }
            using var json = JsonDocument.Parse(body);
            return (response.StatusCode, json.RootElement.TryGetProperty("code", out var code) ? code.GetString()! : "");
        }

        private static async Task<HttpResponseMessage> OkAsync(Task<HttpResponseMessage> call)
        {
            var response = await call;
            Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
            return response;
        }

        [Fact]
        public async Task The_access_answer_names_the_mode_the_embedded_pages_and_the_callers_rights()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            using var admin = Client(app, "Admin");
            var access = (await (await OkAsync(admin.GetAsync($"{Prefix}/api/v1/access", Ct))).Content.ReadFromJsonAsync<AccessResponse>(Ct))!;
            Assert.Equal((false, false, AccessModes.Embedded), (access.PlatformAdmin, access.AllTenants, access.Mode));
            Assert.Equal(AdminPages.Embedded, access.Pages);
            var tenant = Assert.Single(access.Tenants);
            Assert.Equal(Tenant, tenant.Id);
            // No tenant-name hook registered: the name is unknown, as before the hook.
            Assert.Null(tenant.Name);
            Assert.Equal(["read", "operate", "configure"], tenant.Rights);

            using var operatorClient = Client(app, "Operator");
            var operated = (await (await OkAsync(operatorClient.GetAsync($"{Prefix}/api/v1/access", Ct))).Content.ReadFromJsonAsync<AccessResponse>(Ct))!;
            Assert.Equal(["read", "operate"], Assert.Single(operated.Tenants).Rights);

            using var viewer = Client(app, "Viewer");
            Assert.Empty((await (await OkAsync(viewer.GetAsync($"{Prefix}/api/v1/access", Ct))).Content.ReadFromJsonAsync<AccessResponse>(Ct))!.Tenants);
            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.NotTenantAdmin), await ProblemAsync(viewer.GetAsync($"{Api}/routes", Ct)));

            using var anonymous = Client(app, null);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Prefix}/api/v1/access", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Api}/routes", Ct)).StatusCode);
        }

        [Fact]
        public async Task An_operator_reads_and_retries_but_doesnt_configure()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            using var operatorClient = Client(app, "Operator");
            await OkAsync(operatorClient.GetAsync($"{Api}/routes", Ct));
            await OkAsync(operatorClient.GetAsync($"{Api}/deliveries", Ct));
            // Operate passes the rights filter: an unknown delivery is the handler's not_found, not a refusal.
            Assert.Equal((HttpStatusCode.NotFound, ErrorCodes.NotFound), await ProblemAsync(operatorClient.PostAsync($"{Api}/deliveries/{Guid.CreateVersion7()}/retry", null, Ct)));
            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.NotAllowed),
                await ProblemAsync(operatorClient.PutAsJsonAsync($"{Api}/routes/ops", new PutRouteBody(JsonSerializer.SerializeToElement(new { }), [], true), Ct)));
            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.NotAllowed),
                await ProblemAsync(operatorClient.PostAsJsonAsync($"{Api}/correlations/alert%3A1/resolve?application=adminhost", new ResolveCorrelationBody(null, null), Ct)));
        }

        /// <summary>
        /// QA (#14 round 1): a notification by id is an admin read, embedded too: an operator (Read) reads one the host sent, with its fields and
        /// deliveries; an unknown id is 404; a viewer (no right) and anonymous are refused; another tenant is tenant_forbidden.
        /// </summary>
        [Fact]
        public async Task A_notification_by_id_is_read_by_a_reader_and_refused_to_the_rest()
        {
            LocalStack.RequireAvailable();
            await HostSchemaAsync();
            await using var app = await HostAsync();
            Guid id;
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var host = scope.ServiceProvider.GetRequiredService<HostDbContext>();
                await using var transaction = await host.Database.BeginTransactionAsync(Ct);
                id = (await scope.ServiceProvider.GetRequiredService<INotificationClient>().SendAsync(
                    new NotificationToSend("adminhost.thing", "by-id-1") { Data = JsonSerializer.SerializeToElement(new { n = 3 }) }, Ct)).Id;
                await transaction.CommitAsync(Ct);
            }
            using var operatorClient = Client(app, "Operator");
            var read = await (await OkAsync(operatorClient.GetAsync($"{Api}/notifications/{id}", Ct))).Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal((id.ToString(), "adminhost.thing", "by-id-1"),
                (read.GetProperty("id").GetString(), read.GetProperty("type").GetString(), read.GetProperty("idempotencyKey").GetString()));
            Assert.Equal((HttpStatusCode.NotFound, ErrorCodes.NotFound), await ProblemAsync(operatorClient.GetAsync($"{Api}/notifications/{Guid.CreateVersion7()}", Ct)));
            using var viewer = Client(app, "Viewer");
            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.NotTenantAdmin), await ProblemAsync(viewer.GetAsync($"{Api}/notifications/{id}", Ct)));
            using var anonymous = Client(app, null);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Api}/notifications/{id}", Ct)).StatusCode);
            using var admin = Client(app, "Admin");
            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.TenantForbidden),
                await ProblemAsync(admin.GetAsync($"{Prefix}/api/v1/tenants/{Guid.CreateVersion7()}/notifications/{id}", Ct)));
        }

        /// <summary>
        /// A correlation is named by its application (keys are per application): an admin who leaves it out is told so at <c>/application</c>
        /// (400), not refused as a non-admin (#14 review); a viewer is still refused.
        /// </summary>
        [Fact]
        public async Task An_admin_leaving_out_the_correlations_application_is_told_it_is_missing()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            using var admin = Client(app, "Admin");
            foreach (var call in new Func<Task<HttpResponseMessage>>[]
            {
                () => admin.GetAsync($"{Api}/correlations/alert%3A1", Ct),
                () => admin.PostAsJsonAsync($"{Api}/correlations/alert%3A1/resolve", new ResolveCorrelationBody(null, null), Ct),
            })
            {
                using var response = await call();
                var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
                Assert.Equal((HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "/application"),
                    (response.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("errors")[0].GetProperty("pointer").GetString()));
            }
            using var viewer = Client(app, "Viewer");
            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.NotTenantAdmin), await ProblemAsync(viewer.GetAsync($"{Api}/correlations/alert%3A1", Ct)));
        }

        /// <summary>An admin configures the whole embedded setup end to end; each change is heard by the host's audit sink, naming the admin.</summary>
        [Fact]
        public async Task An_admin_configures_the_embedded_setup_and_the_host_hears_each_change_by_the_admins_name()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            using var admin = Client(app, "Admin", user: "ada");
            await OkAsync(admin.PutAsJsonAsync($"{Api}/integrations/hooks", new PutIntegrationBody("webhook", "webhook", null, TestHooks.SecretRef, null, null), Ct));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/integrations/hooks/targets/ops", new PutTargetBody("https://hooks.example.com/ops", null, null), Ct));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/routes/all", new PutRouteBody(JsonSerializer.SerializeToElement(new { type = "adminhost.*" }), ["ops"], true), Ct));
            using (var muted = await OkAsync(admin.PostAsJsonAsync($"{Api}/mutes", new AddMuteBody(JsonSerializer.SerializeToElement(new { type = "adminhost.thing" }), null,
                DateTimeOffset.UtcNow.AddHours(1), "maintenance"), Ct)))
            {
                Assert.Equal(HttpStatusCode.Created, muted.StatusCode);
                // Under the admin's prefix, where it can be read again.
                Assert.StartsWith($"{Api}/mutes/", muted.Headers.Location?.OriginalString);
            }
            await OkAsync(admin.PutAsJsonAsync($"{Api}/escalation-policies/page", new PutEscalationPolicyBody(
                JsonSerializer.SerializeToElement(new[] { new { afterMinutes = 5, recipients = new[] { new { kind = "route" } } } }), true), Ct));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/allowlist", new PutAllowlistBody("10.20.0.0/16", [8443]), Ct));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/settings", new TenantSettingsBody(50), Ct));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/types/adminhost.thing/templates/webhook", new PutTemplateBody("{\"x\":1}", null), Ct));
            foreach (var page in new[] { "integrations", "routes", "mutes", "escalation-policies", "allowlist", "settings", "types", "overview", "notifications",
                "correlations", "storms", "deliveries", "providers" })
            {
                await OkAsync(admin.GetAsync($"{Api}/{page}", Ct));
            }

            var sink = app.Services.GetRequiredService<RecordingSink>();
            foreach (var table in new[] { "integrations", "integration_targets", "routes", "mutes", "escalation_policies", "destination_allowlist" })
            {
                Assert.Contains(sink.Changes, c => c.Table == table && c.TenantId == Tenant.ToString());
            }
            Assert.Contains(sink.Changes, c => c.Table == "routes" && c.User == "ada");
        }

        /// <summary>
        /// An admin change commits on its own transaction (m44-architecture §6.4): with the host's own transaction open around the request and
        /// rolled back after, the change stays, and the host's row doesn't.
        /// </summary>
        [Fact]
        public async Task An_admin_change_commits_on_its_own_while_the_hosts_transaction_rolls_back()
        {
            LocalStack.RequireAvailable();
            await HostSchemaAsync();
            await using var app = await HostAsync();
            using var admin = Client(app, "Admin");
            admin.DefaultRequestHeaders.Add("X-Host-Transaction", "rollback");
            await OkAsync(admin.PutAsJsonAsync($"{Api}/allowlist", new PutAllowlistBody("own-transaction.example.com", [8443]), Ct));

            await using var db = _database.Context();
            Assert.True(await db.Allowlist.AnyAsync(a => a.TenantId == Tenant && a.Destination == "own-transaction.example.com", Ct));
            await using var host = new HostDbContext(new DbContextOptionsBuilder<HostDbContext>().UseNpgsql(_database.ConnectionString).Options);
            Assert.Empty(await host.Things.ToListAsync(Ct));
        }

        /// <summary>
        /// The embedded setup is the admin's (m44-architecture §9): an integration, target, route and allowlist entry put through the admin, and a
        /// request sent through the client in the host's transaction is delivered by that route.
        /// </summary>
        [Fact]
        public async Task A_request_sent_through_the_client_is_delivered_by_the_route_the_admin_configured()
        {
            LocalStack.RequireAvailable();
            TestHooks.SetSecret();
            await HostSchemaAsync();
            await using var receiver = await DeliveryTests.Receiver.StartAsync();
            await using var app = await HostAsync(runStages: true);
            using var admin = Client(app, "Admin");
            await OkAsync(admin.PutAsJsonAsync($"{Api}/integrations/hooks", new PutIntegrationBody("webhook", "webhook", null, TestHooks.SecretRef, null, null), Ct));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/integrations/hooks/targets/receiver", new PutTargetBody(receiver.Url, null, null), Ct));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/routes/all", new PutRouteBody(JsonSerializer.SerializeToElement(new { type = "adminhost.*" }), ["receiver"], true), Ct));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/allowlist", new PutAllowlistBody(receiver.Address.ToString(), [receiver.Port]), Ct));

            await using (var scope = app.Services.CreateAsyncScope())
            {
                var host = scope.ServiceProvider.GetRequiredService<HostDbContext>();
                await using var transaction = await host.Database.BeginTransactionAsync(Ct);
                await scope.ServiceProvider.GetRequiredService<INotificationClient>().SendAsync(
                    new NotificationToSend("adminhost.thing", "admin-route-1") { Data = JsonSerializer.SerializeToElement(new { n = 7 }) }, Ct);
                await transaction.CommitAsync(Ct);
                foreach (var action in scope.ServiceProvider.GetRequiredService<HostTransaction>().OnCommit)
                {
                    action();
                }
            }
            for (var i = 0; i < 300 && receiver.Requests.IsEmpty; i++)
            {
                await Task.Delay(100, Ct);
            }
            var received = Assert.Single(receiver.Requests);
            Assert.Contains("\"n\":7", received.Body);

            // The notification's page reads it by id, as an operator (Read): it and its delivery (M48 found it unmapped when embedded).
            using var operatorClient = Client(app, "Operator");
            var list = (await (await OkAsync(operatorClient.GetAsync($"{Api}/notifications", Ct))).Content.ReadFromJsonAsync<JsonElement>(Ct));
            var id = list.GetProperty("items")[0].GetProperty("id").GetGuid();
            // The receiver has it before the dispatcher saves Delivered: read until it does (as DeliveryTests.DeliveredAsync waits).
            JsonElement detail = default;
            for (var i = 0; i < 150; i++)
            {
                detail = (await (await OkAsync(operatorClient.GetAsync($"{Api}/notifications/{id}", Ct))).Content.ReadFromJsonAsync<JsonElement>(Ct));
                if (detail.GetProperty("deliveries") is { ValueKind: JsonValueKind.Array } ds && ds.GetArrayLength() > 0
                    && ds[0].GetProperty("status").GetString() == "delivered")
                {
                    break;
                }
                await Task.Delay(100, Ct);
            }
            Assert.Equal(("adminhost.thing", "delivered"), (detail.GetProperty("type").GetString(), detail.GetProperty("deliveries")[0].GetProperty("status").GetString()));
            Assert.Equal((HttpStatusCode.NotFound, ErrorCodes.NotFound), await ProblemAsync(operatorClient.GetAsync($"{Api}/notifications/{Guid.CreateVersion7()}", Ct)));
            using var viewer = Client(app, "Viewer");
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{Api}/notifications/{id}", Ct)).StatusCode);
        }

        [Fact]
        public async Task Another_tenant_is_forbidden_even_to_an_access_that_grants_everything()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync(everywhere: true);
            using var admin = Client(app, "Admin");
            var other = $"{Prefix}/api/v1/tenants/{Guid.CreateVersion7()}";
            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.TenantForbidden), await ProblemAsync(admin.GetAsync($"{other}/routes", Ct)));
            Assert.Equal((HttpStatusCode.Forbidden, ErrorCodes.TenantForbidden),
                await ProblemAsync(admin.PutAsJsonAsync($"{other}/allowlist", new PutAllowlistBody("10.0.0.0/8", null), Ct)));
            await OkAsync(admin.GetAsync($"{Api}/routes", Ct));
        }

        // ─── M57 N3: an integration whose provider isn't installed (this host sends webhook and email only: no chat providers) ───

        /// <summary>A core-only host that lists the channels it doesn't install (Observability's D3 sets these).</summary>
        private static void ChatOptional(NotificationsEmbeddedOptions o) => o.OptionalChannels.AddRange(["slack", "teams"]);

        private static string SlackFile(bool route = false, string channel = "slack", string target = $"\"addressRef\": \"{TestHooks.SecretRef}\"") => $$"""
            { "tenants": { "{{Tenant}}": {
                "integrations": { "chat": { "channel": "{{channel}}", "kind": "slack-webhook", "targets": { "alerts": { {{target}} } } } }
                {{(route ? ""","routes": { "all": { "match": { "type": "adminhost.*" }, "targets": ["alerts"] } }""" : "")}}
            } } }
            """;

        private static async Task<JsonElement> IntegrationAsync(HttpClient admin, string key)
        {
            var list = await (await OkAsync(admin.GetAsync($"{Api}/integrations", Ct))).Content.ReadFromJsonAsync<JsonElement>(Ct);
            return list.EnumerateArray().Single(i => i.GetProperty("key").GetString() == key);
        }

        [Fact]
        public async Task Provisioning_IntegrationWithoutProvider_KeptAndReportedDisabled_StartSucceeds()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync(configure: ChatOptional, provisioning: SlackFile());
            using var admin = Client(app, "Admin");
            var chat = await IntegrationAsync(admin, "chat");
            Assert.False(chat.GetProperty("available").GetBoolean());
            Assert.Equal("provider not installed", chat.GetProperty("reason").GetString());
            Assert.Equal(("slack", "slack-webhook"), (chat.GetProperty("channel").GetString(), chat.GetProperty("kind").GetString()));
            Assert.Equal("alerts", Assert.Single(chat.GetProperty("targets").EnumerateArray()).GetProperty("key").GetString());
            // An integration whose provider is installed says so.
            await OkAsync(admin.PutAsJsonAsync($"{Api}/integrations/hooks", new PutIntegrationBody("webhook", "webhook", null, TestHooks.SecretRef, null, null), Ct));
            Assert.True((await IntegrationAsync(admin, "hooks")).GetProperty("available").GetBoolean());
        }

        /// <summary>M57 review: a channel nothing sends is tolerated only when the host lists it; a typo (<c>emial</c>) and an unlisted package stop start.</summary>
        [Fact]
        public async Task Provisioning_UnregisteredChannel_RefusedByDefault_ToleratedOnlyWhenListed()
        {
            LocalStack.RequireAvailable();
            foreach (var channel in new[] { "emial", "slack" })
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => HostAsync(provisioning: SlackFile(channel: channel)));
                Assert.Contains("integration 'chat'", ex.Message);
            }
            // Listed: slack waits; a typo still doesn't, even beside it.
            await (await HostAsync(configure: ChatOptional, provisioning: SlackFile())).DisposeAsync();
            var typo = await Assert.ThrowsAsync<InvalidOperationException>(() => HostAsync(configure: ChatOptional, provisioning: SlackFile(channel: "emial")));
            Assert.Contains("integration 'chat'", typo.Message);
        }

        /// <summary>
        /// M57 review: a target kept while its provider wasn't installed is checked by the provider when it is, at send time, whatever started the
        /// host: three starts (core-only keeps it; the host adds the chat package without the file; it sends) never reach the unchecked address.
        /// </summary>
        [Fact]
        public async Task Delivery_ToAWaitingTarget_AfterTheProviderIsInstalled_FailsPolicy_NotSent()
        {
            LocalStack.RequireAvailable();
            await HostSchemaAsync();
            // Start 1: core-only, the file keeps the slack-webhook integration and its literal (metadata service) address.
            await (await HostAsync(configure: ChatOptional,
                provisioning: SlackFile(route: true, target: "\"address\": \"http://169.254.169.254/latest\""))).DisposeAsync();
            // Start 2: the chat package is installed, with no file: nothing re-validates the stored target at start.
            await using var app = await HostAsync(runStages: true, services: s => Juice.Notifications.Providers.Chat.ChatProviderRegistration.AddChatProviders(s));
            using var admin = Client(app, "Admin");
            Assert.True((await IntegrationAsync(admin, "chat")).GetProperty("available").GetBoolean());
            await OkAsync(admin.PutAsJsonAsync($"{Api}/types/adminhost.thing/templates/slack", new PutTemplateBody("{\"text\":\"hello\"}", null), Ct));
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var host = scope.ServiceProvider.GetRequiredService<HostDbContext>();
                await using var transaction = await host.Database.BeginTransactionAsync(Ct);
                await scope.ServiceProvider.GetRequiredService<INotificationClient>().SendAsync(new NotificationToSend("adminhost.thing", "waiting-1")
                    { Data = JsonSerializer.SerializeToElement(new { n = 1 }) }, Ct);
                await transaction.CommitAsync(Ct);
                foreach (var action in scope.ServiceProvider.GetRequiredService<HostTransaction>().OnCommit)
                {
                    action();
                }
            }
            JsonElement delivery = default;
            for (var i = 0; i < 150; i++)
            {
                var page = await (await OkAsync(admin.GetAsync($"{Api}/deliveries", Ct))).Content.ReadFromJsonAsync<JsonElement>(Ct);
                if (page.GetProperty("items").GetArrayLength() > 0 && page.GetProperty("items")[0].GetProperty("status").GetString() == "failed")
                {
                    delivery = page.GetProperty("items")[0];
                    break;
                }
                await Task.Delay(100, Ct);
            }
            Assert.Equal(("failed", "policy", 0), (delivery.GetProperty("status").GetString(), delivery.GetProperty("failureCategory").GetString(), delivery.GetProperty("attempts").GetInt32()));
            Assert.Contains("isn't one the slack-webhook provider sends to", delivery.GetProperty("lastError").GetString());
        }

        [Fact]
        public async Task Provisioning_AMisspelledKind_OfAnInstalledChannel_StillStopsStart()
        {
            LocalStack.RequireAvailable();
            var file = $$"""{ "tenants": { "{{Tenant}}": { "integrations": { "hooks": { "channel": "webhook", "kind": "webhok" } } } } }""";
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => HostAsync(provisioning: file));
            Assert.Contains("integration 'hooks'", ex.Message);
            Assert.Contains("providers are: webhook", ex.Message);
        }

        [Fact]
        public async Task AdminApi_NewIntegrationWithoutProvider_Refused()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            using var admin = Client(app, "Admin");
            Assert.Equal((HttpStatusCode.BadRequest, ErrorCodes.InvalidConfiguration),
                await ProblemAsync(admin.PutAsJsonAsync($"{Api}/integrations/chat", new PutIntegrationBody("slack", "slack-webhook", null, null, null, null), Ct)));
            Assert.Empty((await admin.GetFromJsonAsync<JsonElement>($"{Api}/integrations", Ct)).EnumerateArray());
        }

        [Fact]
        public async Task AdminApi_ExistingIntegrationWithoutProvider_ReadDisableDelete_Ok_OtherChangesRefused()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            await using (var db = _database.Context())
            {
                db.Add(new Data.Integration
                {
                    TenantId = Tenant, Key = "chat", Channel = "slack", Kind = "slack-webhook", Settings = "{}", Priority = 3, DefinitionHash = "d", UpdatedAt = Seed.Now,
                });
                await db.SaveChangesAsync(Ct);
            }
            using var admin = Client(app, "Admin");
            var read = await IntegrationAsync(admin, "chat");
            Assert.Equal((false, "provider not installed", true), (read.GetProperty("available").GetBoolean(), read.GetProperty("reason").GetString(),
                read.GetProperty("enabled").GetBoolean()));

            // Anything but enabled is refused, with the reason.
            foreach (var body in new[]
            {
                new PutIntegrationBody(null, null, null, null, 9, null),
                new PutIntegrationBody(null, null, JsonSerializer.SerializeToElement(new { a = 1 }), null, null, null),
                new PutIntegrationBody(null, "slack", null, null, null, null),
                new PutIntegrationBody(null, null, null, null, 9, false),
            })
            {
                using var refused = await admin.PutAsJsonAsync($"{Api}/integrations/chat", body, Ct);
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.Contains("provider not installed", await refused.Content.ReadAsStringAsync(Ct));
            }
            Assert.True((await IntegrationAsync(admin, "chat")).GetProperty("enabled").GetBoolean());

            // Enabled alone works, and the row stays as it was otherwise.
            var disabled = await (await OkAsync(admin.PutAsJsonAsync($"{Api}/integrations/chat", new PutIntegrationBody(null, null, null, null, null, false), Ct)))
                .Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal((false, 3, false), (disabled.GetProperty("enabled").GetBoolean(), disabled.GetProperty("priority").GetInt32(), disabled.GetProperty("available").GetBoolean()));
            await OkAsync(admin.PutAsJsonAsync($"{Api}/integrations/chat", new PutIntegrationBody(null, null, null, null, null, true), Ct));

            using var deleted = await admin.DeleteAsync($"{Api}/integrations/chat", Ct);
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            Assert.Empty((await admin.GetFromJsonAsync<JsonElement>($"{Api}/integrations", Ct)).EnumerateArray());
        }

        [Fact]
        public async Task Delivery_ToIntegrationWithoutProvider_FailsWithReason_NoRetryLoop()
        {
            LocalStack.RequireAvailable();
            await HostSchemaAsync();
            await using var app = await HostAsync(runStages: true, configure: ChatOptional, provisioning: SlackFile(route: true));
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var host = scope.ServiceProvider.GetRequiredService<HostDbContext>();
                await using var transaction = await host.Database.BeginTransactionAsync(Ct);
                await scope.ServiceProvider.GetRequiredService<INotificationClient>().SendAsync(new NotificationToSend("adminhost.thing", "no-provider-1")
                    { Data = JsonSerializer.SerializeToElement(new { n = 1 }) }, Ct);
                await transaction.CommitAsync(Ct);
                foreach (var action in scope.ServiceProvider.GetRequiredService<HostTransaction>().OnCommit)
                {
                    action();
                }
            }
            using var admin = Client(app, "Admin");
            JsonElement delivery = default;
            for (var i = 0; i < 150; i++)
            {
                var page = await (await OkAsync(admin.GetAsync($"{Api}/deliveries", Ct))).Content.ReadFromJsonAsync<JsonElement>(Ct);
                if (page.GetProperty("items").GetArrayLength() > 0 && page.GetProperty("items")[0].GetProperty("status").GetString() == "failed")
                {
                    delivery = page.GetProperty("items")[0];
                    break;
                }
                await Task.Delay(100, Ct);
            }
            Assert.Equal("failed", delivery.GetProperty("status").GetString());
            // On a host without the chat package the channel itself isn't registered: the planner's existing reason (a registered channel with no
            // provider reaches the dispatcher's, "No provider sends …").
            Assert.Equal("content", delivery.GetProperty("failureCategory").GetString());
            Assert.Contains("The channel slack isn't registered", delivery.GetProperty("lastError").GetString());
            // Final: a few polls later it is still the one failed delivery, not retried.
            await Task.Delay(1500, Ct);
            var after = (await (await OkAsync(admin.GetAsync($"{Api}/deliveries", Ct))).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items");
            Assert.Equal(1, after.GetArrayLength());
            Assert.Equal(("failed", delivery.GetProperty("attempts").GetInt32()), (after[0].GetProperty("status").GetString(), after[0].GetProperty("attempts").GetInt32()));
        }

        [Fact]
        public async Task Readiness_IntegrationWithoutProvider_WarnsNotUnready()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync(configure: ChatOptional, provisioning: SlackFile());
            await using var scope = app.Services.CreateAsyncScope();
            var health = await scope.ServiceProvider.GetRequiredService<INotificationsPipelineHealth>().ReadAsync(Ct);
            Assert.Equal(1, health.IntegrationsWithoutProvider.Count);
            Assert.Equal(["chat"], health.IntegrationsWithoutProvider.Keys);
            // The service's readiness check turns it into a warning (degraded, which still answers 200), never unhealthy.
            var result = await new Api.ProviderHealthCheck(scope.ServiceProvider.GetRequiredService<Data.NotificationsDbContext>(),
                scope.ServiceProvider.GetServices<INotificationProvider>()).CheckHealthAsync(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext(), Ct);
            Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded, result.Status);
            Assert.Contains("chat", result.Description);
        }

        /// <summary>M57: with no option set the host has every embedded page, as ever: the routes' pages and the access answer equal the set.</summary>
        [Fact]
        public async Task Embedded_DefaultPages_Unchanged()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            using var admin = Client(app, "Admin");
            var access = (await (await OkAsync(admin.GetAsync($"{Prefix}/api/v1/access", Ct))).Content.ReadFromJsonAsync<AccessResponse>(Ct))!;
            Assert.Equal(AdminPages.Embedded, access.Pages);
            Assert.Equal(AdminPages.Embedded.OrderBy(p => p), MappedPages(app).OrderBy(p => p));
        }

        /// <summary>The host's own tenant names, through the admin's hook.</summary>
        private sealed class HostTenantNames : INotificationsTenantNames
        {
            public ValueTask<IReadOnlyDictionary<Guid, string?>> NamesAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default)
                => ValueTask.FromResult<IReadOnlyDictionary<Guid, string?>>(tenantIds.ToDictionary(id => id, id => id == Tenant ? "Host tenant" : null));
        }

        /// <summary>t3: a host that registers <see cref="INotificationsTenantNames"/> gets its tenant's name in the access answer.</summary>
        [Fact]
        public async Task A_host_with_a_tenant_name_hook_gets_its_name_in_the_access_answer()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync(services: s => s.AddScoped<INotificationsTenantNames, HostTenantNames>());
            using var admin = Client(app, "Admin");
            var access = (await (await OkAsync(admin.GetAsync($"{Prefix}/api/v1/access", Ct))).Content.ReadFromJsonAsync<AccessResponse>(Ct))!;
            var tenant = Assert.Single(access.Tenants);
            Assert.Equal((Tenant, "Host tenant"), (tenant.Id, tenant.Name));
        }

        /// <summary>The pages that have a route under the tenant's path.</summary>
        private static IReadOnlyList<string> MappedPages(WebApplication app)
            => [.. app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => (e.RoutePattern.RawText ?? "").Contains("{tenantId", StringComparison.Ordinal))
                .Select(e => e.Metadata.GetMetadata<AdminPageMetadata>()?.Page ?? "none").Distinct()];

        /// <summary>
        /// M57: a host without the escalation page maps none of its routes (a read, a change and a delete all answer 404), the access answer lists
        /// the rest in menu order, and the other pages still answer; a page's detail routes go with it (notifications by id, correlations by key).
        /// </summary>
        [Fact]
        public async Task Embedded_PagesWithoutEscalation_EscalationEndpoints404_AccessListsTheRest()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync(configure: o =>
            {
                o.AdminPages.Remove(AdminPages.EscalationPolicies);
                o.AdminPages.Remove(AdminPages.Notifications);
                o.AdminPages.Remove(AdminPages.Correlations);
            });
            using var admin = Client(app, "Admin");
            var access = (await (await OkAsync(admin.GetAsync($"{Prefix}/api/v1/access", Ct))).Content.ReadFromJsonAsync<AccessResponse>(Ct))!;
            Assert.Equal(AdminPages.Embedded.Where(p => p is not (AdminPages.EscalationPolicies or AdminPages.Notifications or AdminPages.Correlations)), access.Pages);
            Assert.DoesNotContain(AdminPages.EscalationPolicies, MappedPages(app));

            var id = Guid.CreateVersion7();
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Api}/escalation-policies", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Api}/escalation-policies/p1", new { }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"{Api}/escalation-policies/p1", Ct)).StatusCode);
            // Detail routes belong to their page: no other group serves them.
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Api}/notifications", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Api}/notifications/{id}", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Api}/notifications/{id}/recipients", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Api}/correlations", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"{Api}/correlations/k/resolve?application=adminhost", new { }, Ct)).StatusCode);
            // The pages left still answer.
            await OkAsync(admin.GetAsync($"{Api}/routes", Ct));
            await OkAsync(admin.GetAsync($"{Api}/overview", Ct));
            await OkAsync(admin.GetAsync($"{Api}/deliveries", Ct));
            Assert.All(MappedPages(app), p => Assert.Contains(p, access.Pages));
        }

        /// <summary>Only the embedded pages are mapped, only under the prefix: the service's other routes don't exist here.</summary>
        [Fact]
        public async Task Routes_the_mode_lacks_and_routes_outside_the_prefix_are_not_there()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            using var admin = Client(app, "Admin");
            foreach (var path in new[] { $"{Api}/subscribers", $"{Api}/groups", $"{Api}/topics", $"{Api}/resolvers", $"{Api}/resolver-kinds", $"{Api}/display-groups",
                $"{Api}/me/inbox", $"{Api}/notifications/x", $"{Prefix}/api/v1/applications", $"{Prefix}/api/v1/callbacks/telegram/x",
                $"/api/v1/tenants/{Tenant}/routes", "/api/v1/access" })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(path, Ct)).StatusCode);
            }
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await admin.PostAsJsonAsync($"{Api}/notifications", new { }, Ct)).StatusCode);
        }

        /// <summary>The host's JSON is PascalCase; the admin's answers stay camelCase with camelCase enums, problems included.</summary>
        [Fact]
        public async Task The_admins_answers_keep_their_json_whatever_the_hosts_options()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            using var admin = Client(app, "Admin");
            await OkAsync(admin.PutAsJsonAsync($"{Api}/allowlist", new PutAllowlistBody("json.example.com", [8443]), Ct));
            var allowlist = await (await OkAsync(admin.GetAsync($"{Api}/allowlist", Ct))).Content.ReadAsStringAsync(Ct);
            Assert.Contains("\"destination\":\"json.example.com\"", allowlist);
            Assert.Contains("\"managedBy\":\"api\"", allowlist);
            var overview = await (await OkAsync(admin.GetAsync($"{Api}/overview", Ct))).Content.ReadAsStringAsync(Ct);
            Assert.DoesNotContain("\"At\":", overview);
            var access = await (await OkAsync(admin.GetAsync($"{Prefix}/api/v1/access", Ct))).Content.ReadAsStringAsync(Ct);
            Assert.Contains("\"mode\":\"embedded\"", access);
            using var refused = await admin.PutAsJsonAsync($"{Api}/routes/BAD KEY", new PutRouteBody(null, null, null), Ct);
            var problem = await refused.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("\"code\":\"invalid_configuration\"", problem);
            Assert.Contains("\"pointer\":", problem);
            Assert.Contains("\"status\":400", problem);
        }

        [Fact]
        public void Mapping_without_an_access_or_with_a_bad_prefix_throws()
        {
            var builder = WebApplication.CreateBuilder();
            Embedded(builder.Services, "Host=localhost;Database=none");
            builder.Services.AddJuiceNotificationsAdmin();
            using var app = builder.Build();
            Assert.Throws<InvalidOperationException>(() => app.MapJuiceNotificationsAdmin(Prefix));

            var withAccess = WebApplication.CreateBuilder();
            Embedded(withAccess.Services, "Host=localhost;Database=none");
            withAccess.Services.AddJuiceNotificationsAdmin().AddScoped<INotificationsAdminAccess, RoleAccess>();
            using var mapped = withAccess.Build();
            foreach (var bad in new[] { "notifications", "/n/", "/{x}", "//n" })
            {
                Assert.Throws<ArgumentException>(() => mapped.MapJuiceNotificationsAdmin(bad));
            }
        }

        /// <summary>Embedded plus admin: still nothing of the service in the container (M43's composition rule).</summary>
        [Fact]
        public void The_admin_adds_nothing_of_the_service_to_the_container()
        {
            var services = new ServiceCollection().AddLogging();
            Embedded(services, "Host=localhost;Database=none");
            services.AddJuiceNotificationsAdmin();
            var named = services.SelectMany(d => new[] { d.ServiceType, d.ImplementationType, d.ImplementationInstance?.GetType() })
                .Where(t => t is not null).Select(t => t!.FullName ?? t.Name).Distinct().ToList();
            string[] forbidden = ["Microsoft.AspNetCore.Authentication", "Microsoft.AspNetCore.SignalR", "RabbitMQ", "Juice.EventBus.RabbitMQ", "Juice.Audit",
                "Juice.MultiTenant", "Juice.Notifications.Api.Producers", "Juice.Notifications.Api.TenantAccessAdminAccess", "Juice.Notifications.Messaging",
                "Juice.Notifications.People.IdentityRecipientResolver", "Juice.Notifications.People.ServiceTypesProvisioner", "Microsoft.AspNetCore.Http.Json.JsonOptions"];
            Assert.DoesNotContain(named, n => forbidden.Any(f => n.StartsWith(f, StringComparison.Ordinal)));
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(IConfigureOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>));
            using var provider = services.BuildServiceProvider();
            Assert.Null(provider.GetService<IAdminFallbackCaller>());
            Assert.Null(provider.GetService<IAdminPlatformRole>());
            Assert.Equal(new Hosting.NotificationsHosting(Hosting.NotificationsMode.Embedded, Tenant), provider.GetRequiredService<Hosting.NotificationsHosting>());
        }

        /// <summary>
        /// The pages and rights as mapped (read from the endpoints, not listed by hand): every tenant route belongs to a page the mode has, and
        /// every change needs Configure but retry and replay (Operate) and the template preview (Read).
        /// </summary>
        [Fact]
        public async Task Every_mapped_route_belongs_to_an_embedded_page_and_needs_its_right()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            AdminRoutes.AssertPagesAndRights(app.Services, AdminPages.Embedded, $"{Prefix}/api/v1/tenants/", everyRouteIsAPage: true);
        }

        /// <summary>
        /// QA (M44-3): every mapped admin route, called over HTTP as each role (Read, Operate, Configure alone, Admin, none, anonymous) and on
        /// another tenant's path. The guard answers as the route's right says: anonymous 401; no right <c>not_tenant_admin</c>; a right short of
        /// the route's <c>not_allowed</c>; another tenant <c>tenant_forbidden</c>, even to Admin; and a caller with the right reaches the handler,
        /// whose answer (to placeholder ids and an empty body) is never an error of the server.
        /// </summary>
        [Fact]
        public async Task Every_route_answers_each_role_as_its_right_says()
        {
            LocalStack.RequireAvailable();
            await using var app = await HostAsync();
            var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<AdminPageMetadata>() is not null && (e.RoutePattern.RawText ?? "").Contains("{tenantId", StringComparison.Ordinal))
                .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => (Endpoint: e, Method: m)))
                .ToList();
            Assert.True(endpoints.Count > 20, $"{endpoints.Count} routes");
            var other = Guid.CreateVersion7();
            // An admin names the correlation's application (keys are per application).
            string PathOf(RouteEndpoint e, Guid tenant) => "/" + System.Text.RegularExpressions.Regex.Replace(e.RoutePattern.RawText!.TrimStart('/'), @"\{([^}:=?*]+)([^}]*)\}",
                m => m.Groups[1].Value == "tenantId" ? tenant.ToString() : m.Groups[2].Value.Contains("guid", StringComparison.Ordinal) ? Guid.CreateVersion7().ToString() : "qa-x")
                + (e.RoutePattern.RawText!.Contains("/correlations/{key}", StringComparison.Ordinal) ? "?application=adminhost" : "");
            async Task<(HttpStatusCode Status, string Code)> CallAsync(string? role, string method, string path)
            {
                using var client = Client(app, role);
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (!HttpMethods.IsGet(method) && !HttpMethods.IsDelete(method) && !HttpMethods.IsHead(method))
                {
                    request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
                }
                using var response = await client.SendAsync(request, Ct);
                var body = await response.Content.ReadAsStringAsync(Ct);
                var code = "";
                if (body.Length > 0 && body.TrimStart().StartsWith('{'))
                {
                    try
                    {
                        using var json = JsonDocument.Parse(body);
                        code = json.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
                    }
                    catch (JsonException)
                    {
                    }
                }
                return (response.StatusCode, code);
            }
            var failures = new List<string>();
            var guardCodes = new[] { ErrorCodes.NotAllowed, ErrorCodes.NotTenantAdmin, ErrorCodes.TenantForbidden };
            foreach (var (endpoint, method) in endpoints)
            {
                var path = PathOf(endpoint, Tenant);
                var needed = NotificationsAdminRegistration.Needed(endpoint, method);
                void Expect(string who, (HttpStatusCode Status, string Code) got, Func<(HttpStatusCode Status, string Code), bool> ok, string expected)
                {
                    if (!ok(got))
                    {
                        failures.Add($"{method} {endpoint.RoutePattern.RawText} as {who}: {(int)got.Status} {got.Code}, expected {expected}");
                    }
                }
                Expect("anonymous", await CallAsync(null, method, path), g => g.Status == HttpStatusCode.Unauthorized, "401");
                Expect("none", await CallAsync("Viewer", method, path), g => g == (HttpStatusCode.Forbidden, ErrorCodes.NotTenantAdmin), "403 not_tenant_admin");
                foreach (var (role, rights) in new[] { ("Read", AdminRights.Read), ("Operate", AdminRights.Operate), ("Configure", AdminRights.Configure), ("Admin", AdminRights.All) })
                {
                    var got = await CallAsync(role, method, path);
                    if ((rights & needed) == needed)
                    {
                        Expect(role, got, g => (int)g.Status < 500 && !(g.Status == HttpStatusCode.Forbidden && guardCodes.Contains(g.Code)), "the handler's answer, not the guard's or a 5xx");
                    }
                    else
                    {
                        Expect(role, got, g => g == (HttpStatusCode.Forbidden, ErrorCodes.NotAllowed), "403 not_allowed");
                    }
                }
                Expect("Admin, another tenant", await CallAsync("Admin", method, PathOf(endpoint, other)),
                    g => g == (HttpStatusCode.Forbidden, ErrorCodes.TenantForbidden), "403 tenant_forbidden");
            }
            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }
    }

    /// <summary>The admin's mapped routes, as the endpoint data source has them, checked against the pages and the rights rule.</summary>
    internal static class AdminRoutes
    {
        /// <summary>
        /// Every route under <paramref name="tenantPrefix"/> with a page names one of <paramref name="pages"/> and needs its right. With
        /// <paramref name="everyRouteIsAPage"/> (embedded), every route there must have a page first (none of the service's producer or callback
        /// routes is there), so one without fails instead of being left out; the service also maps the producers' routes under the tenant.
        /// </summary>
        public static void AssertPagesAndRights(IServiceProvider services, IReadOnlyList<string> pages, string tenantPrefix, bool everyRouteIsAPage = false)
        {
            var under = services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => ("/" + e.RoutePattern.RawText?.TrimStart('/')).StartsWith(tenantPrefix, StringComparison.Ordinal)).ToList();
            if (everyRouteIsAPage)
            {
                var pageless = under.Where(e => e.Metadata.GetMetadata<AdminPageMetadata>() is null).Select(e => e.RoutePattern.RawText).ToList();
                Assert.True(pageless.Count == 0, $"routes under {tenantPrefix} without a page: {string.Join(", ", pageless)}");
            }
            var endpoints = under.Where(e => e.Metadata.GetMetadata<AdminPageMetadata>() is not null).ToList();
            Assert.NotEmpty(endpoints);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var endpoint in endpoints)
            {
                var page = endpoint.Metadata.GetMetadata<AdminPageMetadata>()!.Page;
                Assert.Contains(page, pages);
                seen.Add(page);
                var path = endpoint.RoutePattern.RawText!;
                foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                {
                    var right = NotificationsAdminRegistration.Needed(endpoint, method);
                    var expected = HttpMethods.IsGet(method) ? AdminRights.Read
                        : path.EndsWith("/retry", StringComparison.Ordinal) || path.EndsWith("/replay", StringComparison.Ordinal) ? AdminRights.Operate
                        : path.EndsWith("/templates/preview", StringComparison.Ordinal) ? AdminRights.Read
                        : AdminRights.Configure;
                    Assert.True(expected == right, $"{method} {path} needs {right}, not {expected}");
                }
            }
            // No page the mode has is without a route (the service's people pages are mapped by the service itself).
            Assert.All(pages.Where(p => p is not (AdminPages.DisplayGroups or AdminPages.Subscribers or AdminPages.Groups or AdminPages.Topics or AdminPages.Applications)),
                p => Assert.Contains(p, seen));
        }
    }
}
