namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>How a key proves itself (ADR-037 §1); fixed when the key is created.</summary>
public enum CredentialType
{
    Bearer,
    Signature
}
