using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Juice.Notifications.Api;
using Juice.Notifications.Planning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>
    /// The identity provider behind a private CA: signing keys and the directory are read only over TLS the configured CA vouches for.
    /// Needs no local stack.
    /// </summary>
    public sealed class ProviderTlsTests : IAsyncLifetime
    {
        private readonly string _caFile = Path.GetTempFileName();
        private WebApplication _provider = null!;
        private string _url = "";
        /// <summary>Where the metadata says the signing keys are; null: beside the metadata, over TLS.</summary>
        private string? _jwksUri;

        public async ValueTask InitializeAsync()
        {
            var now = DateTimeOffset.UtcNow;
            using var caKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var caRequest = new CertificateRequest("CN=test CA", caKey, HashAlgorithmName.SHA256);
            caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            using var ca = caRequest.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
            await File.WriteAllTextAsync(_caFile, ca.ExportCertificatePem());

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            using var issued = request.Create(ca, now.AddDays(-1), now.AddDays(1), [1, 2, 3, 4]);
            using var withKey = issued.CopyWithPrivateKey(key);
            // Through PKCS#12: Windows can't serve TLS with a key that was never stored.
            var server = X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12), null);

            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrelHttpsConfiguration();
            builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(server)));
            _provider = builder.Build();
            _provider.MapGet("/metadata", () => Results.Json(new Dictionary<string, string>
            {
                ["issuer"] = "http://idp.example/realms/juice",
                ["jwks_uri"] = _jwksUri ?? _url + "/jwks",
            }));
            _provider.MapGet("/jwks", () => Results.Json(new { keys = Array.Empty<object>() }));
            _provider.MapPost("/realms/juice/protocol/openid-connect/token", () => Results.Json(new { access_token = "t", expires_in = 60 }));
            _provider.MapGet("/admin/realms/juice/users/{id}", () => Results.NotFound());
            await _provider.StartAsync();
            _url = _provider.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        }

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            File.Delete(_caFile);
        }

        /// <summary>Metadata and signing keys, as the first request carrying a token reads them.</summary>
        private async Task ReadSigningKeysAsync(string? caFile)
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Authority"] = "http://idp.example/realms/juice",
                ["Auth:MetadataAddress"] = _url + "/metadata",
                ["Auth:CaFile"] = caFile,
            }).Build();
            await using var services = new ServiceCollection().AddLogging().AddNotificationsAuthentication(configuration).BuildServiceProvider();
            var options = services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
            await options.ConfigurationManager!.GetConfigurationAsync(TestContext.Current.CancellationToken);
        }

        [Fact]
        public Task Signing_keys_are_read_from_a_provider_the_CA_file_vouches_for()
            => ReadSigningKeysAsync(_caFile);

        [Fact]
        public async Task A_certificate_is_refused_without_the_CA()
            => Assert.Contains("AuthenticationException", (await Assert.ThrowsAsync<InvalidOperationException>(() => ReadSigningKeysAsync(null))).ToString());

        [Fact]
        public async Task Signing_keys_over_plain_http_are_refused()
        {
            _jwksUri = "http://127.0.0.1:1/jwks";
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadSigningKeysAsync(_caFile));
            Assert.Contains("IDX20108", refused.ToString()); // the address must be https
        }

        private async Task ReadUserAsync(string? caFile)
        {
            Environment.SetEnvironmentVariable("NOTIFICATIONS_TLS_TEST_SECRET", "secret");
            var options = new IdentityOptions
            {
                Directories =
                {
                    ["kc"] = new KeycloakDirectoryOptions
                    {
                        BaseUrl = _url, Realm = "juice", ClientId = "notifications-directory",
                        ClientSecretRef = "env:NOTIFICATIONS_TLS_TEST_SECRET", CaFile = caFile,
                    },
                },
            };
            using var directory = new KeycloakIdentityDirectory(Options.Create(options), TimeProvider.System, NullLogger<KeycloakIdentityDirectory>.Instance);
            await directory.UserAsync("kc", Guid.NewGuid(), "u", CancellationToken.None, TestContext.Current.CancellationToken);
        }

        [Fact]
        public Task The_directory_trusts_its_CA_file()
            => ReadUserAsync(_caFile);

        [Fact]
        public async Task The_directory_refuses_a_certificate_without_the_CA()
            => Assert.Contains("AuthenticationException", (await Assert.ThrowsAsync<ResolverUnavailableException>(() => ReadUserAsync(null))).ToString());

        [Fact]
        public async Task A_CA_file_with_no_certificate_is_a_problem_at_start()
        {
            await File.WriteAllTextAsync(_caFile, "not a certificate", TestContext.Current.CancellationToken);
            var directory = new KeycloakDirectoryOptions { BaseUrl = _url, Realm = "juice", ClientId = "c", ClientSecretRef = "env:X", CaFile = _caFile };
            Assert.Contains("CaFile", directory.Problem());
        }
    }
}
