---
name: card-balance-check
description: 新增或修改 Manosaba 卡牌（效果、數值、費用、起始卡）、共用卡權重或排除清單後，用無頭模擬驗證強度是否合適，並在開發者接受後把評分同步到 bot 選牌／出牌與網頁報告。用於「驗證這張卡」「這樣改會不會太強／太弱」「平衡某角色」「同步卡牌評分」等需求。
---

# 卡牌平衡驗證（card-balance-check）

用模擬回答兩個問題：**這張卡改完後強度落在哪裡**、**這個角色整體有沒有變好**。重活都在腳本裡；agent 只負責準備比較對象、讀 `report.md`、提出修改建議。

腳本都在 `tools/card_balance/`，模擬器在 `tools/HeadlessSim/`。PowerShell 指令從 repo 根目錄執行。

需要：Windows、已安裝遊戲、.NET 9、Python 3（`pip install numpy`），以及 `Manosaba/Local.Build.props`（照同資料夾的 `.example` 填遊戲路徑；模擬器也讀它）。BaseLib 用 Steam 工作坊訂閱的那份，沒訂閱時用建置 mod 時複製到遊戲 `mods/` 的那份。

**每次 `dotnet build` 都會把 DLL 複製到遊戲的 `mods/` 資料夾**，遊戲下次啟動就會載入。不想動到遊戲時加 `-p:ModsPath=<別的資料夾>/`。

## 何時使用、先問開發者

新增或修改卡牌後，**先詢問開發者是否要跑這個流程**，並說明：
- 會做什麼：對該角色跑「重新評分選牌價值 → 完整 A10 跑局」，候選與基準各一份；再量改動卡的**整局強度**（bot 隨機選牌跑完整局，拿這張卡比跳過多幾分，與網頁主分數同一種測法），判定它在這位角色的卡裡偏強或偏弱。
- 時間（2026-12-27 在 6 核心電腦上實測，同時開著遊戲）：`-Quick` 約 20～35 分鐘；接受後同步評分（apply）再約 30～45 分鐘。完整版（2 輪、每邊 240 局、1,800 局隨機選牌）估計 1～1.5 小時。核心較少或電腦很忙時會更久。模擬以最低優先權執行，不影響一般使用，但會佔滿剩餘的 CPU。
- token：腳本執行不耗 token；agent 只讀報告與寫建議，約數千 token。若要先試「還沒寫進遊戲的設計」，需要寫模擬用 patch，會多花一些 token（見下方「方案 B」）。

開發者沒同意就不要跑。

## 方案 A：已經改好遊戲程式碼（最省 token）

1. **改卡之前**建立基準快照（若已經改了，先 `git stash` 原始碼 → 建置 → 快照 → `git stash pop` → 再建置）：
   ```
   powershell -File tools/card_balance/snapshot.ps1 -Name before_<主題>
   ```
   快照存的是**目前建置出來的 DLL**，所以要先確定現在的程式碼建置過（剛 clone 或剛切換分支時先 `dotnet build Manosaba/Manosaba.sln`）。
2. 依 AGENTS.md 修改卡牌、五語本地化，`dotnet build Manosaba/Manosaba.sln`。
   開發者沒指定幅度時，先參考同角色同稀有度、同費用的卡，一次小改一步；想比較兩三個數值，用方案 B 的 `-Override` 先試。
3. 執行比較（背景執行）：
   ```
   powershell -File tools/card_balance/check.ps1 -Character <角色類別名> -Cards <卡1,卡2> -Baseline before_<主題> -Tag <名稱> [-Quick]
   ```
   `-Tag` 是這次結果的資料夾名稱，之後同步要用；不填就是 `<角色>-月日-時分`。
   會收到背景工作完成通知就等通知；不會的話，隔幾分鐘看一次 `tools/card_balance/runs/<Tag>/progress.log`，出現 `done ->` 是完成，`FAILED` 是失敗（後面有原因）。
   角色類別名例如 `TonoHanna`、`SakurabaEma`（見 AGENTS.md 卡池表的目錄名）。
   腳本會自己比對快照，找出這位角色與共用卡中改過的卡，並印在 `progress.log`（`also changed since the snapshot`）；`-Cards` 是要在報告裡看強度的卡。
   **改的是能力（Power）、遺物或共用程式時，比對不到用到它的卡，必須自己把那些卡列進 `-Cards`**，否則 bot 會照改動前的價值選它們。
