using ApiKeyManagement.SharedWeb;
using static ApiKeyManagement.SharedWeb.RetryAdvice;

namespace ApiKeyManagement.TenantManagement;

internal static class TenantManagementErrorGuide
{
    public static readonly ErrorGuide Instance = new(new Dictionary<string, ErrorExplanation>
    {
        [TenantManagementFailureCodes.TenantNameDuplicate] = new(FixInput,
            "已有同名租戶。",
            "換一個名稱，或沿用既有租戶。"),
        [TenantManagementFailureCodes.ConsumerNameDuplicate] = new(FixInput,
            "這個租戶已有同名 Consumer。",
            "換一個名稱，或沿用既有 Consumer。"),
        [TenantManagementFailureCodes.ValidationErrorDescriptionRequired] = new(FixInput,
            "更新時缺 `description`。",
            "帶上目前或新的說明；清空送空字串。"),
        [TenantManagementFailureCodes.ValidationErrorDescriptionTooLong] = new(FixInput,
            "`description` 超過 1000 字元。",
            "縮短說明。"),
    });
}
