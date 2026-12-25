using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Polls for something another thread or service does.</summary>
public static class Eventually
{
    // 只在失敗時才會等滿；上限要容得下高負載下的容器與 broker。
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    public static async Task UntilAsync(Func<Task<bool>> condition, string because, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? DefaultTimeout);
        while (!await condition())
        {
            DateTime.UtcNow.Should().BeBefore(deadline, because);
            await Task.Delay(100);
        }
    }
}
