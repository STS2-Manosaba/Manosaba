# HeadlessSim：無頭遊戲模擬器

在純 .NET 程序中載入遊戲本體 `sts2.dll`、BaseLib 與 Manosaba mod，不啟動 Godot，直接執行遊戲自己的戰鬥、地圖、事件、商店、休息點與獎勵邏輯。用途是以實際遊玩模擬評估卡牌與角色強度。

## 前置

- 遊戲：`F:\SteamLibrary\steamapps\common\Slay the Spire 2`（路徑寫在 `HeadlessSim.csproj`、`Program.cs`）
- BaseLib：沿用 Steam 工作坊版本（`ModLoader.BaseLibDir`，可用環境變數 `BASELIB_DIR` 覆寫）
- Manosaba：讀取 `Manosaba/.godot/mono/temp/bin/Debug/Manosaba.dll`，修改卡牌後先 `dotnet build Manosaba.slnx`
- 卡牌先驗：`tools/card_score/output/cards.csv`

建置：

```powershell
dotnet build tools/HeadlessSim                       # bin/Debug/net9.0
dotnet build tools/HeadlessSim -o tools/HeadlessSim/bin/G/net9.0   # 平行試煉用的第二份
```

## 模式

```powershell
$sim = "tools/HeadlessSim/bin/Debug/net9.0/HeadlessSim.dll"

# 完整一局（3 幕），-v 顯示每個房間
dotnet $sim run TachibanaSherry --runs 5 -v
dotnet $sim run mod --runs 6            # 全部 Manosaba 角色

# 策略調參（每個角色一個子程序平行評估），結果存 output/policy.json，之後所有模式自動讀取
dotnet $sim tune mod --runs 6 --iters 50 --seed 100

# 單卡試煉：牌組 = 起始牌組 + 該卡，打第 1 幕全部普通／菁英／Boss 戰，與基準配對比較
powershell -File tools/HeadlessSim/run_gauntlet.ps1 -Seeds 4 -Shards 3
python tools/HeadlessSim/gauntlet_report.py   # → output/gauntlet_report.md、card_sim_values.json

# 單張卡加入起始牌組後的完整一局 A/B
dotnet $sim card TachibanaSherry --card Bullseye --runs 20
```

共用選項：`--policy p.json`、`--seed N`、`--acts K`（只跑前 K 幕）、`--no-mods`、`--no-sim-values`、`--sim-weight 0.5`。

## 一局的流程（RunSim）

完全沿用遊戲模型，只把 UI 互動換成 bot：

1. `RunState.CreateForTest` → `RunManager.SetUpTest` → `GenerateRooms`；每幕 `SetActInternal` 生成真實地圖
2. 沿地圖走：`RollRoomTypeFor`（問號房）、`CreateRoom`、`BeforeRoomEntered`、`MarkRoomVisited`
3. 戰鬥：官方回合迴圈；bot 以 `TryManualPlay` 出牌、`PlayerCmd.EndTurn` 結束回合，危急或菁英／Boss 首回合用藥水
4. 獎勵：`RewardsSet.WithRewardsFromRoom` + `GenerateWithoutOffering`，卡牌由 `BotSelector` 決定拿或跳過
5. 事件：`EventModel.BeginEvent` 後隨機選未鎖定、不會致死的選項
6. 休息點：`RestSiteOption.Generate`，依 HP 比例選休息或鍛造（升級收益最高的卡）
7. 商店：`MerchantInventory.CreateForNormalMerchant`，依價值／價格買卡、遺物、移除一次
8. 寶箱：`RelicReward`

勝利 = 所有幕的 Boss 都真正被擊敗。分數 = 層數 + 10 × 擊敗 Boss 數 + 30 × 勝利 + 剩餘 HP 比例。

## 策略（Policy／BotSelector）

- 出牌：每張可打的牌估價值 ÷ 費用，取最高者，直到沒有正價值的牌。價值 = 品質先驗 + 傷害 + 需要的格檔 + 能力牌（隨回合衰減）+ 擊殺加成；敵人意圖傷害由 `AttackIntent.GetTotalDamage` 取得
- 選牌品質：`card_score` 的 `relative`，若有 `card_sim_values.json` 則與模擬品質依 `--sim-weight` 混合（「模擬 → 選牌更好 → 牌組更好」的回饋）
- 所有參數列在 `Policy.Spec`，由 `tune` 以共同種子的座標爬山調整

