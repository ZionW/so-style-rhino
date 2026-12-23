using System.Globalization;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace SOStyleRhino;

/// <summary>2D wiring symbols on the floor plan. Each one belongs to a panel and follows it.</summary>
internal static class PlanSymbols
{
    private const string PanelKey = "SO-STYLE.SymbolPanel";
    private const string AnchorKey = "SO-STYLE.SymbolAnchor";
    private const string BlockPrefix = "SO-STYLE_2D_";
    private const string LayerRoot = "2D水電圖示";
    private const double Radius = 75;
    internal static readonly string[] Kinds = ["110V", "220V", "專用迴路"];
    private static readonly System.Drawing.Color[] Colors =
        [System.Drawing.Color.FromArgb(200, 30, 30), System.Drawing.Color.FromArgb(20, 80, 200), System.Drawing.Color.FromArgb(170, 40, 160)];

    private static readonly HashSet<uint> Changed = [];
    private static readonly HashSet<Guid> Deleted = [];
    private static bool _working;

    /// <summary>Position on the plan in millimetres, so it survives a change of model units, and the direction in radians.</summary>
    private readonly record struct Frame(double X, double Y, double Angle)
    {
        internal static Frame Of(RhinoDoc doc, Transform t)
        {
            var mm = RhinoMath.UnitScale(doc.ModelUnitSystem, UnitSystem.Millimeters);
            // The block's Y axis points into the wall. A panel lying on the floor has no direction on the plan.
            var into = new Vector3d(t.M01, t.M11, 0);
            var angle = into.Length > 1e-6 * new Vector3d(t.M01, t.M11, t.M21).Length ? Math.Atan2(-into.X, into.Y) : 0;
            return new Frame(t.M03 * mm, t.M13 * mm, angle);
        }

        internal bool Near(Frame other) => Math.Abs(X - other.X) < 0.01 && Math.Abs(Y - other.Y) < 0.01 &&
            Math.Abs(Math.IEEERemainder(Angle - other.Angle, 2 * Math.PI)) < 1e-5;

        /// <summary>Where this frame ends up when it moves along with something going from one frame to another.</summary>
        internal Frame Moved(Frame from, Frame to)
        {
            var (sin, cos) = Math.SinCos(to.Angle - from.Angle);
            var (x, y) = (X - from.X, Y - from.Y);
            return new Frame(to.X + x * cos - y * sin, to.Y + x * sin + y * cos, Angle + to.Angle - from.Angle);
        }

        internal Transform ToTransform(RhinoDoc doc, double z = 0)
        {
            var unit = RhinoMath.UnitScale(UnitSystem.Millimeters, doc.ModelUnitSystem);
            return Transform.Translation(X * unit, Y * unit, z) * Transform.Rotation(Angle, Vector3d.ZAxis, Point3d.Origin);
        }
    }

    internal static void Start()
    {
        RhinoDoc.AddRhinoObject += (_, args) => Touch(args.TheObject);
        RhinoDoc.UndeleteRhinoObject += (_, args) => Touch(args.TheObject);
        RhinoDoc.ReplaceRhinoObject += (_, args) => Touch(args.NewRhinoObject, args.Document);
        RhinoDoc.DeleteRhinoObject += (_, args) =>
        {
            if (Touch(args.TheObject))
                Deleted.Add(args.ObjectId);
        };
        RhinoDoc.CloseDocument += (_, args) => Changed.Remove(args.DocumentSerialNumber);
        // Inside the command's undo record, so one Undo restores the panel and its symbol together.
        Rhino.Commands.Command.EndCommand += (_, args) =>
        {
            if (args.CommandEnglishName is not ("Undo" or "Redo") && args.Document is { } doc)
                Sync(doc);
        };
        // Gumball drags and Undo end up here.
        RhinoApp.Idle += (_, _) =>
        {
            if (Changed.Count == 0 || Rhino.Commands.Command.InCommand())
                return;
            foreach (var serial in Changed.ToArray())
            {
                if (RhinoDoc.FromRuntimeSerialNumber(serial) is not { } doc)
                {
                    Changed.Remove(serial);
                    continue;
                }
                if (doc.UndoActive || doc.RedoActive)
                    continue;
                var recording = doc.UndoRecordingEnabled;
                doc.UndoRecordingEnabled = false;
                try
                {
                    if (Sync(doc))
                        doc.Views.Redraw();
                }
                finally
                {
                    doc.UndoRecordingEnabled = recording;
                }
            }
        };
    }

    private static bool Touch(RhinoObject? obj, RhinoDoc? doc = null)
    {
        if (_working || obj is not InstanceObject || (doc ?? obj.Document) is not { } owner)
            return false;
        Changed.Add(owner.RuntimeSerialNumber);
        return true;
    }

