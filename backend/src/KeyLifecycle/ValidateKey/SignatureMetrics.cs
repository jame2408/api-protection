using System.Diagnostics.Metrics;

namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>
/// Signatures that never verified. They name no key: a keyid is public, so attributing them would let
/// anyone drive a key into automatic lockout (ADR-037 §5).
/// </summary>
public sealed class SignatureMetrics(IMeterFactory meterFactory)
{
    public const string MeterName = "ApiKeyManagement.Signatures";

    private readonly Counter<long> _rejected =
        meterFactory.Create(MeterName).CreateCounter<long>("apikeymgmt.signature.rejected");

    public void Rejected(string reason) => _rejected.Add(1, new KeyValuePair<string, object?>("reason", reason));
}
