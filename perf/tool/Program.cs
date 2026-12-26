using ApiKeyManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using PerfTool;

// 用法：PerfTool migrate | seed | sign
var dataDir = Environment.GetEnvironmentVariable("PERF_DATA_DIR") ?? "/data";
string Required(string name)
    => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"{name} is required.");

switch (args.FirstOrDefault())
{
    case "migrate":
        await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                         .UseNpgsql(Required("ConnectionStrings__Default")).Options))
            await db.Database.MigrateAsync();
        return 0;
    case "seed":
        await Seeder.RunAsync(Required("ConnectionStrings__Default"), Required("ApiKeyHashing__Pepper"), dataDir);
        return 0;
    case "sign":
        await Signer.RunAsync(dataDir);
        return 0;
    default:
        Console.Error.WriteLine("usage: PerfTool migrate|seed|sign");
        return 2;
}
