# 只改文件時不跑建置、測試與源碼掃描

> Lead-in：只改文件的 PR 也要等後端測試、前端測試與 CodeQL，約三分半鐘，而這些檢查不讀文件。本 ADR 讓純文件的改動只跑靜態檢查，並定義什麼算文件。

---

## Status

Accepted (2026-12-26)

- 修改：ADR-049 Implementation Rule 1，推上 `main` 與 PR 的源碼掃描略過純文件的改動，每週排程不變；`static` 移到獨立的 workflow。其餘規則不變。
- 2027-01-01：清單的 `docs/**` 改為逐一列出子目錄，因為測試會讀 `docs/api/`（規則 3，見 ADR-060 §7）。
- 修改：ADR-012 (e) 的本機 pre-push，純文件時只跑 `scripts/ci-checks.sh static`。
- 同步項目：`.github/workflows/static.yml`、`.github/workflows/ci.yml`、`.github/workflows/code-scanning.yml`、`scripts/docs-only.sh`、`scripts/ci-checks.sh`、`scripts/git-hooks/pre-push`、`docs/orchestration.md` §7、`docs/user-guide.md`、`docs/verification-matrix.md`、`docs/adr/README.md`，以及 ADR-012、049 的 Status 註記。

---

## Context

PR #18 只改文件，仍執行 11 個工作，最久的 CodeQL 196 秒、前端 168 秒。其中會讀文件的只有 `static`（70 秒）：用字、ADR 結構、指標、BDD 帳面。

### 易混淆概念釐清

| 路徑 | 算文件嗎 | 原因 |
|---|---|---|
| `docs/**`、`tasks/**`、`.claude/references/**` | ✅ | 沒有任何建置或測試讀取 |
| `README.md` | ❌ | `frontend/test/development-secrets.test.ts` 會讀它的範例密碼 |
| `CLAUDE.md`、`AGENTS.md`、`.claude/skills/**` | ❌ | 影響代理人的行為，數量少，照跑 |
| `*.feature` | ❌ | 測試本身 |

---

## Decision

### 1. 列出可以略過的，不是列出要跑的

```yaml
# ci.yml 與 code-scanning.yml 的 push、pull_request
paths-ignore:
  - docs/**
  - tasks/**
  - .claude/references/**
```

所有改動都在清單內才略過；只要有一個檔案不在，就全部執行。漏列新目錄的後果是多跑，不是漏檢查。

### 2. 靜態檢查永遠執行

放在自己的 workflow `static.yml`，沒有路徑條件。

### 3. 本機 pre-push 用同一份清單

`scripts/docs-only.sh` 從 `ci.yml` 讀清單，判斷要推送的改動；判斷不出來時一律跑完整檢查。

---

## Rationale

### 為什麼看路徑而不是副檔名

`README.md` 有測試在讀。目錄界線明確，也不會因為在程式目錄放了一個 `.md` 而誤判。

### 為什麼不在工作內部判斷

那樣要多一個先跑的工作，每個改到程式的 PR 都會多等幾秒。`main` 沒有必過檢查（ADR-012），整個 workflow 被略過不會讓 PR 卡住。

---

## Consequences

### Positive

- 純文件的 PR 由約三分半鐘降到約一分半；推送前由約三分鐘降到一分鐘內。

### Negative / Trade-offs

- 清單在兩個 workflow 內共出現四次。
  - Mitigation: `scripts/docs-only.sh --check` 在靜態檢查中確認四份相同。
- 日後若有測試開始讀清單內的檔案，改那個檔案不會觸發測試。
  - Mitigation: 新增這種測試時，把該目錄移出清單；`main` 上下一次程式改動也會執行全部測試。
- 日後若把 CI 設為必過檢查，被略過的 workflow 會讓 PR 一直等待。
  - Mitigation: 屆時改為在工作內部判斷；ADR-012 目前不設必過檢查。

---

## Alternatives Considered

### Alternative A: 一律全部執行

Rejected. 等待換不到任何保障：被略過的檢查不讀這些檔案。

### Alternative B: commit 訊息加 `[skip ci]`

Rejected. 靠人判斷，而且連靜態檢查一起略過。

### Alternative C: 用第三方 action 判斷改動的路徑

Rejected. GitHub 內建的 `paths-ignore` 已足夠，不必多信任一個外部 action。

---

## Implementation Rules

1. `static.yml` 不得設定路徑條件。
2. `ci.yml` 與 `code-scanning.yml` 的 push、pull_request 使用相同的 `paths-ignore`，項目只能是 `<目錄>/**`。
3. 建置、測試或部署會讀取的目錄不得列入清單。
4. 每週排程的掃描不受影響。
5. **驗收**：

   ```bash
   bash scripts/docs-only.sh --check
   # 預期：exit 0，列出清單
   ```

6. 任何提案修改 1–5，必須先開新 ADR。
