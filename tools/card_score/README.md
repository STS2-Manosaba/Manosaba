# 卡牌強度網頁

| 檔案 | 說明 |
|---|---|
| `build_v2.py`、`report_template_v2.html` | 新版網頁（單人與雙人）：角色勝率 → 各角色哪些卡強、哪些卡弱 |
| `output/Manosaba_card_strength_v2.html` | 新版成品，單檔，直接用瀏覽器打開 |
| `output/party.json`、`output/pick_stats_mp.json` | 雙人的通關率與每張卡的分數，由 `tools/card_values/party.py win --write` 與 `fit.py --party --write` 產生；兩個都在才會出現「單人／雙人」切換鈕 |
| `output/party4.json`、`output/pick_stats_4p.json` | 四人的通關率與卡牌分數，由 `party.py win --size 4 --write` 與 `fit.py --party --size 4 --write` 產生 |
| `card_sig.py` | 判斷一張卡在測量之後有沒有改過（多人頁的「改過」標示） |
| `DESIGN.md`、`PRODUCT.md` | 版面規則、給誰看；改版面前先讀 |
| `card_score.py` | 卡牌靜態資料（名稱、費用、效果文字）→ `output/data.json` |
| `output/card_vars.json` | 每張卡在遊戲裡的實際數值，供效果文字代入；由 `HeadlessSim.dll cardvars <輸出檔>` 產生（`apply.ps1` 會自動更新） |
| `build_report.py`、`report_template.html` | 舊版網頁（資訊較多，含多人與原版角色） |

網頁只是把 `output/` 裡已經算好的數字排版，不會跑模擬。數字怎麼來、改了卡之後怎麼更新，看 `tools/card_balance/SKILL.md`；整張價值表重量看 `tools/card_values/README.md`。

本機重建：`python tools/card_score/build_v2.py`（只需要 Python 3，不用安裝套件）。

資料不完整時會停下來並說明原因，不會產生有缺漏的網頁：
- `incomplete data`：有角色沒有跑局資料或沒有卡，先對該角色執行 `apply.ps1`。
- `card text missing or with an unresolved number`：某張卡的效果文字有代不出來的數值。先重跑 `cardvars` 與 `card_score.py`；若是新的寫法，在 `card_score.py` 的 `render_desc` 處理。

## 要放上網站時

`python tools/card_score/build_v2.py --site <資料夾>` 會產生可以直接上傳到任何靜態網站空間的資料夾：`index.html`（整個網頁）與 `_headers`（Cloudflare Pages 用的快取設定，其他空間可忽略）。

這個專案不負責部署，也沒有 CI；線上網站由另外的專案同步。它需要的只有上面這個指令，以及下列檔案（不必下載整個 repo，裡面有 1.5 GB 圖片與影片）：

- `tools/card_score/`
- `tools/HeadlessSim/output/upgrade_gaps_detail.json`
- `Manosaba/Characters/Common/CommonCardExclusions.cs`
