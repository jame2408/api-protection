# SOP-06 備份、還原與演練

做完會得到每天自動執行、失敗會通知的備份，以及一套照做過、知道要花多久的還原步驟。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運 |
| 何時做 | A 段：首次部署後、流量進來前做一次；B 段：資料毀損或遺失時；C 段：每季一次 |
| 需要的權限 | 資料庫擁有者帳號（`apikeymgmt_owner`）與管理帳號、`apikeymgmt` namespace 管理權限、機密管理工具中的 pepper 與 canary 金鑰 |
| 需要誰配合 | 資安（保管地點、pepper、canary）、Gateway 團隊（B 段） |

pepper 是機密 `ApiKeyHashing__Pepper`，用來計算金鑰雜湊。**資料庫備份和備份當時的 pepper 少任何一個，已發出的 Bearer 金鑰全部失效，無法補救。** pepper 可以更換（[SOP-05](sop-05-secrets-and-pepper.md)），所以舊的 pepper 要留到用它的備份都過期為止。 canary 金鑰是專門用來確認「資料庫與 pepper 是同一組」的測試金鑰：租戶 `ops-canary`、scope `ops:canary`，建立方式見 [SOP-01](sop-01-first-deployment.md) 步驟 17。設定原因見[備份與還原](../operations.md#備份與還原)。

## 開始前確認

- [ ] canary 金鑰在機密管理工具裡，且沒有過期。
- [ ] 知道要還原的備份當時用哪一個 pepper：對照 SOP-05 紀錄的更換日期。
- [ ] pepper 有離線副本（[SOP-05](sop-05-secrets-and-pepper.md)），和資料庫備份放在不同地方。
- [ ] 有一台能連到資料庫、裝有 Docker 的主機，上面有本專案的原始碼（取得正在執行的版本）。
- [ ] 有資料庫的 CA 憑證檔，向資料庫服務商或管理者取得。用它確認連到的是真的資料庫，才不會把密碼與整份資料送給假冒的主機。憑證由公開 CA 簽發時不必準備：把下面指令的 `PGSSLROOTCERT` 改成 `system`，並拿掉掛載 `/ca.crt` 的 `-v`。
- [ ] 備份存放處（另一個帳號或區域）已加密並限制存取。備份檔含金鑰雜湊與個人資料（人員識別碼、姓名、IP）。
- [ ] 資料庫服務的持續備份（可還原到任一時間點）已開啟；不提供這功能時，由資安負責人簽核可接受的資料遺失時間（最長一天）。

## 步驟

以下 `<...>` 換成實際值。

### A. 設定每日備份

1. **寫上傳指令。** 做一支可執行檔 `<上傳指令>`：收兩個檔案路徑當參數，傳到另一個帳號或區域，**任何失敗都要回傳非 0**。成功：手動傳兩個測試檔，在目的地看得到；改錯憑證時指令回傳非 0（`echo $?`）。

2. **建立設定檔** `/opt/apikeymgmt/backup.env`，只有 root 能讀（`chmod 600`）。值含特殊字元時用單引號包住。

   ```bash
   PGHOST=<資料庫主機>
   PGUSER=apikeymgmt_owner
   PGPASSWORD='<密碼>'
   PGSSLMODE=verify-full
   CA_FILE=<資料庫 CA 檔的完整路徑>
   PGDATABASE=apikeymgmt
   OUT_DIR=/var/backups/apikeymgmt
   REPO=<原始碼目錄>
   UPLOAD_CMD=<上傳指令>
   ALERT_WEBHOOK=<告警接收網址>
   ```

   並執行 `mkdir -p /var/backups/apikeymgmt && chmod 700 /var/backups/apikeymgmt`。

3. **建立排程腳本** `/opt/apikeymgmt/daily-backup.sh`。告警內容的格式（`{"text":…}`）依接收端調整。

   ```sh
   #!/bin/sh
   # 每日備份：匯出、上傳到另一個帳號或區域；任何一步失敗都發通知。
   # 用法：sh daily-backup.sh <設定檔>
   set -u
   . "$1"
   export PGHOST PGUSER PGPASSWORD PGSSLMODE PGDATABASE
   log="$OUT_DIR/backup.log"

   fail() {
       echo "$(date -u +%FT%TZ) FAIL $1" >>"$log"
       curl -fsS -m 10 -H 'Content-Type: application/json' \
           --data "{\"text\":\"apikeymgmt 每日備份失敗：$1\"}" "$ALERT_WEBHOOK" >>"$log" 2>&1
       exit 1
   }

   file=$(docker run --rm ${DOCKER_NETWORK:+--network "$DOCKER_NETWORK"} \
       -e PGHOST -e PGUSER -e PGPASSWORD -e PGDATABASE -e PGSSLMODE \
       -e PGSSLROOTCERT=/ca.crt -v "$CA_FILE:/ca.crt:ro" \
       -v "$REPO/deploy/backup:/backup:ro" -v "$OUT_DIR:/out" \
       postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325 sh /backup/backup.sh /out 2>>"$log") || fail "匯出"
   name=$(basename "$file")
   "$UPLOAD_CMD" "$OUT_DIR/$name" "$OUT_DIR/$name.sha256" >>"$log" 2>&1 || fail "上傳"
   echo "$(date -u +%FT%TZ) OK $name" >>"$log"
   ```

   `DOCKER_NETWORK` 只在資料庫位於 Docker 網路內時設定。

4. **手動跑一次。**

   ```bash
   sh /opt/apikeymgmt/daily-backup.sh /opt/apikeymgmt/backup.env; echo $?
   tail -n 1 /var/backups/apikeymgmt/backup.log
   ```

   成功：結束碼 `0`，最後一行是 `OK apikeymgmt-<時間>.dump`，目的地有 `.dump` 與 `.sha256` 兩個檔案。失敗時看同一個日誌檔的前幾行。

5. **測試失敗通知。** 把設定檔的 `PGHOST` 暫時改成不存在的名稱，再跑步驟 4。成功：結束碼 `1`，接收端收到「每日備份失敗」。改回原值再跑一次確認成功。

6. **排進 root 的 crontab**（`crontab -e`），時間為主機時區：

   ```text
   15 1 * * * sh /opt/apikeymgmt/daily-backup.sh /opt/apikeymgmt/backup.env
   ```

   成功：隔天 `backup.log` 有新的 `OK`。**排程根本沒跑時不會有通知**，所以每日檢查要看檔案日期（[SOP-12](sop-12-routine-maintenance.md)）。

7. **訂定保留期限並自動清理。** 備份留得比平台設定的稽核期限久，到期刪除的稽核就仍然存在。參考值：**本機 7 天、遠端（另一台主機、雲端或磁帶）35 天**，依自己的容量與規定調整，由資安負責人決定後寫進紀錄表。備份含個人資料，不要無限期保留（[個資清冊](../standards/personal-data.md#組織要決定的事)）。遠端在儲存設定自動刪除；本機在 root 的 crontab 再加一行，否則磁碟會被備份塞滿：

   ```text
   45 1 * * * find /var/backups/apikeymgmt -name 'apikeymgmt-*.dump*' -mtime +<本機保留天數> -delete
   ```

### B. 還原

**還原會讓時間倒退：備份之後才撤銷或暫停的金鑰會重新可用，之後才建立的金鑰會消失。做到步驟 10 之前，不可讓流量進來。**

1. **停止 API。** 先記下目前副本數，再停：

   ```bash
   kubectl -n apikeymgmt get deployment apikeymgmt-api -o jsonpath='{.spec.replicas}{"\n"}'
   kubectl -n apikeymgmt scale deployment/apikeymgmt-api --replicas=0
   ```

   成功：`kubectl -n apikeymgmt get pods` 沒有 API 的 Pod。記下停止時間。Gateway 驗不到金鑰時會拒絕請求，這是預期行為。
2. **保留舊資料庫，並決定名稱。** **不要刪除、不要覆蓋。** 新資料庫一律叫 `apikeymgmt`，排程與其他程序書才不必改。依情況做一種，把舊資料庫的主機與名稱寫進紀錄：
   - 還原到**同一台主機**，且舊資料庫還在：以管理帳號把它改名。先確認 API 已停止，否則會因為有人連線而失敗。

     ```bash
     PGSSLMODE=verify-full PGSSLROOTCERT=<資料庫 CA 檔> \
       psql -h <主機> -U <管理帳號> -d postgres -c 'ALTER DATABASE apikeymgmt RENAME TO apikeymgmt_old_<日期，例如 20260131>'
     ```

     成功：印出 `ALTER DATABASE`。
   - 還原到**另一台主機**：舊資料庫不動，名稱仍是 `apikeymgmt`。
   - 舊資料庫已損毀或讀不到：記下「無法讀取」，步驟 5 改用其他來源。
3. **建立新的空資料庫 `apikeymgmt`。** 帳號名稱必須和原本相同。依 [SOP-01](sop-01-first-deployment.md) 步驟 2；帳號還在時，刪掉該 SQL 的兩行 `CREATE ROLE` 與兩行 `\password`。
4. **還原。** 下載要用的 `.dump` 與 `.sha256` 到 `<備份目錄>`。第一段停下來時，貼上 `apikeymgmt_owner` 的密碼並按 Enter：

   ```bash
   read -rs PGPASSWORD; export PGPASSWORD
   ```

   ```bash
   docker run --rm -e PGHOST=<新資料庫主機> -e PGUSER=apikeymgmt_owner -e PGPASSWORD -e PGDATABASE=apikeymgmt \
     -e PGSSLMODE=verify-full -e PGSSLROOTCERT=/ca.crt -v "<資料庫 CA 檔的完整路徑>:/ca.crt:ro" -e APP_ROLE=apikeymgmt_app \
     -v "<原始碼目錄>/deploy/backup:/backup:ro" -v "<備份目錄>:/out" \
     postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325 sh /backup/restore.sh /out/<檔名>.dump
   unset PGPASSWORD
   ```

   成功：印出 `restored. last migration: …`、`data ends at (last audit entry): <時間>`、各狀態金鑰數。**把 `data ends at` 抄下來。**

   腳本會拒絕不是空的資料庫與損壞的檔案，並檢查稽核的防竄改與帳號權限。

   | 訊息 | 處理 |
   |:-----|:-----|
   | `checksum mismatch` | 檔案損壞，換另一份備份 |
   | `the target database is not empty` | 指到了有資料的資料庫，回步驟 3 |
   | `role … does not exist` | 先建立帳號 |

5. **列出要補做的操作。** 舊資料庫讀得到時，先確認連到的真的是**舊**資料庫，再匯出（第一段停下來時，貼上舊資料庫的 `apikeymgmt_owner` 密碼）：

   ```bash
   read -rs PGPASSWORD; export PGPASSWORD
   ```

   ```bash
   docker run --rm -e PGPASSWORD -e PGSSLMODE=verify-full -e PGSSLROOTCERT=/ca.crt \
     -v "<舊資料庫 CA 檔的完整路徑>:/ca.crt:ro" postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325 \
     psql -X -h <舊資料庫主機> -U apikeymgmt_owner -d <步驟 2 記下的舊資料庫名稱> -Atc \
     "SELECT current_database(), to_char(max(\"OccurredAt\") AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS.US\"Z\"') FROM \"AuditEntries\""
   docker run --rm -e PGPASSWORD -e PGSSLMODE=verify-full -e PGSSLROOTCERT=/ca.crt \
     -v "<舊資料庫 CA 檔的完整路徑>:/ca.crt:ro" -v "<原始碼目錄>/deploy/backup:/backup:ro" postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325 \
     psql -X -h <舊資料庫主機> -U apikeymgmt_owner -d <步驟 2 記下的舊資料庫名稱> -v since='<data ends at>' --csv -f /backup/changes-since.sql > changes.csv
   unset PGPASSWORD
   ```

   成功：第一個指令印出舊資料庫的名稱，時間**晚於** `data ends at`；`changes.csv` 除了標題列還有資料。

   **時間等於 `data ends at`，或 `changes.csv` 只有標題列時，先停下來**：多半是連到剛還原的新資料庫，重新確認主機與名稱。確定是舊資料庫、而且備份之後真的沒有任何管理操作，才能當作沒有東西要補，並由第二個人覆核後簽名。

   舊資料庫讀不到時，改查定期匯出到外部的稽核檔、告警通知紀錄、工單；都沒有時向各租戶確認，無法確認的租戶先暫停（「租戶」→「暫停」）。
6. **啟動 API，但先不讓 Gateway 進來。**
   1. 請 Gateway 團隊移除 Gateway Pod template 的 label `apikeymgmt/api-client` 並重新部署。
   2. 更新 `apikeymgmt-api` 與 `apikeymgmt-migration` 兩個 Secret 的 `ConnectionStrings__Default` 指向新資料庫（改單一鍵的做法見 [SOP-05](sop-05-secrets-and-pepper.md)）。主機沒換時不必改，資料庫名稱仍是 `apikeymgmt`。
   3. 目前程式版本的 migration（資料庫結構更新）比步驟 4 印出的 `last migration` 新時，先照[部署順序](../operations.md#部署順序)跑 migration Job。
   4. **看時間。** 備份之後才登出或被強制登出的權杖，到期前會重新可用。距步驟 1 停止 API 已滿「權杖效期＋5 分鐘」就繼續；效期看 IdP 的實際設定，用對稱金鑰簽發的取簽發過的最長效期。未滿時由資安負責人三選一並寫進紀錄：（建議）請網路團隊讓 Ingress 在時間滿之前只允許補做人員的來源 IP，API 先啟動讓金鑰驗證早點恢復；或等到滿再啟動；或直接啟動並接受這段風險。不要改用 port-forward 開管理介面補做：網址與 `NUXT_APP_ORIGIN` 不同，IdP 登入會失敗。
   5. 啟動 API：

      ```bash
      kubectl -n apikeymgmt scale deployment/apikeymgmt-api --replicas=<原副本數>
      kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
      ```

7. **用 canary 金鑰確認。** 照 [SOP-01](sop-01-first-deployment.md) 步驟 15 開 port-forward、步驟 18 呼叫（`requestedScope` 是 `ops:canary`）。成功：`"valid":true`。回 `KEY_NOT_FOUND` 時**停在這裡**，依序檢查：
   - canary 金鑰是不是備份之後才換的：改用備份當時的那一把，原文和舊 pepper 存在一起（SOP-05「更換 pepper」步驟 6）。
   - 備份是在更換 pepper 之前或期間做的：在 `apikeymgmt-api` Secret 把 `ApiKeyHashing__PreviousPepper` 設成當時的舊 pepper（`Pepper` 維持目前的），重啟 API 再驗。之後依 SOP-05「更換 pepper」步驟 4 起重做一次。
   - 都不是：pepper 不對，換回正確的再驗。
8. **補做標示 `1 開放流量前必須補做` 的項目。** 在管理介面逐筆撤銷、暫停金鑰、暫停租戶、停用 scope、收回授權、**強制登出使用者**。
   強制登出（`USER_SIGNED_OUT`）的紀錄還原後就沒了，被登出的人手上的舊權杖會重新可用：先請 IdP 管理員確認帳號仍停用，再到「安全事件」頁按「強制登出使用者」重做一次：把 `changes.csv` 該列 `ResourceId` 欄的值（被登出者的 `sub`）填進畫面的「使用者識別碼」欄，區分大小寫。
   當時由系統鎖定的金鑰不能手動鎖定，改用「暫停」。成功：抽一把備份後才撤銷的金鑰，確認狀態是「已撤銷」。
9. **清除 Gateway 快取**（Gateway 團隊執行）。
10. **恢復流量。** 距步驟 1 停止 API 至少 6 分鐘後（讓停機前的請求簽章全部過期），請 Gateway 團隊加回 label。成功：Gateway 的驗證呼叫回 200。
11. **補做其餘項目**：`2 盡快補做`（設定與規則變更）；`3 新金鑰已不存在，通知使用方重新申請`。
12. **立刻做一次新備份**（A 段步驟 4），並確認排程設定檔的 `PGHOST` 與 `PGDATABASE` 都指向新資料庫。指到舊資料庫時備份仍會顯示 `OK`，但備的是停住的舊資料。
13. **處理舊資料庫。** 補做全部完成並覆核後，由資安負責人決定保留多久再刪除。

### C. 每季演練：用真的備份檔還原到隔離環境

CI（自動檢查）每週跑的 `bash deploy/backup/drill.sh` 只用測試資料，不能代替這一段。演練主機會暫時持有正式資料與 pepper，**要和正式環境同等管制，做完必須清除**。

1. 在演練主機取得與正式環境相同版本的原始碼，下載最新一份備份到一個空目錄。最後一行停下來時，貼上「離線副本」的 pepper（要是 canary 金鑰建立時用的那一個）並按 Enter。之後把 `.dump` 與 `.dump.sha256` 放進 `$DRILL_WORK`：

   ```bash
   export DRILL_WORK=$(mktemp -d); chmod 777 "$DRILL_WORK"
   export DRILL_DB_PASSWORD=$(openssl rand -hex 16) DRILL_PORT=18090
   read -rs DRILL_PEPPER; export DRILL_PEPPER
   ```

2. 起隔離環境並記開始時間（指令在原始碼根目錄執行）：

   ```bash
   dc() { docker compose -p apikeymgmt-restore-drill -f deploy/backup/drill.compose.yml "$@"; }
   dc build -q migrate api
   date
   dc up -d --wait postgres redis rabbitmq
   ```

   成功：三個服務 `Healthy` 或 `Started`。
3. 還原：

   ```bash
   dc exec -T -e PGHOST=127.0.0.1 -e PGDATABASE=apikeymgmt -e PGUSER=apikeymgmt_owner -e APP_ROLE=apikeymgmt_app \
     postgres sh /backup/restore.sh /work/<檔名>.dump
   ```

   成功：同 B 段步驟 4。正式資料庫的帳號不叫 `apikeymgmt_owner`／`apikeymgmt_app` 時，這份演練會失敗，先找平台維運對齊。
4. 啟動並用 canary 金鑰驗證。`dev-jwt.sh` 簽的是公開的開發用權杖，只對這個隔離環境有效。

   ```bash
   dc run --rm -T migrate
   dc up -d api
   until curl -fsS -o /dev/null http://127.0.0.1:18090/health/ready; do sleep 1; done
   read -rs CANARY_KEY
   ```

   ```bash
   curl -sS -X POST http://127.0.0.1:18090/api/internal/v1/validate-key \
     -H "Authorization: Bearer $(bash scripts/dev-jwt.sh KeyValidator)" -H 'Content-Type: application/json' \
     --data "{\"apiKey\":\"$CANARY_KEY\",\"sourceIp\":\"192.0.2.1\",\"requestedScope\":\"ops:canary\",\"environment\":\"Production\"}"; echo
   date
   ```

   成功：`"valid":true`。兩次 `date` 的差就是還原耗時。
5. 清除：

   ```bash
   dc down -v
   rm -rf "$DRILL_WORK"
   unset DRILL_PEPPER CANARY_KEY DRILL_DB_PASSWORD
   ```

   成功：`docker ps -a` 沒有 `apikeymgmt-restore-drill` 的容器。
6. 填紀錄表。耗時超過資安負責人訂的目標，或任一步失敗：開工單，負責人與期限寫在紀錄表。

## 驗收

- [ ] 排程已建立，最近一次 `backup.log` 是 `OK`，目的地有檔案。
- [ ] 失敗通知實際收到過一次。
- [ ] 保留期限已訂並寫入紀錄。
- [ ] 本季已用真的備份檔還原一次，canary 驗證為 `valid: true`，耗時已記錄。
- [ ] 演練資料與 pepper 已從演練主機清除。

## 出問題時

- 訊息 `certificate verify failed`：CA 檔不對，或憑證已過期。`server certificate for … does not match host name`：`PGHOST` 要改成憑證上的主機名稱。找資料庫管理者，**不要改回 `require`**。
- 還原失敗時資料庫維持空的（單一交易），可以直接重試。
- B 段任何一步過不了：維持 API 停止或 Gateway 未放行，不要讓流量進來。請資安負責人決定下一步。
- 新資料庫確認不可用而舊資料庫仍完好：把新資料庫改名移開、舊資料庫改回 `apikeymgmt`（換過主機時改回兩個 Secret 的連線字串），啟動 API，清快取後放行。
- 找誰：資料庫管理者（資料庫）、資安（pepper、是否放行）、Gateway 團隊（流量與快取）。

## 紀錄

每次備份失敗、還原、演練各填一列。

| 日期 | 類型（演練／實際還原／備份失敗） | 舊資料庫主機與名稱 | 執行人 | 程式版本 | 備份檔名 | data ends at | 耗時 | canary 結果 | 補做項目數 | 問題與追蹤單號 |
|:--|:--|:--|:--|:--|:--|:--|:--|:--|:--|:--|
| | | | | | | | | | | |

保留期限：本機 ＿ 天、遠端 ＿ 天，決定人：＿。（參考值 7 天、35 天）

可接受的還原時間：＿ 小時，決定人：＿。（參考值 4 小時；這是目標，以演練的實際耗時確認）

### 還原後補做（實際還原時逐列填）

| 時間（原操作） | 操作 | 資源 ID | 優先序（1／2／3） | 補做人 | 補做時間 | 已確認 |
|:--|:--|:--|:--|:--|:--|:--|
| | | | | | | |
