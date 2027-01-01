---
name: bdd-vertical-slice
description: >-
  以垂直切片開發：釐清需求、列出排好序的場景給使用者核准，再逐個場景從 API 打通到資料庫。
  適用於新功能、改既有行為、修缺陷、移除行為與重構。使用時機：使用者提出新需求或模糊的想法，
  或說「實作」「改成…」「修這個 bug」「拿掉這個功能」「重構」「拆場景」「下一個切片」，
  或要決定某個行為該寫在哪個 Bounded Context。
metadata:
  trigger: '"/bdd-vertical-slice", "實作", "下一個切片", "拆場景", "implement scenario", "vertical slice"'
---

# 垂直切片開發

> **一個場景 = 一個垂直切片 = 可交付的最小功能。**
>
> 以場景為單位推進，不以 Bounded Context（BC）為單位。一個場景可能橫跨多個 BC，每個 BC 只做這個場景需要的部分，不預先建好整個 BC。每個切片從 API 打通到資料庫，完成就能單獨驗證與交付。

流程：釐清 → 計畫 → **使用者核准** → 逐個切片（紅 → 實作 → 綠 → 重構）→ PR → **使用者決定合併**。

## 1. 先判斷類型

| 類型 | 開工前要什麼 | 先讓什麼失敗 | `.feature` |
|:--|:--|:--|:--|
| 新行為 | 核准的計畫；架構取捨另寫 ADR | 新增的場景 | 新增 |
| 改既有行為 | 核准修訂後的場景文字 | 修訂後的場景 | 修訂 |
| 修缺陷 | 自行處理；修法牽涉業務取捨才停下問 | 重現缺陷的場景或測試 | 外部看得到的行為才新增 |
| 移除行為 | 核准 | 不需要；刪除後全部仍通過 | 刪除 |
| 純重構 | 不需要 | 不需要；前後都通過 | 不得改動 |

判斷不出類型，或需求有兩種以上合理解讀：停下問，不要自己選。

## 2. 需求還不清楚或範圍較大時

小而明確的變更跳過這一節。

**釐清。** 一次只問使用者一題，問業務事實與痛點。不替使用者作答，也不用「業界慣例」補空白；沒定案的列成待決事項。先查 `docs/adr/`，已有決定的直接告訴使用者。

**寫計畫。** 寫在 `tasks/todo.md`，不另開分析文件：

- 業務事實與名詞，只記使用者確認過的
- 影響哪些 BC。要新增 BC 或改變 BC 界線時先寫 ADR
- 待決事項
- 排好序的場景清單，每個一個勾選框，附場景文字

**排序：**

1. 第一個切片是能從 API 打通到資料庫的正常流程。
2. 產生事件的場景，排在使用該事件的場景之前。前置狀態能由測試直接建立時不受此限。
3. 正常流程在前，拒絕的情況在後。
4. 逐一檢查每個場景需要的基礎設施，排在第一個用到它的切片之前。**漏掉這項會做到一半卡住：**

| 場景文字出現 | 需要 |
|:--|:--|
| 到期、寬限期、「N 小時後」 | 可控制的時鐘（`TimeProvider`） |
| 不同身分、「權限不足」 | 各角色的權杖 |
| 新欄位、新資料表 | migration |
| 通知、掃描工具、IdP 等外部系統 | 測試替身 |

使用者核准計畫後才開工。

## 3. 動手前

- 讀 `.claude/references/dotnet/*.rule.md`、`.claude/references/general/*.rule.md` 與相關 ADR（每個 session 一次）。
- 動到 API 時，讀 `docs/design/api-spec.md` 對應章節。
- 看場景的步驟會碰到哪些 BC。`backend/src/<BC>/` 內每個行為一個資料夾，例如 `KeyLifecycle/RotateKey/`。

## 4. 做一個切片

一次只做一個，通過後才開始下一個。

**先失敗**

1. 只寫場景與步驟程式，執行測試，留下失敗訊息原文。編譯錯誤不算。
2. 沒改程式就通過：
   - 新行為或重現缺陷：暫時破壞要驗證的那道檢查，確認只有這個測試失敗，再還原，並用 `git diff` 確認沒有殘留。
   - 改既有行為：代表修訂沒有改變任何行為，停下回報。
3. 失敗的狀態只留在工作區，不提交。

**再實作**，只做這個場景需要的部分：

Domain → Repository 介面 → Handler → Repository 實作 → Endpoint → `{BC}Module.cs` 註冊

- BC 之間不直接引用，只透過 `backend/src/SharedKernel/Contracts/` 的介面。
- 場景只寫核准過的行為。發現規格缺口就停下問。

**通過之後**看一次要不要重構。production 與測試分開改，各自重跑測試。不需要也要寫一句理由。

## 5. 測試怎麼寫

- 呼叫端看得到的業務行為寫 `.feature`，放在 `backend/tests/FunctionalTests/Features/`。訊息、並行、資料庫升級、基礎設施與純內部邏輯寫同專案的 xUnit 測試。
- 每道檢查都要有通過與拒絕的例子。
- 新增步驟前，先在 `Steps/` 逐字搜尋；相同文字重複宣告會造成 ambiguous binding。
- When 只透過 API 觸發。Then 優先檢查 API 看得到的結果，看不到的內部狀態才查資料庫。
- 狀態值以 JSON 原文比對，不要反序列化後才比（ADR-006）。
- 多個 Given 描述同一個對象時，修改既有資料，不要再建一筆。
- 不使用 `@ignore`；CI 會擋下。

## 6. 提交與 PR

- 場景、步驟與程式放在同一個 commit，不提交失敗的測試。
- 動到 `.feature` 要有 `Spec-change:`，寫明依據，例如 `Spec-change: 新行為 — 環境不符時拒絕（ADR-058，使用者 2027-01-01 核准）`。重現缺陷寫 `Spec-change: defect-repro — <一句話>`。
- 完整檢查：`scripts/ci-checks.sh full`。動到驗證熱路徑或背景工作，依 `docs/performance.md` 重跑 `perf/run.sh`。
- API 有變就更新 `docs/design/api-spec.md`。設計理由寫 ADR。
- PR 說明寫三件事：失敗訊息、通過的總結行、重構判斷。
- 切片開發一律開 PR，檢查全綠後由使用者決定合併。文件與不改變行為的小修正直接推 `main`（`docs/orchestration.md` §7）。全部切片完成後，刪除 `tasks/todo.md` 的計畫。

## 7. 停下回報

`docs/orchestration.md` §3 全部適用，另外：

- 要改未經核准的場景文字
- 要刪除或略過既有場景才能通過
- 工作超出核准的計畫

## 常用指令

```bash
dotnet test backend/tests/FunctionalTests/ --filter "FullyQualifiedName~<Feature 的中文名>"
scripts/ci-checks.sh fast    # 不需 Docker
scripts/ci-checks.sh full
```
