# SOP-01 首次部署

做完會得到一套已上線的金鑰管理服務：管理介面可用公司帳號登入，金鑰能建立、驗證、撤銷，稽核查得到紀錄。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運 |
| 何時做 | 在一個新環境第一次部署時 |
| 需要的權限 | 叢集的 `apikeymgmt` namespace 管理權限；image registry 推送權限；PostgreSQL 管理帳號；DNS 與 TLS 憑證的申請權限。步驟 4 建立 namespace、步驟 9 加標籤要由叢集管理者執行 |
| 需要誰配合 | IdP 管理員（[SOP-02](sop-02-identity-provider.md)）、資安（[SOP-05](sop-05-secrets-and-pepper.md)）、Gateway 團隊（[SOP-04](sop-04-gateway-integration.md)） |

本文件的部署方式是接公司 IdP（身分提供者，OIDC 模式）。設定的原因與完整清單見[維運手冊](../operations.md)。

## 開始前確認

- [ ] 叢集是 Kubernetes 1.30 以上，CNI（叢集的網路元件）會執行 NetworkPolicy。
- [ ] 有 PostgreSQL 17、Redis、RabbitMQ 三個服務，叢集內連得到，且都能用加密連線。
- [ ] RabbitMQ 已為 API 建立專用帳號，在要使用的 vhost 有 configure、write、read 三項權限（`rabbitmqctl add_user <帳號> <密碼>`，再 `rabbitmqctl set_permissions -p / <帳號> '.*' '.*' '.*'`；代管服務用它的管理介面設定）。密碼用 `openssl rand -hex 24` 產生，避開特殊字元；沿用既有密碼時見步驟 5 的編碼說明。
- [ ] PostgreSQL 的 `shared_buffers` 設為資料庫主機記憶體的四分之一左右，不要用預設的 128 MB：太小時，背景清理會讓金鑰驗證偶爾停頓。改這個值要重啟資料庫，所以上線前先設好。
- [ ] 已決定叢集內怎麼加密。本文件用 **API 內建 HTTPS**，不需要額外元件；已有 service mesh 時可以改用它，差異在步驟 5、6 標明。沒有加密時，完整的金鑰會以明文經過叢集網路，見[叢集內加密](../operations.md#叢集內加密)。
- [ ] 所有節點以 NTP 校時。
- [ ] 工作機有 `docker`、`kubectl`、`openssl`、`psql`、`python3`、`curl`，並已取得要部署版本的原始碼。
- [ ] 工作機的終端機是 zsh（macOS 預設）時，每開一個終端機先執行 `setopt interactive_comments`，否則指令中 `#` 開頭的說明會出錯。
- [ ] 要部署的版本，CI（自動檢查）是綠的。
- [ ] IdP 管理員已依 [SOP-02](sop-02-identity-provider.md) 步驟 1 至 3 完成設定，你手上有：issuer 網址、audience、管理介面的 client id 與 secret、`KeyValidator` 的 client id（用 client secret 時附 secret；用 `private_key_jwt` 或 mTLS 時，請 Gateway 團隊在步驟 18 代取一張權杖）、一個指派了 `PlatformAdmin`（平台管理員）角色的帳號。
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

   成功：兩個值都已存進機密管理工具；pepper 兩份副本的指紋相同，且已記錄。

4. **建立 namespace。**

   ```bash
   kubectl create namespace apikeymgmt
   kubectl label namespace apikeymgmt pod-security.kubernetes.io/enforce=restricted
   ```

   成功：兩行分別顯示 `created` 與 `labeled`。

5. **建立 Secret 與叢集內憑證。** 在版本庫以外的目錄準備三個檔案，每行 `鍵=值`，值不加引號。

   `api.env`：

   ```text
   ConnectionStrings__Default=Host=<主機>;Database=apikeymgmt;Username=apikeymgmt_app;Password=<密碼>;SSL Mode=VerifyFull;Root Certificate=<CA 憑證路徑>
   Redis__ConnectionString=<主機>:<埠>,password=<密碼>,ssl=true
   RabbitMq__Host=amqps://<帳號>:<密碼>@<主機>:5671/
   ApiKeyHashing__Pepper=<步驟 3 的 pepper>
   ```

   RabbitMQ 的帳號或密碼含 `/`、`+`、`@`、`:`、`#`、`?`、`%` 時，要先做百分比編碼（例如 `/` 寫成 `%2F`），否則 API 會因 `"RabbitMq:Host" (expected an amqp URI)` 拒絕啟動，或用錯的密碼連線。Redis 密碼不能含 `,`，資料庫密碼不能含 `;`；三者都建議只用英數字。

   若要告警通知，加一行 `Notifications__WebhookUrl=<網址>`（見 [SOP-07](sop-07-monitoring-and-notification.md)）。**不要放 `Jwt__SigningKey`**：它和 OIDC 模式互斥，兩個都有時 API 拒絕啟動。`Root Certificate` 指的是容器內的路徑：資料庫憑證由公開 CA 簽發時省略這一段；由私有 CA 簽發時填 `/ca-bundle/ca.crt`，並做下面的「使用私有 CA 時」。

   `migration.env`：

   ```text
   ConnectionStrings__Default=Host=<主機>;Database=apikeymgmt;Username=apikeymgmt_owner;Password=<密碼>;SSL Mode=VerifyFull;Root Certificate=<CA 憑證路徑>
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

   成功：三行 `secret/... created`。依 SOP-05「核對副本」步驟 1 算出叢集內 pepper 的指紋，要和步驟 3 記下的相同。管理介面對外的 TLS 憑證由憑證管理工具建立；手動建立用 `kubectl -n apikeymgmt create secret tls <名稱> --cert=<憑證檔> --key=<私鑰檔>`。

   **再建立 API 在叢集內用的憑證**（用 service mesh 加密時跳過）。叢集有 cert-manager 之類的工具時，由它簽發同樣名稱的 Secret 並自動更新，只要自己建最後一個 ConfigMap。手動做：

   ```bash
   # 只給這個用途的 CA，效期 5 年
   openssl req -x509 -newkey rsa:3072 -nodes -days 1825 -subj /CN=apikeymgmt-internal-ca \
     -addext basicConstraints=critical,CA:TRUE -addext keyUsage=critical,keyCertSign \
     -keyout ca.key -out ca.crt
   # API 的憑證，效期 1 年
   openssl req -newkey rsa:2048 -nodes -subj /CN=apikeymgmt-api -keyout tls.key -out tls.csr
   printf 'subjectAltName=DNS:apikeymgmt-api,DNS:apikeymgmt-api.apikeymgmt.svc,DNS:apikeymgmt-api.apikeymgmt.svc.cluster.local\nextendedKeyUsage=serverAuth\n' > san.cnf
   openssl x509 -req -in tls.csr -CA ca.crt -CAkey ca.key -CAcreateserial -days 365 -extfile san.cnf -out tls.crt
   openssl verify -CAfile ca.crt tls.crt

   kubectl -n apikeymgmt create secret tls apikeymgmt-api-tls --cert=tls.crt --key=tls.key
   kubectl -n apikeymgmt create configmap apikeymgmt-api-ca --from-file=ca.crt
   ```

   成功：`tls.crt: OK`，以及 `secret/apikeymgmt-api-tls created`、`configmap/apikeymgmt-api-ca created`。把 `ca.key` 與 `ca.crt` 存進機密管理工具（明年更新憑證要用），再刪掉工作機上的檔案：`rm ca.key ca.srl tls.key tls.csr san.cnf`。把 `ca.crt` 交給 Gateway 團隊，它不是機密。兩張憑證的到期日登記到例行維護清單。

   **使用私有 CA 時**：PostgreSQL、Redis、RabbitMQ、IdP、通知接收端，**只要有一個**的憑證是公司內部或自簽的 CA 簽發，就要做；全部都是公開 CA 時跳過。把那些 CA 的憑證與上面的 `ca.crt` 接成一個檔案（沒有私鑰）：

   ```bash
   cat ca.crt <資料庫 CA> <Redis CA> <RabbitMQ CA> <IdP CA> <通知接收端 CA> > bundle.crt
   kubectl -n apikeymgmt create configmap apikeymgmt-ca-bundle --from-file=ca.crt=bundle.crt \
     --dry-run=client -o yaml | kubectl apply -f -
   ```

   由公開 CA 簽發的那幾項從指令拿掉。成功：`configmap/apikeymgmt-ca-bundle created`。步驟 6 另外啟用 `private-ca`。

   之後要增減 CA 時，先用 `kubectl -n apikeymgmt get configmap apikeymgmt-api-ca -o jsonpath='{.data.ca\.crt}' > ca.crt` 取回 `ca.crt`，再重做這兩行（會顯示 `configured`），並重啟兩個 Deployment（指令見步驟 15）。**漏了 Redis、RabbitMQ 或通知接收端的 CA 時，服務看起來一切正常**，步驟 15 會檢查前兩者，通知由 [SOP-07](sop-07-monitoring-and-notification.md) 步驟 8 檢查。

6. **建立自己的 overlay（環境專用的部署設定）。**

   ```bash
   cp -R deploy/k8s/overlays/example deploy/k8s/overlays/<環境名>
   ```

   改 `kustomization.yaml`：
   - `images` 的 `newName` 改成自己的 registry；把 `newTag` 換成 `digest: sha256:<步驟 1 的摘要>`。
   - 把註解掉的 `components` 改成下面這樣。用 service mesh 加密時拿掉 `api-tls`；步驟 5 建了 `apikeymgmt-ca-bundle` 時，拿掉最後一行開頭的 `# `。

     ```yaml
     components:
       - ../../components/oidc          # 放行管理介面連 IdP
       - ../../components/web-ingress   # 管理介面只收 Ingress controller 的連線，步驟 9 要加標籤
       - ../../components/api-tls       # API 在叢集內提供 https
       # - ../../components/private-ca  # 信任私有 CA；要放在 api-tls 之後
     ```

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

   `Jwt__AcceptLegacySystemRole` 關閉舊版的全能角色 `System`；全新環境沒有人在用，一開始就關。scope 是「金鑰可以做什麼」的名稱。`ops:canary` 專給部署驗證與還原驗證用，不要給任何業務使用。IdP 的 claim 名稱不是 `role`、`tenantId`、`consumerId` 時，另加 `Jwt__Claims__Role`、`Jwt__Claims__TenantId`、`Jwt__Claims__ConsumerId`。指標匯出設定見 [SOP-07](sop-07-monitoring-and-notification.md)。用 service mesh 加密，而且確認已設成只接受加密連線時，另加 `Security__InternalTrafficEncrypted: "true"`。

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

   `NUXT_APP_ORIGIN` 不含路徑，結尾沒有斜線。IdP 要求特定 scope 才發 audience 時，另加 `NUXT_OIDC_SCOPE`。用 service mesh 加密時，另加 `NUXT_INTERNAL_TRAFFIC_ENCRYPTED: "true"`。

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

   **`/api/internal/`、`/internal/`、`/health/` 三類 API 路徑絕不可經 Ingress 對外。** 只在外部系統需要直接呼叫管理 API 時，才另建一個指向 `apikeymgmt-api:8080` 的 Ingress，路徑只能是 `/api/v1/`，並在 Ingress controller 的 Pod 加 label `apikeymgmt/api-client: "true"`（否則 NetworkPolicy 會擋掉它到 API 的連線）。這個網域**只開 https，http 直接拒絕、不轉址**。啟用了 `api-tls` 時，這個 Ingress 轉送到 API 也要用 https 並信任 `apikeymgmt-api-ca` 的 CA：完整的 Traefik 寫法見[維運手冊](../operations.md#例traefik)，其他的看 controller 的文件。

   接著用你的 controller 的方式，逐項做到（Traefik 與 HAProxy 的寫法見 [Ingress 需求](../operations.md#ingress-需求)；範例中的其他資源一起放進 `ingress.yaml`，以 `---` 分隔）：

   | 要達成什麼 | 沒做會怎樣 |
   |:-----|:-----|
   | 管理介面只收公司網路或 VPN 的來源 | 任何人都能嘗試登入 |
   | 只開 TLS 1.2 與 1.3，1.2 只用 ECDHE 加 AEAD 的套件 | 過時的加密方式仍可使用 |
   | 回應標頭可到 16k，請求標頭單行可到 8k | 登入後出現 502 或 431 |
   | 請求內容可到 1 MiB | 較大的請求被擋 |
   | 保留 `Host`，把來源位址加進 `X-Forwarded-For` | 儲存時被拒；稽核記到的是代理位址 |

   最後在 controller 所在的 namespace 加標籤，`web-ingress` component 才會放行它：

   ```bash
   kubectl label namespace <controller 的 namespace> apikeymgmt/ingress-controller=true
   ```

   成功：顯示 `labeled`。沒加的話，步驟 16 會連不上管理介面。

10. **設定可信代理（讓稽核記到使用者的真實位址）。** 向叢集管理者取得管理介面 Pod 與 Ingress controller 所在的網段，加進 `api-configmap-patch.yaml`：

    ```yaml
      ForwardedHeaders__KnownNetworks__0: "<管理介面 Pod 網段>"
      ForwardedHeaders__KnownNetworks__1: "<Ingress 網段>"
      ForwardedHeaders__ForwardLimit: "2"
    ```

    管理介面前面沒有 Ingress 時，只列第一個網段，不設 `ForwardLimit`。網段只列代理實際所在的範圍：範圍內的呼叫端可以自行指定來源位址。詳見[可信代理與反向代理](../operations.md#可信代理與反向代理)。

11. **通知 Gateway 團隊加 label。** 呼叫驗證端點的 Gateway Pod 要有 `apikeymgmt/api-client: "true"`。同時交給他們步驟 5 的 `ca.crt`。其餘串接依 [SOP-04](sop-04-gateway-integration.md)。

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

    成功：`job.batch/apikeymgmt-migration condition met`。**Job 失敗時這個指令不會提早結束**：超過兩分鐘沒有結果，就另開終端機執行 `kubectl -n apikeymgmt get job apikeymgmt-migration`，狀態是 `Failed` 就按 Ctrl-C。失敗：`kubectl -n apikeymgmt logs job/apikeymgmt-migration` 看原因；修正後 `kubectl -n apikeymgmt delete job apikeymgmt-migration` 再重做本步。
    - `Could not find a part of the path '/ca-bundle/ca.crt'`：步驟 6 沒有啟用 `private-ca`。
    - `remote certificate`：不信任資料庫的憑證；步驟 5 的 bundle 少了資料庫的 CA，或連線字串沒寫 `Root Certificate`。
    - `AddAuditRetention 必須由資料表 AuditEntries 的擁有者…執行`：`migration.env` 沒有用 `apikeymgmt_owner`。
    - 完成了，但日誌有「沒有找到可寫入 AuditEntries 的非擁有者帳號」：步驟 2 的授權沒做，依[資料庫帳號](../operations.md#資料庫帳號)補。

14. **部署其餘資源。**

    ```bash
    kubectl apply -k deploy/k8s/overlays/<環境名>
    kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
    kubectl -n apikeymgmt rollout status deployment/apikeymgmt-web
    ```

    成功：兩個 `successfully rolled out`。失敗：`kubectl -n apikeymgmt logs deployment/apikeymgmt-api`。訊息 `Missing or invalid configuration: ...` 會列出錯的鍵名。API 一直未就緒，多半是連不到資料庫或 IdP；日誌有 `remote certificate`、`PartialChain` 或 `UntrustedRoot` 代表不信任對方的 CA，做步驟 5 的「使用私有 CA 時」；有 `Could not find a part of the path '/ca-bundle/ca.crt'` 代表步驟 6 沒有啟用 `private-ca`（**事後才改 `components` 時**，先執行 `kubectl -n apikeymgmt delete job apikeymgmt-migration`，再重做步驟 13、14；已存在的 Job 不能修改）；`grep 'names another issuer'` 找得到紀錄時，把 `Jwt__Authority` 改成 IdP metadata 內的 `issuer` 值（Microsoft Entra ID 見[IdP 端](../operations.md#idp-端)第 7 點）。Pod 停在 `ContainerCreating`：`kubectl -n apikeymgmt describe pod <名稱>`，多半是步驟 5 的 `apikeymgmt-api-tls` 或 `apikeymgmt-api-ca` 沒有建立。

15. **檢查 API 健康狀態與警告。** 另開一個終端機執行 `kubectl -n apikeymgmt port-forward service/apikeymgmt-api 18080:8080`（本步到步驟 20 都要開著）。定義一個 `api` 指令，後面的步驟也用它：

    ```bash
    kubectl -n apikeymgmt get configmap apikeymgmt-api-ca -o jsonpath='{.data.ca\.crt}' > api-ca.crt
    api() { local url_path=$1; shift; curl --cacert api-ca.crt --connect-to apikeymgmt-api:8080:127.0.0.1:18080 "$@" "https://apikeymgmt-api:8080$url_path"; }
    ```

    沒有啟用 `api-tls` 時，改用 `api() { local url_path=$1; shift; curl "$@" "http://127.0.0.1:18080$url_path"; }`。然後：

    ```bash
    api /health/ready -s -w ' %{http_code}\n'
    kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | grep -E 'Configuration:|tamper protection'
    kubectl -n apikeymgmt logs -l app.kubernetes.io/component=web --tail=-1 | grep -F '[config]'
    ```

    成功：`Healthy 200`，後兩個指令都沒有輸出。

    再確認 RabbitMQ 與 Redis：這兩個連不上時，`/health/ready` 仍是 `200`。

    ```bash
    kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | grep -cF 'Bus started'
    kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | grep -E 'Connection Failed|Dropped a batch'
    ```

    成功：第一行的數字等於 API 副本數，第二個指令沒有輸出。Redis 要驗證過金鑰才會連線，所以**步驟 18 之後等 10 秒，把第二個指令再執行一次**。`Connection Failed` 是 RabbitMQ 連不上，稽核與告警會停住；`Dropped a batch` 是用量紀錄寫不進去，多半是 Redis 連不上（同一行的例外訊息寫明是 Redis 還是資料庫），用量統計會遺失，偵測規則不會觸發。查網路、帳密與步驟 5 的 CA；訊息含 `RemoteCertificateValidationCallback` 或 `UntrustedRoot` 代表 CA 不受信任。同一個 Pod 在 `Connection Failed` 之後出現 `Bus started`，而且步驟 20 看得到稽核，代表已經恢復。

    前面的檢查有輸出時照下表處理。**只套用設定不會讓執行中的 Pod 更新**，改完要重啟，並重開上面的 port-forward（重啟後會中斷）：

    ```bash
    kubectl apply -k deploy/k8s/overlays/<環境名>
    kubectl -n apikeymgmt rollout restart deployment/apikeymgmt-api deployment/apikeymgmt-web
    kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
    kubectl -n apikeymgmt rollout status deployment/apikeymgmt-web
    ```

    | 輸出含有 | 意思與處理 |
    |:-----|:-----|
    | `listens on plain http only`、`NUXT_API_BASE_URL 是 http` | 叢集內沒有加密。啟用 `api-tls`（步驟 6）；用 service mesh 時，確認已設成只接受加密連線，再設步驟 7、8 的對應設定 |
    | `does not require TLS to a verified server` | 資料庫連線沒有驗證伺服器。步驟 5 要用 `VerifyFull`，`Require` 也會警告 |
    | `does not use TLS` | 訊息前面指出是 Redis、RabbitMQ 或通知網址沒有加密 |
    | `Jwt:SigningKey` | 還沒接 IdP |
    | `AcceptLegacySystemRole`、`AllowedAuthorities` | 步驟 7 漏了這個設定 |
    | `tamper protection does not hold` | API 用資料表擁有者或 superuser 帳號連線，稽核擋不住竄改。步驟 5 的 `api.env` 要用 `apikeymgmt_app` |
    | `PreviousPepper` | 首次部署不該有這個鍵，從 Secret 移除 |

16. **登入管理介面。** 用瀏覽器開 `https://<管理介面網域>`，按「以公司帳號登入」，用平台管理員帳號登入。成功：右上角顯示「平台管理員」。失敗訊息「這個帳號沒有可使用管理介面的角色」代表 IdP 沒有指派角色（[SOP-02](sop-02-identity-provider.md)）。「身分提供者或 API 暫時無法使用」：管理介面連不到 IdP 或不信任它的憑證，查 `kubectl -n apikeymgmt logs -l app.kubernetes.io/component=web --tail=-1 | grep discovery`；私有 CA 見步驟 5，網路見 `oidc` component。

17. **建立驗證用租戶、Consumer、canary 金鑰。**
    1. 「租戶」→「建立租戶」，名稱 `ops-canary`。
    2. 「Consumer」→ 上方「租戶」選 `ops-canary` →「註冊 Consumer」，名稱 `canary`。
    3. 「Scope」→「清單」選「無主」（預設只列待核可的）→ 找到 `ops:canary` →「取消簽章要求」→「確認取消」。
    4. 「金鑰」→ 租戶選 `ops-canary` →「建立金鑰」：Consumer `canary`、名稱 `canary`、環境 `Production`、scope 只勾 `ops:canary`、憑證類型「Bearer 金鑰」、到期時間選 179 天後（預設上限是 180 天；留一天，避免電腦時鐘比伺服器快而被拒絕）。
    5. 把完整金鑰存進機密管理工具，再按「我已保存，關閉」。

    成功：金鑰清單出現 `canary`，狀態「啟用中」。把到期日登記到例行維護清單（[SOP-12](sop-12-routine-maintenance.md)）。

18. **取得 `KeyValidator` 權杖並驗證 canary 金鑰。** `<token 端點>` 是 `<issuer>/.well-known/openid-configuration` 回應中的 `token_endpoint`。這個 client 用 `private_key_jwt` 或 mTLS 時，請 Gateway 團隊取一張權杖（以機密管理工具傳遞），用 `stty -icanon; read -rs TOKEN; stty icanon` 貼上（權杖很長，只用 `read -rs` 在 macOS 會卡住），略過下面貼 client secret 與取權杖的兩段。

    貼上 canary 金鑰（畫面不顯示，貼完按 Enter）：

    ```bash
    read -rs CANARY_KEY
    ```

    貼上 `KeyValidator` client 的 secret，再取權杖：

    ```bash
    read -rs CLIENT_SECRET
    ```

    ```bash
    TOKEN=$(curl -sS <token 端點> -d grant_type=client_credentials -d client_id=<KeyValidator client id> \
      --data-urlencode "client_secret=$CLIENT_SECRET" \
      | python3 -c 'import sys,json;print(json.load(sys.stdin)["access_token"])')
    ```

    驗證：

    ```bash
    api /api/internal/v1/validate-key -s -w ' %{http_code}\n' \
      -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
      -d "{\"apiKey\":\"$CANARY_KEY\",\"sourceIp\":\"192.0.2.1\",\"requestedScope\":\"ops:canary\",\"environment\":\"Production\"}"
    ```

    成功：`"valid":true` 與 `200`。IdP 要求 scope 參數時在 token 請求加 `-d scope=<值>`。其他結果：

    | 回應 | 原因 |
    |:-----|:-----|
    | `400` 且 `VALIDATION_ERROR:required_field_missing` | 請求少了欄位，多半是漏了 `environment` |
    | `401` | 權杖的 issuer 或 audience 不符，或權杖帶了兩個本系統的角色 |
    | `403` | 這個 client 沒有 `KeyValidator` 角色 |
    | `200` 且 `errorCode` 為 `KEY_NOT_FOUND` | 金鑰貼錯，或 pepper 與建立金鑰時不同 |
    | `200` 且 `SIGNATURE_REQUIRED` | 步驟 17 第 3 項沒做 |
    | `200` 且 `SCOPE_INSUFFICIENT` | canary 金鑰沒勾 `ops:canary`；依步驟 17 第 4 項重建 |
    | `200` 且 `ENVIRONMENT_MISMATCH` | canary 金鑰建立時沒選 `Production`；依步驟 17 第 4 項重建 |

19. **撤銷一把試用金鑰。** 依步驟 17 第 4 項再建一把名稱 `revoke-test` 的金鑰，點進詳情 →「撤銷」→ 原因填「部署驗證」→ 勾「我了解撤銷無法復原」→「確認撤銷」。把 `CANARY_KEY` 換成這把（重新執行 `read -rs CANARY_KEY`），再執行一次步驟 18 的 `api` 指令。成功：`"valid":false` 與 `KEY_REVOKED`。**不要撤銷 canary 金鑰**，還原演練要用它。

20. **確認稽核有紀錄。** 「稽核」→ 紀錄範圍「租戶」→ 租戶 `ops-canary`。成功：看得到「建立金鑰」與「撤銷金鑰」。再到「安全事件」頁查「管理介面登入成功」，確認來源是你的電腦位址而不是叢集內部位址；不是時回步驟 10。

21. **清掉工作機的暫存值。** `unset CLIENT_SECRET CANARY_KEY TOKEN; rm -f api-ca.crt`，並停掉 port-forward。

22. **完成後續事項。** 依序做：[SOP-07](sop-07-monitoring-and-notification.md)（告警通知）、[SOP-06](sop-06-backup-restore-drill.md)（每日備份與第一次還原演練）、[SOP-11](sop-11-capacity-check.md)（容量驗證）。三項完成前不要讓正式流量進來。

## 驗收

- [ ] `kubectl -n apikeymgmt get deployment` 顯示兩個 Deployment 的就緒數等於副本數。
- [ ] `/health/ready` 回 `200`。
- [ ] API 與管理介面的日誌沒有步驟 15 列出的警告；驗證過金鑰後，日誌沒有 `Dropped a batch`；沒有 `Connection Failed`，或同一個 Pod 之後出現過 `Bus started`。
- [ ] 平台管理員能以公司帳號登入管理介面。
- [ ] canary 金鑰驗證回 `"valid":true`；撤銷的試用金鑰回 `KEY_REVOKED`。
- [ ] 稽核頁有建立與撤銷的紀錄。
- [ ] 從叢集外呼叫 `https://<管理介面網域>/api/internal/v1/validate-key` 不會回驗證結果。
- [ ] 每個對外網域都通過 [TLS 檢查](../operations.md#tls-版本與套件)（工具是 `nmap`，可在另一台機器執行）；API 網域的 http 被拒絕。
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
| 叢集內 CA 與 API 憑證的到期日、CA 私鑰存放位置代號 | |
| canary 金鑰到期日 | |
| 驗收結果（通過／未通過項目） | |
