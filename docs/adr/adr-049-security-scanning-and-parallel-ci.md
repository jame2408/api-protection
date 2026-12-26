# 源碼與部署設定的資安掃描，CI 拆成平行工作

> Lead-in：pipeline 原本只掃套件與 image 的已知弱點，沒有檢查自己寫的程式與部署設定。本 ADR 補上這兩塊，並把 CI 拆成平行工作，讓整條 pipeline 維持在四分鐘以內。

---

## Status

Accepted (2026-12-25)

- 修改：ADR-012 (e)「CI 與本機執行同一支腳本」改為執行同一支腳本的各分段；ADR-014 Implementation Rule 2、6 的覆蓋率判定，CI 改由獨立工作合併各組報表後執行。門檻、判定方式與本機 full gate 不變。
- 補充：ADR-039 Implementation Rule 10 的每週檢查。
- 2026-12-26 註記：只改文件時略過，見 `docs/adr/adr-054-documents-skip-build-and-tests.md`。
- 同步項目：`scripts/ci-checks.sh`、`scripts/git-hooks/pre-push`、`scripts/deploy-scan.sh`、`scripts/configmap-secrets.py`、`.github/dependabot.yml`、`.github/workflows/ci.yml`、`.github/workflows/code-scanning.yml`、`.github/codeql.yml`、`deploy/k8s/.trivyignore.yaml`、`docs/verification-matrix.md`、`docs/standards/README.md`、`docs/sop/sop-12-routine-maintenance.md`、`README.md`、`docs/user-guide.md`、`docs/adr/README.md`，以及 ADR-012、014、039 的 Status 註記。

---

## Context

- `docs/standards/README.md`「還差什麼」列著「資安導向的源碼掃描」：`Directory.Build.props` 的分析器只看一般品質。
- Kubernetes 設定、Dockerfile 與 GitHub Actions 的安全設定靠人工審查，改壞了不會有人知道。
- CI 的後端工作依序跑格式檢查、建置與全部測試，要 282 至 443 秒。再加掃描只會更慢。

---

## Decision

### 1. 掃描工具

| 對象 | 工具 | 授權與費用 | 沒過時 |
|:--|:--|:--|:--|
| C#、TypeScript、workflow 的源碼 | CodeQL（`security-extended`） | 公開版本庫免費 | 結果列在 Security 頁。PR 上新增高風險問題時會多一個失敗的檢查，但本專案沒有分支保護，仍可合併 |
| Kubernetes 設定、正式用的 Dockerfile | Trivy（`scripts/deploy-scan.sh`） | Apache-2.0 | 中風險以上就失敗 |
| 機密被寫進 ConfigMap | `scripts/configmap-secrets.py` | 自有 | 失敗 |
| GitHub Actions、Dependabot 設定 | zizmor | MIT | 有發現就失敗 |

推上 `main`、每個 PR 與每週各跑一次。zizmor 以離線模式執行，不查需要連線的項目（例如 action 的已知弱點，那由 Dependabot 警示）。`scripts/agent/` 的 Python 只在開發時使用，不掃。

### 2. 掃合併後的 Kubernetes 設定

掃 kustomize 產出的完整設定，不掃單一檔案：補丁片段本身沒有安全設定，單獨掃會誤報。範圍是 `overlays/example`，以及啟用全部 components 的版本。

### 3. 例外要寫理由

接受的發現寫在 `deploy/k8s/.trivyignore.yaml`（`statement`）、該行的 `zizmor: ignore[...]`，或在 Security 頁關閉時填的理由。不得降低門檻或關掉整個檢查。

### 4. CI 平行執行 `ci-checks.sh` 的分段

`static` 與四組測試（`shard 1` 至 `shard 4`）平行，`coverage` 最後合併判定。每一段呼叫的是 `full` 的同一組函式。最後兩組以排除法定義，新增的測試一定會落在其中一組。任何一組沒跑到功能測試，或報表組數不足，就失敗。

### 5. 時間目標

一次推送觸發的全部工作，從開始到結束不超過四分鐘（不含等待 GitHub 分配機器）。超過時調整分組或增加平行度，不得減少檢查。

2026-12-25 在 PR 11 實測：分三組 258 秒，分四組 230 至 234 秒；其中 `AuditPurgeTests` 每條測試都啟動一台資料庫，改為共用一台、每條測試各用一個複製的資料庫後，整體 171 與 198 秒（兩次）。時間從觸發算起，差異來自 GitHub 機器的速度與排隊。

---

## Rationale

Trivy 已經用來掃 image，同一個固定版本可以直接掃設定，不必多信任一個工具。CodeQL 能追蹤資料從輸入流到危險呼叫的路徑，一般分析器做不到。C# 用建置模式，只建置要部署的程式與範例：實測不建置時套件還原失敗，只解析到 80% 的呼叫（低於 CodeQL 建議的 85%），會漏掉問題。

測試彼此共用資料庫，不能在同一個行程內平行，但不同機器各有自己的資料庫，所以以機器為單位拆分是安全的。

---

## Consequences

### Positive

- 自己寫的程式與部署設定有自動檢查，改壞當次就會發現。
- 後端檢查的時間由最慢的一組決定，不再是全部相加。

### Negative / Trade-offs

- 直接推上 `main` 時，CodeQL 的發現不會讓執行變紅。
  - Mitigation: SOP-12 每週檢查 Security 頁的未結項目。
- 每組各自建置一次，用掉的機器時間變多。
  - Mitigation: 公開版本庫的標準機器免費；改為私有時重新評估。
- 掃描工具有誤報。
  - Mitigation: Decision §3，逐項寫理由，不整批關閉。

---

## Alternatives Considered

### Alternative A: Semgrep

Rejected. 免費規則以單一檔案內的分析為主，跨檔案追蹤要付費；CodeQL 對公開版本庫免費且包含跨檔案分析。

### Alternative B: SonarQube Cloud

Rejected. 需要把版本庫授權給另一家服務，資安以外的規則也和現有分析器重疊。

### Alternative C: Checkov 或 kube-linter

Rejected. 與 Trivy 的檢查大量重疊，沒有必要多維護一個工具。

### Alternative D: CodeQL 不建置就分析 C#（`build-mode: none`）

Rejected. 設定較簡單，但實測解析不到的呼叫太多，見 Rationale。

### Alternative E: 換更大的 GitHub 機器

Rejected. 要付費，拆分就能達到目標。

---

## Implementation Rules

1. `.github/workflows/code-scanning.yml` 在推上 `main`、PR 與每週執行 CodeQL、`scripts/deploy-scan.sh` 與 zizmor。
2. 掃描工具以 commit SHA 或 image digest 固定版本；Trivy 的版本只寫在 `.github/workflows/security-scan.yml`。
3. 例外逐項列出並附理由；不得降低 Decision §1 的門檻。
4. `scripts/ci-checks.sh` 的 `static`、全部 `shard` 與 `coverage` 合起來必須等於 `full`；最後兩組以排除法定義。
5. 覆蓋率在 CI 由 `coverage` 工作合併各組報表後判定；本機由 `full` 判定。
6. 一次推送的全部工作四分鐘內完成；調整時不得減少檢查。
7. **驗收**：

   ```bash
   bash scripts/deploy-scan.sh
   # 預期：exit 0
   grep -c 'ci-checks.sh \(static\|shard\|coverage\)' .github/workflows/ci.yml
   # 預期：至少 3
   ```

8. 任何提案修改 1–7，必須先開新 ADR。
