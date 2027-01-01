using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.Audit;

// 文件列舉直接取自驗證查詢條件的同一份清單，不另抄一份（ADR-060）。
internal sealed class AuditActionValuesAttribute()
    : AllowedValuesAttribute([.. AuditActions.All.Order(StringComparer.Ordinal)]);

internal sealed class SecurityEventTypeValuesAttribute()
    : AllowedValuesAttribute([.. SecurityEventTypes.All.Order(StringComparer.Ordinal)]);
