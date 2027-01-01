namespace ApiKeyManagement.Api;

internal static partial class StartupLog
{
    [LoggerMessage(LogLevel.Warning, "Configuration: {Warning}")]
    public static partial void ConfigurationWarning(ILogger logger, string warning);

    [LoggerMessage(LogLevel.Information,
        "Telling AI agents apart by OAuth client is {State} (human clients: {Humans}, agent clients: {Agents})")]
    public static partial void ClientLists(ILogger logger, string state, int humans, int agents);

    [LoggerMessage(LogLevel.Warning, "Rate limit settings could not be read; the last known ones stay in force")]
    public static partial void RateLimitSettingsUnreadable(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Warning,
        "The stored platform settings are out of range; rate limits use the defaults until they are saved again")]
    public static partial void RateLimitSettingsInvalid(ILogger logger);
}