    private static IEnumerable<InstanceObject> Blocks(RhinoDoc doc) =>
        doc.Objects.GetObjectList(new ObjectEnumeratorSettings
            { HiddenObjects = true, LockedObjects = true, ObjectTypeFilter = ObjectType.InstanceReference }).OfType<InstanceObject>();

    private static Guid PanelOf(RhinoObject symbol) =>
        Guid.TryParse(symbol.Attributes.GetUserString(PanelKey), out var id) ? id : Guid.Empty;

    private static InstanceObject? Find(RhinoDoc doc, Guid panel) => Blocks(doc).FirstOrDefault(o => PanelOf(o) == panel);

    /// <summary>The index in <see cref="Kinds"/>, or -1 without a symbol.</summary>
    internal static int KindOf(RhinoDoc doc, Guid panel) =>
        Find(doc, panel) is { } symbol ? Array.IndexOf(Kinds, symbol.InstanceDefinition.Name[BlockPrefix.Length..]) : -1;

    internal static void Set(RhinoDoc doc, InstanceObject panel, int kind)
    {
        Work(() =>
        {
            var symbol = Find(doc, panel.Id);
            if (kind < 0)
            {
                if (symbol is not null)
                    doc.Objects.Delete(symbol, true, true);
                return;
            }
            var layer = LayerFor(doc, kind);
            var definition = DefinitionFor(doc, kind, layer);
            if (symbol is null)
            {
                var frame = Frame.Of(doc, panel.InstanceXform);
                var attributes = new ObjectAttributes { LayerIndex = layer, Name = Kinds[kind] };
                Link(attributes, panel.Id, frame, frame);
                if (doc.Objects.AddInstanceObject(definition, frame.ToTransform(doc), attributes) == Guid.Empty)
                    throw new InvalidOperationException(Ui.Text("無法加入水電圖示", "Could not add the wiring symbol",
                        "配線記号を追加できません", "배선 기호를 추가할 수 없습니다"));
                return;
            }
            var id = symbol.Id;
            var updated = symbol.Attributes.Duplicate();
            updated.LayerIndex = layer;
            updated.Name = Kinds[kind];
            var geometry = new InstanceReferenceGeometry(doc.InstanceDefinitions[definition].Id, symbol.InstanceXform);
            if (!doc.Objects.Replace(id, geometry, true) || !doc.Objects.ModifyAttributes(id, updated, true))
                throw new InvalidOperationException(Ui.Text("無法更改水電圖示", "Could not change the wiring symbol",
                    "配線記号を変更できません", "배선 기호를 변경할 수 없습니다"));
        });
    }

    /// <summary>Moves symbols after their panels. A symbol that was moved by hand keeps its new offset.</summary>
    internal static bool Sync(RhinoDoc doc)
    {
        if (!Changed.Remove(doc.RuntimeSerialNumber))
            return false;
        var acted = false;
        Work(() =>
        {
            var blocks = Blocks(doc).ToList();
            var symbols = blocks.Where(o => PanelOf(o) != Guid.Empty).ToList();
            var strays = new List<(InstanceObject Symbol, Frame Panel, Frame Own)>();
            var taken = new HashSet<Guid>();
            foreach (var group in symbols.GroupBy(PanelOf))
            {
                var panel = blocks.FirstOrDefault(o => o.Id == group.Key);
                if (panel is null && Deleted.Contains(group.Key))
                {
                    foreach (var symbol in group)
                        acted |= doc.Objects.Delete(symbol, true, true);
                    continue;
                }
                // After a copy two symbols name the same panel; the one still in its place is the original.
                var linked = group.Select(s => (Symbol: s, Anchor: Anchor(s), Own: Frame.Of(doc, s.InstanceXform)))
                    .OrderBy(s => s.Anchor.Own.Near(s.Own) ? 0 : 1).ToList();
                foreach (var (symbol, anchor, own) in linked)
                {
                    if (panel is null || !taken.Add(panel.Id))
                    {
                        strays.Add((symbol, anchor.Panel, anchor.Own));
                        continue;
                    }
                    var now = Frame.Of(doc, panel.InstanceXform);
                    var still = anchor.Own.Near(own);
                    if (still && anchor.Panel.Near(now))
                        continue;
                    var target = still ? own.Moved(anchor.Panel, now) : own;
                    if (still)
                        doc.Objects.Transform(symbol.Id, target.ToTransform(doc) * Inverse(own.ToTransform(doc)), true);
                    Relink(doc, symbol.Id, panel.Id, now, target);
                    acted = true;
                }
            }
            // A symbol copied or pasted together with its panel belongs to the new panel.
            foreach (var (symbol, panelAnchor, ownAnchor) in strays)
            {
                var own = Frame.Of(doc, symbol.InstanceXform);
                var owner = blocks.FirstOrDefault(o => PanelOf(o) == Guid.Empty && !taken.Contains(o.Id) &&
                    ownAnchor.Moved(panelAnchor, Frame.Of(doc, o.InstanceXform)).Near(own));
                if (owner is not null)
                    taken.Add(owner.Id);
                Relink(doc, symbol.Id, owner?.Id, owner is null ? default : Frame.Of(doc, owner.InstanceXform), own);
                acted = true;
            }
            Deleted.Clear();
        });
        return acted;
    }

