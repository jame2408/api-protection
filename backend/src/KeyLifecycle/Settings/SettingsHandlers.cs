using System.Globalization;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Settings;

public static class SettingsFailureCodes
{
    public const string AuditRetentionShortened = "AUDIT_RETENTION_SHORTENED";
    public const string Conflict = "CONFLICT";
    public const string ValidationErrorSettingsInvalid = "VALIDATION_ERROR:settings_invalid";
}

/// <param name="Version">Echoed on update; "0" while the defaults are in effect.</param>
public record SettingsView(
    int MaxGracePeriodDays,
    bool SuspendedTenantBlocksKeys,
    int SecurityEventRetentionDays,
    int ManagementRequestsPerMinute,
    int HeavyOperationsPerMinute,
    int AnonymousRequestsPerMinute,
    int MaxKeyValidityDaysProduction,
    int MaxKeyValidityDaysSandbox,
    int KeyExpiryNoticeDays,
    int UnusedKeyNoticeDays,
    bool SuspendUnusedKeys,
    int AuditRetentionDays,
    string Version,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy)
{
    public static SettingsView From(PlatformSettings settings) => new(
        settings.MaxGracePeriodDays,
        settings.SuspendedTenantBlocksKeys,
        settings.SecurityEventRetentionDays,
        settings.ManagementRequestsPerMinute,
        settings.HeavyOperationsPerMinute,
        settings.AnonymousRequestsPerMinute,
        settings.MaxKeyValidityDaysProduction,
        settings.MaxKeyValidityDaysSandbox,
        settings.KeyExpiryNoticeDays,
        settings.UnusedKeyNoticeDays,
        settings.SuspendUnusedKeys,
        settings.AuditRetentionDays,
        settings.Version.ToString(CultureInfo.InvariantCulture),
        settings.UpdatedAt,
        settings.UpdatedBy);
}

public interface IGetSettingsHandler
{
    Task<Result<SettingsView, Failure>> HandleAsync(CancellationToken cancel = default);
}

public class GetSettingsHandler(IPlatformSettingsRepository repository) : IGetSettingsHandler
{
    public async Task<Result<SettingsView, Failure>> HandleAsync(CancellationToken cancel = default)
        => SettingsView.From(await repository.FindAsync(cancel) ?? PlatformSettings.CreateDefault());
}

/// <summary>A full replacement; a null member was missing from the request.</summary>
public record UpdateSettingsCommand(
    int? MaxGracePeriodDays,
    bool? SuspendedTenantBlocksKeys,
    int? SecurityEventRetentionDays,
    int? ManagementRequestsPerMinute,
    int? HeavyOperationsPerMinute,
    int? AnonymousRequestsPerMinute,
    int? MaxKeyValidityDaysProduction,
    int? MaxKeyValidityDaysSandbox,
    int? KeyExpiryNoticeDays,
    int? UnusedKeyNoticeDays,
    bool? SuspendUnusedKeys,
    string? Version,
    Actor UpdatedBy,
    int? AuditRetentionDays,
    bool? ConfirmAuditDeletion);

/// <param name="Capped">There are more than <paramref name="Entries"/>.</param>
public record AuditDeletionImpact(int Entries, bool Capped);

/// <summary>Either the saved settings, or what saving would delete and nothing was changed.</summary>
public record UpdateSettingsResponse(SettingsView? Saved, AuditDeletionImpact? Unconfirmed);

public interface IUpdateSettingsHandler
{
    Task<Result<UpdateSettingsResponse, Failure>> HandleAsync(
        UpdateSettingsCommand command, CancellationToken cancel = default);
}

