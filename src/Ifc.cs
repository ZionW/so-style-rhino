using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rhino;
using Rhino.Commands;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.UI;

namespace SOStyleRhino;

/// <summary>The "ifc" part of item.json. A variant's own values override the item's.</summary>
internal sealed class LibraryIfc
{
    internal const string DefaultClass = "IfcBuildingElementProxy";
    internal const string ManufacturerSet = "Pset_ManufacturerTypeInformation";

    public string? Class { get; init; }
    public string? PredefinedType { get; init; }
    public Dictionary<string, Dictionary<string, JsonElement>>? Properties { get; init; }

    /// <summary>Supported IFC4 classes, their Chinese label, and the predefined types the schema allows.</summary>
    internal static readonly Dictionary<string, (string Label, string[] Types)> Classes = new()
    {
        [DefaultClass] = ("一般元件", ["NOTDEFINED", "COMPLEX", "ELEMENT", "PARTIAL"]),
        ["IfcSwitchingDevice"] = ("開關", ["NOTDEFINED", "TOGGLESWITCH", "DIMMERSWITCH", "MOMENTARYSWITCH", "SELECTORSWITCH", "KEYPAD", "EMERGENCYSTOP", "CONTACTOR", "STARTER", "SWITCHDISCONNECTOR"]),
        ["IfcOutlet"] = ("插座", ["NOTDEFINED", "POWEROUTLET", "DATAOUTLET", "TELEPHONEOUTLET", "COMMUNICATIONSOUTLET", "AUDIOVISUALOUTLET"]),
        ["IfcLightFixture"] = ("燈具", ["NOTDEFINED", "POINTSOURCE", "DIRECTIONSOURCE", "SECURITYLIGHTING"]),
        ["IfcFurniture"] = ("家具", ["NOTDEFINED", "CHAIR", "TABLE", "DESK", "BED", "FILECABINET", "SHELF", "SOFA"]),
        ["IfcSanitaryTerminal"] = ("衛浴設備", ["NOTDEFINED", "BATH", "BIDET", "CISTERN", "SHOWER", "SINK", "SANITARYFOUNTAIN", "TOILETPAN", "URINAL", "WASHHANDBASIN", "WCSEAT"]),
        ["IfcElectricAppliance"] = ("電器", ["NOTDEFINED", "DISHWASHER", "ELECTRICCOOKER", "FREESTANDINGELECTRICHEATER", "FREESTANDINGFAN", "FREESTANDINGWATERHEATER", "FREESTANDINGWATERCOOLER", "FREEZER", "FRIDGE_FREEZER", "HANDDRYER", "KITCHENMACHINE", "MICROWAVE", "PHOTOCOPIER", "REFRIGERATOR", "TUMBLEDRYER", "VENDINGMACHINE", "WASHINGMACHINE"]),
        ["IfcAirTerminal"] = ("風口", ["NOTDEFINED", "DIFFUSER", "GRILLE", "LOUVRE", "REGISTER"]),
        ["IfcAudioVisualAppliance"] = ("影音設備", ["NOTDEFINED", "AMPLIFIER", "CAMERA", "DISPLAY", "MICROPHONE", "PLAYER", "PROJECTOR", "RECEIVER", "SPEAKER", "SWITCHER", "TELEPHONE", "TUNER"]),
        ["IfcCommunicationsAppliance"] = ("通訊設備", ["NOTDEFINED", "ANTENNA", "COMPUTER", "FAX", "GATEWAY", "MODEM", "NETWORKAPPLIANCE", "NETWORKBRIDGE", "NETWORKHUB", "PRINTER", "REPEATER", "ROUTER", "SCANNER"]),
        ["IfcSensor"] = ("感測器", ["NOTDEFINED", "COSENSOR", "CO2SENSOR", "CONTACTSENSOR", "FIRESENSOR", "GASSENSOR", "HEATSENSOR", "HUMIDITYSENSOR", "LIGHTSENSOR", "MOVEMENTSENSOR", "SMOKESENSOR", "SOUNDSENSOR", "TEMPERATURESENSOR"]),
        ["IfcAlarm"] = ("警報", ["NOTDEFINED", "BELL", "BREAKGLASSBUTTON", "LIGHT", "MANUALPULLBOX", "SIREN", "WHISTLE"]),
        ["IfcFireSuppressionTerminal"] = ("消防設備", ["NOTDEFINED", "BREECHINGINLET", "FIREHYDRANT", "HOSEREEL", "SPRINKLER", "SPRINKLERDEFLECTOR"]),
        ["IfcJunctionBox"] = ("接線盒", ["NOTDEFINED", "DATA", "POWER"])
    };

