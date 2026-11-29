using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Juice.Notifications.Data.SqlServer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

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