## 無頭化做了什麼（GodotShims／ModLoader）

- `TestMode.TurnOnInternal()`：遊戲內建的測試模式，跳過動畫與等待
- Harmony 攔截 Godot 原生呼叫：Logger、`Time`、`OS`、`StringName`/`NodePath` 建構子、`ResourceLoader`、`FileAccess`、`Engine.GetMainLoop`、版本資訊、存檔遷移、台詞泡泡、hover tip 清除、本地化（回傳 key）
- `NAudioManager` 以空殼實例取代；略過 BaseLib／Manosaba 中目標為音效類別的 patch
- Mod 初始化只做玩法相關部分：設定登記、全部 Harmony patch（目前 BaseLib 285、Manosaba 140 個類別）；略過日誌監聽、Godot 腳本登記、輸入追蹤

## 試煉的卡池與排除

- 卡池：角色 `CardPool.AllCards` 中 Common／Uncommon／Rare／Ancient（HoshoMago 的塔羅牌為 Ancient；她的獎勵、生成、變化由 `Patch_Hosho_Mago_Card_Factory` 強制只給自己的卡池，模擬中已確認生效）
- 排除多人專用卡（`MultiplayerOnly`），單人不會出現
- 報告另外排除需即時操作的卡（`gauntlet_report.py` 的 `REALTIME`，目前為 `WitchIslandExpedition`：攻擊命中時按鍵格擋）

## 驗證紀錄（2026-12-01）

- 策略調參 v1（未做配對檢定）在新種子上無效：預設 29.95 vs 調參 29.84（130 局），參數存於 `output/policy_tuned_v1.json` 僅供參考；`tune` 已改為配對檢定（改善 > 2 SE 才接受）
- 單卡試煉回饋選牌（`--sim-weight 0.5`）在新種子上：配對差 +3.00 ± 1.64（z = 1.8，130 局），方向正確但尚未達顯著

## 已知限制

- 文字一律為 localization key；依賴文字內容的邏輯不正確（目前未發現）
- 需要 UI 的事件會失敗並視為跳過：水晶球（小遊戲）、事件中途開戰（Battleworn Dummy 等）、少數事件內部 NRE。失敗計入 `errors`，該局繼續
- BaseLib `TheBigPatchToCardPileCmdAdd` 與目前遊戲版本不符（實際遊戲應同樣失敗），Manosaba 未使用自訂牌堆
- 戰鬥中的卡牌選擇（棄牌、消耗、選一張）不知道情境，依 `combat_select_best` 一律挑高或低品質
- bot 不會規劃多回合（例如保留能量、特意不打），需要技巧的卡會被低估；模擬結果宜與靜態評分並看

## 學習迭代 v2（2026-12-01）

1. `tune mod --objective bench --iters 60 --seed 1000`：只接受 `w_draw` 0.4 → -0.2（bench 37.12 → 38.42，配對 +1.30±0.57）。
2. `run_gauntlet.ps1 -Mode learnbias`：767 張卡 → +1.5（多出）107、-3（少出）84、0（維持）576 → `output/play_bias.json`。
3. 用新 policy + bias 重跑試煉（舊結果在 `output/gauntlet_v1/`）：與靜態評分相關 +0.35～+0.66（v1 為 +0.25～+0.59）。
4. 新種子 900 完整一局各 130 局：舊 32.04 → 新 34.37（配對 +2.32±1.84），平均樓層 23.1 → 25.0，通關 7 → 7。
5. 種子 2000 每角色 30 局（390 局）：學習前 30.87 → v2 32.46（配對 +1.59±1.11），通關 22 → 26。
6. `tune --objective runs`（種子 3000，12 局×13 角色，50 輪）只接受 `w_quality` 1 → 1.274（`output/policy_v3_runs.json`）；
   新種子 4000 驗證 v3 − v2 = −0.81±0.77，判定為多重比較的偽陽性，**保留 v2（`output/policy.json`）**。
   結論：純調權重已到瓶頸，通關率受限於單步貪婪的出牌方式。

## 迭代 v3：整回合規劃＋實測效果學習（2026-12-01）

