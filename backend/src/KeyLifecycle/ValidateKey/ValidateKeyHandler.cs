using System.Security.Cryptography;
using System.Text;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>
/// Executes the validation funnel's Layer 1 (format) and Layer 4 (hash-lookup) checks (ADR-029
/// §1: all five layers run inside this system process, not the Gateway — this handler backs the
/// funnel's sole trigger, <c>POST /api/internal/v1/validate-key</c>). The remaining funnel layers
/// (status, IP, scope-insufficient) are separate Wave 8 scenarios still under @ignore — see the
/// DEFERRAL comments below for each guard's future insertion point. No tenantId scoping here
/// (unlike most KeyLifecycle handlers): the request carries none (api-spec.md §4.1 請求欄位表),
/// so the hash lookup is necessarily cross-tenant; tenantId is read off the matched key and
/// returned.
/// </summary>
public class ValidateKeyHandler(
    IApiKeyRepository keyRepository,
    IApiKeyHasher hasher,
    TimeProvider clock
) : IValidateKeyHandler
{
    public async Task<Result<ValidateKeyResponse, Failure>> HandleAsync(
        ValidateKeyCommand command, CancellationToken cancel = default)
    {
        // Layer 1（格式檢查）置於方法最前面：漏斗層序即成本序（design-doc.md §6.2.1），
        // 前綴／長度／checksum 不需 I/O，能在雜湊運算與 DB 往返之前擋掉明顯不合法的輸入。
        if (!ApiKeyFormat.IsWellFormed(command.ApiKey))
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyFormatInvalid);
        }

        // ADR-017 Rule 6(a) 的 KeyHash 唯一索引把等值查找收斂到 DB 層（至多一筆候選），
        // Rule 6(b) 又要求 FixedTimeEquals 恆定時間比較 —— 兩者不是二選一：索引負責「查找
        // 效率」，FixedTimeEquals 負責「相符判定的字面滿足」與防禦深度（即使未來出現繞過索引
        // 查找的呼叫路徑，比對本身仍是恆定時間）。禁止任何地方用 string == 比對雜湊。
        var computedHash = hasher.ComputeHash(command.ApiKey);
        var apiKey = await keyRepository.GetByKeyHashAsync(computedHash, cancel);

        if (apiKey is null ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(apiKey.KeyHash),
                Encoding.UTF8.GetBytes(computedHash)))
        {
            // DEFERRAL: 07_ValidateKey.feature「金鑰雜湊不匹配 — 拒絕驗證」場景（KEY_NOT_FOUND /
            // 401，故意不區分「不存在」與「錯誤」以防列舉）尚未啟用——本分支已可產出正確的
            // errorCode/httpStatusHint wire 形狀（ValidateKeyFailureMapping 已涵蓋 KeyNotFound），
            // 缺的只是該場景本身的紅綠驗證。
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyNotFound);
        }

        // Layer 2（狀態檢查）。層號不等於執行順序：查不到金鑰就無狀態可查，故排在 Layer 4 之後。
        if (apiKey.Status == ApiKeyStatus.Revoked)
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyRevoked);
        }

        // 日期述詞與狀態並列：到期掃描是非同步 job，正確性不得依賴它已經跑過。
        var now = clock.GetUtcNow();
        if (apiKey.Status == ApiKeyStatus.Expired || apiKey.ExpiresAt <= now)
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyExpired);
        }

        // GraceDeadline 為 null 時比較恆為 false，即視為仍在寬限期內。
        if (apiKey.Status == ApiKeyStatus.Rotating && apiKey.GraceDeadline <= now)
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyRevoked);
        }

        if (apiKey.Status is not (ApiKeyStatus.Active or ApiKeyStatus.Rotating))
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyInactive);
        }

        return new ValidateKeyResponse(
            Valid: true,
            KeyId: apiKey.Id,
            TenantId: apiKey.TenantId,
            ConsumerId: apiKey.ConsumerId,
            Environment: apiKey.Environment,
            Scopes: apiKey.Scopes);
    }
}
