# SO-STYLE Panel Controls for Rhino

在 Rhino 的原生停駐面板操作國際牌 SO-STYLE 開關插座。可生成面板，並用下拉選單更改類型、顏色、直橫方向和高度，也能匯出帶有元件資訊的 IFC4 檔。內附霧黑、霧灰、霧白各 15 款的範例模型。介面跟隨 Rhino 語系，支援繁體中文、英文、日文和韓文。

> **概念測試專案**
> 本專案目前用於驗證操作方式，功能和資料格式仍可能變動。現階段暫時把 SO-STYLE 資料庫（45 款規格與圖塊模型）包在 `.yak` 裡，安裝後就能直接使用。未來會改以資料庫方式管理圖塊元件，並支援自訂。

## 安裝與使用

1. 從 [GitHub Releases](https://github.com/ZionW/so-style-rhino/releases) 下載 `.yak` 檔案。
2. 在終端機切換到下載資料夾，再執行下列指令並重新啟動 Rhino。
3. 輸入 `SOStyleOpenSample` 開啟附帶的範例，另存副本後編輯。也可以開啟已含 SO-STYLE 圖塊的 Rhino 模型。
4. 點 SO-STYLE 工具列按鈕，或輸入 `SOStyleControl`，開啟 Rhino 的 **SO-STYLE** 面板頁籤。可把它停駐在「圖層」等原生面板旁。在 Rhino 選取圖塊後，面板會顯示它的名稱，並可用下拉選單更改類型、顏色、方向、高度、高度基準和水電圖示。SO-STYLE 頁籤內的控制項有焦點時，左右方向鍵切換類型，上下方向鍵升降。

選取物件時，作圖區中的物件旁也會出現浮動視窗，放類型、顏色、方向、高度和水電圖示等常用選項，取消選取後消失。用 SO-STYLE 頁籤的「在物件旁顯示浮動視窗」開關，Rhino 會記住設定。執行指令時浮動視窗會暫時隱藏。

若未看到工具列，輸入 `ShowToolbar` 並選擇 SO-STYLE，也可以繼續使用 `SOStyleControl` 指令。

```sh
"/Applications/Rhino 9.app/Contents/Resources/bin/yak" install ./so-style-rhino-1.1.1-rh9_2-mac.yak
```

### 高度基準

「高度基準」可選「面板中心」或「面板底端」，高度是該位置的世界 Z 值。切換基準只改變讀數，不會移動面板。這個設定適用於所有面板，只放在 SO-STYLE 頁籤和生成面板的對話框，Rhino 會記住。選「面板底端」時，更改類型或直橫方向會維持底端高度。

### 2D 水電圖示

「水電圖示」可選「無」、110V、220V 或專用迴路，每個面板各自設定。圖示畫在平面圖（世界 Z=0）上、面板的正前方，圓形直徑 150 mm，並放在各自的圖層：

- `2D水電圖示::110V`
- `2D水電圖示::220V`
- `2D水電圖示::專用迴路`

移動、旋轉或刪除面板時，圖示會跟著更新。圖示可以單獨移動，之後仍保持新的相對位置。面板和圖示一起複製時，複本也會互相連動。圖示符號是示意用，並非依特定製圖標準繪製。要換成自己的符號，可在模型中用 `BlockEdit` 修改 `SO-STYLE_2D_110V` 等圖塊。圖示不會匯出到 IFC。

### 生成面板

在 SO-STYLE 頁籤點「＋ 新生成面板」，或輸入 `SOStyleInsertPanel`。選擇類型、顏色、直橫方向、高度、高度基準和水電圖示，按「放置」後在視窗指定安裝中心；高度基準為「面板底端」時，指定的是底端中點。高度選「依點選位置」時使用點選的高度。空白模型也可以生成，工具只會載入選到的圖塊。暫停新增自訂款式，舊檔中已存在的自訂款式仍可使用。

## 自訂物件資料庫

輸入 `SOStyleOpenLibrary` 開啟本機資料庫資料夾（macOS：`~/Library/Application Support/SO-STYLE/Library`）。更新或移除外掛不會動到這裡。每個物件系列各用一個子資料夾。

### 從模型加入

1. 用 `Block` 把物件做成圖塊。基準點設在安裝中心，正面朝 -Y，上方為 +Z。
2. 選取一個或多個圖塊，在 SO-STYLE 頁籤點「加入資料庫…」，或輸入 `SOStyleAddToLibrary`。
3. 填系列名稱、選項名稱（例如類型、顏色）和每個圖塊的選項值，按「加入」。建立新系列時可以一併填製造商、IFC 類別和 IFC 細類。也可以加進已有的自訂系列。

尺寸會自動量測。非等比縮放、歪斜、鏡射的圖塊和連結式圖塊無法加入。

### 資料格式

```text
Library/
  light.demo/
    item.json     規格與選項
    model.3dm     圖塊
```

```json
{
  "schema": 1,
  "id": "light.demo",
  "name": "示範燈具",
  "category": "燈具",
  "model": "model.3dm",
  "options": ["色溫", "瓦數"],
  "placement": { "rotate": false, "step_mm": 100 },
  "ifc": {
    "class": "IfcLightFixture",
    "predefined_type": "POINTSOURCE",
    "properties": { "Pset_ManufacturerTypeInformation": { "Manufacturer": "示範公司" } }
  },
  "variants": [
    { "id": "3000k-7w", "values": ["3000K", "7W"], "block": "示範燈具_3000K_7W", "size_mm": [90, 90, 60], "model_no": "ABC-1" }
  ]
}
```

- `id` 和款式的 `id` 是模型用來辨識物件的依據，開始使用後不要更改。圖塊在模型中改名不影響辨識。
- `values` 依 `options` 的順序填寫。每個選項在控制面板上各有一個下拉選單，左右方向鍵切換第一個選項。
- `block` 是 `model` 檔案裡的圖塊名稱，必須獨一無二。圖塊基準點是安裝中心，正面朝 -Y，上方為 +Z。
- `size_mm` 是實際尺寸 `[寬, 深, 高]`，工具以最長邊校正比例。
- 款式可以另外指定 `model`，使用自己的 3dm 檔；從模型加入的款式都是如此。
- `rotate` 為 `false` 時不提供直橫切換；`step_mm` 是高度選單的間距。
- `ifc` 選填，見下方「IFC 元件資訊」。

格式有誤的物件會略過，原因顯示在 Rhino 指令列。目前物件一律以牆面方式放置，天花與地面尚未支援。

## IFC 元件資訊

點「匯出 IFC…」或輸入 `SOStyleExportIfc`，會把選取的資料庫物件寫成 IFC4 檔；沒有選取時匯出所有可見的資料庫物件。牆、樓板等其他模型內容不會匯出。

- 內建開關是 `IfcSwitchingDevice`，插座是 `IfcOutlet`。含電源的複合插座歸為 `POWEROUTLET`，只有資訊、電話、電視的歸為 `COMMUNICATIONSOUTLET`。
- 每個款式是一個 IFC 類型，帶有製造商、型號、尺寸和選項值。
- `ifc` 可以寫在系列或個別款式，款式的設定優先。`properties` 的值可用文字、數字或 `true`／`false`。
- 沒有填 `ifc` 的物件匯出為 `IfcBuildingElementProxy`。
- 所有物件放在同一個樓層，樓層高度為模型原點。

可用類別：`IfcSwitchingDevice`、`IfcOutlet`、`IfcLightFixture`、`IfcFurniture`、`IfcSanitaryTerminal`、`IfcElectricAppliance`、`IfcAirTerminal`、`IfcAudioVisualAppliance`、`IfcCommunicationsAppliance`、`IfcSensor`、`IfcAlarm`、`IfcFireSuppressionTerminal`、`IfcJunctionBox`、`IfcBuildingElementProxy`。

## 建置

使用 Rhino 9 與 .NET 10 SDK，執行 `python3 build-package.py`。套件輸出至 `dist/`。可用 `--rhino-system` 或 `--yak` 指定非預設安裝位置。

目前提供 Rhino 9 SR2 或更新版本的 macOS 套件。Windows 測試與 VisualARQ 整合留待後續。
