using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Overflow.ChatService.Data;

public class ModelsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<ModelsDbContext>
{
    public ModelsDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ModelsDbContext>();
        optionsBuilder.UseNpgsql("Host=localhost;Database=models_design;");
        return new ModelsDbContext(optionsBuilder.Options);
    }
}