    internal static (string Class, string Type) ClassOf(LibraryItem item, LibraryVariant variant)
    {
        var name = variant.Ifc?.Class ?? item.Ifc?.Class ?? DefaultClass;
        // The item's predefined type belongs to the item's class, so a variant with another class does not inherit it.
        var inherited = variant.Ifc?.Class is null || variant.Ifc.Class == item.Ifc?.Class ? item.Ifc?.PredefinedType : null;
        return (name, variant.Ifc?.PredefinedType ?? inherited ?? "NOTDEFINED");
    }

    internal static void Validate(LibraryItem item, LibraryVariant variant)
    {
        var (name, type) = ClassOf(item, variant);
        if (!Classes.TryGetValue(name, out var known))
            throw new InvalidDataException($"{variant.Id}: unsupported ifc class {name}");
        if (!known.Types.Contains(type))
            throw new InvalidDataException($"{variant.Id}: {name} has no predefined_type {type}");
        foreach (var set in new[] { item.Ifc, variant.Ifc }.SelectMany(i => i?.Properties?.AsEnumerable() ?? []))
            if (string.IsNullOrWhiteSpace(set.Key) || set.Value is null || set.Value.Any(p => string.IsNullOrWhiteSpace(p.Key) ||
                p.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)))
                throw new InvalidDataException($"{variant.Id}: ifc properties must be text, numbers or true/false");
    }

    /// <summary>Property sets as STEP values: the library's own data, then the item's, then the variant's.</summary>
    internal static Dictionary<string, Dictionary<string, string>> PropertiesOf(LibraryItem item, LibraryVariant variant)
    {
        var result = new Dictionary<string, Dictionary<string, string>>();
        void Set(string set, string name, string value)
        {
            if (!result.TryGetValue(set, out var values))
                result[set] = values = [];
            values[name] = value;
        }

        for (var i = 0; i < item.Options.Length; i++)
            Set("SO-STYLE_Library", item.Options[i], Step.Typed("IFCLABEL", variant.Values[i]));
        if (item.Category is { Length: > 0 })
            Set("SO-STYLE_Library", "Category", Step.Typed("IFCLABEL", item.Category));
        if (variant.SizeMm is { } size)
            foreach (var (name, value) in new[] { ("Width", size[0]), ("Depth", size[1]), ("Height", size[2]) })
                Set("SO-STYLE_Library", name, $"IFCLENGTHMEASURE({Step.Real(value)})");
        if (variant.ModelNo is { Length: > 0 })
            Set(ManufacturerSet, "ModelReference", Step.Typed("IFCLABEL", variant.ModelNo));
        foreach (var set in new[] { item.Ifc, variant.Ifc }.SelectMany(i => i?.Properties?.AsEnumerable() ?? []))
            foreach (var (name, value) in set.Value)
                Set(set.Key, name, value.ValueKind switch
                {
                    JsonValueKind.Number => $"IFCREAL({Step.Real(value.GetDouble())})",
                    JsonValueKind.True => "IFCBOOLEAN(.T.)",
                    JsonValueKind.False => "IFCBOOLEAN(.F.)",
                    _ => Step.Typed("IFCLABEL", value.GetString()!)
                });
        return result;
    }
}

