namespace ApiKeyManagement.FunctionalTests.Signatures;

// From the text of RFC 9421 (https://www.rfc-editor.org/rfc/rfc9421.txt): the signature bases and
// Signature-Input values of appendix B.2.4 and B.3, RFC 8792 line wrapping removed. The keyid inside them
// still names the RFC's P-256 key: it is part of the signed text.
// Made by this project (ADR-055), because appendix B has no P-384 vector: the public key and the two
// signatures over those bases. Node generated them and the private key was discarded.
internal static class Rfc9421Vectors
{
    public const string PublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MHYwEAYHKoZIzj0CAQYFK4EEACIDYgAEHOaxqUFw0GnngqvI/vz0wTznoa58zLpc
        QmfuNsOMn7tlLaq+F4NwjAYCZ7Khvd/k7B5C1BHXptAxdhuCETfJYPk6AspapwDp
        Ah0LGtMfCCixr9F/Y95wWCvrsP1ikiDa
        -----END PUBLIC KEY-----
        """;

    public const string B24SignatureBase = """
        "@status": 200
        "content-type": application/json
        "content-digest": sha-512=:mEWXIS7MaLRuGgxOBdODa3xqM1XdEvxoYhvlCFJ41QJgJc4GTsPp29l5oGX69wWdXymyU0rjJuahq4l5aGgfLQ==:
        "content-length": 23
        "@signature-params": ("@status" "content-type" "content-digest" "content-length");created=1618884473;keyid="test-key-ecc-p256"
        """;

    public const string B24SignatureInput = """
        sig-b24=("@status" "content-type" "content-digest" "content-length");created=1618884473;keyid="test-key-ecc-p256"
        """;

    public const string B24Signature = """
        sig-b24=:d7ZkPbPiTB4QZDZCcr98U8EOpgLyskd5B6pVVHYSGgk836wtFllZwXGlt8Lcl8YVRrBJZndpyFMgkIP893oHq/9cjDyXBKhbrruNNad2KiYDtQvyzgSfx778Bl1Rddr6:
        """;

    public const string B3SignatureBase = """
        "@path": /foo
        "@query": ?param=Value&Pet=dog
        "@method": POST
        "@authority": service.internal.example
        "client-cert": :MIIBqDCCAU6gAwIBAgIBBzAKBggqhkjOPQQDAjA6MRswGQYDVQQKDBJMZXQncyBBdXRoZW50aWNhdGUxGzAZBgNVBAMMEkxBIEludGVybWVkaWF0ZSBDQTAeFw0yMDAxMTQyMjU1MzNaFw0yMTAxMjMyMjU1MzNaMA0xCzAJBgNVBAMMAkJDMFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE8YnXXfaUgmnMtOXU/IncWalRhebrXmckC8vdgJ1p5Be5F/3YC8OthxM4+k1M6aEAEFcGzkJiNy6J84y7uzo9M6NyMHAwCQYDVR0TBAIwADAfBgNVHSMEGDAWgBRm3WjLa38lbEYCuiCPct0ZaSED2DAOBgNVHQ8BAf8EBAMCBsAwEwYDVR0lBAwwCgYIKwYBBQUHAwIwHQYDVR0RAQH/BBMwEYEPYmRjQGV4YW1wbGUuY29tMAoGCCqGSM49BAMCA0gAMEUCIBHda/r1vaL6G3VliL4/Di6YK0Q6bMjeSkC3dFCOOB8TAiEAx/kHSB4urmiZ0NX5r5XarmPk0wmuydBVoU4hBVZ1yhk=:
        "@signature-params": ("@path" "@query" "@method" "@authority" "client-cert");created=1618884473;keyid="test-key-ecc-p256"
        """;

    public const string B3SignatureInput = """
        ttrp=("@path" "@query" "@method" "@authority" "client-cert");created=1618884473;keyid="test-key-ecc-p256"
        """;

    public const string B3Signature = """
        ttrp=:Ittp7oeK9xwMuXx/kJwsbLwZpUx10FL2TaWvGYNSjEfMFM3r2/vxTRfKMGPpK1edwBdF/FR4l4lt+/J3ajlcfJTaVSsM0PLqd15NGbrD4CU2SfaJwDq02DjoVTIJcikR:
        """;
}
