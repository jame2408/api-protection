# 規範符合性對照

這份文件回答三個問題：本系統符合哪些資安規範、還差什麼、哪些要求刻意不照做。

> **這是技術對照，不是認證，也不是法律意見。** 是否適用某部法規，由使用本系統的組織請法務或主管機關確認。

- 查核日：2026-12-25。初次查核以 commit `cf37f0b` 為準；ADR-044 至 047 完成後，已逐列重新核對受影響的項目。以閱讀程式與測試為主，沒有在正式環境實測。
- “……” 內是規範原文，其他是摘要。
- 相關文件：[個資清冊](personal-data.md)、[密碼學與金鑰清冊](cryptography.md)。

## 適用範圍

業主於 2026-12-25 裁決，以「非公務機關、不處理信用卡」為前提：

| 規範 | 怎麼看待 |
|:--|:--|
| 台灣個人資料保護法 | **適用**。系統存有人員識別碼、姓名與 IP |
| OAuth、OIDC、JWT、HTTP、TLS 的 RFC | 適用，以現行版本為準 |
| 台灣資通系統防護基準（分級辦法附表十） | 自願對照，目標是「高」級。它只拘束公務機關與特定非公務機關 |
| NIST SP 800 系列、OWASP ASVS 5.0.0、OWASP API Top 10 | 自願採用，作為技術標準 |
| PCI DSS | 只供參考 |
| GDPR | 在歐盟有據點，或處理歐盟境內人員資料時才適用 |
| 歐盟 CRA、NIS2 | 不適用本專案：開源且沒有營利。把它包進商品販售的廠商要自行評估 |

你的組織是公務機關、關鍵基礎設施，或要處理卡片資料時，這個前提不成立，請重新評估標示「自願」與「參考」的規範。

## 還差什麼

