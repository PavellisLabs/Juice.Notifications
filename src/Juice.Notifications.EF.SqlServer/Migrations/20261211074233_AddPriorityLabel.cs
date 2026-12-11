using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Juice.Notifications.EF.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class AddPriorityLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "priority_label",
                schema: "notifications",
                table: "requests",
                type: "nvarchar(24)",
                maxLength: 24,
                nullable: true,
                collation: "Latin1_General_100_CS_AS_SC");

            migrationBuilder.AddColumn<string>(
                name: "priority_label",
                schema: "notifications",
                table: "inbox_items",
                type: "nvarchar(24)",
                maxLength: 24,
                nullable: true,
                collation: "Latin1_General_100_CS_AS_SC");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "priority_label",
                schema: "notifications",
                table: "requests");

            migrationBuilder.DropColumn(
                name: "priority_label",
                schema: "notifications",
                table: "inbox_items");
        }
    }
}
