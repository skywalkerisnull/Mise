using Microsoft.EntityFrameworkCore;

namespace Mise.Server.Data;

public sealed class MiseDbContext(DbContextOptions<MiseDbContext> options) : DbContext(options)
{
    public DbSet<RecipeEntity> Recipes => Set<RecipeEntity>();
    public DbSet<MealEntryEntity> MealEntries => Set<MealEntryEntity>();
    public DbSet<MealVoteEntity> MealVotes => Set<MealVoteEntity>();
    public DbSet<ShoppingCheckEntity> ShoppingChecks => Set<ShoppingCheckEntity>();
    public DbSet<ShoppedWeekEntity> ShoppedWeeks => Set<ShoppedWeekEntity>();
    public DbSet<ProductNotSameEntity> ProductsNotSame => Set<ProductNotSameEntity>();
    public DbSet<ShopProductEntity> ShopProducts => Set<ShopProductEntity>();
    public DbSet<ProductSearchEntity> ProductSearches => Set<ProductSearchEntity>();
    public DbSet<ColesSendEntity> ColesSends => Set<ColesSendEntity>();
    public DbSet<FreezerBatchEntity> FreezerBatches => Set<FreezerBatchEntity>();
    public DbSet<TakeawayPlaceEntity> TakeawayPlaces => Set<TakeawayPlaceEntity>();
    public DbSet<SavedMealEntity> SavedMeals => Set<SavedMealEntity>();
    public DbSet<SavedMealDishEntity> SavedMealDishes => Set<SavedMealDishEntity>();
    public DbSet<PantryItemEntity> PantryItems => Set<PantryItemEntity>();
    public DbSet<ProductLinkEntity> ProductLinks => Set<ProductLinkEntity>();
    public DbSet<RoastProfileEntity> RoastProfiles => Set<RoastProfileEntity>();
    public DbSet<PersonEntity> People => Set<PersonEntity>();
    public DbSet<AbsenceEntity> Absences => Set<AbsenceEntity>();
    public DbSet<MealEntryEaterEntity> MealEntryEaters => Set<MealEntryEaterEntity>();
    public DbSet<CookSessionEntity> CookSessions => Set<CookSessionEntity>();
    public DbSet<CookSessionCookEntity> CookSessionCooks => Set<CookSessionCookEntity>();
    public DbSet<CookSessionStepEntity> CookSessionSteps => Set<CookSessionStepEntity>();
    public DbSet<CookSessionTickEntity> CookSessionTicks => Set<CookSessionTickEntity>();
    public DbSet<CookSessionTimerEntity> CookSessionTimers => Set<CookSessionTimerEntity>();
    public DbSet<KitchenTimerEntity> KitchenTimers => Set<KitchenTimerEntity>();
    public DbSet<SentChangeEntity> SentChanges => Set<SentChangeEntity>();
    public DbSet<MealEntryCookEntity> MealEntryCooks => Set<MealEntryCookEntity>();
    public DbSet<PushSubscriptionEntity> PushSubscriptions => Set<PushSubscriptionEntity>();
    public DbSet<NotificationPreferenceEntity> NotificationPreferences => Set<NotificationPreferenceEntity>();
    public DbSet<NotificationSentEntity> NotificationsSent => Set<NotificationSentEntity>();
    public DbSet<VapidKeyEntity> VapidKeys => Set<VapidKeyEntity>();

    /// <summary>PostgreSQL's array_to_string, so tag search can run in the database.</summary>
    public static string ArrayToString(string[] array, string separator) => throw new NotSupportedException("Database-only function.");

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDbFunction(typeof(MiseDbContext).GetMethod(nameof(ArrayToString))!).HasName("array_to_string").IsBuiltIn();

