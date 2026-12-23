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
            var variant = GetVariant(doc, catalog, out var horizontal, out var height, out var symbol);
            if (!variant.HasValue)
                return Result.Cancel;

            using var get = new GetPoint();
            get.SetCommandPrompt(PanelInsertion.FromBottom
                ? Ui.Text("指定新面板的底端中點", "Pick the middle of the bottom edge",
                    "新しいパネルの下端中央を指定", "새 패널의 하단 중앙 지정")
                : Ui.Text("指定新面板的安裝中心", "Pick the mounting center",
                    "新しいパネルの取り付け中心を指定", "새 패널의 설치 중심 지정"));
            get.Get();
            if (get.CommandResult() != Result.Success)
                return get.CommandResult();

            var point = get.Point();
            if (height is { } mm)
                point.Z = mm * RhinoMath.UnitScale(UnitSystem.Millimeters, doc.ModelUnitSystem);
            var xAxis = doc.Views.ActiveView?.ActiveViewport.ConstructionPlane().XAxis ?? Vector3d.XAxis;
            var id = PanelInsertion.Insert(doc, catalog, variant.Value, horizontal, point, xAxis);
            if (symbol >= 0 && doc.Objects.FindId(id) is Rhino.DocObjects.InstanceObject panel)
                PlanSymbols.Set(doc, panel, symbol);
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

    private static PanelCatalog.Variant? GetVariant(RhinoDoc doc, PanelCatalog catalog, out bool horizontal, out double? height, out int symbol)
    {
        if (catalog.Items.Count == 0)
            throw new InvalidOperationException(Ui.Text("資料庫沒有可用的物件", "The library has no usable items",
                "ライブラリに使用できる項目がありません", "라이브러리에 사용할 수 있는 항목이 없습니다"));

        var initial = doc.Objects.GetSelectedObjects(false, false).Select(catalog.Identify)
            .FirstOrDefault(m => m.HasValue)?.Variant;
        var item = initial?.Item ?? catalog.Items[0];
        var options = new List<DropDown>();
        var values = new List<string[]>();
        var fields = new Eto.Forms.Panel();
        var orientation = new DropDown { DataStore = new[] { Ui.Orientation(false), Ui.Orientation(true) }, SelectedIndex = 0 };
        var elevation = new DropDown();
        var basis = new DropDown { DataStore = Ui.Bases, SelectedIndex = PanelInsertion.FromBottom ? 1 : 0 };
        var plan = new DropDown { DataStore = Ui.Symbols, SelectedIndex = 0 };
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
                var keep = preferred?[i] ?? (options[i].SelectedIndex >= 0 ? values[i][options[i].SelectedIndex] : null);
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
            heights = Ui.Heights(item.Placement.StepMm);
            elevation.DataStore = heights.Select(Ui.Height).Prepend(Ui.Text("依點選位置", "At picked point", "指定した点", "지정한 점")).ToArray();
            elevation.SelectedIndex = 0;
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
        ShowItem(initial?.Spec.Values);
        layout.AddRow(fields);
        layout.AddSpace();
        layout.AddSeparateRow(null, cancel, insert);
        dialog.Content = layout;

        var accepted = dialog.ShowModal(RhinoEtoApp.MainWindowForDocument(doc));
        if (accepted)
            PanelInsertion.FromBottom = basis.SelectedIndex == 1;
        symbol = plan.SelectedIndex - 1;
        horizontal = item.Placement.Rotate && orientation.SelectedIndex == 1;
        height = elevation.SelectedIndex > 0 ? heights[elevation.SelectedIndex - 1] : null;
        return accepted ? new PanelCatalog.Variant(item, Matching(options.Count).First()) : null;
    }
}

internal static class PanelInsertion
{
    private const string BasisKey = "HeightFromBottom";

    /// <summary>Whether heights are measured from the panel's bottom edge instead of its center.</summary>
    internal static bool FromBottom
    {
        get => SoStylePlugin.Instance!.Settings.GetBool(BasisKey, false);
        set
        {
            if (value == FromBottom)
                return;
            SoStylePlugin.Instance!.Settings.SetBool(BasisKey, value);
            SoStylePlugin.Instance.SaveSettings();
        }
    }

    internal static double Bottom(Rhino.DocObjects.RhinoObject panel) =>
        Rhino.DocObjects.RhinoObject.GetTightBoundingBox([panel], out var bounds) ? bounds.Min.Z
            : throw new InvalidOperationException(Ui.Text("無法取得面板尺寸", "Could not determine the panel size",
                "パネルのサイズを取得できません", "패널 크기를 확인할 수 없습니다"));

    /// <param name="point">The mounting center, or the middle of the bottom edge when heights are measured from there.</param>
    internal static Guid Insert(RhinoDoc doc, PanelCatalog catalog, PanelCatalog.Variant variant,
        bool horizontal, Point3d point, Vector3d right)
    {
        var definition = catalog.DefinitionFor(variant);
        var scale = catalog.ScaleFor(variant, definition) ?? 1;
        right.Z = 0;
        if (!right.Unitize())
            right = Vector3d.XAxis;
        var source = new Plane(Point3d.Origin, Vector3d.XAxis, Vector3d.ZAxis);
        var destination = new Plane(point, right, Vector3d.ZAxis);
        var rotate = horizontal ? Transform.Rotation(Math.PI / 2, -Vector3d.YAxis, Point3d.Origin) : Transform.Identity;
        var placement = Transform.PlaneToPlane(source, destination) * rotate * Transform.Scale(Point3d.Origin, scale);
        var attributes = doc.CreateDefaultAttributes();
        attributes.Name = variant.Item.Name;
        var id = doc.Objects.AddInstanceObject(definition.Index, placement, attributes);
        if (id == Guid.Empty)
            throw new InvalidOperationException(Ui.Text("無法放置面板", "Could not place the panel",
                "パネルを配置できません", "패널을 배치할 수 없습니다"));
        if (FromBottom && doc.Objects.FindId(id) is { } added)
            id = doc.Objects.Transform(id, Transform.Translation(0, 0, point.Z - Bottom(added)), true);
        return id;
    }
}
