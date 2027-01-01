# SOP-12 例行維護

做完會得到一份填好的檢查紀錄，以及每個異常都有負責人。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運（系統、備份、佇列、憑證）、資安值班（告警與權限） |
| 何時做 | 每日、每週、每月、每季，見下方各表 |
| 需要的權限 | 管理介面 `PlatformAdmin`（平台管理員）或 `SecurityAdmin`（安全管理員）；備份主機；RabbitMQ 管理權限；資料庫唯讀查詢；版本庫的 Actions 頁 |
| 需要誰配合 | 資安、IdP 管理員、各團隊 |

## 開始前確認

- [ ] 能登入管理介面、備份主機、RabbitMQ 管理介面。
- [ ] 有上一次的檢查紀錄，知道哪些事還沒結。

## 步驟

### 每日

| # | 檢查 | 怎麼做 | 正常 | 異常時 |
|:--|:--|:--|:--|:--|
| 1 | 未結案告警 | 「安全告警」→「未結案」→「查詢」 | 沒有超過一個工作天的告警 | [SOP-08](sop-08-security-alert-handling.md) |
| 2 | 備份 | 備份主機：`tail -n 1 /var/backups/apikeymgmt/backup.log`；`find /var/backups/apikeymgmt -name '*.dump' -mtime -1` | 最後一行 `OK`，找得到一天內的檔案 | [SOP-06](sop-06-backup-restore-drill.md) A 段；當天手動補做 |
| 3 | 死信佇列（已由告警涵蓋時改為每週） | `rabbitmqctl list_queues name messages` | `audit-domain-event_error`、`monitoring-domain-event_error` 不存在或為 0 | 下方「死信處理」 |
| 4 | 監控告警 | Alertmanager | 沒有 `ApiKeyMgmt…` 在告警中 | 依告警說明處理；`ApiKeyMgmtNotificationsFailed` 見 [SOP-07](sop-07-monitoring-and-notification.md)；`ApiKeyMgmtOutboxStuck`、`ApiKeyMgmtOutboxAbandoned`、`ApiKeyMgmtDeadLetterQueueNotEmpty` 見下方「死信處理」 |

第 3 項：在 Prometheus 查 `rabbitmq_queue_messages{queue=~"audit-.*"}` 有結果，代表 `ApiKeyMgmtDeadLetterQueueNotEmpty` 會作用，可以改成每週確認一次。

### 每週

