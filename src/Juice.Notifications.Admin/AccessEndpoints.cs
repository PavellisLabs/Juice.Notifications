using System.Security.Claims;
using Juice.Notifications.Admin;
using Juice.Notifications.Api.Contracts;
using Juice.Notifications.Data;
using Juice.Notifications.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Juice.Notifications.Api
{
    /// <summary>
    /// <c>GET {prefix}/api/v1/access</c> (phase-4c-plan I50, m44-architecture §3.4): the tenants the caller administers and its rights in each, as
    /// <see cref="INotificationsAdminAccess"/> decides, the hosting mode and the pages it has. A caller with no right gets no tenants (the
    /// Console's no-access page), not a refusal.
    /// </summary>
    internal static class AccessEndpoints
    {
        public static void MapAccessEndpoints(this IEndpointRouteBuilder admin, IReadOnlyList<string> pages)
            => admin.MapGet("/api/v1/access", (ClaimsPrincipal user, INotificationsAdminAccess access, NotificationsHosting hosting, NotificationsDbContext db,
                    IServiceProvider services, CancellationToken ct) => GetAsync(user, access, hosting, db, services, pages, ct))
                .WithTags("Access");

        private static async Task<IResult> GetAsync(ClaimsPrincipal user, INotificationsAdminAccess access, NotificationsHosting hosting, NotificationsDbContext db,
            IServiceProvider services, IReadOnlyList<string> pages, CancellationToken ct)
        {
            var administered = await access.TenantsAsync(user, ct);
            // Every tenant: listed are those the service knows, which are those with a linked application, in id order so the switcher's
            // order is stable. Any other tenant is still the caller's (AllTenants): a deep link to it is opened, as the API answers it.
            IReadOnlyList<Guid> ids = administered.Every
                ? await db.ApplicationTenants.AsNoTracking().Select(t => t.TenantId).Distinct().OrderBy(id => id).ToListAsync(ct)
                : administered.Ids.Distinct().Order().ToList();
            var permitted = new List<(Guid Id, AdminRights Rights)>(ids.Count);
            foreach (var id in ids)
            {
                var rights = await access.RightsAsync(user, id, ct);
                if (rights != AdminRights.None)
                {
                    permitted.Add((id, rights));
                }
            }
            // The names (INotificationsTenantNames, optional): asked once, only about the tenants the caller has a right in, so the answer and the
            // directory's traffic say nothing of the others.
            var names = permitted.Count > 0 && services.GetService<INotificationsTenantNames>() is { } hook
                ? await NamesAsync(hook, permitted.Select(t => t.Id).ToList(), services, ct)
                : null;
            var tenants = permitted.Select(t => new AccessTenantResponse(t.Id, names?.GetValueOrDefault(t.Id) is { } name && !string.IsNullOrWhiteSpace(name) ? name : null,
                AdminRightNames.Of(t.Rights))).ToList();
            var platformAdmin = hosting.Mode == NotificationsMode.Service && services.GetService<IAdminPlatformRole>()?.IsPlatformAdmin(user) == true;
            return Results.Ok(new AccessResponse(platformAdmin, administered.Every, tenants,
                hosting.Mode == NotificationsMode.Embedded ? AccessModes.Embedded : AccessModes.Service, pages));
        }

        /// <summary>How long the names may take: past it the answer goes out without them.</summary>
        internal static readonly TimeSpan NamesTimeout = TimeSpan.FromSeconds(2);

        /// <summary>
        /// The tenants' names, or none: a lookup that fails or takes longer than <see cref="NamesTimeout"/> is logged and the names left out, as
        /// the access answer is the Console's way in. The request's own cancellation still ends the request.
        /// </summary>
        private static async ValueTask<IReadOnlyDictionary<Guid, string?>?> NamesAsync(INotificationsTenantNames names, IReadOnlyCollection<Guid> ids,
            IServiceProvider services, CancellationToken ct)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(NamesTimeout);
            try
            {
                // WaitAsync: the deadline holds even for a hook that ignores its token.
                return await names.NamesAsync(ids, deadline.Token).AsTask().WaitAsync(deadline.Token);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                var logger = services.GetService<ILoggerFactory>()?.CreateLogger(typeof(INotificationsTenantNames).FullName!);
                if (e is OperationCanceledException && deadline.IsCancellationRequested)
                {
                    logger?.LogWarning("The names of tenants {TenantIds} took longer than {Timeout}; the access answer leaves them out.", ids, NamesTimeout);
                }
                else
                {
                    logger?.LogWarning(e, "The names of tenants {TenantIds} could not be looked up; the access answer leaves them out.", ids);
                }
                return null;
            }
        }
    }
}
