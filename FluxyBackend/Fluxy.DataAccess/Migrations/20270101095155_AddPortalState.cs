using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fluxy.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddPortalState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "stb_device_id",
                table: "subscriptions",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "portal_device_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    mac = table.Column<string>(type: "character varying(17)", maxLength: 17, nullable: false),
                    volume = table.Column<short>(type: "smallint", nullable: true),
                    locale = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: true),
                    parent_password = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    settings_profile = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_portal_device_settings", x => x.id);
                    table.CheckConstraint("ck_portal_device_settings_volume", "volume IS NULL OR volume BETWEEN 0 AND 100");
                });

            migrationBuilder.CreateTable(
                name: "portal_favorites",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    mac = table.Column<string>(type: "character varying(17)", maxLength: 17, nullable: false),
                    content_kind = table.Column<short>(type: "smallint", nullable: false),
                    content_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_portal_favorites", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_portal_device_settings_mac",
                table: "portal_device_settings",
                column: "mac",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_portal_favorites_mac_kind",
                table: "portal_favorites",
                columns: new[] { "mac", "content_kind" });

            migrationBuilder.CreateIndex(
                name: "IX_portal_favorites_mac_kind_content",
                table: "portal_favorites",
                columns: new[] { "mac", "content_kind", "content_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "portal_device_settings");

            migrationBuilder.DropTable(
                name: "portal_favorites");

            migrationBuilder.DropColumn(
                name: "stb_device_id",
                table: "subscriptions");
        }
    }
}
