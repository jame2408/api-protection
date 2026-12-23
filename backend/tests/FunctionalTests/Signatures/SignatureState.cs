namespace ApiKeyManagement.FunctionalTests.Signatures;

/// <summary>The client key pairs of one scenario, by key alias.</summary>
public sealed class SignatureState : IDisposable
{
    private readonly Dictionary<string, TestSigner> _signers = [];

    public TestSigner SignerFor(string alias)
    {
        if (!_signers.TryGetValue(alias, out var signer))
            _signers[alias] = signer = new TestSigner();

        return signer;
    }

    public void Dispose()
    {
        foreach (var signer in _signers.Values)
            signer.Dispose();
    }
}
