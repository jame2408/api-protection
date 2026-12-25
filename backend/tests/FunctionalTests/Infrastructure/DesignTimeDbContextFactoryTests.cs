using System.Reflection;
using ApiKeyManagement.Infrastructure.Persistence;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.UserSecrets;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>`dotnet ef` needs the database connection string and nothing else.</summary>
public class DesignTimeDbContextFactoryTests
{
    [Fact]
    public void CreatesTheContext_FromTheConnectionStringAlone()
    {
        using var db = new DesignTimeDbContextFactory()
            .CreateDbContext(["--ConnectionStrings:Default=Host=design-time;Database=db"]);

        db.Database.GetConnectionString().Should().Be("Host=design-time;Database=db");
    }

    [Fact]
    public void ReadsTheSameUserSecretsAsTheHost()
        => typeof(Program).Assembly.GetCustomAttribute<UserSecretsIdAttribute>()!.UserSecretsId
            .Should().Be(DesignTimeDbContextFactory.HostUserSecretsId);
}