4. 讀 `tools/card_balance/runs/<Tag>/report.md`，依下方「判讀與建議」回覆開發者。

### bot 怎麼選牌，為什麼改過的卡要特別處理

bot 選牌看 `tools/HeadlessSim/output/pick_run_values.json`：每張卡在卡牌獎勵裡「拿比跳過多幾分」，由三成隨機選牌的完整跑局實測（方法見 `tools/card_values/README.md`）。
改過的卡在表裡仍是**改動前**的數值，所以 `check.ps1` 讓候選與基準兩邊都用一份拿掉這些卡的表，改由本次重新評分的選牌價值決定。開發者接受改動後，`apply.ps1` 才會重新實測並寫回表中。
不要手動改這份表。

### 新增一張卡

步驟與改卡相同（先快照，再新增卡牌、五語文字、建置，然後 check），差別：
- `-Cards` 填新卡的類別名。報告的「改動前強度」會是「新卡」；看改動後強度、贏過這位角色多少比例的卡，以及角色整體有沒有變化。
- `被選／出現` 可以確認 bot 有沒有拿到、有沒有選它。
- **bot 只會用它懂的效果。** 傷害、格擋、抽牌、能量、常見增減益它會自己評估；全新機制、需要配合特定牌或時機的卡，它可能不會用或用錯，測出來會偏弱。這時要告訴開發者「可能是 bot 不會用，不代表卡弱」，不要直接建議加強；先看 `tools/HeadlessSim/CharacterRules.cs` 與 `Policy.cs` 裡這位角色的規則，需要時補上打法再測。
- 事件給的、戰鬥中產生的卡不會出現在獎勵，自動改用中途加卡的方式測；多人限定卡目前無法評分。
- 五語文字缺漏或數值變數寫錯時，apply 最後產生網頁會停下並指出是哪張卡。

## 方案 B：先在模擬裡試設計，再決定要不要寫進遊戲

適合「比較幾種改法」。不改遊戲程式碼，用 `tools/HeadlessSim/CardVariants.cs` 做模擬專用的變體：
- 純數值：`-Override "Card.Var=值;Card.Var=值"`（改 DynamicVar 基礎值，不必寫程式）。
- 追加效果：在 `CardVariants.Extra` 加一個代號 → 卡名，並在 `ChainExtra` 的 `switch` 寫效果（原效果保留，之後追加）；取代整個效果則參考 `PreSuspicion`。組合用 `+` 連接：`-Variant a+b`。
```
powershell -File tools/card_balance/check.ps1 -Character TonoHanna -Cards AngelsDice -Variant angel_energy -Quick
```
基準 = 目前程式碼不套變體。選定後再寫進遊戲並用方案 A 確認一次（兩者結果應在誤差內一致）。

## 判讀與建議

`report.md` 有三段（整局強度、角色整體、起始牌組試煉），**判斷太強／太弱以「整局強度」為主**：

**整局強度**（與網頁主分數同一種測法）：bot 在三成的卡牌獎勵隨機選牌，跑完整 A10，比較拿這張卡與跳過之後的整局分數（到達層數＋每隻頭目 10＋通關 30）。強度 1.00 = 同角色（專屬＋共用）同稀有度卡的中間值；分區與網頁相同：1.40 以上強、1.15～1.39 偏強、0.85～1.14 普通、0.60～0.84 偏弱、0.59 以下弱。報告同時列出改動前的強度、95% 區間、贏過這位角色多少比例的卡，以及「不如跳過」。看法：
- 比較「改動前強度 → 改動後強度」，不是只看改動後落在哪一區。改動前的數字來自網頁現有資料。
- 標「誤差大，還不能確定」時不要下結論。要縮小誤差：用**同一個 `-Tag`**、不加 `-Quick` 再跑一次 check，隨機選牌的局會從 900 接著跑到 1,800（mod、`-Cards` 不能變，否則會要求換 Tag）。
- 「有沒有變」是和網頁資料比，兩者不是同一批跑局，只看它有沒有超出誤差，不要引用確切差距。
- 強度只能在同一位角色裡比，不能跨角色比。
- 不會出現在卡牌獎勵的卡（戰鬥中產生、事件給的卡）自動改用「途中加入牌組」的方式測，誤差較大。起始卡看「起始牌組試煉」那一段。

其餘兩段：

