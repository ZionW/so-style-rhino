using System.Text.Json;
using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.Commands;
using Rhino.Geometry;
using Rhino.Input.Custom;
using Rhino.UI;

namespace SOStyleRhino;

public sealed class SoStyleInsertPanelCommand : Rhino.Commands.Command
{
    public override string EnglishName => "SOStyleInsertPanel";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        try
        {
            var catalog = new PanelCatalog(doc);
            catalog.Reload();
            if (GetVariant(doc, catalog) is not { } selection)
                return Result.Cancel;

            using var get = new GetPoint();
            get.SetCommandPrompt(selection.FromBottom
                ? Ui.Text("指定新面板的底端中點", "Pick the middle of the bottom edge",
                    "新しいパネルの下端中央を指定", "새 패널의 하단 중앙 지정")
                : Ui.Text("指定新面板的安裝中心", "Pick the mounting center",
                    "新しいパネルの取り付け中心を指定", "새 패널의 설치 중심 지정"));
            get.Get();
            if (get.CommandResult() != Result.Success)
                return get.CommandResult();

            var point = get.Point();
            if (selection.Height is { } mm)
                point.Z = mm * RhinoMath.UnitScale(UnitSystem.Millimeters, doc.ModelUnitSystem);
            var xAxis = doc.Views.ActiveView?.ActiveViewport.ConstructionPlane().XAxis ?? Vector3d.XAxis;
            var id = PanelInsertion.Insert(doc, catalog, selection.Variant, selection.Orientation, point, xAxis, selection.FromBottom);
            try
            {
                if (selection.Symbol >= 0 && doc.Objects.FindId(id) is Rhino.DocObjects.InstanceObject panel)
                    PlanSymbols.Set(doc, panel, selection.Symbol);
            }
            catch
            {
                doc.Objects.Delete(id, true);
                throw;
            }
            PanelInsertion.FromBottom = selection.FromBottom;
            PanelInsertion.Remember(selection);
            doc.Objects.UnselectAll();
            doc.Objects.Select(id);
            doc.Views.Redraw();
            return Result.Success;
        }
        catch (Exception error)
        {
            RhinoApp.WriteLine(error.Message);
            return Result.Failure;
        }
    }

    private static InsertionOptions? GetVariant(RhinoDoc doc, PanelCatalog catalog)
    {
        if (catalog.Items.Count == 0)
            throw new InvalidOperationException(Ui.Text("資料庫沒有可用的物件", "The library has no usable items",
                "ライブラリに使用できる項目がありません", "라이브러리에 사용할 수 있는 항목이 없습니다"));

        var remembered = PanelInsertion.LastUsed();
        var item = catalog.Items.FirstOrDefault(candidate => candidate.Id == remembered?.ItemId) ?? catalog.Items[0];
        var preferred = item.Id == remembered?.ItemId
            ? item.Variants.FirstOrDefault(variant => variant.Id == remembered.VariantId)?.Values
            : null;
        var options = new List<DropDown>();
        var values = new List<string[]>();
        var fields = new Eto.Forms.Panel();
        var orientation = new DropDown { DataStore = Ui.Orientations, SelectedIndex = (int)PanelOrientation.Portrait };
        var elevation = new DropDown();
        var basis = new DropDown { DataStore = Ui.Bases, SelectedIndex = remembered?.FromBottom == false ? 0 : 1 };
        var plan = new DropDown { DataStore = Ui.Symbols, SelectedIndex = PlanSymbols.KindIndex(remembered?.Symbol) + 1 };
        double[] heights = [];
        var refilling = false;

        IEnumerable<LibraryVariant> Matching(int count) => item.Variants.Where(v =>
            Enumerable.Range(0, count).All(i => v.Values[i] == values[i][options[i].SelectedIndex]));

        // Later options only offer values that exist together with the earlier choices.
        void Refill(int from, string[]? preferred)
        {
            refilling = true;
            for (var i = from; i < options.Count; i++)
            {
                var keep = (preferred is not null && i < preferred.Length ? preferred[i] : null) ?? (options[i].SelectedIndex >= 0 ? values[i][options[i].SelectedIndex] : null);
                values[i] = Matching(i).Select(v => v.Values[i]).Distinct().ToArray();
                options[i].DataStore = values[i].Select(Ui.Value).ToArray();
                options[i].SelectedIndex = Math.Max(0, Array.IndexOf(values[i], keep));
            }
            refilling = false;
        }

        void ShowItem(string[]? preferred)
        {
            options.Clear();
            values.Clear();
            var rows = new DynamicLayout { Spacing = new Size(6, 4) };
            for (var i = 0; i < item.Options.Length; i++)
            {
                var next = i + 1;
                var option = new DropDown();
                option.SelectedIndexChanged += (_, _) =>
                {
                    if (!refilling)
                        Refill(next, null);
                };
                options.Add(option);
                values.Add([]);
                rows.AddRow(new Label { Text = Ui.Value(item.Options[i]) }, option);
            }
            if (item.Placement.Rotate)
                rows.AddRow(new Label { Text = Ui.OrientationLabel }, orientation);
            var height = remembered is null ? PanelInsertion.DefaultHeightMm : remembered.Height;
            heights = Ui.Heights(item.Placement.StepMm, height);
            elevation.DataStore = heights.Select(Ui.Height).Prepend(Ui.Text("依點選位置", "At picked point", "指定した点", "지정한 점")).ToArray();
            elevation.SelectedIndex = height.HasValue ? Array.IndexOf(heights, height.Value) + 1 : 0;
            rows.AddRow(new Label { Text = Ui.HeightLabel }, elevation);
            rows.AddRow(new Label { Text = Ui.BasisLabel }, basis);
            rows.AddRow(new Label { Text = Ui.SymbolLabel }, plan);
            Refill(0, preferred);
            fields.Content = rows;
        }

        using var dialog = new Dialog<bool>
        {
            Title = Ui.Text("新生成面板", "New SO-STYLE panel", "新しいSO-STYLEパネル", "새 SO-STYLE 패널"),
            Padding = new Padding(10),
            Resizable = false
        };
        var insert = new Button { Text = Ui.Text("放置", "Place", "配置", "배치") };
        var cancel = new Button { Text = Ui.Text("取消", "Cancel", "キャンセル", "취소") };
        insert.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.DefaultButton = insert;
        dialog.AbortButton = cancel;

        var layout = new DynamicLayout { Spacing = new Size(6, 4) };
        if (catalog.Items.Count > 1)
        {
            var picker = new DropDown
            {
                DataStore = catalog.Items.Select(i => string.IsNullOrEmpty(i.Category) ? i.Name : $"{i.Category} · {i.Name}").ToArray(),
                SelectedIndex = catalog.Items.ToList().IndexOf(item)
            };
            picker.SelectedIndexChanged += (_, _) =>
            {
                item = catalog.Items[Math.Max(0, picker.SelectedIndex)];
                ShowItem(null);
            };
            layout.AddRow(picker);
        }
        // A custom style stored in an old model has no library entry to preselect; Refill falls back to the first value.
        ShowItem(preferred);
        layout.AddRow(fields);
        layout.AddSpace();
        layout.AddSeparateRow(null, cancel, insert);
        dialog.Content = layout;

        if (!dialog.ShowModal(RhinoEtoApp.MainWindowForDocument(doc)))
            return null;

        return new InsertionOptions(
            new PanelCatalog.Variant(item, Matching(options.Count).First()),
            item.Placement.Rotate ? (PanelOrientation)orientation.SelectedIndex : PanelOrientation.Portrait,
            elevation.SelectedIndex > 0 ? heights[elevation.SelectedIndex - 1] : null,
            basis.SelectedIndex == 1, plan.SelectedIndex - 1);
    }
}

