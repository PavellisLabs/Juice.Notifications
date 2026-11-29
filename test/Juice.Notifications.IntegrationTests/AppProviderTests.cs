using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Juice.Notifications.Data.SqlServer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>The App's choice of database (Database:Provider): needs no server, the host is only built and its services read.</summary>
    public sealed class AppProviderTests
    {
        private static WebApplicationFactory<Program> App(string? provider, string connectionString) => new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:Notifications", connectionString);
            host.UseSetting("Database:Migrate", "false");
            host.UseSetting("Auth:Authority", "http://127.0.0.1:1/realms/none");
            host.UseSetting("Auth:RequireHttpsMetadata", "false");
            if (provider is not null)
            {
                host.UseSetting("Database:Provider", provider);
            }
        });

        [Fact]
        public void App_ProviderSqlServer_RegistersSqlServerClaimStoreSqlAndClassifier_AndNothingOfPostgres()
        {
            using var app = App("SqlServer", "Server=127.0.0.1,1;Database=none;User Id=x;Password=x;Connect Timeout=1");
            using var scope = app.Services.CreateScope();
            Assert.IsType<SqlServerClaimStore>(scope.ServiceProvider.GetRequiredService<IClaimStore>());
            var sql = Assert.IsType<SqlServerSql>(app.Services.GetRequiredService<INotificationsSql>());
            Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", ((IProviderBoundSql)sql).EfProviderName);
            Assert.Empty(app.Services.GetServices<INotificationsSql>().Where(s => s is PostgresSql));
            Assert.IsNotType<PostgresClaimStore>(scope.ServiceProvider.GetRequiredService<IClaimStore>());
            Assert.Single(app.Services.GetServices<IDbErrorClassifier>(), c => c is SqlServerErrorClassifier);
            using var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", db.Database.ProviderName);
        }

        [Fact]
        public void App_NoProvider_IsPostgres_WithItsClaimStoreAndStatements()
        {
            using var app = App(null, "Host=127.0.0.1;Port=1;Database=none;Username=x;Password=x;Timeout=1");
            using var scope = app.Services.CreateScope();
            Assert.IsType<PostgresClaimStore>(scope.ServiceProvider.GetRequiredService<IClaimStore>());
            Assert.IsType<PostgresSql>(app.Services.GetRequiredService<INotificationsSql>());
        }

        [Fact]
        public void App_UnknownProvider_FailsAtStart_ListingTheKnownOnes()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => App("Oracle", "x").CreateClient());
            Assert.Contains("PostgreSQL", ex.ToString());
            Assert.Contains("SqlServer", ex.ToString());
        }
    }
}