**角色整體**：第一幕通關率、勝率、平均分（候選 − 基準，同種子配對 ± 標準誤）。差距小於 2 倍標準誤視為「沒有可測得的差異」。bot 很少拿這張卡時，兩邊幾乎每局都一樣（報告會寫明有幾局不同），這段就不能用來判斷卡的強弱。

**起始牌組試煉**（只作參考；單卡加進起始牌組的 Δ效用，與這位角色同稀有度的其他卡比較，同一次試煉量到。表裡沒有實測值的卡，bot 用它推估選牌價值）：

| 判定 | 百分位 | 建議方向 |
|---|---|---|
| 偏弱 | < 25% | 需要加強（方式依開發者選擇，見下方） |
| 合理 | 25–90% | 不需調整 |
| 偏強 | 90–95% | 可接受但留意；若是普通卡，考慮小幅削弱 |
| 過強 | > 95% | 需要削弱（方式依開發者選擇，見下方） |

起始卡用「多一張／少一張」的邊際價值：> +0.13 偏強、> +0.24 過強（各角色核心起始卡約 +0.13～+0.24）；負值代表它在拖累起始牌組。

**提出調整建議前，先詢問開發者想用哪一種方式**（可複選，或指定某些卡用某種方式），再依選擇給具體方案：
1. **調整數值**：傷害、格擋、層數、費用等。改動最小、最容易預測，但被選次數很少的卡效果有限。
2. **保留主題、追加／移除效果**：原效果保留，追加抽牌、能量、配合角色機制的效果（削弱時則移除或加上觸發條件）。適合「沒人拿」的卡。
3. **重新設計效果**：保留卡名與主題，換成新的效果。影響最大，也最需要開發者把關角色設計。

若開發者已在本次對話或記憶中表明偏好，沿用即可，不必重問。不論哪種方式：
- 通用卡（打擊、防禦、精神創傷）不調整效果，除非開發者明確要求。
- 被選次數很少的卡，加數值幾乎沒有效果；先讓它有用途。
- 只改一張普通卡通常不會明顯改變第一幕通關率；整體強度要靠多張卡或起始牌組。
- 報告只是模擬結果：bot 不是真人，數字用來比較方案，不代表實際勝率。

## 開發者接受後：同步評分（apply）

改動已寫進遊戲程式碼、建置完成、並用方案 A 驗證後，**再詢問一次**是否同步（約 30～45 分鐘）：
```
powershell -File tools/card_balance/apply.ps1 -Tag <check 的 Tag>
```
會依序：
1. 從遊戲讀出每張卡的實際數值（`cardvars`），再重跑靜態卡牌資料（全部卡牌，約 10 秒）。
2. 把該角色重新評分後的選牌價值寫入 `card_sim_values.json`；再讓該角色跑 1,800 局三成隨機選牌的 A10 整局（`tools/card_values/explore.py`），（check 已跑過的局會接著用，前提是 mod 程式碼沒有再改過；commit 或重新建置沒關係，`apply.log` 會寫有沒有接著用）重新估計它整個卡池的價值（`fit.py`），寫入 `pick_run_values.json`（bot 選牌）與 `tools/card_score/output/pick_stats.json`（網頁主分數）。改動的卡不沿用舊值。`runs/<Tag>/fit.txt` 有完整報告，`CHANGED` 開頭的行是改動卡的結果。
3. 刪掉改動卡過時的出牌實測效果，並用 60 局重新學習。
4. 重建該角色的網頁資料：A10 完整跑局 240 局（網頁的第一幕通過率、通關率與牌組快照）、卡池快照試煉、起始卡試煉（多一張／少一張），再合併所有角色產生網頁：`tools/card_score/output/Manosaba_card_strength_v2.html`（主要看這個：通關率與卡牌強弱）與舊版 `Manosaba_card_strength.html`（含多人與原版角色）。另跑一次「受測卡以升級版加入」的同一套試煉，更新該角色的升級差距與升級比例（網頁的升級欄位）。網頁主分數（整局強度）來自第 2 步；只有很少或不會出現在卡牌獎勵的卡（戰鬥中產生、事件給的卡等，腳本自動列出）另外用中途加卡的方式補測，每張 120 個種子，寫入 `tools/HeadlessSim/output/midscan_a1/`。兩者都由 `merge_midscan.py` 換算成網頁分數（含第一幕／第二幕的分期強度、「角色強度」區塊與「跨角色」欄）。資料寫在最新一輪完整評分的資料夾（`tools/HeadlessSim/output/finalN_a10`，N 最大者，自動選取）；網頁由合併結果自動產生，不需另外處理。

