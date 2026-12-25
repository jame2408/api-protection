# SOP-01 首次部署

做完會得到一套已上線的金鑰管理服務：管理介面可用公司帳號登入，金鑰能建立、驗證、撤銷，稽核查得到紀錄。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運 |
| 何時做 | 在一個新環境第一次部署時 |
| 需要的權限 | 叢集的 `apikeymgmt` namespace 管理權限；image registry 推送權限；PostgreSQL 管理帳號；DNS 與 TLS 憑證的申請權限 |
| 需要誰配合 | IdP 管理員（[SOP-02](sop-02-identity-provider.md)）、資安（[SOP-05](sop-05-secrets-and-pepper.md)）、Gateway 團隊（[SOP-04](sop-04-gateway-integration.md)） |

本文件的部署方式是接公司 IdP（身分提供者，OIDC 模式）。設定的原因與完整清單見[維運手冊](../operations.md)。

## 開始前確認

- [ ] 叢集是 Kubernetes 1.30 以上，CNI（叢集的網路元件）會執行 NetworkPolicy。
- [ ] 有 PostgreSQL 17、Redis、RabbitMQ 三個服務，叢集內連得到，且都能用加密連線。
- [ ] 已決定叢集內怎麼加密（service mesh 或會加密的 CNI）。API 只提供 HTTP，沒有這一層時金鑰會以明文經過叢集網路，見[傳輸加密](../operations.md#傳輸加密)。
- [ ] 所有節點以 NTP 校時。
- [ ] 工作機有 `docker`、`kubectl`、`openssl`、`psql`、`python3`、`curl`，並已取得要部署版本的原始碼。
- [ ] 要部署的版本，CI（自動檢查）是綠的。
- [ ] IdP 管理員已依 [SOP-02](sop-02-identity-provider.md) 步驟 1 至 3 完成設定，你手上有：issuer 網址、audience、管理介面的 client id 與 secret、`KeyValidator` 的 client id 與 secret、一個指派了 `PlatformAdmin`（平台管理員）角色的帳號。
- [ ] 管理介面的網域（例如 `admin.example.com`）與 TLS 憑證已備妥，叢集有仍在維護的 Ingress controller，選擇條件見 [Ingress 需求](../operations.md#ingress-需求)（不要新採用 ingress-nginx，它已停止維護）。
- [ ] 已決定機密放在哪個機密管理工具，以及誰保管 pepper 的離線副本（[SOP-05](sop-05-secrets-and-pepper.md)）。

## 步驟

以下 `<...>` 是要換成實際值的地方。

1. **建置並推送三個 image。** 在原始碼根目錄執行：

   ```bash
   docker build -f backend/Dockerfile --target api        -t <registry>/apikeymgmt/api:<版本> .
   docker build -f backend/Dockerfile --target migrations -t <registry>/apikeymgmt/migrations:<版本> .
   docker build -t <registry>/apikeymgmt/web:<版本> frontend
   docker push <registry>/apikeymgmt/api:<版本>
   docker push <registry>/apikeymgmt/migrations:<版本>
   docker push <registry>/apikeymgmt/web:<版本>
   ```

   成功：三次 push 各回報一個 `sha256:` 摘要，把它記下來。失敗：修正後重做，不要繼續。

2. **建立資料庫帳號與資料庫。** 要有兩個帳號：擁有者（只給 migration 與備份用）與執行期（給 API 用）。把下面存成 `accounts.sql`：

   ```sql
   CREATE ROLE apikeymgmt_owner LOGIN;
   CREATE ROLE apikeymgmt_app LOGIN;
   \password apikeymgmt_owner
   \password apikeymgmt_app
   CREATE DATABASE apikeymgmt OWNER apikeymgmt_owner;
   \connect apikeymgmt
   GRANT USAGE ON SCHEMA public TO apikeymgmt_app;
   ALTER DEFAULT PRIVILEGES FOR ROLE apikeymgmt_owner IN SCHEMA public
     GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO apikeymgmt_app;
   ALTER DEFAULT PRIVILEGES FOR ROLE apikeymgmt_owner IN SCHEMA public
     GRANT USAGE, SELECT ON SEQUENCES TO apikeymgmt_app;
   ```

   以 PostgreSQL 管理帳號執行。`PGSSLROOTCERT` 是資料庫的 CA 憑證檔，向服務商或管理者取得；由公開 CA 簽發時填 `system`。

   ```bash
   PGSSLMODE=verify-full PGSSLROOTCERT=<資料庫 CA 檔> \
     psql -v ON_ERROR_STOP=1 -h <主機> -U <管理帳號> -d postgres -f accounts.sql
   ```

   **這一步一定要在步驟 13 的 migration 之前完成**，migration 靠這些授權判斷誰可以清除到期的稽核。

   成功：兩次密碼提示都輸入完成，指令沒有 `ERROR`。密碼立即存進機密管理工具。若管理帳號無法代 `apikeymgmt_owner` 設定預設權限（代管資料庫常見），先執行 `GRANT apikeymgmt_owner TO <管理帳號>;`。

3. **產生機密。** 依 [SOP-05](sop-05-secrets-and-pepper.md)「產生 pepper」產生 pepper 並完成雙重保存。另外產生管理介面的 session 密碼：

   ```bash
   openssl rand -base64 48
   ```

   成功：兩個值都已存進機密管理工具，pepper 的指紋已記錄。

4. **建立 namespace。**

   ```bash
   kubectl create namespace apikeymgmt
   kubectl label namespace apikeymgmt pod-security.kubernetes.io/enforce=restricted
   ```

   成功：兩行分別顯示 `created` 與 `labeled`。

5. **建立三個 Secret。** 在版本庫以外的目錄準備三個檔案，每行 `鍵=值`，值不加引號。

   `api.env`：

   ```text
   ConnectionStrings__Default=Host=<主機>;Database=apikeymgmt;Username=apikeymgmt_app;Password=<密碼>;SSL Mode=VerifyFull;Root Certificate=<CA 憑證路徑>
   Redis__ConnectionString=<主機>:<埠>,password=<密碼>,ssl=true
   RabbitMq__Host=amqps://<帳號>:<密碼>@<主機>:5671/
   ApiKeyHashing__Pepper=<步驟 3 的 pepper>
   ```

   若要告警通知，加一行 `Notifications__WebhookUrl=<網址>`（見 [SOP-07](sop-07-monitoring-and-notification.md)）。**不要放 `Jwt__SigningKey`**：它和 OIDC 模式互斥，兩個都有時 API 拒絕啟動。`Root Certificate` 指的是 API 容器內的路徑；資料庫憑證由公開 CA 簽發時省略這一段。私有 CA 要在 overlay 把憑證掛進 API 容器。

   `migration.env`：

   ```text
   ConnectionStrings__Default=Host=<主機>;Database=apikeymgmt;Username=apikeymgmt_owner;Password=<密碼>;SSL Mode=VerifyFull
   ```

   `web.env`：

   ```text
   NUXT_SESSION_PASSWORD=<步驟 3 的 session 密碼>
   NUXT_OIDC_CLIENT_SECRET=<管理介面的 client secret>
   ```

   建立並刪除檔案：

   ```bash
   kubectl -n apikeymgmt create secret generic apikeymgmt-api --from-env-file=api.env
   kubectl -n apikeymgmt create secret generic apikeymgmt-migration --from-env-file=migration.env
   kubectl -n apikeymgmt create secret generic apikeymgmt-web --from-env-file=web.env
   rm api.env migration.env web.env
   ```

   成功：三行 `secret/... created`。TLS 憑證的 Secret 由憑證管理工具建立；手動建立用 `kubectl -n apikeymgmt create secret tls <名稱> --cert=<憑證檔> --key=<私鑰檔>`。

6. **建立自己的 overlay（環境專用的部署設定）。**

   ```bash
   cp -R deploy/k8s/overlays/example deploy/k8s/overlays/<環境名>
   ```

   改 `kustomization.yaml`：
   - `images` 的 `newName` 改成自己的 registry；把 `newTag` 換成 `digest: sha256:<步驟 1 的摘要>`。
   - 取消 `components` 兩行的註解（`oidc` 放行管理介面連 IdP；`web-ingress` 只讓 Ingress controller 連管理介面）。
   - `resources` 加 `- ingress.yaml`。
   - `patches` 加 `- path: web-configmap-patch.yaml`。

7. **填 API 設定。** `api-configmap-patch.yaml` 的 `data` 改成：

   ```yaml
   data:
     Jwt__Authority: "<issuer 網址，https>"
     Jwt__Audience: "apikeymgmt-api"
     Jwt__AcceptLegacySystemRole: "false"
     ScopeRegistry__Scopes__0: "ops:canary"
     ScopeRegistry__Scopes__1: "<第一個業務 scope，例如 orders:read>"
     SignatureValidation__AllowedAuthorities__0: "<使用方呼叫業務 API 的對外主機名稱，例如 api.example.com>"
   ```

   `SignatureValidation__AllowedAuthorities` 列出 Gateway 對外的全部主機名稱，多個就用 `__1`、`__2` 往下加；一項一個，不含 `https://` 與路徑，不支援萬用字元。這是第二道防線：萬一 Gateway 誤把使用方送來的 `Host` 當成主機名稱，不在清單內的會被擋下。向 Gateway 團隊取得清單；只用 Bearer 金鑰時也照填，步驟 15 才不會有警告。

   `Jwt__AcceptLegacySystemRole` 關閉舊版的全能角色 `System`；全新環境沒有人在用，一開始就關。scope 是「金鑰可以做什麼」的名稱。`ops:canary` 專給部署驗證與還原驗證用，不要給任何業務使用。IdP 的 claim 名稱不是 `role`、`tenantId`、`consumerId` 時，另加 `Jwt__Claims__Role`、`Jwt__Claims__TenantId`、`Jwt__Claims__ConsumerId`。指標匯出設定見 [SOP-07](sop-07-monitoring-and-notification.md)。

8. **填管理介面設定。** 在同一目錄新增 `web-configmap-patch.yaml`：

   ```yaml
   apiVersion: v1
   kind: ConfigMap
   metadata:
     name: apikeymgmt-web
   data:
     NUXT_OIDC_ISSUER: "<issuer 網址，與 Jwt__Authority 相同>"
     NUXT_OIDC_CLIENT_ID: "<管理介面的 client id>"
     NUXT_APP_ORIGIN: "https://<管理介面網域>"
   ```

   `NUXT_APP_ORIGIN` 不含路徑，結尾沒有斜線。IdP 要求特定 scope 才發 audience 時，另加 `NUXT_OIDC_SCOPE`。

9. **寫 Ingress（對外入口）。** 先向叢集管理者確認 controller 的 IngressClass 名稱與所在的 namespace，再於同一目錄新增 `ingress.yaml`：

   ```yaml
   apiVersion: networking.k8s.io/v1
   kind: Ingress
   metadata:
     name: apikeymgmt-web
     annotations: {}   # 依 controller 填入下表的設定
   spec:
     ingressClassName: <IngressClass 名稱>
     tls:
       - hosts: ["<管理介面網域>"]
         secretName: <TLS 憑證的 Secret 名稱>
     rules:
       - host: <管理介面網域>
         http:
           paths:
             - path: /
               pathType: Prefix
               backend:
                 service:
                   name: apikeymgmt-web
                   port:
                     number: 3000
   ```

   **`/api/internal/`、`/internal/`、`/health/` 三類 API 路徑絕不可經 Ingress 對外。** 只在外部系統需要直接呼叫管理 API 時，才另建一個指向 `apikeymgmt-api:8080` 的 Ingress，路徑只能是 `/api/v1/`，並在 Ingress controller 的 Pod 加 label `apikeymgmt/api-client: "true"`（否則 NetworkPolicy 會擋掉它到 API 的連線）。這個網域**只開 https，http 直接拒絕、不轉址**。

   接著用你的 controller 的方式，逐項做到（Traefik 與 HAProxy 的寫法見 [Ingress 需求](../operations.md#ingress-需求)）：

   | 要達成什麼 | 沒做會怎樣 |
   |:-----|:-----|
   | 管理介面只收公司網路或 VPN 的來源 | 任何人都能嘗試登入 |
   | 只開 TLS 1.2 與 1.3，1.2 只用 ECDHE 加 AEAD 的套件 | 過時的加密方式仍可使用 |
   | 回應標頭可到 16k，請求標頭單行可到 8k | 登入後出現 502 或 431 |
   | 請求內容可到 1 MiB | 較大的請求被擋 |
   | 保留 `Host`，把來源位址加進 `X-Forwarded-For` | 儲存時被拒；稽核記到的是代理位址 |

   啟用 `web-ingress` component 時，還要把它放行的 namespace 改成 controller 所在的 namespace（[patch 寫法](../operations.md#networkpolicy)）。不改的話，除非 controller 剛好在 `ingress-nginx`，否則管理介面會連不上。

10. **設定可信代理（讓稽核記到使用者的真實位址）。** 向叢集管理者取得管理介面 Pod 與 Ingress controller 所在的網段，加進 `api-configmap-patch.yaml`：

    ```yaml
      ForwardedHeaders__KnownNetworks__0: "<管理介面 Pod 網段>"
      ForwardedHeaders__KnownNetworks__1: "<Ingress 網段>"
      ForwardedHeaders__ForwardLimit: "2"
    ```

    管理介面前面沒有 Ingress 時，只列第一個網段，不設 `ForwardLimit`。網段只列代理實際所在的範圍：範圍內的呼叫端可以自行指定來源位址。詳見[可信代理與反向代理](../operations.md#可信代理與反向代理)。

11. **通知 Gateway 團隊加 label。** 呼叫驗證端點的 Gateway Pod 要有 `apikeymgmt/api-client: "true"`。其餘串接依 [SOP-04](sop-04-gateway-integration.md)。

12. **檢查 overlay 能產出清單。**

    ```bash
    kubectl kustomize deploy/k8s/overlays/<環境名> > /dev/null && echo ok
    ```

    成功：印出 `ok`。失敗：依錯誤訊息修正 YAML。

13. **跑 migration（建立資料表）。**

    ```bash
    kubectl apply -k deploy/k8s/overlays/<環境名> -l app.kubernetes.io/component=migration
    kubectl -n apikeymgmt wait --for=condition=complete --timeout=10m job/apikeymgmt-migration
    ```

    成功：`job.batch/apikeymgmt-migration condition met`。失敗：`kubectl -n apikeymgmt logs job/apikeymgmt-migration` 看原因；修正後 `kubectl -n apikeymgmt delete job apikeymgmt-migration` 再重做本步。

14. **部署其餘資源。**

    ```bash
    kubectl apply -k deploy/k8s/overlays/<環境名>
    kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
    kubectl -n apikeymgmt rollout status deployment/apikeymgmt-web
    ```

    成功：兩個 `successfully rolled out`。失敗：`kubectl -n apikeymgmt logs deployment/apikeymgmt-api`。訊息 `Missing or invalid configuration: ...` 會列出錯的鍵名。API 一直未就緒，多半是連不到資料庫或 IdP；`grep 'names another issuer'` 找得到紀錄時，把 `Jwt__Authority` 改成 IdP metadata 內的 `issuer` 值（Microsoft Entra ID 見[IdP 端](../operations.md#idp-端)第 7 點）。

15. **檢查 API 健康狀態與警告。** 另開一個終端機執行 `kubectl -n apikeymgmt port-forward service/apikeymgmt-api 18080:8080`（本步到步驟 20 都要開著），然後：

    ```bash
    curl -s -w ' %{http_code}\n' http://127.0.0.1:18080/health/ready
    kubectl -n apikeymgmt logs deployment/apikeymgmt-api | grep 'Configuration:'
    kubectl -n apikeymgmt logs deployment/apikeymgmt-web | grep -F '[config]'
    ```

    成功：`Healthy 200`，第二個指令沒有輸出。第三個指令只會有 `NUXT_API_BASE_URL 是 http`：API 還沒有內建 HTTPS，已用 service mesh 或 CNI 加密這段連線時可以接受，否則先回頭處理。其他輸出都要修正。

    日誌是 JSON，設定名稱的引號顯示成 `\u0022`。第二個指令有輸出時：「does not require TLS to a verified server」代表資料庫連線沒有驗證伺服器，步驟 5 要用 `VerifyFull`，`Require` 也會警告；「does not use TLS」代表 Redis 或 RabbitMQ 沒有加密；「Jwt:SigningKey… is in use」代表還沒接 IdP；「WebhookUrl… does not use TLS」代表通知網址是 http；「AcceptLegacySystemRole」或「AllowedAuthorities」代表步驟 7 漏了這個設定。改掉再部署。

16. **登入管理介面。** 用瀏覽器開 `https://<管理介面網域>`，按「以公司帳號登入」，用平台管理員帳號登入。成功：右上角顯示「平台管理員」。失敗訊息「這個帳號沒有可使用管理介面的角色」代表 IdP 沒有指派角色（[SOP-02](sop-02-identity-provider.md)）。

17. **建立驗證用租戶、Consumer、canary 金鑰。**
    1. 「租戶」→「建立租戶」，名稱 `ops-canary`。
    2. 「Consumer」→ 上方「租戶」選 `ops-canary` →「註冊 Consumer」，名稱 `canary`。
    3. 「Scope」→「清單」選「無主」（預設只列待核可的）→ 找到 `ops:canary` →「取消簽章要求」→「確認取消」。
    4. 「金鑰」→ 租戶選 `ops-canary` →「建立金鑰」：Consumer `canary`、名稱 `canary`、環境 `Production`、scope 只勾 `ops:canary`、憑證類型「Bearer 金鑰」、到期時間選 11 個月後（上限是 365 天）。
    5. 把完整金鑰存進機密管理工具，再按「我已保存，關閉」。

    成功：金鑰清單出現 `canary`，狀態「啟用中」。把到期日登記到例行維護清單（[SOP-12](sop-12-routine-maintenance.md)）。

18. **取得 `KeyValidator` 權杖並驗證 canary 金鑰。** `<token 端點>` 是 `<issuer>/.well-known/openid-configuration` 回應中的 `token_endpoint`。

    ```bash
    read -rs CLIENT_SECRET      # 貼上 KeyValidator client 的 secret
    read -rs CANARY_KEY         # 貼上 canary 金鑰
    TOKEN=$(curl -sS <token 端點> -d grant_type=client_credentials -d client_id=<KeyValidator client id> \
      --data-urlencode "client_secret=$CLIENT_SECRET" \
      | python3 -c 'import sys,json;print(json.load(sys.stdin)["access_token"])')
    curl -s -w ' %{http_code}\n' http://127.0.0.1:18080/api/internal/v1/validate-key \
      -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
      -d "{\"apiKey\":\"$CANARY_KEY\",\"sourceIp\":\"192.0.2.1\",\"requestedScope\":\"ops:canary\"}"
    ```

    成功：`"valid":true` 與 `200`。IdP 要求 scope 參數時在 token 請求加 `-d scope=<值>`。其他結果：

    | 回應 | 原因 |
    |:-----|:-----|
    | `401` | 權杖的 issuer 或 audience 不符，或權杖帶了兩個本系統的角色 |
    | `403` | 這個 client 沒有 `KeyValidator` 角色 |
    | `200` 且 `errorCode` 為 `KEY_NOT_FOUND` | 金鑰貼錯，或 pepper 與建立金鑰時不同 |
    | `200` 且 `SIGNATURE_REQUIRED` | 步驟 17 第 3 項沒做 |

19. **撤銷一把試用金鑰。** 依步驟 17 第 4 項再建一把名稱 `revoke-test` 的金鑰，點進詳情 →「撤銷」→ 原因填「部署驗證」→ 勾「我了解撤銷無法復原」→「確認撤銷」。用步驟 18 的 `curl`（`apiKey` 換成這把）呼叫。成功：`"valid":false` 與 `KEY_REVOKED`。**不要撤銷 canary 金鑰**，還原演練要用它。

20. **確認稽核有紀錄。** 「稽核」→ 紀錄範圍「租戶」→ 租戶 `ops-canary`。成功：看得到「建立金鑰」與「撤銷金鑰」。再到「安全事件」頁查「管理介面登入成功」，確認來源是你的電腦位址而不是叢集內部位址；不是時回步驟 10。

21. **清掉工作機的暫存值。** `unset CLIENT_SECRET CANARY_KEY TOKEN`，並停掉 port-forward。

22. **完成後續事項。** 依序做：[SOP-07](sop-07-monitoring-and-notification.md)（告警通知）、[SOP-06](sop-06-backup-restore-drill.md)（每日備份與第一次還原演練）、[SOP-11](sop-11-capacity-check.md)（容量驗證）。三項完成前不要讓正式流量進來。

## 驗收

- [ ] `kubectl -n apikeymgmt get deployment` 顯示兩個 Deployment 的就緒數等於副本數。
- [ ] `/health/ready` 回 `200`。
- [ ] API 日誌沒有 `Configuration:` 警告。
- [ ] 平台管理員能以公司帳號登入管理介面。
- [ ] canary 金鑰驗證回 `"valid":true`；撤銷的試用金鑰回 `KEY_REVOKED`。
- [ ] 稽核頁有建立與撤銷的紀錄。
- [ ] 從叢集外呼叫 `https://<管理介面網域>/api/internal/v1/validate-key` 不會回驗證結果。
- [ ] 每個對外網域都通過 TLS 檢查；API 網域的 http 被拒絕。
- [ ] 管理介面與 Gateway 到 API 的連線已加密，或資安負責人已書面接受風險。
- [ ] pepper 已雙重保存且指紋已核對（[SOP-05](sop-05-secrets-and-pepper.md)）。
- [ ] SOP-06、07、11 已完成。

## 出問題時

- **停下來**：Gateway 還沒接上前，本服務沒有正式流量，任何一步失敗都可以停在原地修正。Gateway 已接上時，`kubectl -n apikeymgmt scale deployment/apikeymgmt-api --replicas=0`，Gateway 必須因此拒絕請求。
- **退回原狀**：`kubectl delete namespace apikeymgmt`。**這會刪除所有部署資源與 Secret**；先確認 pepper 在機密管理工具裡還有一份。資料庫要重來時 `DROP DATABASE apikeymgmt;`，**資料庫內的所有租戶、金鑰與稽核會永久消失**，只能在還沒有正式資料時做。
- **找誰**：IdP 問題找 IdP 管理員；叢集與網路問題找叢集管理者；機密問題找資安。

## 紀錄

| 欄位 | 內容 |
|:-----|:-----|
| 日期 | |
| 執行人 | |
| 環境 | |
| 版本與三個 image 的 digest | |
| pepper 指紋 | |
| canary 金鑰到期日 | |
| 驗收結果（通過／未通過項目） | |