| 狀態 | 項目 |
|:--|:--|
| **未排程** | 稽核遭竄改的偵測與告警；安全事件防竄改；定期審查稽核；匯出到外部 SIEM；image 簽章與來源證明；有報告的滲透測試；使用者查看自己的登入；敏感操作前再驗證；由權杖確認是否用了 MFA |
| **組織要做** | MFA 與密碼政策（[SOP-02](../sop/sop-02-identity-provider.md)）；對外 TLS，以及**啟用叢集內加密**（[維運手冊](../operations.md#傳輸加密)）；通報對象與時限（[SOP-09](../sop/sop-09-credential-leak.md#通報與通知時限)）；可容忍的中斷與資料損失時間；靜態加密；告知當事人 |

以附表十來看，本系統離各級還差這些（組織自己要做的不算在內）：

| 級別 | 還差什麼 |
|:--|:--|
| 普 | **取決於部署**：依 SOP-01 啟用 API 內建 HTTPS，或以 service mesh 加密，**而且 PostgreSQL、Redis、RabbitMQ 的連線都用 TLS**，本系統這邊就滿足。任何一段是明文，密碼、金鑰或權杖就會以明文傳輸，不到「普」級。這些設定都只警告、不禁止 |
| 中 | 另差定期審查稽核、安全事件防竄改、軟體完整性驗證 |
| 高 | 另差有報告的滲透測試；靜態加密與流量監控由平台負責 |

## 對照表

**判定**：符合、部分、不符合、外部責任（由 IdP、Gateway、平台或組織負責）、不適用、無法確認。

**後續**：`未排程` 見上一節；`不照做` 的理由見[不照做的項目](#不照做的項目)；`—` 是沒有待辦。

同一個缺口被多份規範提到時合併成一列。63B-4、63C-4 指 NIST SP 800-63B-4、63C-4；AC、AU 等編號屬 NIST SP 800-53；API1 至 API10 屬 OWASP API Top 10。

### 權杖驗證（API）

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| RFC 7519 §6；RFC 8725 §3.1、§3.2；ASVS 9.1.1、9.1.2 | 只收有簽章的權杖，允許的演算法要列白名單 | 符合 | — | `ValidAlgorithms`；`AnUnsignedToken_IsRejected`、`HmacWithThePublicKeyAsSecret_IsRejected`、`OnlyHs256_IsAccepted` | 接 IdP 時只收 RS、PS 系列與 ES384、ES512（不收 ES256，ADR-055）；對稱金鑰模式只收 HS256 |
| RFC 7518 §3.2 | HS256 的金鑰至少 256 bits | 符合 | — | `RequiredConfiguration` 的 `IsKey` | 不足時拒絕啟動 |
| RFC 7519 §4.1.4、§4.1.5 | 檢查到期與生效時間 | 符合 | — | `ValidateLifetime`；`AnExpiredToken_IsRejected` | 時鐘容許 5 分鐘 |
| RFC 7519 §4.1.3；ASVS 9.2.3、10.3.1 | `aud` 不是自己就拒絕 | 部分 | — | `AWrongOrMissingClaim_IsRejected`、`TheAudience_IsCheckedOnlyWhenConfigured` | 接 IdP 時一定檢查。對稱金鑰模式要設 `Jwt:Audience` 才檢查；只有一把金鑰、一個簽發者，風險低 |
| RFC 8414 §3.3；OIDC Discovery §4.3 | IdP metadata 的 issuer 與設定不同時，“the data contained in the response MUST NOT be used” | 符合 | — | `IssuerCheckedMetadata`；`MetadataNamingAnotherIssuer_IsNotUsed` | 不符時不採用金鑰，服務不就緒 |
| RFC 8725 §3.12；ASVS 9.2.2 | 不同用途的 JWT 不能互相冒充 | 符合 | — | `HasAcceptableType`；`TheTypHeader_MustNotNameAnotherKindOfToken` | 標示為其他用途的 `typ` 一律拒絕 |
| RFC 9068 §4 | `typ` 必須是 `at+jwt` | 不適用 | 不照做 | `Jwt:RequireAccessTokenType` | 本系統沒有宣稱採用這個 profile；提供選項 |
| RFC 8725 §3.1 | 一把金鑰只用一種演算法 | 不符合 | 不照做 | `UseIdentityProvider` | 套件不檢查 JWK 的 `alg` |
| RFC 8725 §3.10 | `kid`、`jku` 不能被用來注入或引導連線 | 符合 | — | `OidcSigningKeys` | 金鑰只來自設定的 IdP |
| OIDC Core §10.1.1 | IdP 換簽章金鑰時能跟上 | 符合 | — | `OidcSigningKeys` | 遇到新的 `kid` 會重抓。IdP **撤下**舊金鑰後 API 多久停止接受，則**無法確認**，所以 [SOP-09](../sop/sop-09-credential-leak.md) D 段要求重啟 |
| ASVS 6.3.4 | 不同登入途徑的強度要一致 | 部分 | — | `RequiredConfiguration` 的 `Warnings` | 兩種模式互斥。正式環境用對稱金鑰時沒有 MFA：啟動會警告，不禁止（業主裁決） |
| RFC 9700 §2.3 | 權杖權限最小化 | 部分 | — | `LegacySystemRole`；`A_Machine_Role_Is_Admitted_By_One_Endpoint_Only` | 舊角色 `System` 預設仍收，依 [SOP-03](../sop/sop-03-machine-roles.md) 關閉 |
| RFC 9700 §2.2.1；ASVS 10.3.5 | 權杖綁定持有者（DPoP、mTLS） | 不符合 | 不照做 | ADR-041 | 規範是 SHOULD |

### 登入流程（管理介面）

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| RFC 9700 §2.1、§2.1.1；RFC 7636 §4.2 | 防 CSRF，使用 PKCE S256 | 符合 | — | `beginLogin`、`completeLogin` | `state`、`nonce`、PKCE 都有，只能用一次 |
| RFC 9700 §2.1.2、§2.4 | 不用 implicit；密碼授權 “MUST NOT be used” | 符合 | — | SOP-02 申請單 B 段 | 本系統不用，也要求 IdP 關閉 |
| RFC 9207 §2.4；RFC 9700 §4.11.1 | 核對回應的 `iss`；不能成為任意轉址點 | 符合 | — | `safeReturnPath` | |
| OIDC Core §3.1.3.7 | 檢查 ID token 的 `iss`、`aud`、`exp`、`nonce` | 符合 | — | `completeLogin` | |
| 63C-4（Signed Assertion）；ASVS 6.8.2 | ID token 一定要驗簽 | 符合 | — | `enableNonRepudiationChecks` | 見[衝突 9](#9-id-token-要不要驗簽) |
| RFC 6749 §2.3.1 | client secret 放在 Basic 標頭，不放本文 | 符合 | — | `clientAuthentication` | IdP 只支援放本文時才放本文 |
| RFC 9700 §2.6 | 登入回應不能走明文 | 符合 | — | `transportCheck` | 對外網址是 http 時拒絕啟動。例外是 `NUXT_COOKIE_SECURE=false`，見下一張表「登入後不能退回不安全的傳輸」 |
| ASVS 7.6.2 | 沒有使用者動作不能建立登入 | 符合 | — | `login.get.ts` | 跨站發起的停在登入頁。不送 `Sec-Fetch-Site` 的舊瀏覽器擋不到 |
| ASVS 10.1.1 | 權杖只留在後端 | 符合 | — | `session.ts`；ADR-034 | 瀏覽器只有加密 cookie |
| RFC 9068 §6 | client 不解析 access token | 不符合 | 不照做 | `readToken` | 只用於顯示與登入時限 |
| RFC 9700 §2.5；ASVS 10.4.16 | client 用非對稱金鑰驗證 | 部分 | 未排程 | SOP-02 申請單 C 段 | 系統帳號：SOP 建議優先採用，由 IdP 與呼叫端設定，API 不受影響。管理介面只支援 client secret。規範是 RECOMMENDED；ASVS 列 L3 |

### 工作階段與登出

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| 63B-4 §2.2.3、§5.2；ASVS 7.3.2、7.6.1 | 有絕對時限，並由應用系統確認真的重新驗證過 | 符合 | — | `staleAuthentication`、`sessionLifetime` | 要求 12 小時內在 IdP 真正驗證過（可設 15 分鐘到 24 小時），並自行核對 `auth_time` |
| 63B-4 §2.2.3；ASVS 7.3.1；附表十（中）帳號管理 | 閒置或到期要登出 | 部分 | 不照做 | `sessionLifetime` | 以短效權杖代替閒置計時器。附表十接受 “可使用期限”，所以這一條已符合。見[衝突 4](#4-閒置多久要登出) |
| ASVS 7.1.1 至 7.1.3 | 時限與偏離標準的理由要有文件 | 符合 | — | 本文件；維運手冊「登入時間」 | 不限制同一人同時登入幾處 |
| 63B-4 §5.1.1；ASVS 3.3.1 至 3.3.4 | cookie 要 `Secure`、`HttpOnly`、`SameSite`、`__Host-` | 符合 | — | `cookies.ts` 的 `sessionConfig` | |
| 63B-4 §5.1 | 登入後不能退回不安全的傳輸 | 部分 | — | `transportCheck` | `NUXT_COOKIE_SECURE=false` 會關掉保護，啟動時警告但不禁止 |
| 63B-4 §5.1 | 工作階段 cookie 不該在瀏覽器重開後還在 | 不符合 | 不照做 | `writeParts` | 時限由伺服器檢查 |
| 63B-4 §5.1；ASVS 3.5.1、3.5.3 | 防跨站請求 | 部分 | 不照做 | `origin.ts` | 檢查 `Origin` 與 `Sec-Fetch-Site`，符合 ASVS；63B-4 要求在本文帶識別碼，做法不同 |
| ASVS 7.4.1；63B-4 §5.1 | 登出後不能再用 | 符合 | — | `RevokedTokenRejection`、`RefusedTokens`；`ConsoleLogoutTests` | 所有副本立即生效（ADR-043）。已登出的權杖也不能用來耗掉本人的操作額度（ADR-044） |
| ASVS 7.4.2、7.4.5、8.3.2 | 帳號停用時結束所有登入；管理者能結束某人的登入 | 部分 | — | `SignOutUserHandler`；`RevokedTokenRejection`、`SignOutPolicy` | 管理者能立即結束某人的所有登入（ADR-044）。人員權杖必須帶簽發時間且不超過 365 天，所以紀錄刪除後舊權杖也不會復活。在 IdP 停用帳號或改角色不會自動觸發，要由人員按下，步驟在 SOP-05、SOP-09 |
| ASVS 7.5.2 | 使用者能看到並結束自己的登入 | 不符合 | 未排程 | — | |
| ASVS 7.5.3 | 敏感操作前再驗證一次 | 不符合 | 未排程 | — | ASVS 列 L3 |
| RP-Initiated Logout §2、§3 | 登出時一併結束 IdP 的登入 | 符合 | — | `endIdpSession` | |

### 人員帳號與密碼

本系統不存密碼，由 IdP 負責。[SOP-02](../sop/sop-02-identity-provider.md) 申請單 F 段是交給 IdP 的要求。

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| 63B-4 §2.2；ASVS 6.3.3；附表十（高）識別與鑑別；API2 | 多因素驗證 | 外部責任 | — | SOP-02 | 全部人員都要，列入驗收 |
| ASVS 6.8.4、10.3.4 | 應用系統知道使用者用了多強的驗證 | 不符合 | 未排程 | — | 不檢查 `acr`、`amr`。IdP 漏設 MFA 時本系統不會發現，靠驗收與每季盤點 |
| 63B-4 §3.1.1.2；ASVS 6.2.1 至 6.2.12；附表十（普）身分驗證管理；PCI 8.3.6、8.3.9 | 密碼長度、組成、更換 | 外部責任 | — | SOP-02 | 見[衝突 1](#1-密碼要不要複雜要不要定期換) |
| 63B-4 §3.2.2；附表十（普）身分驗證管理；AC-7；PCI 8.3.4 | 限制連續失敗 | 外部責任 | — | SOP-02 | 見[衝突 3](#3-登入失敗要鎖帳號還是放慢) |
| 附表十（普）識別與鑑別 | “禁止使用者使用共用帳號” | 外部責任 | — | SOP-02 | 每筆操作都記 `sub`，共用帳號會讓紀錄失去意義 |
| 附表十（普）帳號管理 | 建立、停用、閒置與定期審核 | 外部責任 | — | SOP-05、SOP-12 | 離職處理與每季盤點 |
| ASVS 16.3.1；附表十（普）記錄事件 | 登入成功與失敗都留紀錄 | 外部責任 | — | `CONSOLE_LOGIN_SUCCEEDED`、`TOKEN_REJECTED` | 本系統記登入成功與權杖被拒；打錯密碼只有 IdP 知道 |

### 授權與輸入處理

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| API5；ASVS 8.1.1、8.2.1、8.3.1；AC-3、AC-6；附表十最小權限 | 預設拒絕，每個功能檢查角色 | 符合 | — | `EndpointAuthorizationTests`、`MachineRoleTests` | |
| API1；ASVS 8.2.2、8.4.1 | 每筆資料檢查歸屬，隔離租戶 | 符合 | — | `TenantScopeFilter`；`Every_Tenant_Route_Is_Tenant_Scoped` | |
| API3；ASVS 15.3.3 | 只收、只回必要欄位 | 符合 | — | `AuditEventRules` | |
| API4、API6；ASVS 2.4.1；SC-5 | 限制大小、頻率與數量 | 符合 | — | `RequestBodyLimitMiddleware`、`ManagementRateLimiting`、`ValidationLoadShedding` | 限速是每個副本各自計數（ADR-042）；強制登出算較重的操作 |
| API7、API10；ASVS 15.3.2 | 對外連線不任意跟隨轉址，而且要加密 | 部分 | — | `NotificationsModule` | 使用者不能指定網址，也不跟隨轉址。webhook 仍接受 http，啟動時警告 |
| ASVS 1.2.4、1.2.10、2.2.1、2.3.3 | 防注入、防試算表公式、伺服器端驗證、交易 | 符合 | — | `Export_Csv_EscapesQuotesAndNeutralizesFormulas` | |
| API8（傳輸以外）；ASVS 13.4.2、16.5.1 | 安全標頭、不洩漏錯誤細節 | 符合 | — | `security-headers.ts`、`UnhandledExceptionMiddleware` | |
| ASVS 4.1.3、15.3.4 | 使用者不能偽造來源位址 | 符合 | — | `TrustedProxies`；`ForwardedHeadersTests` | 前提是依手冊設定可信代理 |
| ASVS 14.2.1 | 網址不含敏感資料 | 部分 | 未排程 | `SearchSecurityEventsEndpoint` | 金鑰與權杖不在網址；查詢用的識別碼與 IP 會進代理日誌 |
| 附表十遠端存取；NCSC HTTP API §7 | 管理介面限制來源 | 外部責任 | — | 維運手冊「對外入口」 | |

### 請求簽章

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| RFC 9421 §1.4、§2、§2.5 | 定義要簽的內容並重建簽章基底 | 符合 | — | `SignatureProfile`、`SignatureBase`；`Rfc9421Vector_RebuildsTheSameBaseAndVerifies` | 用 RFC 的範例驗證 |
| RFC 9421 §2.3、§3.2、§3.3.4 | 檢查參數、金鑰、演算法與簽章格式 | 符合 | — | `SignaturePublicKey`；`RejectsBadParameters`、`RejectsDerAndWronglySizedSignatures` | 只收 ECDSA P-384 |
| RFC 9421 §7.2.2 | 防重送 | 符合 | — | `SignatureNonceStore`；`ConcurrentReplays_AcceptExactlyOne` | 一次性編號加上 300 秒時限 |
| RFC 9421 §7.2.8；RFC 9530 §2、§5 | 內容雜湊要和實際內容比對 | 符合 | — | `MatchesContentDigest` | Gateway 必須自己計算（SOP-04 步驟 7） |
| RFC 9421 §7.3.6 | 防演算法降級 | 符合 | — | `RejectsAnythingButOneP384PublicKey` | |
| RFC 9421 §7.4.3 | 主機名稱不能取自不可信來源 | 外部責任 | — | `AllowedAuthorities_RejectEveryOtherHost` | Gateway 送固定名稱；API 另有允許清單 |
| RFC 9421 §4 | 標籤只在一邊出現就算錯 | 部分 | 不照做 | `StructuredFields` | 只檢查本系統自己的簽章 |
| RFC 9651 §1.1、§3 | 解析行為與長度下限 | 部分 | 不照做 | `StructuredFields` | 只會多拒絕，不會多放行 |
| FIPS 186-5 §3.3 | 登記公鑰時證明持有私鑰 | 部分 | 不照做 | ADR-037 | 每次驗簽就是證明 |

### HTTP 回應

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| RFC 6750 §3；RFC 9110 §15.5.2 | 401 與權限不足的 403 要帶 `WWW-Authenticate` | 符合 | — | `ApiProblem`、`GatewayApp`；`WithoutABearerToken_TheChallengeNamesTheRealm`、`ARefusedToken_IsInsufficientScope` | 不附失敗細節 |
| RFC 9110 §15.5.2（管理介面） | 同上 | 不符合 | 不照做 | `session.ts` | cookie 登入沒有對應的標準 scheme |
| RFC 9457 §3、§3.1.2 | 錯誤格式一致 | 符合 | — | `ApiProblem` | |
| RFC 9457 §3.1.1 | `type` 網址應該打得開 | 部分 | 未排程 | `TypeBaseUri` | 固定是 `api.example.com`，只當識別字串用 |
| RFC 9110 §10.2.3；RFC 6585 §4 | `Retry-After`、429 | 符合 | — | `ManagementRateLimiting` | |
| RFC 9111 §5.2.2.5；ASVS 14.3.2 | 敏感回應標示不可快取 | 符合 | — | `CorrelationIdMiddleware`；`EveryEndpoint_AnswersNoStore` | |
| RFC 6797 §7.1；ASVS 3.4.1 | HSTS，並含子網域 | 部分 | 不照做 | `transport-headers.ts` | 有 HSTS；是否含子網域由組織決定 |
| RFC 9116 | `security.txt` | 不適用 | 不照做 | `SECURITY.md` | 由部署的組織提供 |

### 傳輸加密對照

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| ASVS 12.3.1、12.3.3；API8；SC-8；RFC 6750 §5.3；附表十（普）身分驗證管理；NCSC HTTP API §3 | 內部連線也要加密；“身分驗證相關資訊不以明文傳輸” | 部分 | — | `deploy/k8s/components/api-tls`；`ListensOnHttps`、`transportCheck` | API 可直接提供 HTTPS，SOP-01 預設啟用；也可以改用 service mesh。**兩者都不做時是明文，只警告、不禁止**（ADR-047）。附表十「高」的傳輸加密另有例外：“但傳輸過程中有替代之實體保護措施者，不在此限”，是否適用由機關認定 |
| RFC 9325 §3.1.1、§4.1；RFC 10015；RFC 9421 §7.1.2 | TLS 1.2 以上，不用過時套件 | 符合（內建 HTTPS）／外部責任（對外入口） | — | `TlsPolicy`、`TlsPolicyTests`；`verify-local.sh` 的 `check_api_tls`；維運手冊「傳輸加密」 | API 內建 HTTPS 只開 TLS 1.2 與 1.3；1.2 只收 ECDHE 加 AES-GCM 或 ChaCha20-Poly1305，叢集驗證腳本實際連線確認 TLS 1.1、CBC 與 RSA 金鑰交換都被拒。對外入口由平台與 Gateway 團隊設定，手冊列出套件與檢查方式 |
| ASVS 4.1.2 | 只有給人用的網站才把 http 轉到 https | 外部責任 | — | 維運手冊「傳輸加密」 | API 網域直接拒絕 http |
| ASVS 12.3.2 | 確認連到的是對的伺服器 | 部分 | — | `RequiredConfiguration` 的 `Warnings` | PostgreSQL 連線不驗憑證時警告，不禁止；手冊的資料庫指令都會驗證伺服器 |

### 密碼學與金鑰

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| 63B-4 §3.1.2.2；ASVS 6.5.2、11.5.1 | 高熵祕密以核可的雜湊保存 | 符合 | — | `HmacApiKeyHasher` | 見[衝突 5](#5-金鑰雜湊要不要刻意放慢) |
| ASVS 11.2.3 | 至少 128 bits 強度 | 符合 | — | `GenerateKeyMaterial`；`ApiKeyFormatTests` | 隨機段 160 bits；保存的末四碼會洩漏 16 bits，仍有 144 bits（ADR-047） |
| FIPS 180-4、186-5、198-1；SP 800-131A r2、800-186 | 使用核可的演算法並檢查公鑰 | 符合 | — | `SignaturePublicKey` | |
| ASVS 11.2.4 | 以固定時間比較 | 符合 | — | `MatchesHash` | |
| SP 800-57 §5.3.6 | 認證金鑰使用不超過 1 至 2 年 | 符合 | — | `MaxKeyValidityDaysProduction`；`EXPIRES_AT_EXCEEDS_MAX` | 上限可由平台設定，最長 365 天；輪替不延長 |
| SP 800-57 §5.3.6、§5.5.2；ASVS 11.2.2 | 伺服器金鑰也要能更換 | 符合 | — | `PreviousPepper`、`GetPepperUsageHandler`；`PepperRotationTests`；SOP-05 | 可以逐步更換，建議每兩年。舊金鑰不會自動轉換，要由使用方換過（ADR-047） |
| ASVS 11.1.1、11.1.2 | 有金鑰管理政策與清冊 | 符合 | — | [cryptography.md](cryptography.md) | |
| ASVS 11.1.4；NIST IR 8547 | 後量子遷移計畫 | 符合 | — | [cryptography.md](cryptography.md#後量子時程) | 有計畫，尚未實作 |
| ASVS 11.3.2、11.3.3 | 加密要能發現竄改 | 符合 | — | `cookies.ts` | |
| ASVS 11.4.4；SP 800-132 §5.2 | 由密碼產生金鑰時要多次運算 | 部分 | 未排程 | `cookies.ts` | 套件只做 1 次。依 SOP-05 用隨機值就不受影響；不要自己想一句話當密碼 |
| ASVS 13.3.4；附表十（高）傳輸 | 機密定期更換 | 部分 | — | SOP-05、[cryptography.md](cryptography.md) | 有換法與建議週期，正式週期由資安負責人決定 |
| SP 800-90A | 亂數來自核可的產生器 | 無法確認 | — | `RandomNumberGenerator` | 是密碼學安全亂數，但沒有確認 image 內 OpenSSL 的 FIPS 140 驗證。要宣稱 FIPS 合規時才需要 |

### 稽核、日誌與監控

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| AU-2、AU-3、AU-12；ASVS 16.3.2；附表十（普）記錄事件 | 記下誰、何時、從哪裡、做了什麼 | 符合 | — | `AuditEntry`、`SecurityEventRecord`；`EveryDomainEventType_IsMappedOrExplicitlyNotAudited` | |
| PCI 10.2.1.3；個資法施行細則 §12 | 看過稽核也要留紀錄 | 符合 | — | `AuditAccessEvents`；`AuditAccessEventTests` | 記為安全事件 `AUDIT_ACCESSED`。這是**盡力而為**的紀錄：緩衝區滿或資料庫寫不進去時會丟棄（指標 `apikeymgmt.security_events.dropped` 會增加），不具稽核等級的保證 |
| AU-5；附表十（高）日誌處理失效；PCI 10.7.2 | 稽核寫不進去時通知人 | 符合 | — | `OutboxStatistics`；`ApiKeyMgmtOutboxStuck`、`ApiKeyMgmtOutboxAbandoned`、`ApiKeyMgmtDeadLetterQueueNotEmpty` | 要依 SOP-07 匯入規則並抓取 RabbitMQ 指標才會通知 |
| 附表十（普）記錄事件；PCI 10.5.1 | “保留日誌至少六個月” | 符合 | — | `PlatformSettings` | 稽核預設 1095 天、最短 365；安全事件預設 365 天，可調低到 7 天，調低就不符合 |
| AU-9；附表十（中）日誌保護；ASVS 16.4.2 | 日誌不能被竄改 | 部分 | 未排程 | `purge_audit_entries`；`AuditStorageTests`、`AuditPurgeTests` | 執行期帳號改不了稽核，也刪不掉一年內的；刪到設定期限以內的滿一年紀錄會被發現並通知（`AuditPurgeReview`）。API 用擁有者帳號連線時啟動會警告。資料庫擁有者仍可停用保護而且不會告警；安全事件沒有保護（ADR-046） |
| 附表十（普）日誌內容；ASVS 16.2.2、16.2.4、16.4.1 | 應用程式日誌格式一致、含 UTC 時間、防注入 | 符合 | — | `AddJsonConsole`、`jsonConsole`；`ConsoleLogFormatTests` | 正式環境一行一筆 JSON，時間為 UTC |
| AU-8；附表十時戳及校時 | 使用 UTC，主機校時 | 符合 | — | `RecordAuditEntryHandler` | 主機校時是平台責任，已列入上線檢查表 |
| AU-6；附表十（中）記錄事件 | 定期審查日誌 | 部分 | 未排程 | SOP-12 | 有定期看安全事件，沒有定期看稽核 |
| ASVS 16.4.3 | 日誌送到另一個系統 | 部分 | 未排程 | SOP-06 | 靠異地備份與人工匯出。PRD R-AUD-01 要求的 SIEM 匯出沒有實作 |
| ASVS 16.2.5 | 日誌不含機密 | 符合 | — | `TheUrl_NeverReachesTheLog` | |
| SI-4；附表十系統監控 | 偵測攻擊並通知 | 符合 | — | `EvaluateSecurityAlertsHandler`；`REVOKED_TOKEN_USED` | 五種告警 |

### 個人資料

細節見[個資清冊](personal-data.md)。

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| 個資法 §11 第 3 項；GDPR 5(1)(e)、25(2)；AU-11 | 目的消失或期限屆滿要刪除 | 部分 | 未排程 | `purge_audit_entries`、`DataRetention` | 稽核、安全事件、告警、鎖定要求與匯出紀錄都有期限並自動刪除。還沒有期限的：未結案的警報、業務資料的自由文字欄位。見[衝突 2](#2-稽核要留多久能不能刪) |
| 個資法 §5；GDPR 5(1)(c)；AU-3(3) | 只收必要的資料 | 部分 | — | `ActorName` | 保留姓名是刻意的：部分 IdP 的識別碼看不出是誰，沒有姓名會難以追查。姓名隨稽核到期刪除 |
| 個資法施行細則 §12；GDPR 5(2) | 知道自己存了哪些個資 | 符合 | — | 個資清冊 | |
| ASVS 14.1.1 | 敏感資料要分級 | 部分 | 未排程 | 個資清冊、密碼學清冊 | 有清冊，沒有保護等級 |
| 個資法施行細則 §12 | 個資風險評估 | 外部責任 | — | 個資清冊 | 由使用組織依清冊評估 |
| 個資法 §8、§10、§13；GDPR 17 | 告知；答覆查詢與刪除請求 | 外部責任 | — | 個資清冊 | 清冊有處理步驟 |
| 個資法施行細則 §8 | 監督受託者 | 外部責任 | — | 個資清冊 | webhook 會把 IP 與識別碼送給接收端 |
| 個資法 §12；GDPR 33、34；通報辦法 §6、§11 | 外洩時通知與通報 | 外部責任 | — | SOP-09 | 適用對象與時限見該份的對照表 |

### 供應鏈、開發與備份

| 條號 | 要求 | 判定 | 後續 | 證據 | 說明 |
|:--|:--|:--|:--|:--|:--|
| ASVS 15.1.2；CM-8；SSDF PS.3.2；附表十（普）獲得程序 | 元件清單（SBOM） | 符合 | — | `security-scan.yml` | 每週從 `main` 產出三個 image 的 CycloneDX 清單。它描述的是當時的 `main`，不是你部署的版本 |
| ASVS 15.2.4；SSDF PW.4 | 鎖定相依套件與工具 image | 符合 | — | `packages.lock.json`、`package-lock.json`、兩個 `Dockerfile`、`dependabot.yml`、`backup.sh` | CI 與 image 建置只接受一致的鎖定檔。建置用的 base image、備份還原與弱點掃描用的 image 都固定 digest；安全更新因此靠 Dependabot 開 PR 與每週掃描提醒，由人合併；備份還原與弱點掃描用的 image 不在 Dependabot 範圍，要手動更新。本機開發用的 compose 沒有固定 |
| RA-5、SI-2；附表十漏洞修復；PCI 6.3.3 | 掃描並追蹤弱點 | 部分 | — | `security-scan.yml`；SOP-12 | 每週掃描 `main`，有修補的 HIGH 以上會失敗；其餘列在清單，每月看一次。升版 PR 合併前也掃。不掃實際部署的版本 |
| SR-4；SSDF PS.2.1；附表十（中）軟體完整性 | image 簽章與來源證明 | 不符合 | 未排程 | — | 部署時以 digest 指定，可防止內容被換掉 |
| 附表十（高）開發階段；SSDF PW.7 | 源碼掃描 | 符合 | — | `code-scanning.yml`、`deploy-scan.sh`、ADR-049 | CodeQL 掃 C#、TypeScript 與 workflow；部署設定另以 Trivy、zizmor 檢查。CodeQL 的發現只列出、不阻擋推送或合併，靠 SOP-12 每週檢視與處理 |
| 附表十（高）測試階段 | 滲透測試 | 無法確認 | 未排程 | ADR-039 | 做過內部攻擊測試，沒有正式報告 |
| SSDF RV.1.3 | 弱點回報管道 | 符合 | — | `SECURITY.md` | |
| CP-4、CP-9；GDPR 32(1)(c)、(d)；附表十資料備份 | 備份、異地存放、還原演練 | 符合 | — | SOP-06、`restore-drill.yml` | 備份檔本身不加密，存放處要加密 |
| 附表十（普）資料備份、系統備援 | 訂定可容忍的資料損失與中斷時間 | 外部責任 | — | SOP-06 | 組織填寫 |
| SC-28；附表十（高）資料儲存 | 靜態資料加密 | 外部責任 | — | 維運手冊「正式環境的安全設定」 | 資料庫磁碟、叢集 Secret、備份存放處由平台加密 |
| SC-7(5) | 網路預設拒絕 | 部分 | — | `networkpolicy.yaml` | API 對外連線沒有限制，手冊已寫明 |

## 規範互相衝突時怎麼選

### 1. 密碼要不要複雜、要不要定期換

| 主張 | 原文 | 拘束誰 |
|:--|:--|:--|
| 要複雜、有效期 | 附表十（2026-01-07 版）：“應強制最低密碼複雜度”、“依機關密碼效期規定變更密碼” | 受資通安全管理法拘束的機關 |
| 90 天更換 | PCI DSS 8.3.9：“changed at least once every 90 days”。只管單因素登入，**使用 MFA 時不適用**（FAQ 1590） | 處理卡片資料者 |
| 禁止強制組合、禁止定期換 | 63B-4 §3.1.1.2：“SHALL NOT impose other composition rules”、“SHALL NOT require subscribers to change passwords periodically” | 美國聯邦機關；其他人自願採用 |
| 同上 | ASVS 6.2.10；英國 NCSC：“Regular password changing harms rather than improves security”；日本總務省：“定期的な変更は不要” | 自願採用 |

**為什麼**：強迫更換時，人會選較弱、和舊密碼相近的新密碼。一份分析 7,700 多個帳號的研究（Zhang 等人，CCS 2010），用舊密碼就能離線推出約四成的新密碼。

**本專案立場**：採 NIST。全部人員 MFA、密碼夠長、比對外洩清單、不強制組合、**不定期更換，但有外洩跡象時立刻更換**。受附表十拘束的機關用 SOP-02 的替代填法。

### 2. 稽核要留多久、能不能刪

| 主張 | 原文 |
|:--|:--|
| 至少留一段時間 | 附表十：“保留日誌至少六個月”；PCI DSS 10.5.1：“at least 12 months”；數位經濟產業個資辦法 §16：“至少五年” |
| 到期要刪 | 個資法 §11：“特定目的消失或期限屆滿時，應主動或依當事人之請求，刪除”；GDPR 5(1)(e)：“no longer than is necessary” |

沒有任何一份規範要求永久保存。期限內可以拒絕刪除：個資法施行細則 §21 承認 “有法令規定或契約約定之保存期限”。

**本專案立場**：訂期限，預設 3 年、最短 1 年，到期自動刪除並留下刪除紀錄（ADR-046）。期限內仍不可竄改。需要留五年的行業自行調高。

### 3. 登入失敗要鎖帳號還是放慢

| 主張 | 原文 |
|:--|:--|
| 鎖定 | 附表十：失敗五次後 “至少十五分鐘內不允許該帳號繼續嘗試登入”；PCI DSS 8.3.4：“not more than 10 attempts”，至少 30 分鐘 |
| 放慢 | 63B-4 §3.2.2：上限 “no more than 100”，可逐次延長等待；英國 NCSC：“Throttling is preferred” |

固定次數就鎖定，等於讓任何知道帳號的人都能把管理員鎖在外面，而且可能就在處理外洩的當下。

**本專案立場**：IdP 採逐次延長等待，加上 MFA 與緊急管理帳號。附表十也容許 “使用機關自建之失敗驗證機制”。同樣的道理，本系統對猜測金鑰只告警，不自動封鎖。

### 4. 閒置多久要登出

| 規範 | 數字 |
|:--|:--|
| PCI DSS 8.2.8 | 閒置 15 分鐘 |
| 63B-4 的 AAL2 | 閒置 1 小時、總長 24 小時，都是 SHOULD |
| 63B-4 的 AAL3 | 閒置 15 分鐘（SHOULD）、總長 12 小時（SHALL） |
| 附表十（中） | 機關自訂 “閒置時間或可使用期限” |

**本專案立場**：不另做閒置計時器，用權杖效期代替。效期 15 分鐘，就保證閒置不會超過 15 分鐘。建議 15 至 30 分鐘、最長 1 小時；要對應 PCI 時設 15 分鐘。IdP 自己的登入時限要一起設定，否則權杖到期後不必輸入任何東西就會換新。

### 5. 金鑰雜湊要不要刻意放慢

63B-4 §3.1.1.2 要求密碼用 “a suitable password hashing scheme”；同一份 §3.1.2.2 對高熵祕密只要求 “hashed form using an approved hashing function”。兩者對象不同：前者防止有人逐一猜人選的密碼，後者是機器產生的隨機值，本來就猜不完。

**本專案立場**：API 金鑰用 HMAC-SHA256 加 pepper（ADR-017），比標準要求的一般雜湊更嚴。

### 6. 金鑰要不要定期輪替

SP 800-57 §5.3.6 建議認證金鑰使用 “no more than one or two years”；密碼標準卻禁止定期更換。兩者沒有矛盾：反對更換的理由是「人會選相近的密碼」，隨機金鑰沒有這個問題。

**本專案立場**：API 金鑰一定要有到期日，上限可由平台設定，預設正式環境 180 天、`Sandbox` 90 天，到期前通知（ADR-044、063）。PRD 原本的「每 90 天強制輪替」已取消：現行標準沒有這個要求，太常更換也會增加分送時外洩的機會。有外洩跡象時立即撤銷。

### 7. P-256 仍獲 FIPS 核可，OWASP 與瀏覽器已停止建議

FIPS 186-5 核可 ECDSA P-256。OWASP Cheat Sheet 自 2026 年 12 月起不建議使用；Chrome、Edge 自 2027-03-15 起不信任使用 P-256 金鑰的 CA。P-256 已被破解沒有公開證明。

**本專案立場**：停用 P-256，請求簽章改用 P-384，屬預防措施（[ADR-055](../adr/adr-055-retire-p256-use-p384.md)）。P-384 同樣擋不住量子電腦，時程見[密碼學清冊](cryptography.md#後量子時程)。

### 8. TLS 1.2 還能不能用

RFC 9325 要求必須支援 TLS 1.2；RFC 9852（2026-07）要求**新協定**預設用 1.3；RFC 10015（2026-07）禁止在 1.2 使用 DHE 與 RSA 金鑰交換。

**本專案立場**：1.2 以上、優先 1.3，1.2 只開 ECDHE 加 AEAD 的套件。三份都滿足。

### 9. ID token 要不要驗簽

OIDC Core §3.1.3.7 允許直接向 IdP 取得時，以 TLS 驗證 “in place of checking the token signature”；63C-4 與 ASVS 6.8.2 要求一律驗簽。

**本專案立場**：驗簽（ADR-045）。成本只有第一次登入多抓一次公鑰。

## 不照做的項目

| 要求 | 為什麼不照做 |
|:--|:--|
| 強制密碼複雜度、90 天更換 | 現行 NIST 與 ASVS 明文禁止（衝突 1）。受法規拘束者用 SOP-02 的替代填法 |
| 驗證失敗就鎖來源或金鑰 | 會讓攻擊者能阻斷正常使用者（衝突 3）。改以告警通知人處理 |
| 閒置計時器 | 短效權杖效果相同或更嚴（衝突 4） |
| 應要求立即刪除期限內的稽核 | 稽核用來查明安全事件，施行細則 §21 允許在保存期限內拒絕，但要附理由回覆 |
| 只收 `typ` 為 `at+jwt` 的權杖 | 許多 IdP 不發，會擋掉合法部署。已改為拒絕其他用途的 `typ`，並提供只收 `at+jwt` 的選項 |
| 一把 IdP 金鑰只准一種演算法 | 沒有私鑰就無法利用；自己改寫挑選金鑰的邏輯，風險更高 |
| 權杖綁定持有者（DPoP、mTLS） | 規範是 SHOULD，需要 IdP 與 Gateway 一起支援。以短效權杖、強制登出與加密傳輸降低風險 |
| 管理介面不解析 access token | 介面與 API 是同一個產品，解析只為了顯示與時限；授權仍由 API 判定 |
| 管理介面的 401 帶 `WWW-Authenticate` | cookie 登入沒有標準 scheme，亂送會讓瀏覽器跳出帳密視窗 |
| CSRF 權杖 | 已檢查 `Origin` 與 `Sec-Fetch-Site`，並用 `SameSite=Strict`，達到同樣目的 |
| 工作階段 cookie 不設到期時間 | 同一份 63B-4 的 §5.1.1 又建議要設。真正的時限在伺服器端檢查 |
| 內建 `security.txt` | 它代表網域的擁有者，應由部署的組織放 |
| HSTS 預設包含子網域 | 會影響組織同網域的其他網站，由組織決定 |
| RFC 9651 的重複鍵覆蓋、長度下限 | RFC 9421 要求標籤唯一，覆蓋會讓 Gateway 與本系統解讀不同；較短的長度上限用來防資源耗盡 |
| 因其他應用的簽章有誤而拒絕請求 | 旁人附加一個壞簽章就能阻斷合法請求 |
| 登記公鑰時證明持有私鑰 | 沒有私鑰就通不過任何一次驗簽，登記別人的公鑰得不到好處 |

## 查了哪些文件

| 類別 | 文件與版本 |
|:--|:--|
| 權杖與登入 | RFC 6749、6750、7009、7515、7518、7519、7636、7662、8414、8725、9068、9207、9700；OpenID Connect Core 1.0（errata 2）、Discovery 1.0、RP-Initiated Logout 1.0 |
| HTTP、簽章、TLS | RFC 6265、6585、6797、8941、9110、9111、9116、9325、9421、9457、9530、9651、9852（2026-07）、10015（2026-07） |
| 尚未成為 RFC，只供參考 | `draft-ietf-httpbis-rfc6265bis-22`、`draft-ietf-oauth-rfc8725bis-10` |
| NIST | FIPS 180-4、186-5、198-1、204；SP 800-53 r5（5.2.0）、57 Part 1 r5、63B-4 與 63C-4（2025-07）、90A r1、92、107 r1、131A r2、132、186、218（SSDF 1.1）；IR 8547（2026-10） |
| OWASP | ASVS 5.0.0（2025-05-30）、API Security Top 10 2023；Cheat Sheet Series 的 JSON Web Token、Post-Quantum Cryptography（2026-12） |
| 台灣 | 資通安全管理法（2025-12-01 施行）與施行細則；責任等級分級辦法附表十（2026-01-07）；資通安全事件通報應變及演練辦法（2026-01-05），表中簡稱「通報辦法」；個人資料保護法現行條文與施行細則；數位經濟相關產業個人資料檔案安全維護管理辦法（2023-10-12） |
| 歐盟 | GDPR、CRA（2024/2847）、NIS2（2022/2555） |
| 其他 | 英國 NCSC 的密碼與 HTTP API 指引、日本總務省密碼指引、新加坡 CCoP 2026 |

- **個資法 2025-11-11 修正的外洩通報條文（§12、§20-1）在查核日尚未施行**，施行後要更新 SOP-09。
- PCI DSS v4.0.1 原文未取得，引用的是同機構的 SAQ D v4.0。ISO/IEC 27001、27002:2022 是付費文件，沒有取得，因此不下判定。

## 維護

- 完成標示 `未排程` 的項目時，在同一次變更裡更新它的判定與證據，並從「還差什麼」移除。
- 每年，或上列規範改版、新法施行時，重新查核一次。
