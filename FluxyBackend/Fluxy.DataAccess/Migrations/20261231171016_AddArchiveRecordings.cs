using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fluxy.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddArchiveRecordings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "archive_recorder_pid",
                table: "video_streams",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "archive_recordings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    stream_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<short>(type: "smallint", nullable: false),
                    programme_epg_data_id = table.Column<Guid>(type: "uuid", nullable: true),
                    programme_title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    programme_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    programme_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    epg_source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    epg_channel_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_archive_recordings", x => x.id);
                    table.ForeignKey(
                        name: "FK_archive_recordings_video_streams_stream_id",
                        column: x => x.stream_id,
                        principalTable: "video_streams",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_archive_recordings_stream_id_ended_at",
                table: "archive_recordings",
                columns: new[] { "stream_id", "ended_at" });

            migrationBuilder.CreateIndex(
                name: "IX_archive_recordings_stream_id_started_at",
                table: "archive_recordings",
                columns: new[] { "stream_id", "started_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "archive_recordings");

            migrationBuilder.DropColumn(
                name: "archive_recorder_pid",
                table: "video_streams");
        }
    }
}
