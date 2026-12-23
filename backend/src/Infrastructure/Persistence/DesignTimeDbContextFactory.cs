using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>
/// Used by `dotnet ef`, which would otherwise start the Host and demand every runtime setting.
/// Reads the connection string from where the Host reads it.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    // Infrastructure 不能參照 Host，故重述其 UserSecretsId（測試守住兩者一致）。
    public const string HostUserSecretsId = "a0894028-08d9-4d76-ab07-5fa46898dde5";

    public AppDbContext CreateDbContext(string[] args)
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? "Production";

        // dotnet ef 在啟動專案目錄執行，appsettings 由那裡讀。
        var builder = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true);
        if (string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))
            builder.AddUserSecrets(HostUserSecretsId);

        var connectionString = builder.AddEnvironmentVariables().AddCommandLine(args).Build()
            .GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:Default is required.");

        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
    }
}