/// <summary>STEP physical file (ISO 10303-21) encoding.</summary>
internal static class Step
{
    internal static string Real(double value) => value.ToString("0.0########", CultureInfo.InvariantCulture);

    internal static string Typed(string type, string value) => $"{type}({Text(value)})";

    internal static string Text(string value)
    {
        var result = new StringBuilder("'");
        foreach (var rune in value.EnumerateRunes())
            result.Append(rune.Value switch
            {
                '\'' => "''",
                '\\' => "\\\\",
                >= 32 and < 127 => rune.ToString(),
                <= 0xFFFF => $"\\X2\\{rune.Value:X4}\\X0\\",
                _ => $"\\X4\\{rune.Value:X8}\\X0\\"
            });
        return result.Append('\'').ToString();
    }

    /// <summary>IFC's own 22-character form of a GUID.</summary>
    internal static string Id(Guid guid)
    {
        const string digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";
        var number = UInt128.Parse(guid.ToString("N"), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return "'" + string.Concat(Enumerable.Range(0, 22).Select(i => digits[(int)((number >> (6 * (21 - i))) & 63)])) + "'";
    }
}

/// <summary>Writes library objects as IFC4 elements: one type per variant, one mapped element per placed block.</summary>
internal sealed class IfcExporter
{
    private readonly RhinoDoc _doc;
    private readonly string _seed;
    private readonly double _toMm;
    private readonly StringBuilder _data = new();
    private readonly Dictionary<string, int> _styles = new();
    private int _last;

    private IfcExporter(RhinoDoc doc)
    {
        _doc = doc;
        _toMm = RhinoMath.UnitScale(doc.ModelUnitSystem, UnitSystem.Millimeters);
        // Saved models keep the same IFC ids between exports, so other tools can track changes.
        _seed = string.IsNullOrEmpty(doc.Path) ? Guid.NewGuid().ToString() : doc.Path;
    }

    private int Add(string entity)
    {
        _data.Append('#').Append(++_last).Append('=').Append(entity).Append(";\n");
        return _last;
    }

    private string Id(string name) => Step.Id(new Guid(MD5.HashData(Encoding.UTF8.GetBytes($"{_seed}\n{name}"))));

    private static string List(IEnumerable<int> ids) => $"({string.Join(',', ids.Select(id => $"#{id}"))})";

    private static string Triple(double x, double y, double z) => $"({Step.Real(x)},{Step.Real(y)},{Step.Real(z)})";

    internal static string Write(RhinoDoc doc, string fileName, IReadOnlyList<(InstanceObject Object, PanelCatalog.Match Match)> objects) =>
        new IfcExporter(doc).Build(fileName, objects);

