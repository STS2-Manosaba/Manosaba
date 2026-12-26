# 卡牌強度網頁

| 檔案 | 說明 |
|---|---|
| `build_v2.py`、`report_template_v2.html` | 新版網頁（單人）：角色勝率 → 各角色哪些卡強、哪些卡弱 |
| `output/Manosaba_card_strength_v2.html` | 新版成品，單檔，直接用瀏覽器打開 |
| `build_report.py`、`report_template.html` | 舊版網頁（資訊較多，含多人與原版角色） |

網頁只是把 `output/` 裡已經算好的數字排版，不會跑模擬。數字怎麼來、改了卡之後怎麼更新，看 `tools/card_balance/SKILL.md`；整張價值表重量看 `tools/card_values/README.md`。

本機重建：`python tools/card_score/build_v2.py`（只需要 Python 3，不用安裝套件）。

## 自動部署（GitHub Actions + Cloudflare Pages）

`.github/workflows/card-web.yml`：

- 推送到 `pre` 或開 PR：只建置，確認網頁產得出來。
- 推送到 `master`：建置後，把成品放到 `web` 分支（永遠只有一個 commit，只有網頁檔案），Cloudflare Pages 看到更新就自動部署。
- 資料不完整（缺角色或缺卡）時建置會失敗，線上維持上一版。
- 也可以在 GitHub 的 Actions 頁面手動執行。

repo 本身有 1.5 GB 圖片與影片，所以 Cloudflare 接的是小小的 `web` 分支，不是 `master`。不需要任何金鑰或 secret。

### Cloudflare Pages 第一次設定

先讓 workflow 在 `master` 跑過一次，`web` 分支才會出現。然後在 Cloudflare 的 Workers & Pages 建立 Pages 專案、連接這個 repo：

| 欄位 | 值 |
|---|---|
| Production branch | `web` |
| Framework preset | None |
| Build command | 留空 |
| Build output directory | `/` |

建立後到 Settings → Builds，把 **Preview deployments（非正式分支的部署）關掉**，否則每次推送 `master`、`pre` 都會讓 Cloudflare 下載整個 repo。
