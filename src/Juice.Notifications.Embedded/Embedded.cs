using System.Data.Common;
using Juice.Notifications.Data;
using Juice.Notifications.Data.Dialect;
using Juice.Notifications.Data.PostgreSQL;
using Juice.Notifications.Hosting;
using Juice.Notifications.Planning;
using Juice.Notifications.Types;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Juice.Notifications.Embedded
{
    /// <summary>
    /// What an embedded host says about itself (phase-5-plan I57, I61, I63): its database, the one tenant it is (its platform tenant id), and
    /// the one application it sends as, with the types it declares.
    /// </summary>
    public sealed class NotificationsEmbeddedOptions
    {
        /// <summary>The host's PostgreSQL: the pipeline's tables are its <c>notifications</c> schema (I60).</summary>
        public string? ConnectionString { get; set; }

        /// <summary>
        /// The database provider, chosen in code (design D17): null is PostgreSQL. <c>UseSqlServer()</c> (Juice.Notifications.EF.SqlServer) sets it.
        /// A <c>Database:Provider</c> in the pipeline's section that names another provider fails at start.
        /// </summary>
        public INotificationsDatabase? Database { get; set; }

        /// <summary>The host's tenant, every request's and every page's (I61): a deployment has one.</summary>
        public Guid TenantId { get; set; }

        /// <summary>The application the host sends as (its types' namespace: <c>observability</c> for <c>observability.alert.firing</c>).</summary>
        public string ApplicationKey { get; set; } = "";

        public string ApplicationName { get; set; } = "";

        /// <summary>The types, declared at start (each a new version when it changes, as a producer's declaration is).</summary>
        public List<TypeDeclaration> Types { get; } = [];

        /// <summary>
        /// The host's inbox, opt-in (M54): null (the default) leaves the host as it was. Set, people are recorded from their own sign-in to the
        /// host's inbox (<c>Juice.Notifications.Inbox</c>, which the host maps), and a request can name <c>role</c> recipients, who are the people
        /// recorded with that role.
        /// </summary>
        public EmbeddedInboxOptions? Inbox { get; set; }

        /// <summary>
        /// The admin pages the host offers (M57), starting as every page an embedded host has (<c>AdminPages.Embedded</c>): remove the ones the host
        /// doesn't want (a core-only host has no <c>escalation-policies</c>). Only those pages' endpoints are mapped and <c>/access</c> lists them. A
        /// page the mode lacks (<c>subscribers</c>) or an empty list is refused at start.
        /// </summary>
        public List<string> AdminPages { get; } = [.. Api.Contracts.AdminPages.Embedded];

        /// <summary>
        /// Channels whose provider package the host doesn't install (M57; a core-only host lists <c>slack</c> and <c>teams</c>), added to
        /// <c>Provisioning:OptionalChannels</c>: the provisioning file may name integrations for them, which are kept and read as unavailable
        /// (<c>provider not installed</c>) instead of stopping start. Empty by default. Their targets are validated only once the provider is
        /// installed, at send time; a secret URL belongs in <c>addressRef</c>, never in <c>address</c>.
        /// </summary>
        public List<string> OptionalChannels { get; } = [];
    }

    /// <summary>
    /// What an embedded host's inbox records from its people's tokens (M54): the roles worth keeping (the only ones recorded, and so the only ones a
    /// request can reach), and how long a sign-in vouches for a role.
    /// </summary>
    public sealed class EmbeddedInboxOptions
    {
        /// <summary>The longest <see cref="RoleTtl"/>.</summary>
        public static readonly TimeSpan MaxRoleTtl = TimeSpan.FromDays(365);

        /// <summary>The roles recorded, each 1–63 lowercase letters, digits or hyphens, starting with a letter; compared as written (ordinally).</summary>
        public List<string> Roles { get; } = [];

        /// <summary>A role not seen on a sign-in within this long stops counting: someone whose role was removed drops out without signing in.</summary>
        public TimeSpan RoleTtl { get; set; } = TimeSpan.FromDays(30);
    }

    public static class NotificationsEmbeddedRegistration
    {
        /// <summary>
        /// The notification pipeline in this host (design §4.2, phase-5-plan I57): intake, the planner with the route and address resolvers,
        /// workflow, correlations and escalation, the delivery planner, the dispatcher with webhook and email, storms and retention, on the
        /// host's PostgreSQL. <see cref="INotificationClient"/> writes in the host's transaction (<see cref="INotificationTransaction"/>, which
        /// the host registers, scoped), and an <see cref="INotificationsAuditSink"/> the host registers hears each change to the setup.
        /// <paramref name="configuration"/> is the pipeline's settings, a section of the host's (<c>Notifications</c>: <c>Stages</c>,
        /// <c>Retention</c>, <c>Delivery</c>, <c>Database:Migrate</c>, …). Nothing of the service is registered: no authentication handler,
        /// tenancy middleware, people, inbox hub, RabbitMQ connection or audit client. Chat providers are added by the host
        /// (<c>AddChatProviders</c>).
        /// </summary>
        public static IServiceCollection AddJuiceNotificationsEmbedded(this IServiceCollection services, IConfiguration configuration,
            Action<NotificationsEmbeddedOptions> embedded)
        {
            var options = new NotificationsEmbeddedOptions();
            embedded(options);
            if (Problem(options) is { } problem)
            {
                throw new InvalidOperationException(problem);
            }
            var database = options.Database ?? PostgresNotificationsDatabase.Instance;
            try
            {
                NotificationsDatabaseChoice.Resolve(configuration, database);
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException($"Embedded notifications: the host chose {database.Name} in code, so {ex.Message}", ex);
            }
            services.AddSingleton(options);
            // Set by the client for its own scope only: a stage's scope connects by the connection string.
            services.AddScoped<HostConnection>();
            services.AddNotificationsPipeline(configuration, (sp, db) =>
            {
                if (sp.GetService<HostConnection>()?.Connection is { } connection)
                {
                    database.Configure(db, connection);
                }
                else
                {
                    database.Configure(db, options.ConnectionString!);
                }
            }, new NotificationsPipelineOptions
            {
                People = false,
                Mode = NotificationsMode.Embedded,
                EmbeddedTenantId = options.TenantId,
                SignedIn = options.Inbox is { } inbox ? new SignedInOptions([.. inbox.Roles], inbox.RoleTtl) : null,
                // Null while the host has every page, as it was before the option.
                AdminPages = Offered(options.AdminPages) is var offered && offered.SequenceEqual(Api.Contracts.AdminPages.Embedded) ? null : offered,
                // After the migrator and the provisioning file, before the stages: a request can't be planned before its type exists.
                BeforeStages = s => s.AddHostedService<EmbeddedApplicationProvisioner>(),
            });
            database.AddServices(services);
            if (options.OptionalChannels.Count > 0)
            {
                services.Configure<Configuration.ProvisioningOptions>(o => o.OptionalChannels.AddRange(options.OptionalChannels));
            }
            services.Replace(ServiceDescriptor.Scoped<Configuration.IProvisioningScope, EmbeddedProvisioningScope>());
            services.TryAddScoped<HostScope>();
            // The pipeline's commands in the host's transaction, for a host that changes its rows and the setup together (phase-5 M46-2).
            services.TryAddScoped<INotificationsHostScope>(sp => sp.GetRequiredService<HostScope>());
            services.TryAddScoped<INotificationClient, EmbeddedNotificationClient>();
            // Changes to the setup, to the host's sink when it has one (I62).
            services.AddScoped(typeof(Juice.MediatR.INotificationHandler<>), typeof(AuditForwarder<>));
            return services;
        }

        /// <summary>The chosen pages once each, in the mode's menu order (the host's order and repeats don't matter).</summary>
        internal static IReadOnlyList<string> Offered(IEnumerable<string> chosen)
        {
            var set = chosen.ToHashSet(StringComparer.Ordinal);
            return [.. Api.Contracts.AdminPages.Embedded.Where(set.Contains)];
        }

        /// <summary>What is wrong with the options, or null.</summary>
        internal static string? Problem(NotificationsEmbeddedOptions o)
        {
            if (o.OptionalChannels.FirstOrDefault(c => c is null || !Configuration.ConfigurationRules.Key().IsMatch(c)) is { } badChannel)
            {
                return $"Embedded notifications: OptionalChannels names '{badChannel}', which isn't a channel key (1–63 lowercase letters, digits or hyphens, starting with a letter).";
            }
            if (o.AdminPages.Count == 0)
            {
                return "Embedded notifications: AdminPages names at least one page (leave the default to offer every embedded page).";
            }
            if (o.AdminPages.FirstOrDefault(p => !Api.Contracts.AdminPages.Embedded.Contains(p)) is { } lacking)
            {
                return $"Embedded notifications: AdminPages names '{lacking}', which an embedded host doesn't have (its pages are {string.Join(", ", Api.Contracts.AdminPages.Embedded)}).";
            }
            if (string.IsNullOrWhiteSpace(o.ConnectionString))
            {
                return "Embedded notifications: ConnectionString is required (the host's PostgreSQL).";
            }
            if (o.TenantId == Guid.Empty)
            {
                return "Embedded notifications: TenantId is required (the host's tenant).";
            }
            if (!Applications.ApplicationRules.Key().IsMatch(o.ApplicationKey))
            {
                return $"Embedded notifications: ApplicationKey '{o.ApplicationKey}' is 2–63 lowercase letters, digits or hyphens, starting with a letter.";
            }
            if (o.ApplicationKey == People.ServiceTypes.ApplicationKey)
            {
                return $"Embedded notifications: the application key '{o.ApplicationKey}' is the service's own.";
            }
            if (string.IsNullOrWhiteSpace(o.ApplicationName) || o.ApplicationName.Trim().Length > 200)
            {
                return "Embedded notifications: ApplicationName is 1–200 characters.";
            }
            if (o.Types.FirstOrDefault(t => t.Key?.StartsWith(o.ApplicationKey + ".", StringComparison.Ordinal) != true) is { } outside)
            {
                return $"Embedded notifications: the type {outside.Key} isn't under the application's key ({o.ApplicationKey}.…).";
            }
            return o.Inbox is { } inbox ? InboxProblem(inbox) : null;
        }

        /// <summary>A role as the inbox records it (\z, not $: a trailing newline isn't a role).</summary>
        private static readonly System.Text.RegularExpressions.Regex RolePattern = new(@"^[a-z][a-z0-9-]{0,62}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>What is wrong with the inbox options, or null. Never echoes a role: it came from configuration.</summary>
        private static string? InboxProblem(EmbeddedInboxOptions inbox)
        {
            if (inbox.Roles.Count == 0)
            {
                return "Embedded notifications: Inbox.Roles names at least one role to record.";
            }
            if (inbox.Roles.Any(r => r is null || !RolePattern.IsMatch(r)))
            {
                return "Embedded notifications: an Inbox role is 1–63 lowercase letters, digits or hyphens, starting with a letter.";
            }
            if (inbox.Roles.Distinct(StringComparer.Ordinal).Count() != inbox.Roles.Count)
            {
                return "Embedded notifications: Inbox.Roles lists a role twice.";
            }
            return inbox.RoleTtl <= TimeSpan.Zero || inbox.RoleTtl > EmbeddedInboxOptions.MaxRoleTtl
                ? "Embedded notifications: Inbox.RoleTtl is longer than zero and at most 365 days."
                : null;
        }
    }

    /// <summary>The host's connection, for the one scope a client call runs in.</summary>
    internal sealed class HostConnection
    {
        public DbConnection? Connection { get; set; }
    }
}