    private string Build(string fileName, IReadOnlyList<(InstanceObject Object, PanelCatalog.Match Match)> objects)
    {
        var origin = Add($"IFCCARTESIANPOINT({Triple(0, 0, 0)})");
        var world = Add($"IFCAXIS2PLACEMENT3D(#{origin},$,$)");
        var context = Add($"IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.0E-5,#{world},$)");
        var body = Add($"IFCGEOMETRICREPRESENTATIONSUBCONTEXT('Body','Model',*,*,*,*,#{context},$,.MODEL_VIEW.,$)");
        var units = Add("IFCUNITASSIGNMENT(" + List([
            Add("IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.)"), Add("IFCSIUNIT(*,.AREAUNIT.,$,.SQUARE_METRE.)"),
            Add("IFCSIUNIT(*,.VOLUMEUNIT.,$,.CUBIC_METRE.)"), Add("IFCSIUNIT(*,.PLANEANGLEUNIT.,$,.RADIAN.)")]) + ")");
        var title = Step.Text(string.IsNullOrEmpty(_doc.Name) ? "Rhino" : Path.GetFileNameWithoutExtension(_doc.Name));
        var project = Add($"IFCPROJECT({Id("project")},$,{title},$,$,$,$,(#{context}),#{units})");
        var sitePlace = Add($"IFCLOCALPLACEMENT($,#{world})");
        var site = Add($"IFCSITE({Id("site")},$,'Site',$,$,#{sitePlace},$,$,.ELEMENT.,$,$,$,$,$)");
        var buildingPlace = Add($"IFCLOCALPLACEMENT(#{sitePlace},#{world})");
        var building = Add($"IFCBUILDING({Id("building")},$,'Building',$,$,#{buildingPlace},$,$,.ELEMENT.,$,$,$)");
        var storeyPlace = Add($"IFCLOCALPLACEMENT(#{buildingPlace},#{world})");
        // ponytail: one storey at the model origin; read Rhino's own levels here when objects must be split by floor.
        var storey = Add($"IFCBUILDINGSTOREY({Id("storey")},$,'Storey',$,$,#{storeyPlace},$,$,.ELEMENT.,0.0)");
        Add($"IFCRELAGGREGATES({Id("in project")},$,$,$,#{project},(#{site}))");
        Add($"IFCRELAGGREGATES({Id("in site")},$,$,$,#{site},(#{building}))");
        Add($"IFCRELAGGREGATES({Id("in building")},$,$,$,#{building},(#{storey}))");

        var elements = new List<int>();
        foreach (var group in objects.GroupBy(o => o.Match.Variant))
        {
            var (item, spec) = group.Key;
            var key = group.Key.Key;
            var (name, predefined) = LibraryIfc.ClassOf(item, spec);
            var style = string.Join(" · ", spec.Values);
            var label = Step.Text($"{item.Name} {style}");
            var maps = new Dictionary<(Guid, double), int>();
            var typed = new List<int>();
            foreach (var (obj, match) in group)
            {
                var (map, placement) = Place(match, maps, world, body);
                var target = placement ?? world;
                var point = Add($"IFCCARTESIANTRANSFORMATIONOPERATOR3D($,$,#{origin},1.0,$)");
                var mapped = Add($"IFCMAPPEDITEM(#{map},#{point})");
                var shape = Add($"IFCSHAPEREPRESENTATION(#{body},'Body','MappedRepresentation',(#{mapped}))");
                var product = Add($"IFCPRODUCTDEFINITIONSHAPE($,$,(#{shape}))");
                var local = Add($"IFCLOCALPLACEMENT(#{storeyPlace},#{target})");
                typed.Add(Add($"{name.ToUpperInvariant()}({Step.Id(obj.Id)},$,{label},$,{Step.Text(style)},#{local},#{product},{Step.Text(key)},.{predefined}.)"));
            }

            var sets = LibraryIfc.PropertiesOf(item, spec).Select(set => Add(
                $"IFCPROPERTYSET({Id($"{key}/{set.Key}")},$,{Step.Text(set.Key)},$," + List(set.Value.Select(p =>
                    Add($"IFCPROPERTYSINGLEVALUE({Step.Text(p.Key)},$,{p.Value},$)")).ToList()) + ")")).ToList();
            var place = name == "IfcFurniture" ? ".NOTDEFINED.," : "";
            var type = Add($"{name.ToUpperInvariant()}TYPE({Id(key)},$,{label},$,$,{List(sets)},{List(maps.Values)},{Step.Text(key)},{Step.Text(style)},{place}.{predefined}.)");
            Add($"IFCRELDEFINESBYTYPE({Id($"{key}/type")},$,$,$,{List(typed)},#{type})");
            elements.AddRange(typed);
        }
        Add($"IFCRELCONTAINEDINSPATIALSTRUCTURE({Id("in storey")},$,$,$,{List(elements)},#{storey})");

        var version = typeof(IfcExporter).Assembly.GetName().Version?.ToString(3);
        return "ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION((''),'2;1');\n" +
            $"FILE_NAME({Step.Text(fileName)},'{DateTime.Now:yyyy-MM-ddTHH:mm:ss}',(''),(''),'SO-STYLE Rhino {version}','Rhino {RhinoApp.Version}','');\n" +
            $"FILE_SCHEMA(('IFC4'));\nENDSEC;\nDATA;\n{_data}ENDSEC;\nEND-ISO-10303-21;\n";
    }

