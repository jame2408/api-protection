using System.Security.Cryptography;
using System.Text;

namespace ApiKeyManagement.FunctionalTests.Signatures;

/// <summary>
/// The client side of ADR-037, written by hand from RFC 9421 so that it shares no code with the
/// verifier under test.
/// </summary>
public sealed class TestSigner : IDisposable
{
    public const string Tag = "apikeymgmt-v1";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public string PublicKeyPem => _key.ExportSubjectPublicKeyInfoPem();

    public string PrivateKeyPem => _key.ExportPkcs8PrivateKeyPem();

    public void Dispose() => _key.Dispose();

    public static string NewNonce()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string ContentDigest(byte[] body) => $"sha-256=:{Convert.ToBase64String(SHA256.HashData(body))}:";

    /// <summary>Signs exactly the given lines; the caller decides what is covered and with which parameters.</summary>
    public (string SignatureInput, string Signature) Sign(
        IReadOnlyList<(string Name, string Value)> components,
        string parameters,
        string label = "sig1",
        DSASignatureFormat format = DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
    {
        var covered = "(" + string.Join(' ', components.Select(c => $"\"{c.Name}\"")) + ")" + parameters;
        var signatureBase = string.Concat(components.Select(c => $"\"{c.Name}\": {c.Value}\n"))
            + "\"@signature-params\": " + covered;
        var signature = _key.SignData(Encoding.ASCII.GetBytes(signatureBase), HashAlgorithmName.SHA256, format);

        return ($"{label}={covered}", $"{label}=:{Convert.ToBase64String(signature)}:");
    }

    public static string Parameters(Guid keyId, long created, string nonce)
        => $";created={created};nonce=\"{nonce}\";keyid=\"{keyId}\";tag=\"{Tag}\"";
}
