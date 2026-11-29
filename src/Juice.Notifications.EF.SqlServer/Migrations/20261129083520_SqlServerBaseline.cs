using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juice.Notifications.EF.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class SqlServerBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Not generated: the pipeline is built for row versioning (owner decision 4). The migration doesn't change database options, since the
            // database may be the host's: it says so, in words, before it makes anything.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM sys.databases WHERE database_id = DB_ID() AND is_read_committed_snapshot_on = 0)
                    THROW 50001, 'Juice.Notifications needs READ_COMMITTED_SNAPSHOT on for this database: ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE.', 1;
                """);

            migrationBuilder.EnsureSchema(
                name: "notifications");

            migrationBuilder.CreateTable(
                name: "applications",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    client_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    broker_user = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    enabled = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_applications", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "destination_allowlist",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    destination = table.Column<string>(type: "nvarchar(253)", maxLength: 253, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    ports = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    managed_by = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_destination_allowlist", x => new { x.tenant_id, x.destination });
                });

            migrationBuilder.CreateTable(
                name: "digests",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    by = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    key = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    state = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    opens_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    closes_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    members = table.Column<int>(type: "int", nullable: false),
                    dry_run = table.Column<bool>(type: "bit", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false),
                    claimed_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    lease_until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    next_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    step_failures = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_digests", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "display_groups",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    position = table.Column<int>(type: "int", nullable: false),
                    built_in = table.Column<bool>(type: "bit", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_display_groups", x => new { x.tenant_id, x.id });
                    table.UniqueConstraint("ak_display_groups_key", x => new { x.tenant_id, x.key });
                });

            migrationBuilder.CreateTable(
                name: "escalation_policies",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    steps = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    stop_on_acknowledge = table.Column<bool>(type: "bit", nullable: false),
                    managed_by = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    definition_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_escalation_policies", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "integrations",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    settings = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    secret_ref = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    priority = table.Column<int>(type: "int", nullable: false),
                    enabled = table.Column<bool>(type: "bit", nullable: false),
                    managed_by = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    definition_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_integrations", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "local_groups",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_local_groups", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "outbox_events",
                schema: "notifications",
                columns: table => new
                {
                    event_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    event_type_name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    creation_time = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    payload_bytes = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    headers = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}", collation: "Latin1_General_100_CS_AS_SC"),
                    transaction_id = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    tenant_id = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_CS_AS_SC")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_events", x => x.event_id);
                });

            migrationBuilder.CreateTable(
                name: "producer_events",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    application_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    @event = table.Column<string>(name: "event", type: "nvarchar(40)", maxLength: 40, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    payload = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_producer_events", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "provider_events",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    provider = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    provider_event_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    integration_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    delivery_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provider_events", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "recipient_resolvers",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    handles = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    settings = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    secret_ref = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    enabled = table.Column<bool>(type: "bit", nullable: false),
                    managed_by = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    definition_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recipient_resolvers", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "route_minutes",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    route_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    minute = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    count = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_route_minutes", x => new { x.tenant_id, x.route_key, x.minute });
                });

            migrationBuilder.CreateTable(
                name: "routes",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    match = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    targets = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    digest_seconds = table.Column<int>(type: "int", nullable: false),
                    enabled = table.Column<bool>(type: "bit", nullable: false),
                    managed_by = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    definition_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_routes", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "storms",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    route_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    last_high_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    peak = table.Column<int>(type: "int", nullable: false),
                    digested = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_storms", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "subscribers",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    source = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    external_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    locale = table.Column<string>(type: "nvarchar(35)", maxLength: 35, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    time_zone = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    merged_into = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    version = table.Column<int>(type: "int", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    verification_window_start = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    verifications_in_window = table.Column<int>(type: "int", nullable: false),
                    quiet_hours = table.Column<string>(type: "nvarchar(max)", nullable: true, collation: "Latin1_General_100_CS_AS_SC")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscribers", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_subscribers_subscribers_tenant_id_merged_into",
                        columns: x => new { x.tenant_id, x.merged_into },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tenant_settings",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    storm_threshold = table.Column<int>(type: "int", nullable: true),
                    request_retention_days = table.Column<int>(type: "int", nullable: true),
                    content_retention_days = table.Column<int>(type: "int", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_settings", x => x.tenant_id);
                });

            migrationBuilder.CreateTable(
                name: "topics",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    self_service = table.Column<bool>(type: "bit", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_topics", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "application_tenants",
                schema: "notifications",
                columns: table => new
                {
                    application_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    linked_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_application_tenants", x => new { x.application_id, x.tenant_id });
                    table.ForeignKey(
                        name: "fk_application_tenants_applications_application_id",
                        column: x => x.application_id,
                        principalSchema: "notifications",
                        principalTable: "applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notification_types",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    application_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    version = table.Column<int>(type: "int", nullable: false),
                    name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    category = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    display_group = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    priority = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    mandatory = table.Column<bool>(type: "bit", nullable: false),
                    external_recipients = table.Column<bool>(type: "bit", nullable: false),
                    correlation = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    schema = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    schema_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    workflow = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    redact = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    actions = table.Column<string>(type: "nvarchar(max)", nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    declaration_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notification_types", x => x.id);
                    table.ForeignKey(
                        name: "fk_notification_types_applications_application_id",
                        column: x => x.application_id,
                        principalSchema: "notifications",
                        principalTable: "applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "type_display_groups",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    group_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_type_display_groups", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_type_display_groups_display_groups",
                        columns: x => new { x.tenant_id, x.group_key },
                        principalSchema: "notifications",
                        principalTable: "display_groups",
                        principalColumns: new[] { "tenant_id", "key" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "deliveries",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    digest_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    integration_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    destination_key = table.Column<string>(type: "nvarchar(2100)", maxLength: 2100, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    destination_snapshot = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    template_version = table.Column<int>(type: "int", nullable: false),
                    failure_check_due = table.Column<bool>(type: "bit", nullable: false),
                    locale = table.Column<string>(type: "nvarchar(35)", maxLength: 35, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    renderer_version = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    content = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    priority = table.Column<int>(type: "int", nullable: false),
                    mandatory = table.Column<bool>(type: "bit", nullable: false),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    tenant_held = table.Column<bool>(type: "bit", nullable: false),
                    failure_category = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    last_error = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    attempts = table.Column<int>(type: "int", nullable: false),
                    provider_message_id = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    first_attempt_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    replays = table.Column<int>(type: "int", nullable: false),
                    attempts_at_replay = table.Column<int>(type: "int", nullable: false),
                    replayed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    failovers = table.Column<int>(type: "int", nullable: false),
                    attempts_at_failover = table.Column<int>(type: "int", nullable: false),
                    dry_run = table.Column<bool>(type: "bit", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false),
                    claimed_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    lease_until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    next_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    step_failures = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deliveries", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_deliveries_integrations_tenant_id_integration_id",
                        columns: x => new { x.tenant_id, x.integration_id },
                        principalSchema: "notifications",
                        principalTable: "integrations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "integration_targets",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    integration_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    address = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    address_ref = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    enabled = table.Column<bool>(type: "bit", nullable: false),
                    managed_by = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    definition_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_integration_targets", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_integration_targets_integrations_tenant_id_integration_id",
                        columns: x => new { x.tenant_id, x.integration_id },
                        principalSchema: "notifications",
                        principalTable: "integrations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "outbox_deliveries",
                schema: "notifications",
                columns: table => new
                {
                    delivery_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    event_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    publisher_key = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    destination = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    routing_key = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    creation_time = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    state = table.Column<int>(type: "int", nullable: false),
                    retry_count = table.Column<int>(type: "int", nullable: false),
                    processed_on = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    last_error = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    next_attempt_on = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    processed_by = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, collation: "Latin1_General_100_CS_AS_SC")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_deliveries", x => x.delivery_id);
                    table.ForeignKey(
                        name: "fk_outbox_deliveries_outbox_events_event_id",
                        column: x => x.event_id,
                        principalSchema: "notifications",
                        principalTable: "outbox_events",
                        principalColumn: "event_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "contact_points",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    address = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    address_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    key_id = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    masked = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    verified_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    verified_by = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    health = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    health_reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    health_changed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contact_points", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_contact_points_subscribers",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "device_registrations",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    platform = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    app_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    token = table.Column<string>(type: "nvarchar(max)", maxLength: 6000, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    token_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    key_id = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    locale = table.Column<string>(type: "nvarchar(35)", maxLength: 35, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_device_registrations", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_device_registrations_subscribers_tenant_id_subscriber_id",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "link_codes",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    code_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    contact_point_id = table.Column<byte[]>(type: "binary(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_link_codes", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_link_codes_subscribers_tenant_id_subscriber_id",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "local_group_members",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    group_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_local_group_members", x => new { x.tenant_id, x.group_id, x.subscriber_id });
                    table.ForeignKey(
                        name: "fk_local_group_members_local_groups",
                        columns: x => new { x.tenant_id, x.group_id },
                        principalSchema: "notifications",
                        principalTable: "local_groups",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_local_group_members_subscribers_tenant_id_subscriber_id",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "mutes",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    match = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    starts_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    created_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mutes", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_mutes_subscribers",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "preferences",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    category = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    mode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_preferences", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_preferences_subscribers",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "subscriber_aliases",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    source = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    external_id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    linked_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    linked_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscriber_aliases", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_subscriber_aliases_subscribers",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "subscriber_roles",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    role = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    seen_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscriber_roles", x => new { x.tenant_id, x.subscriber_id, x.role });
                    table.ForeignKey(
                        name: "fk_subscriber_roles_subscribers",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "topic_subscriptions",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    topic_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscribed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_topic_subscriptions", x => new { x.tenant_id, x.topic_id, x.subscriber_id });
                    table.ForeignKey(
                        name: "fk_topic_subscriptions_subscribers_tenant_id_subscriber_id",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_topic_subscriptions_topics",
                        columns: x => new { x.tenant_id, x.topic_id },
                        principalSchema: "notifications",
                        principalTable: "topics",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "correlations",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    application_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    state = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    acknowledged_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    outcome = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    resolved_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    reopened_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    last_request_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    held_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    hold_reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    held_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    row_version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correlations", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_correlations_hold", "(held_at IS NULL AND hold_reason IS NULL) OR (held_at IS NOT NULL AND hold_reason IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_correlations_application_tenants_application_id_tenant_id",
                        columns: x => new { x.application_id, x.tenant_id },
                        principalSchema: "notifications",
                        principalTable: "application_tenants",
                        principalColumns: new[] { "application_id", "tenant_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "templates",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    type_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    locale = table.Column<string>(type: "nvarchar(35)", maxLength: 35, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    version = table.Column<int>(type: "int", nullable: false),
                    engine = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    source = table.Column<string>(type: "nvarchar(max)", nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    body = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_templates", x => x.id);
                    table.ForeignKey(
                        name: "fk_templates_notification_types_type_id",
                        column: x => x.type_id,
                        principalSchema: "notifications",
                        principalTable: "notification_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_attempts",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    delivery_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    number = table.Column<int>(type: "int", nullable: false),
                    integration_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    category = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    status_code = table.Column<int>(type: "int", nullable: true),
                    error = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    provider_message_id = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    duration_ms = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_attempts", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_delivery_attempts_deliveries_tenant_id_delivery_id",
                        columns: x => new { x.tenant_id, x.delivery_id },
                        principalSchema: "notifications",
                        principalTable: "deliveries",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_delivery_attempts_integrations_tenant_id_integration_id",
                        columns: x => new { x.tenant_id, x.integration_id },
                        principalSchema: "notifications",
                        principalTable: "integrations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "route_targets",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    route_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    target_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_route_targets", x => new { x.tenant_id, x.route_id, x.target_id });
                    table.ForeignKey(
                        name: "fk_route_targets_integration_targets",
                        columns: x => new { x.tenant_id, x.target_id },
                        principalSchema: "notifications",
                        principalTable: "integration_targets",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_route_targets_routes",
                        columns: x => new { x.tenant_id, x.route_id },
                        principalSchema: "notifications",
                        principalTable: "routes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "contact_verifications",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    contact_point_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    code_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    sent_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    tries = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contact_verifications", x => new { x.tenant_id, x.contact_point_id });
                    table.ForeignKey(
                        name: "fk_contact_verifications_contact_points",
                        columns: x => new { x.tenant_id, x.contact_point_id },
                        principalSchema: "notifications",
                        principalTable: "contact_points",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "inbox_items",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    delivery_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    group_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    title = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    body = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    url = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    actions = table.Column<string>(type: "nvarchar(max)", nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    actionable = table.Column<bool>(type: "bit", nullable: false),
                    priority = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    correlation_id = table.Column<byte[]>(type: "binary(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inbox_items", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_inbox_items_correlations_tenant_id_correlation_id",
                        columns: x => new { x.tenant_id, x.correlation_id },
                        principalSchema: "notifications",
                        principalTable: "correlations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inbox_items_deliveries_tenant_id_delivery_id",
                        columns: x => new { x.tenant_id, x.delivery_id },
                        principalSchema: "notifications",
                        principalTable: "deliveries",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_inbox_items_subscribers_tenant_id_subscriber_id",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "requests",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    application_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    idempotency_key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    type_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    type_version = table.Column<int>(type: "int", nullable: false),
                    schema_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    correlation_key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    correlation_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    priority = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    labels = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    data = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    recipients = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    actor = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    links = table.Column<string>(type: "nvarchar(max)", nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    expires_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    accepted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    dry_run = table.Column<bool>(type: "bit", nullable: false),
                    redacted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    trace_parent = table.Column<string>(type: "nvarchar(55)", maxLength: 55, nullable: true, collation: "Latin1_General_100_CS_AS_SC")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_requests", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_requests_application_tenants_application_id_tenant_id",
                        columns: x => new { x.application_id, x.tenant_id },
                        principalSchema: "notifications",
                        principalTable: "application_tenants",
                        principalColumns: new[] { "application_id", "tenant_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_requests_correlations_tenant_id_correlation_id",
                        columns: x => new { x.tenant_id, x.correlation_id },
                        principalSchema: "notifications",
                        principalTable: "correlations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_requests_notification_types_type_id",
                        column: x => x.type_id,
                        principalSchema: "notifications",
                        principalTable: "notification_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "interactions",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    inbox_item_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    delivery_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    correlation_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    action_id = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_interactions", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_interactions_inbox_items_tenant_id_inbox_item_id",
                        columns: x => new { x.tenant_id, x.inbox_item_id },
                        principalSchema: "notifications",
                        principalTable: "inbox_items",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    request_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    state = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    workflow_step = table.Column<int>(type: "int", nullable: false),
                    error = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    resolver_wait_since = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    step_entered_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    escalation_step = table.Column<int>(type: "int", nullable: false),
                    escalation_specs = table.Column<string>(type: "nvarchar(max)", nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false),
                    claimed_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    lease_until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    next_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    step_failures = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notifications", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_notifications_requests_tenant_id_request_id",
                        columns: x => new { x.tenant_id, x.request_id },
                        principalSchema: "notifications",
                        principalTable: "requests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "escalations",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    notification_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    correlation_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    policy_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    next_step = table.Column<int>(type: "int", nullable: false),
                    state = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    stop_reason = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    held_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false),
                    claimed_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    lease_until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    next_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    step_failures = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_escalations", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_escalations_correlations_tenant_id_correlation_id",
                        columns: x => new { x.tenant_id, x.correlation_id },
                        principalSchema: "notifications",
                        principalTable: "correlations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_escalations_notifications_tenant_id_notification_id",
                        columns: x => new { x.tenant_id, x.notification_id },
                        principalSchema: "notifications",
                        principalTable: "notifications",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notification_recipients",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    notification_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    subscriber_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    via = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    route_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    route_key = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    address = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    resolver = table.Column<string>(type: "nvarchar(63)", maxLength: 63, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    named_as = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    escalation_step = table.Column<int>(type: "int", nullable: false),
                    dry_run = table.Column<bool>(type: "bit", nullable: true),
                    digest_id = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    outcome = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    bypassed = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    failure_raised_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    failure_check_due = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    version = table.Column<int>(type: "int", nullable: false),
                    claimed_by = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_CS_AS_SC"),
                    lease_until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    next_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    step_failures = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notification_recipients", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_notification_recipients_notifications_tenant_id_notification_id",
                        columns: x => new { x.tenant_id, x.notification_id },
                        principalSchema: "notifications",
                        principalTable: "notifications",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_notification_recipients_subscribers_tenant_id_subscriber_id",
                        columns: x => new { x.tenant_id, x.subscriber_id },
                        principalSchema: "notifications",
                        principalTable: "subscribers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "throttle_entries",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    notification_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    step = table.Column<int>(type: "int", nullable: false),
                    type_key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    key = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    window_start = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_throttle_entries", x => new { x.tenant_id, x.notification_id, x.step });
                    table.ForeignKey(
                        name: "fk_throttle_entries_notifications_tenant_id_notification_id",
                        columns: x => new { x.tenant_id, x.notification_id },
                        principalSchema: "notifications",
                        principalTable: "notifications",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "delivery_items",
                schema: "notifications",
                columns: table => new
                {
                    tenant_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    delivery_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    recipient_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    request_id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    destination_key = table.Column<string>(type: "nvarchar(2100)", maxLength: 2100, nullable: false, collation: "Latin1_General_100_CS_AS_SC"),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_CS_AS_SC")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_items", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_delivery_items_deliveries_tenant_id_delivery_id",
                        columns: x => new { x.tenant_id, x.delivery_id },
                        principalSchema: "notifications",
                        principalTable: "deliveries",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_delivery_items_notification_recipients_tenant_id_recipient_id",
                        columns: x => new { x.tenant_id, x.recipient_id },
                        principalSchema: "notifications",
                        principalTable: "notification_recipients",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_delivery_items_requests_tenant_id_request_id",
                        columns: x => new { x.tenant_id, x.request_id },
                        principalSchema: "notifications",
                        principalTable: "requests",
                        principalColumns: new[] { "tenant_id", "id" });
                });

            migrationBuilder.CreateIndex(
                name: "ix_application_tenants_tenant_id",
                schema: "notifications",
                table: "application_tenants",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_applications_broker_user",
                schema: "notifications",
                table: "applications",
                column: "broker_user",
                unique: true,
                filter: "[broker_user] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_applications_client_id",
                schema: "notifications",
                table: "applications",
                column: "client_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_applications_key",
                schema: "notifications",
                table: "applications",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contact_points_address",
                schema: "notifications",
                table: "contact_points",
                columns: new[] { "tenant_id", "subscriber_id", "channel", "address_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contact_points_tenant_id_address_hash",
                schema: "notifications",
                table: "contact_points",
                columns: new[] { "tenant_id", "address_hash" });

            migrationBuilder.CreateIndex(
                name: "ix_contact_verifications_expires_at",
                schema: "notifications",
                table: "contact_verifications",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_correlations_application_id_tenant_id",
                schema: "notifications",
                table: "correlations",
                columns: new[] { "application_id", "tenant_id" });

            migrationBuilder.CreateIndex(
                name: "ix_correlations_key",
                schema: "notifications",
                table: "correlations",
                columns: new[] { "tenant_id", "application_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_claim",
                schema: "notifications",
                table: "deliveries",
                columns: new[] { "priority", "next_at" },
                descending: new[] { true, false },
                filter: "next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_digest",
                schema: "notifications",
                table: "deliveries",
                columns: new[] { "tenant_id", "digest_id" },
                filter: "digest_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_due",
                schema: "notifications",
                table: "deliveries",
                column: "next_at",
                filter: "next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_failing",
                schema: "notifications",
                table: "deliveries",
                column: "step_failures",
                filter: "step_failures > 0 AND next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_failure_check",
                schema: "notifications",
                table: "deliveries",
                column: "id",
                filter: "failure_check_due = 1");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_in_flight",
                schema: "notifications",
                table: "deliveries",
                column: "created_at",
                filter: "status IN ('Pending', 'Sending', 'Retrying') AND tenant_held = 0");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_provider_message",
                schema: "notifications",
                table: "deliveries",
                columns: new[] { "tenant_id", "provider_message_id" },
                filter: "provider_message_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_tenant_held",
                schema: "notifications",
                table: "deliveries",
                columns: new[] { "next_at", "created_at" },
                filter: "tenant_held = 1 AND status IN ('Pending', 'Sending', 'Retrying')");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_tenant_id_integration_id",
                schema: "notifications",
                table: "deliveries",
                columns: new[] { "tenant_id", "integration_id" });

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_tenant_id_status_created_at",
                schema: "notifications",
                table: "deliveries",
                columns: new[] { "tenant_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempts_at",
                schema: "notifications",
                table: "delivery_attempts",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempts_number",
                schema: "notifications",
                table: "delivery_attempts",
                columns: new[] { "tenant_id", "delivery_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempts_tenant_id_integration_id",
                schema: "notifications",
                table: "delivery_attempts",
                columns: new[] { "tenant_id", "integration_id" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_items_tenant_id_delivery_id",
                schema: "notifications",
                table: "delivery_items",
                columns: new[] { "tenant_id", "delivery_id" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_items_tenant_id_recipient_id_destination_key_channel",
                schema: "notifications",
                table: "delivery_items",
                columns: new[] { "tenant_id", "recipient_id", "destination_key", "channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_delivery_items_tenant_id_request_id",
                schema: "notifications",
                table: "delivery_items",
                columns: new[] { "tenant_id", "request_id" });

            migrationBuilder.CreateIndex(
                name: "ix_device_registrations_last_seen_at",
                schema: "notifications",
                table: "device_registrations",
                column: "last_seen_at");

            migrationBuilder.CreateIndex(
                name: "ix_device_registrations_tenant_id_subscriber_id",
                schema: "notifications",
                table: "device_registrations",
                columns: new[] { "tenant_id", "subscriber_id" });

            migrationBuilder.CreateIndex(
                name: "ix_device_registrations_token",
                schema: "notifications",
                table: "device_registrations",
                columns: new[] { "tenant_id", "platform", "app_id", "token_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_digests_due",
                schema: "notifications",
                table: "digests",
                column: "next_at",
                filter: "next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_digests_failing",
                schema: "notifications",
                table: "digests",
                column: "step_failures",
                filter: "step_failures > 0 AND next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_digests_open",
                schema: "notifications",
                table: "digests",
                columns: new[] { "tenant_id", "type_key", "by", "key", "dry_run" },
                unique: true,
                filter: "state = 'Open'");

            migrationBuilder.CreateIndex(
                name: "ix_escalation_policies_key",
                schema: "notifications",
                table: "escalation_policies",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_escalations_correlation",
                schema: "notifications",
                table: "escalations",
                columns: new[] { "tenant_id", "correlation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_escalations_due",
                schema: "notifications",
                table: "escalations",
                column: "next_at",
                filter: "next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_escalations_failing",
                schema: "notifications",
                table: "escalations",
                column: "step_failures",
                filter: "step_failures > 0 AND next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_escalations_notification",
                schema: "notifications",
                table: "escalations",
                columns: new[] { "tenant_id", "notification_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inbox_items_correlation",
                schema: "notifications",
                table: "inbox_items",
                columns: new[] { "tenant_id", "correlation_id" },
                filter: "correlation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_inbox_items_delivery",
                schema: "notifications",
                table: "inbox_items",
                columns: new[] { "tenant_id", "delivery_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inbox_items_group",
                schema: "notifications",
                table: "inbox_items",
                columns: new[] { "tenant_id", "group_key" },
                filter: "archived_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_inbox_items_open",
                schema: "notifications",
                table: "inbox_items",
                columns: new[] { "tenant_id", "subscriber_id", "group_key", "id" },
                filter: "archived_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_inbox_items_person",
                schema: "notifications",
                table: "inbox_items",
                columns: new[] { "tenant_id", "subscriber_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_inbox_items_type",
                schema: "notifications",
                table: "inbox_items",
                columns: new[] { "tenant_id", "type_key" },
                filter: "archived_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_integration_targets_tenant_id_integration_id",
                schema: "notifications",
                table: "integration_targets",
                columns: new[] { "tenant_id", "integration_id" });

            migrationBuilder.CreateIndex(
                name: "ix_integration_targets_tenant_id_key",
                schema: "notifications",
                table: "integration_targets",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_integrations_tenant_id_key",
                schema: "notifications",
                table: "integrations",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_interactions_correlation",
                schema: "notifications",
                table: "interactions",
                columns: new[] { "tenant_id", "correlation_id" },
                filter: "correlation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_interactions_once",
                schema: "notifications",
                table: "interactions",
                columns: new[] { "tenant_id", "inbox_item_id", "kind", "action_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_link_codes_expires_at",
                schema: "notifications",
                table: "link_codes",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_link_codes_once",
                schema: "notifications",
                table: "link_codes",
                columns: new[] { "tenant_id", "code_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_link_codes_tenant_id_subscriber_id_created_at",
                schema: "notifications",
                table: "link_codes",
                columns: new[] { "tenant_id", "subscriber_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_local_group_members_tenant_id_subscriber_id",
                schema: "notifications",
                table: "local_group_members",
                columns: new[] { "tenant_id", "subscriber_id" });

            migrationBuilder.CreateIndex(
                name: "ix_local_groups_key",
                schema: "notifications",
                table: "local_groups",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mutes_tenant_id_subscriber_id",
                schema: "notifications",
                table: "mutes",
                columns: new[] { "tenant_id", "subscriber_id" },
                filter: "cancelled_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_recipients_digest",
                schema: "notifications",
                table: "notification_recipients",
                columns: new[] { "tenant_id", "digest_id" },
                filter: "digest_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_recipients_due",
                schema: "notifications",
                table: "notification_recipients",
                column: "next_at",
                filter: "next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_recipients_failing",
                schema: "notifications",
                table: "notification_recipients",
                column: "step_failures",
                filter: "step_failures > 0 AND next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_recipients_failure_check",
                schema: "notifications",
                table: "notification_recipients",
                column: "id",
                filter: "failure_check_due = 1 AND next_at IS NULL AND outcome <> 'Pending' AND outcome <> 'Deferred'");

            migrationBuilder.CreateIndex(
                name: "ix_notification_recipients_named",
                schema: "notifications",
                table: "notification_recipients",
                columns: new[] { "tenant_id", "notification_id", "escalation_step", "named_as" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notification_recipients_tenant_id_subscriber_id",
                schema: "notifications",
                table: "notification_recipients",
                columns: new[] { "tenant_id", "subscriber_id" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_types_application_id_key_version",
                schema: "notifications",
                table: "notification_types",
                columns: new[] { "application_id", "key", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notification_types_key_version",
                schema: "notifications",
                table: "notification_types",
                columns: new[] { "key", "version" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_due",
                schema: "notifications",
                table: "notifications",
                column: "next_at",
                filter: "next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_failing",
                schema: "notifications",
                table: "notifications",
                column: "step_failures",
                filter: "step_failures > 0 AND next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_tenant_id_request_id",
                schema: "notifications",
                table: "notifications",
                columns: new[] { "tenant_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_unfinished",
                schema: "notifications",
                table: "notifications",
                column: "tenant_id",
                filter: "state IN ('Planning', 'Running')");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_deliveries_event_id",
                schema: "notifications",
                table: "outbox_deliveries",
                column: "event_id");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_deliveries_publisher_key",
                schema: "notifications",
                table: "outbox_deliveries",
                column: "publisher_key");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxDeliveries_Pending",
                schema: "notifications",
                table: "outbox_deliveries",
                column: "creation_time",
                filter: "state = 0")
                .Annotation("SqlServer:Include", new[] { "event_id", "publisher_key" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxDeliveries_Recovery",
                schema: "notifications",
                table: "outbox_deliveries",
                column: "processed_on",
                filter: "state = 1")
                .Annotation("SqlServer:Include", new[] { "event_id", "publisher_key" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxDeliveries_Retry",
                schema: "notifications",
                table: "outbox_deliveries",
                column: "next_attempt_on",
                filter: "state = 3 AND next_attempt_on IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "event_id", "publisher_key" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_events_transaction_id",
                schema: "notifications",
                table: "outbox_events",
                column: "transaction_id");

            migrationBuilder.CreateIndex(
                name: "ix_preferences_key",
                schema: "notifications",
                table: "preferences",
                columns: new[] { "tenant_id", "subscriber_id", "category", "channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_producer_events_order",
                schema: "notifications",
                table: "producer_events",
                columns: new[] { "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_provider_events_delivery",
                schema: "notifications",
                table: "provider_events",
                columns: new[] { "tenant_id", "delivery_id" },
                filter: "delivery_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_provider_events_once",
                schema: "notifications",
                table: "provider_events",
                columns: new[] { "tenant_id", "provider", "provider_event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_recipient_resolvers_tenant_id_key",
                schema: "notifications",
                table: "recipient_resolvers",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_requests_application_id_tenant_id",
                schema: "notifications",
                table: "requests",
                columns: new[] { "application_id", "tenant_id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_accepted_at",
                schema: "notifications",
                table: "requests",
                columns: new[] { "tenant_id", "accepted_at" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_application_id_correlation_key",
                schema: "notifications",
                table: "requests",
                columns: new[] { "tenant_id", "application_id", "correlation_key" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_application_id_idempotency_key",
                schema: "notifications",
                table: "requests",
                columns: new[] { "tenant_id", "application_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_requests_tenant_id_correlation_id",
                schema: "notifications",
                table: "requests",
                columns: new[] { "tenant_id", "correlation_id" },
                filter: "correlation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_requests_type_id",
                schema: "notifications",
                table: "requests",
                column: "type_id");

            migrationBuilder.CreateIndex(
                name: "ix_requests_unredacted",
                schema: "notifications",
                table: "requests",
                columns: new[] { "type_id", "accepted_at" },
                filter: "redacted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_route_minutes_minute",
                schema: "notifications",
                table: "route_minutes",
                column: "minute");

            migrationBuilder.CreateIndex(
                name: "ix_route_targets_tenant_id_target_id",
                schema: "notifications",
                table: "route_targets",
                columns: new[] { "tenant_id", "target_id" });

            migrationBuilder.CreateIndex(
                name: "ix_routes_tenant_id_key",
                schema: "notifications",
                table: "routes",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_storms_open",
                schema: "notifications",
                table: "storms",
                columns: new[] { "tenant_id", "route_key" },
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_storms_tenant_id_started_at",
                schema: "notifications",
                table: "storms",
                columns: new[] { "tenant_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_subscriber_aliases_identity",
                schema: "notifications",
                table: "subscriber_aliases",
                columns: new[] { "tenant_id", "source", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscriber_aliases_tenant_id_subscriber_id",
                schema: "notifications",
                table: "subscriber_aliases",
                columns: new[] { "tenant_id", "subscriber_id" });

            migrationBuilder.CreateIndex(
                name: "ix_subscriber_roles_tenant_id_role_seen_at",
                schema: "notifications",
                table: "subscriber_roles",
                columns: new[] { "tenant_id", "role", "seen_at" });

            migrationBuilder.CreateIndex(
                name: "ix_subscribers_identity",
                schema: "notifications",
                table: "subscribers",
                columns: new[] { "tenant_id", "source", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscribers_tenant_id_merged_into",
                schema: "notifications",
                table: "subscribers",
                columns: new[] { "tenant_id", "merged_into" });

            migrationBuilder.CreateIndex(
                name: "ix_templates_type_id_channel_locale_tenant_id_version",
                schema: "notifications",
                table: "templates",
                columns: new[] { "type_id", "channel", "locale", "tenant_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_throttle_entries_window",
                schema: "notifications",
                table: "throttle_entries",
                columns: new[] { "tenant_id", "type_key", "key", "window_start" });

            migrationBuilder.CreateIndex(
                name: "ix_topic_subscriptions_tenant_id_subscriber_id",
                schema: "notifications",
                table: "topic_subscriptions",
                columns: new[] { "tenant_id", "subscriber_id" });

            migrationBuilder.CreateIndex(
                name: "ix_topics_key",
                schema: "notifications",
                table: "topics",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_type_display_groups_key",
                schema: "notifications",
                table: "type_display_groups",
                columns: new[] { "tenant_id", "type_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_type_display_groups_tenant_id_group_key",
                schema: "notifications",
                table: "type_display_groups",
                columns: new[] { "tenant_id", "group_key" });

            // Not generated: the database's side of the inbox (InboxSql.GroupFunction on PostgreSQL), after the tables it reads. A scalar function
            // takes its result's collation from the database: its callers compare it with a column through COLLATE (SqlServerSql).
            migrationBuilder.Sql("""
                CREATE FUNCTION notifications.inbox_group(@p_tenant binary(16), @p_type nvarchar(200)) RETURNS nvarchar(63)
                AS
                BEGIN
                    RETURN COALESCE(
                        (SELECT t.group_key FROM notifications.type_display_groups t WHERE t.tenant_id = @p_tenant AND t.type_key = @p_type),
                        (SELECT g.[key] FROM notifications.display_groups g WHERE g.tenant_id = @p_tenant AND g.[key] = (
                            SELECT TOP (1) n.display_group FROM notifications.notification_types n WHERE n.[key] = @p_type ORDER BY n.version DESC)),
                        N'general');
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS notifications.inbox_group;");

            migrationBuilder.DropTable(
                name: "contact_verifications",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "delivery_attempts",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "delivery_items",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "destination_allowlist",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "device_registrations",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "digests",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "escalation_policies",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "escalations",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "interactions",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "link_codes",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "local_group_members",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "mutes",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "outbox_deliveries",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "preferences",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "producer_events",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "provider_events",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "recipient_resolvers",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "route_minutes",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "route_targets",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "storms",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "subscriber_aliases",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "subscriber_roles",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "templates",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "tenant_settings",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "throttle_entries",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "topic_subscriptions",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "type_display_groups",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "contact_points",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "notification_recipients",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "inbox_items",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "local_groups",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "outbox_events",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "integration_targets",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "routes",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "topics",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "display_groups",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "notifications",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "deliveries",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "subscribers",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "requests",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "integrations",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "correlations",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "notification_types",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "application_tenants",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "applications",
                schema: "notifications");
        }
    }
}