    /// <summary>Shares geometry between equal blocks. IFC placements only rotate and move, so the scale goes into the
    /// geometry, and a stretched or mirrored block gets its own geometry in world position.</summary>
    private (int Map, int? Placement) Place(PanelCatalog.Match match, Dictionary<(Guid, double), int> maps, int world, int body)
    {
        var t = match.Placement;
        var x = new Vector3d(t.M00, t.M10, t.M20);
        var z = new Vector3d(t.M02, t.M12, t.M22);
        if (!LibraryWriter.IsUniform(t))
        {
            var own = AddMap(match.Definition, Transform.Scale(Point3d.Origin, _toMm) * t, world, body);
            maps.Add((Guid.NewGuid(), 0), own);
            return (own, null);
        }

        var scale = Math.Round(x.Length * _toMm, 6);
        if (!maps.TryGetValue((match.Definition.Id, scale), out var map))
            maps[(match.Definition.Id, scale)] = map = AddMap(match.Definition, Transform.Scale(Point3d.Origin, scale), world, body);
        x.Unitize();
        z.Unitize();
        var location = Add($"IFCCARTESIANPOINT({Triple(t.M03 * _toMm, t.M13 * _toMm, t.M23 * _toMm)})");
        var axis = Add($"IFCDIRECTION({Triple(z.X, z.Y, z.Z)})");
        var direction = Add($"IFCDIRECTION({Triple(x.X, x.Y, x.Z)})");
        return (map, Add($"IFCAXIS2PLACEMENT3D(#{location},#{axis},#{direction})"));
    }

    private int AddMap(InstanceDefinition definition, Transform transform, int world, int body)
    {
        var faces = new List<int>();
        AddFaces(definition, transform, faces);
        if (faces.Count == 0)
            throw new InvalidOperationException(Ui.Text($"「{definition.Name}」沒有可匯出的曲面或網格", $"'{definition.Name}' has no surfaces or meshes to export",
                $"「{definition.Name}」に書き出せるサーフェスやメッシュがありません", $"'{definition.Name}'에 내보낼 서피스나 메시가 없습니다"));
        var shape = Add($"IFCSHAPEREPRESENTATION(#{body},'Body','Tessellation',{List(faces)})");
        return Add($"IFCREPRESENTATIONMAP(#{world},#{shape})");
    }

    private void AddFaces(InstanceDefinition definition, Transform transform, List<int> faces)
    {
        foreach (var obj in definition.GetObjects())
        {
            if (obj is InstanceObject nested)
            {
                AddFaces(nested.InstanceDefinition, transform * nested.InstanceXform, faces);
                continue;
            }
            // Mesh in millimetres, so the detail does not depend on the block's own units.
            var geometry = obj.Geometry.Duplicate();
            if (geometry is Extrusion extrusion)
                geometry = extrusion.ToBrep();
            else if (geometry is SubD subd)
                geometry = subd.ToBrep();
            else if (geometry is Surface surface)
                geometry = surface.ToBrep();
            if (geometry is not (Brep or Mesh) || !geometry.Transform(transform))
                continue;
            var mesh = new Mesh();
            if (geometry is Brep brep)
                mesh.Append(Mesh.CreateFromBrep(brep, MeshingParameters.FastRenderMesh) ?? []);
            else
                mesh.Append((Mesh)geometry);
            mesh.Faces.ConvertQuadsToTriangles();
            mesh.Vertices.CombineIdentical(true, true);
            mesh.Faces.CullDegenerateFaces();
            mesh.Compact();
            if (mesh.Faces.Count == 0)
                continue;
            if (mesh.IsClosed && mesh.SolidOrientation() == -1)
                mesh.Flip(true, true, true);

            var points = Add("IFCCARTESIANPOINTLIST3D((" + string.Join(',', mesh.Vertices.Select(v => Triple(v.X, v.Y, v.Z))) + "))");
            var face = Add($"IFCTRIANGULATEDFACESET(#{points},$,{(mesh.IsClosed ? ".T." : ".F.")},(" +
                string.Join(',', mesh.Faces.Select(f => $"({f.A + 1},{f.B + 1},{f.C + 1})")) + "),$)");
            Add($"IFCSTYLEDITEM(#{face},(#{Style(obj)}),$)");
            faces.Add(face);
        }
    }

