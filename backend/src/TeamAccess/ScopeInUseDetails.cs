using System.ComponentModel;

namespace ApiKeyManagement.TeamAccess;

/// <summary>How many keys a refused scope change would affect.</summary>
public sealed record ScopeInUseDetails(
    [property: Description("受影響的金鑰數")] int AffectedKeys,
    [property: Description("受影響的租戶數")] int AffectedTenants);
