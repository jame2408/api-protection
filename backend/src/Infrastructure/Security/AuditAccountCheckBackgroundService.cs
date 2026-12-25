using ApiKeyManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Security;

/// <summary>
/// Says once, at startup, when the account the service runs as could undo the protection of the audit log:
/// the owner of the table (or a superuser) can drop the triggers that refuse changes to it.
/// </summary>
public sealed partial class AuditAccountCheckBackgroundService(
    IServiceScopeFactory scopeFactory, ILogger<AuditAccountCheckBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 不讓查詢拖住啟動。
        await Task.Yield();
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            // superuser 對任何角色都回 true。
            var owns = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
                .SqlQuery<bool>(
                    $"""
                     SELECT pg_has_role(current_user, relowner, 'USAGE') AS "Value"
                     FROM pg_class WHERE oid = 'public."AuditEntries"'::regclass
                     """)
                .ToListAsync(stoppingToken);
            if (owns is [true])
                LogOwner(logger);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            LogUnchecked(logger, ex);
        }
    }

    [LoggerMessage(LogLevel.Warning,
        "The database account owns AuditEntries or is a superuser: the audit log's tamper protection does not hold. Run migrations with a separate owner account and the service with an account that only reads and writes")]
    private static partial void LogOwner(ILogger logger);

    [LoggerMessage(LogLevel.Information, "The database account could not be checked against the audit table")]
    private static partial void LogUnchecked(ILogger logger, Exception exception);
}