    private int Style(RhinoObject obj)
    {
        var material = obj.GetMaterial(true);
        var hasMaterial = material is not null && material.Index >= 0;
        var color = hasMaterial ? material!.DiffuseColor : obj.Attributes.DrawColor(_doc);
        var transparency = hasMaterial ? material!.Transparency : 0;
        var name = hasMaterial ? material!.Name ?? "" : "";
        var key = $"{name}\n{color.ToArgb()}\n{transparency}";
        if (_styles.TryGetValue(key, out var style))
            return style;
        var rgb = Add($"IFCCOLOURRGB($,{Step.Real(color.R / 255.0)},{Step.Real(color.G / 255.0)},{Step.Real(color.B / 255.0)})");
        var shading = Add($"IFCSURFACESTYLESHADING(#{rgb},{Step.Real(transparency)})");
        return _styles[key] = Add($"IFCSURFACESTYLE({(name.Length > 0 ? Step.Text(name) : "$")},.BOTH.,(#{shading}))");
    }
}

public sealed class SoStyleExportIfcCommand : Command
{
    public override string EnglishName => "SOStyleExportIfc";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        try
        {
            var catalog = new PanelCatalog(doc);
            catalog.Reload();
            var selected = Find(catalog, doc.Objects.GetSelectedObjects(false, false));
            var objects = selected.Count > 0 ? selected
                : Find(catalog, doc.Objects.GetObjectList(new ObjectEnumeratorSettings
                    { ObjectTypeFilter = ObjectType.InstanceReference, VisibleFilter = true, HiddenObjects = false }));
            if (objects.Count == 0)
                throw new InvalidOperationException(Ui.Text("沒有可匯出的資料庫物件", "There are no library objects to export",
                    "書き出せるライブラリ項目がありません", "내보낼 라이브러리 항목이 없습니다"));

            var path = "";
            if (mode == RunMode.Scripted)
            {
                var result = RhinoGet.GetString("IFC", false, ref path);
                if (result != Result.Success)
                    return result;
            }
            else
            {
                var dialog = new SaveFileDialog
                {
                    Title = Ui.ExportIfc,
                    Filter = "IFC4 (*.ifc)|*.ifc",
                    DefaultExt = "ifc",
                    FileName = Path.GetFileNameWithoutExtension(doc.Name ?? "") + ".ifc"
                };
                if (!dialog.ShowSaveDialog())
                    return Result.Cancel;
                path = dialog.FileName;
            }
            path = Path.ChangeExtension(path, ".ifc");
            File.WriteAllText(path, IfcExporter.Write(doc, Path.GetFileName(path), objects), new UTF8Encoding(false));
            RhinoApp.WriteLine(Ui.Text($"已匯出 {objects.Count} 個物件：{path}", $"Exported {objects.Count} objects: {path}",
                $"{objects.Count} 個のオブジェクトを書き出しました：{path}", $"{objects.Count}개 객체를 내보냄: {path}"));
            return Result.Success;
        }
        catch (Exception error)
        {
            RhinoApp.WriteLine(error.Message);
            return Result.Failure;
        }
    }

    private static List<(InstanceObject, PanelCatalog.Match)> Find(PanelCatalog catalog, IEnumerable<RhinoObject> objects) =>
        objects.OfType<InstanceObject>().Select(o => (Object: o, Match: catalog.Identify(o)))
            .Where(o => o.Match.HasValue).Select(o => (o.Object, o.Match!.Value)).ToList();
}
