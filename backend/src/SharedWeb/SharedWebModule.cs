using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.SharedWeb;

public static class SharedWebModule
{
    public static IServiceCollection AddSharedWeb(this IServiceCollection services)
    {
        services.AddSingleton<FailureStatusRegistry>();
        return services;
    }

    /// <summary>Forces the merge at startup so conflicting registrations fail loudly.</summary>
    public static IServiceProvider ValidateFailureStatusMaps(this IServiceProvider services)
    {
        services.GetRequiredService<FailureStatusRegistry>();
        return services;
    }
}
