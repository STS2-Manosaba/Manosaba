# 多人卡牌評分計畫

狀態：P0 戰鬥部分可行（2026-12-08）。2026-12-03 建立。

P0 結果（`mpprobe A,B[,C] --enc ENC`，MultiSim.cs）：
- `RunState.CreateForTest` 傳入多名玩家，加上 `NetSingleplayerGameService`，可以正常開戰。
- 敵人的多人血量加成正確。例如 2 人打 KIN：跟班 59 → 129、祭司 190 → 418。
- 輪到每位玩家時，切換 `LocalContext.NetId` 與 `BotSelector.Player`，再用 `Policy.ChooseCard` 出牌即可。
- 注意：要等所有玩家都出完牌，才逐一 EndTurn。任一玩家先 EndTurn，其他玩家的回合會直接結束（單人網路服務的行為）。
- 實測：2 人（Sherry + Noah 起始牌組）打贏 KIN、3 人打贏甲蟲，沒有錯誤。
- 尚未確認，留到 P1：獎勵／商店／休息是否各玩家獨立處理、地圖投票、事件的團體選項。

P1 結果（2026-12-08，`mprun A,B[,C,D] --runs N --seed S`，MultiSim.cs `MultiRun`）：
- 共用 `RunSim.Combat`／`Visit`。`RunSim.Party` 不為 null 時：
  - 戰鬥：全隊每回合各自出牌，全部出完才結束回合。
  - 獎勵、休息、商店、寶箱：每位玩家各自處理。
  - 非共享事件：每位玩家各打一份。共享事件與戰鬥事件：由隊長決定。
  - 地圖路線：由隊長（玩家 1）決定。
- `SwitchTo` 切換行動玩家：NetId、選牌器、角色選牌值、該角色參數，以及獎勵／事件同步器的 `_localPlayerId`（否則事件獎勵會報錯）。
- 進房 hook（`AfterRoomEntered`）每個房間只觸發一次。
- 戰鬥中陣亡的玩家由引擎在戰鬥結束時復活（`ReviveBeforeCombatEnd`）。全隊陣亡才算輸。
- 引擎行為：怪物的單體攻擊會打到**所有**玩家（`PerformMove` 目標是全部玩家）。所以每位玩家用 `IncomingDamage` 算自己的受傷是正確的，不需要「威脅分擔」規則。
- 單人回歸：新舊程式 6 局結果完全相同。
- 實測：2 人 8 局、3 人 4 局、4 人 3 局，全部 0 錯誤。
  - Sherry + Noah：8 局贏 1 局。
  - 4 個弱角色常在第一幕普通戰全滅：每人承受完整傷害，敵人血量卻依人數倍增。
- 尚未處理：
  - 選牌紀錄（Picks）由全隊共用一個選牌器，還沒有依玩家拆開。
  - 多人限定卡在 bot 選牌值裡沒有分數。
  - 指定隊友的牌（給隊友格擋、增益）目前預設給自己。
前置條件：單人評分（第 5 輪）與各角色調參完成之後才開始。
範圍：先以 2～4 人為主；模組可支援到 13 人，大隊伍放在最後抽樣驗證。

## 一、為什麼不能直接沿用單人評分

1. **有些卡只在多人時有意義。** 目前模擬器把「多人限定」（`CardMultiplayerConstraint.MultiplayerOnly`）的卡整張排除，這些卡完全沒有分數。
2. **有些卡的效果會隨隊友改變。** 例如：
   - 假摔：隊上有 Hiro 時，會塞一張牌給她
   - Ema 的 YouDidWell：隊友陣亡時觸發
   - 給隊友格擋、對隊友施加效果的牌
   - Coco 捉迷藏這類跨角色連動
   - Hanna 的人偶牌：對應角色真的在隊上時，價值可能不同
3. **敵人和戰鬥節奏都不同。** STS2 多人模式會依人數提高敵人血量，敵人的攻擊目標會分散，一回合內也有多人出牌。同一張卡在多人局的相對價值可能和單人差很多。
4. **組合數量爆炸。** 13 個角色兩人組有 91 種，三人組 455 種，四人組上千種，不可能每種組合都完整測。

## 二、分階段計畫

### P0：可行性確認（約半天）

最大的未知數，要先確認無頭模擬器（HeadlessSim）能不能跑多人：

- 能否建立 2～4 名玩家的冒險（`RunState.CreateForTest` 傳入多位玩家），並正確套用敵人的多人血量加成。
- 多人戰鬥的回合流程：每位玩家都出牌，全部結束回合後才換敵人。
- 各玩家獨立的獎勵、商店、休息處；地圖投票。
- 選擇同步機制（`PlayerChoiceSynchronizer`）在模擬器裡能否讓每位玩家各自由 bot 決定（目前用 `NetSingleplayerGameService`）。

如果引擎在模擬器裡無法支援多人，就要改用簡化模型，例如「單人 + 模擬隊友效果」，準確度會大打折扣。先確認這點再往下做。

### P1：多人完整跑局（約 1～2 天）

- 每位玩家各由一個 bot 控制，沿用各角色的參數（`policy_char.json`）。
- 跨玩家的決策：地圖投票採多數決或由隊長決定；事件中的團體選項用同一套事件判斷（`Decisions.EventPick`）。
- 先用固定的幾組隊伍跑通，例如強＋弱、雙弱、四人混合，確認不會卡住、結果合理。

### P2：bot 的團隊打法（約 1～2 天，最影響準確度）

單人 bot 不懂隊友，在多人局會打得很差，評分也會跟著失真。要補的規則：

- **指定隊友的牌**：給格擋、增益的對象，選血最少或被敵人鎖定的隊友。
- **出牌順序協調**：先上易傷、虛弱、增益，再讓隊友攻擊；擊殺時避免浪費傷害。
- **威脅分擔**：判斷敵人這回合要打誰，被打的人優先防禦，其他人輸出。
- **團隊資源**：藥水、遺物、選卡時考慮隊伍缺什麼，例如隊上沒有群體攻擊。

每條規則都用多人跑局做配對驗證，方法和單人相同（同種子 A/B，改善超過誤差才採用）。

### P3：多人卡牌評分（約 1 天跑分）

沿用單人效果最好的「實戰牌組快照評分」：

- 從多人跑局取得每位玩家第一、二幕 Boss 前的牌組和遺物狀態，遺物狀態用 `RunSim.RelicState` 記錄。
- 把要測的卡加進其中一位玩家的牌組，隊友牌組不變，打相同的遭遇，和不加卡的版本配對比較。
- 指標改用**團隊勝率與團隊總損血**，因為有些卡的價值完全體現在隊友身上。

隊友組合用抽樣，不窮舉：

- 每張卡測試時，隊友從 13 個角色中隨機抽樣，例如 2 人局抽 6～8 種隊友。
- 輸出「平均多人分數」，再拆成「和哪些隊友特別好或特別差」。
- 會跨角色連動的卡（假摔、人偶、捉迷藏等）額外對指定隊友加測。

### P4：報告（約半天）

網頁（`tools/card_score/output/Manosaba_card_strength.html`）新增多人分頁：

- **單人分數 vs 多人分數**：一眼看出哪些卡在多人局特別強或特別弱。
- **多人限定卡**第一次有分數。
- **角色搭配矩陣**：哪兩個角色同隊特別強或特別弱。
- **隊伍人數的影響**：2、3、4 人分開看，分數有沒有隨人數改變。

## 三、擴充到更多人（5～13 人）

- 跑局和評分的程式本身不限人數，只是組合更多、計算量更大。
- 在 2～4 人的結果穩定後，挑少數有代表性的大隊伍抽樣驗證，看分數有沒有隨人數明顯改變；有明顯改變的才針對大隊伍專門測。

