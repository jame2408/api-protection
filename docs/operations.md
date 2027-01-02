# 維運手冊

本手冊是參考資料。要照步驟執行時看[標準作業程序](sop/README.md)，那裡也有上線檢查表。

## 部署形態（ADR-034）

API、管理介面、migration 各是一個 image；PostgreSQL、RabbitMQ、Redis 視為外部服務。

- migration 以獨立的 Job 用資料表擁有者帳號執行，API 啟動時不遷移，執行期帳號不需要 DDL 權限。
- 機密只以 Secret 名稱引用，清單與 image 不含任何值。
- `/api/internal/*` 與 `/internal/*` 只供叢集內部呼叫（Gateway、內部自動化），**不得經由 Ingress 對外**。
  對外開放 API 時，Ingress 只放行 `/api/v1/`，並在 Ingress controller 的 Pod 加上 `apikeymgmt/api-client: "true"`，否則
  NetworkPolicy 會擋下它。
- `/health/live` 只代表行程存活；`/health/ready` 檢查資料庫，OIDC 模式另要求已取得過一次 IdP 簽章金鑰。RabbitMQ 或
  Redis 故障時驗證仍能服務，所以不影響 ready。兩者匿名，回應只有狀態字樣。

## Image

建置脈絡：後端是 repo 根目錄，管理介面是 `frontend/`。

```bash
docker build -f backend/Dockerfile --target api        -t <registry>/apikeymgmt/api:<版本> .
docker build -f backend/Dockerfile --target migrations -t <registry>/apikeymgmt/migrations:<版本> .
docker build -t <registry>/apikeymgmt/web:<版本> frontend
```

全部以非 root 執行、可用唯讀根檔案系統（需可寫的 `/tmp`）。API 聽 8080，管理介面聽 3000（健康檢查
`/api/health`）。

