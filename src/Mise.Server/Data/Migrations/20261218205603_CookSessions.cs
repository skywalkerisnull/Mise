using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261218205603_CookSessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "cook_sessions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                recipe_id = table.Column<Guid>(type: "uuid", nullable: false),
                meal_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                servings = table.Column<int>(type: "integer", nullable: false),
                extra_to_freeze = table.Column<int>(type: "integer", nullable: false),
                weight_grams = table.Column<int>(type: "integer", nullable: false),
                doneness = table.Column<short>(type: "smallint", nullable: false),
                serve_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                start_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                state = table.Column<short>(type: "smallint", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                started_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                marked_cooked = table.Column<bool>(type: "boolean", nullable: false),
                frozen_batch_id = table.Column<Guid>(type: "uuid", nullable: true),
                note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false, defaultValue: "")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cook_sessions", x => x.id);
                table.CheckConstraint("ck_cook_sessions_inputs", "servings BETWEEN 1 AND 100 AND extra_to_freeze BETWEEN 0 AND 100 AND state IN (1, 2) AND NOT (serve_time IS NOT NULL AND start_time IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_cook_sessions_freezer_batches_frozen_batch_id",
                    column: x => x.frozen_batch_id,
                    principalTable: "freezer_batches",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_cook_sessions_meal_entries_meal_entry_id",
                    column: x => x.meal_entry_id,
                    principalTable: "meal_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_cook_sessions_people_started_by",
                    column: x => x.started_by,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_cook_sessions_recipes_recipe_id",
                    column: x => x.recipe_id,
                    principalTable: "recipes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "cook_session_cooks",
            columns: table => new
            {
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                joined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cook_session_cooks", x => new { x.session_id, x.person_id });
                table.ForeignKey(
                    name: "FK_cook_session_cooks_cook_sessions_session_id",
                    column: x => x.session_id,
                    principalTable: "cook_sessions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_cook_session_cooks_people_person_id",
                    column: x => x.person_id,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "cook_session_steps",
            columns: table => new
            {
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                number = table.Column<short>(type: "smallint", nullable: false),
                claimed_by = table.Column<Guid>(type: "uuid", nullable: true),
                done_by = table.Column<Guid>(type: "uuid", nullable: true),
                done_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cook_session_steps", x => new { x.session_id, x.number });
                table.ForeignKey(
                    name: "FK_cook_session_steps_cook_sessions_session_id",
                    column: x => x.session_id,
                    principalTable: "cook_sessions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_cook_session_steps_people_claimed_by",
                    column: x => x.claimed_by,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_cook_session_steps_people_done_by",
                    column: x => x.done_by,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "cook_session_ticks",
            columns: table => new
            {
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                ingredient_index = table.Column<short>(type: "smallint", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: true),
                ticked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cook_session_ticks", x => new { x.session_id, x.ingredient_index });
                table.ForeignKey(
                    name: "FK_cook_session_ticks_cook_sessions_session_id",
                    column: x => x.session_id,
                    principalTable: "cook_sessions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_cook_session_ticks_people_person_id",
                    column: x => x.person_id,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "cook_session_timers",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                step_number = table.Column<short>(type: "smallint", nullable: true),
                label = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                duration_seconds = table.Column<int>(type: "integer", nullable: false),
                state = table.Column<short>(type: "smallint", nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                remaining_seconds = table.Column<int>(type: "integer", nullable: false),
                started_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cook_session_timers", x => x.id);
                table.CheckConstraint("ck_cook_session_timers_state", "duration_seconds BETWEEN 60 AND 86400 AND state IN (1, 2, 4) AND (state <> 1 OR ends_at IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_cook_session_timers_cook_sessions_session_id",
                    column: x => x.session_id,
                    principalTable: "cook_sessions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_cook_session_timers_people_started_by",
                    column: x => x.started_by,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_cook_session_cooks_person_id",
            table: "cook_session_cooks",
            column: "person_id");

        migrationBuilder.CreateIndex(
            name: "IX_cook_session_steps_claimed_by",
            table: "cook_session_steps",
            column: "claimed_by");

        migrationBuilder.CreateIndex(
            name: "IX_cook_session_steps_done_by",
            table: "cook_session_steps",
            column: "done_by");

        migrationBuilder.CreateIndex(
            name: "IX_cook_session_ticks_person_id",
            table: "cook_session_ticks",
            column: "person_id");

        migrationBuilder.CreateIndex(
            name: "IX_cook_session_timers_session_id_step_number",
            table: "cook_session_timers",
            columns: new[] { "session_id", "step_number" },
            unique: true,
            filter: "step_number IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_cook_session_timers_started_by",
            table: "cook_session_timers",
            column: "started_by");

        migrationBuilder.CreateIndex(
            name: "IX_cook_sessions_frozen_batch_id",
            table: "cook_sessions",
            column: "frozen_batch_id");

        migrationBuilder.CreateIndex(
            name: "IX_cook_sessions_recipe_id",
            table: "cook_sessions",
            column: "recipe_id");

        migrationBuilder.CreateIndex(
            name: "IX_cook_sessions_started_by",
            table: "cook_sessions",
            column: "started_by");

        migrationBuilder.CreateIndex(
            name: "IX_cook_sessions_state_created_at",
            table: "cook_sessions",
            columns: new[] { "state", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ux_cook_sessions_active_entry",
            table: "cook_sessions",
            column: "meal_entry_id",
            unique: true,
            filter: "state = 1 AND meal_entry_id IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "cook_session_cooks");

        migrationBuilder.DropTable(
            name: "cook_session_steps");

        migrationBuilder.DropTable(
            name: "cook_session_ticks");

        migrationBuilder.DropTable(
            name: "cook_session_timers");

        migrationBuilder.DropTable(
            name: "cook_sessions");
    }
}
