using Juice.Notifications.Embedded;

namespace Juice.Notifications.Data.SqlServer
{
    public static class EmbeddedSqlServer
    {
        /// <summary>
        /// The host's database is SQL Server (design D17, owner decision 6): <c>ConnectionString</c> is its connection string, and the pipeline's
        /// tables are its <c>notifications</c> schema, with a history table of their own. The database needs <c>READ_COMMITTED_SNAPSHOT</c>.
        /// </summary>
        public static NotificationsEmbeddedOptions UseSqlServer(this NotificationsEmbeddedOptions options)
        {
            options.Database = SqlServerNotificationsDatabase.Instance;
            return options;
        }
    }
}
