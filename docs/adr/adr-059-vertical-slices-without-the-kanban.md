# 以垂直切片開發，看板與上游設計技能退役

> Lead-in：260 個場景已全部完成，但技能、看板、帳面與 commit 檢查仍圍繞「先產出全部文件與場景，再逐條啟用」運作。本 ADR 保留垂直切片，把其餘改成現在的做法：計畫由使用者核准，逐個切片實作，經 PR 合併。

---

## Status

Accepted (2027-01-01)

- 裁決依據：使用者 2027-01-01 確認核心是垂直切片，核准技能刪減、`@ignore` 停用，以及需求分析與場景排序改在計畫內進行。
- 取代：
  - ADR-022 §1 分流表的前兩列、Rule 2 與 Rule 5 的帳面更新；其餘（`Spec-change:`、缺陷再現、行為移除）不變。
  - ADR-030 的凍結與晉升規則。
  - ADR-021 §3 對 `tasks/bdd-progress.md` 的規劃。
  - ADR-012 決策 (e) 的「直接於 main 上 commit」。
- 後續：Decision §6 由 ADR-061 取代，小改動可直接推 `main`。
- 同步項目：見 Decision §7。

---

## Context

```text
CLAUDE.md：凍結的是 Discovery 新場景產出
實況：    場景由 46 個增到 260 個，每次都由各自的 ADR 授權

orchestration.md §7：所有階段完成後直接於 main 上 commit + push
實況：    2026-12-26 起 main 上的變更全部經 PR 合併
```

- 沒有待做的場景，也沒有 `@ignore`。找下一個場景、一次啟用一個、晉升、計數都不再觸發。
- `tasks/bdd-progress.md` 的 Wave 表已失準：表內加總 236，實際 260，沒有檢查能發現。
- 四個上游技能會重新產生 ADR-057 刪掉的那些文件。
- **漏洞**：對失敗的場景加上 `@ignore` 並改帳面，所有檢查都會通過。

---

## Decision

### 1. 核心不變：一個場景是一個垂直切片

以場景為單位推進，不以 Bounded Context 為單位。一個場景可能橫跨多個 BC，每個 BC 只做這個場景需要的部分。做法寫在 `.claude/skills/bdd-vertical-slice/SKILL.md`。

### 2. 需求分析與場景排序放在計畫裡

| 原本 | 改為 |
|---|---|
| `domain-discovery` 的六份探索文件 | `tasks/todo.md` 計畫的一小段：業務事實、名詞、影響的 BC |
| Context Map 與 BC 分類 | 只有新增 BC 或改變界線時寫，直接寫 ADR |
| `tasks/bdd-backlog.md` 與使用者晉升 | 計畫中排好序的場景清單；使用者核准計畫即可開工 |
| `backlog-decomposition` 的 Wave 切分 | 技能中的四條排序規則 |
| `tasks/bdd-progress.md` 計數 | 計畫的勾選框；完成後刪除 |

### 3. 不使用 `@ignore`

`.feature` 不得有 `@ignore`，由 `scripts/bdd-lint.sh` 在 commit 前、push 前與 CI 檢查。

```text
before：先提交全部場景並標 @ignore，再逐條啟用
after： 場景文字先列在計畫給使用者核准，再逐條連同實作提交
```

### 4. 保留 `Spec-change:`，移除 `Refactor-assessment:` 檢查

- 動到 `.feature` 的 commit 一律要有 `Spec-change:`，寫明核准依據。逃生口 `ALLOW_FEATURE_MAINTENANCE=1` 不變。
- 重構判斷仍是必要步驟，結論寫在 PR 說明，不再由 hook 檢查。

### 5. 技能

| 技能 | 處理 |
|---|---|
| `bdd-vertical-slice` | 改寫 |
| `coding-style` | 只留必讀清單 |
| `lesson` | 修正範例與類型 |
| `code-review`、`deai-editor` | 不變 |
| `domain-discovery`、`backlog-decomposition`、`requirements-analysis-design`、`doc-coauthoring`、`simplify`、`code-review-context-analyzer` | 刪除 |

### 6. 一律經 PR 合併

從 `main` 開短分支，檢查全綠後由使用者決定合併；合併後等 `main` 的檢查跑完。

### 7. 同步項目

`CLAUDE.md`、`docs/orchestration.md` §2、§3、§7、`docs/verification-matrix.md`、`docs/user-guide.md`、`scripts/bdd-lint.sh`、`scripts/ci-checks.sh`、`scripts/machinery-check.sh`、`scripts/git-hooks/pre-commit`、`scripts/git-hooks/commit-msg`、`tasks/_templates/executor-spec.md`、`tasks/README.md`、`tasks/todo.md`、`tasks/checkpoint.md`、`.claude/agents/executor.md`、`.github/pull_request_template.md`、`docs/adr/README.md`。`tasks/bdd-progress.md`、`tasks/bdd-backlog.md`、`tasks/upstream-map.md`、`tasks/specs/` 移到 `tasks/archive/`。

不在範圍：場景與 xUnit 測試的既有內容；協調角色的分工。

---

## Rationale

### 為什麼保留垂直切片

程式碼就是這樣組織的：每個 BC 依行為分資料夾，端點、處理邏輯與錯誤碼放在一起。每個切片都能單獨驗證與交付，做到一半停下也不會留下半套架構。

### 為什麼停用 `@ignore` 而不是只拿掉帳面

保留它就得保留相關的檢查與紅線，而「略過失敗場景」的漏洞仍在。「數量為 0」比核對帳面簡單，也更嚴。

### 為什麼重構判斷不留 hook

這個檢查只在移除 `@ignore` 時觸發，停用後不會再觸發。

---

## Consequences

### Positive

- 從提出需求到完成只需使用者把關兩處：核准計畫、合併 PR。
- 場景不能再被悄悄略過。

### Negative / Trade-offs

- 大型功能不能先提交全部場景再逐條啟用。
  - Mitigation: 完整清單寫在計畫裡，進度由勾選框呈現。
- 重構判斷沒有機制強制留下。
  - Mitigation: PR 範本固定有這一欄，由審查把關。
- 兩個自建且驗證過的技能只留在 git 歷史。
  - Mitigation: 有用的規則已併入 `bdd-vertical-slice`；原文用 `git show c9b5a5c:<路徑>` 查看。

---

## Alternatives Considered

### Alternative A: 保留 `@ignore` 與「一次一個」，只拿掉帳面

Rejected. 漏洞仍在，紅線與檢查也都得留著。

### Alternative B: 維持現狀，等下一個大功能再調整

Rejected. 接手的模型會照過時的流程開工，重新產生已刪除的文件。

### Alternative C: 保留四個上游技能，只改輸出位置

Rejected. 它們的產出就是分析文件，與 ADR-057 相反；有用的部分只有幾條規則。

---

## Implementation Rules

1. `.feature` 不得有 `@ignore`；`scripts/bdd-lint.sh` 檢查，CI 執行。
2. 動到 `.feature` 的 commit 必須有 `Spec-change:`，機械性整理除外。
3. 新行為、改既有行為與移除行為，場景文字須先經使用者核准。
4. 每次只做一個切片，通過後才開始下一個。
5. 刪除技能時一併刪除 `.agents/skills/` 的連結；`scripts/machinery-check.sh` 檢查兩個方向。
6. **驗收**：

   ```bash
   scripts/bdd-lint.sh
   # 預期：exit 0；在任一場景加上 @ignore 後 exit 1
   ```

7. 任何提案修改 1–6，必須先開新 ADR。
