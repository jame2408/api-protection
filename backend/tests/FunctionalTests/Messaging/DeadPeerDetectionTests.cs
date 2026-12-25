using ApiKeyManagement.Infrastructure.Persistence;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>A crashed instance closes nothing; the server has to find out by itself, and soon.</summary>
[Collection(MessagingTestGroup.Name)]
public class DeadPeerDetectionTests(MessagingFixture fixture)
{
    [Fact]
    public async Task TheServer_ProbesOurConnectionsWithinHalfAMinute()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();

        var seconds = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
            .SqlQuery<int>($"""
                SELECT sum(setting::int * CASE name WHEN 'tcp_keepalives_idle' THEN 1 ELSE 0 END)::int
                       + (max(setting::int) FILTER (WHERE name = 'tcp_keepalives_interval')
                          * max(setting::int) FILTER (WHERE name = 'tcp_keepalives_count')) AS "Value"
                FROM pg_settings WHERE name LIKE 'tcp_keepalives%'
                """)
            .SingleAsync();

        seconds.Should().Be(30);
    }

    // 有資料還沒被確認時 keepalive 不會啟動，要靠這個上限。
    [Fact]
    public async Task TheServer_GivesUpOnUnacknowledgedDataWithinHalfAMinute()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();

        var milliseconds = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
            .SqlQuery<int>($"SELECT setting::int AS \"Value\" FROM pg_settings WHERE name = 'tcp_user_timeout'")
            .SingleAsync();

        milliseconds.Should().Be(30_000);
    }
}
