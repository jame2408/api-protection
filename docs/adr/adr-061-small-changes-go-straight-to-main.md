# 小改動直接推 main，較大的變更才開 PR

> Lead-in：ADR-059 要求所有變更都經 PR。本專案由一人開發，改錯字也開 PR 沒有帶來額外的審查，只多了等待。本 ADR 依變更的風險決定要不要開 PR。

---

## Status

Accepted (2027-01-01)

- 裁決依據：使用者 2027-01-01 提出一人開發不必事事開 PR，並核准本分法。
- 取代：ADR-059 Decision §6。該 ADR 其餘內容不變。
- 同步項目：`docs/orchestration.md` §7、`docs/user-guide.md`、`.claude/skills/bdd-vertical-slice/SKILL.md`、`tasks/checkpoint.md`、`tasks/todo.md`、`docs/adr/adr-059-vertical-slices-without-the-kanban.md`（Status 註記）、`docs/adr/README.md`。

---

## Context

推上 `main` 與開 PR 執行相同的檢查，本機推送前也會先跑一次。PR 多出來的價值是合併前先看到 CI 結果，以及讓使用者在進入 `main` 前看過內容。這對高風險變更有用，對文件與小修正沒有。

---

## Decision

### 1. 依風險分兩種

| 做法 | 適用 |
|---|---|
| 直接推 `main` | 文件、錯字、註解、不改變行為的小修正 |
| 開 PR，由使用者決定合併 | 改 API、金鑰驗證、權限、資料庫、套件升級、CI 或部署設定，以及 AI 實作的較大變更 |

分不清楚時開 PR。

### 2. 兩種都要等 `main` 的檢查跑完

全綠才回報完成。失敗時立即修正，修不好就還原那個 commit。

### 3. 不設 GitHub 必要檢查

`main` 的 ruleset 維持只禁止強制推送與刪除分支。設了必要檢查，直接推送就會被擋下。

不在範圍：多人協作時的審查規則。

---

## Rationale

### 為什麼不全部直接推

CI 的 Linux 環境、效能與源碼掃描在本機沒有完整執行。高風險變更先在 PR 看到結果，`main` 比較不會壞掉。

---

## Consequences

### Positive

- 小改動少一輪等待。

### Negative / Trade-offs

- 直接推送的改動可能讓 `main` 短暫變紅。
  - Mitigation: 推送前的本機檢查照跑；變紅時立即修正或還原。

---

## Alternatives Considered

### Alternative A: 維持一律經 PR

Rejected. 一人開發時，小改動的 PR 沒有第二個人審查，只增加等待。

### Alternative B: 全部直接推 `main`

Rejected. 使用者會失去在高風險變更進入 `main` 前檢視的機會。

---

## Implementation Rules

1. 屬於 Decision §1 第二列的變更必須開 PR，由使用者決定合併。
2. 推送不得使用 `--no-verify` 略過本機檢查。
3. 推上 `main` 後，檢查全綠才可回報完成。
4. 任何提案修改 1–3，必須先開新 ADR。
