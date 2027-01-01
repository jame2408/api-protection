using ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;
using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.ExpireKey;
using ApiKeyManagement.KeyLifecycle.GetKey;
using ApiKeyManagement.KeyLifecycle.GetPepperUsage;
using ApiKeyManagement.KeyLifecycle.ListKeys;
using ApiKeyManagement.KeyLifecycle.ListScopes;
using ApiKeyManagement.KeyLifecycle.LockKey;
using ApiKeyManagement.KeyLifecycle.NotifyKeyHolders;
using ApiKeyManagement.KeyLifecycle.Queries;
using ApiKeyManagement.KeyLifecycle.ResumeKey;
using ApiKeyManagement.KeyLifecycle.RevokeKey;
using ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;
using ApiKeyManagement.KeyLifecycle.RotateKey;
using ApiKeyManagement.KeyLifecycle.Scopes;
using ApiKeyManagement.KeyLifecycle.SearchKeys;
using ApiKeyManagement.KeyLifecycle.Settings;
using ApiKeyManagement.KeyLifecycle.SuspendKey;
using ApiKeyManagement.KeyLifecycle.UnlockKey;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.KeyLifecycle;

public static class KeyLifecycleModule
{
    // 只列本 BC 獨有的碼；共用碼由 SharedWeb 內建（ADR-031 §2）。
    private static readonly FailureStatusMap FailureStatuses = new(new Dictionary<string, FailureStatus>
    {
        [SettingsFailureCodes.AuditRetentionShortened] =
            new(StatusCodes.Status409Conflict, "Audit Retention Shortened"),
        [ConsumerValidationFailureCodes.TenantNotFound] = new(StatusCodes.Status404NotFound, "Tenant Not Found"),
        [ConsumerValidationFailureCodes.ConsumerNotFound] = new(StatusCodes.Status404NotFound, "Consumer Not Found"),
        [ConsumerValidationFailureCodes.TenantSuspended] = new(StatusCodes.Status403Forbidden, "Tenant Suspended"),
        [CreateApiKeyFailureCodes.KeyLimitExceeded] = new(StatusCodes.Status409Conflict, "Key Limit Exceeded"),
        [CreateApiKeyFailureCodes.KeyNameDuplicate] = new(StatusCodes.Status409Conflict, "Key Name Duplicate"),
        [CreateApiKeyFailureCodes.ScopeNotFound] = new(StatusCodes.Status422UnprocessableEntity, "Scope Not Found"),
        [CreateApiKeyFailureCodes.ExpiresAtExceedsMax] = new(StatusCodes.Status422UnprocessableEntity, "Expiry Exceeds Maximum"),
        [ResumeKeyFailureCodes.RequiresSecurityAdmin] =
            new(StatusCodes.Status403Forbidden, "Resume Requires Security Admin"),
        [LockKeyFailureCodes.KeyRotating] = new(StatusCodes.Status409Conflict, "Key Rotating"),
        [SuspendKeyFailureCodes.HumanActorRequired] = new(StatusCodes.Status422UnprocessableEntity, "Human Actor Required"),
        [RevokeLeakedKeysFailureCodes.LeakedPrefixAmbiguous] =
            new(StatusCodes.Status409Conflict, "Leaked Prefix Ambiguous"),
        [ApiKeyFailureCodes.AgentSandboxOnly] = new(StatusCodes.Status403Forbidden, "Agent Sandbox Only"),
        [ApiKeyFailureCodes.AgentSignatureKeyOnly] =
            new(StatusCodes.Status403Forbidden, "Agent Signature Key Only"),
        [ApiKeyFailureCodes.SignatureRequiredByScope] =
            new(StatusCodes.Status422UnprocessableEntity, "Signature Required By Scope"),
        [ApiKeyFailureCodes.PublicKeyAlreadyRegistered] =
            new(StatusCodes.Status409Conflict, "Public Key Already Registered"),
        [AccessGrantValidationFailureCodes.GrantNotFound] =
            new(StatusCodes.Status422UnprocessableEntity, "Grant Not Found"),
        [AccessGrantValidationFailureCodes.GrantNotActive] = new(StatusCodes.Status409Conflict, "Grant Not Active"),
        [AccessGrantValidationFailureCodes.ScopeNotGranted] =
            new(StatusCodes.Status422UnprocessableEntity, "Scope Not Granted"),
        [RotateKeyFailureCodes.RotationInProgress] = new(StatusCodes.Status409Conflict, "Rotation In Progress"),
        [RotateKeyFailureCodes.KeyAlreadyExpired] = new(StatusCodes.Status409Conflict, "Key Already Expired"),
    });

