using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fluxy.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddPublicApiAccessControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "pinned_country_code",
                table: "subscriptions",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pinned_isp",
                table: "subscriptions",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expires_at",
                table: "blacklist_entries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_auto",
                table: "blacklist_entries",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // The backfill default is not a column default: the application writes is_auto
            // explicitly on every insert, so drop it to keep the no-database-default rule.
            migrationBuilder.Sql(
                "ALTER TABLE blacklist_entries ALTER COLUMN is_auto DROP DEFAULT;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "pinned_country_code",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "pinned_isp",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "expires_at",
                table: "blacklist_entries");

            migrationBuilder.DropColumn(
                name: "is_auto",
                table: "blacklist_entries");
        }
    }
}
