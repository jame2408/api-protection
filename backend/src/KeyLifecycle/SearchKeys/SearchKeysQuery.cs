using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle.SearchKeys;

public record SearchKeysQuery(KeyListFilter Filter, int? PageSize, string? Cursor);