## 四、計算量估計

- 單人評分約 3 小時；多人每場戰鬥要模擬多位玩家，加上隊友抽樣，2～4 人的完整評分估計 **10～20 小時**，適合分批、分夜跑。
- 驗證每條 bot 團隊規則約需 1～2 小時。

## 五、主要風險

1. **引擎在模擬器裡跑不了多人**：P0 就會知道，會影響整體做法。
2. **bot 團隊打法不夠好**：評分會反映「bot 不會配合」，而不是卡牌真正的強度。所以 P2 要在 P3 之前做好。
3. **雜訊更大**：隊友抽樣會增加變異，需要更多場次才能得出可信的分數。

## 六、建議順序

單人評分與角色調參完成 → **P0 可行性確認** → 可行則 P1 → P2 → P3 → P4；不可行則回報限制與替代方案。

P5 排在最後：所有多人調整（P2～P4）完成後才開始。

### P2 追加：依效果決定目標（2026-12-08 使用者補充，屬邏輯調整，排在 P5 AI 隊友之前）

目前 `ally_target` 只用「隊友沒擋住的傷害」選目標，也只重新計算格擋價值。要改成依卡牌和藥水的實際效果決定：

- **多人卡（AnyAlly／AnyPlayer）**：依效果類型分別估值，比較「給自己」與「給各隊友」，選價值最高的。
  - 格擋：看誰沒擋住的傷害最多。
  - 力量、能量、抽牌等增益：看誰本回合能用上，例如手上還有攻擊、還有可出的牌。
  - 回血：看誰缺血。
  - 解除負面狀態：看誰身上有那個狀態。
  - 可以給自己的卡，自己也列入比較，不一律給隊友。
  - 做法：用 `CardEffects` 的實測效果資料，或逐張標註效果類型。
- **藥水（AnyAlly／AnyPlayer）**：同樣依效果分類。
  - 回血藥給缺血的人。
  - 格擋、敏捷類給會被打的人。
  - 力量、能量類給本回合輸出最多的人。
- **遺物依角色調整權重**：目前 `RelicValue` 用全角色共用的學習值。改成依角色分開學（各角色跑局資料），單人選遺物和多人寶箱分配都能用。
  - 多人寶箱可用來協調誰拿哪個：總價值最高、不搶。

每項都用多人 A/B 驗證（`mp_ab.ps1`），遺物權重另用單人整局驗證。

P2 結果（2026-12-08，7 組雙人隊伍，每組 30～40 局）：

| 參數 | 內容 | 結果 | 決定 |
|---|---|---|---|
| `ally_target` 1 | 給隊友的牌給沒擋住傷害最多的人 | 勝 8 → 19、+2.6 層 | 採用 |
| `mp_interleave` 1 | 輪流出牌 | 持平 | 採用（貼近遊戲） |
| `mp_vote` 1 | 路線多數決投票 | 兩輪各 +0.9 層，勝場持平 | 採用 |
| `ally_target` 2 | 依效果估值選目標（卡與藥水） | ±0 | 關 |
| `mp_interleave` 2 | 先出所有非攻擊、非格擋的牌 | −2.5 層 | 關 |
| `mp_interleave` 3 | 先出易傷、虛弱、力量、活力牌 | +0.6 層但勝 −4 | 關 |
| `mp_interleave` 4 | 同上，但只在該牌本來就是首選時 | −0.3 層 | 關 |
| `mp_team_debuff` 1 | 易傷、虛弱 ×（1 + 隊友數） | −1.0 層 | 關 |
| `relic_char` 1 | 單人：遺物依角色分開學 | 兩半 −0.07 / +0.17、勝 −5 | 關 |

- 結論：手調的團隊規則都沒有勝過「輪流出牌＋單人分數」。多人時哪些牌該有不同分數，等 P3 用多人實戰重新評分量出來；有了多人分數後，`mp_team_debuff`、`mp_interleave` 3／4、`ally_target` 2 可以再測一次。
- 已知問題：Mago + Noah 打 Infested Prisms 時，一人陣亡後偶爾卡在無限回合（560 局中 3 次）。

## 六之二、P4.5：多人遊玩邏輯補強（2026-12-09 使用者要求：AI 隊友實測前先把出牌與遊玩邏輯做完整）

每項用 `mp_ab.ps1`（7 組雙人）或 `mpgauntlet --cards`（單卡多人試煉）驗證，有提升才採用並 commit。

1. **多人分數持續為負的卡逐張稽核**：先查 bot 是否用錯（時機、目標、對生成卡的處理），像 DyingMessage（−0.75 → −0.07）。
   - 對象：Inhibition（給玩家能力）、GuiltQuestion（給隊友 2 張 GuiltSuspicion）、TrialStart（全隊抽牌堆加 Vote）、LeiaProtect、MiriaProtect、Scabbard、PerformanceDress、InformationSharing、MindSharing、BorrowYourBody、MovieInvitation、IsekaiElevator、TraumaReveal、LetHeartBurn、TheCenter。
   - 修正後用單卡多人試煉重測，並更新多人分數。
2. **隊友塞給我的牌**：GuiltSuspicion、Vote 等由隊友產生、放進我的手牌或抽牌堆的卡，確認 bot 會正確打出或保留。
3. **原版多人卡稽核**：Coordinate、Rally、TagTeam、HuddleUp、Intercept、CoveringFire、Largesse 等原版角色的多人卡，確認目標與時機。
4. **寶箱協調**：多人寶箱裡 bot 之間先溝通分配，讓總價值最高、不進猜拳（P5「AI 不搶」的模擬基礎）。
5. **共同事件投票**：共享事件改成各 bot 投票、多數決，平手跟較弱玩家（與地圖 `mp_vote` 同一套）。
6. **三人隊伍**：用 3 人隊伍跑整局，確認穩定（無卡死、無錯誤）並看打法是否需要調整。
7. **第二幕多人快照試煉**：補第二幕的多人分數，讓後期選牌也有多人依據。
8. **Fool／Vakuu 接管**：確認接管期間其他玩家的出牌順序與 bot 行為正確。
10. **殺人衝動誤傷隊友（使用者 12/09 補充）**：`MurderousImpulsePower`：持有者用攻擊牌造成傷害後，隨機打一名隊友，傷害 = 總傷害 × 層數 × 大廳倍率（預設 10%）。`Scabbard` 會讓誤傷集中到持有者，`PrisonForTwo` 會排除特定目標，`Inhibition`（抑制）期間不觸發。模擬器已照預設倍率執行這個機制，但 bot 還不會應對。要加：
    - 預估隊友本回合的誤傷，納入自己的格擋需求（隊友出攻擊牌前先格擋）。
    - 抑制、梅露露的魔法、Scabbard 等防誤傷手段的價值，依誤傷量估算。
    - 魔女化／殺人衝動層數控制：比較「多疊層數的輸出」與「誤傷隊友」的取捨。
    - 大廳的自訂敵人血量、攻擊倍率與誤傷倍率：模擬器讀相同設定，分別在預設值與幾組常見設定下驗證。
