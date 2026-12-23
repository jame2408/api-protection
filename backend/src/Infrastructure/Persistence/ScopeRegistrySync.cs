using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>
/// Adds the configured scopes to the registry at startup. It never removes one: existing keys would
/// be left holding a scope nothing defines.
/// </summary>
public sealed partial class ScopeRegistrySync(
    AppDbContext db,
    IOptions<ScopeRegistryOptions> options,
    ILogger<ScopeRegistrySync> logger)
{
    public async Task RunAsync(CancellationToken cancel = default)
    {
        // 固定順序插入：多個實例同時啟動時不會互相死結。
        var configured = options.Value.Scopes
            .Select(name => name.Trim())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        if (configured.Length > 0)
        {
            await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "ScopeRegistry" ("ScopeName") SELECT unnest({configured}) ON CONFLICT DO NOTHING""",
                cancel);
            return;
        }

        // 這裡只是提示，查不到（資料庫未就緒、migration 未套用）不擋啟動。
        try
        {
            if (!await db.ScopeRegistryEntries.AnyAsync(cancel))
                LogEmptyRegistry(logger);
        }
        // 連不上時 EF 會把 DbException 包成 InvalidOperationException。
        catch (Exception ex) when (ex is DbException || ex.InnerException is DbException)
        {
            LogRegistryUnreadable(logger, ex);
        }
    }

    [LoggerMessage(
        LogLevel.Warning,
        "ScopeRegistry:Scopes is empty and the scope registry has no entries; no API key can be created")]
    private static partial void LogEmptyRegistry(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "The scope registry could not be read at startup")]
    private static partial void LogRegistryUnreadable(ILogger logger, Exception exception);
}
