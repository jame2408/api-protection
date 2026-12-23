using System.Data.Common;
using ApiKeyManagement.SharedKernel.Contracts;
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
                $"""
                INSERT INTO "ScopeRegistry" ("ScopeName", "RequiresSignature")
                SELECT unnest({configured}), {options.Value.RequireSignatureByDefault}
                ON CONFLICT DO NOTHING
                """,
                cancel);
            await ReportTakenAsync(configured, cancel);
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

    // 設定檔代表平台核可的無主 scope；被團隊占用是衝突，但不因單一租戶的資料讓全站起不來。
    private async Task ReportTakenAsync(string[] configured, CancellationToken cancel)
    {
        var taken = await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => configured.Contains(s.ScopeName)
                        && (s.OwnerTeamId != null || s.Status == ScopeStatus.Pending))
            .Select(s => s.ScopeName)
            .OrderBy(name => name)
            .ToListAsync(cancel);
        if (taken.Count > 0)
            LogConfiguredScopesTaken(logger, string.Join(", ", taken));
    }

    [LoggerMessage(
        LogLevel.Error,
        "Scopes configured in ScopeRegistry:Scopes are owned by a team or awaiting review and were left unchanged: {Scopes}. "
        + "Approve or reject them, or change their owner, through /api/v1/admin/scopes")]
    private static partial void LogConfiguredScopesTaken(ILogger logger, string scopes);

    [LoggerMessage(
        LogLevel.Warning,
        "ScopeRegistry:Scopes is empty and the scope registry has no entries; no API key can be created")]
    private static partial void LogEmptyRegistry(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "The scope registry could not be read at startup")]
    private static partial void LogRegistryUnreadable(ILogger logger, Exception exception);
}