線上網頁不會因此更新，要另外部署（見 `tools/card_score/README.md`）。

完成後**重新建置 mod**（`dotnet build Manosaba/Manosaba.sln`），遊戲內自動戰鬥才會用到新的選牌價值。

只重建**改動的那個角色**，其他角色沿用既有資料。中途失敗會直接停下並說明原因；修好後用同一個指令重跑，已完成的隨機選牌跑局會沿用。覆蓋前的檔案都備份在 `runs/<Tag>/backup/`。模擬變體（方案 B）的結果不能 apply。

## 影響所有角色的改動：全角色重算（apply_all）

以下改動會影響每個拿得到共用卡的角色，**不是只跑一個角色就夠**：
- 修改**共用卡**（`Manosaba/Characters/Common/Cards/`）的效果、數值、費用。
- 修改共用卡**權重**（`CommonCardWeights.cs`）或**排除清單**（`CommonCardExclusions.cs`）。
- 修改 bot 打法規則。

流程與方案 A 相同（改動前先 `snapshot.ps1` 建基準），比較與同步改用：
```
powershell -File tools/card_balance/apply_all.ps1 -Baseline before_<主題> -Prefix <主題> [-Cards <共用卡>] [-Quick] [-Characters A,B] [-NoApply]
```
- 依序對每個角色跑 check（重新評分選牌價值＋完整跑局，候選 vs 基準）再 apply（同步評分與網頁），最後寫 `runs/<Prefix>_summary.md` 彙整各角色的第一幕通關率、勝率、平均分差與改動卡的百分位。
- 預設 12 位角色（瑪格拿不到共用卡，略過）。時間：每位角色估計 1.5～2 小時（check＋apply），12 位約一天；`-Quick` 每位約 1 小時，全部約半天。先用 `-NoApply` 只看結果、開發者接受後再 apply 也可以（apply 時用 `apply.ps1 -Tag <Prefix>_<角色>` 逐一同步）。
- 權重／排除只改了某幾位角色時，用 `-Characters` 只跑那幾位；網頁的「共用卡在卡牌獎勵中的占比」直接讀這兩個檔案，重建網頁就會更新。
- 判讀：改共用卡時看各角色的卡牌百分位是否落在合理區間；改權重／排除時看角色整體分數與勝率（平均分差大於 2 倍標準誤才算有差）。

## 只重建網頁

`python tools/card_score/merge_midscan.py`、`python tools/card_score/merge_dsim.py`，再 `python tools/card_score/build_report.py` 與 `python tools/card_score/build_v2.py`。只改版面、數字沒變時，單獨跑 `build_v2.py` 就好。網頁的自動部署見 `tools/card_score/README.md`。整局強度的來源是 `tools/card_score/output/pick_stats.json`（有進 git，13 位角色），以及 `midscan.json` 裡的 `raw`（有進 git：原版角色與不會出現在獎勵的卡），所以任何一台電腦都能重建完整網頁。全部角色從頭重量：`explore.py` 全角色一輪加 `fit.py --write`（見 `tools/card_values/README.md`），再對每位角色執行 `apply.ps1 -Character <角色> -ExploreRuns 0`。原始試煉結果（`HeadlessSim/output/dgauntlet_*.csv`、`bgauntlet_*.csv`）有進 git，所以在任何一台電腦都能重建全部角色；完整跑局資料夾（`finalN_a10`）太大不進 git，沒有的角色沿用 `sim.json` 裡的第一幕通過率與勝率。

## 注意事項

- 腳本用自己的 HeadlessSim 建置目錄 `bin/CB`（隨機選牌用 `bin/CV`），不會和其他正在跑的模擬搶檔案；但同時跑太多模擬會互相拖慢。
- `.ps1` 檔只用 ASCII（Windows PowerShell 5.1 會把無 BOM 的中文讀成亂碼並吞掉下一行）。改中文原始碼用編輯工具或明確 UTF-8 的 Python，不要用 PowerShell Get-Content/Set-Content。有些環境的 Git Bash 指令含中文會直接失敗（exit 127），改用編輯工具。
- 跑局紀錄的 `Act` 從 0 起算：通過第一幕 = `Won` 或 `Act ≥ 1`。
- 不要自行 commit；完成後回報修改、數據與尚待開發者決定的事項。
