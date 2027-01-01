# card_values：用隨機選牌的完整跑局量每張卡的價值

量的是「卡牌獎勵裡拿這張卡，比跳過多幾分」，每位角色、每一幕各一個數字。結果同時給兩個地方用：

| 檔案（都在 git 裡） | 用途 |
|---|---|
| `tools/HeadlessSim/output/pick_run_values.json` | bot 選牌（模擬器與遊戲內自動戰鬥，會內嵌進 mod，更新後要重新建置） |
| `tools/card_score/output/pick_stats.json` | 網頁的「整局強度」主分數（經 `merge_midscan.py`） |

整局分數 = 到達層數 + 每隻頭目 10 + 通關 30。A10 第三幕要連打兩隻頭目。

**改了一張卡想知道強不強，請用 `tools/card_balance/SKILL.md` 的流程**，不要直接用這裡的腳本；它會在開發者接受改動後自動呼叫這裡。這裡是「定期重量一整張表」或除錯時才直接用。

## 需要什麼

- Windows、.NET 9、Python 3（`numpy`）。
- mod 已建置過（`dotnet build Manosaba/Manosaba.sln`）；模擬器會載入建置出來的 `Manosaba.dll`。
- 不需要任何 repo 以外的資料：先驗就是現有的 `pick_run_values.json`。

## 步驟（從 repo 根目錄執行）

```
python tools/card_values/explore.py --tag <名稱> [--chars TonoHanna,...] [--runs 1800] [--seed <沒用過的起始種子>]
python tools/card_values/fit.py     --tag <名稱> [--chars ...] [--changed 卡1,卡2]           # 只看報告
python tools/card_values/fit.py     --tag <名稱> [--chars ...] [--changed 卡1,卡2] --write    # 寫入上面兩個檔案
dotnet build Manosaba/Manosaba.sln                                                          # 讓遊戲內的 bot 也用新表
python tools/card_score/merge_midscan.py ; python tools/card_score/merge_dsim.py ; python tools/card_score/build_report.py ; python tools/card_score/build_v2.py    # 重建網頁
```

- `explore.py`：跑 A10 整局，三成的卡牌獎勵隨機回答（在提供的卡與跳過之間均勻抽）。中斷後用同一個指令續跑，已完成的檔案會保留。輸出在 `tools/HeadlessSim/output/explore_<名稱>/`（不進 git）。
- `--seed`：每一輪用新的區段，否則只是重跑同樣的局，不會增加資訊。
- `--changed`：效果改過的卡或新卡。它們的舊數值不會被當成先驗，全部由新資料決定。**漏列就會被舊數值拉住。**
- 只有這次有跑的角色會更新，其他角色保留原本的列。
- 會佔滿 CPU，但以 Idle 優先權執行，不影響一般使用。

## 怎麼看 `fit.py` 的報告

- `agreement of the two halves`：兩半種子各自算出的牌價相關。第一幕約 0.95 以上、第二幕約 0.85 以上算正常；明顯偏低代表局數不夠。
- `check on unseen seeds`：新表和現有表比，每局多幾分（用沒看過的種子）。`by the random choices alone` 後面的 `~` 是標準誤，差距小於 2 倍標準誤就是「看不出差別」，這在只是定期更新時很正常。
- `largest changes`：變動最大的卡，`sd` 是新值的標準差。
- `CHANGED`：改動卡在三幕的分數、贏過該角色多少比例的卡，以及被拿的次數。
- `WARNING ... only N runs`：該角色局數不足，多數卡會停在舊值。

## 整張表重量時的規矩

1. 全角色要用同一版 bot 與同一版 mod 收資料。
2. **不要丟掉舊表從頭算。** 2026-12-26 實測：只用一輪新資料取代舊表，整局反而差 1.7±0.9 分；以舊表為先驗再用新資料修正才穩定。
3. 換成新表之前，用沒用過的種子跑整局比較（新表 vs 舊表，13 角色各 120 局以上），不能明顯變差。模擬器用 `--pick-run-values <檔案>` 指定要用的表。
4. 改動 bot 打法後，牌的價值會跟著變（bot 變得會用的卡會升值），值得重量一次；沒有大改就不必頻繁重量，價值表相當穩定。

