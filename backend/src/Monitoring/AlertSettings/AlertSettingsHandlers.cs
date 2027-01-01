using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.AlertSettings;

/// <param name="Version">Echoed on update; "0" while the defaults are in effect.</param>
public record AlertSettingsView(
    int CooldownMinutes,
    IReadOnlyList<SecurityAlertRule> Rules,
    string Version,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy)
{
    public static AlertSettingsView From(SecurityAlertSettings settings) => new(
        settings.CooldownMinutes,
        settings.Rules,
        settings.Version.ToString(CultureInfo.InvariantCulture),
        settings.UpdatedAt,
        settings.UpdatedBy);
}

public interface IGetAlertSettingsHandler
{
    Task<Result<AlertSettingsView, Failure>> HandleAsync(CancellationToken cancel = default);
}

public class GetAlertSettingsHandler(ISecurityAlertSettingsRepository repository) : IGetAlertSettingsHandler
{
    public async Task<Result<AlertSettingsView, Failure>> HandleAsync(CancellationToken cancel = default)
        => AlertSettingsView.From(await repository.FindAsync(cancel) ?? SecurityAlertSettings.CreateDefault());
}

/// <summary>A null member was missing from the request.</summary>
public record AlertRuleInput(
    [property: Description("告警類型"), Required, SecurityAlertTypeValues]
    string? Type,
    [property: Required]
    bool? Enabled,
    [property: Description("時間範圍內達到幾次就成立，1 到 100000"), Required]
    int? Threshold,
    [property: Description("時間範圍（分鐘），1 到 1440"), Required]
    int? WindowMinutes);

/// <summary>A full replacement.</summary>
public record UpdateAlertSettingsCommand(
    int? CooldownMinutes,
    IReadOnlyList<AlertRuleInput?>? Rules,
    string? Version,
    Actor UpdatedBy);

public interface IUpdateAlertSettingsHandler
{
    Task<Result<AlertSettingsView, Failure>> HandleAsync(
        UpdateAlertSettingsCommand command, CancellationToken cancel = default);
}

public class UpdateAlertSettingsHandler(ISecurityAlertSettingsRepository repository, TimeProvider clock)
    : IUpdateAlertSettingsHandler
{
    public async Task<Result<AlertSettingsView, Failure>> HandleAsync(
        UpdateAlertSettingsCommand command, CancellationToken cancel = default)
    {
        var rules = new List<SecurityAlertRule>();
        foreach (var input in command.Rules ?? [])
        {
            if (input is not
                { Type: { } type, Enabled: { } enabled, Threshold: { } threshold, WindowMinutes: { } window })
            {
                return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorSettingsInvalid);
            }

            rules.Add(new SecurityAlertRule(type, enabled, threshold, window));
        }

        if (command is not { CooldownMinutes: { } cooldown, Version: { } version }
            || !SecurityAlertSettings.IsValid(cooldown, rules))
        {
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorSettingsInvalid);
        }

        var stored = await repository.FindAsync(cancel);
        var settings = stored ?? SecurityAlertSettings.CreateDefault();
        if (version != AlertSettingsView.From(settings).Version)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.Conflict);

        if (settings.Change(cooldown, rules, command.UpdatedBy, clock.GetUtcNow()))
        {
            if (stored is null)
                repository.Add(settings);
            // 讀取之後才被別人改掉時，xmin（或首次寫入的主鍵）讓這裡失敗，邊界回 409。
            await repository.SaveChangesAsync(cancel);
        }

        return AlertSettingsView.From(settings);
    }
}
