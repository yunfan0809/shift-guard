# Shift Guard ｜ 排班審核台

[線上操作](https://yunfan0809.github.io/shift-guard/) · [OpenAPI 契約](openapi.json) · [CI 與部署紀錄](https://github.com/yunfan0809/shift-guard/actions)

**Vue 3 · TypeScript · ASP.NET Core 10 · C# · Microsoft Agent Framework · PostgreSQL 17**

模型能回傳有效 JSON，仍可能把一位請假的員工排進兩班。這套審核台逐輪保留原始輸出和失敗原因，只有通過所有檢查才提供可採用的班表。

1. 按「執行驗證」。第一輪違反請假與工時規則，第二輪是破損 JSON，第三輪提供合規班表。展開各輪即可查看原文。
2. 改為重送相同內容，保留衝突案例，三次失敗後結果為空，畫面提示人工覆核。
3. 載入合規案例再驗證，第一輪即停止。按「回看」比較三筆結果。

## 匯入月班表

選月份 → 下載 UTF-8 CSV 或 Excel → 保留 A1 版本、日期與 E1 至 E3 編號 → 上傳預覽 → 比對差異後整批確認。首次可將 E1 全填 AM、E2 全填 PM、E3 留空，再把其中一天的 AM 移給 E3。空白表示未排班，會清除舊指派。每天兩班各一人，晚接早會被拒絕。請只使用可信、無公式的示範範本。可下載錯誤報告或指派 JSON。

瀏覽器解析檔案，Pages 只在記憶體模擬。Docker 版由 [C#](api/Monthly.cs) 依固定設定建立 Plan，重跑 ScheduleValidator，再將整月快照一次寫入 PostgreSQL。GET /api/reviews/months/{yyyy-MM} 讀取目前版本，POST 同路徑送出 { rows, version }。過期版本回傳 409，請下載最新班表再修改。依工作階段、月份隔離，未檢查跨月銜接或外部請假紀錄。這是單人確認，尚未串接替班提案與主管簽核。

## 試試人工改選

在「臨時替班」保留 E2 願意、E3 皆可。離線模式優先選 E2，改選 E3 並填寫原因後，畫面保留原建議和偏好分數 1 → 0。這是單班偏好，不能代表整月公平性。Pages 完全在瀏覽器模擬，Docker 版會驗證及保存最近可回看的決定。

```mermaid
flowchart TD
    P["指定一筆待替換的排班"] --> V["逐人替換並驗證完整班表"]
    V --> C{"有合格人選嗎"}
    C -->|沒有| Stop["停止並請人工處理"]
    C -->|有| M["離線排序或模型選擇編號"]
    M --> Save["保留原始提案與輸入快照"]
    Save --> Review["人工確認或改選並填寫原因"]
    Review --> Check["重新驗證與一次性寫入"]
```

### 替班 API

- `POST /api/reviews/proposals` 接受 plan、row（從 0 起算）、preferences（員工 ID 對應 −1、0、1）及 mode（offline 或 live）。上限 100 人、100 班、2,000 筆指派與 2,000 筆請假。單筆修改無法修復全表時回傳 422，不呼叫模型。
- [替班服務](api/Replacement.cs) 僅把候選序號、該班偏好與本次班表已排分鐘數送到模型。模型只能選回一個序號，無效時最多試三次。離線版依偏好、已排分鐘數、輸入順序排序。兩個模型入口共用[內嵌規格](api/AI_SPEC.md)，每個程序同時只接受一個即時模型請求。
- `GET /api/reviews/proposals` 依工作階段取最近十筆。成功提案記錄模型、規格版本、嘗試次數與耗時。離線模式呼叫數為零。
- `POST /api/reviews/proposals/{id}/decision` 傳 employeeId 與 reason。伺服器保留原始提案，另存審查工作階段、時間、原因及前後偏好分數。重複提交回傳 409。只記錄快照上的決定，不改正式班表。
- 本機 PostgreSQL 會保存原始輸入與原因，請使用合成資料。工作階段沒有主管身分驗證。尚未支援跨版本合併、背景排程、預算對帳或自動發布。

## C# 後端架構

實線表示現有呼叫或資料流，虛線表示後續規劃。線上展示只執行瀏覽器模擬器。

```mermaid
flowchart TD
    API["ASP.NET Core API"] --> Review["班表審核 /reviews"]
    API --> Plan["動態班表 /reviews/validate"]
    Review --> Replay["離線回放"]
    Review --> Gen["IRosterGenerator"]
    Gen --> Agent["OpenAI Agent"]
    Gen -.-> Local["本機模型"]
    Agent --> Roster["Roster 解析與重試"]
    Replay --> Roster
    Roster --> Validator["ScheduleValidator"]
    Plan --> Validator
    Validator --> Setup["班次、休息與名單預檢"]
    Setup --> Index["人數、重複與請假檢查"]
    Index --> Rules["每日班數與跨班休息"]
    Roster --> Repo["ReviewRepository"]
    Repo --> DB["PostgreSQL"]
    Roster -.-> Metrics["跨版本品質與成本評估"]
```

[驗證器](api/Scheduling.cs) 先檢查班次設定，再依班次建立員工集合。新增失敗代表同一人重複排入同一班。接著依員工排序，以上一段工作最晚的結束時間計算間隔，避免巢狀班次掩蓋衝突。[測試案例](tests/SchedulingTests.cs) 涵蓋跨年、跨夜休息和重疊班次。

## 兩種執行方式

公開展示由 [TypeScript 模擬器](web/src/model.ts) 在瀏覽器計算，重新整理會清空。Docker 版使用相同的 [Vue 介面](web/src/App.vue)，透過 HTTP 連到獨立 API，資料存於本機 Docker volume。兩種版本均使用虛構範例。

需要 Docker Compose v2 與可連線下載映像檔的環境。進入專案根目錄執行下列指令，開啟 [本機介面](http://127.0.0.1:8812/)。

```sh
git clone https://github.com/yunfan0809/shift-guard.git
cd shift-guard
docker compose up --build --wait --wait-timeout 210
```

```mermaid
flowchart LR
  Vue --> Nginx -->|/api| API
  API --> PostgreSQL
  API -. optional .-> OpenAI
```

Nginx 只綁定本機 8812，將 /api 轉送到 api:8080。先 POST /api/session 取得 token，再帶 Authorization: Bearer <token> 及 Accept: application/json。後端簽發的示範憑證有效四小時，舊版 UUID 已失效。重設會建立新工作階段，原有資料仍保留在資料庫。示範帳號及預設密碼只適用本機，請勿對外發布 Compose 服務。

## 驗證管線

[Roster.cs](api/Roster.cs) 將產生器以委派注入 ReviewAsync。每輪先解析 JSON 並拒絕未知欄位，再檢查 4 筆資料、員工白名單、日期班別組合、同日分配、請假及晚班後接早班。第 1、2 天各有 AM、PM，員工為 Aya、Bo、Kai，Bo 在第 2 天 AM 請假。錯誤陣列會傳給下一輪，最多三輪。失敗時 schedule 為 null，前端僅提示覆核，沒有自動發布或人工簽核流程。

| API | 契約 |
|---|---|
| GET /api/config | 回傳 live 是否可選，不回傳金鑰 |
| POST /api/reviews | 回傳 id、mode 和 result，內含 schedule、trace。欄位錯誤 400，模型失敗 502，缺金鑰 503，逾時 504 |
| GET /api/reviews | 依建立時間倒序列出工作階段最近 10 筆結果 |

```json
{"mode":"repair","raw":"[]"}
```

repair 先驗證 raw，失敗後依序重播破損 JSON 與固定合規範例。repeat 重送原文，raw 最多 4096 字元。live 只傳固定規格與驗證回饋，不傳使用者編輯的草稿。回應 trace 中的每一步有 number、raw 和 errors。

[ReviewRepository](api/ReviewRepository.cs) 透過 Npgsql 以參數化 SQL 寫入 PostgreSQL。reviews 以 UUID 作主鍵，記錄 owner、created、mode、result JSONB；owner 和 created 有複合索引。示範憑證沒有帳號綁定或個別撤銷功能，容器重建後可能需要重設。請使用合成資料。範例會保留原始回應，正式環境要增加登入、授權、遮罩與保留期限。

## 驗證自訂班表

在 Docker 版以同一個 Bearer 憑證呼叫 `POST /api/reviews/validate`。此端點只驗證傳入資料，不呼叫模型、不寫入歷史。下例兩名員工跨年值班，扣除休息後每人工作 480 分鐘。把第二筆 E2 改成 E1，可同時看到 DUPLICATE 與 COVERAGE。

```json
{
  "employees": [
    "E1",
    "E2"
  ],
  "shifts": [
    {
      "id": "A",
      "start": "2026-12-31T16:00:00",
      "end": "2027-01-01T01:00:00",
      "required": 2,
      "breaks": [
        {
          "start": "2026-12-31T20:00:00",
          "end": "2026-12-31T21:00:00"
        }
      ]
    }
  ],
  "assignments": [
    {
      "shiftId": "A",
      "employeeId": "E1"
    },
    {
      "shiftId": "A",
      "employeeId": "E2"
    }
  ],
  "leave": [],
  "minimumRestMinutes": 660
}
```

每個班次實例有唯一 ID。起訖時間使用同一地區的本地日期時間，跨日要寫出隔天日期。每日一班依開始日判斷，required 為確切人數，leave 指定整班請假。請一併傳入邊界前後相關班次，系統不會自動讀取上月資料。設定錯誤時不回傳工時計算。HTTP 200 仍須檢查 valid，errors 提供錯誤碼與相關 ID。此範例不涵蓋完整勞動法規。

## 選用真實模型

Docker 預設可離線驗證。要啟用 Microsoft Agent Framework 與 OpenAI，在專案根目錄未納管的 .env 設定 OPENAI_API_KEY 和選用的 MODEL（預設 gpt-4.1-mini），重新執行 docker compose up -d。切換到 OpenAI 即時生成後按下按鈕會產生供應商費用。整段模型請求期限為 80 秒，API 若失敗會回傳錯誤，不以假資料替代。請勿將此本機端點開放到外網。

## 驗證重點

[xUnit](tests/RosterTests.cs) 檢查格式、未知欄位、四種業務錯誤、提早停止、回饋、重試上限及讀取隔離。HTTP 測試驗證 PostgreSQL 歷史和拒絕結果。CI 不使用真實金鑰，無法驗證供應商可用性或模型品質。

## 測試、部署與排查

```sh
sh check.sh
docker compose ps
docker compose logs --tail 50 api
docker compose down
```

[check.sh](check.sh) 建置容器，建置前端時執行 [Vitest](web/src/model.test.ts)、vue-tsc 和 Vite，接著執行後端測試及 [HTTP 整合測試](smoke.mjs)。成功時最後輸出 PASS。Docker 可能重用已通過測試的建置快取，可用 docker compose build --no-cache web 強制重跑。測試使用新的示範工作階段，不清空資料庫。停止服務會保留 volume。

若出現 502，先看 api 和 db 日誌，確認資料庫初始化完成。若工作階段失效，按右上角重設。更新前端或後端後請重建容器。修改範例規則時，同步修改兩套實作與相對應的測試。

[GitHub Actions](.github/workflows/verify.yml) 在 PR 和 main 執行檢查，通過後僅從 main 以 Vite demo 模式建置並發布 web/dist。自行 fork 時請在 Settings → Pages 將來源選為 GitHub Actions。部署不會上傳資料庫、後端環境變數或容器。
