using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Juice.MultiTenant.Testing;
using Juice.Notifications.Admin;
using Juice.Notifications.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// The operator role (#82, <see cref="AuthOptions.OperatorRole"/>): read and operate (retry, replay) in the tenant its claim names, never
    /// configure. The host is built like <see cref="TenancyTests"/>, with test callers instead of Keycloak's tokens.
    /// </summary>
    public sealed class OperatorRoleTests : IAsyncLifetime
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private static readonly TestCaller Operator = TestCaller.Member(TestTenants.A, new AuthOptions().OperatorRole);
        private static readonly TestCaller TenantAdmin = TestCaller.Member(TestTenants.A, new AuthOptions().TenantAdminRole);

        private readonly NotificationsApp _app = new(host =>
        {
            host.UseSetting("Tenancy:Directory", "Configured");
            host.UseSetting("Tenancy:Tenants:0:Id", TestTenants.A.ToString());
            host.UseSetting("Tenancy:Tenants:0:Status", "Active");
            host.UseSetting("Tenancy:Tenants:1:Id", TestTenants.B.ToString());
            host.UseSetting("Tenancy:Tenants:1:Status", "Active");
            host.ConfigureTestServices(services =>
            {
                services.AddTransient<IClaimsTransformation, ClientTokens>();
                services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestCallerAuthentication>(TestCallerAuthentication.Scheme, null);
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    o.DefaultScheme = TestCallerAuthentication.Scheme;
                    o.DefaultAuthenticateScheme = TestCallerAuthentication.Scheme;
                    o.DefaultChallengeScheme = TestCallerAuthentication.Scheme;
                });
            });
        });

        /// <summary>A test caller whose subject starts <c>client-</c> is a client's own token (client credentials): <c>azp</c> = <c>client_id</c>.</summary>
        private sealed class ClientTokens : IClaimsTransformation
        {
            public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
            {
                if (principal.FindFirst("sub")?.Value is { } sub && sub.StartsWith("client-", StringComparison.Ordinal) && principal.FindFirst("azp") is null)
                {
                    principal.AddIdentity(new ClaimsIdentity([new Claim("azp", sub), new Claim("client_id", sub)]));
                }
                return Task.FromResult(principal);
            }
        }

        public ValueTask InitializeAsync() => _app.InitializeAsync();

        public ValueTask DisposeAsync() => _app.DisposeAsync();

        private HttpClient Client(TestCaller caller)
        {
            var client = _app.Client();
            client.DefaultRequestHeaders.Add(TestCaller.HeaderName, caller.Header);
            return client;
        }

        private static async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient client, HttpMethod method, string path, string? json = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (json is not null)
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }
            using var response = await client.SendAsync(request, Ct);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
        }

        private static string? Code(string body) => body.Length == 0 ? null
            : JsonElement.Parse(body) is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty("code", out var code) ? code.GetString() : null;

        [Fact]
        public async Task The_access_answer_gives_an_operator_read_and_operate_in_their_tenant_only()
        {
            LocalStack.RequireAvailable();
            using var client = Client(Operator);
            var (status, body) = await SendAsync(client, HttpMethod.Get, "/api/v1/access");
            Assert.True(status == HttpStatusCode.OK, $"{status} {body}");
            var tenant = Assert.Single(JsonElement.Parse(body).GetProperty("tenants").EnumerateArray());
            Assert.Equal(TestTenants.A, tenant.GetProperty("id").GetGuid());
            Assert.Equal(["read", "operate"], tenant.GetProperty("rights").EnumerateArray().Select(r => r.GetString()));
        }

        [Fact]
        public async Task An_operator_has_no_right_in_another_tenant()
        {
            LocalStack.RequireAvailable();
            using var client = Client(Operator);
            var (status, body) = await SendAsync(client, HttpMethod.Get, $"/api/v1/tenants/{TestTenants.B}/routes");
            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.Equal("tenant_forbidden", Code(body));
        }

        /// <summary>
        /// An operator's client token is bound to its claim's tenant like a tenant admin's, not a cross-tenant producer. The same client without
        /// the role does name another tenant (a producer), so the binding is the role's doing.
        /// </summary>
        [Fact]
        public async Task An_operators_client_token_is_bound_to_its_claims_tenant()
        {
            LocalStack.RequireAvailable();
            using var operatorClient = Client(new TestCaller("client-ops", TestTenants.A, new AuthOptions().OperatorRole));
            var (status, body) = await SendAsync(operatorClient, HttpMethod.Get, $"/api/v1/tenants/{TestTenants.B}/routes");
            Assert.True(status == HttpStatusCode.Forbidden && Code(body) == "tenant_forbidden", $"{status} {body}");
            using var producer = Client(new TestCaller("client-ops", TestTenants.A));
            (status, body) = await SendAsync(producer, HttpMethod.Get, $"/api/v1/tenants/{TestTenants.B}/routes");
            Assert.True(status == HttpStatusCode.Forbidden && Code(body) == ErrorCodes.NotTenantAdmin, $"{status} {body}");
        }

        [Fact]
        public async Task An_operator_reads_every_admin_page_including_the_services_own()
        {
            LocalStack.RequireAvailable();
            using var client = Client(Operator);
            foreach (var page in new[] { "routes", "deliveries", "display-groups", "subscribers", "groups", "topics" })
            {
                var (status, body) = await SendAsync(client, HttpMethod.Get, $"/api/v1/tenants/{TestTenants.A}/{page}");
                Assert.True(status == HttpStatusCode.OK, $"{page}: {status} {body}");
            }
        }

        [Fact]
        public async Task An_operator_may_retry_and_replay()
        {
            LocalStack.RequireAvailable();
            using var client = Client(Operator);
            // No such delivery: past the rights check, the handler answers.
            var (retry, retryBody) = await SendAsync(client, HttpMethod.Post, $"/api/v1/tenants/{TestTenants.A}/deliveries/{Guid.CreateVersion7()}/retry");
            Assert.True(retry == HttpStatusCode.NotFound, $"retry: {retry} {retryBody}");
            var (replay, replayBody) = await SendAsync(client, HttpMethod.Post, $"/api/v1/tenants/{TestTenants.A}/deliveries/replay", "{}");
            Assert.True(replay != HttpStatusCode.Forbidden, $"replay: {replay} {replayBody}");
        }

        /// <summary>
        /// Every endpoint of a tenant that needs Configure, as mapped (so one added later is covered): the operator is refused with
        /// <c>not_allowed</c>, the tenant admin isn't, so the request reached the rights check rather than failing before it.
        /// </summary>
        [Fact]
        public async Task Every_configure_endpoint_refuses_an_operator()
        {
            LocalStack.RequireAvailable();
            // A change that stops needing Configure is a decision: it must be added here.
            Assert.Equal(["POST /api/v1/tenants/{tenantId:guid}/deliveries/replay", "POST /api/v1/tenants/{tenantId:guid}/deliveries/{id:guid}/retry",
                "POST /api/v1/tenants/{tenantId:guid}/templates/preview"],
                TenantChanges().Where(c => c.Needed != AdminRights.Configure).Select(c => $"{c.Method} {c.Pattern}").Order(StringComparer.Ordinal));
            using var asOperator = Client(Operator);
            using var asAdmin = Client(TenantAdmin);
            var checkedEndpoints = new List<string>();
            foreach (var (method, path) in ConfigureEndpoints())
            {
                var (status, body) = await SendAsync(asOperator, method, path, "{}");
                Assert.True(status == HttpStatusCode.Forbidden && Code(body) == ErrorCodes.NotAllowed, $"{method} {path}: {status} {body}");
                var (adminStatus, adminBody) = await SendAsync(asAdmin, method, path, "{}");
                Assert.False(adminStatus == HttpStatusCode.Forbidden, $"admin {method} {path}: {adminStatus} {adminBody}");
                checkedEndpoints.Add($"{method} {path}");
            }
            // The two filters' endpoints are both in the list: the admin package's, and the service's own (people, display groups).
            Assert.Contains(checkedEndpoints, e => e.StartsWith("PUT ") && e.Contains("/routes/"));
            Assert.Contains(checkedEndpoints, e => e.StartsWith("PUT ") && e.Contains("/display-groups/"));
            Assert.Contains(checkedEndpoints, e => e.StartsWith("PUT ") && e.Contains("/groups/"));
        }

        /// <summary>
        /// The handler's required strings that aren't route values, as a query (the allowlist's delete names its destination): binding runs
        /// before the rights check, so without them the request would fail before reaching it.
        /// </summary>
        private static string RequiredQuery(RouteEndpoint endpoint)
        {
            var nullability = new System.Reflection.NullabilityInfoContext();
            var names = endpoint.Metadata.OfType<System.Reflection.MethodInfo>().FirstOrDefault()?.GetParameters()
                .Where(p => p.ParameterType == typeof(string) && p.Name is { } name && endpoint.RoutePattern.GetParameter(name) is null
                    && nullability.Create(p).WriteState == System.Reflection.NullabilityState.NotNull)
                .Select(p => p.Name + "=operator-check").ToList() ?? [];
            return names.Count == 0 ? "" : "?" + string.Join('&', names);
        }

        /// <summary>A producer's own changes in a tenant (sending, holding and releasing a correlation): no person may make them.</summary>
        private static readonly string[] ProducerOnly = ["/notifications", "/hold", "/release"];

        /// <summary>
        /// The tenant's changes that need Configure: every mapped non-GET endpoint under <c>/api/v1/tenants/{tenantId}</c> but a member's own
        /// (<c>me</c>) and a producer's (<see cref="ProducerOnly"/>), with its route values filled.
        /// </summary>
        private IEnumerable<(HttpMethod Method, string Path)> ConfigureEndpoints()
            => TenantChanges().Where(c => c.Needed == AdminRights.Configure).Select(c => (c.Method, c.Path));

        /// <summary>Every mapped non-GET admin endpoint of a tenant (see <see cref="ConfigureEndpoints"/>), with the right it needs.</summary>
        private IEnumerable<(HttpMethod Method, string Pattern, string Path, AdminRights Needed)> TenantChanges()
        {
            var endpoints = _app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
            foreach (var endpoint in endpoints)
            {
                var pattern = endpoint.RoutePattern;
                if (pattern.RawText is not { } raw || !raw.TrimStart('/').StartsWith("api/v1/tenants/{tenantId", StringComparison.Ordinal)
                    || raw.Contains("/me/") || raw.EndsWith("/me") || ProducerOnly.Any(p => raw.TrimEnd('/').EndsWith(p, StringComparison.Ordinal)))
                {
                    continue;
                }
                foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                {
                    if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
                    {
                        continue;
                    }
                    var path = "/" + string.Join('/', pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
                    {
                        Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart literal => literal.Content,
                        Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart { Name: "tenantId" } => TestTenants.A.ToString(),
                        Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart p when p.ParameterPolicies.Any(x => x.Content == "guid")
                            => Guid.CreateVersion7().ToString(),
                        Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart => "operator-check",
                        _ => "",
                    }))));
                    yield return (new HttpMethod(method), "/" + raw.TrimStart('/'), path + RequiredQuery(endpoint), NotificationsAdminRegistration.Needed(endpoint, method));
                }
            }
        }
    }
}
