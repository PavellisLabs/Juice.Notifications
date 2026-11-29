using Microsoft.EntityFrameworkCore;

namespace Juice.Notifications.Data.Dialect
{
    /// <summary>A delivery whose failure check is due: its tenant and id.</summary>
    public sealed record MarkedRow(Guid TenantId, Guid Id);

    /// <summary>A recipient a failure check locked: whether its failure was raised, and where its planning stands.</summary>
    public sealed record LockedRecipient(Guid TenantId, Guid Id, DateTimeOffset? FailureRaisedAt, string Outcome, DateTimeOffset? NextAt);

    /// <summary>A device registration as written: its id, when it was first made, and the locale it keeps.</summary>
    public sealed record RegisteredRow(Guid Id, DateTimeOffset CreatedAt, string? Locale);

    /// <summary>Where a type's items go in a tenant, and whether the tenant chose that group (columns by the context's snake-case names).</summary>
    public sealed class GroupPlace
    {
        public string Group { get; init; } = "";
        public bool Chosen { get; init; }
    }

    /// <summary>
    /// Every statement of the pipeline that is not portable SQL, one method each (design D17). Values come in as parameters in the order the
    /// statement reads them (lock spaces, outcome names, ids), so a dialect holds no constants of the core. Every statement keeps its
    /// <c>tenant_id</c> predicate. A method that returns rows returns what the statement locked or wrote, as the call site read it.
    /// </summary>
    public interface INotificationsSql
    {
        IDbLocks Locks { get; }

        // ---- Inbox
        /// <summary>The tenant's inbox integration, inserted if missing; the rows written.</summary>
        Task<int> InboxIntegrationEnsureAsync(NotificationsDbContext db, Guid tenantId, Guid id, string key, string channel, string kind, string settings,
            string managedBy, DateTimeOffset now, CancellationToken ct);

        /// <summary>The built-in groups the tenant lacks.</summary>
        Task<int> InboxGroupsSeedAsync(NotificationsDbContext db, Guid tenantId, DateTimeOffset now, Guid[] ids, string[] keys, string[] names, int[] positions,
            CancellationToken ct);

        /// <summary><c>inbox_group</c>: where a type's items go in the tenant.</summary>
        Task<string> InboxGroupForAsync(NotificationsDbContext db, Guid tenantId, string typeKey, CancellationToken ct);

        Task<GroupPlace> InboxPlaceAsync(NotificationsDbContext db, Guid tenantId, string typeKey, CancellationToken ct);

        /// <summary>Open items into the group (or of the type) where their types go now; how many moved.</summary>
        Task<int> InboxRehomeAsync(NotificationsDbContext db, Guid tenantId, string? groupKey, string? typeKey, CancellationToken ct);

        /// <summary>The item of a delivery, once; the rows written.</summary>
        Task<int> InboxItemInsertAsync(NotificationsDbContext db, Guid tenantId, Guid itemId, Guid subscriberId, Guid deliveryId, string type, string title,
            string body, string? url, string? actions, bool actionable, string priority, DateTimeOffset now, CancellationToken ct);

        /// <summary>The interaction, once; the rows written.</summary>
        Task<int> InboxInteractionInsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid itemId, Guid deliveryId, Guid? correlationId,
            Guid subscriberId, string kind, string actionId, DateTimeOffset now, CancellationToken ct);

        /// <summary>Restores an archived item into the group its type goes to now; the rows changed.</summary>
        Task<int> InboxItemRestoreAsync(NotificationsDbContext db, Guid tenantId, Guid[] subscriberIds, Guid itemId, CancellationToken ct);