11. **指定隊友後觸發後續效果的卡（使用者 12/09 補充）**：例如對特定隊友使用才有額外效果（目標條件、隊友身上的狀態、角色）。逐張找出這類條件，讓選目標時把後續效果算進去。
12. **多人限定卡的分數上網頁（使用者 12/09 補充）**：以上邏輯補完後重跑多人限定卡（含各角色）的多人試煉，把分數和最搭隊友更新到網頁多人區塊；並把多人分數換算成與單人相同的強度尺度一起顯示。
13. **組合通關率（使用者 12/09 補充）**：13 角色兩兩組隊（91 組）各跑整局，做「組合 × 通關率／平均層數」表，找出特別適合多人的角色與卡牌。結果放網頁多人區塊。依此調整卡牌分數；是否改卡由開發者決定，agent 只提供資料。
進度（12/09）：
- 1：DyingMessage 時機（採用）、ScapeGoat／LeiaProtect 只在必要時替隊友擋（採用）、給隊友格擋依隊友需求估值（採用）、GuiltSuspicion 不打（無差，bot 本來就不打）。BorrowYourBody 隊友無力量時不打（測試中）。
- 6：三人隊伍 4 組 × 10 局，0 錯誤、無卡死。
- 8：TheFoolPower 在引擎回合開始的 hook 內自動打完，bot 出牌在之後，順序正確，不需修改。
- 10：誤傷應對 `mp_ff`／`mp_ff_self` 各 210 局 −0.07／+0.08 層 → 關閉（誤傷需要魔女化 ≥100，且只有 10%，實際影響小）。
- 11：指定隊友的卡依角色或狀態選目標（3 人以上才有差）；雙人則改用依隊友角色的多人分數選牌：兩輪 210 局勝 24→30、26→33 → 採用。
- 13：78 組雙人各 20 局已完成並上網頁；Noah 的組合通關率 25～65%，其餘多在 0～20%。
  - 同角色雙人 13 組與單人基準已跑（`mp_solo_mirror.ps1`，mpp_a1 的 solo_*／X+X）；待併入網頁矩陣對角線。
  - 第二幕多人試煉完成（mpg_a2，832 張），與第一幕相關 0.82；分數存 `mp_card_*_a2.json`，尚未接進 bot。
  - 倒地復活：引擎 `ReviveBeforeCombatEnd` 在隊友打贏時以 1 HP 復活，模擬器正常（雙人紀錄 228 次 1 HP 續行）。
  - `mp_potion_ally`（採用）：AnyPlayer／AnyAlly 的回血、格檔藥水給最需要的隊友，普通戰隊友將死也用。Meruru×7 隊友各 40 局：勝 17→21、層數 +0.16（雜訊內，邏輯正確故採用）。力量／能量藥水仍給自己。
  - Inhibition（採用，無開關）：目標改為殺人衝動層數最多、尚無抑制的玩家。Anan −0.083 → −0.047、Ema −0.041 → −0.016（各 880 場）；新 csv 放 `mpg_fix/inh_*`。
  - LetHeartBurn `mp_heartburn`：只在必死或燃燒蓋過多數敵血時打。−0.042 → −0.045 無差 → 維持關閉。
  - 第一幕重跑（mpg_a1b）改用 `MANOSABA_BIN=bin/modsnap_NM` 固定 DLL 快照，避免開發者在主目錄建置時影響模擬。
  - 第一幕重跑完成並重算分數（`--override output/mpg_fix2/*.csv`），與舊分數相關 0.986。Miria 分片 7 在 LuckTransfer 中途後整個程序勝率崩落（68% → 13%），5 張卡各自單獨重跑都正常 → 程序內狀態外洩，原因未明；已用單獨重跑結果取代。日後重算前先檢查各分片 win 與 base_win 差距 > 5% 的異常。
  - 第二幕多人分數 `--mp-a2`（第一幕 1:0.6 混合，第二幕起只用第二幕）：7 隊 × 40 局，勝 30→29、層數 −0.61、王 −12 → 不採用，維持關閉（`mp_card_quality_a2.json` 保留）。
  - 5 共同事件投票 `mp_event_vote`：7 隊 × 40 局，勝 34→34、層數 −0.05（共享事件少，幾乎無差）→ 維持關閉。
  - P5 開工：`Manosaba/AiTeammate/AiPeer.cs`（以 AI id 入列動作、冒名送訊息、丟棄送給 AI 的封包）、`AiChoices.cs`（AI 的卡牌選擇由房主用 bot 作答並冒名同步）。尚未有任何入口會註冊 AI，所以目前完全不影響遊戲。
  - BorrowYourBody `mp_noop_skip`：−0.039 → −0.047（雜訊內）→ 維持關閉。
  - 14 初步結論：原版 2 人敵血 ×2.2～2.6、敵方格檔與能力層數也放大，所以多人本來就不一定比單人好打。Noah 同角色 80% > 單人 65%；Nanoka 65%→25%、Anan 平均層數 33.6→20.1 落差最大，下一步逐場比對這兩位。
  - 14 結論：原版怪物攻擊 `AttackCommand.FromMonster` 預設 `TargetingAllOpponents`，每次攻擊打全部玩家，所以每人受傷與單人相同，敵血卻 ×2.2～2.6；bot 的 `IncomingDamage` 以每人受全額計算是正確的。Anan 雙人多死在第一幕菁英 BYGONE_EFFIGY（敵血倍增後打不完），屬遊戲難度設計，不是 bot 錯誤。多人勝率要高於單人只能靠大廳倍率／加成設計（開發者決定）。