- 出牌改為整回合規劃（`Policy.ChooseCard`）：列舉能量內的手牌組合，模擬擊殺與剩餘意圖，最小化承受傷害（`w_hp_taken`，低血量加倍）。
- 選卡依牌組需求（`Policy.PickValue`）：格檔／傷害密度不足、缺群傷時加分，能力牌過多扣分；商店同樣使用。
- 魔女化：`w_majoka` 每層、`w_majoka_cross` 首次達 100（取得角色魔法卡）。
- 排除：`CardValues.IsExcluded` = 多人專用 + 需即時操作（`WitchIslandExpedition`），不選、不買、不測。
- 難度：`--asc N`（傳給 `RunState.CreateForTest` 與調參子程序）。
- 實測效果（`CardEffects.cs`）：`--learn-effects` 量測每次出牌造成的傷害／格檔／抽牌／能量／自傷，存 `output/effects/`；
  規劃時變數讀不到的效果改用實測值。學習模式對未知卡給探索加成。
- 藥水：藥水欄滿時每回合用一瓶（避免浪費），危險或大戰首回合全用。
- 驗證（種子 2000，390 局）：實測效果 +1.54±0.95（通關 19→25）；第一幕過關率約 52%，仍遠低於人類 A0 的近 100%。
- 起始牌組試煉基準：普通戰滿血開打平均損失 39% HP、Boss 勝率 24%；Meruru／Ema／Hanna 明顯較差。

## 迭代 v4：戰鬥級搜尋（存檔／讀檔）＋角色規則（2026-12-01）

- `--search N`：進入可能是戰鬥的房間前用 `RunManager.ToSave` 存檔，以 N 種打法（基準／防守／進攻／佈局／積極用藥）
  各從存檔打一次（`RunState.FromSerializable` + `SetUpSavedSingleplayer` + `GenerateMap` 讀檔），
  依「剩餘 HP + 4×藥水 + 擊殺 Boss」選最好的打法，再讀檔正式打。抽查 28 場：試打與正式打結果完全一致。
  實測效果改為只在啟動時載入、執行中不即時更新，確保可重現。
- 驗證（種子 2000，390 局）：搜尋 5 vs 不搜尋 +9.09±1.27；通關 21→57；第一幕過關 205→248（64%）。
  注意：搜尋等於重玩同一場戰鬥（知道抽牌順序），比人類強；適合衡量牌組上限與卡牌評分。
- 角色規則（`CharacterRules.cs`，`--rules` 開啟）：Meruru 規則經驗證有害（見檔內註解），預設關閉。

## 迭代 v5：自殺藥水修正＋整幕路線規劃（2026-12-01）

- Bug：bot 危急時會喝 `Tredecim`（殺死魔女的藥，對 Manosaba 角色即死），現已列入 `RunSim.NeverUsePotions`。
  除錯工具：`SIM_DEATH_TRACE=1`（`DeathTrace.cs`）在玩家大量失血時印出呼叫堆疊；`SIM_TRACE=1` 另印回合結束 HP／能力。
- `--path-plan`：每步列舉到 Boss 的所有路線，以本局實測戰損模擬 HP，評估獎勵＋抵達 Boss 的 HP − 低血量進戰鬥風險（參數 `pp_*`）；
  Boss 前營火 HP < 80% 即休息。
- 驗證（種子 2000，390 局，皆搜尋 5）：路線規劃 +8.69±1.82；通關 54→86；第一幕過關 260→287（74%）。
  修正藥水後 Meruru 19.33→28.59（路線規劃後 39.62）。
- 抽牌堆感知（`--pile-aware`，抽牌價值依抽牌堆平均品質）：−1.36±1.16，無效，預設關閉。
- 單卡試煉支援 `--search N`（`run_gauntlet.ps1 -Extra "--search 5"`），搜尋前結果在 `output/gauntlet_v2/`。

## 迭代 v6：商店組合、事件選項學習、遭遇機制規則（2026-12-01）

- 預設開啟（各有關閉參數）：路線規劃 `--no-path-plan`、商店預算內最佳組合（含藥水）`--old-shop`、
  事件選項學習 `--no-event-values`、遭遇機制規則 `--no-encounter-rules`。戰鬥搜尋仍為可選 `--search N`。
- 事件選項：過去選項為隨機，視為隨機對照實驗；`event_values.py` 計算各選項相對同事件平均的分數差（收縮），
  輸出 `output/event_values.json`；第一步選期望值最高者，無資料則隨機。
