# 角色 Spine 動畫流程（以 Sherry 為例）

把角色立繪拆層、綁骨、做動畫，輸出成遊戲執行時載入的 Spine 4.2 資源：
`Manosaba/Manosaba/animations/<id>/<id>{,_majoka}.{atlas,png,spine-json}`。
`ManosabaCharacterVisuals.TryInstallSpineBody()` 偵測到檔案存在時，就用 SpineSprite 取代靜態立繪。動畫狀態則由角色的 `SetupCustomAnimationStates` 指定，目前使用 idle / attack / hurt / cast / die。

## 工具
- **See-through**：AI 拆圖層，輸出 PSD。勾選左右分層。它常會漏掉帽子、鞋子，用 `extract_missing.py` 從原圖補回。
- **Rigby2D 0.6.2**（`RIGBY2D_DIR`，預設 `F:/tools/rigby2d`）：AutoRig 綁骨、製作動畫，並提供 MCP。
  - 在 `.mcp.json` 註冊 `node <rigby2d>/src/mcp/server.js --root <workspace>`。路徑一律使用正斜線，否則 JSON 無效。
  - `rig.mjs` 以命令列呼叫同一個 MCP 工具。
- Python 套件：pillow、psd-tools、numpy、scipy。

## 流程
1. 用 See-through 拆圖，得到 `sherry/seethrough_output.psd`。魔女化版本為 `_2M.psd`。
2. 用 Rigby2D AutoRig 綁骨，得到 `sherry/sherry.rigby`。腿與鞋的 role 設為 none，固定在 root，否則腳會跟腿分開。
3. 在 `.rigby` 裡製作 idle、attack、hurt、cast 動畫。
4. 用 AI 生成出拳姿勢圖，經 See-through 拆圖後存成 `seethrough_punch*.psd`。倒地圖由 `flatten_pose.py` 去背後存成 `down.png`。
5. 執行 `bash build_sherry.sh`：
   - 補帽子與鞋子
   - 加入出拳換圖（`add_pose_swap.py`）
   - 加入倒地換圖（`add_down.py`）
   - 加入死亡變暗（`add_die_tint.py`）
   - 打包 atlas（`pack_atlas.py`）
   - 驗證輸出
   - 中間產物放在 `sherry/out/`，已加入 gitignore。
6. 在 `Manosaba/` 執行 `dotnet publish` 輸出 pck；`export_presets.cfg` 已包含 `*.atlas,*.spine-json`。

`preview_psd.py` 可把 PSD 各層排成一張預覽圖。

## AI 生圖提示要點
- 出拳：同一角色、同一服裝與帽子、同一視角，右拳向畫面右側直拳伸出，身體前傾，純白背景，全身入鏡。
- 魔女化出拳：同上，改用魔女化服裝。
- 倒地：同一角色側躺在地面，全身入鏡，純白背景。
- 提示詞不要寫「no hat」之類會讓模型移除配件的字樣。

## 已知陷阱
- 骨架檔必須使用 `.spine-json` 副檔名。spine-godot 會把 `.json` 當成二進位 `.skel` 讀取。
- bezier curve 每個通道需要 4 個數字。translate 和 scale 有兩個通道，所以需要 8 個數字。數字不足時，遊戲的原生 parser 會直接崩潰。
- 使用 Spine 身體時，死亡會呼叫 `RemoveFormVfx()`，需要 `%FormVfx` 節點，否則戰鬥會卡住。`EnsureFormVfxHolder` 已處理這點。
- 座標：PSD 畫布為 768×768，世界座標 x = px − 384、y = 768 − py。一般版地面 y=13，魔女化版 y=6。
- 在 Godot 內建置時會忽略 ModsPath，直接把 dll 複製到遊戲的 mods 資料夾。
