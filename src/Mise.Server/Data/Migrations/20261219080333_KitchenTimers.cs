using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261219080333_KitchenTimers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "kitchen_timers",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                label = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                cook_session_id = table.Column<Guid>(type: "uuid", nullable: true),
                duration_seconds = table.Column<int>(type: "integer", nullable: false),
                state = table.Column<short>(type: "smallint", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                paused_remaining_seconds = table.Column<int>(type: "integer", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_kitchen_timers", x => x.id);
                table.CheckConstraint("ck_kitchen_timers_state", "duration_seconds BETWEEN 1 AND 86400 AND state IN (1, 2, 4) AND (state <> 1 OR ends_at IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_kitchen_timers_cook_sessions_cook_session_id",
                    column: x => x.cook_session_id,
                    principalTable: "cook_sessions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_kitchen_timers_people_created_by",
                    column: x => x.created_by,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_kitchen_timers_cook_session_id",
            table: "kitchen_timers",
            column: "cook_session_id");

        migrationBuilder.CreateIndex(
            name: "IX_kitchen_timers_created_by",
            table: "kitchen_timers",
            column: "created_by");

        migrationBuilder.CreateIndex(
            name: "IX_kitchen_timers_state",
            table: "kitchen_timers",
            column: "state");

        migrationBuilder.CreateIndex(
            name: "IX_kitchen_timers_updated_at",
            table: "kitchen_timers",
            column: "updated_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "kitchen_timers");
    }
}
