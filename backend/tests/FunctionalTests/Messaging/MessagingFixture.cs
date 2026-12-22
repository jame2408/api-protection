using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// Containers + host for the plain xUnit tests of the outbox / messaging plumbing. Separate from
/// TestHooks, whose containers only start once a Reqnroll scenario runs.
/// </summary>
public sealed class MessagingFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RabbitMqContainer _rabbitmq = new RabbitMqBuilder("rabbitmq:4-alpine").Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine").Build();

    public ApiKeyManagementWebApplicationFactory Factory { get; private set; } = null!;
    public string PostgresConnectionString => _postgres.GetConnectionString();
    public Uri RabbitMqUri => new(_rabbitmq.GetConnectionString());

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbitmq.StartAsync(), _redis.StartAsync());
        Factory = new ApiKeyManagementWebApplicationFactory(
            _postgres.GetConnectionString(), _rabbitmq.GetConnectionString(), _redis.GetConnectionString());

        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Task.WhenAll(
            _postgres.DisposeAsync().AsTask(),
            _rabbitmq.DisposeAsync().AsTask(),
            _redis.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class MessagingTestGroup : ICollectionFixture<MessagingFixture>
{
    public const string Name = "Messaging";
}
