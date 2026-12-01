namespace Juice.Notifications.Admin
{
    /// <summary>
    /// The tenant's display name for the access answer (<c>GET {prefix}/api/v1/access</c>, m44-architecture §3.4); null when unknown. Optional:
    /// with none registered every name is null. It is asked only about tenants the caller has a right in, once per tenant; a lookup that fails
    /// gives a null name, not a failed answer. The name is passed as stored: the Console escapes it.
    /// </summary>
    public interface INotificationsTenantNames
    {
        ValueTask<string?> NameAsync(Guid tenantId, CancellationToken ct = default);
    }
}