base image 的版本與 digest 都固定在各 Dockerfile。**固定 digest 之後，安全更新不會自動進來**：同一個 tag 重新發佈了修正，重建也拿不到。
Dependabot（`.github/dependabot.yml`）每週一檢查 base image、.NET SDK、套件與 GitHub Actions，有新版就開 PR；**不會自動合併**，處理方式見 [SOP-12](sop/sop-12-routine-maintenance.md#處理升版-pr)。同一個 tag 只換了 digest 時不保證會開 PR，仍以每週掃描為準。
`.github/workflows/security-scan.yml` 每週檢查套件與三個 image 的已知弱點，失敗時升級對應的套件或 base image，所以那個結果一定要有人看（[SOP-12](sop/sop-12-routine-maintenance.md) 第 5 項）。

手動更新 base image（等不及 Dependabot，或要換大版本時）：

1. 選好新的 tag，查它的 digest：`docker buildx imagetools inspect <image>:<tag>`，取**最上面**的 `Digest`（多架構的索引），不是下面單一平台的。
2. tag 與 digest 一起改。後端在 `backend/Dockerfile` 最前面的兩個 `FROM`，SDK 要和 `global.json`、`perf/*/Dockerfile` 一致（不一致時 `scripts/ci-checks.sh` 會失敗）；前端在 `frontend/Dockerfile`，
   **兩個 `FROM` 都要換**，並和 `.nvmrc` 一致。只改 tag 沒有作用，實際以 digest 為準。
3. 重新建置三個 image，手動執行一次 `Security scan` 確認轉綠，再依 [SOP-10](sop/sop-10-upgrade-and-rollback.md) 部署。

正式環境以 digest 指定 image（`deploy/k8s/overlays/example/kustomization.yaml` 有寫法）：tag 可以被改指到別的內容。

本機試跑整套（開發用密碼與金鑰）：`docker compose --profile app up -d --build`，管理介面在
`http://localhost:3000`，API 在 `http://localhost:8080`。

## 機密

`deploy/k8s` 只引用 Secret 名稱與鍵名，部署前自行建立（建議用外部機密管理工具同步；下列指令僅示意，
值不要寫進版本庫或 shell 歷史）。

| Secret | 鍵 | 內容 |
|:-------|:---|:-----|
| `apikeymgmt-api` | `ConnectionStrings__Default` | 執行期帳號的連線字串 |
| | `Redis__ConnectionString` | 含密碼 |
| | `RabbitMq__Host` | 含密碼的 amqp URI |
| | `ApiKeyHashing__Pepper` | `openssl rand -base64 32` |
| | `ApiKeyHashing__PreviousPepper` | 只在更換 pepper 期間設定，換完移除；設著的時候啟動會警告 |
| | `Jwt__SigningKey` | 與 token 簽發端一致；接 IdP（OIDC）時**不要建立**這個鍵 |
| | `Notifications__WebhookUrl` | 選填 |
| `apikeymgmt-migration` | `ConnectionStrings__Default` | 資料表擁有者帳號的連線字串 |
| `apikeymgmt-web` | `NUXT_SESSION_PASSWORD` | 至少 32 字元，加密 session cookie |
| | `NUXT_OIDC_CLIENT_SECRET` | 只在 OIDC 模式 |
| `apikeymgmt-api-tls` | `tls.crt`、`tls.key` | API 在叢集內的憑證，啟用內建 HTTPS 時需要，見「API 內建 HTTPS」 |

```bash
kubectl -n apikeymgmt create secret generic apikeymgmt-api --from-env-file=<不入版控的檔案>
```

- **`ApiKeyHashing__Pepper` 不能直接換掉**：直接換會讓所有已發出的 Bearer 金鑰立刻驗證不過。要換就依 [SOP-05](sop/sop-05-secrets-and-pepper.md)，更換期間同時設定
  `ApiKeyHashing__PreviousPepper`。要另外備份，而且不要和資料庫備份放在一起：pepper 的作用就是讓只拿到資料庫的人無法驗證猜到的金鑰。簽章金鑰不使用 pepper。
- `Jwt__SigningKey` 以 `openssl rand -base64 32` 產生。持有它的人可以簽出任何角色的 token，正式環境建議改接 IdP，
  API 就只需要 IdP 的公開金鑰。
- 版本庫裡的開發用機密是公開的，非 Development 環境用到它們時，API 與管理介面都拒絕啟動。
  `Security__AllowDevelopmentSecrets`、`NUXT_ALLOW_DEVELOPMENT_SECRETS` 只供本機 compose 放行，部署環境不要設。
- 更換 `Jwt__SigningKey` 會讓既有 token 失效；更換 `NUXT_SESSION_PASSWORD` 會讓使用者重新登入。
- Secret 與 ConfigMap 改值後，都要 `kubectl rollout restart deployment/<名稱>` 才會生效。

## 部署順序

`deploy/k8s/overlays/example` 是起點：複製後改 registry、版本、scope。`NetworkPolicy` 讓 API 只收管理介面，
以及帶 `apikeymgmt/api-client: "true"` 的 Pod；呼叫 validate-key 的 Gateway 要加這個 label。Ingress 與憑證
不在清單內。

叢集的前提：

- Kubernetes 1.30 以上。兩個 Deployment 以 `preStop.sleep` 等 Service 移除端點後才結束行程；沒有它，滾動更新期間會有
  連線被拒。
- CNI 要真的執行 NetworkPolicy，而且在 Pod 汰換期間不丟新連線。kind 內建的 kindnet 在實測中每次滾動更新都有少量
  連線逾時（拿掉 NetworkPolicy 即消失），Calico 沒有。換 CNI 後用下面的「本機叢集驗證」作法量一次。
- 使用 OIDC 登入時，管理介面與 API 都要能以 https 連到 IdP。API 沒有 egress 限制；管理介面的 base egress
  只放行 API 與 DNS，要在 overlay 加 `components: [../../components/oidc]`（所需設定鍵列在該目錄的
  `kustomization.yaml`）。

  該 component 預設放行任何目的地的 443。收斂到 IdP 的實際網段（向 IdP 維運者取得；用網域解析出的位址可能
  會變）：在 overlay 加下面的 patch。叢集內的 IdP 改用 `namespaceSelector`／`podSelector`，埠填 Pod 實際監聽的
  埠而非 Service 埠。

  ```yaml
  apiVersion: networking.k8s.io/v1
  kind: NetworkPolicy
  metadata:
    name: apikeymgmt-web-egress-idp
  spec:
    egress:
      - to:
          - ipBlock:
              cidr: 203.0.113.0/24
        ports:
          - protocol: TCP
            port: 443
  ```

base 不限制誰能連管理介面。要只收 Ingress controller 的連線，在 overlay 加
`components: [../../components/web-ingress]`，並**先**在 controller 所在的 namespace 加標籤（見「[NetworkPolicy](#networkpolicy)」），否則管理介面會連不上。以 `hostNetwork` 執行的 controller 不屬於任何 namespace selector，要改用 `ipBlock` 列節點網段。

PodDisruptionBudget 保留至少一個就緒副本；未就緒的 Pod（例如資料庫停機時）仍可驅逐，節點維護不會卡住。

兩個 Deployment 以 `topologySpreadConstraints` 把副本分到不同節點。這是盡量而非保證（`ScheduleAnyway`）：只有
一個節點可用時仍會啟動，節點恢復後已經在跑的 Pod 不會自己搬回去，要 `kubectl rollout restart`。要保證分開，在
overlay 把 `whenUnsatisfiable` 改成 `DoNotSchedule`，並加上 `minDomains: 2` 與 `nodeTaintsPolicy: Honor`（維護中的
節點不算在內）；代價是可用節點少於兩個時，第二個副本停在 `Pending`。

API 正常關閉時，會把記憶體中的用量紀錄寫完，時限 10 秒；寫不完的丟棄，日誌有 Warning `Out of time to stop`。

API 行程或節點異常終止（沒有收尾）時，RabbitMQ 要等心跳逾時才會把它手上未確認的事件交給其他副本，預設心跳
60 秒時實測要 2 到 4 分鐘（事件不遺失、不重複）。要縮短就在 `RabbitMq__Host` 加心跳秒數，例如
`amqp://<帳號>:<密碼>@<主機>:5672/?heartbeat=10`。

1. 準備 PostgreSQL、RabbitMQ、Redis，建立資料庫帳號（見「資料庫帳號」）。
2. 建立 namespace 與上表的三個 Secret。
3. 先跑 migration，成功後才部署其餘資源：

```bash
kubectl -n apikeymgmt delete job apikeymgmt-migration --ignore-not-found
kubectl apply -k <overlay> -l app.kubernetes.io/component=migration
kubectl -n apikeymgmt wait --for=condition=complete --timeout=10m job/apikeymgmt-migration
kubectl apply -k <overlay>
kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
kubectl -n apikeymgmt rollout status deployment/apikeymgmt-web
```

有設定 `ScopeRegistry:Scopes` 時，API 啟動需要資料庫已套用 migration，否則行程結束、由 K8s 重啟。

## 本機叢集驗證

`deploy/k8s/verify-local.sh` 建一個拋棄式 kind 叢集（1 個 control-plane、2 個 worker、Calico），以
`deploy/k8s/overlays/local` 部署 base 加上叢集內的 PostgreSQL、RabbitMQ、Redis，跑完檢查後刪除叢集。機密每次隨機
產生，只寫在暫存目錄。改了 `deploy/` 或 Dockerfile 後跑一次。

需要 Docker（建議 8 GB 記憶體）、kubectl、openssl、python3，以及 [kind](https://github.com/kubernetes-sigs/kind/releases)
（以 0.33.0 驗證；下載後核對同一頁的 sha256）。首次執行會下載節點與 Calico image。

```bash
KIND=/path/to/kind bash deploy/k8s/verify-local.sh
```

檢查項目：migration Job 完成、副本就緒且分在不同節點；管理介面能登入並呼叫 API；執行期帳號不能改寫稽核紀錄或資料表結構；
NetworkPolicy 放行與阻擋（含 OIDC component）；資料庫停機時 API 退出 Service、不重啟，恢復後回來；連續三次滾動更新期間請求零失敗；
drain 時 PDB 生效；刪除一個 API Pod 後背景工作由另一個副本完成，稽核不重複。

`KEEP=1` 保留叢集；之後以同一個 `WORKDIR` 傳步驟名稱（`check_rolling_update` 等）可單獨重跑，`delete_cluster` 刪除。
腳本只用 `WORKDIR` 內的 kubeconfig，同名叢集已存在時直接停止。

## 升版與回滾

升版：備份資料庫（「備份與還原」），改 overlay 的版本號，照「部署順序」第 3 步執行。migration 在新版 API 上線前套用，此時
舊版 API 仍在服務；含刪欄、改名等不相容變更的版本要先停 API（`kubectl scale --replicas=0`）。

回滾：

- 退回沒有 ADR-062 的版本，或關閉 AI 代理人功能前：**先在身分提供者停用所有 AI client**，等已簽發的權杖到期（最長 1 小時）
  或強制登出相關人員。舊版分不出 AI，AI 的權杖會是本人的完整權限。新舊版並存期間，舊版副本處理的事件在稽核裡沒有 AI 欄位。
  `AddAuditActorAgent`、`AddSecurityEventAgent` 的欄位可以留著。
- 只退程式：把版本號改回舊版，再執行 `kubectl apply -k <overlay> -l 'app.kubernetes.io/component!=migration'`。要跳過
  migration：既有的 Job 不能改 image，會報錯。不要用 `kubectl rollout undo`：改設定後重啟過的話，它退到的可能仍是新版。
  前提是舊版能在新 schema 上運作。
- 退回沒有 ADR-043 的版本：退版前登出、還沒到期的權杖會重新可用，直到「權杖效期＋5 分鐘」後。不能接受時，退版前先停管理介面
  （`kubectl scale deployment/apikeymgmt-web --replicas=0`）並關閉對外的 API 路徑，滿這段時間再開。
  - 不要在新版 API 還在執行時退 `AddRevokedTokens`：少了這張表，人員的管理操作會全部失敗（金鑰驗證不受影響）。先退程式，再退表。
  - 新舊版並存期間（含滾動升版），登出不保證在每個副本立即生效；登出遇到舊版 API 時，登入頁會顯示「伺服器沒有確認」。
- 退回沒有 ADR-042 的版本：只退程式不必處理，限速會停止作用。連資料表也退（`AddManagementRateLimits`）時，調過的限速數值會
  遺失，再升版後回到預設，先抄下來。
- 退回沒有 ADR-039 的版本前，下列三個查詢都應為空，先處理再退：
  - 停用的 scope：舊版讀不懂這個狀態。指派給一個團隊即可；「重新開放」會讓所有租戶都能用。
  - 輪替中被暫停的金鑰：在舊版恢復後，舊憑證會一直有效到金鑰到期。先恢復或撤銷。
  - 暫停的租戶：舊版不看租戶狀態，**其金鑰會立刻恢復有效**。先逐把暫停或撤銷。

  ```sql
  SELECT "ScopeName" FROM "ScopeRegistry" WHERE "Status" = 'Disabled';
  SELECT "Id", "TenantId" FROM "ApiKeys" WHERE "Status" = 'Suspended' AND "SuccessorKeyId" IS NOT NULL;
  SELECT k."Id", k."TenantId" FROM "ApiKeys" k JOIN "Tenants" t ON t."Id" = k."TenantId"
  WHERE t."Status" = 'Suspended' AND k."Status" IN ('Active', 'Rotating');
  ```
- 已建立簽章金鑰後不要退回不支援 ADR-037 的版本：舊版讀不了沒有 `KeyHash` 的列，也不會強制 scope 的簽章要求。`AddRequestSignatures` 的 down migration 在有簽章金鑰時會失敗。`ScopeThumbprintToTenant` 的 down migration 在兩個租戶登記過同一公鑰時會失敗。
- 升到含 ADR-039 的版本前，先確認下列行為改變：
  - 已暫停的租戶，其金鑰立刻驗證失敗（`TENANT_SUSPENDED`）。Gateway 要能處理這個錯誤碼，並在收到
    `TenantSuspended` 事件時清除該租戶的快取結果，否則已快取的驗證結果會放行到過期為止。
  - 找不到租戶的金鑰一律拒絕。升級前先查，結果應為空：

    ```sql
    SELECT k."Id", k."TenantId" FROM "ApiKeys" k
    LEFT JOIN "Tenants" t ON t."Id" = k."TenantId" WHERE t."Id" IS NULL;
    ```
  - 寬限期上限由 365 天改為 7 天，超過的自動化輪替會回 400；已在寬限期內的金鑰不受影響。
  - 之前收回過擁有權的 scope 仍開放給所有租戶，不會自動停用，要逐一檢查。
  - 自簽 token（沒接 IdP）必須有 `sub`，1 到 200 字元。以前沒有 `sub` 也能用；**先確認 Gateway 的 token 有帶**，
    否則升級後所有驗證都回 401。
  - **滾動更新完成前不要做管理操作**，金鑰驗證不受影響。舊副本不認得新的稽核事件，會把它們送進
    `audit-domain-event_error`；也讀不懂停用的 scope；由它恢復輪替中被暫停的金鑰時，舊憑證會脫離寬限期。
    完成後檢查該佇列，有訊息就依「死信」一節搬回，並確認下列查詢為空（有結果就撤銷那些舊金鑰）：

    ```sql
    SELECT "Id", "TenantId" FROM "ApiKeys" WHERE "Status" = 'Active' AND "SuccessorKeyId" IS NOT NULL;
    ```
  - 沿用版本庫開發用機密的環境會啟動失敗，要換成自己產生的。開發用的 pepper 也不能設成 `PreviousPepper`，已發出的金鑰要重新建立。
- 升到 `amqps://` 會驗證簽發者的版本（2027-01）：之前的版本不檢查 RabbitMQ 憑證由誰簽發，而且 `amqps://` 搭配 5671 以外的埠時**沒有加密**。
  升版前確認兩件事：RabbitMQ 的憑證由私有 CA 簽發時，已啟用 `private-ca` component；該埠真的提供 TLS。否則 API 連不上 RabbitMQ，事件會累積在資料庫，
  修正後自動補送。曾經用過非 5671 埠的 `amqps://` 時，RabbitMQ 的密碼視為外洩，依 [SOP-05](sop/sop-05-secrets-and-pepper.md) 更換。
- 升到含 ADR-063 的版本：**從沒存過「平台設定」的環境，預設值會改變**。新建金鑰的最長效期由 365 天變為正式環境 180 天、`Sandbox` 90 天，
  自動建立較長效期金鑰的程式會收到 `EXPIRES_AT_EXCEEDS_MAX`；安全事件保留由 185 天變為 365 天，要多留空間。
  要維持原值，升版前到「平台設定」改任一項並儲存過一次。存過設定的環境與已發出的金鑰不受影響。
- 升到含 ADR-062 的版本：**全部副本升完之前不要開放任何 AI client**。舊版副本把 AI 的權杖當成本人；舊版副本處理事件時，
  稽核紀錄會遺失 AI 欄位。啟用步驟見 [SOP-02「AI 工具接入」](sop/sop-02-identity-provider.md#ai-工具接入選用adr-062)。
- 升到含 ADR-044 至 047 的版本：

  **升版前**
  - 接 IdP：`<Jwt__Authority>/.well-known/openid-configuration` 回應的 `issuer` 要與 `Jwt__Authority` 相同，只容許結尾斜線不同；否則新 Pod 不會
    就緒。Microsoft Entra ID 見「IdP 端」第 7 點。
  - 權杖標頭的 `typ` 要是 `JWT`、`at+jwt`、`application/at+jwt`，或沒有這一欄；否則一律 401。檢查方式見
    [SOP-02](sop/sop-02-identity-provider.md) 步驟 2。
  - IdP 的 ID token 要帶 `auth_time`；否則**沒有人能登入管理介面**。
  - 人員的 access token 要帶 `iat`（簽發時間），而且簽發不超過 365 天；否則一律 401，**一樣登不進來**。多數 IdP 預設就有。自簽權杖的環境要請簽發端加上。
    只有系統帳號角色的權杖不受限。
  - `NUXT_APP_ORIGIN` 是 `http://`（localhost 除外）而 cookie 為 secure 時，管理介面拒絕啟動。
  - 管理介面現在會抓 IdP 的公鑰（metadata 的 `jwks_uri`）。它和 token 端點不同主機、而你限制了 egress 時，要一併放行。
  - 對稱金鑰模式：權杖要以 HS256 簽發，HS384、HS512 一律拒絕。設了 `Jwt__Audience` 就會檢查 `aud`；以前設了會拒絕啟動。
  - **超過 3 年的稽核會在新版 API 第一次啟動時就永久刪除**（預設 1095 天）。要留更久時：先備份，新版以 `BackgroundJobs__Enabled=false` 啟動，在
    「平台設定」調高「稽核紀錄保留天數」，再移除這個設定並重啟。關閉期間事件不會送出、告警不會成立，不要關太久。
  - **已發出的 Bearer 金鑰全部失效**：金鑰格式加長，舊長度一律回 `KEY_FORMAT_INVALID`，也不能輪替補救，要先安排每個使用方重新建立。簽章金鑰不受影響。
  - 使用 `web-ingress` component：先對 Ingress controller 的 namespace 加標籤 `apikeymgmt/ingress-controller=true`，並移除 overlay 裡對 `apikeymgmt-web-ingress` 的舊 patch，
    再套用。順序顛倒會讓管理介面連不上。
  - 執行期帳號的授權要符合「資料庫帳號」一節。migration 靠既有授權判斷哪個帳號可以執行清除，認不出來時每天的清理會失敗。
  - `AddAuditRetention` 必須由資料表 `AuditEntries` 的**擁有者**執行，否則 migration 直接失敗，訊息會寫出正確的帳號。改用那個帳號重跑即可，資料沒有變動。
  - `AddOutboxUnsentIndex` 與 `AddAuditRetention` 建索引期間，`OutboxMessages` 與 `AuditEntries` 會暫停寫入。資料量大時選低流量時段。

  **升版時**
  - 滾動更新完成前不要改平台設定，也不要強制登出：舊副本不檢查強制登出，也不認得新的稽核事件，會把它們送進 `audit-domain-event_error`。
  - 舊副本不認得第五種告警，每輪會記一次 Error，全部更新後消失。

  **升版後**
  - `PUT /api/v1/admin/settings` 新增六個必填欄位（`auditRetentionDays`、`maxKeyValidityDaysProduction`、`maxKeyValidityDaysSandbox`、
    `keyExpiryNoticeDays`、`unusedKeyNoticeDays`、`suspendUnusedKeys`），呼叫它的程式要一起改。
  - 安全事件的保留天數由 90 改為 185。有人改過這個設定的環境維持原值，請自行確認是否足夠。
  - 日誌改為 JSON，依文字解析日誌的程式與告警要改，見「日誌」。
  - 已放棄的事件不再自動刪除，`Retention:AbandonedDays` 已移除。
  - 叢集內仍是明文 HTTP 時，API 與管理介面啟動都會警告。啟用內建 HTTPS 會中斷既有呼叫端，另外安排時間做，見「API 內建 HTTPS」。
  - `SSL Mode=Require` 的 PostgreSQL 連線會有啟動警告，改成 `VerifyFull` 並提供 CA 檔。服務不受影響。
  - 401 回應的 `WWW-Authenticate` 不再有 `error_description`。
  - 啟動日誌出現 `tamper protection does not hold`：API 用資料表擁有者或 superuser 帳號連線，稽核的防竄改不成立。改用執行期帳號，見「資料庫帳號」。

  **退回舊版**
  - 新版建立的 Bearer 金鑰，舊版一律拒絕。開始發出新金鑰之後，不要退到 ADR-047 之前。
  - 舊版不認得 `PreviousPepper`：更換 pepper 的期間退版，舊 pepper 的金鑰會全部失效。
  - 舊版不檢查強制登出，被強制登出的權杖在到期前會重新可用。退版前先確認相關帳號已在 IdP 停用。
- 升到含 ADR-042 的版本前，先確認有沒有自動化程式會密集呼叫管理 API（每分鐘 30 次以上建立或輪替金鑰，或 300 次以上任何操作）；
  有就先讓它依 `Retry-After` 等待，或升版後立刻調高額度。`PUT /api/v1/admin/settings` 新增三個必填欄位，呼叫它的程式要一起改；
  滾動更新完成前不要改平台設定。
- 升到含 ADR-041 的版本：舊的 `System` 權杖照常可用，不必同時換。依 [SOP-03](sop/sop-03-machine-roles.md) 逐一切換後再關閉。
  退回舊版前，先把呼叫者換回 `System` 的帳號：舊版不認得新角色，會全部拒絕。
- 升到含 ADR-040 的版本前後：
  - 升版當下在暫停中的金鑰，一律視為資安層級的暫停，租戶管理員不能自行恢復；要由 SecurityAdmin 或 PlatformAdmin 恢復。
  - 滾動更新完成前不要暫停或恢復金鑰，也不要處理安全告警或改告警設定：舊副本不檢查暫停層級、不會記下是誰暫停的，也不認得
    新的稽核事件，會把它們送進 `audit-domain-event_error`。完成後檢查該佇列，有訊息就依「死信」一節搬回。
  - 更新完成後，以及退回舊版又再升版後，用下列查詢檢查旗標。migration 只在第一次套用時補值，舊版期間的操作不會補：

    ```sql
    -- 暫停中但租戶可自行恢復：逐筆對照稽核，由資安或平台管理員暫停的，由 SecurityAdmin 再按一次「暫停」接手
    SELECT "Id", "TenantId" FROM "ApiKeys" WHERE "Status" = 'Suspended' AND NOT "SuspendedBySecurity";
    -- 已不在暫停中卻留著旗標：只影響顯示，直接清掉
    UPDATE "ApiKeys" SET "SuspendedBySecurity" = FALSE WHERE "Status" <> 'Suspended' AND "SuspendedBySecurity";
    ```
  - 退回舊版後，租戶管理員又能恢復資安層級暫停的金鑰。退版前先查，要維持封鎖的改為撤銷：

    ```sql
    SELECT "Id", "TenantId" FROM "ApiKeys" WHERE "Status" = 'Suspended' AND "SuspendedBySecurity";
    ```
- 升到含 ADR-038 的版本後，失敗次數與失敗率規則只計入新版寫下的紀錄，最長一個規則窗口後才完整。
- 修改熱路徑資料表（`ApiKeys`、`AccessPolicies`、`ScopeRegistry`）的欄位型別時，既有連線上已備妥的敘述會各失敗一次（SQLSTATE `0A000`）後恢復；在低流量時段執行或先重啟舊副本。
- `StoreAuditExportsInChunks` 移除 `AuditExportJobs.Content`：滾動更新期間，舊版副本的稽核匯出（申請、查詢、下載）會失敗，其餘不受影響。
- schema 也要退：用**新版**的 migrations image 執行，參數給舊版最後一個 migration 名稱（舊版 image 不含較新的
  migration，退不了）。down migration 可能丟資料，先備份；不確定時以備份還原。

## 備份與還原

**要備份兩樣東西，而且分開存放**。少了任何一樣，已發出的金鑰全部失效，無法補救：

| 對象 | 怎麼備份 |
|:-----|:---------|
| PostgreSQL | 優先用資料庫服務的持續備份（可還原到任一時間點），把可能遺失的時間壓在數分鐘內；另外每天以 `deploy/backup/backup.sh` 匯出一份，存到別的帳號或區域 |
| `ApiKeyHashing__Pepper` | 存在機密管理工具，另留一份離線副本。不要和資料庫備份放在一起 |

其他 Secret 遺失可以重新產生，影響見「機密」。Redis 只有用量統計，RabbitMQ 只有傳送中的事件，不必備份；但 RabbitMQ 遺失時，
還沒寫進稽核的事件會跟著遺失。備份檔含金鑰雜湊與個人資料（人員識別碼、姓名、IP，見[個資清冊](standards/personal-data.md)），存放處要加密並限制存取。

準備一把 **canary 金鑰**：在專用租戶建立，使用專用 scope `ops:canary` 並取消該 scope 的簽章要求（正式環境預設需要簽章，
Bearer 金鑰會被拒），完整金鑰存在機密管理工具。還原後拿它驗證，就知道資料庫與 pepper 是不是同一組。

### 備份

以資料表擁有者帳號執行。沒有安裝 PostgreSQL 17 用戶端時，在 image 內執行：

```bash
docker run --rm -e PGHOST -e PGUSER -e PGPASSWORD -e PGDATABASE=apikeymgmt \
  -e PGSSLMODE=verify-full -e PGSSLROOTCERT=/ca.crt -v "<資料庫 CA 檔的完整路徑>:/ca.crt:ro" \
  -v "$PWD/deploy/backup:/backup:ro" -v "<輸出目錄>:/out" \
  postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325 sh /backup/backup.sh /out
```

`verify-full` 會確認連到的真的是你的資料庫；`require` 只加密，連到假冒的主機也不會發現。CA 檔向資料庫服務商或管理者取得，`PGHOST` 要和憑證上的主機名稱相同。憑證由公開 CA 簽發時，改用 `-e PGSSLROOTCERT=system`，不必掛 CA 檔。

產生 `.dump` 與 `.sha256`，兩個檔案一起保存。指令失敗就是沒有備份成功，排程要能發出告警。

### 還原

> **還原會讓時間倒退**：備份之後才撤銷或暫停的金鑰會重新可用，之後才建立的金鑰則不存在。補做完成前，不要讓流量進來。

步驟見 [SOP-06 B 段](sop/sop-06-backup-restore-drill.md#b-還原)。背景：

- 還原腳本 `deploy/backup/restore.sh` 只接受空的資料庫與完整的備份檔，並檢查稽核的防竄改與帳號權限。
- 備份之後的管理操作用 `deploy/backup/changes-since.sql` 從舊資料庫列出；讀不到舊資料庫時只能靠外部匯出的稽核檔、通知紀錄與工單。
- 備份之後的登出與強制登出紀錄會遺失，對應的權杖在到期前會重新可用。
- canary 金鑰驗證回 `KEY_NOT_FOUND`，代表 pepper 不是備份當時的那一個。

### 演練

```bash
bash deploy/backup/drill.sh
```

在本機起一套拋棄式環境，實際走完備份、刪除資料庫、還原與補做，約兩分鐘。CI 每週執行一次，改到 migration 或備份腳本時也會
執行。它用的是很小的資料量，**正式環境每季至少用真的備份檔還原到一個隔離的資料庫一次**，並記下花了多久。

## 可信代理與反向代理

管理介面的請求由它的伺服器轉送，API 看到的連線端是代理，稽核紀錄的 `sourceIp` 會是代理位址。

- `ForwardedHeaders:KnownNetworks`（CIDR 陣列，環境變數 `ForwardedHeaders__KnownNetworks__0`、`__1`…）未設定時不讀任何
  轉送標頭。
- 設定後只處理 `X-Forwarded-For`，且只在直接連線來自這些網段時採用；回推跳數由 `ForwardedHeaders:ForwardLimit`
  （1 至 5，預設 1）決定，每一跳都須在網段內，不合法時啟動失敗。
  - 只有管理介面一跳（管理介面直接對外，或其前方的代理不改寫 `X-Forwarded-For`）用預設的 1，網段列管理介面 Pod。
  - 管理介面前面另有 Ingress 才設 `2`，管理介面 Pod 網段與 Ingress 網段都要列入。設得比實際跳數多，呼叫端就能在
    標頭裡自填來源位址。
- 網段只列代理實際所在的範圍。範圍內的任何呼叫端都能自行指定來源位址；特別是直接呼叫 API 的內部服務若落在網段內，
  它送的 `X-Forwarded-For` 會被採信。
- 寫法須是網路位址加前綴長度（`10.1.0.0/16`，單一位址寫 `/32`），不合法時啟動失敗。
- validate-key 的 IP 白名單比對請求 body 的 `sourceIp`，與此設定無關。
- 放在管理介面前面的反向代理或 Ingress 必須保留原始 `Host` 標頭，否則狀態變更請求的 `Origin` 檢查會失敗。

## 正式環境的安全設定

**連線加密**：每一段連線的要求見「[傳輸加密](#傳輸加密)」。

**靜態加密**：資料庫磁碟、叢集的 Secret（etcd）與備份存放處，由平台開啟加密。本系統不會自己加密資料庫或備份檔。

**主機時鐘**：所有節點以 NTP 校時。時鐘不準時，請求簽章會被拒，稽核時間也不可信。

**對外入口**

- 管理介面只開放公司網路或 VPN 的來源位址，在 Ingress 或防火牆限制。
- 管理介面在 cookie 設為 secure 時會送 HSTS；TLS 在 Ingress 終止，憑證由它管理。
- `/api/internal/*`、`/internal/*`、`/health/*` 不對外。
- `NetworkPolicy` 只決定連不連得到。能在叢集建立 Pod 的人都能加上 `apikeymgmt/api-client` label，所以系統帳號的
  權杖只發給對應的程式，每個用途一個（「系統帳號」）。

**權限**

- RabbitMQ：API 的帳號要能建立 exchange 與佇列並讀寫（建立方式見 [SOP-01](sop/sop-01-first-deployment.md)「開始前確認」）。Gateway 等訂閱者用另外的帳號：自己的佇列給設定、寫入、
  讀取（綁定佇列需要寫入），事件 exchange 只給讀取。能寫入 exchange 的人可以偽造領域事件，包括稽核紀錄的來源。指令見
  [SOP-04](sop/sop-04-gateway-integration.md)。
- namespace 加上 Pod Security 標籤 `pod-security.kubernetes.io/enforce: restricted`，本專案的 Pod 都符合。
- 稽核紀錄的保護範圍與擋不住的情況見「資料庫帳號」。

**登入時間**。登出會讓這次登入的權杖立即失效，被複製走的登入狀態也不能再用（ADR-043）。沒有按登出、只是關掉瀏覽器的，
要等 access token 到期。

- IdP 的 access token 效期建議 15 到 30 分鐘，**最長不要超過 1 小時**。權杖效期就是閒置保護：系統沒有閒置計時器，效期 30 分鐘就保證
  離開座位的登入狀態最多再活 30 分鐘。管理介面在 8 小時會強制結束，但那是程式的最後防線，不是建議值。
- 權杖到期後，IdP 若還記得這個人，會直接換發新的，不再問密碼。`NUXT_OIDC_MAX_AGE_SECONDS`（預設 43200，即 12 小時；範圍
  900–86400）規定多久內必須真的重新驗證過。IdP 沒有回 `auth_time` 時登入會失敗。
- 同一人可以同時在多個瀏覽器登入，沒有數量限制。要結束某人的全部登入，用「[資安處置：強制登出](#資安處置強制登出)」。

- 登出後停在 IdP 的「是否登出」頁：id_token 太大沒存下（README「管理介面」），IdP 無法確認是誰要登出。管理介面已登出、權杖已作廢，
  但**要按下確認，IdP 的登入才會結束**。經常發生時請 IdP 管理員減少 token 內的宣告。
- 登入頁顯示「已登出管理介面，但無法登出身分提供者」：IdP 沒有提供登出端點（discovery 的 `end_session_endpoint`），或當時連不上。
  每次都出現就是前者，請 IdP 管理員啟用。
- 登入頁顯示「這個瀏覽器已登出，但伺服器沒有確認」：瀏覽器已登出，但 API 當時無法作廢權杖。懷疑登入狀態外流時，請資安人員強制登出。
- 安全事件「登入權杖遭拒」、原因為「權杖已登出」（`revoked`）：有人在登出之後使用同一份登入狀態。同一人 60 分鐘內 3 次會觸發
  告警 `REVOKED_TOKEN_USED`。先比對同一使用者的「管理介面登出」與這筆事件的來源和瀏覽器：兩者相同，多半是本人重貼
  舊權杖；不同就是登入狀態被複製，依 [SOP-09](sop/sop-09-credential-leak.md) C 段處理。注意先按登出的也可能是對方，這時被拒的
  反而是本人。
- 拿著已登出權杖的人不能用它消耗本人的操作額度：每個 API 副本第一次拒絕那個權杖之後，後續請求改扣**對方來源位址**的額度，不影響本人重新登入。
  來源位址要正確，須先設定「可信代理與反向代理」。安全事件「登入權杖遭拒」看得到來源，可以在 Ingress 封鎖。
- 還原舊備份會失去備份之後的登出紀錄，處理方式見 [SOP-06 B 段](sop/sop-06-backup-restore-drill.md#b-還原)步驟 6。

## 傳輸加密

金鑰與權杖只要經過一段沒加密的網路，就可能被讀走。每一段連線都要處理：

| 連線 | 要做什麼 | 誰做 |
|:-----|:---------|:-----|
| 瀏覽器 → 管理介面 | 只收 HTTPS；http 轉到 https，或直接拒絕 | 平台 |
| 使用方 → API 網域（Gateway，以及對外開放的 `/api/v1/`） | 只收 HTTPS；**http 直接拒絕，不要轉址** | 平台、Gateway 團隊 |
| 管理介面、Gateway → 本系統 API | 見「叢集內加密」 | 平台 |
| API → PostgreSQL | `SSL Mode=VerifyFull;Root Certificate=<CA 路徑>`。`Require` 只加密，不確認對方是不是真的資料庫，啟動時會警告 | 維運 |
| API → Redis | `ssl=true` | 維運 |
| API → RabbitMQ | `amqps://`。會驗證憑證的簽發者與名稱，任何埠都加密 | 維運 |
| API、管理介面 → IdP | https，非開發環境強制 | — |

上面任何一個對象的憑證由私有 CA 簽發時，啟用 `deploy/k8s/components/private-ca`（[SOP-01](sop/sop-01-first-deployment.md) 步驟 5「使用私有 CA 時」）。
它讓 API 與管理介面多信任 ConfigMap `apikeymgmt-ca-bundle` 內的 CA。更換這些 CA 時，先把新舊兩張都放進去並重啟兩者，再換對方的憑證。

應用程式為了本機開發，接受未加密的連線。非開發環境啟動時會各記一筆 Warning，[SOP-01](sop/sop-01-first-deployment.md) 步驟 15 會檢查。

### TLS 版本與套件

所有對外入口：

- 只開 TLS 1.2 與 1.3，優先 1.3。
- TLS 1.2 只開 ECDHE 加 AEAD（GCM 或 ChaCha20-Poly1305）的套件。DHE 與 RSA 金鑰交換自 2026 年 7 月起禁止使用（RFC 10015），**沿用舊設定範本時要重新檢查**。

允許的 TLS 1.2 套件（OpenSSL 名稱；TLS 1.3 的套件不必另外設定）：

```text
ECDHE-ECDSA-AES128-GCM-SHA256:ECDHE-RSA-AES128-GCM-SHA256:ECDHE-ECDSA-AES256-GCM-SHA384:ECDHE-RSA-AES256-GCM-SHA384:ECDHE-ECDSA-CHACHA20-POLY1305:ECDHE-RSA-CHACHA20-POLY1305
```

設定位置依 controller 而異，見「[Ingress 需求](#ingress-需求)」的例子。設好後，從外部對每個網域檢查一次：

```bash
nmap --script ssl-enum-ciphers -p 443 <網域>
```

成功：只列出 TLSv1.2 與 TLSv1.3，而且 TLSv1.2 底下的每個套件都是 `TLS_ECDHE_` 開頭，名稱含 `GCM` 或 `CHACHA20`。

### 憑證鏈的 CA 金鑰

對外憑證鏈的 CA 金鑰不使用 P-256（原因見[規範對照](standards/README.md#7-p-256-仍獲-fips-核可owasp-與瀏覽器已停止建議)）。對每個對外網域列出憑證鏈的公鑰：

```bash
openssl s_client -connect <網域>:443 -servername <網域> </dev/null 2>/dev/null | grep -E '^ *([0-9]+ s:|i:|a:)'
```

需要 OpenSSL 3；沒有 `a:` 行代表版本不對（例如 macOS 內建的 LibreSSL）。每張憑證三行：`s:` 是主體，`i:` 是簽發者，`a:PKEY:` 是公鑰。`0` 是網站憑證，`1` 起是 CA。

成功：`1` 起的 `a:PKEY:` 都不是 P-256（顯示為 `prime256v1`，舊版是 `id-ecPublicKey, 256 (bit)`）。

伺服器通常不送根憑證。最後一張的 `i:` 就是根 CA，取得它的憑證檔後另外檢查：

```bash
openssl x509 -in <根憑證.pem> -noout -text | grep -E 'Public Key Algorithm|Public-Key|ASN1 OID'
```

不合格時，向憑證機構改申請非 P-256 的憑證鏈。

### API 網域不要轉址

程式把網址誤寫成 `http://` 時，金鑰在收到轉址之前就已經明文送出。轉址會讓程式看起來正常，之後每次請求都外洩一次。直接拒絕，
使用方才會發現。

做法：API 網域使用只開 443 的入口；和其他網站共用入口時，在 80 埠對這個網域回錯誤。只關掉「轉址」的設定還不夠，有些 controller 會因此
改成直接服務 http。確認方式：

```bash
curl -sS -o /dev/null -w '%{http_code}\n' http://<API 網域>/
```

成功：連不上，或回 4xx。回 2xx 或 3xx 都不合格。曾經用 http 送出的金鑰視為外洩，依 [SOP-09](sop/sop-09-credential-leak.md) 處理。

### 叢集內加密

登入權杖與**完整的 API 金鑰**會在管理介面、Gateway 與 API 的 Pod 之間傳送。正式環境至少要用下列一種方式加密：

| 方式 | 要做什麼 | 注意 |
|:-----|:-----|:-----|
| **API 內建 HTTPS**（建議，不需要額外元件） | 啟用 `deploy/k8s/components/api-tls` | 所有呼叫端都要改用 https 並信任同一個 CA |
| Service mesh（例如 Istio、Linkerd） | 管理介面、Gateway、API 三者都加入，並設成**只接受加密連線** | 預設的相容模式仍接受明文，等於沒有保護 |
| 會加密的 CNI（例如 Cilium、Calico 的 WireGuard） | 對節點之間的流量開啟加密 | 只保護跨節點的流量，同一節點內仍是明文 |

用後兩種時，應用程式看不出流量已加密，啟動會警告。**確認真的已加密之後**再關掉警告：API 設 `Security__InternalTrafficEncrypted: "true"`，管理介面設
`NUXT_INTERNAL_TRAFFIC_ENCRYPTED: "true"`。這兩個設定只關警告，不會加密任何東西。

都做不到時，由資安負責人書面接受風險，並寫進[上線檢查表](sop/README.md#上線檢查表)。`NetworkPolicy` 只決定誰能連線，不會加密。

### API 內建 HTTPS

首次部署時的建立步驟在 [SOP-01](sop/sop-01-first-deployment.md) 步驟 5、6。啟用後：

- API 的 8080 埠改講 TLS 1.2 以上，**明文連線一律失敗**。Service 與 NetworkPolicy 不必改。
- 呼叫端使用 `https://apikeymgmt-api:8080`、`https://apikeymgmt-api.<namespace>.svc:8080` 或 `….svc.cluster.local`，並信任 ConfigMap `apikeymgmt-api-ca` 內的 CA。
  憑證的 SAN 只含這三個名稱，用 IP 或 `localhost` 連會驗不過。
- 從工作機檢查時，依「從工作機呼叫 API」。

**既有環境要啟用**：Gateway 與管理介面必須同時切換，期間會中斷。約好維護時段，依序：建立憑證與 ConfigMap（SOP-01 步驟 5）→ 請 Gateway 團隊準備好 https 與
CA 的設定 → overlay 加入 component 並套用 → Gateway 立刻切換 → 依 SOP-04 驗收。

**更新伺服器憑證**（每年，到期前 30 天）：用同一個 CA 重新簽發，更新 Secret 即可，不必重啟，一兩分鐘後生效。

```bash
kubectl -n apikeymgmt create secret tls apikeymgmt-api-tls --cert=tls.crt --key=tls.key \
  --dry-run=client -o yaml | kubectl apply -f -
```

**更換 CA**（CA 到期或私鑰外洩）：呼叫端要先信任新的，才能換憑證。

1. 產生新 CA。把新舊兩張憑證接在同一個 `ca.crt`（`cat ca-new.crt ca-old.crt > ca.crt`），更新 ConfigMap：
   `kubectl -n apikeymgmt create configmap apikeymgmt-api-ca --from-file=ca.crt --dry-run=client -o yaml | kubectl apply -f -`
2. 重啟管理介面（它只在啟動時讀 CA），並請 Gateway 與其他呼叫端也換成這份 `ca.crt`。
3. 全部換好後，用新 CA 簽發伺服器憑證並更新 Secret。確認呼叫正常。
4. 從 `ca.crt` 移除舊 CA，再重複步驟 1 的更新指令與步驟 2。私鑰外洩時，這一步要盡快完成。

### 從工作機呼叫 API

先另開終端機執行 `kubectl -n apikeymgmt port-forward service/apikeymgmt-api 18080:8080`，再定義一個 `api` 指令，各 SOP 都用它：

```bash
kubectl -n apikeymgmt get configmap apikeymgmt-api-ca -o jsonpath='{.data.ca\.crt}' > api-ca.crt
api() { local url_path=$1; shift; curl --cacert api-ca.crt --connect-to apikeymgmt-api:8080:127.0.0.1:18080 "$@" "https://apikeymgmt-api:8080$url_path"; }
api /health/ready -s -w ' %{http_code}\n'
```

第一個參數是路徑，後面是一般的 curl 參數。沒有啟用內建 HTTPS 的環境，改用這個定義，不需要第一行：

```bash
api() { local url_path=$1; shift; curl "$@" "http://127.0.0.1:18080$url_path"; }
```

## 平台設定

管理介面「平台設定」頁（`/settings`），或 `PUT /api/v1/admin/settings`。只有 PlatformAdmin 能改，SecurityAdmin 可讀。
變更立即生效，每次都進稽核：在「稽核」頁把紀錄範圍切到「平台」查看。以 API 修改時要送出全部欄位。

| 設定（畫面名稱與 API 欄位） | 預設 | 說明 |
|:-----|:-----|:-----|
| 輪替寬限期上限（`maxGracePeriodDays`） | 7 天 | 輪替後舊金鑰最長還能用多久（1–365）。只影響之後的輪替 |
| 暫停租戶即停用金鑰（`suspendedTenantBlocksKeys`） | 開啟 | 關閉後，暫停的租戶不能建立金鑰，但既有金鑰照常可用 |
| 安全事件保留天數（`securityEventRetentionDays`） | 365 天 | 7–365，到期每日刪除。已結案的告警與警報、過期的稽核匯出申請也依這個天數。設得比 185 短，就不滿六個月 |
| 稽核紀錄保留天數（`auditRetentionDays`） | 1095 天（3 年） | 365–3650，到期**永久刪除**，見「稽核保存期限」 |
| 管理 API 限速（三項，`…PerMinute`） | 300／30／60 | 見「管理 API 限速」 |
| Production／Sandbox 金鑰最長效期（`maxKeyValidityDaysProduction`、`maxKeyValidityDaysSandbox`） | 180／90 天 | 新建金鑰最長能用多久（1–365），依環境分開設。只影響之後建立的金鑰；輪替沿用原到期日，不受影響 |
| 到期前幾天通知（`keyExpiryNoticeDays`） | 30 天 | 0–90，0 關閉。剩 7 天時再通知一次。已經輪替、有新金鑰的不通知 |
| 閒置幾天通知（`unusedKeyNoticeDays`） | 90 天 | 7–365，0 關閉，同時也不會自動暫停。從未用過的從建立時間起算 |
| 通知後仍未使用就自動暫停（`suspendUnusedKeys`） | 關閉 | 見「金鑰通知與自動暫停」 |

租戶管理員與 API 消費者看不到這一頁，但能從 `GET /api/v1/key-policy` 查到金鑰最長效期，建立金鑰的畫面也會顯示。

### 稽核保存期限

稽核在期限內不能修改或刪除，超過期限的每天自動永久刪除（ADR-046）。

- **縮短期限會刪掉現有資料。** 畫面會先列出要刪除的筆數，按「永久刪除並儲存」才生效。用 API 時第一次回 409 `AUDIT_RETENTION_SHORTENED` 與筆數，
  確認後再送一次並加上 `"confirmAuditDeletion": true`。先確認法規與合約要求的年限。
  縮短後會通知安全管理員（`AUDIT_RETENTION_SHORTENED`，High）。不是預期的變更要**立刻改回**：清理每天執行一次，API 重啟時也會執行。
- 每次清除會留一筆稽核「清除到期稽核紀錄」（`AUDIT_PURGED`，範圍「平台」），記截止時間與筆數。截止時間應該是當天往前推設定的天數；
  **刪到期限以內代表有人直接呼叫了清除函式**。系統每天檢查，發現時記一筆 Error 並通知一次（`AUDIT_PURGE_OUTSIDE_RETENTION`，Critical），
  處理方式見 [SOP-08](sop/sop-08-security-alert-handling.md) D 段。
- 處理資安事件期間，先調高期限，避免證據到期被刪。
- 它擋不住的情況見「資料庫帳號」。

### 金鑰通知與自動暫停

系統每小時檢查一次，每個租戶合併成一則，送到 `Notifications:WebhookUrl`。送失敗下一輪再試，成功後同一把金鑰不重複通知。
**沒設 webhook 時整套不執行**：不通知，也不會自動暫停，要照 [SOP-12](sop/sop-12-routine-maintenance.md) 自己查。補設之後照常通知，自動暫停的 14 天從通知送達那天起算。

| 通知（`data.type`） | 何時 | 嚴重度 |
|:-----|:-----|:-----|
| `KEY_EXPIRING` | 到期前 30 天與 7 天（第一個天數可調） | Medium |
| `KEY_UNUSED` | 超過設定的天數沒有使用 | Medium |
| `KEY_SUSPENDED_UNUSED` | 已被自動暫停，**使用它的服務會中斷** | High |

開啟自動暫停**之前**：

1. 確認使用紀錄正常：抽幾把常用的金鑰，「最後使用」是最近的時間。日誌反覆出現 `Dropped a batch of validation telemetry` 代表使用紀錄有遺失。
2. 確認沒有一季或一年才跑一次的程式。
3. 確認租戶收得到通知，並知道會發生什麼：開啟後一小時內，每把閒置的金鑰會先收到一則**寫明將自動暫停**的通知；送達滿 14 天仍未使用才會暫停。
   開啟之前收過的一般通知不算。

暫停後，租戶管理員可以按「恢復」，恢復後重新起算。使用紀錄不可靠時系統不會暫停任何金鑰：過去 24 小時全平台沒有使用紀錄，或距最近一次中斷未滿
14 天。這時日誌有 Warning `Unused key suspension held back`，後面寫明原因。先查 Gateway 是否真的在呼叫驗證，再查上面那則遙測警告。

## 管理 API 限速（ADR-042）

限制登入者操作管理功能的頻率。**這不是 API 金鑰的限流**：那是每把金鑰各自設定，由 Gateway 執行。

| 設定 | 預設（每分鐘） | 範圍 | 對象 |
|:-----|:---------------|:-----|:-----|
| 每位登入者的請求上限 | 300 | 60–10000 | 每個登入者，所有操作 |
| 每位登入者的較重操作上限 | 30 | 5–1000 | 建立與輪替金鑰、申請與下載稽核匯出、註冊 Consumer 與團隊、登錄 scope、申請存取授權、強制登出 |
| 每個未登入來源的請求上限 | 60 | 10–10000 | 每個來源 IP（IPv6 以 /64 為一組）。使用已登出權杖的請求也算在這裡 |

- AI 代理人（ADR-062）另有額度，以「本人＋AI」計，不扣本人的。由設定檔調整，不在「平台設定」頁：
  `ManagementRateLimit__AgentRequestsPerMinute`（預設 60，1–10000）、`ManagementRateLimit__AgentHeavyOperationsPerMinute`
  （預設 10，1–1000）。超出範圍拒絕啟動。指標 `kind` 為 `agent`、`agent_heavy`。
- 超過回 429 `RATE_LIMITED`，`Retry-After` 是要等的秒數。寫自動化程式時要照它等待，不要立刻重試。
- 查詢稽核匯出的狀態與下載是同一個端點，也計入較重的操作。匯出每 10 秒處理一次，程式每 10 秒查一次就夠。
- 使用者看到「請求太頻繁，請在 N 秒後再試」時，等候後重試即可，不必重新登入。介面切換完所有頁面一輪約 50 次請求。
- 每個 API 副本各自計數，所以實際上限約是設定值乘上副本數。額度會連續補充，閒置的帳號第一分鐘最多可做到設定值的兩倍，之後
  維持在設定值。
- 帶了無效權杖的請求就算被限速，仍計入「偽造登入權杖」告警。
- 金鑰驗證、洩漏通報、鎖定與健康檢查不受限。
- 在「平台設定」頁調整，約 10 秒內生效。超限會留下安全事件 `RATE_LIMITED`，並累加指標
  `apikeymgmt.management.rate_limited`（標籤 `kind`：`user`、`heavy`、`anonymous`）。
- 要正確分辨未登入的來源，須先設定「可信代理與反向代理」。沒設定時，經過管理介面的匿名請求都算同一個來源；已登入者不受影響。
- 緊急時可用 `ManagementRateLimit__Enabled=false` 整個關閉，啟動時會記 Warning。平常用調高額度的方式處理。

## 安全事件

管理介面「安全事件」頁（`/security-events`），PlatformAdmin 與 SecurityAdmin 可查。它記錄被拒絕的嘗試與管理介面登入；
誰改了什麼看稽核紀錄。達到門檻時會主動通知，見「安全事件告警」。

| 類型 | 何時記錄 | 留意 |
|:-----|:---------|:-----|
| `TOKEN_REJECTED` | 登入權杖缺少、過期、驗章失敗或內容不合 | `reason` 為 `invalid_signature` 且次數高：有人在偽造。`unknown_client`：有未登記的工具在用人員權杖；事件不記 client，用來源位址與 User-Agent 追查 |
| `ROLE_DENIED` | 角色不足；原因為 `agent_*` 時是 AI 代理人做了不允許的操作 | 同一人反覆出現 |
| `CROSS_TENANT_DENIED` | 存取別的租戶被拒，包括角色本來就不足的 | 正常使用不會發生，出現就查 |
| `CROSS_TENANT_ACCESS` | 平台角色存取租戶資料 | 核對是否有對應的工作 |
| `API_KEY_REJECTED` | API 金鑰驗證失敗 | 同一來源大量 `KEY_NOT_FOUND`、`KEY_FORMAT_INVALID`：有人在猜金鑰 |
| `SIGNATURE_REJECTED` | 請求簽章未通過 | 新接入者多半是整合錯誤 |
| `RATE_LIMITED` | 管理 API 超過限速 | 同一人反覆出現：程式寫錯，或帳號被盜用 |
| `AUDIT_ACCESSED` | 有人查稽核（`audit`）、下載匯出檔（`export`）或查安全事件（`security_events`） | 不是告警。清查帳號被盜或資料外流時，用來看對方看過什麼 |
| `CONSOLE_LOGIN_SUCCEEDED` | 管理介面登入成功 | 不尋常的時間或來源 |

- 同一分鐘內相同的事件合併成一列，看「次數」。每個副本每分鐘每種類型最多 500 種組合（已識別的金鑰與使用者另計），其餘併入 `overflow`；看到它代表
  來源非常分散，要到 Gateway 的存取紀錄看細節。
- **使用者打錯密碼不在這裡**。接 IdP 後，密碼由 IdP 檢查，要看 IdP 的登入紀錄。
- 來源 IP 要正確，須先設定「可信代理與反向代理」。API 金鑰的來源 IP 是 Gateway 在請求內容送來的 `sourceIp`，
  只能是單一 IP，不帶埠號，也不要直接轉送 `X-Forwarded-For` 的整串內容；不是合法 IP 時記為空，告警就說不出來源。
- 指標 `apikeymgmt.security_events.dropped` 增加，代表寫入跟不上或資料庫有狀況，有事件遺失。
- 持續受攻擊時，每個副本每天最多約 360 萬列。資料庫空間吃緊時先擴充；不得已才調低保留天數，低於 185 天就不滿六個月。

## 安全事件告警

系統每 30 秒檢查一次安全事件，達到門檻就成立告警，顯示在管理介面「安全告警」頁（`/security-alerts`），並送到
`Notifications:WebhookUrl`。**沒設 webhook 就不會有人收到通知**，只寫進日誌。

| 告警 | 預設條件 | 收到後先做什麼 |
|:-----|:---------|:---------------|
| 猜測金鑰（`KEY_GUESSING`） | 同一來源 5 分鐘 50 次 | 確認來源是不是合作方設定錯誤；不是就在 Gateway 或防火牆封鎖 |
| 偽造登入權杖（`TOKEN_FORGERY`） | 同一來源 5 分鐘 20 次 | 同上。剛換過 IdP 金鑰時，先檢查 IdP 設定 |
| 嘗試跨租戶存取（`CROSS_TENANT_ATTEMPT`） | 同一使用者 5 分鐘 1 次 | 找本人確認；帳號可能被盜用時，在 IdP 停用 |
| 使用已撤銷的金鑰（`REVOKED_KEY_USED`） | 同一金鑰 60 分鐘 10 次 | 請使用方換掉舊金鑰；因外洩而撤銷的，代表有人正拿它嘗試 |
| 使用已登出的權杖（`REVOKED_TOKEN_USED`） | 同一使用者 60 分鐘 3 次 | 請求已被擋下。問本人是不是自己用了舊的登入；不是就代表登入狀態被複製，做強制登出 |

- **調整**：「平台設定」頁的「安全事件告警」，只有 PlatformAdmin 能改。每種可停用、改門檻與時間範圍，變更進稽核。
- **通知頻率**：同一件事在冷卻時間內（預設 60 分鐘）只通知一次，仍在發生就在期滿後再通知並附累計次數。同一類的多個
  目標合併成一則，兩則之間至少隔 5 分鐘。
- **確認**：之後不再通知，次數照常累計。**結案**：之後再達到門檻會開新的告警。處理完一定要結案：只停在「確認」，
  同一目標之後的攻擊都不會再通知，「來源分散或不明」的告警尤其如此。
- 目標顯示「來源分散或不明」，代表來源太多或 Gateway 沒有送來源 IP，要看 Gateway 的存取紀錄。
- 接收端要在 5 秒內回應 2xx，否則視為失敗、每 30 秒重試；**系統不跟隨轉址，回 3xx 也算失敗**，網址要填最終位址，所以可能收到重複的通知。通知內容含來源 IP 或使用者識別碼，接收端要能存放這類資料。
- 把次數壓在門檻以下的攻擊不會觸發，需要更敏感時調低門檻。
- 登出或強制登出後繼續使用舊權杖，每次都會被擋下；只有次數達到門檻才成立告警。
- 7 天沒有再發生的告警由系統結案。已結案的依「安全事件保留天數」刪除。
- 每種告警最多 1,000 筆未結案；到達時日誌有 Warning，新的來源改併入「來源分散或不明」告警並照常通知，先處理或結案既有的。

## 指標

設定 `OTEL_EXPORTER_OTLP_ENDPOINT` 後，API 每 60 秒以 OTLP 推送指標；沒設定就不收集。放在 overlay 的 ConfigMap：

```yaml
# 直接送進 Prometheus 3（啟動參數加 --web.enable-otlp-receiver）
OTEL_EXPORTER_OTLP_ENDPOINT: "http://prometheus.monitoring:9090/api/v1/otlp"
OTEL_EXPORTER_OTLP_PROTOCOL: "http/protobuf"
# 或送到 OpenTelemetry Collector：http://otel-collector.monitoring:4317，不必設 PROTOCOL
```

其他設定（間隔、標頭、憑證）用 OpenTelemetry 的標準環境變數；含憑證的標頭放 Secret。網址格式錯誤時 API 拒絕啟動，
接收端連不上則不影響服務。

| 指標 | 增加代表 |
|:-----|:---------|
| `apikeymgmt.outbox.oldest_unsent_age` | 最舊的未送出事件等了幾秒。持續變大代表稽核與通知落後，先查 RabbitMQ |
| `apikeymgmt.outbox.abandoned` | 已放棄重送的事件數。大於 0 就是稽核有缺漏，見「死信」 |
| `apikeymgmt.validation.shed` | 驗證請求超過處理上限而回 503，要加副本 |
| `apikeymgmt.security_events.dropped` | 有安全事件沒寫進資料庫，告警可能漏判 |
| `apikeymgmt.validation_telemetry.dropped`（`store`） | 有金鑰用量沒寫進去，數字是遺失的驗證筆數。`redis`：連不上 Redis 或不信任它的憑證，**用量異常偵測不會觸發**，金鑰驗證照常；`database`：「最後使用」與每分鐘用量不完整；`buffer`：寫入跟不上，丟掉最舊的 |
| `apikeymgmt.notifications.failed` | webhook 送不出去，資安告警沒有人收到 |
| `apikeymgmt.signature.rejected`（`reason`） | 請求簽章未通過。第一次發生後才會出現 |
| `apikeymgmt.auth.legacy_system_role` | 還有呼叫者使用舊的 `System` 角色 |
| `apikeymgmt.management.rate_limited`（`kind`） | 有人超過管理 API 的限速 |
| `http.server.request.duration` | 各端點的次數、延遲與狀態碼 |
| `db.client.*`、`dotnet.*` | 資料庫連線池、.NET 執行階段 |

上面兩個 outbox 指標是整個資料庫的數字，每 30 秒更新，每個副本回報同一個值；畫圖或告警時取 `max`，不要加總。在 Prometheus 的名稱是
`apikeymgmt_outbox_oldest_unsent_age_seconds` 與 `apikeymgmt_outbox_abandoned`。

告警規則範例在 `deploy/monitoring/prometheus-rules.yaml`，匯入後依環境調整門檻。其中 `ApiKeyMgmtDeadLetterQueueNotEmpty` 用的是 RabbitMQ 自己的指標：
RabbitMQ 要啟用 `rabbitmq_prometheus` 外掛，Prometheus 要抓取 `<RabbitMQ 主機>:15692/metrics/per-object`。預設的 `/metrics` 沒有佇列名稱，這條規則不會觸發。

Grafana 儀表板在 `deploy/monitoring/grafana-dashboard.json`，匯入步驟見 [SOP-07](sop/sop-07-monitoring-and-notification.md)。
門檻與告警規則相同；每格左上角的 ⓘ 說明數字代表什麼。沒有設定 webhook 時，「通知送不出去」不會有資料。

## 日誌

非 Development 環境一行一筆 JSON，時間是 UTC，寫到標準輸出。

| 來源 | 欄位 |
|:-----|:-----|
| API | `Timestamp`、`LogLevel`（`Information`、`Warning`、`Error`、`Critical`）、`Category`、`Message`、`State`；有例外時另有 `Exception` |
| 管理介面 | `time`、`level`（`info`、`warn`、`error`）、`message` |

只看 API 的錯誤：

```bash
kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | grep -E '"LogLevel":"(Error|Critical)"'
```

中文可以直接搜尋。訊息裡的雙引號會寫成 `\"`，所以搜尋設定名稱時不要連引號一起找（用 `Jwt:Authority`，不要用 `"Jwt:Authority"`）。只想看時間、等級與訊息時：

```bash
kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | python3 -c '
import sys, json
for line in sys.stdin:
    if line.startswith("{"):
        r = json.loads(line)
        print(r["Timestamp"], r["LogLevel"], r["Message"])'
```

啟動設定有誤而拒絕啟動時，錯誤（`Missing or invalid configuration: …`）在日誌系統就緒前發生，是純文字，不是 JSON。

## Ingress 需求

Ingress 不在清單內，要自己選 controller 並設定。

**怎麼選**：仍在維護、會發安全更新；支援 Kubernetes 的 `Ingress` 資源；能依網站限制來源 IP；能設定 TLS 版本與套件；轉送時保留 `Host`，並把來源位址加進
`X-Forwarded-For`。**不要新採用 ingress-nginx**：它在 2026 年 3 月停止維護，之後發現的弱點不會有修補
（[Kubernetes 公告](https://kubernetes.io/blog/2025/11/11/ingress-nginx-retirement/)），已在使用的請排定更換。

下表是任何 controller 都要達成的。右邊兩欄是兩種仍在維護的實作的做法，名稱取自官方文件，版本更新時以官方文件為準。

| 要達成什麼 | Traefik | HAProxy Kubernetes Ingress Controller |
|:-----|:-----|:-----|
| 收得下 1 MiB 的請求內容（API 的上限；管理介面是 64 KiB） | 預設不限制 | 預設不限制 |
| 管理介面回應的 `Set-Cookie` 合計可到約 7,000 字元，請求的 `Cookie` 單行約 8k，兩者都不能被截斷或擋下 | 預設就夠 | 預設就夠；調過 `tune.bufsize` 時不要低於 16384 |
| 管理介面只收公司網路或 VPN 的來源 | `ipAllowList` middleware | annotation `haproxy.org/allow-list` |
| TLS 1.2 以上與指定套件（見「TLS 版本與套件」） | `TLSOption` | ConfigMap 的 `global-config-snippet` |
| API 網域的 http 被拒絕，不轉址 | Ingress 只掛在 https 的 entrypoint，http 就沒有對應的路由 | 有 TLS 的 Ingress 預設會轉址；**關掉 `ssl-redirect` 會變成直接服務 http**。改在前方負載平衡器或防火牆關閉 80 埠 |

**確認方式**：登入管理介面後切換幾個頁面，都正常；從公司網路以外連管理介面會被拒；依「傳輸加密」檢查 TLS 與 http；安全事件「管理介面登入成功」的來源
是使用者的真實位址，不是叢集內部位址。登入後立刻回 502 或 431，多半是標頭大小。

### 例：Traefik

`websecure` 是 Traefik 監聽 443 的 entrypoint 名稱，依你的安裝調整。

```yaml
apiVersion: traefik.io/v1alpha1
kind: Middleware
metadata:
  name: office-only
spec:
  ipAllowList:
    sourceRange: ["<公司或 VPN 網段>"]
---
apiVersion: traefik.io/v1alpha1
kind: TLSOption
metadata:
  name: modern
spec:
  minVersion: VersionTLS12
  cipherSuites:
    - TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256
    - TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256
    - TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384
    - TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384
    - TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256
    - TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256
```

管理介面 Ingress 的 annotation（`apikeymgmt` 是 namespace）：

```yaml
traefik.ingress.kubernetes.io/router.entrypoints: websecure
traefik.ingress.kubernetes.io/router.tls.options: apikeymgmt-modern@kubernetescrd
traefik.ingress.kubernetes.io/router.middlewares: apikeymgmt-office-only@kubernetescrd
```

對外開放 API 網域時，再加下面兩個資源。`router.tls.options` **不可省略**：少了它，這個網域會用 Traefik 的預設套件，包含不合格的 CBC。沒有啟用
`api-tls` 時不需要 `ServersTransport`。

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: apikeymgmt-api
  annotations:
    traefik.ingress.kubernetes.io/router.entrypoints: websecure
    traefik.ingress.kubernetes.io/router.tls.options: apikeymgmt-modern@kubernetescrd
spec:
  ingressClassName: <IngressClass 名稱>
  tls:
    - hosts: ["<API 網域>"]
      secretName: <TLS 憑證的 Secret 名稱>
  rules:
    - host: <API 網域>
      http:
        paths:
          - path: /api/v1/
            pathType: Prefix
            backend:
              service:
                name: apikeymgmt-api
                port:
                  number: 8080
---
apiVersion: traefik.io/v1alpha1
kind: ServersTransport
metadata:
  name: api-internal
spec:
  serverName: apikeymgmt-api
  rootCAs:
    - configMap: apikeymgmt-api-ca
```

啟用了 `api-tls` 時，另在 overlay 新增 `api-service-patch.yaml`，並在 `kustomization.yaml` 的 `patches` 加 `- path: api-service-patch.yaml`：

```yaml
apiVersion: v1
kind: Service
metadata:
  name: apikeymgmt-api
  annotations:
    traefik.ingress.kubernetes.io/service.serversscheme: https
    traefik.ingress.kubernetes.io/service.serverstransport: apikeymgmt-api-internal@kubernetescrd
```

管理介面的 http 要轉到 https 時，在 Traefik 的 `web` entrypoint 設定轉址會影響所有網站，**也會讓 API 網域轉址**，不符合「API 網域不要轉址」。
只給管理介面轉址的做法是另建一個只掛在 `web` entrypoint 的 Ingress，配 `redirectScheme` middleware。不設轉址時，管理介面的 http 回 404，使用者要自己輸入 https；要不要轉址由平台決定。

Traefik 前面還有負載平衡器時，它看到的來源是負載平衡器：先讓 Traefik 信任該來源的轉送標頭，再依它的文件設定 `ipStrategy`，否則來源限制會放行所有人或擋掉所有人。

### 例：HAProxy Kubernetes Ingress Controller

管理介面 Ingress 的 annotation：

```yaml
haproxy.org/allow-list: "<公司或 VPN 網段>"
```

controller 的 ConfigMap（影響它服務的所有網站）：

```yaml
global-config-snippet: |
  ssl-default-bind-options ssl-min-ver TLSv1.2
  ssl-default-bind-ciphers <「TLS 版本與套件」列出的那一行>
```

### NetworkPolicy

使用 `components/web-ingress` 時，管理介面只收帶標籤的 namespace。在 controller 所在的 namespace 加上：

```bash
kubectl label namespace <controller 的 namespace> apikeymgmt/ingress-controller=true
```

能修改 namespace 標籤的人就能放行連線，這個權限只給叢集管理者。

IdP 的 access token 實際可用上限約 4,900 字元，過大時管理介面拒絕登入；應在 IdP 端減少放進 token 的宣告（群組、
角色清單等）。

## 啟動必要設定

下列任一缺漏或格式錯誤（最後兩列依驗證模式擇一），服務拒絕啟動，錯誤訊息只列鍵名、不含值。環境變數以 `__` 取代 `:`。

| 鍵 | 格式 |
|:---|:-----|
| `ConnectionStrings:Default` | PostgreSQL 連線字串（需含 Host） |
| `Redis:ConnectionString` | Redis 連線設定字串 |
| `RabbitMq:Host` | amqp URI |
| `ApiKeyHashing:Pepper` | Base64，解碼後至少 32 bytes |
| `Jwt:SigningKey` | Base64，解碼後至少 32 bytes；與 `Jwt:Authority` 互斥。沒有 MFA、也無法停用個別人員，非 Development 使用時啟動記一筆 Warning。只收 HS256 簽的權杖。可另設 `Jwt:Audience`，有設就會檢查 `aud`。人員的權杖要帶 `sub`、`exp` 與 `iat`，簽發不得超過 365 天 |
| `Jwt:Authority`＋`Jwt:Audience` | issuer URL（非 Development 必須 https）與本 API 的 audience，接 IdP 時兩個都必填，見「身分提供者（OIDC）」 |

AI 代理人（ADR-062，選填，預設關閉）：兩個鍵都是清單，用 `__0`、`__1` 逐一列出。沒有項目時整個鍵不要寫，空字串或空陣列會拒絕啟動。
清單同時來自設定檔與環境變數時會合併，要移除項目就從原本的來源刪掉。啟動日誌會寫功能是 `on` 或 `off` 與兩份清單的筆數。

| 鍵 | 內容 |
|:---|:-----|
| `Jwt__HumanClients__0` | 人用的 client id，至少要有管理介面的 client（`NUXT_OIDC_CLIENT_ID`）。**有設就啟用** |
| `Jwt__AgentClients__0` | AI 工具的 OAuth client id。可以沒有，代表目前沒有任何 AI 可用 |

啟用、停用與關閉的順序見 [SOP-02「AI 工具接入」](sop/sop-02-identity-provider.md#ai-工具接入選用adr-062)：啟用前先檢查人員與系統帳號權杖的
`client_id`、`azp`；停用某個 AI 先在身分提供者停用，再從清單移除。

`Notifications:WebhookUrl` 與 `OTEL_EXPORTER_OTLP_ENDPOINT` 為選填；有值時須是絕對 http(s) URL，否則啟動失敗。webhook 用 `http://` 時啟動記一筆 Warning：通知含識別碼與 IP。沒設 webhook 時啟動記一筆 Warning，通知只寫日誌，Critical 以 Error、High 以 Warning 等級記錄。webhook 送出失敗時：鎖定相關的 Critical 通知每 30 秒再試；金鑰洩漏通知走 consumer 重試，耗盡後進 `_error` 佇列；其餘只記一筆 Error。

## 容量與超載（ADR-038）

量測方法與結果見 `docs/performance.md`。下列皆選填；`Database:MaxPoolSize` 低於 20，或 `ValidationLoad:MaxConcurrentRequests` 不是正整數時啟動失敗。

| 鍵 | 預設 | 說明 |
|:---|:-----|:-----|
| `Database:MaxPoolSize` | 30 | 每個 API 副本的連線上限，至少 20；連線字串另設 `Maximum Pool Size` 時取較小者，同樣不要低於 20 |
| `Database:MaxAutoPrepare` | 20 | 每條連線自動備妥的常用敘述數，省去資料庫每次重新規劃。`0` 停用 |
| `ValidationLoad:MaxConcurrentRequests` | 512 | 每個副本同時處理的 validate-key；超出立即回 503。2 顆 CPU 時仍適用；CPU limit 再調高時重新量測 |
| `Telemetry:Retention` | 24 小時 | 驗證明細保留時間的上限；實際保留到啟用中規則的最長窗口，至少 15 分鐘 |

- **資料庫快取**：`shared_buffers` 設為資料庫主機記憶體的四分之一左右，不要用 128 MB 的預設值。太小時，背景清理會讓驗證
  偶爾停頓半秒以上（`docs/performance.md`）。
- **連線數**：超過資料庫上限時不是變慢，而是大量請求失敗（實測 4 副本配上限 100，錯誤率 23–45%）。
  `Database:MaxPoolSize` ×（副本數＋滾動更新多出的 1 個）要小於 PostgreSQL 的 `max_connections`，並留給
  migration 與維運連線。預設值配 `max_connections=100` 最多 2 個副本；要加副本就調低本值，或調高資料庫上限、改用連線池代理。
- **當機副本的連線**：API 連線時以 `Options` 要求伺服器做 TCP keepalive 並限制等待確認的時間（`tcp_user_timeout`），約 30 秒內
  清掉。要調整就在連線字串加自己的 `Options`，後寫的優先。
- **連線池代理**：PgBouncer 的交易模式須 1.21 以上並設定 `max_prepared_statements`，否則把 `Database:MaxAutoPrepare` 設為
  `0`；另把 `options` 加進 `ignore_startup_parameters`，並由代理自己設定對資料庫的 keepalive 與 `tcp_user_timeout`。應用程式不使用 session 層級的狀態，歸還連線時不重置；新增這類用法前要先改掉這項假設。
- **資料庫暫時性錯誤**：請求回 503。每個副本對每種錯誤（日誌的 `Kind`：SQLSTATE 或連線錯誤類型）每 10 秒最多記一筆 Error，
  內含這段期間另外失敗的請求數。`40P01`（死結）、`TimeoutException`（逾時）不是停機，依端點查原因。
- **503**：Gateway 收到 503、逾時或連不上時一律不放行請求。503 可依 `Retry-After` 重送；簽章請求重送後若得到
  `SIGNATURE_REPLAYED`，代表前一次已記下 nonce，要請使用方重新簽章。指標
  `apikeymgmt.validation.shed`（meter `ApiKeyManagement.Validation`）持續增加代表需要加副本。
- **Redis 記憶體**：每次驗證約 210 bytes，乘上每秒驗證數與保留秒數。1,000 RPS、最長窗口 10 分鐘約 0.2 GB；窗口 24 小時約
  18 GB。
- **偵測規則**：`GEO_DISTANCE` 每 10 秒讀回窗口內全部明細，窗口越長、流量越大越吃 CPU，應設短。其他指標只取次數。
  這個指標要先設定 IP 網段與地點的對照，沒有對照的 IP 不會觸發：`GeoIp__Networks__0__Cidr`、`__City`、`__Country`、
  `__Latitude`、`__Longitude`，多筆就遞增索引。

## 身分提供者（OIDC）

依 ADR-036。API 與管理介面要一起切換；切換後舊的對稱金鑰 token 立即失效。

### IdP 端

1. 註冊 API 的 audience（例如 `apikeymgmt-api`），讓 access token 是帶 `aud` 的 JWT。不透明（opaque）的 access token 不支援。
2. 管理介面用 confidential client：授權碼＋PKCE（S256），**關閉 implicit 與 password grant**，redirect URI `<管理介面 origin>/api/auth/oidc/callback`，
   post-logout redirect URI `<管理介面 origin>/login`。client id 不可與 API 的 audience 相同，否則 ID token 也會被 API 收下。
3. access token 帶角色、`tenantId`、`consumerId` claim（名稱可對應）。這三者只能由管理者指派，使用者不得自行修改。
4. Gateway 等系統呼叫者各建一個 client credentials 的 client，依用途指派一個角色（見「系統帳號」），audience 同上。
5. access token 效期就是管理介面的登入時間（不使用 refresh token），建議 15 到 30 分鐘，最長 1 小時。
6. 全部人員使用 MFA，並依 [SOP-02](sop/sop-02-identity-provider.md) 申請單 F 段設定密碼、連續失敗與登入紀錄。本系統不會檢查 IdP 有沒有做到。
7. metadata 內的 `issuer` 要和 `Jwt__Authority` 相同，只容許結尾斜線不同。不同時 API 不採用它的金鑰，`/health/ready`
   回 503。
   - **Microsoft Entra ID**：用租戶專屬的 v2.0 網址 `https://login.microsoftonline.com/<tenant id>/v2.0`。`common` 與 `organizations` 的 metadata 寫的是範本
     `{tenantid}`，一定不符。API 的應用程式註冊還要在 manifest 把 `requestedAccessTokenVersion` 設為 `2`，預設會發 v1.0 權杖，issuer 不同而被拒
     （[Microsoft 文件](https://learn.microsoft.com/en-us/entra/identity-platform/access-tokens)）。
8. 簽章演算法：建議 ES384 或 PS256。也收 RS256／384／512、PS384／512、ES512。**不收 ES256**（ADR-055），access token 與 ID token 都一樣。IdP 只會簽 ES256 時無法使用，現象如下：
   - API 對帶這種 access token 的請求回 401。
   - 管理介面登入失敗。ID token 是 ES256 時，日誌有 `[oidc] code exchange failed: ID_TOKEN_ES256_NOT_ACCEPTED`。只有 access token 是 ES256 時沒有這一行，是 API 拒絕了它。

### 設定

| 元件 | 鍵 | 內容 |
|:-----|:---|:-----|
| API | `Jwt__Authority`、`Jwt__Audience` | issuer URL、audience；移除 `Jwt__SigningKey` |
| | `Jwt__Claims__Role`、`__TenantId`、`__ConsumerId` | 選填，預設 `role`、`tenantId`、`consumerId` |
| | `Jwt__RequireAccessTokenType` | 選填，預設 `false`：接受沒有 `typ`，或 `typ` 為 `JWT`、`at+jwt`、`application/at+jwt` 的權杖，其他一律拒絕。設 `true` 就只收後兩種，**先確認 IdP 對人員與系統帳號都會這樣發**。對稱金鑰模式也適用 |
| 管理介面 | `NUXT_OIDC_ISSUER` | 與 `Jwt__Authority` 相同 |
| | `NUXT_OIDC_CLIENT_ID`、`NUXT_OIDC_CLIENT_SECRET` | secret 放 Secret |
| | `NUXT_OIDC_SCOPE` | 選填，預設 `openid profile`；有些 IdP 要加 API 的 scope 才會發帶 audience 的 token |
| | `NUXT_OIDC_ROLE_CLAIM`、`_TENANT_ID_CLAIM`、`_CONSUMER_ID_CLAIM` | 選填，需與 API 的 `Jwt__Claims__*` 一致 |
| | `NUXT_APP_ORIGIN` | 使用者看到的 origin（不含路徑與結尾斜線）。redirect URI 只由它組出 |
| | `NUXT_OIDC_MAX_AGE_SECONDS` | 選填，預設 43200（12 小時），範圍 900–86400。見「登入時間」 |

管理介面設定了 issuer 就停用貼 token 登入；缺其他必填項目時拒絕啟動。

### 網路與代理

- API 與管理介面都要能連到 IdP。`deploy/k8s/base/networkpolicy.yaml` 把管理介面的 egress 限在 API 與 DNS，
  接 IdP 時要在 overlay 另加一條放行 IdP 的 `NetworkPolicy`。
- 管理介面等 API 的回應標頭最多 30 秒；下載期間 60 秒沒有進展就中斷，使用者會看到不完整的檔案（日誌
  `[bff] stream idle timeout`）。
- 使用者看到的網址必須等於 `NUXT_APP_ORIGIN`，換一個主機名稱開啟會在 callback 失敗。
- 從公司入口網站、IdP 的應用程式清單等**別的網站**點進登入網址時，會停在登入頁，要自己按「以公司帳號登入」。這是刻意的，連結請指向管理介面首頁。
- 管理介面除了 token 端點，也要連到 metadata 的 `jwks_uri` 取得公鑰。兩者主機不同時，egress 都要放行。
- 管理介面依 IdP 的 metadata 決定怎麼送 client secret：宣告只支援 `client_secret_post` 時放本文，其他情況用 Basic 標頭。
- session cookie 的大小限制見「Ingress 需求」。

### IdP 無法連線時

API 啟動時預抓簽章金鑰，失敗以退避重試（1 秒起倍增，最長 15 秒），每次記一筆 Warning。取得之前 `/health/ready` 回
503（滾動更新會停在舊版），帶 Bearer token 的請求回 503 `SERVICE_UNAVAILABLE`。取得過一次之後 IdP 中斷不影響
readiness，已快取的金鑰照常驗章。readiness 長時間不通時先查 `Jwt__Authority` 是否正確、API 能否以 https 連到它。日誌有 Error
`The identity provider metadata names another issuer than "Jwt:Authority"; its signing keys are not used` 時，連線是通的，是 issuer 不符：把
`Jwt__Authority` 改成 metadata 內的 `issuer` 值。這則 Error 只記一次，之後不再重複。執行中才變成不符時，API 沿用原本的金鑰。

### 本機試跑

```bash
docker compose --profile oidc up -d --build
(cd frontend && npx playwright install chromium && npm run test:e2e:oidc)
docker compose --profile oidc down -v
```

管理介面在 `http://localhost:3000`，Keycloak 在 `http://idp.localhost:18081`（瀏覽器把 `*.localhost` 解析到本機）。
假帳號 `platform-admin`、`security-admin`、`tenant-admin`、`consumer`，密碼與 Keycloak 管理員 `admin` 相同：
`dev-only-password`。帳號、client、claim 對應與簽章金鑰（ES384）定義在 `docker/keycloak/apikeymgmt-realm.json`。
`tenant-admin` 與 `consumer` 的 `tenantId`／`consumerId` 是固定的假值；要操作實際資料時，在 Keycloak 管理介面改成
建立出來的 ID。換埠時一併設定 `E2E_BASE_URL`、`E2E_API_URL`、`E2E_IDP_URL`。

## 系統帳號（ADR-041）

程式呼叫內部端點時，依用途使用不同的角色（`KeyValidator`、`LeakReporter`、`KeyLocker`），每個角色只能呼叫一個端點。角色與端點的對照見 [API 規格 §2.1](design/api-spec.md#21-認證與授權)。

- 接 IdP 時，一個權杖只能有一個本系統認得的角色，同時有兩個就回 401。所以切換時**不要在舊 client 上加新角色**，要另建
  client。對稱金鑰模式不做這項檢查，由簽發權杖的人負責。
- 全新的環境沒有舊呼叫者，部署時就設 `Jwt__AcceptLegacySystemRole` 為 `false`。
- 舊角色 `System` 能呼叫全部三個端點，只供過渡。`Jwt__AcceptLegacySystemRole` 預設 `true`；切換完成後設為 `false`，帶
  `System` 的權杖就一律回 401。步驟見 [SOP-03](sop/sop-03-machine-roles.md)。
- 還有誰在用舊角色：看指標 `apikeymgmt.auth.legacy_system_role` 是否還在增加，以及日誌裡的 Warning（每個呼叫者在每個副本
  第一次出現時記一筆，內含它的識別碼）。

## Scope 登錄

`ScopeRegistry:Scopes`（字串陣列，環境變數 `ScopeRegistry__Scopes__0`、`__1`…）列出可指派給金鑰的 scope，依 [PRD](design/prd.md) R-GOV-03。服務啟動時在接請求前寫入尚未存在的項目，多個實例同時啟動不會衝突。

- 每項去空白後須為 1 至 200 字元，否則拒絕啟動，訊息指出索引。寫成單一字串（漏寫索引）同樣拒絕啟動。
- 有設定項目時，資料庫須可連線且已套用 migration，否則啟動失敗。
- 只新增不刪除：從設定移除不會影響資料表與既有金鑰。要停用某個 scope，用 `PUT /api/v1/admin/scopes/{scope}/owner` 帶
  `{"teamId": null}`，之後不能再用它建立或輪替金鑰，既有金鑰仍有效。同步不會把停用的 scope 改回可用。
- 每個租戶最多同時有 50 個待核可的 scope，超過時註冊會回 409 `SCOPE_PENDING_LIMIT_EXCEEDED`。核可或拒絕後就能再註冊。
- 設定檔的 scope 是平台核可、無擁有者的。團隊自行註冊的 scope 要經 PlatformAdmin 核可才能使用（ADR-035 §6）。
- 設定檔的名稱已被團隊擁有或待核可時，啟動記一筆 Error 指出名稱，資料不變、服務照常啟動。處理方式：待核可者在
  管理介面（或 `POST /api/v1/admin/scopes/{scope}/reject`）拒絕；已擁有者確認是否誤註冊，要收回就用
  `PUT /api/v1/admin/scopes/{scope}/owner` 帶 `{"teamId": null}`（狀態變為停用），再以 `approve` 端點開放給所有租戶。
- 未設定且資料表為空時，啟動記一筆 Warning，此時無法建立任何金鑰。

## 請求簽章（ADR-037）

- `ScopeRegistry:RequireSignatureByDefault`（預設 `true`）：啟動時**新**寫入的設定檔 scope 是否需要簽章。既有列不受影響；開發用的 `appsettings.Development.json`、`docker-compose.yml` 與本機 overlay 設為 `false`。事後調整用 `PUT /api/v1/admin/scopes/{scope}/signature-requirement`。
- `SignatureValidation:AllowedAuthorities`（字串陣列，每項是主機名稱，非 443 才帶埠號）：有值時只接受清單內的 `authority`。非開發環境沒有設定時啟動記一筆 Warning；格式錯誤（漏寫索引、帶 `https://` 或路徑、萬用字元、一項寫多個）拒絕啟動。它是整個部署共用的全域清單，只能擋掉清單外的主機名稱，分不出清單內的哪一個服務在呼叫，因此擋不住簽章在清單內服務之間轉送。真正的防線是每個 Gateway 送固定的對外主機名稱（由自己的設定決定），不取使用方送來的 `Host`。
- 時鐘：`created` 容許落後 300 秒、超前 60 秒；API 與 Gateway 主機需 NTP 校時。
- nonce 存在 `SignatureNonces`，背景工作每分鐘刪除已不可能再被接受的列。`BackgroundJobs:Enabled=false` 的實例不清理；整個部署至少要有一個實例啟用。
- 開啟某 scope 的簽章要求後，驗證端立即生效；Gateway 快取中的 `Bearer` 驗證結果到失效事件或快取到期才消失（ADR-029 §4）。Gateway 要清哪些快取見 [SOP-04](sop/sop-04-gateway-integration.md) 步驟 13。
- 驗簽通過前的拒絕不歸屬任何金鑰、不觸發自動鎖定；改看指標 `apikeymgmt.signature.rejected`（meter `ApiKeyManagement.Signatures`，只帶 `reason`）。

常見失敗原因：`SIGNATURE_INVALID` 多半是 `authority` 用了改寫後的主機名稱、`path`／`query` 被解碼或重新編碼、漏簽必簽元件、簽章用了 DER 格式、時鐘偏差；`SIGNATURE_REPLAYED` 是逾時後照原樣重送。

## 資安處置：強制登出

讓某個人**已經拿到的所有登入權杖**立即失效。用在帳號被盜、人員離職，或懷疑登入狀態被複製。

- 「安全事件」頁：在使用者的那一列按「強制登出」，或按右上角「強制登出使用者」自己輸入識別碼（`sub`）。「安全告警」頁：對象是使用者的
  告警也有「強制登出」。原因必填。需要 PlatformAdmin 或 SecurityAdmin。API 是 `POST /api/v1/admin/users/sign-out`，body 為 `{"subject":"…","reason":"…"}`。
- **先在 IdP 停用帳號，再強制登出。** 只做強制登出的話，對方可以重新登入。
- 所有副本立即生效，操作會進稽核（「平台」範圍的「強制登出使用者」，`USER_SIGNED_OUT`）。可以重複執行。紀錄保留 365 天。
- 按下後 60 秒內重新登入的權杖仍會被拒，這是為了容許 IdP 時鐘稍快。登入頁會提示，請本人等一分鐘再登入。
- 拿到管理者權杖的人，也能反過來用它踢掉其他管理者。處理方式見 [SOP-09](sop/sop-09-credential-leak.md) C 段步驟 2。
- **對系統帳號無效。** 系統帳號走 [SOP-09](sop/sop-09-credential-leak.md) B 段。

## 資安處置：暫停金鑰

- 由 SecurityAdmin 或 PlatformAdmin 暫停的金鑰，租戶管理員不能自行恢復，但仍可撤銷。
- 租戶已經自己暫停的金鑰，資安人員再按一次「暫停」就會接手，之後只有資安層級能恢復。
- **輪替中的金鑰有新舊兩把，都能使用**。暫停時介面會要你選：只有這一把外洩就只停這一把，懷疑使用方本身有問題就兩把都停。
  用 API 時加上 `"includeRotationPair": true`，並確認回應的 `pairedKeyId` 有值；是 null 代表另一把沒有被暫停。恢復要逐把做。
- 要讓整個租戶停下來，改用暫停租戶。

## 資安處置：收回授權

收回授權（`POST …/access-grants/{grantId}/revoke`）只撤銷**掛著該授權**（`grantId`）的金鑰。沒有 `grantId` 的存量
金鑰不受影響、仍可通過驗證：例如 scope 指派擁有者之前發出的、或以 `force` 指派擁有者時保留下來的。它們只在下次
輪替時被擋（`SCOPE_NOT_GRANTED`）。

懷疑提供方的 API 遭濫用時，收回授權後再查出這類金鑰（把 `<提供方 teamId>` 換掉）：

```sql
SELECT DISTINCT k."Id", k."TenantId", k."ConsumerId", k."Name", k."Status", k."Scopes"
FROM "Teams" t
JOIN "ScopeRegistry" s ON s."OwnerTeamId" = t."Id"
JOIN "ApiKeys" k ON k."Scopes" ? s."ScopeName"
WHERE t."Id" = '<提供方 teamId>'
  AND k."GrantId" IS NULL
  AND k."Status" NOT IN ('Revoked', 'Expired')
  AND (k."TenantId", k."ConsumerId") <> (t."TenantId", t."ConsumerId");
```

確認後逐把撤銷（`POST /api/v1/tenants/{tenantId}/keys/{keyId}/revoke`，SecurityAdmin 或該租戶的管理者）。

## 死信

系統有兩處死信，處理方式不同。

### 消費端：RabbitMQ 的 `_error` 佇列

consumer 連同首次投遞共試 5 次（間隔約 2s／10s／30s／60s），仍失敗就把訊息移到
`audit-domain-event_error` 或 `monitoring-domain-event_error`。系統不會自動重送。

1. 從應用程式 Error 日誌找出失敗原因並修復。
2. 啟用 shovel 外掛（每個 broker 一次）：`rabbitmq-plugins enable rabbitmq_shovel rabbitmq_shovel_management`。
3. 開 management UI，進入 Queues → `<name>_error` → Move messages，Destination queue 填去掉 `_error` 的佇列名。
4. 確認 `_error` 佇列清空、原佇列沒有訊息再次進入 `_error`。

consumer 以 eventId 去重，重送已處理過的訊息不會重複生效。

### 發佈端：`OutboxMessages` 資料表

發佈失敗 5 次的事件設有 `DeadLetteredAt`。背景工作每小時逐筆重試（broker 連不上時每分鐘再看一次），成功即填 `ProcessedAt`；
進死信滿 7 天後停止，記一筆 Error，並在 `LastError` 前加上 `[abandoned] `。
payload 超過 8 MiB 的事件一開始就是這個狀態。

清理工作每日執行：已送出（含從死信補送成功）的事件保留 `Retention:Days`（預設 30 天）。**沒送出的事件不會自動刪除**，包括標記 `[abandoned]`
的：每一筆都是一筆缺漏的稽核。告警 `ApiKeyMgmtOutboxAbandoned` 會持續到處理完為止。

查詢尚未送出的死信：

```sql
SELECT "Sequence", "EventId", "EventType", "DeadLetteredAt", "Attempts", "LastError"
FROM "OutboxMessages"
WHERE "ProcessedAt" IS NULL AND "DeadLetteredAt" IS NOT NULL
ORDER BY "Sequence";
```

排除原因後，讓已放棄的事件重新進入每小時重試。payload 超限者重送不會成功；升級時因推不出 `TenantId` 而放棄的
舊事件，消費端同樣收不下。這兩種都不要套用：

```sql
UPDATE "OutboxMessages"
SET "DeadLetteredAt" = now(), "LastError" = NULL
WHERE "EventId" = '<event id>' AND "ProcessedAt" IS NULL;
```

永遠送不出去的那兩種，依序處理，不要只是刪掉：

1. 匯出留存：`psql … --csv -c "SELECT * FROM \"OutboxMessages\" WHERE \"EventId\" = '<event id>'" > <檔名>.csv`。檔案含個人資料，存放處要限制存取。
2. 開事件單，寫明稽核缺了哪一筆（時間、事件類型、操作者）與匯出檔的位置，由資安負責人確認。
3. 以擁有者帳號刪除：`DELETE FROM "OutboxMessages" WHERE "EventId" = '<event id>' AND "ProcessedAt" IS NULL;`

## 套用 migration

`dotnet ef` 只需要 `ConnectionStrings:Default`，不需要 Redis、RabbitMQ、金鑰等執行期設定。以擁有者帳號執行：

```bash
ConnectionStrings__Default="<擁有者連線字串>" \
  dotnet ef database update --project backend/src/Infrastructure --startup-project backend/src/Host
```

來源與 Host 相同：`appsettings.json`、`appsettings.<環境>.json`、user-secrets（僅 Development）、環境變數。
注意 `dotnet ef` 在未設 `ASPNETCORE_ENVIRONMENT` 時視為 Development；正式環境請明確設定，或如上直接給環境變數。

## 資料庫帳號

稽核紀錄在保存期限內不能修改或刪除，靠兩層保護：執行期帳號沒有 `UPDATE`、`DELETE`、`TRUNCATE` 權限，`AuditEntries` 上的 trigger 也會擋。
到期的只能由資料庫函式 `purge_audit_entries` 刪除，它拒絕刪除一年內的紀錄。資料表擁有者可以停用這些保護，所以執行期帳號：

- 不應是任何資料表的擁有者。migration 用另一個擁有者帳號執行。
- 不應具有 `TRUNCATE`、`TRIGGER` 權限，也不應是 superuser（superuser 可用 `session_replication_role` 繞過 trigger）。

API 啟動時會檢查：用的是擁有者或 superuser 帳號時，日誌有 Warning `tamper protection does not hold`。

PostgreSQL 15 起一般帳號不能在 `public` schema 建表，migration 帳號應是資料庫的擁有者（`CREATE DATABASE … OWNER`）。

以擁有者帳號授權。**要在第一次 migration 之前執行**：之後新增的資料表會自動帶權限，migration 也靠它判斷誰可以執行清除：

```sql
GRANT USAGE ON SCHEMA public TO <執行期帳號>;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO <執行期帳號>;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO <執行期帳號>;
ALTER DEFAULT PRIVILEGES FOR ROLE <擁有者> IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO <執行期帳號>;
ALTER DEFAULT PRIVILEGES FOR ROLE <擁有者> IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO <執行期帳號>;
```

- **先跑了 migration 才授權**：migration 會發出 NOTICE「沒有找到可寫入 AuditEntries 的非擁有者帳號」，之後每天的清理會失敗，日誌有 Error
  `Background job data retention failed`。以擁有者帳號補：

  ```sql
  GRANT EXECUTE ON FUNCTION purge_audit_entries(timestamptz) TO <執行期帳號>;
  REVOKE UPDATE, DELETE, TRUNCATE ON "AuditEntries" FROM <執行期帳號>;
  ```

- **之後任何時候重跑上面的 `GRANT … ON ALL TABLES`**：會把稽核表的修改權限給回去，要接著執行上面的 `REVOKE`。

擋不住的情況（ADR-046）：

- 資料表擁有者、superuser，或能更改資料庫主機時間的人。這些帳號不給應用程式使用。
- 拿到執行期帳號的人可以提早刪除**滿一年**的稽核，即使設定的期限更長。他會留下 `AUDIT_PURGED`，而且一年內刪不掉那一筆；系統每天檢查，發現超出設定期限的清除就通知。

需要更強的保證時，定期把稽核匯出到另一個不可改寫的儲存。
