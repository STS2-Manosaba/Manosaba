---
name: character-spine-anim
description: 把 Manosaba 角色的靜態立繪做成 Spine 骨架動畫（idle／attack／hurt／cast／die，含魔女化版本），使用 See-through 拆圖層、Rigby2D 綁骨與 MCP、AI 姿勢換圖，輸出到 Manosaba/Manosaba/animations/<id>/ 由遊戲執行時載入。用於「幫某角色做攻擊動畫」「做死亡／倒地動畫」「做魔女化動畫」「調整角色動畫」等需求。
---

# 角色 Spine 動畫（character-spine-anim）

第一個完成的範例是 Sherry，以下都以它為參考：
- 腳本：`tools/spine_anim/`
- 素材：`tools/spine_anim/sherry/`
- 一鍵重建：`tools/spine_anim/build_sherry.sh`
- 流程與陷阱細節：`tools/spine_anim/README.md`

開始前先讀 README。

## 分工：哪些要開發者做

有幾步 agent 無法自動完成，必須請開發者處理，並給出清楚的檔名和放置位置：
1. **See-through 拆圖層**：在本機 GUI 執行，勾選左右分層，輸出 PSD 到 `tools/spine_anim/<char>/`。一般版命名為 `seethrough_output.psd`，魔女化版為 `seethrough_output_2M.psd`。
2. **AI 生成姿勢圖**：攻擊姿勢、倒地姿勢。攻擊動作要依角色設計（武器、手持道具、能力、個性），不要一律出拳。agent 先看該角色的一般版與魔女化立繪、卡牌與機制，再依 README「AI 生圖提示要點」寫出角色專屬提示詞，並附上要當參考圖的立繪路徑；新角色的提示詞補進 README「各角色提示詞」。開發者生成後再用 See-through 拆成 `seethrough_punch*.psd`（檔名沿用，不論實際動作）。倒地圖只需單張，由 agent 用 `flatten_pose.py` 去背。
3. **進遊戲確認**：動畫手感、帽子與配件、魔女化切換、多人死亡時的畫面。每完成一輪就請開發者實測，並讀 `E:\slay_the_spire\log.txt`，確認有 `Spine body installed for <id>` 這行。

## 拆圖教學（交給開發者照做）

See-through 需要 NVIDIA CUDA，或在 Linux 上使用 ROCm。先確認開發者的環境，再選擇執行方式：

- **有 NVIDIA 顯卡（CUDA）**：可以在本機執行，沒有線上額度限制，適合大量拆圖或反覆重試。
  - 照 https://github.com/shitagaki-lab/see-through 的 README 安裝並啟動介面。Python 版本、PyTorch CUDA 版本和顯示記憶體需求，以 README 與 requirements 為準。
  - 已有 ComfyUI 的話，也可以安裝 jtydhr88/ComfyUI-See-through 節點，它支援匯出 PSD。
  - 模型權重會在第一次執行時下載，需預留數 GB 硬碟空間。
- **沒有 CUDA**（例如 AMD 顯卡的 Windows 電腦）：改用線上版。
  - 官方 demo（推薦）：https://huggingface.co/spaces/24yearsold/see-through-demo
  - 備用：ModelScope https://modelscope.cn/studios/ljsabc/See-Through

不論本機或線上，操作與輸出都相同，都照下面的步驟進行。

操作步驟：
1. **準備輸入圖**：使用角色戰鬥立繪原圖，位置在 `Manosaba/Manosaba/images/characters/<id>/`。全身入鏡、背景透明或純色。檔名先改成英文，例如 `sherry.png`，中文檔名可能讀不到。
2. **上傳並勾選分左右**：勾選「Split arms, eyes and ears into left/right layers」。沒勾的話左右手會在同一層，無法分開綁骨。
3. **執行並下載 PSD**：
   - 線上版的免費 GPU 有額度限制，額度用完可隔天再試，或登入 Hugging Face 帳號；本機版沒有這個限制。
   - 下載的 PSD 依「範例檔名」一節命名，放到 `tools/spine_anim/<char>/`。
4. **姿勢圖照同樣方式處理**：AI 生成的出拳圖、魔女化出拳圖也照上述步驟拆圖，同樣勾選分左右。倒地圖可以不拆，直接給 PNG。
5. **通知 agent 檢查**：agent 會用 `preview_psd.py` 檢查拆圖結果。常見問題如下，都由 agent 處理，不需要重拆：
   - 漏掉帽子或鞋子。
   - 拳頭被拆到 `objects` 層。
   - 背景沒有去掉。

