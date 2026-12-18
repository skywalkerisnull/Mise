using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261218055830_PantryAndRoasting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "checked",
            table: "shopping_checks",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<Guid>(
            name: "roast_profile_id",
            table: "recipes",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "pantry_items",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                location = table.Column<short>(type: "smallint", nullable: false),
                note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                in_season = table.Column<bool>(type: "boolean", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_pantry_items", x => x.id);
                table.CheckConstraint("ck_pantry_items_location", "location BETWEEN 1 AND 3");
            });

        migrationBuilder.CreateTable(
            name: "roast_profiles",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                oven_c = table.Column<int>(type: "integer", nullable: false),
                bench_minutes = table.Column<int>(type: "integer", nullable: false),
                initial_minutes = table.Column<int>(type: "integer", nullable: false),
                initial_note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                rest_minutes = table.Column<int>(type: "integer", nullable: false),
                notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_roast_profiles", x => x.id);
                table.CheckConstraint("ck_roast_profiles_minutes", "bench_minutes BETWEEN 0 AND 120 AND initial_minutes BETWEEN 0 AND 240 AND rest_minutes BETWEEN 0 AND 240");
                table.CheckConstraint("ck_roast_profiles_oven_c", "oven_c BETWEEN 50 AND 300");
            });

        migrationBuilder.CreateTable(
            name: "roast_timings",
            columns: table => new
            {
                profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                doneness = table.Column<short>(type: "smallint", nullable: false),
                minutes_per_kg = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                target_core_c = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_roast_timings", x => new { x.profile_id, x.doneness });
                table.CheckConstraint("ck_roast_timings_doneness", "doneness BETWEEN 1 AND 5");
                table.CheckConstraint("ck_roast_timings_values", "minutes_per_kg > 0 AND minutes_per_kg <= 600 AND target_core_c BETWEEN 30 AND 100");
                table.ForeignKey(
                    name: "FK_roast_timings_roast_profiles_profile_id",
                    column: x => x.profile_id,
                    principalTable: "roast_profiles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_recipes_roast_profile_id",
            table: "recipes",
            column: "roast_profile_id");

        migrationBuilder.CreateIndex(
            name: "IX_pantry_items_key_location",
            table: "pantry_items",
            columns: new[] { "key", "location" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_recipes_roast_profiles_roast_profile_id",
            table: "recipes",
            column: "roast_profile_id",
            principalTable: "roast_profiles",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);

        // Built-in roasting guides (sourced; parents can edit them). Fixed ids so they are inserted exactly once.
        var seededAt = new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("642c8317-82f7-5ffe-b652-e1ba80871871"), "Beef: rolled rib eye / scotch fillet roast", 200, 20, 0, "", 20, "Meat & Livestock Australia chart: 15–20 / 20–25 / 25–30 min per 500 g (rare / medium / well done); times here use the low end, so start probing then. MLA: medium-rare is 60–65°C and medium-well 70°C, with no times given — add them if you like. Take it out 3–6°C short of the target; it keeps cooking while resting. Rest 10–20 min. Bench 20 min: Teys. Rest from MLA's 1.5 kg rib eye recipe. Sources: https://australianbeef.com.au/link/b4eba97f76ab4d3e9b8b20077071b685.aspx https://www.australianbeef.com.au/cooking/cooking-techniques/how-to-tell-when-your-beef-is-done/ https://au.teysgroup.com/food-info/tips-making-delicious-roast-beef/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("642c8317-82f7-5ffe-b652-e1ba80871871"), (short)1, 30m, 60]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("642c8317-82f7-5ffe-b652-e1ba80871871"), (short)3, 40m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("642c8317-82f7-5ffe-b652-e1ba80871871"), (short)5, 50m, 75]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("f1137660-0792-5080-ac1b-92a00ee9ed84"), "Beef: standing rib roast (bone-in)", 200, 20, 0, "", 20, "Meat & Livestock Australia chart: 15–20 / 20–25 / 25–30 min per 500 g (rare / medium / well done); times here use the low end, so start probing then. MLA: medium-rare is 60–65°C and medium-well 70°C, with no times given — add them if you like. Take it out 3–6°C short of the target; it keeps cooking while resting. Rest 10–20 min. Bench 20 min: Teys. MLA has no separate bone-in guide; same row as the other prime roasts. Sources: https://australianbeef.com.au/link/b4eba97f76ab4d3e9b8b20077071b685.aspx https://au.teysgroup.com/food-info/tips-making-delicious-roast-beef/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("f1137660-0792-5080-ac1b-92a00ee9ed84"), (short)1, 30m, 60]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("f1137660-0792-5080-ac1b-92a00ee9ed84"), (short)3, 40m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("f1137660-0792-5080-ac1b-92a00ee9ed84"), (short)5, 50m, 75]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("80a56e0e-7c22-5429-bcf0-743633975500"), "Beef: eye fillet roast", 200, 20, 0, "", 10, "Meat & Livestock Australia chart: 15–20 / 20–25 / 25–30 min per 500 g (rare / medium / well done); times here use the low end, so start probing then. MLA: medium-rare is 60–65°C and medium-well 70°C, with no times given — add them if you like. Take it out 3–6°C short of the target; it keeps cooking while resting. Rest 10–20 min. Bench 20 min: Teys. Sear it all over in a hot pan before it goes in (MLA fillet recipe). Sources: https://australianbeef.com.au/link/b4eba97f76ab4d3e9b8b20077071b685.aspx https://au.teysgroup.com/food-info/tips-making-delicious-roast-beef/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("80a56e0e-7c22-5429-bcf0-743633975500"), (short)1, 30m, 60]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("80a56e0e-7c22-5429-bcf0-743633975500"), (short)3, 40m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("80a56e0e-7c22-5429-bcf0-743633975500"), (short)5, 50m, 75]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("f0a6db8c-95e9-5002-8363-a5fc4c4b6e28"), "Beef: rump or sirloin roast", 200, 20, 0, "", 20, "Meat & Livestock Australia chart: 15–20 / 20–25 / 25–30 min per 500 g (rare / medium / well done); times here use the low end, so start probing then. MLA: medium-rare is 60–65°C and medium-well 70°C, with no times given — add them if you like. Take it out 3–6°C short of the target; it keeps cooking while resting. Rest 10–20 min. Bench 20 min: Teys. Sources: https://australianbeef.com.au/link/b4eba97f76ab4d3e9b8b20077071b685.aspx https://au.teysgroup.com/food-info/tips-making-delicious-roast-beef/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("f0a6db8c-95e9-5002-8363-a5fc4c4b6e28"), (short)1, 30m, 60]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("f0a6db8c-95e9-5002-8363-a5fc4c4b6e28"), (short)3, 40m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("f0a6db8c-95e9-5002-8363-a5fc4c4b6e28"), (short)5, 50m, 75]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("a421e49b-7caa-5cbf-85a3-4f10ef7f1e95"), "Beef: topside, silverside, blade or round roast", 160, 20, 0, "", 20, "MLA chart for the tougher roasting cuts: 160°C, 20–25 / 25–30 / 30–35 min per 500 g; low end used. MLA: medium-rare is 60–65°C and medium-well 70°C, with no times given — add them if you like. Take it out 3–6°C short of the target; it keeps cooking while resting. Rest 10–20 min. Bench 20 min: Teys. Sources: https://australianbeef.com.au/link/b4eba97f76ab4d3e9b8b20077071b685.aspx https://au.teysgroup.com/food-info/tips-making-delicious-roast-beef/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("a421e49b-7caa-5cbf-85a3-4f10ef7f1e95"), (short)1, 40m, 60]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("a421e49b-7caa-5cbf-85a3-4f10ef7f1e95"), (short)3, 50m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("a421e49b-7caa-5cbf-85a3-4f10ef7f1e95"), (short)5, 60m, 75]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("a9b9b35b-3044-5a64-a6f0-a0dcf09bbb15"), "Lamb: leg, boneless or easy-carve", 180, 0, 0, "", 15, "MLA lamb chart (no fan): 19 / 26 / 30 min per 500 g. It keeps cooking while resting, so take it out a little early. No sourced bench time: set your own (under 2 hours). Rest from MLA leg recipes. Source: https://www.australianlamb.com.au/cooking/handy-lamb-hacks/time-your-lamb-to-cooked-perfection/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("a9b9b35b-3044-5a64-a6f0-a0dcf09bbb15"), (short)1, 38m, 58]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("a9b9b35b-3044-5a64-a6f0-a0dcf09bbb15"), (short)3, 52m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("a9b9b35b-3044-5a64-a6f0-a0dcf09bbb15"), (short)5, 60m, 70]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("8c8e9933-ca2c-5341-b299-c32ef3c3d9a4"), "Lamb: leg, bone-in", 180, 0, 0, "", 15, "MLA has no chart row for bone-in leg: these are worked out from its 1.5 kg recipe (60 / 75 / 90 min), with the lamb chart's temperatures. No sourced bench time. Sources: https://www.australianlamb.com.au/recipes/sticky-asian-style-lamb-leg/ https://www.australianlamb.com.au/cooking/handy-lamb-hacks/time-your-lamb-to-cooked-perfection/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("8c8e9933-ca2c-5341-b299-c32ef3c3d9a4"), (short)1, 40m, 58]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("8c8e9933-ca2c-5341-b299-c32ef3c3d9a4"), (short)3, 50m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("8c8e9933-ca2c-5341-b299-c32ef3c3d9a4"), (short)5, 60m, 70]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("dfc44ad4-4743-577a-b451-2f9983c2cba8"), "Lamb: butterflied leg", 180, 0, 0, "", 15, "MLA lamb chart: 12 / 15 / 18 min per 500 g. No sourced bench time. Source: https://www.australianlamb.com.au/cooking/handy-lamb-hacks/time-your-lamb-to-cooked-perfection/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("dfc44ad4-4743-577a-b451-2f9983c2cba8"), (short)1, 24m, 58]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("dfc44ad4-4743-577a-b451-2f9983c2cba8"), (short)3, 30m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("dfc44ad4-4743-577a-b451-2f9983c2cba8"), (short)5, 36m, 70]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("1602965d-ab56-5c72-bca7-dd126eb3c619"), "Lamb: shoulder, boned and rolled", 180, 0, 0, "", 20, "MLA lamb chart: 19 / 26 / 31 min per 500 g. For a slow roast instead, MLA says 160–180°C for about 2 hours. No sourced bench time. Source: https://www.australianlamb.com.au/cooking/handy-lamb-hacks/time-your-lamb-to-cooked-perfection/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("1602965d-ab56-5c72-bca7-dd126eb3c619"), (short)1, 38m, 58]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("1602965d-ab56-5c72-bca7-dd126eb3c619"), (short)3, 52m, 65]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("1602965d-ab56-5c72-bca7-dd126eb3c619"), (short)5, 62m, 70]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("ff9fdfd0-a2cc-5156-a773-efb89813f5e1"), "Pork: leg roast with crackling", 180, 0, 50, "240°C until the rind crackles (up to 50 min; 220°C fan)", 10, "Australian Pork: 240°C until the rind crackles, up to 50 min, then 180°C (160°C fan) for 35 min per kg; rest 10 min. Dry the rind in the fridge overnight. Australian Pork says 65°C; 70°C here follows the Food Safety Information Council (70–75°C for pork roasts). Sources: https://www.pork.com.au/cut/leg-roast/ https://www.foodsafety.asn.au/safe-cooking-temperatures/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("ff9fdfd0-a2cc-5156-a773-efb89813f5e1"), (short)5, 35m, 70]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("9c8507e0-175b-5766-b432-3472a85e940e"), "Pork: rolled loin with crackling", 180, 0, 40, "240°C until the rind crackles (about 40 min; 220°C fan)", 10, "Australian Pork: 240°C for about 40 min until the rind crackles, then 180°C (160°C fan) for 30–35 min per kg; rest 10–15 min. Australian Pork says 65°C; 70°C here follows the Food Safety Information Council. Sources: https://www.pork.com.au/roast-hints/ https://www.foodsafety.asn.au/safe-cooking-temperatures/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("9c8507e0-175b-5766-b432-3472a85e940e"), (short)5, 35m, 70]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("9c550b53-ac4f-5eee-9d76-53f1f24bbd4e"), "Pork: belly", 180, 0, 50, "240°C until the rind crackles (up to 50 min)", 10, "Australian Pork cut guide: up to 50 min at 240°C, then 180°C for 35 min per kg; rest 10 min. Core 70°C per the Food Safety Information Council. Sources: https://www.pork.com.au/cut/rolled-pork-belly/ https://www.foodsafety.asn.au/safe-cooking-temperatures/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("9c550b53-ac4f-5eee-9d76-53f1f24bbd4e"), (short)5, 35m, 70]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("acc71fea-01ee-54ac-8dd9-e71e3b1cdda7"), "Chicken: whole", 190, 0, 0, "", 10, "Ingham's: 190°C conventional (180°C fan), 20–25 min per 500 g (low end used), rest 10 min. Must reach 75°C in the thickest part of the thigh (Food Safety Information Council; Ingham's says 82°C). Sources: https://inghams.com.au/products/inghams-whole-chicken/ https://www.foodsafety.asn.au/safe-cooking-temperatures/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("acc71fea-01ee-54ac-8dd9-e71e3b1cdda7"), (short)5, 40m, 75]);
        migrationBuilder.InsertData("roast_profiles", ["id", "name", "oven_c", "bench_minutes", "initial_minutes", "initial_note", "rest_minutes", "notes", "updated_at"],
            [new Guid("3b70f268-94cf-534a-8cd1-33a9b7faab1f"), "Turkey: whole", 180, 0, 0, "", 10, "Ingham's: 180°C (160°C fan), about 40–45 min per kg; take the foil off for the last 30 min; rest 10 min. Must reach 75°C (Food Safety Information Council; Ingham's says 82°C). Sources: https://inghams.com.au/products/inghams-frozen-whole-turkey-6kg https://www.foodsafety.asn.au/safe-cooking-temperatures/", seededAt]);
        migrationBuilder.InsertData("roast_timings", ["profile_id", "doneness", "minutes_per_kg", "target_core_c"], [new Guid("3b70f268-94cf-534a-8cd1-33a9b7faab1f"), (short)5, 40m, 75]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_recipes_roast_profiles_roast_profile_id",
            table: "recipes");

        migrationBuilder.DropTable(
            name: "pantry_items");

        migrationBuilder.DropTable(
            name: "roast_timings");

        migrationBuilder.DropTable(
            name: "roast_profiles");

        migrationBuilder.DropIndex(
            name: "IX_recipes_roast_profile_id",
            table: "recipes");

        migrationBuilder.DropColumn(
            name: "checked",
            table: "shopping_checks");

        migrationBuilder.DropColumn(
            name: "roast_profile_id",
            table: "recipes");
    }
}
