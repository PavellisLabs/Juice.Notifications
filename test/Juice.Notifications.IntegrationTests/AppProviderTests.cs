using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Juice.Notifications.Data.SqlServer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>The App's choice of database (<c>Database:Provider</c>): the host registers the chosen provider's services and nothing of the other's.</summary>
    public sealed class AppProviderTests : IAsyncLifetime
    {
        private readonly NotificationsApp _app = new();

        public ValueTask InitializeAsync() => _app.InitializeAsync();

        public ValueTask DisposeAsync() => _app.DisposeAsync();

        [Fact]
        public void App_ProviderChosen_RegistersItsClaimStoreSqlAndClassifier_AndNothingOfTheOther()
        {
            LocalStack.RequireAvailable();
            using var scope = _app.Services.CreateScope();
            var claims = scope.ServiceProvider.GetServices<IClaimStore>().ToList();
            var sql = _app.Services.GetServices<INotificationsSql>().ToList();
            using var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            if (LocalStack.IsSqlServer)
            {
                Assert.IsType<SqlServerClaimStore>(Assert.Single(claims));
                var registered = Assert.IsType<SqlServerSql>(Assert.Single(sql));
                Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", ((IProviderBoundSql)registered).EfProviderName);
                Assert.Single(_app.Services.GetServices<IDbErrorClassifier>(), c => c is SqlServerErrorClassifier);
                Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", db.Database.ProviderName);
            }
            else
            {
                Assert.IsType<PostgresClaimStore>(Assert.Single(claims));
                Assert.IsType<PostgresSql>(Assert.Single(sql));
                Assert.DoesNotContain(_app.Services.GetServices<IDbErrorClassifier>(), c => c is SqlServerErrorClassifier);
                Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", db.Database.ProviderName);
            }
        }

        /// <summary>The App as Program builds it, with nothing started (no hosted service connects), so no server is needed: runs on CI.</summary>
        private static WebApplicationFactory<Program> Unstarted(string? provider, string connectionString)
            => new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            {
                host.UseSetting("ConnectionStrings:Notifications", connectionString);
                host.UseSetting("Auth:Authority", "http://127.0.0.1:1/realms/none");
                host.UseSetting("Auth:RequireHttpsMetadata", "false");
                if (provider is not null)
                {
                    host.UseSetting("Database:Provider", provider);
                }
                host.ConfigureTestServices(services => services.RemoveAll<Microsoft.Extensions.Hosting.IHostedService>());
            });

        [Fact]
        public void App_ProviderSqlServer_RegistersSqlServerClaimStoreSqlAndClassifier()
        {
            using var app = Unstarted(" sqlserver\r", "Server=127.0.0.1,1;Database=none;User Id=x;Password=x");
            using var scope = app.Services.CreateScope();
            // Only the chosen provider's services: not PostgreSQL's claim store or statements registered first and winning a TryAdd.
            Assert.IsType<SqlServerClaimStore>(Assert.Single(scope.ServiceProvider.GetServices<IClaimStore>()));
            var sql = Assert.IsType<SqlServerSql>(Assert.Single(app.Services.GetServices<INotificationsSql>()));
            Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", ((IProviderBoundSql)sql).EfProviderName);
            Assert.Single(app.Services.GetServices<IDbErrorClassifier>(), c => c is SqlServerErrorClassifier);
            Assert.DoesNotContain(app.Services.GetServices<IDbErrorClassifier>(), c => c.GetType().Namespace!.Contains("PostgreSQL", StringComparison.Ordinal));
            using var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", db.Database.ProviderName);
        }

        [Fact]
        public void App_ProviderMissing_IsPostgres_AndRegistersOnlyItsOwn()
        {
            using var app = Unstarted(null, "Host=127.0.0.1;Port=1;Database=none;Username=x;Password=x");
            using var scope = app.Services.CreateScope();
            Assert.IsType<PostgresClaimStore>(Assert.Single(scope.ServiceProvider.GetServices<IClaimStore>()));
            Assert.IsType<PostgresSql>(Assert.Single(app.Services.GetServices<INotificationsSql>()));
            Assert.DoesNotContain(app.Services.GetServices<IDbErrorClassifier>(), c => c is SqlServerErrorClassifier);
        }

        [Fact]
        public void App_UnknownProvider_FailsAtStart_ListingTheKnownOnes()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            {
                host.UseSetting("ConnectionStrings:Notifications", "x");
                host.UseSetting("Database:Provider", "Oracle");
            }).CreateClient());
            Assert.Contains("PostgreSQL", ex.ToString());
            Assert.Contains("SqlServer", ex.ToString());
        }
    }
}