14. **多人勝率低於單人的原因調查（使用者 12/09 補充，優先）**：多人理應比單人好打，目前卻多半更低。逐項比對同角色單人／雙人：死亡層數與死因（哪場戰鬥）、敵人血量倍率與傷害、殺人衝動誤傷量、選牌／休息／商店決策是否被多人分數拉偏、隊友間目標分配與格檔浪費。找出最大的落差後修 bot，或確認是模擬器的多人規則錯誤。
  - 14 追加（12/10）：一般戰每場掉血多人不高於單人；差距在 Boss（第二幕三個 Boss 每人死亡率 0.31～0.39 對單人 0.21～0.29）。工具：`mp_boss_trace.ps1`＋`boss_trace_report.py`（逐回合比較）、`boss_only_ab.ps1`＋`boss_only_report.py`（用第 N 幕 Boss 前實戰牌組只打一個 Boss 做 A/B）、`mp_ab_dirs.py`（兩個目錄同種子比較）。
    - `mp_block_mult` 1.2（採用）：多人格檔權重 ×1.2，490 局勝 53→59、層數 +0.25。
    - 營火 MEND `mp_mend`／`mp_mend_below` 0.65（採用）：不休息的人替「自己休息後仍低於 65%」的隊友補血；層數 +0.30～0.39、王 +6～13。AI 隊友：自己 ≥60% 且隊友 <35% 時用 MEND。
    - Sandpit（The Insatiable）每位玩家各一個計時器，FranticEscape 只加自己的 → 改為只看自己的 Sandpit（bug 修正，採用）。提早墊 Sandpit `enc_sand3/4`、`enc_sand_race` 都沒有幫助或變差 → 關閉。
    - Sloth（Knowledge Demon，每回合最多出 N 張）`sloth_rule`（採用）：只打該 Boss 8 角色 × 60 份牌組，勝率 48.9% → 53.5%。
    - Doom（Mago 的 Death 對所有玩家 +5 Doom；玩家回合結束生命 ≤ Doom 即死）`doom_rule`：含 Mago 7 隊 × 40 局，勝 9→8、層數 −0.11 → 關閉。
    - `mp_boss_hp_mult`（多人 Boss 戰再放大少受傷權重）1.3／1.6 都無明顯差 → 關閉。
    - Enrage（Test Subject，任何玩家打技能都讓 Boss +力量）：`mp_enrage`（扣分 × 存活人數）多人快照 15.6%→12.5%；`enc_enrage_mult` 0.5／0 多人與單人都在雜訊內 → 都關閉。工具 `mp_boss_only_ab.ps1`（隊伍快照只打一個 Boss）。
    - 改完後 Boss 逐回合（mpt_boss3）：KNOWLEDGE_DEMON 多人死亡率 0.10（單人 0.20）、THE_INSATIABLE 0.22（0.17）；仍落後的是 TEST_SUBJECT 0.65（0.32），主因為敵血隨人數放大。
    - 整隊陣亡分佈（mpa_today B，280 局）：第一幕 Boss 54、第二幕一般戰 43、第二幕 Boss 34、第三幕 Boss 34；第一幕 Boss 多人與單人每人死亡率相近，屬一般打法／牌組強度。
    - 已知模擬器問題：隊友 1 HP 進場、第一回合開始前就死亡時戰鬥卡住（mpa_today P2023 Mago+Noah，OWL_MAGISTRATE），約 1/280 局。已補上「回合中死亡的玩家也標記為準備結束回合」，但該局仍卡住，另有原因，未再深究（約 3/2080 局）。
    - `mp_damage_mult`（多人輸出權重）：1.15 兩輪勝 38→46、34→28，合計層數約 −0.25；1.3 勝 34→28 → 關閉。
    - Vantom Slippery 多人版 `mp_slip`（扣掉被滑溜吃掉的傷害，/10 尺度；舊單人規則少除 10 才會讓 bot 不攻擊）：隊伍快照 74.7→75.8、75.5→75.5 → 關閉。
    - Ceremonial Beast Plow `plow_rule`（採用，單人多人都生效）：打到 Plow 門檻以下會暈眩並清除力量，原本 w_stun 沒涵蓋。只打該王：單人 69.3→70.7、68.2→69.5（100 份），多人 78.4→79.1。
    - 敵人 Intangible `enemy_intangible`（採用）：Test Subject 的 Nemesis 每隔一回合無形，原本 bot 當全額傷害估計；改為本組出牌的攻擊段數上限。只打 Test Subject：多人 13.2→13.8、11.8→12.9，單人 3.6→4.0。
    - Constrict `constrict_rule`（關閉）：回合結束的可格擋傷害加進 IncomingDamage。起始牌組只打 SLITHERING_STRANGLER_NORMAL（13 角色 × 200 局）：勝率 89.2 vs 89.4，掉血 0.4907 vs 0.4915 → 雜訊。starter_enc_ab.ps1 的報告現在也列平均掉血（勝率飽和時用）。
    - 敵方受傷倍率 `enemy_take_mul`（關閉）：擊殺計算時把敵人自己的 ModifyDamageMultiplicative（已上的易傷 ×1.5、Flutter ×0.5…）換算成卡面單位。雙人 7 隊三輪：勝 40→39 / 30→35 / 55→46，層數 +0.55 / −0.19 / −0.38，王 +10 / +5 / −12 → 雜訊。
    - PaperCuts `paper_rule`（關閉）：Scroll of Biting 每次未格擋攻擊扣最大生命 → 未擋時扣分 × 層數 × 段數。第三幕快照牌組只打 SCROLLS_OF_BITING_NORMAL（13 角色 × 60）：勝率 54.2 / 54.3 / 54.2（0/1/2），掉血 0.664 / 0.662 / 0.663 → 幾乎不改變決策。（起始牌組打這場全滅，第三幕遭遇要用快照牌組測。）
    - Adaptable `adapt_rule`（關閉）：Test Subject 第一、二形態被打倒只是換形態（下個敵方回合復活、不攻擊），不給 +100 戰鬥結束分。只打該王：多人 14.4→14.5、單人 3.2→3.2，決策完全相同 → 落差是輸出不足，不是判斷。
    - PainfulStabs `stabs_rule`（關閉）：Test Subject 第二形態未格擋的每段攻擊塞 Wound → 未擋時扣分 × 段數。只打該王（--loss-depth）：多人 14.4 / 14.6 / 14.8，單人 3.2 / 2.8 / 2.8，掉血深度兩邊都略差 → 雜訊。
    - Boss 戰激進度（使用者 12/10 建議：Boss 戰線長，該用血換輸出；每幕開頭 Ancient 補 80% 已損失生命，第三幕王後血量無用）。原本 Boss 戰 w_hp_taken 寫死 ×1.3（更保守），改為參數 `boss_hp_mult`，另有 `boss_dmg_mult`。
      - 雙人 7 隊 × 60（種子 1500）：0.7 勝 50→53／王 +5；0.5 勝 50→55、層 +0.27、王 +10；0.7＋傷害 ×1.2 勝 50→54。種子 2500：0.5 勝 50→58、層 −0.17、王 +2；0.3 勝 50→49、層 −0.49、王 −18。
      - 單人 validate 3 種子 × 13 × 30：+0.66／+0.36／−1.02，勝 166→161 → 單人中性。
      - 一度只在多人採用 `mp_boss_hp_mult` 0.385（等效 ≈ 0.5），但 78 組雙人 × 20 局（種子 300）同程式比較：關 178 勝／王 1783，開 159 勝／王 1763。各角色不一（Nanoka −16、Miria −10、Hanna −8；Mago +6、Anan +5）。合計 A/B +13、91 組 −19 → 撤回，維持 1.3。Boss 戰「用血換輸出」在整體上沒有穩定效果。
      - `race_rule`（關閉）：長期戰每點傷害加值 hpW × 敵方每回合傷害 ÷ 我方每回合輸出（只在 Boss、剩 ≥2 回合）。單人只打 Boss（13 角色 × 40，各幕三王）：第一幕 67.5 → 60.8（0.5）→ 56.3（1），第二幕 28.8 → 24.9 → 22.9，掉血深度也一致變差 → 明顯有害。
      - 單人只打 Boss 掃 `boss_hp_mult` 1.0／1.3／1.6／2.0：第一幕 67.4／67.5／66.5／65.9，第二幕 27.8／28.8／29.3／28.5 → 不敏感，維持 1.3。結論：Boss 戰攻守比例已在局部最佳，「用血換輸出」整體有害。
      - `mp_block_mult` 1.4（vs 1.2）：勝 50→49、層 −0.23、王 −8 → 維持 1.2。
    - **玩家攻略對照（使用者 12/10 要求，持續進行）**：依整隊陣亡排行，逐一搜尋網路攻略（PC Gamer、untapped.gg、mobalytics、game8 等），把可量化的打法轉成 bot 規則，用只打該戰的 A/B 驗證。
      - VANTOM：Slippery 期間每段只扣 1 血並消耗 1 層 → 先用多段／低費攻擊剝層，大單發留到層數歸零後；第 2、3 回合（尾刺）要格擋；跨幕回血，Wound 比血量更要緊。→ `enemy_slippery`（擊殺計算上限）＋`slip_strip`（剝層價值），只打 VANTOM（60 份）：單人 70.5 / 69.8 / 71.1 / 70.2（現行／上限／＋0.5／＋1），多人 77.6 / 75.5 / 76.5 / 77.7 → 雜訊，關閉。
    - 陣亡時身上的藥水（新欄位 `PotionsAtDeath`）：雙人 1008 人次陣亡中 152 帶藥水、單人 657 中 99；最多的是 Fortifier（74／58）與 LesserPainKillerPotion。
      - Fortifier（目前格擋 ×2）只在出牌前判斷，那時格擋通常為 0 → 從未使用。`fortify_late` 5：出牌後若可多擋 ≥5 就用。
      - 瀕死全用只在出牌前判斷 → `potion_last_stand`：出牌後剩餘傷害仍致命就喝掉所有有效藥水。
      - 兩者合開：單人 2 種子 × 390 +0.13／−0.13（勝 69→69 兩組），雙人 7 隊 × 60 勝 44→46、層 +0.08 → 雜訊內、邏輯修正，採用。
      - THE_KIN：擊殺 Priest 即結束戰鬥；能 2～3 回合打死就集火 Priest。（舊分析：KIN 目標選擇正確，待用攻略再核對）
      - TEST_SUBJECT：第一形態 100 血，可硬吃／藥水撐第一擊、在第二擊前打倒；第一形態技能給 Boss 力量（已測 enc_enrage_mult，雜訊）；第二形態未格擋塞 Wound（已測 stabs_rule，雜訊）。
      - AEONGLASS：攻略一致認為是「比快」的戰鬥，手上 Wither 回合結束扣血，拖久必輸。查證 Wither 傷害是 Unpowered|Move（可格擋），但 IncomingDamage 沒算手上的狀態牌 → `hand_dmg_in`（Wither／Burn／Decay／Infection 等無法打出、回合結束造成傷害的牌計入來襲傷害）測試中。
      - KAISER_CRAB：左右兩側夾擊，要追蹤哪側攻擊（已有 facing_rule、crab_balance）。
      - KNOWLEDGE_DEMON：開場選詛咒（已有 kd_curse）＋ Sloth（已採用 sloth_rule），攻略建議快攻。
      - 中文攻略（使用者 12/10：亞洲玩家攻略更刁鑽，之後中英文都查；B 站、18183、TapTap、smzdm、games.gg 繁中）：
        - 蜂群術士（Entomancer）：被打就塞暈眩，少用多段 → 已有 `w_hive`。
        - 殘殺千足蟲（Decimillipede）：沒同時打死的節會復活，要 AOE 同時壓血 → `reattach_balance` 曾試（A10 −0.70）關閉；可再試「AOE 加值」版本。
        - 異蛙寄生蟲（PHROG_PARASITE）：死後放 4 隻 Wriggler（18～22 血、首回合暈眩），InfestedPower 阻止戰鬥結束 → bot 會誤給 +100 戰鬥結束分。`adapt_rule` 改為通用：任何 ShouldStopCombatFromEnding 的能力（Adaptable、Infested、SteamEruption、Stock、Surprise）都不給。第一幕快照只打 PHROG_PARASITE（60 份）：單人 94.6 vs 94.6、多人 96.6 vs 96.6 → 決策相同，關閉。
        - `hand_dmg_in` 只打 AEONGLASS＋TEST_SUBJECT：單人 4.8 vs 4.8、多人 15.9 vs 16.2 → 關閉。
        - Vantom 中文攻略另指出尾刺會直接塞 3 張 Wound，建議 2～3 個循環內解決。
      - 逐回合檢查敗局（`--boss-trace` + `boss_turn_scan.py`，6 中強角色 × 60 局，63 場 Boss 敗局、3186 回合）：
        - Sloth 下抽牌無用：Leia 打 KNOWLEDGE_DEMON，Boss 不攻擊的回合把 3 個名額給 Dancing＋Shrug×2（格擋＋抽牌），留下 0 費 FinalAttack＋與兩張 Strike。`sloth_draw`（剩餘名額 ≤ 手上可打牌數時抽牌價值 0，採用）：只打該王，單人 31.4→33.0、33.0→33.2，多人 61.5→63.2、63.0→63.3，掉血深度四組全改善。
        - 多人逐回合（mpt_boss4，4 隊 × 30＋各成員單人）：每人死亡率多人偏高的是 THE_KIN 0.24（單人 0.14）、KNOWLEDGE_DEMON 0.24（0.13）、KAISER_CRAB 0.25（0.17）；每回合未擋傷害相近。THE_KIN 攻擊目標 Priest／Follower 各半（單人也是）。
        - 引擎：最後一個主要敵人死亡時，剩下的爪牙（MinionPower：KinFollower、TorchHeadAmalgam、Ovicopter、Fabricator…）一起死。bot 擊殺計算要求全部敵人死才算結束 → `leader_end`。只打 THE_KIN：單人 63.2／63.2、多人 68.9／68.9（完全相同）；QUEEN：單人 3.5→3.7、多人 23.7／23.7 → 決策幾乎不變，關閉。
        - FutureOfPotions（共用卡）：隊伍沒有 Meruru 時 5% 受到等於目前生命的傷害（Unpowered，可被格擋），Noah R6008 打 QUEEN 第 1 回合因此暴斃。約 9% 跑局有此牌。`fop_risk`（排在格擋後＋扣 5% 戰敗分）−0.47／−0.16、勝 117→107；`fop_order`（只排在格擋後）−0.66／+0.59 → 都關閉（影響局數太少，量不出）。卡牌設計不動。
          12/10 改用強制帶牌測試（card_policy_ab.ps1：每局起始牌組都放這張牌，12 角色 × 40 局，不含 Meruru）：帶這張牌平均分比不帶低 7～9 分（現行打法）。打法：種子 40000 現行 42.20／order 43.04／risk 45.04（勝 61／63／66）；種子 41000 現行 41.11／risk 42.27／risk2 43.50（勝 60／45／55）→ 分數略升但勝場不一致（Mago、Hiro、Anan 兩次都變差：弱牌組需要這張牌的傷害）→ 打法規則不採用。
          改從選牌下手：`fop_pick`（沒有 Meruru 時選牌價值 −1，等於不拿）單人 6 種子測試中（bin SM）。
        - 來襲 0 卻結束時 ≥10 格擋：355／3186 回合，多為附帶抽牌／能量的格擋牌且同回合有攻擊，屬合理取捨；有能量卻留牌多為 HouseKeeping 或已在自己回合死亡。未發現其他通用錯誤。
      - QUEEN（中英文一致）：先集火爪牙 TorchHeadAmalgam（Queen 每回合給它 +1 力量），再爆發 Queen；Bound 鎖回合開始的手牌。核對：bot 單體目標依「剩血 − 威脅」，爪牙多在第 4～5 回合死，之後才打 Queen → 已符合攻略。
      - 殘殺千足蟲：中文攻略再次強調 AOE 同時壓血（reattach_balance 已試失敗）。
      - 多人選牌權重 MpWeight（現 0.5，原只測 210 局）：7 隊 × 60（種子 9000）0.75 勝 53→58、層 −0.38、王 −6；1.0 勝 53→50、層 −0.28、王 −4；0.25 勝 53→39、層 −0.77、王 −33 → 0.5 為最佳點，多人分數對選牌很重要。
      - MEND 門檻 mp_mend_below（現 0.65）：7 隊 × 60（種子 9500）0.5 勝 62→55、層 −0.13、王 −9；0.8 勝 62→59、層 +0.28、王 +4 → 維持 0.65。
      - 今日採用合計（fortify_late＋potion_last_stand＋sloth_draw）單人回歸：3 種子 × 13 × 30，+0.46／+0.06／+0.23、勝 184→186 → 單人無退步。
      - KAISER_CRAB 多人敗局檢查：兩蟹各 500+ 血，目標分配與格擋合理，主因是血量放大。
      - 網頁組合表重跑（mpp_e1，藥水修正＋sloth_draw）：78 組勝 182→190、層 +0.06、王 +13。
      - 攻略清單核對完畢（12/10）：THE_INSATIABLE（流沙 enc_sand3/4、enc_sand_race）、CEREMONIAL_BEAST（plow_rule＋破犁爆發）、BYGONE_EFFIGY（前 2 回合睡眠＝來襲 0 自然全力輸出；Slow 先打非攻擊牌）、INFESTED_PRISMS（VitalSpark→tainted_rule）都已有對應規則，無新可量化建議。
      - 多人時怪物攻擊用 FromMonster → TargetingAllOpponents，每位玩家都吃全額傷害（KAISER 兩側除外），不存在「沒被瞄準的隊友全力輸出」的空間。
      - 弱勢 7 角色逐回合（val_trace_weak，1806 回合）：留牌多為刻意（NarehateFeeding 自身災厄會致死、Trauma 魔女化、Suicide 自傷）；來襲 0 卻 ≥10 格擋 108 回合，剩下的牌幾乎都無法打出 → 無新錯誤。TEST_SUBJECT 復活回合敵人列表為空時整手攻擊打空，但手牌回合結束本來就棄掉，影響小。
      - 多人營火門檻（rest_heal_below 0.7→0.8、rest_margin 0.4→0.5，原本只用單人調）：7 隊 × 60（種子 10500）：0.8 勝 60→50、層 −0.36、王 −24；margin 0.5 勝 60→54、層 +0.25、王 −3 → 維持單人設定。
      - 多人路線（pp_w_hp_end 8→12、pp_v_card 0.5→1.0，原本只用單人調）：pp_w_hp_end 12 勝 60→47、層 −0.26、王 −18；pp_v_card 1.0 勝 60→57、層 −0.27、王 −7 → 非戰鬥參數多人也在局部最佳。
      - 普通戰死亡率（單人 1970 敗局）：SLUMBERING_BEETLE 0.12（一般 0.05～0.07）。Beetle 睡眠層數每敵方回合 −1、每段穿過格擋的傷害也 −1；被打醒會提早開始 Rollout（18＋每次 2 力量）。`slumber_rule`：每段穿過格擋的攻擊扣「少一個免費回合」的 Rollout 傷害。只打該戰（第二幕快照，13 角 × 60）：種子 1 勝 72.0→72.8／72.6（0.5／1）、掉血 0.537→0.534／0.533；種子 7 勝 72.3→72.4／72.5；多人 97.7 三者相同 → 邏輯修正、雜訊內不退步，整局單人回歸 3 種子 × 390：−0.10／−0.23／+0.03、勝 146→145 → 關閉。使用者 12/10 提醒：毒／灼燒在敵方回合開始造成無法格擋傷害，每跳也扣 1 層睡眠 → 加 `slumber_dot`（新上 DoT 約少一半免費回合）。只打該戰 2 種子：現行／只算段數／加 DoT 勝 72.0／72.6／72.8、72.3／72.5／71.9；Alisa 13→17、23→23 → 雜訊，關閉（Alisa 低勝率不是灼燒提早喚醒造成）。
      - MECHA_KNIGHT（第三幕菁英，死亡率 0.12）：Flamethrower 塞 4 張 Burn，回合結束在手上扣血 → 用此戰重測 `hand_dmg_in`：單人 26.7→26.5、多人 75.2→75.1 → 關閉。
      - 陣亡帶藥水（修正後 3 種子 1024 敗局）：58 局，其中 Meruru 15 局帶格擋／止痛藥水；逐回合查證是 AutomatedPotionMix 在死前最後一刻才生成，非 bot 錯誤。
      - 模擬器偶發「Collection was modified」（玩家死亡移除能力、hook 監聽清單）：約每 800 局 1 次，都在同步迴圈內 → 判斷為模擬器非同步續程並行（遊戲為單執行緒），不影響結果。
      - 多人選牌門檻（新參數 `mp_pick_threshold`，只在多人取代 pick_threshold；7 隊 × 60）：0.9 種子 10500 勝 60→61、層 +0.34、王 +7；種子 11500 勝 39→44、層 +0.38、王 +17；種子 12500 勝 47→47、層 −0.56、王 −14。0.8 種子 11500 勝 39→50、層 −0.10；種子 12500 勝 47→50、層 −0.63、王 −8。1.1 勝 60→51、層 −1.22、王 −42。→ 第三種子反轉，合計雜訊內，維持關閉（1.1 明顯較差，門檻不該再提高）。
      - 多人逐回合（mpt_boss5，6 隊 × 40＋各成員單人）：進 Boss 血量比例多人 0.86～0.89 與單人相同。AEONGLASS 多人血量 1368（單人 535 的 2.56 倍），戰鬥拉長使 Wither 堆滿手牌（每打 6 張＋每次增強塞入並升級）。把每張出牌扣分改為參數 `wither_pen`（0.15）：只打 AEONGLASS 0／0.15／0.4 多人 16.8／16.6／17.1、單人 6.5／6.8／6.6 → 無差別，維持 0.15。
      - 今日採用（fortify_late、potion_last_stand、sloth_draw）多人回歸（policy_before vs policy，7 隊 × 60）：種子 14000 勝 52→51、層 +0.11；15000 勝 58→52、層 +0.11。分解（各只開一項）：fortify_late 勝 −2／−6、王 −2／−3（層 +0.05／+0.06）；potion_last_stand 勝 ±0／±0；sloth_draw 勝 +2／−1 → 勝場下降來自 fortify_late 在普通戰就把 Fortifier 用掉。新增 `fortify_big_only`（只在菁英／Boss 戰出牌後用）：對現行 勝 51→49／52→57、層 −0.24／−0.67、王 −12／−18 → 更差，關閉；fortify_late 的勝場下降判斷為雜訊，維持。
      - 格擋藥水整回合比較（使用者 12/10：喝格擋藥水可以少打防禦，省下的能量做別的事）：`block_potion_plan` 出牌前以「假設藥水格擋已在身上」與「沒有」各規劃一次整回合，價值差 > 留存價值（普通戰 1.0、菁英／Boss 0.6 × w_hp_taken × 藥水格擋）才喝。單人 3 種子 × 390：+0.17／+0.50／+0.47、勝 185→188；（留存 0.5／0.3 版 −0.11）；多人 7 隊 × 60（種子 16000）勝 43→50、層 +0.69、王 +22 → 採用 1.0／0.6。多人另兩種子：14000 勝 51→48、層 +0.03；15000 勝 52→49、層 −0.07（三種子合計勝 146→147）→ 多人中性、單人正向，維持採用。網頁組合表重跑中（mpp_f1）。
    - 整隊陣亡（現行 policy，980 局）：VANTOM 60、TEST_SUBJECT 56、THE_KIN 56、AEONGLASS 51、KAISER_CRAB 47、KNOWLEDGE_DEMON 44、THE_INSATIABLE 38；菁英最多 PHROG_PARASITE 32。
    - 盤點（12/10）：怪物施加但 bot 程式完全沒提到的能力 28 個（Frail、Plating、Tangled、Shrink、Constrict、Hex、PaperCuts、ChainsOfBinding、Ravenous、Infested…），Plow 與 Nemesis 已處理，其餘待逐一評估。
    - 91 組重跑（mpp_c1，同種子 300）：平均通關率 10.5% → 11.8%、層數 +0.57，已更新網頁。
    - 今日合計（MEND＋Sloth，種子 2000，7 隊 × 40 局）：勝 29→37、層數 +0.38、王 +18。
    - 已知紀錄問題：多人時 RoomLog.Detail 為全隊共用（營火只記到最後一位的選項）；不影響模擬，只影響依 Detail 分組的統計。
