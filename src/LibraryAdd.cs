using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.Commands;
using Rhino.DocObjects;
using Rhino.FileIO;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.UI;

namespace SOStyleRhino;

public sealed class SoStyleAddToLibraryCommand : Rhino.Commands.Command
{
    private const int NewItemOptions = 3;

    public override string EnglishName => "SOStyleAddToLibrary";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        var picked = RhinoGet.GetMultipleObjects(Ui.Text("選取要加入資料庫的圖塊", "Select blocks to add to the library",
            "ライブラリに追加するブロックを選択", "라이브러리에 추가할 블록 선택"), false, ObjectType.InstanceReference, out var refs);
        if (picked != Result.Success)
            return picked;
        try
        {
            var catalog = new PanelCatalog(doc);
            catalog.Reload();
            var blocks = refs.Select(r => r.Object()).OfType<InstanceObject>()
                .DistinctBy(o => o.InstanceDefinition.Id).ToList();
            foreach (var block in blocks)
                LibraryWriter.Check(catalog, block);
            return ShowDialog(doc, catalog, blocks) ? Result.Success : Result.Cancel;
        }
        catch (Exception error)
        {
            RhinoApp.WriteLine(error.Message);
            return Result.Failure;
        }
    }

    private static bool ShowDialog(RhinoDoc doc, PanelCatalog catalog, List<InstanceObject> blocks)
    {
        var items = catalog.Items.Where(i => i.IsUserItem).ToList();
        var series = new DropDown
        {
            DataStore = items.Select(i => i.Name).Prepend(Ui.Text("＋ 新系列", "+ New series", "＋ 新しいシリーズ", "＋ 새 시리즈")).ToArray(),
            SelectedIndex = 0
        };
        var name = new TextBox { Text = blocks[0].InstanceDefinition.Name };
        var category = new TextBox();
        var rotate = new CheckBox { Text = Ui.Text("可切換直式／橫式", "Can switch portrait / landscape", "縦向き／横向きを切り替え可能", "세로／가로 전환 가능") };
        var step = new NumericStepper { Value = 30, MinValue = 0.1, DecimalPlaces = 1, MaximumDecimalPlaces = 3 };
        var error = new Label { TextColor = Colors.Red, Wrap = WrapMode.Word, Width = 480 };
        var classes = LibraryIfc.Classes.Keys.ToArray();
        var ifcClass = new DropDown { DataStore = classes.Select(c =>
            Ui.Text($"{LibraryIfc.Classes[c].Label}（{c}）", c, c, c)).ToArray() };
        var ifcType = new DropDown();
        ifcClass.SelectedIndexChanged += (_, _) =>
        {
            ifcType.DataStore = LibraryIfc.Classes[classes[ifcClass.SelectedIndex]].Types;
            ifcType.SelectedIndex = 0;
        };
        ifcClass.SelectedIndex = 0;
        var manufacturer = new TextBox();
        var details = new TableLayout { Spacing = new Size(6, 4) };
        details.Rows.Add(new TableRow(new Label { Text = Ui.Text("系列名稱", "Series name", "シリーズ名", "시리즈 이름") }, new TableCell(name, true)));
        details.Rows.Add(new TableRow(new Label { Text = Ui.Text("分類", "Category", "カテゴリ", "분류") }, new TableCell(category, true)));
        details.Rows.Add(new TableRow(new Label { Text = Ui.Text("每次升降（cm）", "Height step (cm)", "昇降量（cm）", "높이 간격(cm)") }, new TableCell(step, true)));
        details.Rows.Add(new TableRow(new Label { Text = Ui.Text("製造商", "Manufacturer", "メーカー", "제조사") }, new TableCell(manufacturer, true)));
        details.Rows.Add(new TableRow(new Label { Text = Ui.Text("IFC 類別", "IFC class", "IFCクラス", "IFC 클래스") }, new TableCell(ifcClass, true)));
        details.Rows.Add(new TableRow(new Label { Text = Ui.Text("IFC 細類", "IFC predefined type", "IFC定義済みタイプ", "IFC 사전 정의 유형") }, new TableCell(ifcType, true)));
        details.Rows.Add(new TableRow(new TableCell(), new TableCell(rotate, true)));

        var table = new Eto.Forms.Panel();
        var optionNames = new List<TextBox>();
        var values = new List<List<TextBox>>();
        var modelNumbers = new List<TextBox>();

        LibraryItem? Existing() => series.SelectedIndex > 0 ? items[series.SelectedIndex - 1] : null;

        void ShowTable()
        {
            var item = Existing();
            details.Visible = item is null;
            optionNames.Clear();
            values.Clear();
            modelNumbers.Clear();
            var count = item?.Options.Length ?? NewItemOptions;
            for (var i = 0; i < count; i++)
                optionNames.Add(new TextBox
                {
                    Text = item?.Options[i] ?? (i == 0 ? Ui.Value("類型") : ""),
                    ReadOnly = item is not null,
                    PlaceholderText = Ui.Text($"選項 {i + 1}（可留空）", $"Option {i + 1} (optional)", $"オプション {i + 1}（任意）", $"옵션 {i + 1}(선택)")
                });

            var grid = new TableLayout { Spacing = new Size(6, 4), Padding = new Padding(0, 4) };
            grid.Rows.Add(new TableRow(optionNames.Select(box => new TableCell(box, true))
                .Prepend(new TableCell(new Label { Text = Ui.Text("圖塊", "Block", "ブロック", "블록") }))
                .Append(new TableCell(new Label { Text = Ui.Text("型號（可留空）", "Model no. (optional)", "型番（任意）", "모델 번호(선택)") }, true))));
            foreach (var block in blocks)
            {
                var row = Enumerable.Range(0, count).Select(i => new TextBox
                    { Text = i == 0 && item is null ? block.InstanceDefinition.Name : "" }).ToList();
                var number = new TextBox();
                values.Add(row);
                modelNumbers.Add(number);
                grid.Rows.Add(new TableRow(row.Select(box => new TableCell(box, true))
                    .Prepend(new TableCell(new Label { Text = block.InstanceDefinition.Name, Width = 160, ToolTip = block.InstanceDefinition.Name }))
                    .Append(new TableCell(number, true))));
            }
            grid.Rows.Add(null);
            table.Content = grid;
        }

        using var dialog = new Dialog<bool>
        {
            Title = Ui.Text("加入資料庫", "Add to library", "ライブラリに追加", "라이브러리에 추가"),
            Padding = new Padding(10),
            Resizable = true,
            MinimumSize = new Size(620, 0)
        };
        var save = new Button { Text = Ui.Text("加入", "Add", "追加", "추가") };
        var cancel = new Button { Text = Ui.Text("取消", "Cancel", "キャンセル", "취소") };
        cancel.Click += (_, _) => dialog.Close(false);
        save.Click += (_, _) =>
        {
            try
            {
                var options = optionNames.Select(box => box.Text.Trim()).ToArray();
                var used = Enumerable.Range(0, options.Length).Where(i => options[i].Length > 0).ToArray();
                // A value typed under an unnamed option would otherwise disappear without a word.
                if (values.Any(row => row.Where((box, i) => options[i].Length == 0 && box.Text.Trim().Length > 0).Any()))
                    throw new InvalidDataException(Ui.Text("有填值的欄位需要選項名稱", "Name every option that has values",
                        "値のある列にはオプション名が必要です", "값이 있는 열에는 옵션 이름이 필요합니다"));
                var entries = blocks.Select((block, i) => new LibraryWriter.Entry(block,
                    used.Select(k => values[i][k].Text.Trim()).ToArray(), modelNumbers[i].Text.Trim())).ToList();
                var saved = LibraryWriter.Save(doc, catalog, Existing(), name.Text.Trim(), category.Text.Trim(),
                    used.Select(i => options[i]).ToArray(), rotate.Checked == true, step.Value * 10, entries,
                    classes[ifcClass.SelectedIndex], LibraryIfc.Classes[classes[ifcClass.SelectedIndex]].Types[ifcType.SelectedIndex],
                    manufacturer.Text.Trim());
                RhinoApp.WriteLine(Ui.Text($"已加入資料庫：{saved}", $"Added to library: {saved}",
                    $"ライブラリに追加しました：{saved}", $"라이브러리에 추가됨: {saved}"));
                dialog.Close(true);
            }
            catch (Exception failure)
            {
                error.Text = failure.Message;
            }
        };
        dialog.DefaultButton = save;
        dialog.AbortButton = cancel;
        series.SelectedIndexChanged += (_, _) => ShowTable();
        ShowTable();

        var layout = new DynamicLayout { Spacing = new Size(6, 6) };
        if (items.Count > 0)
            layout.AddRow(series);
        layout.AddRow(details);
        layout.Add(new Scrollable { Content = table, Border = BorderType.None, Height = Math.Min(400, 48 + 30 * blocks.Count) }, yscale: true);
        layout.AddRow(error);
        layout.AddSeparateRow(null, cancel, save);
        dialog.Content = layout;
        return dialog.ShowModal(RhinoEtoApp.MainWindowForDocument(doc));
    }
}

