namespace ApiKeyManagement.Api;

internal static partial class StartupLog
{
    [LoggerMessage(LogLevel.Warning, "Configuration: {Warning}")]
    public static partial void ConfigurationWarning(ILogger logger, string warning);

    [LoggerMessage(LogLevel.Warning, "Rate limit settings could not be read; the last known ones stay in force")]
    public static partial void RateLimitSettingsUnreadable(ILogger logger, Exception exception);
}