- 7：第二幕多人試煉進行中。
9. 用多人分數重測先前關掉的開關（12/09 完成，各 210 局）：`ally_target` 2 −0.20 層、勝 25→23；`mp_interleave` 3 −0.66 層；`mp_team_debuff` +0.14 層、勝 25→22 → 全部維持關閉。

## 六之二、P4.6：玩家打法與 bot 的差距（使用者 12/10 提出，自行安排順序）

可能讓勝率差很多的地方，依預估影響排序；每項做成預設關閉的參數，單人 3 種子 × 390＋多人 3 種子 × 420 同號才採用。

1. 跨回合規劃（依敵人招式循環）：bot 只看本回合＋下回合威脅。已有 `FutureAttacks`（沿招式狀態機預測未來 N 回合攻擊）。
   - `weak_cycle`：虛弱的未來價值改為「新層數涵蓋的敵方回合攻擊 × 25%」，取代每層固定 0.3。1.0：+0.11（勝 −7）／−0.70（勝 −4）；0.25：−0.24／−1.18 → 不採用。
   - `vuln_cycle`：易傷改為「新層數涵蓋的後續回合 × 我方每回合平均攻擊（多人含隊友）× 50%，以目標血量為上限」，取代每層固定 0.3。1.0：單人 3 種子 −0.05／+0.17／−1.16、勝 180→174 → 不採用；0.5：−0.55／+0.06（勝 114→112）→ 放棄。
   - 待做：易傷依我方未來輸出計價；敵人不攻擊的空檔回合偏向佈局／爆發、大招前一回合偏向保留格擋型資源（保留牌、能量帶過回合）；Boss 強化回合前先上減益。