- 遭遇規則（`EncounterRules.cs`）：依原版 Powers 原始碼，流沙即死、Enrage、Smoggy、Rage、Thorns、PersonalHive、
  Galvanic、VitalSpark、WitheringPresence、Tender、Slow、睡眠等；懲罰大於收益時規劃自然不出該牌。
- 驗證（種子 5000，390 局，皆搜尋 5）：商店＋事件＋流沙規則 +5.19±1.95（通關 107→131）；
  其餘遭遇規則再 +3.95±1.40（通關 111→129）。
- Bug：搜尋讀檔後偶有卡牌未登記到 `NetCombatCardDb`，打出時拋例外、戰鬥中止被判「Boss 未擊敗」；
  出牌前 `EnsureCardId` 補登記（摘要列印 `cardid repairs`）。修正後異常失敗 8→0、通關 129→134（種子 5000）。
- 菁英預估損失下限（`--elite-min`，0.35）：種子 6000 −2.14±1.52，無效（少打菁英＝少拿遺物），預設關閉。
- 搜尋版卡牌評分（`output/card_sim_values.json`）與舊版相關 0.90；需佈局／規劃的卡上升（LifeSentence、Sekirinyakudou、TheWorld…）。
- 遺物／機制規則（`RelicRules.cs`，預設開啟，`--no-relic-rules` 關閉；種子 7000、各 60 局、搜尋 5）：
  - Meruru 藥水合成（呼叫 `PotionCraftService`，原為 UI 拖曳操作，bot 從未使用）：通關 7→19，配對 +5.12±1.96（與 Hanna 合計）。
  - Hiro 死亡回溯：未擁有時優先打出；擁有時承受傷害代價 ×0.6、致死門檻加上回溯回復量：+3.01±2.23（通關 7→11）；
    ×0.3 的激進版為 −3.28±2.42。鋼筆營火門檻調整效果為 0，已關閉（`HealTweak`）。
  - Sherry 放大鏡（魔女化只算本回合攻擊增益）、Hanna 羽扇（剩餘能量換金幣、Lv2 飛行 1.5 倍、Lv4 存錢）：皆約 0。
  - Hanna 狀態牌體系（`CalculatedHits` 攻擊次數、Thrifty 額外格檔、製造／利用卡選卡搭配）：選卡有改變，分數約 0。
  - 遺物等級記錄於結果 `Relics`（名稱@等級）；等級經驗為 `[SavedProperty]`，搜尋讀檔後會保留。
- Hanna 人偶（預設開啟，`--no-puppet-rules`）：13 種收藏（第 13 種＝回合結束獲勝）、連動夥伴先打、可可／艾瑪人偶依人偶數加分、選卡搭配。
  兩次各 60 局：+4.40±3.44、+4.34±4.27（通關 4→8，平均人偶 4.5→7.1）。
- 情境試煉（`gauntlet --base-filter Puppet --base-count 3` → `ctxgauntlet_*.csv`）：基準牌組先帶 3 張人偶；
  人偶平均 Δ +0.049→+0.164、其他卡不變。`gauntlet_report.py` 的 `CONTEXT` 讓 Hanna 人偶改用情境 Δ（`compare_ctx.py` 比較）。
- 移除順序（預設，`--old-remove` 為舊版只看品質）：可移除詛咒 → 狀態牌 → 無關鍵字的起始 Strike → 起始 Defend → 低品質；
  Hanna 人偶受保護，Eternal 最後。修正前人偶常被商店移除。種子 9700：+0.85±1.51（通關 145→154）；
  帶「劍技」的 Leia Strike 不列入優先移除（第一版曾使 Leia 通關 14→5）。
- 能力牌升級得到固有優先（預設，`--no-innate-upgrade`）：+0.24±0.45（中性）。`innate` 指令列出各角色此類卡；
  `upgrades` 指令輸出 `output/upgrades.csv`（升級的費用／關鍵字／數值變化，靜態評分對降費、固有、移除消耗都有給分）。
- 連動候選：`synergy_report.py`（最終牌組交互作用，有存活偏差，僅供找候選）。角色比較：`compare_chars.py`
  （Noah、Sherry 起始牌組第一幕 Boss 勝率 100%；原版 0%；Ema／Meruru／Hanna／Alisa 起始牌組弱於原版）。
- 原版角色：`run vanilla`（無靜態評分與實測效果資料，結果僅供參考）。除錯：`SIM_ENCOUNTERS=ID,ID` 讓 bench 只打指定遭遇。