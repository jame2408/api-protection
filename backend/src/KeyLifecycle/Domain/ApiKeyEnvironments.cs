namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>The environments a key can belong to; compared case-sensitively.</summary>
public static class ApiKeyEnvironments
{
    public const string Sandbox = "Sandbox";

    public const string Production = "Production";

    public static bool IsKnown(string? environment) => environment is Sandbox or Production;
}