## 限制

- 只有會出現在卡牌獎勵的卡才量得到。被選不到 15 次的卡（`common.py` 的 `MIN_TAKEN`）不算量到，不會寫入 `pick_stats.json`。事件給的卡、戰鬥中產生的卡也沒有資料；`not_offered.py` 會列出這些卡（多人限定卡除外），由 `card_balance/apply.ps1` 用中途加卡的方式補測。
- 很少出現的稀有卡誤差較大（看 `sd`）。如果 bot 根本不會用某張卡，量出來的價值會偏低；這種情況要先修 bot 的打法（`tools/HeadlessSim/Policy.cs`），再重量。
- `explore.py` 只代表單人 A10、由 bot 操作的結果。雙人另外量，見下一節。
- 原版五位角色沒有用這個方法量，網頁上仍是舊的逐張掃描資料。

## 雙人

兩個 bot 一起打，同樣是 A10 整局。結果是另外兩個檔案，不會動到單人的數字：

| 檔案（都在 git 裡） | 用途 |
|---|---|
| `tools/HeadlessSim/output/pick_run_values_mp.json` | bot 有隊友時的選牌表：單人的價值與雙人量到的排序各半。沒有這個檔案時沿用單人表 |
| `tools/card_score/output/pick_stats_mp.json` | 網頁「雙人」的卡牌強度，只用雙人量到的數字 |
| `tools/card_score/output/party.json` | 網頁「雙人」的通關率：每位角色、每種搭配 |

```
python tools/card_values/party.py explore --tag <名稱> --seed <沒用過的起始種子>       # 78 種組合各 130 局、三成隨機選牌，約 5 小時
python tools/card_values/fit.py --tag <名稱>[,<前一輪>] --party                         # 只看報告；加 --write 寫入前兩個檔案
python tools/card_values/party.py win --tag <另一個名稱> --seed <新種子> --mirror --write  # 用現在的 bot 量通關率，--mirror 加上兩人同角色
```

- `explore --few 150`：到目前為止被選不到 150 次的卡（稀有卡、多人限定卡）會被額外放進隨機選項，選到就直接加入牌組；多人限定卡的機率是三倍。這樣少見的卡也有足夠樣本。
  全部重測（不沿用舊局）時要用很大的值，例如 `--few 100000`：次數是看舊的 `pick_stats_mp.json`，舊次數已足夠的魔法卡和多人限定卡不會被放進選項，重測後就沒有分數。
- 稀有卡在一輪裡常常被選不到 15 次；把前一輪的名稱一起放進 `--tag` 可以補足。
- 換選牌表之前，一樣要用新種子跑整局比較（`party.py win` 兩個資料夾、同樣的種子，各放一份 `pick_run_values_mp_used.txt`）。只用雙人量到的價值取代單人表，實測每局差 2.7±0.6 分，所以才各取一半。
- 改了一張卡不必重跑整輪：`tools/card_balance/team_update.py`（`apply.ps1` 會自動呼叫）只重量那張卡與那位角色的組合。整輪重量是 bot 打法大改時才需要。
- 每張卡會記住測量時的卡面（`sig`，由 `card_score/card_sig.py` 算）；卡面變了而分數沒重測，網頁就標「改過」。
- 只對一位角色生效的多人設定寫在 `policy_char.json` 的 `<角色>+mp`。

## 四人

```
python tools/card_values/party.py win     --tag <名稱> --size 4 --teams 208 --seed <新種子> --write      # 208 支隨機隊伍各 10 局，約 2 小時 → party4.json
python tools/card_values/party.py explore --tag <名稱> --size 4 --teams 650 --seed <新種子> --few 300    # 約 7 小時
python tools/card_values/fit.py --tag <名稱> --party --size 4 --write                                    # → pick_stats_4p.json（只給網頁用）
```

2026-12-29 的結論：四人時一張卡對勝負的影響約為雙人的四分之一。6500 局分成兩半各自計算，相關只有 0.14（雙人 0.74），單獨測量大多是雜訊；但真正的強弱順序和雙人幾乎相同，能力牌稍強。所以 `--size 4` 是用雙人的實測推算，再用四人資料微調。bot 在四人時沿用雙人的選牌表。
