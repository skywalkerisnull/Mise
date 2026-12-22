using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261222094046_Notifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "meal_entry_cooks",
            columns: table => new
            {
                entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_meal_entry_cooks", x => new { x.entry_id, x.person_id });
                table.ForeignKey(
                    name: "FK_meal_entry_cooks_meal_entries_entry_id",
                    column: x => x.entry_id,
                    principalTable: "meal_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_meal_entry_cooks_people_person_id",
                    column: x => x.person_id,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "notification_preferences",
            columns: table => new
            {
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                enabled = table.Column<bool>(type: "boolean", nullable: false),
                lead_days = table.Column<short>(type: "smallint", nullable: true),
                lead_time = table.Column<TimeOnly>(type: "time", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_notification_preferences", x => new { x.person_id, x.kind });
                table.CheckConstraint("ck_notification_preferences_lead", "lead_days IS NULL OR lead_days BETWEEN 0 AND 7");
                table.ForeignKey(
                    name: "FK_notification_preferences_people_person_id",
                    column: x => x.person_id,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "notifications_sent",
            columns: table => new
            {
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                subject = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_notifications_sent", x => new { x.person_id, x.kind, x.subject, x.due_at });
                table.ForeignKey(
                    name: "FK_notifications_sent_people_person_id",
                    column: x => x.person_id,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "push_subscriptions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                endpoint = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                p256dh = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                auth = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false, defaultValue: ""),
                enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                failures = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_push_subscriptions", x => x.id);
                table.ForeignKey(
                    name: "FK_push_subscriptions_people_person_id",
                    column: x => x.person_id,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "vapid_keys",
            columns: table => new
            {
                id = table.Column<short>(type: "smallint", nullable: false),
                public_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                private_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vapid_keys", x => x.id);
                table.CheckConstraint("ck_vapid_keys_one", "id = 1");
            });

        migrationBuilder.CreateIndex(
            name: "IX_meal_entry_cooks_person_id",
            table: "meal_entry_cooks",
            column: "person_id");

        migrationBuilder.CreateIndex(
            name: "IX_notifications_sent_sent_at",
            table: "notifications_sent",
            column: "sent_at");

        migrationBuilder.CreateIndex(
            name: "IX_push_subscriptions_endpoint",
            table: "push_subscriptions",
            column: "endpoint",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_push_subscriptions_person_id",
            table: "push_subscriptions",
            column: "person_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "meal_entry_cooks");

        migrationBuilder.DropTable(
            name: "notification_preferences");

        migrationBuilder.DropTable(
            name: "notifications_sent");

        migrationBuilder.DropTable(
            name: "push_subscriptions");

        migrationBuilder.DropTable(
            name: "vapid_keys");
    }
}
