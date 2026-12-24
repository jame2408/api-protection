namespace ApiKeyManagement.Api;

internal static partial class StartupLog
{
    [LoggerMessage(LogLevel.Warning, "Configuration: {Warning}")]
    public static partial void ConfigurationWarning(ILogger logger, string warning);
}
