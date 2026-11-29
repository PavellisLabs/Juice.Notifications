namespace Juice.Notifications.Data.Dialect
{
    /// <summary>
    /// An <see cref="INotificationsSql"/> that names the EF Core provider it was written for (<c>DatabaseFacade.ProviderName</c>), so
    /// <c>db.Sql()</c> refuses to run its statements on another provider's context. Each dialect's implementation should implement it.
    /// </summary>
    public interface IProviderBoundSql : INotificationsSql
    {
        string EfProviderName { get; }
    }
}