    private static void Work(Action action)
    {
        _working = true;
        try
        {
            action();
        }
        finally
        {
            _working = false;
        }
    }

    private static Transform Inverse(Transform t) => t.TryGetInverse(out var inverse) ? inverse : Transform.Identity;

    private static void Relink(RhinoDoc doc, Guid symbol, Guid? panel, Frame panelFrame, Frame own)
    {
        if (doc.Objects.FindId(symbol)?.Attributes.Duplicate() is not { } attributes)
            return;
        if (panel is { } id)
            Link(attributes, id, panelFrame, own);
        else
        {
            attributes.DeleteUserString(PanelKey);
            attributes.DeleteUserString(AnchorKey);
        }
        doc.Objects.ModifyAttributes(symbol, attributes, true);
    }

    private static void Link(ObjectAttributes attributes, Guid panel, Frame panelFrame, Frame own)
    {
        attributes.SetUserString(PanelKey, panel.ToString());
        attributes.SetUserString(AnchorKey, string.Join(' ', new[]
            { panelFrame.X, panelFrame.Y, panelFrame.Angle, own.X, own.Y, own.Angle }
            .Select(v => v.ToString("R", CultureInfo.InvariantCulture))));
    }

    private static (Frame Panel, Frame Own) Anchor(RhinoObject symbol)
    {
        var values = (symbol.Attributes.GetUserString(AnchorKey) ?? "").Split(' ')
            .Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN).ToArray();
        return values.Length == 6
            ? (new Frame(values[0], values[1], values[2]), new Frame(values[3], values[4], values[5])) : default;
    }

    private static int LayerFor(RhinoDoc doc, int kind)
    {
        int Get(string path, string name, Guid parent, System.Drawing.Color color)
        {
            var index = doc.Layers.FindByFullPath(path, RhinoMath.UnsetIntIndex);
            return index != RhinoMath.UnsetIntIndex ? index
                : doc.Layers.Add(new Layer { Name = name, ParentLayerId = parent, Color = color });
        }
        var root = Get(LayerRoot, LayerRoot, Guid.Empty, System.Drawing.Color.Black);
        return Get($"{LayerRoot}::{Kinds[kind]}", Kinds[kind], doc.Layers[root].Id, Colors[kind]);
    }

    /// <summary>A block kept by name: a symbol the user redraws in the model stays as redrawn.</summary>
    private static int DefinitionFor(RhinoDoc doc, int kind, int layer)
    {
        var name = BlockPrefix + Kinds[kind];
        if (doc.InstanceDefinitions.Find(name) is { } existing)
            return existing.Index;

        var center = new Point3d(0, -Radius, 0);
        var curves = new List<Curve> { new ArcCurve(new Circle(center, Radius)) };
        void Line(double x0, double y0, double x1, double y1) => curves.Add(new LineCurve(new Point3d(x0, y0, 0), new Point3d(x1, y1, 0)));
        if (kind == 2)
        {
            Line(0, 0, -Radius * 0.866, -Radius * 1.5);
            Line(-Radius * 0.866, -Radius * 1.5, Radius * 0.866, -Radius * 1.5);
            Line(Radius * 0.866, -Radius * 1.5, 0, 0);
        }
        else
        {
            foreach (var x in kind == 0 ? new[] { -20.0, 20 } : [-32, 0, 32])
            {
                var half = Math.Sqrt(Radius * Radius - x * x);
                Line(x, -Radius - half, x, -Radius + half);
            }
        }

        var unit = RhinoMath.UnitScale(UnitSystem.Millimeters, doc.ModelUnitSystem);
        var geometry = new List<GeometryBase>(curves);
        var label = new TextEntity
        {
            Plane = new Plane(new Point3d(0, -Radius * 2 - 45, 0), Vector3d.ZAxis),
            PlainText = kind == 2 ? "專用" : Kinds[kind],
            Justification = TextJustification.MiddleCenter,
            DimensionScale = 1,
            TextHeight = 50,
            DrawForward = true
        };
        geometry.Add(label);
        foreach (var item in geometry)
            item.Transform(Transform.Scale(Point3d.Origin, unit));
        label.TextHeight = 50 * unit;
        var attributes = new ObjectAttributes
            { LayerIndex = layer, ColorSource = ObjectColorSource.ColorFromParent, PlotColorSource = ObjectPlotColorSource.PlotColorFromParent };
        return doc.InstanceDefinitions.Add(name, "", Point3d.Origin, geometry, Enumerable.Repeat(attributes, geometry.Count));
    }
}