internal static class LibraryWriter
{
    internal sealed record Entry(InstanceObject Block, string[] Values, string ModelNo);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static void Check(PanelCatalog catalog, InstanceObject block)
    {
        var name = block.InstanceDefinition.Name;
        if (catalog.Identify(block).HasValue || catalog.UsesBlock(name))
            throw new InvalidOperationException(Ui.Text($"「{name}」已經在資料庫裡", $"'{name}' is already in the library",
                $"「{name}」はすでにライブラリにあります", $"'{name}'은(는) 이미 라이브러리에 있습니다"));
        SizeMm(block);
    }

    /// <summary>Writes one 3dm per block, then item.json last, so a failed save never leaves a half-registered item.</summary>
    internal static string Save(RhinoDoc doc, PanelCatalog catalog, LibraryItem? existing, string name, string category,
        string[] options, bool rotate, double stepMm, IReadOnlyList<Entry> entries,
        string ifcClass = LibraryIfc.DefaultClass, string ifcType = "NOTDEFINED", string manufacturer = "")
    {
        static void Require(bool valid, string message)
        {
            if (!valid)
                throw new InvalidDataException(message);
        }

        Require(existing is not null || name.Length > 0, Ui.Text("請填系列名稱", "Enter a series name", "シリーズ名を入力してください", "시리즈 이름을 입력하세요"));
        Require(options.Length > 0, Ui.Text("至少需要一個選項名稱", "At least one option name is required", "オプション名が1つ以上必要です", "옵션 이름이 하나 이상 필요합니다"));
        Require(options.Distinct().Count() == options.Length, Ui.Text("選項名稱重複", "Option names are repeated", "オプション名が重複しています", "옵션 이름이 중복됩니다"));
        Require(entries.All(e => e.Values.All(v => v.Length > 0)), Ui.Text("每個圖塊都要填選項值", "Fill in every option value", "すべてのオプション値を入力してください", "모든 옵션 값을 입력하세요"));
        var taken = (existing?.Variants.Select(v => string.Join('\n', v.Values)) ?? []).ToHashSet();
        foreach (var entry in entries)
            Require(taken.Add(string.Join('\n', entry.Values)), Ui.Text($"選項組合重複：{string.Join(" · ", entry.Values)}",
                $"Repeated combination: {string.Join(" · ", entry.Values)}", $"組み合わせが重複しています：{string.Join(" · ", entry.Values)}",
                $"중복된 조합: {string.Join(" · ", entry.Values)}"));

        JsonObject json;
        string folder;
        if (existing is not null)
        {
            // Edit the parsed text rather than the typed item, so fields this version does not know survive.
            folder = existing.Folder;
            json = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "item.json")), null,
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        }
        else
        {
            var id = Unique(Slug([name]), s => catalog.Items.Any(i => i.Id == s) || Directory.Exists(Path.Combine(Library.UserFolder, s)));
            folder = Path.Combine(Library.UserFolder, id);
            json = new JsonObject
            {
                ["schema"] = 1,
                ["id"] = id,
                ["name"] = name,
                ["category"] = category,
                ["options"] = new JsonArray(options.Select(o => (JsonNode)o).ToArray()),
                ["placement"] = new JsonObject { ["rotate"] = rotate, ["step_mm"] = stepMm },
                ["ifc"] = new JsonObject { ["class"] = ifcClass, ["predefined_type"] = ifcType },
                ["variants"] = new JsonArray()
            };
            if (manufacturer.Length > 0)
                json["ifc"]!["properties"] = new JsonObject
                    { [LibraryIfc.ManufacturerSet] = new JsonObject { ["Manufacturer"] = manufacturer } };
        }

        var ids = (existing?.Variants.Select(v => v.Id) ?? []).ToHashSet();
        var created = new List<string>();
        var newFolder = !Directory.Exists(folder);
        var temp = Path.Combine(folder, $"item-{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var entry in entries)
            {
                var id = Unique(Slug(entry.Values), s => ids.Contains(s) || File.Exists(Path.Combine(folder, s + ".3dm")));
                ids.Add(id);
                var model = Path.Combine(folder, id + ".3dm");
                created.Add(model);
                Export(doc, entry.Block, model);
                var variant = new JsonObject
                {
                    ["id"] = id,
                    ["values"] = new JsonArray(entry.Values.Select(v => (JsonNode)v).ToArray()),
                    ["block"] = entry.Block.InstanceDefinition.Name,
                    ["size_mm"] = new JsonArray(SizeMm(entry.Block).Select(v => (JsonNode)Math.Round(v, 3)).ToArray()),
                    ["model"] = id + ".3dm"
                };
                if (entry.ModelNo.Length > 0)
                    variant["model_no"] = entry.ModelNo;
                json["variants"]!.AsArray().Add((JsonNode)variant);
            }
            var text = json.ToJsonString(Json);
            LibraryItem.Parse(text, folder);
            File.WriteAllText(temp, text);
            File.Move(temp, Path.Combine(folder, "item.json"), true);
            return folder;
        }
        catch
        {
            foreach (var path in created.Append(temp))
                File.Delete(path);
            if (newFolder && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder);
            throw;
        }
    }

    private static void Export(RhinoDoc doc, InstanceObject block, string target)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"sostyle-{Guid.NewGuid():N}.3dm");
        var selected = doc.Objects.GetSelectedObjects(false, false).Select(o => o.Id).ToArray();
        try
        {
            doc.Objects.UnselectAll();
            doc.Objects.Select(block.Id);
            using var options = new FileWriteOptions
                { WriteSelectedObjectsOnly = true, SuppressDialogBoxes = true, SuppressAllInput = true, UpdateDocumentPath = false };
            if (!doc.WriteFile(temp, options))
                throw new IOException(Ui.Text("無法匯出圖塊", "Could not export the block", "ブロックを書き出せません", "블록을 내보낼 수 없습니다"));
            Library.CopyBlock(temp, target, block.InstanceDefinition.Name);
        }
        finally
        {
            File.Delete(temp);
            doc.Objects.UnselectAll();
            doc.Objects.Select(selected);
        }
    }

    /// <summary>Real size of the block as placed, measured along its own axes.</summary>
    private static double[] SizeMm(InstanceObject block)
    {
        var name = block.InstanceDefinition.Name;
        var t = block.InstanceXform;
        // Library placement is a single scale plus a rotation, so a stretched, skewed or mirrored block could not be reproduced.
        if (!IsUniform(t))
            throw new InvalidOperationException(Ui.Text($"「{name}」有非等比縮放、歪斜或鏡射，請先重設圖塊的縮放",
                $"'{name}' is stretched, skewed or mirrored. Reset the block scale first.",
                $"「{name}」は非等比スケール、せん断、または反転されています。先にスケールをリセットしてください。",
                $"'{name}'에 비균등 크기 조정, 기울임 또는 대칭이 있습니다. 먼저 블록 크기를 초기화하세요."));
        var factor = new Vector3d(t.M00, t.M10, t.M20).Length * RhinoMath.UnitScale(block.Document.ModelUnitSystem, UnitSystem.Millimeters);
        if (!RhinoObject.GetTightBoundingBox(block.InstanceDefinition.GetObjects(), out var bounds) ||
            bounds.Diagonal.MaximumCoordinate * factor < 0.001)
            throw new InvalidOperationException(Ui.Text($"無法取得「{name}」的尺寸", $"Could not measure '{name}'",
                $"「{name}」のサイズを取得できません", $"'{name}'의 크기를 확인할 수 없습니다"));
        return [bounds.Diagonal.X * factor, bounds.Diagonal.Y * factor, bounds.Diagonal.Z * factor];
    }

    /// <summary>True for a single scale plus a rotation and move: not stretched, skewed or mirrored.</summary>
    internal static bool IsUniform(Transform t)
    {
        var x = new Vector3d(t.M00, t.M10, t.M20);
        var y = new Vector3d(t.M01, t.M11, t.M21);
        var z = new Vector3d(t.M02, t.M12, t.M22);
        var scale = x.Length;
        var tolerance = scale * 1e-6;
        return scale > 0 && Math.Abs(y.Length - scale) <= tolerance && Math.Abs(z.Length - scale) <= tolerance &&
            Math.Abs(x * y) <= tolerance * scale && Math.Abs(y * z) <= tolerance * scale && Math.Abs(x * z) <= tolerance * scale &&
            t.Determinant > 0;
    }

    private static string Slug(IEnumerable<string> parts)
    {
        var text = new string(string.Join('-', parts).ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
        text = string.Join('-', text.Split('-', StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? "item" : text[..Math.Min(text.Length, 60)];
    }

    private static string Unique(string text, Func<string, bool> taken)
    {
        var result = text;
        for (var i = 2; taken(result); i++)
            result = $"{text}-{i}";
        return result;
    }
}
