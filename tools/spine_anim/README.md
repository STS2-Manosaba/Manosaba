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

攻擊姿勢要依角色設計，不要每個角色都套「出拳」。寫提示詞前，agent 先看這些資料：
- 立繪：`images/characters/<id>/` 的一般版與魔女化版，確認視角、服裝、配件和手上拿的東西。
- 角色設定：卡牌名稱與效果（`localization/zht/cards.json`）和角色專屬機制，挑出最能代表角色的攻擊動作。

每次交給開發者的提示詞都要包含：
1. **參考圖**：附上對應的立繪原圖，以圖生圖或角色參考模式生成。
2. **固定不變的部分**：同一角色、同一服裝、髮型、帽子與配件，同一視角與面向，全身入鏡，純白背景，畫面比例與原立繪相近。
3. **角色化動作**：依角色武器、能力或個性描述攻擊姿勢，動作方向朝畫面右側（敵人方向），輪廓要和站姿明顯不同。
4. **魔女化版**：同一動作，改用魔女化服裝與特徵。
5. **倒地圖**：同一角色側躺或倒在地上，全身入鏡，純白背景；兩版共用一般版即可。

注意事項：
- 提示詞不要寫「no hat」之類會讓模型移除配件的字樣。
- 拿著道具的手要寫明道具名稱與握法，避免模型把道具畫掉或換成別的東西。
- 角色提示詞範例集中放在下方「各角色提示詞」，新角色做完後補上。

### 各角色提示詞

**Sherry（tachibana_sherry）**：直拳。
- 攻擊：same character, same outfit and hat, same camera angle, right fist punching straight toward the right side of the frame, body leaning forward, full body, plain white background

**Hanna（tono_hanna）**：側身、雙手在胸前持白色摺扇；以扇子指揮人偶、優雅揮扇攻擊，不出拳。
- 攻擊：same character as the reference, same green gothic lolita dress with white roses, same bonnet with roses, same long twin tails, same side view facing right, she sweeps her white folding fan open and forward toward the right side of the frame with her right arm fully extended, elegant commanding pose, body leaning slightly forward, other hand near her chest, full body, plain white background
- 魔女化攻擊：same pose as above, witch-form outfit from the reference (dark green dress with thorny vines and black and yellow roses, dark rose headdress), full body, plain white background
- 倒地：same character, same outfit, collapsed lying on her side on the ground, fan dropped beside her, twin tails spread on the floor, full body, plain white background

## 已知陷阱
- 骨架檔必須使用 `.spine-json` 副檔名。spine-godot 會把 `.json` 當成二進位 `.skel` 讀取。
- bezier curve 每個通道需要 4 個數字。translate 和 scale 有兩個通道，所以需要 8 個數字。數字不足時，遊戲的原生 parser 會直接崩潰。
- 使用 Spine 身體時，死亡會呼叫 `RemoveFormVfx()`，需要 `%FormVfx` 節點，否則戰鬥會卡住。`EnsureFormVfxHolder` 已處理這點。
- 座標：PSD 畫布為 768×768，世界座標 x = px − 384、y = 768 − py。一般版地面 y=13，魔女化版 y=6。
- 在 Godot 內建置時會忽略 ModsPath，直接把 dll 複製到遊戲的 mods 資料夾。
