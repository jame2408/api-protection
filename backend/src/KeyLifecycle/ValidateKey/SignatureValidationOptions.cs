namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

public sealed class SignatureValidationOptions
{
    public const string SectionName = "SignatureValidation";

    /// <summary>When not empty, the only authorities a signed request may name.</summary>
    public string[] AllowedAuthorities { get; set; } = [];
}
