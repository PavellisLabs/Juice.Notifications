using Juice.Notifications.Data;
using Juice.Notifications.Data.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Juice.Notifications.EF.SqlServer
{
    /// <summary>For <c>dotnet ef migrations add</c>: builds the model only, never connects.</summary>
    public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
    {
        public NotificationsDbContext CreateDbContext(string[] args)
        {
            var options = new DbContextOptionsBuilder<NotificationsDbContext>();
            SqlServerNotificationsDatabase.Instance.Configure(options, "Server=localhost;Database=notifications_design;Trusted_Connection=True;TrustServerCertificate=True");
            return new NotificationsDbContext(options.Options);
        }
    }
}