public class UpdateSettingsHandler(
    IPlatformSettingsRepository repository, IAuditRetentionImpact auditEntries,
    INotificationSender notificationSender, TimeProvider clock)
    : IUpdateSettingsHandler
{
    // 只為了讓管理員知道量級，數到這裡就停，不掃整張表。
    private const int CountLimit = 100_000;

    private static Notification RetentionShortened(int previous, int current, Actor by, AuditDeletionImpact impact)
    {
        var estimate = impact.Entries.ToString(CultureInfo.InvariantCulture)
                       + (impact.Capped ? "+" : string.Empty);

        return new Notification(
            PlatformSettings.PlatformId,
            "稽核保存期限已縮短",
            $"{by.Name}（{by.Id}）把稽核保存期限由 {previous} 天改為 {current} 天，下一次清理預估刪除 {estimate} 筆，刪除後無法復原。"
                + "不是預期的變更時，請在清理前改回。",
            new Dictionary<string, string>
            {
                ["type"] = "AUDIT_RETENTION_SHORTENED",
                ["severity"] = "High",
                ["previousDays"] = previous.ToString(CultureInfo.InvariantCulture),
                ["newDays"] = current.ToString(CultureInfo.InvariantCulture),
                ["changedBy"] = by.Id,
                ["estimatedDeletions"] = estimate,
                ["recipientRole"] = "SecurityAdmin",
            });
    }

    public async Task<Result<UpdateSettingsResponse, Failure>> HandleAsync(
        UpdateSettingsCommand command, CancellationToken cancel = default)
    {
        if (command is not
            {
                MaxGracePeriodDays: { } maxGrace, SuspendedTenantBlocksKeys: { } blocks,
                SecurityEventRetentionDays: { } retention, ManagementRequestsPerMinute: { } management,
                HeavyOperationsPerMinute: { } heavy, AnonymousRequestsPerMinute: { } anonymous,
                MaxKeyValidityDaysProduction: { } production, MaxKeyValidityDaysSandbox: { } sandbox,
                KeyExpiryNoticeDays: { } expiryNotice, UnusedKeyNoticeDays: { } unusedNotice,
                SuspendUnusedKeys: { } suspendUnused, Version: { } version,
                AuditRetentionDays: { } auditRetention
            })
        {
            return FailureProvider.CreateFailure(SettingsFailureCodes.ValidationErrorSettingsInvalid);
        }

        var values = new PlatformSettingsSnapshot(
            maxGrace, blocks, retention, management, heavy, anonymous,
            production, sandbox, expiryNotice, unusedNotice, suspendUnused, auditRetention);
        if (!PlatformSettings.IsValid(values))
            return FailureProvider.CreateFailure(SettingsFailureCodes.ValidationErrorSettingsInvalid);

        var stored = await repository.FindAsync(cancel);
        var settings = stored ?? PlatformSettings.CreateDefault();
        if (version != SettingsView.From(settings).Version)
            return FailureProvider.CreateFailure(SettingsFailureCodes.Conflict);

        var previousRetention = settings.AuditRetentionDays;
        AuditDeletionImpact? impact = null;
        if (auditRetention < previousRetention)
        {
            // 存檔前先數：存檔後才失敗的話，呼叫端會以為設定沒有生效。
            var older = await auditEntries.CountOlderThanAsync(
                clock.GetUtcNow().AddDays(-auditRetention), CountLimit + 1, cancel);
            impact = new AuditDeletionImpact(Math.Min(older, CountLimit), older > CountLimit);
            if (command.ConfirmAuditDeletion != true)
                return new UpdateSettingsResponse(Saved: null, impact);
        }

        if (settings.Change(values, command.UpdatedBy, clock.GetUtcNow()))
        {
            if (stored is null)
                repository.Add(settings);
            // 讀取之後才被別人改掉時，xmin（或首次寫入的主鍵）讓這裡失敗，邊界回 409。
            await repository.SaveChangesAsync(cancel);
        }

        if (impact is not null)
        {
            // 不用請求的 cancel：存檔後中斷連線不能讓這則通知消失。送不出去不影響設定。
            await notificationSender.SendAsync(
                RetentionShortened(previousRetention, auditRetention, command.UpdatedBy, impact),
                CancellationToken.None);
        }

        return new UpdateSettingsResponse(SettingsView.From(settings), Unconfirmed: null);
    }
}

public record KeyValidityDays(int Production, int Sandbox);

/// <summary>What anyone creating a key needs to know, and no other setting.</summary>
public record KeyPolicyView(KeyValidityDays MaxValidityDays);

public interface IGetKeyPolicyHandler
{
    Task<Result<KeyPolicyView, Failure>> HandleAsync(CancellationToken cancel = default);
}

public class GetKeyPolicyHandler(IPlatformSettingsReader settings) : IGetKeyPolicyHandler
{
    public async Task<Result<KeyPolicyView, Failure>> HandleAsync(CancellationToken cancel = default)
    {
        var current = await settings.ReadAsync(cancel);

        return new KeyPolicyView(
            new KeyValidityDays(current.MaxKeyValidityDaysProduction, current.MaxKeyValidityDaysSandbox));
    }
}
