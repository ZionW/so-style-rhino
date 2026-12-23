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
    private const string ShowHeightKey = "SO-STYLE.ShowSymbolHeight";
    private const string HeightSymbolKey = "SO-STYLE.HeightSymbol";
    private const string LegacyDedicatedKind = "專用迴路";
    private const double Radius = 75;
    internal static readonly string[] Kinds = ["110V", "220V", "110V專迴", "220V專迴"];
    private static readonly System.Drawing.Color[] Colors =
        [System.Drawing.Color.FromArgb(200, 30, 30), System.Drawing.Color.FromArgb(20, 80, 200),
            System.Drawing.Color.FromArgb(170, 40, 160), System.Drawing.Color.FromArgb(65, 65, 180)];

    private sealed class PendingChanges
    {
        internal readonly HashSet<Guid> Deleted = [];
        internal readonly HashSet<Guid> Added = [];
        internal readonly Dictionary<Guid, Frame> Before = [];
        internal readonly List<PartialCopy> Copies = [];
    }

    private readonly record struct PartialCopy(Guid Source, Guid Companion, Transform Transform);
    private static readonly Dictionary<uint, PendingChanges> Changed = [];
    private static bool _working;
    internal static event Action<RhinoDoc>? Synchronized;

    /// <summary>Position in millimetres and plan direction in radians.</summary>
    private readonly record struct Frame(double X, double Y, double Z, double Angle)
    {
        internal static Frame Of(RhinoDoc doc, Transform t)
        {
            var mm = RhinoMath.UnitScale(doc.ModelUnitSystem, UnitSystem.Millimeters);
            // Upright panels follow the wall direction. Face-up panels retain the yaw of their right axis.
            var into = new Vector3d(t.M01, t.M11, 0);
            var angle = into.Length > 1e-6 * new Vector3d(t.M01, t.M11, t.M21).Length
                ? Math.Atan2(-into.X, into.Y) : Math.Atan2(t.M10, t.M00);
            return new Frame(t.M03 * mm, t.M13 * mm, t.M23 * mm, angle);
        }

        internal bool Near(Frame other) => NearOnPlan(other) && Math.Abs(Z - other.Z) < 0.01;

        internal bool NearOnPlan(Frame other) => Math.Abs(X - other.X) < 0.01 && Math.Abs(Y - other.Y) < 0.01 &&
            Math.Abs(Math.IEEERemainder(Angle - other.Angle, 2 * Math.PI)) < 1e-5;

        /// <summary>Where this frame ends up when it moves along with something going from one frame to another.</summary>
        internal Frame Moved(Frame from, Frame to)
        {
            var (sin, cos) = Math.SinCos(to.Angle - from.Angle);
            var (x, y) = (X - from.X, Y - from.Y);
            return new Frame(to.X + x * cos - y * sin, to.Y + x * sin + y * cos,
                Z + to.Z - from.Z, Angle + to.Angle - from.Angle);
        }

        internal Transform ToTransform(RhinoDoc doc)
        {
            var unit = RhinoMath.UnitScale(UnitSystem.Millimeters, doc.ModelUnitSystem);
            return Transform.Translation(X * unit, Y * unit, Z * unit) * Transform.Rotation(Angle, Vector3d.ZAxis, Point3d.Origin);
        }
    }

    internal static void Start()
    {
        RhinoDoc.AddRhinoObject += (_, args) => Touch(args.TheObject)?.Added.Add(args.TheObject.Id);
        RhinoDoc.UndeleteRhinoObject += (_, args) => Touch(args.TheObject);
        RhinoDoc.BeforeTransformObjects += (_, args) =>
        {
            if (args.ObjectsWillBeCopied)
                RememberPartialCopies(args.Objects.OfType<InstanceObject>(), args.Transform);
            else
                foreach (var obj in args.Objects)
                    Touch(obj, rememberPosition: true);
        };
        RhinoDoc.ReplaceRhinoObject += (_, args) => Touch(args.OldRhinoObject, args.Document, rememberPosition: true);
        RhinoDoc.DeleteRhinoObject += (_, args) =>
        {
            Touch(args.TheObject, rememberPosition: true)?.Deleted.Add(args.ObjectId);
        };
        RhinoDoc.CloseDocument += (_, args) => Changed.Remove(args.DocumentSerialNumber);
        RhinoDoc.EndOpenDocument += (_, args) => Changed.TryAdd(args.DocumentSerialNumber, new PendingChanges());
        foreach (var doc in RhinoDoc.OpenDocuments())
            Changed.TryAdd(doc.RuntimeSerialNumber, new PendingChanges());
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
            foreach (var serial in Changed.Keys.ToArray())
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

    private static void RememberPartialCopies(IEnumerable<InstanceObject> objects, Transform transform)
    {
        if (_working)
            return;
        foreach (var sourceDocument in objects.Where(o => o.Document is not null).GroupBy(o => o.Document))
        {
            var doc = sourceDocument.Key!;
            var sources = sourceDocument.ToArray();
            var selected = sources.Select(o => o.Id).ToHashSet();
            var symbols = Blocks(doc).Where(o => PanelOf(o) != Guid.Empty).ToLookup(PanelOf);
            foreach (var source in sources)
            {
                var companion = RelatedPanel(doc, source) ?? symbols[source.Id].FirstOrDefault();
                if (companion is not null && !selected.Contains(companion.Id))
                    Touch(source, doc)?.Copies.Add(new PartialCopy(source.Id, companion.Id, transform));
            }
        }
    }

    private static bool CompletePartialCopies(RhinoDoc doc, PendingChanges pending)
    {
        var changed = false;
        foreach (var copy in pending.Copies)
        {
            if (doc.Objects.FindId(copy.Source) is not InstanceObject source ||
                doc.Objects.FindId(copy.Companion) is not InstanceObject companion)
                continue;
            var expected = Frame.Of(doc, copy.Transform * source.InstanceXform);
            var added = pending.Added.Select(id => doc.Objects.FindId(id)).OfType<InstanceObject>()
                .FirstOrDefault(obj => obj.InstanceDefinition.Id == source.InstanceDefinition.Id && PanelOf(obj) == PanelOf(source) &&
                    Frame.Of(doc, obj.InstanceXform).Near(expected));
            if (added is null)
                continue;

            var companionTransform = copy.Transform * companion.InstanceXform;
            var companionFrame = Frame.Of(doc, companionTransform);
            // Rhino can report the parts of a group in separate transform events.
            var other = pending.Added.Select(id => doc.Objects.FindId(id)).OfType<InstanceObject>()
                .FirstOrDefault(obj => obj.Id != added.Id && obj.InstanceDefinition.Id == companion.InstanceDefinition.Id &&
                    PanelOf(obj) == PanelOf(companion) && Frame.Of(doc, obj.InstanceXform).Near(companionFrame));
            if (other is null)
            {
                var attributes = companion.Attributes.Duplicate();
                attributes.RemoveFromAllGroups();
                var otherId = doc.Objects.AddInstanceObject(companion.InstanceDefinition.Index, companionTransform, attributes);
                if (otherId == Guid.Empty || doc.Objects.FindId(otherId) is not InstanceObject created)
                    continue;
                other = created;
            }

            var (panel, symbol) = PanelOf(source) == Guid.Empty ? (added, other) : (other, added);
            Relink(doc, symbol.Id, panel.Id, Frame.Of(doc, panel.InstanceXform), Frame.Of(doc, symbol.InstanceXform));
            EnsurePairGroup(doc, panel.Id, symbol.Id);
            pending.Added.Remove(added.Id);
            pending.Added.Remove(other.Id);
            changed = true;
        }
        return changed;
    }

    private static PendingChanges? Touch(RhinoObject? obj, RhinoDoc? doc = null, bool rememberPosition = false)
    {
        if (_working || obj is not InstanceObject instance || (doc ?? obj.Document) is not { } owner)
            return null;
        if (!Changed.TryGetValue(owner.RuntimeSerialNumber, out var pending))
            Changed.Add(owner.RuntimeSerialNumber, pending = new PendingChanges());
        if (rememberPosition)
            pending.Before.TryAdd(instance.Id, Frame.Of(owner, instance.InstanceXform));
        return pending;
    }

    private static IEnumerable<InstanceObject> Blocks(RhinoDoc doc) =>
        doc.Objects.GetObjectList(new ObjectEnumeratorSettings
            { HiddenObjects = true, LockedObjects = true, ObjectTypeFilter = ObjectType.InstanceReference }).OfType<InstanceObject>();

    private static Guid PanelOf(RhinoObject symbol) =>
        Guid.TryParse(symbol.Attributes.GetUserString(PanelKey), out var id) ? id : Guid.Empty;

    private static InstanceObject? Find(RhinoDoc doc, Guid panel) => Blocks(doc).FirstOrDefault(o => PanelOf(o) == panel);

    internal static double ReferenceZ(RhinoDoc doc, Guid panel) => Find(doc, panel)?.InsertionPoint.Z ?? 0;

    internal static void KeepPosition(RhinoDoc doc, InstanceObject panel)
    {
        if (Find(doc, panel.Id) is { } symbol)
            Relink(doc, symbol.Id, panel.Id, Frame.Of(doc, panel.InstanceXform), Frame.Of(doc, symbol.InstanceXform));
    }

    internal static InstanceObject? RelatedPanel(RhinoDoc doc, InstanceObject symbol) =>
        PanelOf(symbol) is var id && id != Guid.Empty ? doc.Objects.FindId(id) as InstanceObject : null;

    internal static bool ShowHeight(RhinoDoc doc) => doc.Strings.GetValue(ShowHeightKey) == "1";

    internal static void SetShowHeight(RhinoDoc doc, bool show)
    {
        if (show == ShowHeight(doc))
            return;
        var undo = doc.BeginUndoRecord(Ui.ShowSymbolHeight);
        try
        {
            doc.Strings.SetString(ShowHeightKey, show ? "1" : "0");
            Work(() => UpdateHeightLabels(doc));
            doc.Views.Redraw();
        }
        finally
        {
            if (undo != 0)
                doc.EndUndoRecord(undo);
        }
    }

    /// <summary>The index in <see cref="Kinds"/>, or -1 without a symbol.</summary>
    internal static int KindOf(RhinoDoc doc, Guid panel) =>
        Find(doc, panel) is { } symbol && symbol.InstanceDefinition.Name is { } name &&
        name.StartsWith(BlockPrefix, StringComparison.Ordinal) ? KindIndex(name[BlockPrefix.Length..]) : -1;

    internal static int KindIndex(string? kind) => Array.IndexOf(Kinds, kind == LegacyDedicatedKind ? "110V專迴" : kind);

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
                var own = frame with { Z = 0 };
                Link(attributes, panel.Id, frame, own);
                var added = doc.Objects.AddInstanceObject(definition, own.ToTransform(doc), attributes);
                if (added == Guid.Empty)
                    throw new InvalidOperationException(Ui.Text("無法加入水電圖示", "Could not add the wiring symbol",
                        "配線記号を追加できません", "배선 기호를 추가할 수 없습니다"));
                EnsurePairGroup(doc, panel.Id, added);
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
            EnsurePairGroup(doc, panel.Id, id);
        });
        Work(() => UpdateHeightLabels(doc));
    }

    /// <summary>Moves symbols after their panels. A symbol that was moved by hand keeps its new offset.</summary>
    internal static bool Sync(RhinoDoc doc)
    {
        if (!Changed.Remove(doc.RuntimeSerialNumber, out var pending))
            return false;
        var acted = false;
        Work(() =>
        {
            acted |= CompletePartialCopies(doc, pending);
            var blocks = Blocks(doc).ToList();
            var symbols = blocks.Where(o => PanelOf(o) != Guid.Empty).ToList();
            var strays = new List<(InstanceObject Symbol, Frame Panel, Frame Own, bool Legacy)>();
            var taken = new HashSet<Guid>();
            foreach (var group in symbols.GroupBy(PanelOf))
            {
                var panel = blocks.FirstOrDefault(o => o.Id == group.Key);
                if (panel is null && pending.Deleted.Contains(group.Key))
                {
                    foreach (var symbol in group)
                        acted |= doc.Objects.Delete(symbol, true, true);
                    continue;
                }
                // After a copy two symbols name the same panel; the one still in its place is the original.
                var linked = group.Select(s => (Symbol: s, Anchor: Anchor(s), Own: Frame.Of(doc, s.InstanceXform)))
                    .OrderByDescending(s => panel is not null && ShareGroup(panel, s.Symbol))
                    .ThenBy(s => (s.Anchor.Legacy ? s.Anchor.Own.NearOnPlan(s.Own) : s.Anchor.Own.Near(s.Own)) ? 0 : 1).ToList();
                foreach (var (symbol, anchor, own) in linked)
                {
                    if (panel is null || !taken.Add(panel.Id))
                    {
                        strays.Add((symbol, anchor.Panel, anchor.Own, anchor.Legacy));
                        continue;
                    }
                    var now = Frame.Of(doc, panel.InstanceXform);
                    var panelAnchor = anchor.Panel;
                    var ownAnchor = anchor.Own;
                    if (anchor.Legacy)
                    {
                        panelAnchor = panelAnchor with { Z = pending.Before.GetValueOrDefault(panel.Id, now).Z };
                        ownAnchor = ownAnchor with { Z = pending.Before.GetValueOrDefault(symbol.Id, own).Z };
                    }
                    var still = ownAnchor.Near(own);
                    var panelMoved = !panelAnchor.Near(now);
                    acted |= EnsurePairGroup(doc, panel.Id, symbol.Id);
                    if (still && !panelMoved && !anchor.Legacy)
                        continue;
                    // The symbol follows the panel on plan and provides an independent elevation reference.
                    var target = still && panelMoved ? own.Moved(panelAnchor, now) with { Z = own.Z } : own;
                    var symbolId = symbol.Id;
                    if (!target.Near(own))
                    {
                        symbolId = doc.Objects.Transform(symbolId,
                            target.ToTransform(doc) * Inverse(own.ToTransform(doc)), true);
                        if (symbolId == Guid.Empty)
                            continue;
                    }
                    Relink(doc, symbolId, panel.Id, now, target);
                    acted = true;
                }
            }
            // A symbol copied or pasted together with its panel belongs to the new panel.
            foreach (var (symbol, panelAnchor, ownAnchor, legacy) in strays)
            {
                var own = Frame.Of(doc, symbol.InstanceXform);
                var candidates = blocks.Where(o => PanelOf(o) == Guid.Empty && !taken.Contains(o.Id));
                var owner = candidates.FirstOrDefault(o => ShareGroup(o, symbol)) ?? candidates.FirstOrDefault(o =>
                {
                    var target = ownAnchor.Moved(panelAnchor, Frame.Of(doc, o.InstanceXform));
                    return legacy ? target.NearOnPlan(own) : target.Near(own);
                });
                if (owner is not null)
                {
                    taken.Add(owner.Id);
                    EnsurePairGroup(doc, owner.Id, symbol.Id);
                }
                Relink(doc, symbol.Id, owner?.Id, owner is null ? default : Frame.Of(doc, owner.InstanceXform), own);
                acted = true;
            }
            acted |= UpdateHeightLabels(doc);
        });
        if (acted)
            Synchronized?.Invoke(doc);
        return acted;
    }

    private static bool ShareGroup(RhinoObject first, RhinoObject second) =>
        (first.Attributes.GetGroupList() ?? []).Intersect(second.Attributes.GetGroupList() ?? []).Any();

    private static bool EnsurePairGroup(RhinoDoc doc, Guid panelId, Guid symbolId)
    {
        if (doc.Objects.FindId(panelId) is not { } panel || doc.Objects.FindId(symbolId) is not { } symbol ||
            ShareGroup(panel, symbol))
            return false;
        return doc.Groups.Add(new[] { panelId, symbolId }) >= 0;
    }

    private static bool UpdateHeightLabels(RhinoDoc doc)
    {
        var recording = Rhino.ApplicationSettings.HistorySettings.RecordingEnabled;
        try
        {
            if (recording)
                Rhino.ApplicationSettings.HistorySettings.RecordingEnabled = false;
            return RefreshHeightLabels(doc);
        }
        finally
        {
            if (recording)
                Rhino.ApplicationSettings.HistorySettings.RecordingEnabled = true;
        }
    }

    private static bool RefreshHeightLabels(RhinoDoc doc)
    {
        var heightLabels = doc.Objects.GetObjectList(new ObjectEnumeratorSettings
        {
            HiddenObjects = true, LockedObjects = true, ObjectTypeFilter = ObjectType.Annotation
        }).Where(o => o.Attributes.GetUserString(HeightSymbolKey) is not null)
            .ToLookup(o => o.Attributes.GetUserString(HeightSymbolKey));
        var show = ShowHeight(doc);
        var kept = new HashSet<Guid>();
        var changed = false;
        if (show)
        {
            var millimeters = RhinoMath.UnitScale(doc.ModelUnitSystem, UnitSystem.Millimeters);
            foreach (var symbol in Blocks(doc))
            {
                if (symbol.IsHidden || RelatedPanel(doc, symbol) is not { } panel ||
                    !RhinoObject.GetTightBoundingBox([panel], out var bounds))
                    continue;
                var key = symbol.Id.ToString();
                var current = heightLabels[key].FirstOrDefault();
                var unit = 1 / millimeters;
                var placement = Frame.Of(doc, symbol.InstanceXform).ToTransform(doc);
                var plane = new Plane(new Point3d(0, -(Radius * 2 + 110) * unit, 0), Vector3d.ZAxis);
                plane.Transform(placement);
                var text = Ui.Height((bounds.Min.Z - symbol.InsertionPoint.Z) * millimeters);
                var layer = symbol.Attributes.LayerIndex;
                if (current?.Geometry is TextEntity old && old.PlainText == text &&
                    old.Plane.Origin.DistanceTo(plane.Origin) < 0.001 * unit &&
                    (old.Plane.XAxis - plane.XAxis).Length < 1e-5 &&
                    Math.Abs(old.TextHeight - 45 * unit) < 0.001 * unit &&
                    current.Attributes.LayerIndex == layer)
                {
                    kept.Add(current.Id);
                    continue;
                }

                using var label = new TextEntity
                {
                    Plane = plane, PlainText = text, TextHeight = 45 * unit, DimensionScale = 1,
                    Justification = TextJustification.MiddleCenter, DrawForward = true
                };
                if (current is not null)
                {
                    kept.Add(current.Id);
                    if (doc.Objects.Replace(current.Id, label))
                    {
                        changed = true;
                        if (current.Attributes.LayerIndex != layer && doc.Objects.FindId(current.Id) is { } replacement)
                        {
                            var updated = replacement.Attributes.Duplicate();
                            updated.LayerIndex = layer;
                            doc.Objects.ModifyAttributes(current.Id, updated, true);
                        }
                    }
                    continue;
                }
                var attributes = new ObjectAttributes { LayerIndex = layer, Name = Ui.HeightLabel };
                attributes.SetUserString(HeightSymbolKey, key);
                var id = doc.Objects.AddText(label, attributes);
                if (id != Guid.Empty)
                {
                    kept.Add(id);
                    changed = true;
                }
            }
        }
        foreach (var label in heightLabels.SelectMany(group => group))
            if (!kept.Contains(label.Id))
                changed |= doc.Objects.Delete(label, true, true);
        return changed;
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
            { panelFrame.X, panelFrame.Y, panelFrame.Z, panelFrame.Angle, own.X, own.Y, own.Z, own.Angle }
            .Select(v => v.ToString("R", CultureInfo.InvariantCulture))));
    }

    private static (Frame Panel, Frame Own, bool Legacy) Anchor(RhinoObject symbol)
    {
        var values = (symbol.Attributes.GetUserString(AnchorKey) ?? "").Split(' ')
            .Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN).ToArray();
        return values switch
        {
            [var px, var py, var pz, var pa, var x, var y, var z, var a] =>
                (new Frame(px, py, pz, pa), new Frame(x, y, z, a), false),
            [var px, var py, var pa, var x, var y, var a] =>
                (new Frame(px, py, 0, pa), new Frame(x, y, 0, a), true),
            _ => default
        };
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
        if (kind >= 2)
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
            PlainText = Kinds[kind],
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