範例檔名（Sherry）：
| 用途 | 一般版 | 魔女化版 |
|---|---|---|
| 立繪拆圖 | `seethrough_output.psd` | `seethrough_output_2M.psd` |
| 出拳姿勢拆圖 | `seethrough_punch.psd` | `seethrough_punch_2M.psd` |
| 倒地圖 | `down.png`（兩版共用） | — |

## 環境

- 需要 Rigby2D 0.6.2，位置由 `RIGBY2D_DIR` 指定，預設 `F:/tools/rigby2d`。
- 在 repo 根目錄的 `.mcp.json` 註冊 rigby2d MCP。這個檔案屬於個人設定，不要 commit。路徑一律用正斜線：
  ```json
  {"mcpServers":{"rigby2d":{"command":"node","args":["F:/tools/rigby2d/src/mcp/server.js","--root","<repo>/tools/spine_anim"]}}}
  ```
- 沒有 MCP 時，用 `node tools/spine_anim/rig.mjs <tool> '<json>'` 呼叫同樣的工具。設定 `RIGBY_WORK` 可指定工作目錄。
- Python 需要安裝 pillow、psd-tools、numpy、scipy。

## 步驟（新角色）

1. **建立分支或 worktree**。動畫工作不要和其他 session 的建置互相干擾。
2. **拆圖與補件**：
   - 用 `preview_psd.py` 檢查 PSD。
   - 漏掉的帽子、鞋子等配件，用 `extract_missing.py` 從原圖差分補回，存成 `<char>/*.png`。
3. **綁骨**：
   - 用 Rigby2D 的 `autorig` 處理 PSD，產生 `<char>/<char>.rigby`。
   - 腿和鞋的 role 設為 none，固定在 root。
   - 用 `describe_rig` 和 `sample_pose` 檢查結果。
4. **做動畫**：在 `.rigby` 中加入 idle（循環）、attack、hurt、cast、die。
   - 可以先用 `describe_animation` 參考 Sherry 的時間軸。
   - 修改後用 `sample_pose` 確認姿勢，再用 `validate_project` 檢查。
5. **姿勢換圖**：讓攻擊清楚看得出來，避免只是骨架前傾。
   - 用 `add_pose_swap.py` 把出拳 PSD 掛成 attack 動畫中段的整身換圖。
   - 用 `add_down.py` 把倒地圖掛到 die 動畫。
   - 用 `add_die_tint.py` 讓死亡時變暗。
6. **建置腳本**：複製 `build_sherry.sh`，改成 `build_<char>.sh`。
   - 替換素材路徑、配件座標、地面高度，以及魔女化版的 `POSE_GROUND`、`POSE_SCALE`。
   - 輸出目錄為 `Manosaba/Manosaba/animations/<character_id>/`，檔名為 `<id>` 和 `<id>_majoka`，副檔名分別是 `.atlas`、`.png`、`.spine-json`。
7. **C# 接線**：
   - `ManosabaCharacterVisuals` 會依場景檔名自動載入動畫，不需修改。
   - 在角色類別加入 `SetupCustomAnimationStates` override，內容照抄 `TachibanaSherry.cs`。
   - 角色比例不同時，在該角色的 Visuals 子類別 override `SpineBodyScale` 和 `SpineBodyOffset`。
   - 若攻擊卡沒有打擊特效，可參考 `Patch_AttackCommand_Execute_SherryDefaultHitFx.cs`，在 patch 中加入角色判斷。
8. **建置與測試**：
   - 執行 `dotnet build Manosaba.sln`。
   - 用 `dotnet publish -p:ModsPath=...` 輸出 pck 給開發者測試。
   - 注意：在 Godot 內建置時會直接把 dll 覆蓋到遊戲 mods 資料夾，覆蓋前先備份。

## 必守規則（踩過的坑）

- 骨架檔必須使用 `.spine-json` 副檔名。用 `.json` 時，spine-godot 會把它當成二進位檔讀取，導致載入失敗。
- bezier curve 每個通道需要 4 個數字。translate 和 scale 有兩個通道，所以要 8 個數字。數字不足會讓遊戲直接崩潰。
- 換圖時間點與地面高度，以 PSD 768 畫布座標換算：x = px − 384、y = 768 − py。
- 死亡時遊戲會呼叫 `%FormVfx`，目前已由 `EnsureFormVfxHolder` 補上，不要移除。
- 提示詞不要寫「no hat」之類會讓模型拿掉配件的字樣。
- commit 時只 add 自己的檔案。PSD 素材保留在 repo；`<char>/out/` 已被 gitignore。

## 交付回報

- 列出新增的動畫狀態與資源路徑，以及 pck 增加的大小（atlas png 約 1.3 MB／版本）。
- 說明已實測與未實測的項目，例如魔女化或多人模式。
- 列出需要開發者後續處理的事項。
