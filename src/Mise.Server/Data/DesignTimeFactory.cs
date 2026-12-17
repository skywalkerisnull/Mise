using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Mise.Server.Data;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without a database or the app host.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<MiseDbContext>
{
    public MiseDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<MiseDbContext>()
            .UseNpgsql("Host=localhost;Database=mise_design")
            .Options);
}
