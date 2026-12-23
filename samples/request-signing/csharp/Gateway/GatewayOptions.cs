namespace RequestSigning.Gateway;

public sealed class GatewayOptions
{
    /// <summary>本系統的 validate-key 完整網址。</summary>
    public string ValidateKeyUrl { get; set; } = "";

    /// <summary>System 角色的 token；用環境變數 Gateway__ServiceToken 給，不要寫進設定檔。</summary>
    public string ServiceToken { get; set; } = "";

    /// <summary>使用方看到並簽章的主機名稱（含非預設埠）。固定設定，不取自可偽造的 X-Forwarded-Host。</summary>
    public string PublicAuthority { get; set; } = "";

    public string Upstream { get; set; } = "";

    public int MaxBodyBytes { get; set; } = 1024 * 1024;

    public List<GatewayRoute> Routes { get; set; } = [];
}

/// <summary>路徑需要哪個 scope；沒有對到任何一條就拒絕。</summary>
public sealed class GatewayRoute
{
    public string Method { get; set; } = "";

    public string PathPrefix { get; set; } = "";

    public string Scope { get; set; } = "";
}
