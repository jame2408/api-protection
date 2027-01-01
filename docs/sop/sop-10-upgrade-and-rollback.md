# SOP-10 升版與回滾

做完會讓環境換到新版本並確認正常；不正常時退回原版本。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運 |
| 何時做 | 每次部署新版本 |
| 需要的權限 | `apikeymgmt` namespace 管理權限；image registry 推送；資料庫擁有者帳號（備份用） |
| 需要誰配合 | 版本注意事項要求時：Gateway 團隊、租戶管理員（暫停管理操作） |

背景見[升版與回滾](../operations.md#升版與回滾)。

## 開始前確認

- [ ] 要部署的版本 CI 是綠的。
- [ ] 已讀[升版與回滾](../operations.md#升版與回滾)中，從目前版本到新版本之間**每一個**版本的注意事項，需要事先執行的查詢已執行且結果符合要求。
- [ ] 有 canary 金鑰與 `KeyValidator` client 可用（[SOP-01](sop-01-first-deployment.md)）。舊版還沒有 `KeyValidator` 角色時（從 ADR-041 之前的版本升上來，或要退回那之前），改用原本 `System` 角色的 client：舊版不認得新角色，會回 `403` 或 `401`，那不代表升版或回滾失敗。
- [ ] 目前服務正常（`/health/ready` 回 200，沒有未處理的重大告警）。
- [ ] 不在高流量時段。剛啟動的副本最初約 20 秒回應較慢。
- [ ] 指定了回滾決定人（值班負責人）。

## 步驟

1. **記下目前版本。**

   ```bash
   kubectl -n apikeymgmt get deployment apikeymgmt-api apikeymgmt-web \
     -o jsonpath='{range .items[*]}{.metadata.name}{" "}{.spec.template.spec.containers[0].image}{"\n"}{end}'
   ```

   把兩行輸出與目前版本的原始碼 commit 寫進紀錄。

2. **查這次有沒有資料表變更與設定變更。** 在原始碼目錄：

   ```bash
   git diff --name-only <舊版 commit> <新版 commit> -- backend/src/Infrastructure/Persistence/Migrations deploy/k8s/base
   git ls-tree --name-only <舊版 commit> backend/src/Infrastructure/Persistence/Migrations/ | grep -v -e Designer -e Snapshot | tail -1
   ```

   第一個指令沒有輸出代表沒有變更。第二個指令的檔名去掉目錄與 `.cs` 就是**舊版最後一個 migration 名稱**，寫進紀錄（回滾要用）。

3. **建置並推送新版 image。** 指令同 [SOP-01](sop-01-first-deployment.md) 步驟 1。記下三個 digest。

4. **備份資料庫。** 以擁有者帳號（第一段停下來時，貼上它的密碼並按 Enter）：

   ```bash
   export PGHOST=<主機> PGUSER=apikeymgmt_owner
   read -rs PGPASSWORD && export PGPASSWORD
   ```

   ```bash
   docker run --rm -e PGHOST -e PGUSER -e PGPASSWORD -e PGDATABASE=apikeymgmt \
     -e PGSSLMODE=verify-full -e PGSSLROOTCERT=/ca.crt -v "<資料庫 CA 檔的完整路徑>:/ca.crt:ro" \
     -v "$PWD/deploy/backup:/backup:ro" -v "<輸出目錄>:/out" \
     postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325 sh /backup/backup.sh /out
   (cd <輸出目錄> && shasum -a 256 -c <產生的檔名>.sha256)
   unset PGPASSWORD
   ```

   成功：第一個指令印出 `.dump` 檔路徑，第二個印出 `OK`。失敗就停止升版。CA 檔怎麼取得、憑證錯誤怎麼處理，見 [SOP-06](sop-06-backup-restore-drill.md)。`<輸出目錄>` 要加密且限制存取，容器要能寫入。

5. **依版本注意事項做事前動作。** 例如暫停管理操作、通知 Gateway 團隊。含刪除欄位或改名的版本要先停 API：`kubectl -n apikeymgmt scale deployment/apikeymgmt-api --replicas=0`。**停止期間所有 API 請求都會被拒**，要先取得回滾決定人同意。

6. **改 overlay 的版本。** `kustomization.yaml` 三個 `images` 換成新 digest；有新的設定鍵一併加上。`kubectl kustomize deploy/k8s/overlays/<環境名> > /dev/null && echo ok` 要印出 `ok`。

7. **跑 migration。**

   ```bash
   kubectl -n apikeymgmt delete job apikeymgmt-migration --ignore-not-found
   kubectl apply -k deploy/k8s/overlays/<環境名> -l app.kubernetes.io/component=migration
   kubectl -n apikeymgmt wait --for=condition=complete --timeout=10m job/apikeymgmt-migration
   ```

   成功：`condition met`。此時舊版 API 仍在服務。Job 失敗時這個指令不會提早結束：超過預期時間就另開終端機執行 `kubectl -n apikeymgmt get job apikeymgmt-migration`，狀態是 `Failed` 就按 Ctrl-C。失敗：`kubectl -n apikeymgmt logs job/apikeymgmt-migration`，停止升版並判斷是否要回滾資料表。

8. **滾動更新。**

   ```bash
   kubectl apply -k deploy/k8s/overlays/<環境名>
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api --timeout=10m
   kubectl -n apikeymgmt rollout status deployment/apikeymgmt-web --timeout=10m
   ```

   成功：兩個 `successfully rolled out`。只改 ConfigMap 或 Secret、image 沒變時，另外執行 `kubectl -n apikeymgmt rollout restart deployment/<名稱>`。步驟 5 停過 API 時，確認副本數已回到原值。

9. **驗證。**
   - 依 [SOP-01](sop-01-first-deployment.md) 步驟 18 驗 canary 金鑰：`"valid":true`。
   - 平台管理員能登入管理介面，「金鑰」清單載入正常。
   - 版本注意事項列出的事後查詢已執行，結果符合要求。
   - 觀察 30 分鐘：沒有新的重大告警。

10. **判斷是否回滾。** 符合任一項就回滾，由回滾決定人確認：

    | 狀況 | 判斷方式 |
    |:-----|:---------|
    | 滾動更新 10 分鐘內沒完成 | 步驟 8 逾時 |
    | canary 驗證失敗 | 步驟 9 |
    | 超過 1% 的請求回 5xx，持續 5 分鐘 | 告警 `ApiKeyMgmtServerErrors` |
    | 驗證 P99 超過 50 毫秒，持續 10 分鐘 | 告警 `ApiKeyMgmtValidationSlow` |
    | 管理介面無法登入 | 步驟 9 |

    原因是設定錯誤且能在 15 分鐘內修好時，修設定即可，不必回滾。

### 回滾

11. **確認舊版能退。** 照[升版與回滾](../operations.md#升版與回滾)的回滾條件逐一查詢。有任一條件不符（例如停用的 scope、已建立的簽章金鑰），先處理或改為修正後再前進。
12. **退程式。** 把 overlay 目錄改回升版前的內容（舊 digest 與舊設定），套用時跳過 migration：

    ```bash
    kubectl apply -k deploy/k8s/overlays/<環境名> -l 'app.kubernetes.io/component!=migration'
    kubectl -n apikeymgmt rollout status deployment/apikeymgmt-api
    kubectl -n apikeymgmt rollout status deployment/apikeymgmt-web
    ```

    成功：兩個 `successfully rolled out`，步驟 1 的指令顯示舊 image。這次只改了 ConfigMap、image 沒變時，另外執行 `rollout restart`。

13. **只有舊版無法在新資料表上運作時才退資料表。** **退資料表可能丟失新版寫入的資料**，先重做步驟 4。先 `kubectl -n apikeymgmt scale deployment/apikeymgmt-api --replicas=0`，把下面存成 `rollback-job.yaml`。image 用**新版**的 migrations（舊版不含較新的 migration）：

    ```yaml
    apiVersion: batch/v1
    kind: Job
    metadata:
      name: apikeymgmt-migration-rollback
      namespace: apikeymgmt
      labels:
        app.kubernetes.io/name: apikeymgmt
        app.kubernetes.io/component: migration
    spec:
      backoffLimit: 0
      activeDeadlineSeconds: 600
      template:
        metadata:
          labels:
            app.kubernetes.io/name: apikeymgmt
            app.kubernetes.io/component: migration
        spec:
          restartPolicy: Never
          automountServiceAccountToken: false
          securityContext:
            runAsNonRoot: true
            runAsUser: 1654
            runAsGroup: 1654
            seccompProfile:
              type: RuntimeDefault
          containers:
            - name: migration
              image: <registry>/apikeymgmt/migrations@sha256:<新版摘要>
              args: ["<舊版最後一個 migration 名稱>"]
              env:
                - name: ConnectionStrings__Default
                  valueFrom:
                    secretKeyRef:
                      name: apikeymgmt-migration
                      key: ConnectionStrings__Default
              securityContext:
                allowPrivilegeEscalation: false
                readOnlyRootFilesystem: true
                capabilities:
                  drop: ["ALL"]
              volumeMounts:
                - name: tmp
                  mountPath: /tmp
          volumes:
            - name: tmp
              emptyDir:
                sizeLimit: 256Mi
    ```

    ```bash
    kubectl apply -f rollback-job.yaml
    kubectl -n apikeymgmt wait --for=condition=complete --timeout=10m job/apikeymgmt-migration-rollback
    kubectl -n apikeymgmt logs job/apikeymgmt-migration-rollback
    ```

    成功：日誌列出 `Reverting migration '...'` 與 `Done.`。然後 `kubectl -n apikeymgmt delete job apikeymgmt-migration-rollback`，再把 API 副本數改回原值。退不了時改用備份還原（[SOP-06](sop-06-backup-restore-drill.md)）。

14. **回滾後驗證。** 重做步驟 9。含資料表回退或跨安全版本回滾時，通知資安檢查版本注意事項列出的查詢。

## 驗收

- [ ] 步驟 1 的指令顯示的 image 是預期版本（升版為新版，回滾為舊版）。
- [ ] 兩個 Deployment 就緒數等於副本數。
- [ ] canary 金鑰 `"valid":true`。
- [ ] 版本注意事項要求的查詢結果符合要求。
- [ ] overlay 的版本號與叢集一致，且已提交保存。
- [ ] 升版前的備份檔已確認 `OK` 並妥善存放。

## 出問題時

- **停下來**：步驟 7 之前停止不影響服務。滾動更新中要暫停用 `kubectl -n apikeymgmt rollout pause deployment/apikeymgmt-api`，繼續用 `rollout resume`。
- **退回原狀**：依「回滾」一節。
- **找誰**：值班負責人決定；資料庫問題找資料庫管理者；驗證失敗影響業務時通知 Gateway 團隊。

## 紀錄

| 欄位 | 內容 |
|:-----|:-----|
| 日期、起訖時間 | |
| 執行人、回滾決定人 | |
| 舊版與新版（commit、digest） | |
| 舊版最後一個 migration 名稱 | |
| 備份檔名 | |
| 結果（成功／回滾／回滾資料表），原因 | |