internal readonly record struct InsertionOptions(PanelCatalog.Variant Variant, PanelOrientation Orientation,
    double? Height, bool FromBottom, int Symbol);

internal static class PanelInsertion
{
    private const string BasisKey = "HeightFromBottom";

    /// <summary>Whether heights are measured from the panel's bottom edge instead of its center.</summary>
    internal static bool FromBottom
    {
        get => SoStylePlugin.Instance!.Settings.GetBool(BasisKey, true);
        set
        {
            if (value == FromBottom)
                return;
            SoStylePlugin.Instance!.Settings.SetBool(BasisKey, value);
            SoStylePlugin.Instance.SaveSettings();
        }
    }

    internal const double DefaultHeightMm = 300;
    private const string RememberKey = "RememberInsertion";
    private const string LastKey = "LastInsertion";

    internal sealed record SavedInsertion(string ItemId, string VariantId,
        double? Height, bool FromBottom, string? Symbol);

    internal static bool RememberLast
    {
        get => SoStylePlugin.Instance!.Settings.GetBool(RememberKey, true);
        set
        {
            SoStylePlugin.Instance!.Settings.SetBool(RememberKey, value);
            SoStylePlugin.Instance.SaveSettings();
        }
    }

    internal static SavedInsertion? LastUsed()
    {
        if (!RememberLast)
            return null;
        try
        {
            var json = SoStylePlugin.Instance!.Settings.GetString(LastKey, "");
            return json.Length > 0 ? JsonSerializer.Deserialize<SavedInsertion>(json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static void Remember(InsertionOptions selection)
    {
        if (!RememberLast)
            return;
        var symbol = selection.Symbol >= 0 ? PlanSymbols.Kinds[selection.Symbol] : null;
        var saved = new SavedInsertion(selection.Variant.Item.Id, selection.Variant.Spec.Id,
            selection.Height, selection.FromBottom, symbol);
        SoStylePlugin.Instance!.Settings.SetString(LastKey, JsonSerializer.Serialize(saved));
        SoStylePlugin.Instance.SaveSettings();
    }

    internal static double Bottom(Rhino.DocObjects.RhinoObject panel) =>
        Rhino.DocObjects.RhinoObject.GetTightBoundingBox([panel], out var bounds) ? bounds.Min.Z
            : throw new InvalidOperationException(Ui.Text("無法取得面板尺寸", "Could not determine the panel size",
                "パネルのサイズを取得できません", "패널 크기를 확인할 수 없습니다"));

    /// <param name="point">The mounting center, or the middle of the bottom edge when heights are measured from there.</param>
    internal static Guid Insert(RhinoDoc doc, PanelCatalog catalog, PanelCatalog.Variant variant,
        PanelOrientation orientation, Point3d point, Vector3d right, bool fromBottom)
    {
        var definition = catalog.DefinitionFor(variant);
        var scale = catalog.ScaleFor(variant, definition) ?? 1;
        var placement = PanelPose.Place(point, right, orientation) * Transform.Scale(Point3d.Origin, scale);
        var attributes = doc.CreateDefaultAttributes();
        attributes.Name = variant.Item.Name;
        if (orientation == PanelOrientation.FaceUp90)
            attributes.SetUserString(PanelPose.FaceUp90Key, "1");
        var id = doc.Objects.AddInstanceObject(definition.Index, placement, attributes);
        if (id == Guid.Empty)
            throw new InvalidOperationException(Ui.Text("無法放置面板", "Could not place the panel",
                "パネルを配置できません", "패널을 배치할 수 없습니다"));
        if (fromBottom && doc.Objects.FindId(id) is { } added)
        {
            var offset = point.Z - Bottom(added);
            if (Math.Abs(offset) > RhinoMath.ZeroTolerance)
            {
                var moved = doc.Objects.Transform(id, Transform.Translation(0, 0, offset), true);
                if (moved == Guid.Empty)
                {
                    doc.Objects.Delete(id, true);
                    throw new InvalidOperationException(Ui.Text("無法設定面板高度", "Could not set the panel height",
                        "パネルの高さを設定できません", "패널 높이를 설정할 수 없습니다"));
                }
                id = moved;
            }
        }
        return id;
    }
}
