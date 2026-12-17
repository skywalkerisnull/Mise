using Microsoft.EntityFrameworkCore;

namespace Mise.Server.Data;

public sealed class MiseDbContext(DbContextOptions<MiseDbContext> options) : DbContext(options)
{
    public DbSet<RecipeEntity> Recipes => Set<RecipeEntity>();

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
    }
}