    public static IServiceCollection AddKeyLifecycleModule(this IServiceCollection services)
    {
        services.AddSingleton(FailureStatuses);
        services.AddSingleton(KeyLifecycleErrorGuide.Instance);
        services.AddScoped<IKeyStatusQuery, KeyStatusQuery>();
        services.AddScoped<IScopeCatalog, ScopeCatalog>();
        services.AddScoped<KeyGrantGuard>();
        services.AddScoped<CredentialRequirement>();
        services.AddSingleton<SignatureMetrics>();
        services.AddScoped<IGrantedKeyRevoker, GrantedKeyRevoker>();
        services.AddScoped<ICreateApiKeyHandler, CreateApiKeyHandler>();
        services.AddScoped<IRevokeKeyHandler, RevokeKeyHandler>();
        services.AddScoped<IRotateKeyHandler, RotateKeyHandler>();
        services.AddScoped<IRevokeLeakedKeysHandler, RevokeLeakedKeysHandler>();
        services.AddScoped<ISuspendKeyHandler, SuspendKeyHandler>();
        services.AddScoped<IResumeKeyHandler, ResumeKeyHandler>();
        services.AddScoped<ILockKeyHandler, LockKeyHandler>();
        services.AddScoped<IKeyLockService, KeyLockService>();
        services.AddScoped<IUnlockKeyHandler, UnlockKeyHandler>();
        services.AddScoped<ICompleteGracePeriodHandler, CompleteGracePeriodHandler>();
        services.AddScoped<ICompleteGracePeriodScanHandler, CompleteGracePeriodScanHandler>();
        services.AddScoped<IExpireKeyScanHandler, ExpireKeyScanHandler>();
        services.AddScoped<IValidateKeyHandler, ValidateKeyHandler>();
        services.AddScoped<IListKeysHandler, ListKeysHandler>();
        services.AddScoped<IGetKeyHandler, GetKeyHandler>();
        services.AddScoped<IGetPepperUsageHandler, GetPepperUsageHandler>();
        services.AddScoped<IListScopesHandler, ListScopesHandler>();
        services.AddScoped<ISearchKeysHandler, SearchKeysHandler>();
        services.AddScoped<IGetSettingsHandler, GetSettingsHandler>();
        services.AddScoped<IGetKeyPolicyHandler, GetKeyPolicyHandler>();
        services.AddScoped<IKeyNoticeScanHandler, KeyNoticeScanHandler>();
        services.AddScoped<IUpdateSettingsHandler, UpdateSettingsHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapKeyLifecycleEndpoints(this IEndpointRouteBuilder app)
    {
        CreateApiKeyEndpoint.Map(app);
        RevokeKeyEndpoint.Map(app);
        RotateKeyEndpoint.Map(app);
        RevokeLeakedKeysEndpoint.Map(app);
        SuspendKeyEndpoint.Map(app);
        ResumeKeyEndpoint.Map(app);
        LockKeyEndpoint.Map(app);
        UnlockKeyEndpoint.Map(app);
        ValidateKeyEndpoint.Map(app);
        ListKeysEndpoint.Map(app);
        GetKeyEndpoint.Map(app);
        GetPepperUsageEndpoint.Map(app);
        ListScopesEndpoint.Map(app);
        SearchKeysEndpoint.Map(app);
        SettingsEndpoints.Map(app);
        return app;
    }
}
