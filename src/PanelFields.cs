using System.Globalization;
using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.Commands;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace SOStyleRhino;

/// <summary>The selected object's name and dropdowns, shared by the docked panel and the floating window.</summary>
internal sealed class PanelFields : Eto.Forms.Panel
{
    private readonly bool _compact;
    private readonly Label _name = new() { Wrap = WrapMode.Word, Font = SystemFonts.Bold() };
    private readonly Label _status = new() { Wrap = WrapMode.Word };
    private readonly Eto.Forms.Panel _fields = new();
    private readonly List<DropDown> _options = new();
    private DropDown _orientation = new();
    private DropDown _height = new();
    private TextBox? _customHeight;
    private Button? _applyHeight;
    private DropDown _basis = new();
    private DropDown _symbol = new();
    private double[] _heights = [];
    private string _layoutKey = "";
    private bool _refreshing;
    private RhinoDoc? _doc;
    private PanelCatalog? _catalog;
    private Guid _objectId;
    private uint _shownSerial;
    private int _shownEdit;
    private static int _edits; // Counts changes that leave the panel itself alone, such as the height basis.
    private bool _watching;
    private bool _blocksChanged;

    /// <param name="compact">Leaves out the settings that apply to every panel, for the floating window.</param>
    internal PanelFields(bool compact = false)
    {
        _compact = compact;
        Content = new StackLayout
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 6,
            Items = { _name, _fields, _status }
        };
    }

    internal RhinoDoc? Document => _doc;

    /// <summary>Raised after a refresh, when the fields may need a different height.</summary>
    internal event Action? LayoutChanged;

    internal void Attach(uint documentSerial)
    {
        if (_doc?.RuntimeSerialNumber == documentSerial)
            return;
        _doc = RhinoDoc.FromRuntimeSerialNumber(documentSerial);
        _catalog = _doc is null ? null : new PanelCatalog(_doc);
        _objectId = Guid.Empty;
    }

    internal void Release()
    {
        StopWatching();
        _doc = null;
        _catalog = null;
        _objectId = Guid.Empty;
    }

    internal void Watch()
    {
        if (!_watching)
        {
            RhinoDoc.SelectObjects += SelectionChanged;
            RhinoDoc.InstanceDefinitionTableEvent += BlocksChanged;
            Rhino.Commands.Command.EndCommand += CommandEnded;
            RhinoApp.Idle += ObjectChanged;
            PlanSymbols.Synchronized += SymbolsSynchronized;
            _watching = true;
        }
        RefreshCatalog();
    }

    internal void StopWatching()
    {
        if (!_watching)
            return;
        RhinoDoc.SelectObjects -= SelectionChanged;
        RhinoDoc.InstanceDefinitionTableEvent -= BlocksChanged;
        Rhino.Commands.Command.EndCommand -= CommandEnded;
        RhinoApp.Idle -= ObjectChanged;
        PlanSymbols.Synchronized -= SymbolsSynchronized;
        _watching = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            StopWatching();
        base.Dispose(disposing);
    }

    /// <summary>Follows changes made elsewhere: the gumball, or the other copy of these fields.</summary>
    private void ObjectChanged(object? sender, EventArgs args)
    {
        if (_doc is not null && (_shownEdit != _edits || (_doc.Objects.FindId(_objectId)?.RuntimeSerialNumber ?? 0) != _shownSerial))
            Refresh();
    }

    private void SymbolsSynchronized(RhinoDoc doc)
    {
        if (doc.RuntimeSerialNumber == _doc?.RuntimeSerialNumber)
            Refresh();
    }

    private DropDown AddField(TableLayout rows, string label, Action<int> changed)
    {
        var field = new DropDown();
        field.SelectedIndexChanged += (_, _) =>
        {
            if (!_refreshing && field.SelectedIndex >= 0)
                Run(() => changed(field.SelectedIndex));
        };
        field.KeyDown += HandleKey;
        rows.Rows.Add(new TableRow(new Label { Text = label, VerticalAlignment = VerticalAlignment.Center }, new TableCell(field, true)));
        return field;
    }

    /// <summary>Rebuilds the fields when a different library item is selected.</summary>
    private void ShowItem(LibraryItem? item)
    {
        if (item is null)
            return;
        var key = string.Join('\n', item.Options.Prepend(item.Id));
        if (key == _layoutKey)
            return;
        _layoutKey = key;

        var rows = new TableLayout { Spacing = new Size(6, 4) };
        _options.Clear();
        for (var i = 0; i < item.Options.Length; i++)
        {
            var option = i;
            _options.Add(AddField(rows, Ui.Value(item.Options[i]), index => SetOption(option, index)));
        }
        _orientation = AddField(rows, Ui.OrientationLabel, index => Orient((PanelOrientation)index));
        _height = AddField(rows, Ui.HeightLabel, index => MoveTo(_heights[index]));
        if (!_compact)
        {
            _customHeight = new TextBox();
            _applyHeight = new Button { Text = Ui.ApplyHeight };
            _applyHeight.Click += (_, _) => ApplyCustomHeight();
            _customHeight.KeyDown += (_, args) =>
            {
                if (args.Key == Keys.Enter)
                {
                    args.Handled = true;
                    ApplyCustomHeight();
                }
            };
            var input = new TableLayout { Spacing = new Size(4, 0) };
            input.Rows.Add(new TableRow(new TableCell(_customHeight, true), _applyHeight));
            rows.Rows.Add(new TableRow(new Label
                { Text = Ui.CustomHeight, VerticalAlignment = VerticalAlignment.Center }, new TableCell(input, true)));
            _basis = AddField(rows, Ui.BasisLabel, index => PanelInsertion.FromBottom = index == 1);
        }
        _symbol = AddField(rows, Ui.SymbolLabel, index => PlanSymbols.Set(_doc!, Current().Object, index - 1));
        _fields.Content = rows;
    }

    private static void Fill(DropDown field, IEnumerable<string> texts, int selected)
    {
        var values = texts.ToArray();
        if (field.DataStore is not string[] shown || !shown.SequenceEqual(values))
            field.DataStore = values;
        if (field.SelectedIndex != selected)
            field.SelectedIndex = selected;
    }

    internal void HandleKey(object? sender, KeyEventArgs args)
    {
        if (args.Handled || _customHeight?.HasFocus == true || Target() is null)
            return;
        Action? action = args.KeyData switch
        {
            Keys.Left => () => Cycle(-1),
            Keys.Right => () => Cycle(1),
            Keys.Up => () => Move(1),
            Keys.Down => () => Move(-1),
            _ => null
        };
        if (action is not null)
        {
            args.Handled = true;
            Run(action);
        }
    }

    private void SelectionChanged(object? sender, RhinoObjectSelectionEventArgs args)
    {
        if (_doc is not null && args.Document?.RuntimeSerialNumber == _doc.RuntimeSerialNumber)
            Refresh();
    }

    // Pasted, imported or inserted blocks are only indexed when the panel next refreshes.
    private void BlocksChanged(object? sender, Rhino.DocObjects.Tables.InstanceDefinitionTableEventArgs args)
    {
        if (_doc is not null && args.Document?.RuntimeSerialNumber == _doc.RuntimeSerialNumber)
            _blocksChanged = true;
    }

    private void CommandEnded(object? sender, CommandEventArgs args)
    {
        if (args.CommandEnglishName is "Undo" or "Redo" or "SOStyleInsertPanel" or "SOStyleAddToLibrary")
            RefreshCatalog();
        else
            Refresh();
    }

    internal void RefreshCatalog()
    {
        try
        {
            _catalog?.Reload();
            Refresh();
        }
        catch (Exception error)
        {
            ShowStatus(error.Message);
        }
    }

    /// <summary>The first selected library object.</summary>
    internal InstanceObject? Selected()
    {
        var anchor = SelectedAnchor();
        return anchor is not null && _doc is not null ? PlanSymbols.RelatedPanel(_doc, anchor) ?? anchor : null;
    }

    internal InstanceObject? SelectedAnchor()
    {
        if (_doc is null || _catalog is null)
            return null;
        if (_blocksChanged)
        {
            _blocksChanged = false;
            _catalog.Index();
        }
        return _doc.Objects.GetSelectedObjects(false, false)
            .OfType<InstanceObject>().FirstOrDefault(o => _catalog.Identify(o).HasValue ||
                _catalog.Identify(PlanSymbols.RelatedPanel(_doc, o)).HasValue);
    }

    private InstanceObject? Target()
    {
        var selected = Selected();
        if (_doc is null || _catalog is null)
            return null;
        if (selected is not null)
        {
            _objectId = selected.Id;
            return selected;
        }

        var current = _doc.Objects.FindId(_objectId);
        if (_catalog.Identify(current).HasValue)
            return (InstanceObject)current!;

        var first = _doc.Objects.GetObjectList(ObjectType.InstanceReference)
            .OfType<InstanceObject>().FirstOrDefault(o => _catalog.Identify(o).HasValue);
        _objectId = first?.Id ?? Guid.Empty;
        return first;
    }

    private void ShowStatus(string text)
    {
        _status.Text = text;
        _status.Visible = text.Length > 0;
        LayoutChanged?.Invoke();
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            ShowFields();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ShowFields()
    {
        var obj = Target();
        _shownSerial = obj?.RuntimeSerialNumber ?? 0;
        _shownEdit = _edits;
        var match = _catalog?.Identify(obj);
        ShowItem(match?.Variant.Item ?? (_layoutKey.Length == 0 ? _catalog?.Items.FirstOrDefault() : null));
        DropDown[] fields = [.. _options, _orientation, _height, _basis, _symbol];
        foreach (var field in fields)
            field.Enabled = match.HasValue;
        if (_customHeight is not null && _applyHeight is not null)
            _customHeight.Enabled = _applyHeight.Enabled = match.HasValue;
        ShowStatus("");
        if (match is not { } found)
        {
            _name.Text = Ui.Text("選取 SO-STYLE 面板", "Select an SO-STYLE panel",
                "SO-STYLE パネルを選択", "SO-STYLE 패널 선택");
            _name.ToolTip = null;
            if (_customHeight is not null)
                _customHeight.Text = "";
            foreach (var field in fields)
                field.SelectedIndex = -1;
            return;
        }

        var (item, spec) = found.Variant;
        var values = string.Join(" · ", spec.Values.Select(Ui.Value));
        // A name the user gave the object wins over the library's.
        var own = obj!.Attributes.Name;
        _name.Text = string.IsNullOrEmpty(own) || own == item.Name || own.StartsWith(PanelCatalog.WrapperPrefix, StringComparison.Ordinal)
            ? $"{item.Name} {values}" : own;
        var (ifcClass, ifcType) = LibraryIfc.ClassOf(item, spec);
        _name.ToolTip = string.Join('\n', new[] { $"{item.Name} {values}", spec.ModelNo, $"{ifcClass}.{ifcType}" }.Where(t => !string.IsNullOrEmpty(t)));

        for (var i = 0; i < _options.Count; i++)
        {
            var choices = _catalog!.ValuesOf(item, i);
            Fill(_options[i], choices.Select(Ui.Value), Array.IndexOf(choices, spec.Values[i]));
        }
        _orientation.Enabled = item.Placement.Rotate;
        var orientation = PanelPose.Of(found.Placement, obj.Attributes.GetUserString(PanelPose.FaceUp90Key) == "1");
        Fill(_orientation, Ui.Orientations, orientation == PanelOrientation.LegacyFaceUp ? -1 : (int)orientation);
        var height = HeightMm(obj, found);
        if (_customHeight is not null)
        {
            var value = (height / 10).ToString("0.####", CultureInfo.CurrentCulture);
            if (_customHeight.Text != value)
                _customHeight.Text = value;
        }
        _heights = Ui.Heights(item.Placement.StepMm, height);
        Fill(_height, _heights.Select(Ui.Height), Array.IndexOf(_heights, height));
        Fill(_basis, Ui.Bases, PanelInsertion.FromBottom ? 1 : 0);
        Fill(_symbol, Ui.Symbols, PlanSymbols.KindOf(_doc!, obj.Id) + 1);

        var count = _doc!.Objects.GetSelectedObjects(false, false).Count(o => _catalog!.Identify(o).HasValue);
        if (count > 1)
            ShowStatus(Ui.Text($"已選取 {count} 個，只會更改上面這一個", $"{count} selected; only the one above changes",
                $"{count} 個選択中。変更されるのは上の1個のみです", $"{count}개 선택됨. 위의 한 개만 변경됩니다"));
    }

    private void Run(Action action)
    {
        if (_doc is null)
            return;
        var serial = _doc.BeginUndoRecord(Ui.UndoName);
        try
        {
            action();
            PlanSymbols.Sync(_doc);
            _edits++;
            Refresh();
            _doc.Views.Redraw();
        }
        catch (Exception error)
        {
            Refresh(); // Put the fields back to what the object really is.
            ShowStatus(error.Message);
        }
        finally
        {
            if (serial != 0)
                _doc.EndUndoRecord(serial);
        }
    }

    private (InstanceObject Object, PanelCatalog.Match Match) Current()
    {
        if (Target() is { } obj && _catalog?.Identify(obj) is { } match)
            return (obj, match);
        throw new InvalidOperationException(Ui.Text("請在 Rhino 視窗選取面板", "Select a panel in the Rhino viewport",
            "Rhinoビューでパネルを選択してください", "Rhino 뷰에서 패널을 선택하세요"));
    }

    private void SetOption(int option, int index)
    {
        var (obj, match) = Current();
        Change(obj, match, _catalog!.With(match.Variant, option, _catalog.ValuesOf(match.Variant.Item, option)[index]));
    }

    private void Cycle(int direction)
    {
        var (obj, match) = Current();
        Change(obj, match, _catalog!.Cycle(match.Variant, direction));
    }

    private void Change(InstanceObject obj, PanelCatalog.Match match, PanelCatalog.Variant variant)
    {
        if (match.Variant == variant)
            return;
        var objects = _doc!.Objects;
        var id = obj.Id;
        var selected = obj.IsSelected(false) > 0;
        var bottom = HeightMm(obj, match);
        var definition = _catalog!.DefinitionFor(variant);
        // Blocks from different sources can be drawn in different units; keep the real size across the change.
        var ratio = _catalog.ScaleFor(variant, definition) / _catalog.ScaleFor(match.Variant, match.Definition) ?? 1;
        var placement = Math.Abs(ratio - 1) < 1e-6 ? match.Placement
            : match.Placement * Transform.Scale(Point3d.Origin, ratio);
        var geometry = new InstanceReferenceGeometry(definition.Id, placement);
        if (!objects.Replace(id, geometry, false))
            throw new InvalidOperationException(Ui.Text("無法換色或換款，請確認面板及圖層已解鎖",
                "Cannot change the panel. Check that the object and layer are unlocked.",
                "パネルを変更できません。オブジェクトとレイヤのロックを確認してください。",
                "패널을 변경할 수 없습니다. 객체와 레이어의 잠금을 확인하세요."));

        var attributes = objects.FindId(id)?.Attributes;
        if (attributes?.Name?.StartsWith(PanelCatalog.WrapperPrefix, StringComparison.Ordinal) == true)
        {
            var updated = attributes.Duplicate();
            updated.Name = variant.Item.Name;
            objects.ModifyAttributes(id, updated, true);
        }
        if (selected)
            objects.Select(id);
        KeepBottom(bottom);
    }

    private double HeightMm(InstanceObject obj, PanelCatalog.Match match) =>
        ((PanelInsertion.FromBottom ? PanelInsertion.Bottom(obj) : match.Placement.M23) - PlanSymbols.ReferenceZ(_doc!, obj.Id)) *
        RhinoMath.UnitScale(_doc!.ModelUnitSystem, UnitSystem.Millimeters);

    private void ApplyCustomHeight()
    {
        if (!double.TryParse(_customHeight?.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var centimeters) ||
            !double.IsFinite(centimeters * 10))
        {
            ShowStatus(Ui.InvalidHeight);
            return;
        }
        Run(() => MoveTo(centimeters * 10));
    }

    /// <summary>With heights measured from the bottom, a panel of another size or orientation stays on its bottom edge.</summary>
    private void KeepBottom(double heightMm)
    {
        var (obj, match) = Current();
        if (PanelInsertion.FromBottom && Math.Abs(HeightMm(obj, match) - heightMm) > 0.001)
            MoveTo(heightMm);
    }

    private void Move(int direction)
    {
        var (obj, match) = Current();
        MoveTo(HeightMm(obj, match) + direction * match.Variant.Item.Placement.StepMm);
    }

    private void MoveTo(double heightMm)
    {
        var (obj, match) = Current();
        var delta = heightMm - HeightMm(obj, match);
        if (Math.Abs(delta) < 0.001)
            return;
        var offset = delta * RhinoMath.UnitScale(UnitSystem.Millimeters, _doc!.ModelUnitSystem);
        if (!double.IsFinite(offset))
            throw new InvalidOperationException(Ui.InvalidHeight);
        TransformObject(obj, Transform.Translation(0, 0, offset));
        var viewport = _doc.Views.ActiveView?.ActiveViewport;
        if (viewport is not null && !viewport.IsVisible(Current().Object.InsertionPoint))
        {
            var panels = _doc.Objects.GetObjectList(ObjectType.InstanceReference)
                .Where(panel => _catalog!.Identify(panel).HasValue);
            if (RhinoObject.GetTightBoundingBox(panels, out var bounds) && bounds.IsValid)
                viewport.ZoomBoundingBox(bounds);
        }
    }

    private void Orient(PanelOrientation orientation)
    {
        var (obj, match) = Current();
        var wasFaceUp90 = obj.Attributes.GetUserString(PanelPose.FaceUp90Key) == "1";
        if (PanelPose.Of(match.Placement, wasFaceUp90) == orientation)
            return;

        var bottom = HeightMm(obj, match);
        TransformObject(obj, PanelPose.Reorient(match.Placement, orientation, wasFaceUp90));
        var attributes = _doc!.Objects.FindId(_objectId).Attributes.Duplicate();
        if (orientation == PanelOrientation.FaceUp90)
            attributes.SetUserString(PanelPose.FaceUp90Key, "1");
        else
            attributes.DeleteUserString(PanelPose.FaceUp90Key);
        _doc.Objects.ModifyAttributes(_objectId, attributes, true);
        KeepBottom(bottom);
        if ((orientation == PanelOrientation.FaceUp90 || wasFaceUp90) &&
            _doc.Objects.FindId(_objectId) is InstanceObject oriented)
            PlanSymbols.KeepPosition(_doc, oriented);
    }

    private void TransformObject(InstanceObject obj, Transform transform)
    {
        // Objects.Transform ignores locks; IsLocked covers the object but not its layer.
        var locked = obj.IsLocked || _doc!.Layers[obj.Attributes.LayerIndex].IsLocked;
        var selected = obj.IsSelected(false) > 0;
        var newId = locked ? Guid.Empty : _doc!.Objects.Transform(obj.Id, transform, true);
        if (newId == Guid.Empty)
            throw new InvalidOperationException(Ui.Text("無法移動面板，請確認面板及圖層已解鎖",
                "Cannot move the panel. Check that the object and layer are unlocked.",
                "パネルを移動できません。オブジェクトとレイヤのロックを確認してください。",
                "패널을 이동할 수 없습니다. 객체와 레이어의 잠금을 확인하세요."));
        _objectId = newId;
        if (selected)
            _doc!.Objects.Select(newId);
    }

}
