using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.TenantManagement.Domain;

/// <param name="Name">Case-insensitive substring of the name.</param>
public sealed record TenantListFilter(TenantStatus? Status, string? Name);

/// <summary>Untracked reads for the query endpoints.</summary>
public interface ITenantReadRepository
{
    Task<PageSlice<Tenant>> ListAsync(
        TenantListFilter filter, PageRequest<string> page, CancellationToken cancel = default);
}