2. 組牌方向：玩家朝明確流派組牌並積極移除 Strike／Defend。資料學習加分已失敗；改從玩家紀錄找具體差異再決定。
3. 已知本幕 Boss：依 Boss 決定藥水保留量與菁英風險（選牌適性已失敗，不重做）。
   - `elite_pot_save`：菁英戰血量 ≥ 此比例時，不在第一回合直接喝進攻／輔助藥水，只依各自條件（手上攻擊夠多才喝力量、能擊殺才丟傷害、敵方大招才喝虛弱）或危險時用，把藥水留給 Boss。0.5：單人 6 種子（22000～27000）+1.42／−0.39／−0.17／+0.12／−0.53／+1.69，平均 +0.36、勝 344→351（弱正向）；多人 3 種子（19000～21000）勝 56→53／51→49／52→47、層 +0.28／−0.65／−0.21、王 +4／−20／−9 → 多人負向（多人菁英血量加成，第一回合藥水更重要）。單人再加 6 種子（28000～33000）+1.09／−0.54／−0.62／−1.98／−0.11／−0.98、勝 385→364 → 12 種子平均約 −0.08，不採用（含只限單人）。
   - 附帶檢查：Meruru 死亡時 31% 還有藥水，看 Boss 逐回合紀錄後確認多半是「自動調配」能力在回合結束時才產生的藥水（以及不可喝的 Tredecim），不是 bot 漏喝；她的早期死亡是牌組輸出不足。
