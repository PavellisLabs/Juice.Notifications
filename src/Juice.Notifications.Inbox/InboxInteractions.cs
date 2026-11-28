using Juice.Notifications.Api;
using Juice.Notifications.Api.Contracts;
using Juice.Notifications.Data;
using Juice.Notifications.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Juice.Notifications.Inbox
{
    /// <summary>
    /// A producer's say over what an inbox item's action or acknowledgement does (M56). The host registers one, scoped, for the exact type keys it
    /// decides; the endpoints call it after the inbox has checked the person, the item and the correlation, and before the interaction is recorded.
    /// </summary>
    public interface IInboxInteractionHandler
    {
        /// <summary>Exact type keys (ordinal). Two handlers naming one type: <c>AddJuiceNotificationsInbox</c> throws when the host starts.</summary>
        IReadOnlyCollection<string> Types { get; }

        /// <summary>
        /// null: accepted (the inbox then records it). An <see cref="IResult"/>: refused, returned to the caller unchanged, and nothing is recorded.
        /// Runs and commits before the inbox records the interaction, so a retry after a failed record reaches it again: it must refuse or no-op
        /// idempotently.
        /// </summary>
        Task<IResult?> DecideAsync(InboxInteraction interaction, HttpContext http, CancellationToken ct);
    }

    /// <summary>The handlers by type, checked once: a type with two is a host that can't say which decides.</summary>
    internal static class InboxInteractionHandlers
    {
        public static void Validate(IEnumerable<IInboxInteractionHandler> handlers)
        {
            var owners = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (var handler in handlers)
            {
                foreach (var type in handler.Types)
                {
                    if (!owners.TryAdd(type, handler.GetType()))
                    {
                        throw new InvalidOperationException(
                            $"Two inbox interaction handlers name the type '{type}' ({owners[type].Name} and {handler.GetType().Name}). A type has one handler.");
                    }
                }
            }
        }

        public static IInboxInteractionHandler? For(IEnumerable<IInboxInteractionHandler> handlers, string typeKey)
            => handlers.FirstOrDefault(h => h.Types.Contains(typeKey, StringComparer.Ordinal));
    }

    /// <summary>Checks the handlers when the host starts, so a duplicate stops it rather than the first click.</summary>
    internal sealed class InboxInteractionHandlerCheck(IServiceProvider services) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            Check(services);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public static void Check(IServiceProvider services)
        {
            using var scope = services.CreateScope();
            InboxInteractionHandlers.Validate(scope.ServiceProvider.GetServices<IInboxInteractionHandler>());
        }
    }

    internal static class InboxInteractionEndpoint
    {
        /// <summary>
        /// The person's action or acknowledgement, in the order the contract fixes: the inbox's own checks, a repeat answered from the record, the
        /// type's handler (a refusal goes back as it is), then the record and the hub after it commits.
        /// </summary>
        public static async Task<IResult> InteractAsync(Guid tenantId, Guid id, string kind, string actionId, HttpContext http, PersonInboxEditor editor,
            PersonInboxReader reader, IInboxEvents events, ILogger logger, CancellationToken ct)
        {
            var person = InboxEndpoints.Me(http);
            var prepared = await editor.PrepareAsync(tenantId, person, id, kind, actionId, ct);
            if (ApiResults.Failure(prepared) is { } failure)
            {
                return failure;
            }
            var plan = prepared.Value!;
            if (plan.Repeat)
            {
                return await reader.GetAsync(tenantId, person, id, ct) is { } current
                    ? Results.Ok(InboxEndpoints.ToResponse(current))
                    : ApiResults.NotFound("There is no such item in your inbox.");
            }

            var handler = InboxInteractionHandlers.For(http.RequestServices.GetServices<IInboxInteractionHandler>(), plan.Interaction.TypeKey);
            if (handler is null)
            {
                if (http.RequestServices.GetRequiredService<NotificationsHosting>().Mode == NotificationsMode.Embedded)
                {
                    return ApiResults.Problem(StatusCodes.Status409Conflict, ErrorCodes.InteractionUnhandled, "Nothing here decides this item.");
                }
            }
            else
            {
                IResult? refusal;
                try
                {
                    refusal = await handler.DecideAsync(plan.Interaction, http, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The inbox interaction handler failed for type {Type}.", plan.Interaction.TypeKey);
                    return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, detail: "The decision could not be made. Try again.");
                }
                if (refusal is not null)
                {
                    return refusal;
                }
            }

            var recorded = await editor.RecordAsync(plan.Interaction, ct);
            if (ApiResults.Failure(recorded) is { } missing)
            {
                return missing;
            }
            await events.PublishAsync(new InboxChange(tenantId, person, InboxChange.Changed, [recorded.Value!.Id]), CancellationToken.None);
            return Results.Ok(InboxEndpoints.ToResponse(recorded.Value));
        }
    }
}
