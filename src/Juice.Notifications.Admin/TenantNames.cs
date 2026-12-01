namespace Juice.Notifications.Admin
{
    /// <summary>
    /// The tenants' display names for the access answer (<c>GET {prefix}/api/v1/access</c>, m44-architecture §3.4). Optional: with none registered
    /// every name is null. It is asked once per answer, with the distinct tenants the caller has a right in (never with none), under a short
    /// deadline; a lookup that fails or runs past it gives null names, not a failed answer. A tenant missing from the result, or with an empty or
    /// blank name, has none. A name is passed as stored: the Console escapes it.
    /// </summary>
    public interface INotificationsTenantNames
    {
        ValueTask<IReadOnlyDictionary<Guid, string?>> NamesAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default);
    }
}