4. 牌堆追蹤：依抽牌堆實際內容決定是否先打能力牌、是否抽牌。
5. 多人分工：給隊友格擋／資源集中給較強隊友（怪物攻擊打全體，沒有坦克角色）。
6. **重要更正（12/10 晚）**：RunSim 插入格擋／能量藥水規劃時接在 `if (potion_smart) {...}` 與 `else if (PotionsToUse)` 之間，
   使 else 改掛在新規則的 if 上 → 新規則「關閉」的那一側會額外執行 PotionsToUse（大戰第一回合把藥水全用掉）。
   因此 block_potion_plan（bin SF）與 energy_potion_plan（bin SH）的單人／多人 16000 結果，比的是「新規則 vs 多餘的藥水全用」，不是 vs 原本行為。
   乾淨的比較只有：mpa_bpc（多人，原本 vs block 規劃）勝 146→147 中性；mpa_epc（多人，block vs block＋energy）進行中。
   已修正（bin SJ），並把三組藥水規則抽成 Policy 共用方法（NextPlanPotion、FortifyLatePotion、LastStandPotions），遊戲內自動戰鬥也接上。
   乾淨重測（pot_base0 兩者關 vs 兩者開）：單人 3 種子 +0.45／−0.36／+0.05、勝 159→153；多人種子 19000 勝 56→56、層 +0.21、王 +8；mpa_epc（block vs block＋energy）勝 48→42／49→48、層 +0.03／+0.03 → 兩個規則都不成立，policy.json 移除（回到原本行為），程式保留供之後改良。
   （以下為更正前的舊紀錄，比較基準錯誤，僅供參考）藥水整體規劃：`block_potion_plan` 已採用；`energy_potion_plan`（喝與不喝各規劃整回合，價值差 > 每點能量保留值 × 能量才喝；大戰不再第一回合直接喝）採用保留值 3.0／1.0：單人 3 種子 +0.24／+0.96／+0.39、勝 183→191（1.5／0.5 版 +0.26）；多人種子 16000 勝 42→49、層 +0.89、王 +27，另兩種子確認中；之後攻擊／力量藥水改用同樣的整回合比較。另：RunSim 才有的藥水規則（fortify_late、potion_last_stand、block_potion_plan）尚未接到遊戲內自動戰鬥 AutopilotController，P5 前要補。
7. 玩家紀錄比對：遊戲內新增手動對照紀錄（Autopilot/ShadowLog.cs）——自動戰鬥關閉時，每打一張牌、每用一瓶藥水，在 decisions.log 記下局面與「bot 同局面會打什麼」（you X | bot Y）。請使用者遊玩單人勝率低的角色：Mago（勝 1%、過第一幕 28%）、Meruru（4%、21%）、Ema（2%、50%）、Hiro（5%、62%）、Hanna／Miria（7%、57～61%）。收到紀錄後統計分歧最多的局面類型，再轉成規則。

## 七、P5：遊戲內 AI 隊友（2026-12-08 使用者提出，排在最後）

目標：多人遊玩時，房主在戰鬥前（大廳／開局設定）多一個選項，可以加入一名 AI 隊友。

- 房主指定 AI 扮演的角色（13 個角色之一），AI 以獨立玩家身分加入隊伍，全程由 bot 操作。
- 出牌、選牌、休息、商店：沿用自動戰鬥（Autopilot），以及模擬器驗證過的團隊打法：給隊友的牌、藥水對隊友使用、同時出牌時的順序。
- **需要多人選擇時，AI 最後才選**：地圖投票、共同事件投票、寶箱遺物、其他同步選擇，都等所有真人玩家選完。
- **配合真人、不搶**：
  - 寶箱：選真人沒選的遺物，避免猜拳。
  - 地圖、事件投票：跟隨真人的多數，不和真人對立。
- 待確認的技術問題：
  - 怎麼在不佔用真人連線的情況下，多建立一個由房主端模擬的玩家，例如房主代為送出這名玩家的動作。
  - 存檔／讀檔、斷線重連時 AI 玩家的狀態。
  - 敵人血量依人數加成會把 AI 算進去，需要決定是否維持。
- 實作前先讀遊戲的多人大廳與玩家加入流程（`PlayerChoiceSynchronizer`、`MapSelectionSynchronizer`、`TreasureRoomRelicSynchronizer`、`EventSynchronizer`），確認可行後再規劃細節。

### P5 可行性（2026-12-09 讀反編譯原始碼）

結論：可行，房主端可以完整代理一名「虛擬玩家」，不需要真的連線。

- **網路是房主權威**：客戶端的動作都是送 `RequestEnqueueActionMessage` 給房主，房主 `EnqueueAction(action, ownerId)` 後再用 `ActionEnqueuedMessage { playerId }` 廣播。所以房主只要以 AI 的 id 走同一條路，所有客戶端都會照常執行。
- **訊息可以冒名**：`NetMessageBus.SerializeMessage(senderId, …)` 把發送者 id 寫進封包；房主轉發廣播訊息時本來就用 `overrideSenderId` 保留原始發送者（`NetHostGameService.BroadcastMessage`）。房主代 AI 送訊息 =
  1. 本地：`_messageBus.SendMessageToAllHandlers(message, aiId)`，讓房主自己的同步器以為是 AI 送來的；
  2. 客戶端：`BroadcastMessage(message, exclude: 無, overrideSenderId: aiId)`。
  這樣地圖投票、事件投票、寶箱、休息處、獎勵、`PlayerChoiceMessage` 都能沿用原本的同步器，不必逐一改寫。