| # | 檢查 | 怎麼做 | 正常 | 異常時 |
|:--|:--|:--|:--|:--|
| 5 | 弱點掃描 | 版本庫 Actions 的 `Security scan`，**Branch 篩 `main`**（或 `gh run list --workflow=security-scan.yml --branch main -L 5 --json createdAt,conclusion,event`）。看最新一筆 `event` 是 `schedule` 或 `workflow_dispatch` 的；PR 也會跑這個檢查，不能當成 `main` 的結果 | `success`，**而且執行日期在 8 天內** | 失敗：下方「掃描失敗」。日期太舊：下方「排程停了」 |
| 5a | 升版 PR | 版本庫 Pull requests 中作者是 `dependabot` 的（或 `gh pr list --author app/dependabot`）；Security 頁的 Dependabot alerts（或 `gh api 'repos/{owner}/{repo}/dependabot/alerts?state=open' --jq length`，要有版本庫管理權限） | 沒有超過兩週的 PR；弱點警示為 0。出現 `alerts are disabled`：到版本庫 Settings 的安全性頁開啟 Dependabot alerts 與 security updates | 下方「處理升版 PR」 |
| 5b | 源碼與部署設定掃描 | 版本庫 Security 頁的 Code scanning（或 `gh api 'repos/{owner}/{repo}/code-scanning/alerts?state=open' --jq length`）；Actions 的 `Code scanning`，Branch 篩 `main` | 未結項目為 0；最近一次 `success`，**而且執行日期在 8 天內** | 下方「處理源碼掃描結果」 |
| 6 | 還原演練（自動） | `Restore drill`（`gh run list --workflow=restore-drill.yml -L 1 --json createdAt,conclusion`） | 同上 | 失敗：下方「演練失敗」。日期太舊：下方「排程停了」 |
| 7 | 平台角色跨租戶存取 | 「安全事件」→ 類型「平台角色存取租戶資料」 | 每筆對得上一張工單或值班工作 | 詢問本人；對不上走 [SOP-09](sop-09-credential-leak.md) C 段 |
| 7a | 管理 API 超限 | 「安全事件」→ 類型「請求遭限速」 | 沒有，或對得上已知的批次作業 | 問本人：程式寫錯就修正並依 `Retry-After` 等待；確實需要就由平台管理員調高額度；本人不知情走 [SOP-09](sop-09-credential-leak.md) C 段 |
| 8 | 偵測警報 | 「警報」逐租戶看「未處理」 | 沒有超過一週的 | 「確認」並追查，處理完「解決」 |
| 9 | 發佈端死信 | 下方 SQL 1 | 0 列 | 下方「死信處理」 |
| 9a | 每日清理有在跑 | `kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 \| grep -E 'data retention\|audit purge'` | 沒有輸出 | `data retention` 失敗：多半是資料庫授權不對，見[資料庫帳號](../operations.md#資料庫帳號)，到期的稽核與個資會一直留著。`audit purges went beyond`：[SOP-08](sop-08-security-alert-handling.md) D 段 |

### 每月

| # | 檢查 | 怎麼做 | 正常 | 異常時 |
|:--|:--|:--|:--|:--|
| 10 | 30 天內到期的金鑰 | SQL 2，或各租戶「金鑰」頁「幾天內到期」填 30 | 每把都有負責團隊在處理，或確定不再使用 | 請團隊**建立新金鑰再換過去**（[SOP-13](sop-13-api-consumer-onboarding.md) 步驟 8）。**輪替不會延長效期**：新金鑰沿用原到期日，服務一樣會中斷。系統在到期前 30 天與 7 天會送通知（天數可在平台設定改）。這裡是防止通知沒人看；沒設 webhook 時系統完全不通知，只能靠這一項 |
| 11 | canary 金鑰到期日 | 「租戶」`ops-canary` 的「金鑰」 | 距到期超過 60 天 | 依 [SOP-01](sop-01-first-deployment.md) 步驟 17 建新的，更新機密管理工具 |
| 12 | 90 天未使用的金鑰 | 「金鑰」頁「未使用天數」填 90（總覽頁也有「90 天未使用」） | 每把有保留理由 | 請團隊確認，沒人認領由資安決定暫停。平台設定開啟自動暫停時，先確認沒有一季或一年才跑一次的程式 |
| 13 | 卡住的金鑰 | 「金鑰」頁狀態「已鎖定」「已暫停」 | 每把有進行中的工單 | 查明後解鎖、恢復或撤銷 |
| 13a | 平台設定的保存天數 | 「平台設定」 | 安全事件至少 185 天（不滿六個月不符合規範，預設 365 天）、稽核符合公司規定 | 查「稽核」平台範圍的「修改平台設定」是誰改的 |
| 13b | 中低風險與尚無修補的弱點 | `main` 最近一次 `Security scan` 的 artifact：`image-report-api`、`image-report-migrations`、`image-report-web` 內的 `vulnerabilities-*.txt`（`gh run download <run id> -p 'image-report-*'`）。這些不會讓掃描變紅，不看就沒有人知道。同一份 artifact 有元件清單 `sbom-*.cdx.json`；保留 90 天，要留存請另外下載 | 每項都判斷過：會不會影響我們、何時處理 | 有修補就排入下次升版；沒有修補而且會影響我們，開工單找替代做法 |
| 13c | 憑證到期日 | 下方「憑證到期日」 | API 叢集內憑證與對外憑證 30 天以上，叢集內 CA 一年以上 | 叢集內的依[API 內建 HTTPS](../operations.md#api-內建-https) 更新；對外的找平台。**叢集內憑證過期會讓 Gateway 的驗證全部失敗** |

### 每季

| # | 檢查 | 怎麼做 | 正常 | 異常時 |
|:--|:--|:--|:--|:--|
| 14 | 真實備份還原演練 | [SOP-06](sop-06-backup-restore-drill.md) C 段 | canary `valid: true` | 開工單，期限一週 |
| 15 | pepper 離線副本 | 依 [SOP-05](sop-05-secrets-and-pepper.md) 核對 | 指紋一致；距上次更換不到兩年 | 依 SOP-05 |
| 15a | 沒有做到一半的 pepper 更換 | 「平台設定」→「Pepper 更換進度」 | 「目前沒有在更換」，或在約定期限內 | 依 SOP-05「更換 pepper」步驟 4、5 收尾 |
| 16 | 人員權限 | 向 IdP 管理員要本系統四個角色的名單 | 每人仍在職且仍需要；平台與安全管理員名單由資安負責人簽核 | 移除角色；離職者照 SOP-05 |
| 17 | 系統帳號 | 向 IdP 管理員要持有 `KeyValidator`、`LeakReporter`、`KeyLocker`、`System` 的 client | 每個有負責團隊與用途；沒有 client 持有 `System` | 停用無主的；還有 `System` 就做 [SOP-03](sop-03-machine-roles.md) |
| 18 | 團隊管理者與授權 | 「團隊」各詳情的管理者名單；「存取授權」狀態「生效中」 | 名單與授權仍符合現況 | 「編輯管理者」或「收回授權」（**收回會撤銷該授權下的金鑰**，先通知使用方） |
| 19 | 通知路徑 | [SOP-07](sop-07-monitoring-and-notification.md) 步驟 8、9 | 收到 | 修接收端 |
| 20 | 登入政策與緊急管理帳號 | 請 IdP 管理員確認 MFA 仍套用到全部人員；試登入緊急帳號（[SOP-02](sop-02-identity-provider.md#緊急管理帳號)） | 沒有例外名單；登入成功且資安收到通知 | 當天補上 MFA；帳號或通知失效就重設 |
| 21 | 對外 TLS | 依[TLS 版本與套件](../operations.md#tls-版本與套件)檢查每個網域 | 只有 TLS 1.2 與 1.3，套件符合 | 開工單給平台 |

### 憑證到期日

```bash
# API 叢集內憑證與它的 CA；用 service mesh 加密時沒有這兩個物件，跳過
kubectl -n apikeymgmt get secret apikeymgmt-api-tls -o jsonpath='{.data.tls\.crt}' | base64 -d | openssl x509 -noout -enddate
kubectl -n apikeymgmt get configmap apikeymgmt-api-ca -o jsonpath='{.data.ca\.crt}' | openssl x509 -noout -enddate
# 對外的每個網域
openssl s_client -connect <網域>:443 -servername <網域> </dev/null 2>/dev/null | openssl x509 -noout -enddate
```

### SQL

由資料庫管理者執行。

```sql
-- 1. 發佈端死信
SELECT "Sequence", "EventId", "EventType", "DeadLetteredAt", "Attempts", "LastError"
FROM "OutboxMessages"
WHERE "ProcessedAt" IS NULL AND "DeadLetteredAt" IS NOT NULL
ORDER BY "Sequence";

-- 2. 30 天內到期的啟用中金鑰（全部租戶）
SELECT t."Name" AS tenant, k."ConsumerId", k."Id", k."Name", k."Environment", k."ExpiresAt"
FROM "ApiKeys" k JOIN "Tenants" t ON t."Id"::text = k."TenantId"::text
WHERE k."Status" = 'Active' AND k."ExpiresAt" < now() + interval '30 days'
ORDER BY k."ExpiresAt";
```

### 死信處理

兩種死信分開處理，細節見[死信](../operations.md#死信)。

- **`…_error` 佇列有訊息**（處理端失敗）：
  1. 找同一時間的錯誤，先修好原因。沒修好就搬回只會再失敗：

     ```bash
     kubectl -n apikeymgmt logs -l app.kubernetes.io/component=api --tail=-1 | grep -E '"LogLevel":"(Error|Critical)"'
     ```

  2. 啟用搬移外掛（每台 broker 一次）：`rabbitmq-plugins enable rabbitmq_shovel rabbitmq_shovel_management`。
  3. RabbitMQ 管理介面 → Queues → `<名稱>_error` → Move messages，Destination queue 填去掉 `_error` 的名稱。
  4. 成功：`_error` 佇列歸 0，且 10 分鐘後仍是 0。重送處理過的訊息不會重複生效。
- **SQL 1 有資料**（發佈端失敗）：系統每小時自動重試，滿 7 天停止。先確認 RabbitMQ 正常。`LastError` 以 `[abandoned] ` 開頭且要重送時執行下面指令；payload 超過 8 MiB 或缺 `TenantId` 的舊事件重送也不會成功，記入工單：

  ```sql
  UPDATE "OutboxMessages" SET "DeadLetteredAt" = now(), "LastError" = NULL
  WHERE "EventId" = '<EventId>' AND "ProcessedAt" IS NULL;
  ```

  成功：一小時後 SQL 1 不再列出它。

  沒送出的事件**不會自動刪除**，告警會持續到處理完。永遠送不出去的，依[死信](../operations.md#發佈端outboxmessages-資料表)最後一段：先匯出留存、記錄稽核缺了哪一筆，再以擁有者帳號刪除。

### 處理升版 PR

由開發團隊處理。Dependabot 每週一開 PR：後端套件、前端套件的小版本各合成一個，大版本各自一個；GitHub Actions 全部一個；.NET SDK 與 image 一個；Node image 一個。有已知弱點的隨時會開。**它不會自動合併，沒有人處理就等於沒有更新。**

1. 看檢查結果。`CI` 要通過；改到套件或 image 的 PR，`Security scan` 也要通過（它會實際建置三個 image 並掃描）。
2. 全部通過：看過更新說明，沒有破壞性變更就合併。大版本先讀升級指引，並在本機跑過 `scripts/ci-checks.sh full`。
3. 沒通過：
   - 只有 `Security scan` 失敗：先看 `main` 最近一次是否也因同一個弱點失敗。是的話問題不在這個 PR，先做「掃描失敗」，修好後在 PR 留言 `@dependabot rebase`。
   - 出現 `.NET SDK image differs from global.json`：PR 只升了其中一邊，在同一個 PR 把另一邊改成相同版本（列出的 `Dockerfile` 或 `global.json`）。改 `backend/Dockerfile` 時 tag 與 digest 要一起換，見 [Image](../operations.md#image)。
   - 出現 `NU1004`（鎖定檔對不上）：在該分支執行 `dotnet restore backend/ApiKeyManagement.slnx --force-evaluate`，提交 `packages.lock.json`。
   - 測試失敗：開工單修正，或在 PR 寫明原因後關閉。
4. 合併後依 [SOP-10](sop-10-upgrade-and-rollback.md) 部署。

期限：有弱點的照下方「掃描失敗」步驟 2；其餘兩週。

這些 Dependabot 不會提醒，要自己處理：

- MassTransit 9 以上：改為商業授權，刻意擋掉，**連安全更新也擋**。弱點警示仍會出現，屆時由負責人決定。
- .NET 與 Node 的大版本：牽涉的檔案多，另外排程。
- 前端 image 換 Alpine 版本：tag 的 `-alpine3.25` 不會自動換，上游停止發佈這個組合後也不會通知。每季看一次有沒有新的 Alpine 版本。
- 備份還原腳本、弱點掃描工具、`verify-local.sh` 與本機 compose 用的 image。
- `samples/`、`perf/` 自己的套件：只有出現已知弱點時才會開 PR。

### 處理源碼掃描結果

1. 打開該項目，看它指出的程式與資料流向。
2. 是真的問題：開工單給開發團隊，修好合併後項目會自動關閉。期限照下方「掃描失敗」步驟 2 的等級。
3. 是誤報，或評估後接受：按「Dismiss alert」，**一定要填理由**。拿不準時找資安決定，不要自行關閉。
4. `deployment` 工作失敗時，紀錄會寫出檔案與規則編號：照建議修改設定。要接受時由資安審查：Kubernetes 與 Dockerfile 的規則編號與理由寫進 `deploy/k8s/.trivyignore.yaml`；GitHub Actions 的在該行加 `# zizmor: ignore[規則]`，上一行寫理由。出現 `is a secret but is set in a ConfigMap` 時不得列為例外：把它移回 Secret；已推上版本庫的值視為外洩，走 [SOP-09](sop-09-credential-leak.md)。

### 掃描失敗

1. 打開失敗的執行紀錄，記下套件或 image 名稱與弱點編號。
2. 開工單給開發團隊：先找有沒有對應的 Dependabot PR；沒有就自行升版套件，或更新 base image（tag 與 digest 要一起改，見 [Image](../operations.md#image)）。期限：`CRITICAL` 由資安決定，最長 7 天；`HIGH` 最長 30 天。**已知有人在利用的弱點，不論等級都當天處理**；來不及升版時，先以網路規則等方式擋住。
3. 修好合併後，在 Actions 手動執行 `Security scan`（`gh workflow run security-scan.yml`）。成功：`success`。然後依 [SOP-10](sop-10-upgrade-and-rollback.md) 部署。

### 排程停了

GitHub 會自動停用公開版本庫 60 天沒有活動的排程。停用後，最近一次的結果仍然是綠的，所以要看日期。

1. 重新啟用：`gh workflow enable security-scan.yml`（或 `code-scanning.yml`、`restore-drill.yml`），也可以在 Actions 頁按「Enable workflow」。
2. 立刻手動跑一次：`gh workflow run <同一個檔名>`。成功：`success`，日期是今天。

### 演練失敗

**視為「目前的備份不保證還原得回來」。** 看失敗步驟，開工單給開發團隊，當天通知資安負責人。修好前不做含資料庫變更的升版。修好後 `gh workflow run restore-drill.yml`。成功：`success`。

## 驗收

- [ ] 本期每一項都有結果（正常或工單號）。
- [ ] 沒有超過期限的未結異常。
- [ ] 紀錄已存到團隊指定位置。

## 出問題時

- 檢查工具本身壞了（登不進、查不到）：當作異常記錄，當天通知平台維運。
- 值班人員無法完成：交給指定代理人，紀錄寫明。
- 找誰：平台維運（服務、佇列、備份）、資安（告警、權限）、開發團隊（掃描與演練失敗）。

## 紀錄

| 日期 | 週期（日／週／月／季） | 執行人 | 項目編號與結果 | 工單號 | 下次追蹤 |
|:--|:--|:--|:--|:--|:--|
| | | | | | |
