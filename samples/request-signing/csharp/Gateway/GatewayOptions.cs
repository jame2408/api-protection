namespace RequestSigning.Gateway;

public sealed class GatewayOptions
{
    /// <summary>本系統的 validate-key 完整網址。</summary>
    public string ValidateKeyUrl { get; set; } = "";

    /// <summary>KeyValidator 角色的 token；用環境變數 Gateway__ServiceToken 給，不要寫進設定檔。</summary>
    public string ServiceToken { get; set; } = "";

    /// <summary>改從檔案讀權杖（每次呼叫重讀），由外部程序在到期前換新；設了就不用 ServiceToken。</summary>
    public string ServiceTokenFile { get; set; } = "";

    /// <summary>使用方看到並簽章的主機名稱（含非預設埠）。固定設定，不取自可偽造的 X-Forwarded-Host。</summary>
    public string PublicAuthority { get; set; } = "";

    public string Upstream { get; set; } = "";

    /// <summary>這個 Gateway 服務的環境：Sandbox 或 Production（區分大小寫）。沒有預設值，不取自使用方的請求。</summary>
    public string Environment { get; set; } = "";

    public int MaxBodyBytes { get; set; } = 1024 * 1024;

    /// <summary>上游路由不分大小寫（ASP.NET Core、IIS 預設如此）時保持 true；只有確定區分大小寫才關閉。</summary>
    public bool CaseInsensitiveUpstream { get; set; } = true;

    public List<GatewayRoute> Routes { get; set; } = [];
}

/// <summary>路徑需要哪個 scope；多條符合時取最長前綴，沒有對到任何一條就拒絕。</summary>
public sealed class GatewayRoute
{
    public string Method { get; set; } = "";

    public string PathPrefix { get; set; } = "";

    public string Scope { get; set; } = "";
}
