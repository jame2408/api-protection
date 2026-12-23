using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle.ListKeys;

public record ListKeysQuery(KeyListFilter Filter, int? PageSize, string? Cursor);