- **大廳**：`StartRunLobby.Players` 是 `StartRunLobbyPlayer` 清單，開局時 `LobbyBeginRunMessage.playersInLobby` 會把整份清單送給所有人，各端依清單建立玩家。房主加入一筆 id 為 AI 專用值、已就緒、指定角色的 `StartRunLobbyPlayer`，再廣播 `PlayerJoinedMessage`，客戶端大廳就會顯示這名玩家。

### P5 技術細節（2026-12-10 讀反編譯原始碼）

- **戰鬥動作**：`ActionQueueSynchronizer.RequestEnqueue` 在房主端一律以房主 id 入列，不能直接用。改用反射呼叫私有 `EnqueueAction(action, aiId)`：房主本地入列，並以 `ActionEnqueuedMessage { playerId = aiId }` 通知客戶端，客戶端依 aiId 重建動作。AI 的出牌 = `new PlayCardAction(card, target)`、用藥水 = 藥水使用動作、結束回合 = `new EndPlayerTurnAction(ai, turnNumber)`。
- **地圖投票、換幕**也是動作：`VoteForMapCoordAction(ai, source, vote)`、`VoteToMoveToNextActAction(ai, act)`，同樣走 `EnqueueAction(..., aiId)`。
- **卡牌觸發的選擇**（`CardSelectCmd`）：每個選擇先 `ReserveChoiceId(player)`，本地玩家走 `ShouldSelectLocalCard` → 畫面 → `SyncLocalChoice`；其他人 `WaitForRemoteChoice`。AI 的做法：房主端讓 `ShouldSelectLocalCard(ai)` 為真並用 bot 選擇器（`LocalSelector`／`PushSelector`）作答，再以 aiId 冒名送出 `PlayerChoiceMessage`（`SyncLocalChoice` 原本用房主 id 廣播，需改成冒名廣播）。注意 `LocalSelector` 路徑原本不呼叫 `SyncLocalChoice`，要自己補。
- **訊息型同步器**（需冒名送訊息）：`RewardsSetSynchronizer`（`RewardSelectedMessage`／`RewardSetSkippedMessage`）、`RewardSynchronizer`、`RestSiteSynchronizer`（`OptionIndexChosenMessage`／`RestSiteSkippedMessage`）、`EventSynchronizer`（`OptionIndexChosenMessage`／`VotedForSharedEventOptionMessage`）、`TreasureRoomRelicSynchronizer`、`OneOffSynchronizer`。
- **大廳**：`StartRunLobby` 私有 `TryAddPlayerInFirstAvailableSlot(unlockState, maxAsc, isModded, id)` 加入 AI，`isReady = true`；開局 `LobbyBeginRunMessage.playersInLobby` 會帶給所有客戶端。房主送訊息給 aiId 時沒有對應連線，需攔截 `SendMessage(..., aiId)` 改為丟棄或本地處理。
- **ChecksumTracker**：各端回報 checksum，需確認房主是否等待 AI 的回報（若會等，AI 端要由房主代算代送或略過）。

### P5 目前進度（2026-12-10，已建置、未實機測試）

程式在 `Manosaba/AiTeammate/`，只有房主在大廳按「加入 AI 隊友」後才會啟動，其餘情況不影響遊戲。

| 檔案 | 內容 |
|---|---|
| `AiPeer.cs` | 以 AI id 入列動作（反射 `EnqueueAction`）、冒名送訊息（本地 handler＋廣播給客戶端）、丟棄送給 AI 的封包 |
| `AiLobby.cs` | 多人角色選擇畫面左上：角色選單＋加入／移除 AI 隊友；五語 `settings_ui.json`（`AI_TEAMMATE.add/remove`） |
| `AiTeammateDriver.cs` | 戰鬥：所有真人結束回合後才行動，藥水（含給隊友）→ `Policy.ChooseCard` 出牌 → 結束回合；地圖：真人都投完後跟多數 |
| `AiChoices.cs` | AI 的卡牌觸發選擇：攔 `WaitForRemoteChoice`，用擷取到的選項由 bot 作答並冒名同步 |
| `AiRooms.cs` | 休息處（<60% 血回血，否則鍛造，之後略過）、換幕投票（跟房主同時） |
| `AiEvents.cs` | 寶箱（等真人選完，挑沒人選的）、共同事件（跟真人多數）、自己的事件副本（bot 事件決策） |
| `AiRewards.cs` | 戰鬥獎勵：依序領取（藥水欄滿則略過），剩下的略過 |

後續補上：`AiShop.cs`（依 bot 商店計畫購買，不移除卡；購買時把 `RewardSynchronizer.SyncLocal*` 改以 AI 身分送出）、AI 名稱（`PlatformUtil.GetPlayerNameRaw` 依 id 範圍顯示「AI 隊友 N」，五語）、進戰鬥同步（`CombatStateSynchronizer.StartSync` 後代 AI 送 `SyncPlayerDataMessage`，否則第一場戰鬥會卡住）。

尚未處理／需實測確認：真人斷線重連時 AI 的狀態、讀檔（已做：讀檔大廳依存檔中 AI 範圍的 id 把 AI 加回並標為就緒，待實測）、客戶端顯示 AI 名稱（沒有 Steam 名稱）。

實測建議順序：房主一人＋1 名 AI 開多人局 → 第一場戰鬥（AI 是否出牌、結束回合）→ 獎勵 → 地圖投票 → 休息處 → 事件 → 寶箱 → 換幕。遊戲 log 搜尋 `[Manosaba AI]`。

### P5 實作步驟

1. **AiPeer（房主端）**：保存 AI 的 id 與角色；提供 `Send(message)` 走上面的「本地分派 + 冒名廣播」。用 Harmony／反射取得 `NetHostGameService` 的 `_messageBus` 與 `BroadcastMessage`。
2. **大廳 UI**：房主在多人大廳多一個「加入 AI 隊友」按鈕與角色選單。加入後顯示在玩家清單，可移除；只有房主看得到操作。設定與文案進五語 `settings_ui.json`（或大廳 UI 文案檔）。
3. **戰鬥**：AI 在房主端用 Autopilot 的出牌邏輯（`Policy.ChooseCard`，已含給隊友的牌、藥水給隊友、多人分數），把出牌、用藥水、結束回合包成 `RequestEnqueueActionMessage` 經 AiPeer 送出。等真人都動作後才出牌（模擬器 `mp_interleave` 1 的順序）。
4. **非戰鬥選擇**：獎勵、休息、商店、事件用 Autopilot 既有決策，經 AiPeer 送出對應訊息。
5. **共同選擇最後才選、不搶**：
   - 地圖投票：等真人都投完，投真人的多數；平手投較弱玩家的選擇（模擬器 `mp_vote`）。
   - 共同事件：跟真人多數。
   - 寶箱：等真人選完，選沒人選的遺物；都被選了才選價值最高的。
6. **存檔／斷線**：AI 是存檔裡的一般玩家，讀檔時房主重新掛上 AiPeer（依存檔中的 AI id 判斷）。客戶端斷線不影響 AI。房主離開則整局結束（與原本相同）。
7. **敵人血量加成**：預設把 AI 算進人數（等同多一位真人），之後可加設定。
8. **驗證**：每一步需要實際開遊戲測，房主一人 + AI 即可測大部分流程；真人 + AI 由開發者測。
