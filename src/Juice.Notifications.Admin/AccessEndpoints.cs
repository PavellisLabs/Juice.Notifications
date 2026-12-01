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
            // The names (INotificationsTenantNames, optional): asked only about a tenant the caller has a right in, so the answer and the directory's
            // traffic say nothing of the others.
            var names = services.GetService<INotificationsTenantNames>();
            var tenants = new List<AccessTenantResponse>(ids.Count);
            foreach (var id in ids)
            {
                var rights = await access.RightsAsync(user, id, ct);
                if (rights != AdminRights.None)
                {
                    tenants.Add(new AccessTenantResponse(id, names is null ? null : await NameAsync(names, id, services, ct), AdminRightNames.Of(rights)));
                }
            }
            var platformAdmin = hosting.Mode == NotificationsMode.Service && services.GetService<IAdminPlatformRole>()?.IsPlatformAdmin(user) == true;
            return Results.Ok(new AccessResponse(platformAdmin, administered.Every, tenants,
                hosting.Mode == NotificationsMode.Embedded ? AccessModes.Embedded : AccessModes.Service, pages));
        }

        /// <summary>
        /// The tenant's name, or null: a lookup that fails is logged and the name left out, as the access answer is the Console's way in. The
        /// request's own cancellation still ends the request.
        /// </summary>
        private static async ValueTask<string?> NameAsync(INotificationsTenantNames names, Guid id, IServiceProvider services, CancellationToken ct)
        {
            try
            {
                return await names.NameAsync(id, ct);
            }
            catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
            {
                services.GetService<ILoggerFactory>()?.CreateLogger(typeof(INotificationsTenantNames).FullName!)
                    .LogWarning(e, "The name of tenant {TenantId} could not be looked up; the access answer leaves it out.", id);
                return null;
            }
        }
    }
}