        // ---- Correlation
        Task<int> CorrelationUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid applicationId, string key, string open, DateTimeOffset now,
            CancellationToken ct);

        /// <summary>Clears the claims of the correlation's running escalations and moves their versions on.</summary>
        Task<int> CorrelationEscalationsFenceAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, DateTimeOffset now,
            CancellationToken ct);

        /// <summary>The parked escalations are due now; how many.</summary>
        Task<int> CorrelationEscalationsResumeAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, DateTimeOffset now,
            CancellationToken ct);

        /// <summary>Stops the running escalations whose policy stops on acknowledgement.</summary>
        Task<int> CorrelationEscalationsStopOnAcknowledgeAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, string stopped,
            string acknowledged, DateTimeOffset now, CancellationToken ct);

        Task<int> CorrelationStopRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string[] stillPlanned,
            CancellationToken ct);

        Task<int> CorrelationStopNotificationsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string planning,
            string running, DateTimeOffset now, CancellationToken ct);

        Task<int> CorrelationStopDeliveriesAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string cancelled, string pending, string retrying,
            string resolved, string closed, string reason, DateTimeOffset now, CancellationToken ct);

        Task<int> CorrelationStopEscalationsAsync(NotificationsDbContext db, Guid tenantId, Guid correlationId, string running, string stopped, string stopReason,
            DateTimeOffset now, CancellationToken ct);

        // ---- Route targets
        /// <summary>Removes the <c>route_targets</c> rows whose route no longer names the target (the routes it reads are locked shared).</summary>
        Task<int> RouteTargetsReleaseStaleAsync(NotificationsDbContext db, Guid tenantId, Guid[] targetIds, CancellationToken ct);

        // ---- People
        Task<int> ChatContactPointUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid subscriberId, string channel, string address,
            string addressHash, string keyId, string masked, DateTimeOffset now, string linkedBy, string health, CancellationToken ct);

        /// <summary>Takes one of the person's hourly verification codes; 0 when none is left.</summary>
        Task<int> VerificationAllowanceTakeAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, DateTimeOffset now, DateTimeOffset hourAgo,
            int sendsPerHour, CancellationToken ct);

        /// <summary>Returns one send to the hourly allowance if the hour that counted it is still current (<paramref name="since"/> is an hour back).</summary>
        Task<int> VerificationAllowanceGiveBackAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, DateTimeOffset since, CancellationToken ct);

        /// <summary>A new code replaces the old unless another was made since <paramref name="resendBefore"/>; the rows written.</summary>
        Task<int> VerificationCodeUpsertAsync(NotificationsDbContext db, Guid tenantId, Guid contactPointId, string codeHash, DateTimeOffset now,
            DateTimeOffset expires, DateTimeOffset resendBefore, CancellationToken ct);

        /// <summary>Links an application to a tenant, if it isn't.</summary>
        Task<int> ApplicationTenantLinkAsync(NotificationsDbContext db, Guid applicationId, Guid tenantId, DateTimeOffset linkedAt, CancellationToken ct);

        /// <summary>An application, inserted if its key or client id is not taken.</summary>
        Task<int> ApplicationEnsureAsync(NotificationsDbContext db, Guid id, string key, string name, string clientId, DateTimeOffset now, CancellationToken ct);

        /// <summary>An embedded host's application renamed.</summary>
        Task<int> ApplicationRenameAsync(NotificationsDbContext db, string key, string clientId, string name, DateTimeOffset now, CancellationToken ct);

        /// <summary>An embedded host's application linked to its tenant, if it isn't.</summary>
        Task<int> EmbeddedApplicationTenantLinkAsync(NotificationsDbContext db, Guid applicationId, Guid tenantId, DateTimeOffset linkedAt, CancellationToken ct);

        /// <summary>One statement: the device, and the row it ended as.</summary>
        Task<List<RegisteredRow>> DeviceRegisterAsync(NotificationsDbContext db, Guid tenantId, Guid id, Guid subscriberId, string platform, string appId,
            string token, string tokenHash, string keyId, string? locale, DateTimeOffset now, CancellationToken ct);

        /// <summary>Removes the person's registrations past the newest <paramref name="keep"/>.</summary>
        Task<int> DevicePruneAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, int keep, CancellationToken ct);

        /// <summary>Removes up to <paramref name="batch"/> registrations unseen since <paramref name="unseen"/>.</summary>
        Task<int> DeviceSweepAsync(NotificationsDbContext db, DateTimeOffset unseen, int batch, CancellationToken ct);

        /// <summary>The person's roles as carried: others removed, these upserted in order.</summary>
        Task<int> SubscriberRolesRecordAsync(NotificationsDbContext db, Guid tenantId, Guid subscriberId, string[] roles, DateTimeOffset now, CancellationToken ct);

        // ---- Planning
        Task<int> ResolverDisableAsync(NotificationsDbContext db, Guid tenantId, string key, string managedBy, string definitionHash, DateTimeOffset now,
            CancellationToken ct);

        Task<int> ResolverEnsureAsync(NotificationsDbContext db, Guid tenantId, Guid id, string key, string[] handles, string settings, bool enabled,
            string managedBy, string definitionHash, DateTimeOffset now, CancellationToken ct);

        /// <summary>The subscribers an identity list names, made or updated; arrays are in step.</summary>
        Task<int> SubscribersUpsertAsync(NotificationsDbContext db, Guid tenantId, DateTimeOffset now, Guid[] ids, string[] sources, string[] externalIds,
            string?[] names, string?[] locales, string?[] timeZones, CancellationToken ct);

        /// <summary>Contact points of a plan, in key order, within the per-person limit; arrays are in step.</summary>
        Task<int> ContactPointsStoreAsync(NotificationsDbContext db, Guid tenantId, string keyId, DateTimeOffset now, string health, Guid[] ids,
            Guid[] subscriberIds, string[] channels, string[] addresses, string[] addressHashes, bool[] verified, string[] sources, string[] masks,
            int maxPerPerson, CancellationToken ct);

        // ---- Storms
        /// <summary>Adds <paramref name="n"/> to the route's count of the minute; the count after.</summary>
        Task<int> StormMinuteCountAsync(NotificationsDbContext db, Guid tenantId, string route, DateTimeOffset minute, int n, CancellationToken ct);

        /// <summary>Opens a storm unless the route has one open; the rows written.</summary>
        Task<int> StormStartAsync(NotificationsDbContext db, Guid tenantId, Guid id, string route, DateTimeOffset now, int peak, int digested, CancellationToken ct);

        // ---- Workflow
        Task<int> WorkflowThrottleEntryInsertAsync(NotificationsDbContext db, Guid tenantId, Guid notificationId, int step, string typeKey, string key,
            DateTimeOffset windowStart, CancellationToken ct);

        Task<int> WorkflowDigestInsertAsync(NotificationsDbContext db, Guid tenantId, Guid id, string typeKey, string by, string key, string open,
            DateTimeOffset now, DateTimeOffset closes, bool dryRun, CancellationToken ct);

        /// <summary>Closes an open digest at the version the worker loaded; the rows changed (1, or the claim is lost).</summary>
        Task<int> DigestCloseAsync(NotificationsDbContext db, Guid tenantId, Guid id, int version, string closed, string open, DateTimeOffset now, CancellationToken ct);

        /// <summary>The synchronous form of <see cref="DigestCloseAsync"/> (a give-up).</summary>
        int DigestClose(NotificationsDbContext db, Guid tenantId, Guid id, int version, string closed, string open, DateTimeOffset now);

        // ---- Failure events
        /// <summary>Marked deliveries after <paramref name="after"/> in id order, locked, skipping those another transaction holds.</summary>
        Task<List<MarkedRow>> FailureEventMarkedDeliveriesAsync(NotificationsDbContext db, Guid after, int batch, CancellationToken ct);

        /// <summary>The recipients, in id order, locked, skipping those another transaction holds.</summary>
        Task<List<LockedRecipient>> FailureEventLockRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid[] recipientIds, CancellationToken ct);

        /// <summary>Settled recipients whose check waited (<paramref name="settledPredicate"/> is a predicate over literals), locked, skipping held ones.</summary>
        Task<List<LockedRecipient>> FailureEventDueRecipientsAsync(NotificationsDbContext db, string settledPredicate, int batch, CancellationToken ct);

        // ---- Producer events
        /// <summary>The oldest producer events, locked, skipping held ones, as read-only rows.</summary>
        Task<List<ProducerEvent>> ProducerEventsLockBatchAsync(NotificationsDbContext db, int batch, CancellationToken ct);

        // ---- Retry
        /// <summary>The deliveries, locked in id order; the ids that exist.</summary>
        Task<List<Guid>> RetryLockDeliveriesAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct);

        Task RetryLockRecipientsAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct);

        /// <summary>The requests of the deliveries, locked shared.</summary>
        Task RetryLockRequestsAsync(NotificationsDbContext db, Guid tenantId, Guid[] deliveryIds, CancellationToken ct);

        // ---- Retention
        Task RetentionLockRequestAsync(NotificationsDbContext db, Guid tenantId, Guid requestId, CancellationToken ct);
    }
}
