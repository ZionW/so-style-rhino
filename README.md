# SO-STYLE Panel Controls for Rhino

國際牌 SO-STYLE 開關插座面板控制工具。可在同一個面板上換色、換款、切換直式／橫式，以及沿世界 Z 軸每次升降 30 公分。內附霧黑、霧灰、霧白各 15 款的 Rhino 範例模型。

## 安裝與使用

1. 從 [GitHub Releases](https://github.com/ZionW/so-style-rhino/releases) 下載 `.yak` 檔案。
2. 在終端機切換到下載資料夾，再執行下列指令並重新啟動 Rhino。
3. 輸入 `SOStyleOpenSample` 開啟附帶的範例，另存副本後編輯。也可以開啟已含 SO-STYLE 圖塊的 Rhino 模型。
4. 點 SO-STYLE 工具列按鈕，或輸入 `SOStyleControl`。在 Rhino 選取面板後，點色名換色。控制視窗有焦點時，左右方向鍵切換款式，上下方向鍵升降。

若未看到工具列，輸入 `ShowToolbar` 並選擇 SO-STYLE，也可以繼續使用 `SOStyleControl` 指令。

```sh
"/Applications/Rhino 9.app/Contents/Resources/bin/yak" install ./so-style-rhino-1.0.0-rh9_2-mac.yak
```

### 新增款式

建立 Rhino 圖塊，以面板安裝中心為插入點，圖塊本地 +Z 為上方、-Y 為正面。選取圖塊實例、點「＋ 新增款式」，輸入名稱並指定顏色。同款其他顏色以相同名稱分別登錄。儲存 `.3dm` 可保留清單。

## 建置

使用 Rhino 9 與 .NET 10 SDK，執行 `python3 build-package.py`。套件輸出至 `dist/`。可用 `--rhino-system` 或 `--yak` 指定非預設安裝位置。

首版提供 Rhino 9 SR2 或更新版本的 macOS 套件。Windows 與 VisualARQ 元件尚未驗證。
