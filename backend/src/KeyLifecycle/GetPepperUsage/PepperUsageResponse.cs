using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle.GetPepperUsage;

/// <summary>api-spec.md §3.2.14.</summary>
public record PepperUsageResponse(
    bool PreviousPepperConfigured, int KeysNotOnCurrentPepper, IReadOnlyList<TenantKeyCount> Tenants);
