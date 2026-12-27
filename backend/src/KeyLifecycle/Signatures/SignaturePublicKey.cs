using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace ApiKeyManagement.KeyLifecycle.Signatures;

/// <summary>ECDSA P-384 public keys, the only kind accepted (ADR-055).</summary>
public static class SignaturePublicKey
{
    public const string Algorithm = "ecdsa-p384-sha384";
    public const int MaxPemLength = 1024;

    private const int CoordinateLength = 48;

    /// <summary>r ‖ s, each as long as a coordinate.</summary>
    public const int SignatureLength = 2 * CoordinateLength;

    // SPKI 的固定開頭：id-ecPublicKey、secp384r1、未壓縮點。只收這一種編碼，曲線與參數不需另外解析。
    private static readonly byte[] SpkiHeader =
        Convert.FromHexString("3076301006072A8648CE3D020106052B8104002203620004");

    /// <summary>
    /// Verified against when a keyid names no signature key, so that the answer costs what it costs for one
    /// that does. This project generated it and discarded the private key (ADR-055); its result is never used.
    /// </summary>
    public static readonly byte[] Decoy = Convert.FromBase64String(
        "MHYwEAYHKoZIzj0CAQYFK4EEACIDYgAEHOaxqUFw0GnngqvI/vz0wTznoa58zLpcQmfuNsOMn7tlLaq+F4NwjAYCZ7Khvd/k7B5C1BHXptAxdhuCETfJYPk6AspapwDpAh0LGtMfCCixr9F/Y95wWCvrsP1ikiDa");

    public static bool TryParse(string? pem, out byte[] spki, out string thumbprint)
    {
        spki = [];
        thumbprint = string.Empty;
        if (pem is null || pem.Length > MaxPemLength)
            return false;

        // 整段輸入必須恰好是一個 PUBLIC KEY 區塊：前後夾帶的私鑰不能被默默忽略。
        var text = pem.AsSpan().Trim();
        if (!PemEncoding.TryFind(text, out var fields)
            || fields.Location.GetOffsetAndLength(text.Length) != (0, text.Length)
            || !text[fields.Label].SequenceEqual("PUBLIC KEY"))
        {
            return false;
        }

        var der = new byte[fields.DecodedDataLength];
        if (!Convert.TryFromBase64Chars(text[fields.Base64Data], der, out var written)
            || written != SpkiHeader.Length + (2 * CoordinateLength)
            || !der.AsSpan(0, SpkiHeader.Length).SequenceEqual(SpkiHeader)
            || !IsOnCurve(der))
        {
            return false;
        }

        spki = der;
        thumbprint = Thumbprint(der.AsSpan(SpkiHeader.Length));
        return true;
    }

    /// <param name="signature">r ‖ s, <see cref="SignatureLength"/> bytes.</param>
    public static bool Verify(byte[] spki, byte[] data, byte[] signature)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(spki, out _);

            return key.VerifyData(
                data, signature, HashAlgorithmName.SHA384, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool IsOnCurve(byte[] spki)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(spki, out _);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    // RFC 7638 §3：必要成員依字典序、無空白。
    private static string Thumbprint(ReadOnlySpan<byte> point)
    {
        var x = Base64Url.EncodeToString(point[..CoordinateLength]);
        var y = Base64Url.EncodeToString(point[CoordinateLength..]);
        var jwk = $$"""{"crv":"P-384","kty":"EC","x":"{{x}}","y":"{{y}}"}""";

        return Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(jwk)));
    }
}