        model.Entity<RecipeEntity>(e =>
        {
            e.ToTable("recipes");
            e.HasKey(r => r.Id);
            e.Property(r => r.Id).HasColumnName("id");
            e.Property(r => r.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
            e.Property(r => r.Description).HasColumnName("description").HasMaxLength(4000).IsRequired();
            e.Property(r => r.Servings).HasColumnName("servings");
            e.Property(r => r.PrepMinutes).HasColumnName("prep_minutes");
            e.Property(r => r.CookMinutes).HasColumnName("cook_minutes");
            e.Property(r => r.SourceUrl).HasColumnName("source_url").HasMaxLength(2000).IsRequired();
            e.Property(r => r.Tags).HasColumnName("tags").HasColumnType("text[]").IsRequired();
            e.Property(r => r.RoastProfileId).HasColumnName("roast_profile_id");
            e.Property(r => r.Batchable).HasColumnName("batchable").HasDefaultValue(false);
            e.Property(r => r.Course).HasColumnName("course").HasDefaultValue((short)0);
            // Deleting a roasting profile just removes the recipe's timer.
            e.HasOne<RoastProfileEntity>().WithMany().HasForeignKey(r => r.RoastProfileId).OnDelete(DeleteBehavior.SetNull);
            e.Property(r => r.CreatedAt).HasColumnName("created_at");
            e.Property(r => r.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(r => r.UpdatedAt);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_recipes_servings_positive", "servings >= 1");
                t.HasCheckConstraint("ck_recipes_course", "course BETWEEN 0 AND 5");
            });

            e.HasMany(r => r.Ingredients).WithOne().HasForeignKey(i => i.RecipeId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(r => r.Steps).WithOne().HasForeignKey(s => s.RecipeId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<RecipeIngredientEntity>(e =>
        {
            e.ToTable("recipe_ingredients");
            e.HasKey(i => new { i.RecipeId, i.Position });
            e.Property(i => i.RecipeId).HasColumnName("recipe_id");
            e.Property(i => i.Position).HasColumnName("position");
            e.Property(i => i.Quantity).HasColumnName("quantity").HasPrecision(12, 4);
            e.Property(i => i.Unit).HasColumnName("unit").HasMaxLength(32).IsRequired();
            e.Property(i => i.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            e.Property(i => i.Note).HasColumnName("note").HasMaxLength(500).IsRequired();
            e.Property(i => i.OriginalText).HasColumnName("original_text").HasMaxLength(500).IsRequired();
            e.Property(i => i.PickGroup).HasColumnName("pick_group").HasMaxLength(50).IsRequired().HasDefaultValue("");
            e.Property(i => i.PickedByDefault).HasColumnName("picked_by_default").HasDefaultValue(false);
            e.Property(i => i.PickOne).HasColumnName("pick_one").HasDefaultValue(false);
        });

        model.Entity<RecipeStepEntity>(e =>
        {
            e.ToTable("recipe_steps");
            e.HasKey(s => new { s.RecipeId, s.Position });
            e.Property(s => s.RecipeId).HasColumnName("recipe_id");
            e.Property(s => s.Position).HasColumnName("position");
            e.Property(s => s.Text).HasColumnName("text").HasMaxLength(4000).IsRequired();
            e.Property(s => s.TimingKind).HasColumnName("timing_kind").HasDefaultValue((short)1);
            e.Property(s => s.TimingMinutes).HasColumnName("timing_minutes").HasDefaultValue(0);
            e.Property(s => s.MinutesPerKg).HasColumnName("minutes_per_kg").HasPrecision(6, 2).HasDefaultValue(0m);
            e.Property(s => s.PlusMinutes).HasColumnName("plus_minutes").HasDefaultValue(0);
            e.Property(s => s.RoastStage).HasColumnName("roast_stage").HasDefaultValue((short)0);
            e.ToTable(t => t.HasCheckConstraint("ck_recipe_steps_timing",
                "timing_kind BETWEEN 1 AND 4"
                + " AND (timing_kind <> 2 OR timing_minutes BETWEEN 1 AND 1440)"
                + " AND (timing_kind <> 3 OR (minutes_per_kg > 0 AND minutes_per_kg <= 600 AND plus_minutes BETWEEN 0 AND 1440))"
                + " AND (timing_kind <> 4 OR roast_stage BETWEEN 1 AND 3)"));
            e.Property(s => s.Appliance).HasColumnName("appliance").HasDefaultValue((short)0);
            e.Property(s => s.Celsius).HasColumnName("celsius").HasDefaultValue(0);
            e.ToTable(t => t.HasCheckConstraint("ck_recipe_steps_heat",
                "appliance BETWEEN 0 AND 2 AND (celsius = 0 OR (appliance > 0 AND celsius BETWEEN 30 AND 300))"));
        });

        model.Entity<MealEntryEntity>(e =>
        {
            e.ToTable("meal_entries");
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).HasColumnName("id");
            e.Property(m => m.Date).HasColumnName("date");
            e.Property(m => m.Slot).HasColumnName("slot");
            e.Property(m => m.RecipeId).HasColumnName("recipe_id");
            e.Property(m => m.ServingsOverride).HasColumnName("servings_override");
            e.Property(m => m.Picks).HasColumnName("picks").HasColumnType("text[]");
            e.Property(m => m.ServeTime).HasColumnName("serve_time").HasColumnType("time");
            e.Property(m => m.WeightGrams).HasColumnName("weight_grams");
            e.Property(m => m.Doneness).HasColumnName("doneness");
            e.ToTable(t => t.HasCheckConstraint("ck_meal_entries_roast",
                "(weight_grams IS NULL OR weight_grams BETWEEN 100 AND 15000) AND (doneness IS NULL OR doneness BETWEEN 0 AND 5)"));
            e.Property(m => m.PortionsTaken).HasColumnName("portions_taken").HasDefaultValue(0);
            e.Property(m => m.FreezerBatchId).HasColumnName("freezer_batch_id");
            e.Property(m => m.Title).HasColumnName("title").HasMaxLength(200).IsRequired().HasDefaultValue("");
            e.Property(m => m.ExtraToFreeze).HasColumnName("extra_to_freeze").HasDefaultValue(0);
            e.Property(m => m.Cooked).HasColumnName("cooked").HasDefaultValue(false);
            e.Property(m => m.FreezerCook).HasColumnName("freezer_cook").HasDefaultValue(false);
            e.Property(m => m.Status).HasColumnName("status");
            e.Property(m => m.Kind).HasColumnName("kind");
            e.Property(m => m.WithEntryId).HasColumnName("with_entry_id");
            e.Property(m => m.Course).HasColumnName("course").HasDefaultValue((short)0);
            e.Property(m => m.LeftoversOfEntryId).HasColumnName("leftovers_of_entry_id");
            e.Property(m => m.TakeawayPlaceId).HasColumnName("takeaway_place_id");
            e.Property(m => m.Note).HasColumnName("note").HasMaxLength(200).IsRequired().HasDefaultValue("");
            e.Property(m => m.ShoppingWeek).HasColumnName("shopping_week");
            e.Property(m => m.MovedFrom).HasColumnName("moved_from");
            e.Property(m => m.Reason).HasColumnName("reason").HasMaxLength(200).IsRequired().HasDefaultValue("");
            e.Property(m => m.CreatedBy).HasColumnName("created_by").HasMaxLength(200).IsRequired();
            e.Property(m => m.CreatedAt).HasColumnName("created_at");
            e.Property(m => m.PlacedAt).HasColumnName("placed_at");
            e.HasIndex(m => new { m.Date, m.Slot });
            e.HasIndex(m => m.ShoppingWeek);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_meal_entries_servings_override", "servings_override BETWEEN 1 AND 100");
                t.HasCheckConstraint("ck_meal_entries_portions_taken", "portions_taken BETWEEN 0 AND 100");
                t.HasCheckConstraint("ck_meal_entries_slot", "slot BETWEEN 1 AND 5");
                t.HasCheckConstraint("ck_meal_entries_status", "status BETWEEN 1 AND 3");
                t.HasCheckConstraint("ck_meal_entries_extra_to_freeze", "extra_to_freeze BETWEEN 0 AND 100");
                t.HasCheckConstraint("ck_meal_entries_kind", "kind BETWEEN 1 AND 5");
                t.HasCheckConstraint("ck_meal_entries_course", "course BETWEEN 0 AND 5");
                t.HasCheckConstraint("ck_meal_entries_with", "with_entry_id IS NULL OR with_entry_id <> id");
                // Only the link matching the kind may be set. It may also be null: a deleted recipe,
                // batch or place leaves the meal on the plan by its title snapshot.
                t.HasCheckConstraint("ck_meal_entries_kind_link",
                    "(kind = 1 AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL)"
                    + " OR (kind = 2 AND recipe_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL)"
                    + " OR (kind = 3 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND takeaway_place_id IS NULL)"
                    + " OR (kind = 4 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL)"
                    + " OR (kind = 5 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL)");
                t.HasCheckConstraint("ck_meal_entries_extra_kind", "kind = 1 OR extra_to_freeze = 0");
            });
            // Deleting a recipe takes it off the plan.
            e.HasOne(m => m.Recipe).WithMany().HasForeignKey(m => m.RecipeId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(m => m.Votes).WithOne().HasForeignKey(v => v.EntryId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(m => m.Eaters).WithOne().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(m => m.Cooks).WithOne().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
            // Removing a freezer batch leaves meals already planned from it on the plan, by title.
            e.HasOne(m => m.FreezerBatch).WithMany().HasForeignKey(m => m.FreezerBatchId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(m => m.LeftoversOf).WithMany().HasForeignKey(m => m.LeftoversOfEntryId).OnDelete(DeleteBehavior.SetNull);
            // Deleting the main dish's recipe leaves the rest of the meal on the plan (removing the meal takes them too).
            e.HasOne(m => m.With).WithMany().HasForeignKey(m => m.WithEntryId).OnDelete(DeleteBehavior.SetNull);
            // Removing a takeaway place leaves its nights on the plan, by name.
            e.HasOne(m => m.TakeawayPlace).WithMany().HasForeignKey(m => m.TakeawayPlaceId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<TakeawayPlaceEntity>(e =>
        {
            e.ToTable("takeaway_places");
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).HasColumnName("id");
            e.Property(p => p.Name).HasColumnName("name").HasMaxLength(80);
            e.Property(p => p.NameKey).HasColumnName("name_key").HasMaxLength(80);
            e.Property(p => p.MenuUrl).HasColumnName("menu_url").HasMaxLength(500).IsRequired();
            e.Property(p => p.Note).HasColumnName("note").HasMaxLength(200).IsRequired();
            e.Property(p => p.CreatedAt).HasColumnName("created_at");
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(p => p.NameKey).IsUnique();
        });

        model.Entity<SavedMealEntity>(e =>
        {
            e.ToTable("saved_meals");
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(m => m.Name).HasColumnName("name").HasMaxLength(80);
            e.Property(m => m.NameKey).HasColumnName("name_key").HasMaxLength(80);
            e.Property(m => m.CreatedAt).HasColumnName("created_at");
            e.Property(m => m.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(m => m.NameKey).IsUnique();
            e.HasMany(m => m.Dishes).WithOne().HasForeignKey(d => d.SavedMealId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<SavedMealDishEntity>(e =>
        {
            e.ToTable("saved_meal_dishes", t => t.HasCheckConstraint("ck_saved_meal_dishes_course", "course BETWEEN 0 AND 5"));
            e.HasKey(d => d.Id);
            e.Property(d => d.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(d => d.SavedMealId).HasColumnName("saved_meal_id");
            e.Property(d => d.Position).HasColumnName("position");
            e.Property(d => d.RecipeId).HasColumnName("recipe_id");
            e.Property(d => d.Title).HasColumnName("title").HasMaxLength(200);
            e.Property(d => d.Course).HasColumnName("course");
            // A deleted recipe leaves the dish by its title.
            e.HasOne(d => d.Recipe).WithMany().HasForeignKey(d => d.RecipeId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<MealVoteEntity>(e =>
        {
            e.ToTable("meal_votes");
            e.HasKey(v => new { v.EntryId, v.VoterSubject });
            e.Property(v => v.EntryId).HasColumnName("entry_id");
            e.Property(v => v.VoterSubject).HasColumnName("voter_subject").HasMaxLength(200);
            e.Property(v => v.VoterName).HasColumnName("voter_name").HasMaxLength(200).IsRequired();
            e.Property(v => v.PersonId).HasColumnName("person_id");
            e.Property(v => v.CreatedAt).HasColumnName("created_at");
            e.HasOne(v => v.Person).WithMany().HasForeignKey(v => v.PersonId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<FreezerBatchEntity>(e =>
        {
            e.ToTable("freezer_batches", t =>
            {
                t.HasCheckConstraint("ck_freezer_batches_portions", "portions BETWEEN 0 AND 100");
                t.HasCheckConstraint("ck_freezer_batches_portions_per_container", "portions_per_container BETWEEN 0 AND 100");
            });
            e.HasKey(b => b.Id);
            e.Property(b => b.Id).HasColumnName("id");
            e.Property(b => b.Name).HasColumnName("name").HasMaxLength(200);
            e.Property(b => b.RecipeId).HasColumnName("recipe_id");
            e.Property(b => b.Portions).HasColumnName("portions");
            e.Property(b => b.PortionsPerContainer).HasColumnName("portions_per_container");
            e.Property(b => b.Part).HasColumnName("part").HasMaxLength(100).IsRequired();
            e.Property(b => b.FinishRecipeId).HasColumnName("finish_recipe_id");
            e.Property(b => b.FrozenOn).HasColumnName("frozen_on");
            e.Property(b => b.Note).HasColumnName("note").HasMaxLength(500).IsRequired();
            e.Property(b => b.CreatedAt).HasColumnName("created_at");
            e.Property(b => b.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(b => b.FrozenOn);
            // Deleting the recipe keeps the food in the freezer.
            e.HasOne<RecipeEntity>().WithMany().HasForeignKey(b => b.RecipeId).OnDelete(DeleteBehavior.SetNull);
            // Deleting the finishing recipe leaves the batch needing nothing more.
            e.HasOne(b => b.FinishRecipe).WithMany().HasForeignKey(b => b.FinishRecipeId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<RoastProfileEntity>(e =>
        {
            e.ToTable("roast_profiles", t =>
            {
                t.HasCheckConstraint("ck_roast_profiles_oven_c", "oven_c BETWEEN 50 AND 300");
                t.HasCheckConstraint("ck_roast_profiles_minutes", "bench_minutes BETWEEN 0 AND 120 AND initial_minutes BETWEEN 0 AND 240 AND rest_minutes BETWEEN 0 AND 240");
            });
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).HasColumnName("id");
            e.Property(p => p.Name).HasColumnName("name").HasMaxLength(200);
            e.Property(p => p.OvenC).HasColumnName("oven_c");
            e.Property(p => p.BenchMinutes).HasColumnName("bench_minutes");
            e.Property(p => p.InitialMinutes).HasColumnName("initial_minutes");
            e.Property(p => p.InitialNote).HasColumnName("initial_note").HasMaxLength(200).IsRequired();
            e.Property(p => p.RestMinutes).HasColumnName("rest_minutes");
            e.Property(p => p.Notes).HasColumnName("notes").HasMaxLength(4000).IsRequired();
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at");
            e.HasMany(p => p.Timings).WithOne().HasForeignKey(t => t.ProfileId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<RoastTimingEntity>(e =>
        {
            e.ToTable("roast_timings", t =>
            {
                t.HasCheckConstraint("ck_roast_timings_doneness", "doneness BETWEEN 1 AND 5");
                t.HasCheckConstraint("ck_roast_timings_values", "minutes_per_kg > 0 AND minutes_per_kg <= 600 AND target_core_c BETWEEN 30 AND 100");
            });
            e.HasKey(t => new { t.ProfileId, t.Doneness });
            e.Property(t => t.ProfileId).HasColumnName("profile_id");
            e.Property(t => t.Doneness).HasColumnName("doneness");
            e.Property(t => t.MinutesPerKg).HasColumnName("minutes_per_kg").HasPrecision(6, 2);
            e.Property(t => t.TargetCoreC).HasColumnName("target_core_c");
        });

        model.Entity<PantryItemEntity>(e =>
        {
            e.ToTable("pantry_items", t => t.HasCheckConstraint("ck_pantry_items_location", "location BETWEEN 1 AND 4"));
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).HasColumnName("id");
            e.Property(p => p.Name).HasColumnName("name").HasMaxLength(200);
            e.Property(p => p.Key).HasColumnName("key").HasMaxLength(200);
            e.Property(p => p.Location).HasColumnName("location");
            e.Property(p => p.Note).HasColumnName("note").HasMaxLength(500).IsRequired();
            e.Property(p => p.InSeason).HasColumnName("in_season");
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(p => new { p.Key, p.Location }).IsUnique();
        });

        model.Entity<ProductLinkEntity>(e =>
        {
            e.ToTable("product_links", t => t.HasCheckConstraint("ck_product_links_store", "store BETWEEN 1 AND 5"));
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).HasColumnName("id");
            e.Property(p => p.RecipeId).HasColumnName("recipe_id");
            e.Property(p => p.Ingredient).HasColumnName("ingredient").HasMaxLength(200);
            e.Property(p => p.IngredientKey).HasColumnName("ingredient_key").HasMaxLength(200);
            e.Property(p => p.Store).HasColumnName("store");
            e.Property(p => p.Url).HasColumnName("url").HasMaxLength(2000).IsRequired();
            e.Property(p => p.Stockcode).HasColumnName("stockcode").HasMaxLength(20).IsRequired();
            e.Property(p => p.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            e.Property(p => p.PackQuantity).HasColumnName("pack_quantity").HasPrecision(12, 3);
            e.Property(p => p.PackUnit).HasColumnName("pack_unit").HasMaxLength(8).IsRequired();
            e.Property(p => p.Usual).HasColumnName("usual");
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at");
            e.HasOne(p => p.Recipe).WithMany().HasForeignKey(p => p.RecipeId).OnDelete(DeleteBehavior.Cascade);
            // One per store (other shops, 5, are told apart by address). The household's default has no recipe, so nulls count as equal.
            e.HasIndex(p => new { p.RecipeId, p.IngredientKey, p.Store }).IsUnique().AreNullsDistinct(false).HasFilter("store < 5");
        });

        model.Entity<ProductNotSameEntity>(e =>
        {
            e.ToTable("products_not_same");
            e.HasKey(n => new { n.Ingredient, n.Other });
            e.Property(n => n.Ingredient).HasColumnName("ingredient").HasMaxLength(200);
            e.Property(n => n.Other).HasColumnName("other").HasMaxLength(200);
        });

        model.Entity<ShoppingCheckEntity>(e =>
        {
            e.ToTable("shopping_checks");
            e.HasKey(c => new { c.WeekStart, c.ItemKey });
            e.Property(c => c.WeekStart).HasColumnName("week_start");
            e.Property(c => c.ItemKey).HasColumnName("item_key").HasMaxLength(200);
            e.Property(c => c.Checked).HasColumnName("checked").HasDefaultValue(true);
            e.Property(c => c.CheckedAt).HasColumnName("checked_at");
        });

        model.Entity<PersonEntity>(e =>
        {
            e.ToTable("people", t =>
            {
                t.HasCheckConstraint("ck_people_role", "role BETWEEN 1 AND 2");
                t.HasCheckConstraint("ck_people_portion", "portion IN (0.5, 0.75, 1, 1.5)");
                t.HasCheckConstraint("ck_people_avatar_colour", "avatar_colour BETWEEN 1 AND 5");
                t.HasCheckConstraint("ck_people_birth_year", "birth_year IS NULL OR birth_year BETWEEN 1900 AND 2200");
            });
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).HasColumnName("id");
            e.Property(p => p.Name).HasColumnName("name").HasMaxLength(40);
            e.Property(p => p.NameKey).HasColumnName("name_key").HasMaxLength(40);
            e.Property(p => p.Role).HasColumnName("role");
            e.Property(p => p.Portion).HasColumnName("portion").HasColumnType("numeric(3,2)");
            e.Property(p => p.Allergies).HasColumnName("allergies").HasColumnType("text[]").IsRequired();
            e.Property(p => p.Dislikes).HasColumnName("dislikes").HasColumnType("text[]").IsRequired();
            e.Property(p => p.AvatarColour).HasColumnName("avatar_colour");
            e.Property(p => p.BirthYear).HasColumnName("birth_year");
            e.Property(p => p.Subject).HasColumnName("subject").HasMaxLength(200);
            e.Property(p => p.SubjectName).HasColumnName("subject_name").HasMaxLength(200).IsRequired();
            e.Property(p => p.ClaimableByName).HasColumnName("claimable_by_name");
            e.Property(p => p.CreatedAt).HasColumnName("created_at");
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(p => p.NameKey).IsUnique();
            e.HasIndex(p => p.Subject).IsUnique().HasFilter("subject IS NOT NULL");
        });

        model.Entity<AbsenceEntity>(e =>
        {
            e.ToTable("absences", t => t.HasCheckConstraint("ck_absences_slot", "slot BETWEEN 1 AND 5"));
            e.HasKey(a => new { a.PersonId, a.Date, a.Slot });
            e.Property(a => a.PersonId).HasColumnName("person_id");
            e.Property(a => a.Date).HasColumnName("date");
            e.Property(a => a.Slot).HasColumnName("slot");
            e.Property(a => a.Note).HasColumnName("note").HasMaxLength(80).IsRequired();
            e.Property(a => a.CreatedBy).HasColumnName("created_by").HasMaxLength(200).IsRequired();
            e.Property(a => a.CreatedAt).HasColumnName("created_at");
            e.HasOne(a => a.Person).WithMany().HasForeignKey(a => a.PersonId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => new { a.Date, a.Slot });
        });

        model.Entity<MealEntryEaterEntity>(e =>
        {
            e.ToTable("meal_entry_eaters");
            e.HasKey(x => new { x.EntryId, x.PersonId });
            e.Property(x => x.EntryId).HasColumnName("entry_id");
            e.Property(x => x.PersonId).HasColumnName("person_id");
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.PersonId);
        });

        model.Entity<ShoppedWeekEntity>(e =>
        {
            e.ToTable("shopped_weeks", t => t.HasCheckConstraint("ck_shopped_weeks_via", "via BETWEEN 1 AND 2"));
            e.HasKey(w => w.WeekStart);
            e.Property(w => w.WeekStart).HasColumnName("week_start");
            e.Property(w => w.Via).HasColumnName("via");
            e.Property(w => w.ShoppedBy).HasColumnName("shopped_by").HasMaxLength(200).IsRequired();
            e.Property(w => w.ShoppedAt).HasColumnName("shopped_at");
        });

        model.Entity<ShopProductEntity>(e =>
        {
            e.ToTable("shop_products", t => t.HasCheckConstraint("ck_shop_products_store", "store BETWEEN 1 AND 5"));
            e.HasKey(p => new { p.Store, p.Stockcode });
            e.Property(p => p.Store).HasColumnName("store");
            e.Property(p => p.Stockcode).HasColumnName("stockcode").HasMaxLength(20);
            // Someone else's words: no lengths to trip over.
            e.Property(p => p.Brand).HasColumnName("brand").IsRequired();
            e.Property(p => p.Title).HasColumnName("title").IsRequired();
            e.Property(p => p.Grocery).HasColumnName("grocery").IsRequired();
            e.Property(p => p.Size).HasColumnName("size");
            e.Property(p => p.Unit).HasColumnName("unit").IsRequired();
            e.Property(p => p.PriceCents).HasColumnName("price_cents");
            e.Property(p => p.Barcode).HasColumnName("barcode").IsRequired();
            e.Property(p => p.SubstituteGroup).HasColumnName("substitute_group").IsRequired();
            e.Property(p => p.Alcohol).HasColumnName("alcohol");
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at");
        });

        model.Entity<ProductSearchEntity>(e =>
        {
            e.ToTable("product_searches");
            e.HasKey(s => s.Words);
            e.Property(s => s.Words).HasColumnName("words").HasMaxLength(200);
            e.Property(s => s.SearchedAt).HasColumnName("searched_at");
            e.HasMany(s => s.Results).WithOne().HasForeignKey(r => r.Words).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<ProductSearchResultEntity>(e =>
        {
            e.ToTable("product_search_results");
            e.HasKey(r => new { r.Words, r.Position });
            e.Property(r => r.Words).HasColumnName("words").HasMaxLength(200);
            e.Property(r => r.Position).HasColumnName("position");
            e.Property(r => r.Store).HasColumnName("store");
            e.Property(r => r.Stockcode).HasColumnName("stockcode").HasMaxLength(20);
            e.HasOne(r => r.Product).WithMany().HasForeignKey(r => new { r.Store, r.Stockcode }).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<ColesSendEntity>(e =>
        {
            e.ToTable("coles_sends", t => t.HasCheckConstraint("ck_coles_sends_quantity", "quantity > 0"));
            e.HasKey(s => new { s.WeekStart, s.Stockcode });
            e.Property(s => s.WeekStart).HasColumnName("week_start");
            e.Property(s => s.Stockcode).HasColumnName("stockcode").HasMaxLength(20);
            e.Property(s => s.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            e.Property(s => s.Quantity).HasColumnName("quantity");
            e.Property(s => s.SentBy).HasColumnName("sent_by").HasMaxLength(200).IsRequired();
            e.Property(s => s.SentAt).HasColumnName("sent_at");
        });

        model.Entity<CookSessionEntity>(e =>
        {
            e.ToTable("cook_sessions", t => t.HasCheckConstraint("ck_cook_sessions_inputs",
                "servings BETWEEN 1 AND 100 AND extra_to_freeze BETWEEN 0 AND 100 AND state IN (1, 2)"
                + " AND NOT (serve_time IS NOT NULL AND start_time IS NOT NULL)"));
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).HasColumnName("id");
            e.Property(s => s.Picks).HasColumnName("picks").HasColumnType("text[]");
            e.Property(s => s.RecipeId).HasColumnName("recipe_id");
            e.Property(s => s.MealEntryId).HasColumnName("meal_entry_id");
            e.Property(s => s.Servings).HasColumnName("servings");
            e.Property(s => s.ExtraToFreeze).HasColumnName("extra_to_freeze");
            e.Property(s => s.WeightGrams).HasColumnName("weight_grams");
            e.Property(s => s.Doneness).HasColumnName("doneness");
            e.Property(s => s.ServeTime).HasColumnName("serve_time");
            e.Property(s => s.StartTime).HasColumnName("start_time");
            e.Property(s => s.State).HasColumnName("state");
            e.Property(s => s.Version).HasColumnName("version").HasDefaultValue(1L);
            e.Property(s => s.StartedBy).HasColumnName("started_by");
            e.Property(s => s.CreatedAt).HasColumnName("created_at");
            e.Property(s => s.FinishedAt).HasColumnName("finished_at");
            e.Property(s => s.MarkedCooked).HasColumnName("marked_cooked");
            e.Property(s => s.FrozenBatchId).HasColumnName("frozen_batch_id");
            e.Property(s => s.Note).HasColumnName("note").HasMaxLength(500).IsRequired().HasDefaultValue("");
            // One active session per planned meal; sessions from a recipe alone have no such limit.
            e.HasIndex(s => s.MealEntryId).IsUnique().HasFilter("state = 1 AND meal_entry_id IS NOT NULL")
                .HasDatabaseName("ux_cook_sessions_active_entry");
            e.HasIndex(s => new { s.State, s.CreatedAt });
            // Deleting the recipe deletes its sessions; deleting the meal only unlinks it.
            e.HasOne<RecipeEntity>().WithMany().HasForeignKey(s => s.RecipeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<MealEntryEntity>().WithMany().HasForeignKey(s => s.MealEntryId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(s => s.StartedBy).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<FreezerBatchEntity>().WithMany().HasForeignKey(s => s.FrozenBatchId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(s => s.Dishes).WithOne().HasForeignKey(d => d.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.Cooks).WithOne().HasForeignKey(c => c.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.Steps).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.Ticks).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.Timers).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<CookSessionDishEntity>(e =>
        {
            e.ToTable("cook_session_dishes");
            e.HasKey(d => new { d.SessionId, d.Position });
            e.Property(d => d.SessionId).HasColumnName("session_id");
            e.Property(d => d.Position).HasColumnName("position");
            e.Property(d => d.RecipeId).HasColumnName("recipe_id");
            e.Property(d => d.Servings).HasColumnName("servings");
            e.Property(d => d.Picks).HasColumnName("picks").HasColumnType("text[]");
            e.Property(d => d.WeightGrams).HasColumnName("weight_grams").HasDefaultValue(0);
            e.Property(d => d.Doneness).HasColumnName("doneness").HasDefaultValue((short)0);
            e.HasOne<RecipeEntity>().WithMany().HasForeignKey(d => d.RecipeId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<CookSessionCookEntity>(e =>
        {
            e.ToTable("cook_session_cooks");
            e.HasKey(c => new { c.SessionId, c.PersonId });
            e.Property(c => c.SessionId).HasColumnName("session_id");
            e.Property(c => c.PersonId).HasColumnName("person_id");
            e.Property(c => c.JoinedAt).HasColumnName("joined_at");
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(c => c.PersonId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<CookSessionStepEntity>(e =>
        {
            e.ToTable("cook_session_steps");
            e.HasKey(s => new { s.SessionId, s.Number });
            e.Property(s => s.SessionId).HasColumnName("session_id");
            e.Property(s => s.Number).HasColumnName("number");
            e.Property(s => s.ClaimedBy).HasColumnName("claimed_by");
            e.Property(s => s.DoneBy).HasColumnName("done_by");
            e.Property(s => s.DoneAt).HasColumnName("done_at");
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(s => s.ClaimedBy).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(s => s.DoneBy).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<CookSessionTickEntity>(e =>
        {
            e.ToTable("cook_session_ticks");
            e.HasKey(t => new { t.SessionId, t.IngredientIndex });
            e.Property(t => t.SessionId).HasColumnName("session_id");
            e.Property(t => t.IngredientIndex).HasColumnName("ingredient_index");
            e.Property(t => t.PersonId).HasColumnName("person_id");
            e.Property(t => t.TickedAt).HasColumnName("ticked_at");
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(t => t.PersonId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<CookSessionTimerEntity>(e =>
        {
            e.ToTable("cook_session_timers", t => t.HasCheckConstraint("ck_cook_session_timers_state",
                "duration_seconds BETWEEN 60 AND 86400 AND state IN (1, 2, 4) AND (state <> 1 OR ends_at IS NOT NULL)"));
            e.HasKey(t => t.Id);
            e.Property(t => t.Id).HasColumnName("id");
            e.Property(t => t.SessionId).HasColumnName("session_id");
            e.Property(t => t.StepNumber).HasColumnName("step_number");
            e.Property(t => t.Label).HasColumnName("label").HasMaxLength(40).IsRequired();
            e.Property(t => t.DurationSeconds).HasColumnName("duration_seconds");
            e.Property(t => t.State).HasColumnName("state");
            e.Property(t => t.EndsAt).HasColumnName("ends_at");
            e.Property(t => t.RemainingSeconds).HasColumnName("remaining_seconds");
            e.Property(t => t.StartedBy).HasColumnName("started_by");
            e.Property(t => t.CreatedAt).HasColumnName("created_at");
            // A step has at most one timer.
            e.HasIndex(t => new { t.SessionId, t.StepNumber }).IsUnique().HasFilter("step_number IS NOT NULL");
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(t => t.StartedBy).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<MealEntryCookEntity>(e =>
        {
            e.ToTable("meal_entry_cooks");
            e.HasKey(x => new { x.EntryId, x.PersonId });
            e.Property(x => x.EntryId).HasColumnName("entry_id");
            e.Property(x => x.PersonId).HasColumnName("person_id");
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.PersonId);
        });

        model.Entity<PushSubscriptionEntity>(e =>
        {
            e.ToTable("push_subscriptions");
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).HasColumnName("id");
            e.Property(s => s.PersonId).HasColumnName("person_id");
            e.Property(s => s.Endpoint).HasColumnName("endpoint").HasMaxLength(2000).IsRequired();
            e.Property(s => s.P256dh).HasColumnName("p256dh").HasMaxLength(200).IsRequired();
            e.Property(s => s.Auth).HasColumnName("auth").HasMaxLength(100).IsRequired();
            e.Property(s => s.Label).HasColumnName("label").HasMaxLength(60).IsRequired().HasDefaultValue("");
            e.Property(s => s.Enabled).HasColumnName("enabled").HasDefaultValue(true);
            e.Property(s => s.CreatedAt).HasColumnName("created_at");
            e.Property(s => s.LastSentAt).HasColumnName("last_sent_at");
            e.Property(s => s.Failures).HasColumnName("failures").HasDefaultValue(0);
            e.HasIndex(s => s.Endpoint).IsUnique();
            e.HasIndex(s => s.PersonId);
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(s => s.PersonId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<NotificationPreferenceEntity>(e =>
        {
            e.ToTable("notification_preferences", t => t.HasCheckConstraint("ck_notification_preferences_lead",
                "lead_days IS NULL OR lead_days BETWEEN 0 AND 7"));
            e.HasKey(p => new { p.PersonId, p.Kind });
            e.Property(p => p.PersonId).HasColumnName("person_id");
            e.Property(p => p.Kind).HasColumnName("kind").HasMaxLength(40);
            e.Property(p => p.Enabled).HasColumnName("enabled");
            e.Property(p => p.LeadDays).HasColumnName("lead_days");
            e.Property(p => p.LeadTime).HasColumnName("lead_time").HasColumnType("time");
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at");
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(p => p.PersonId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<NotificationSentEntity>(e =>
        {
            e.ToTable("notifications_sent");
            e.HasKey(n => new { n.PersonId, n.Kind, n.Subject, n.DueAt });
            e.Property(n => n.PersonId).HasColumnName("person_id");
            e.Property(n => n.Kind).HasColumnName("kind").HasMaxLength(40);
            e.Property(n => n.Subject).HasColumnName("subject").HasMaxLength(120);
            e.Property(n => n.DueAt).HasColumnName("due_at");
            e.Property(n => n.SentAt).HasColumnName("sent_at");
            // Old rows are cleared by when they were sent.
            e.HasIndex(n => n.SentAt);
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(n => n.PersonId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<VapidKeyEntity>(e =>
        {
            e.ToTable("vapid_keys", t => t.HasCheckConstraint("ck_vapid_keys_one", "id = 1"));
            e.HasKey(k => k.Id);
            e.Property(k => k.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(k => k.PublicKey).HasColumnName("public_key").HasMaxLength(200).IsRequired();
            e.Property(k => k.PrivateKey).HasColumnName("private_key").HasMaxLength(200).IsRequired();
            e.Property(k => k.CreatedAt).HasColumnName("created_at");
        });

        model.Entity<SentChangeEntity>(e =>
        {
            e.ToTable("sent_changes");
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(c => c.ReceivedAt).HasColumnName("received_at");
            e.HasIndex(c => c.ReceivedAt).HasDatabaseName("ix_sent_changes_received_at");
        });

        model.Entity<KitchenTimerEntity>(e =>
        {
            e.ToTable("kitchen_timers", t => t.HasCheckConstraint("ck_kitchen_timers_state",
                "duration_seconds BETWEEN 1 AND 86400 AND state IN (1, 2, 4) AND (state <> 1 OR ends_at IS NOT NULL)"));
            e.HasKey(t => t.Id);
            e.Property(t => t.Id).HasColumnName("id");
            e.Property(t => t.Label).HasColumnName("label").HasMaxLength(40).IsRequired();
            e.Property(t => t.CookSessionId).HasColumnName("cook_session_id");
            e.Property(t => t.DurationSeconds).HasColumnName("duration_seconds");
            e.Property(t => t.State).HasColumnName("state");
            e.Property(t => t.StartedAt).HasColumnName("started_at");
            e.Property(t => t.EndsAt).HasColumnName("ends_at");
            e.Property(t => t.PausedRemainingSeconds).HasColumnName("paused_remaining_seconds");
            e.Property(t => t.CreatedBy).HasColumnName("created_by");
            e.Property(t => t.CreatedAt).HasColumnName("created_at");
            e.Property(t => t.UpdatedAt).HasColumnName("updated_at");
            // Lists read the timers that aren't dismissed; the stamp reads the latest change.
            e.HasIndex(t => t.State);
            e.HasIndex(t => t.UpdatedAt);
            e.HasOne<CookSessionEntity>().WithMany().HasForeignKey(t => t.CookSessionId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<PersonEntity>().WithMany().HasForeignKey(t => t.CreatedBy).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
