using Microsoft.EntityFrameworkCore;

namespace Mise.Server.Data;

public sealed class MiseDbContext(DbContextOptions<MiseDbContext> options) : DbContext(options)
{
    public DbSet<RecipeEntity> Recipes => Set<RecipeEntity>();
    public DbSet<MealEntryEntity> MealEntries => Set<MealEntryEntity>();
    public DbSet<MealVoteEntity> MealVotes => Set<MealVoteEntity>();
    public DbSet<ShoppingCheckEntity> ShoppingChecks => Set<ShoppingCheckEntity>();
    public DbSet<FreezerBatchEntity> FreezerBatches => Set<FreezerBatchEntity>();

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
            e.Property(r => r.CreatedAt).HasColumnName("created_at");
            e.Property(r => r.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(r => r.UpdatedAt);
            e.ToTable(t => t.HasCheckConstraint("ck_recipes_servings_positive", "servings >= 1"));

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
        });

        model.Entity<RecipeStepEntity>(e =>
        {
            e.ToTable("recipe_steps");
            e.HasKey(s => new { s.RecipeId, s.Position });
            e.Property(s => s.RecipeId).HasColumnName("recipe_id");
            e.Property(s => s.Position).HasColumnName("position");
            e.Property(s => s.Text).HasColumnName("text").HasMaxLength(4000).IsRequired();
        });

        model.Entity<MealEntryEntity>(e =>
        {
            e.ToTable("meal_entries");
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).HasColumnName("id");
            e.Property(m => m.Date).HasColumnName("date");
            e.Property(m => m.Slot).HasColumnName("slot");
            e.Property(m => m.RecipeId).HasColumnName("recipe_id");
            e.Property(m => m.Servings).HasColumnName("servings");
            e.Property(m => m.FreezerBatchId).HasColumnName("freezer_batch_id");
            e.Property(m => m.Title).HasColumnName("title").HasMaxLength(200).IsRequired().HasDefaultValue("");
            e.Property(m => m.ExtraToFreeze).HasColumnName("extra_to_freeze").HasDefaultValue(0);
            e.Property(m => m.Cooked).HasColumnName("cooked").HasDefaultValue(false);
            e.Property(m => m.Status).HasColumnName("status");
            e.Property(m => m.CreatedBy).HasColumnName("created_by").HasMaxLength(200).IsRequired();
            e.Property(m => m.CreatedAt).HasColumnName("created_at");
            e.HasIndex(m => new { m.Date, m.Slot });
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_meal_entries_servings", "servings BETWEEN 1 AND 100");
                t.HasCheckConstraint("ck_meal_entries_slot", "slot BETWEEN 1 AND 3");
                t.HasCheckConstraint("ck_meal_entries_status", "status BETWEEN 1 AND 2");
                t.HasCheckConstraint("ck_meal_entries_extra_to_freeze", "extra_to_freeze BETWEEN 0 AND 100");
            });
            // Deleting a recipe takes it off the plan.
            e.HasOne(m => m.Recipe).WithMany().HasForeignKey(m => m.RecipeId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(m => m.Votes).WithOne().HasForeignKey(v => v.EntryId).OnDelete(DeleteBehavior.Cascade);
            // Removing a freezer batch leaves meals already planned from it on the plan, by title.
            e.HasOne(m => m.FreezerBatch).WithMany().HasForeignKey(m => m.FreezerBatchId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<MealVoteEntity>(e =>
        {
            e.ToTable("meal_votes");
            e.HasKey(v => new { v.EntryId, v.VoterSubject });
            e.Property(v => v.EntryId).HasColumnName("entry_id");
            e.Property(v => v.VoterSubject).HasColumnName("voter_subject").HasMaxLength(200);
            e.Property(v => v.VoterName).HasColumnName("voter_name").HasMaxLength(200).IsRequired();
            e.Property(v => v.CreatedAt).HasColumnName("created_at");
        });

        model.Entity<FreezerBatchEntity>(e =>
        {
            e.ToTable("freezer_batches", t =>
            {
                t.HasCheckConstraint("ck_freezer_batches_portions", "portions BETWEEN 0 AND 100");
            });
            e.HasKey(b => b.Id);
            e.Property(b => b.Id).HasColumnName("id");
            e.Property(b => b.Name).HasColumnName("name").HasMaxLength(200);
            e.Property(b => b.RecipeId).HasColumnName("recipe_id");
            e.Property(b => b.Portions).HasColumnName("portions");
            e.Property(b => b.FrozenOn).HasColumnName("frozen_on");
            e.Property(b => b.Note).HasColumnName("note").HasMaxLength(500).IsRequired();
            e.Property(b => b.CreatedAt).HasColumnName("created_at");
            e.Property(b => b.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(b => b.FrozenOn);
            // Deleting the recipe keeps the food in the freezer.
            e.HasOne<RecipeEntity>().WithMany().HasForeignKey(b => b.RecipeId).OnDelete(DeleteBehavior.SetNull);
        });

        model.Entity<ShoppingCheckEntity>(e =>
        {
            e.ToTable("shopping_checks");
            e.HasKey(c => new { c.WeekStart, c.ItemKey });
            e.Property(c => c.WeekStart).HasColumnName("week_start");
            e.Property(c => c.ItemKey).HasColumnName("item_key").HasMaxLength(200);
            e.Property(c => c.CheckedAt).HasColumnName("checked_at");
        });
    }
}
