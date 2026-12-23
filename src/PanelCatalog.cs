using System.Text.Json;
using System.Text.Json.Serialization;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace SOStyleRhino;

internal sealed class PanelCatalog(RhinoDoc doc)
{
    internal const string WrapperPrefix = "SO-STYLE_可切換_";
    private const string BuiltInId = "switch.so-style";
    private const string StorageKey = "SO-STYLE.CustomPanels";
    private const string TagKey = "SO-STYLE.Library";
    private readonly Dictionary<Variant, Guid> _definitions = new();
    private readonly Dictionary<Guid, Variant> _variants = new();
    private List<Variant> _all = [];

    internal readonly record struct Variant(LibraryItem Item, LibraryVariant Spec)
    {
        internal string Key => $"{Item.Id}/{Spec.Id}";
    }
    internal readonly record struct Match(Variant Variant, Transform Placement, InstanceDefinition Definition);
    private sealed record Entry(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("definition")] string Definition,
        [property: JsonPropertyName("style")] string Style,
        [property: JsonPropertyName("color")] string Color);

    internal IReadOnlyList<LibraryItem> Items { get; private set; } = [];

    internal void Reload()
    {
        Items = Library.Load();
        Index();
    }

    internal void Index()
    {
        _definitions.Clear();
        _variants.Clear();
        _all = Items.SelectMany(item => item.Variants.Select(spec => new Variant(item, spec))).ToList();
        var definitions = doc.InstanceDefinitions.Where(d => d is not null && !d.IsDeleted)
            .ToDictionary(d => d.Name);

        // The block name wins unless the tag points at another entry; the tag still finds a block the user renamed.
        var byKey = _all.ToDictionary(v => v.Key);
        foreach (var variant in _all)
            if (definitions.TryGetValue(variant.Spec.Block, out var definition) &&
                (definition.GetUserString(TagKey) is not { Length: > 0 } tag || tag == variant.Key || !byKey.ContainsKey(tag)))
                Add(variant, definition.Id);
        foreach (var definition in definitions.Values)
            if (definition.GetUserString(TagKey) is { Length: > 0 } tag && byKey.TryGetValue(tag, out var variant))
                Add(variant, definition.Id);

        if (Items.FirstOrDefault(i => i.Id == BuiltInId) is not { Options.Length: 2 } builtIn)
            return;
        foreach (var entry in ReadCustom())
        {
            var definition = doc.InstanceDefinitions.FindId(entry.Id);
            if (definition is null || definition.IsDeleted)
                definitions.TryGetValue(entry.Definition, out definition);
            if (definition is null)
                continue;
            var custom = new Variant(builtIn, new LibraryVariant
                { Id = $"custom-{entry.Id}", Values = [entry.Style, entry.Color], Block = definition.Name });
            _all.Add(custom);
            Add(custom, definition.Id);
        }
    }

    private void Add(Variant variant, Guid definition)
    {
        _definitions.TryAdd(variant, definition);
        _variants.TryAdd(definition, variant);
    }

    private List<Entry> ReadCustom() =>
        doc.Strings.GetValue(StorageKey) is { Length: > 0 } json
            ? JsonSerializer.Deserialize<List<Entry>>(json) ?? [] : [];

    internal Match? Identify(RhinoObject? obj)
    {
        if (obj is not InstanceObject instance || obj.Attributes.IsInstanceDefinitionObject)
            return null;

        var definition = instance.InstanceDefinition;
        if (definition is null)
            return null;

        if (_variants.TryGetValue(definition.Id, out var variant))
            return new(variant, instance.InstanceXform, definition);

        if (definition.Name.StartsWith(WrapperPrefix, StringComparison.Ordinal) &&
            definition.GetObjects() is [InstanceObject child] &&
            child.InstanceDefinition is { } childDefinition &&
            _variants.TryGetValue(childDefinition.Id, out variant))
            return new(variant, instance.InstanceXform * child.InstanceXform, childDefinition);

        return null;
    }

    internal bool UsesBlock(string name) => _all.Any(v => v.Spec.Block == name);

    internal string[] ValuesOf(LibraryItem item, int option) =>
        _all.Where(v => v.Item == item).Select(v => v.Spec.Values[option]).Distinct().ToArray();

    /// <summary>Steps through the first option, keeping the others.</summary>
    internal Variant Cycle(Variant current, int direction)
    {
        var choices = _all.Where(v => v.Item == current.Item &&
            v.Spec.Values.Skip(1).SequenceEqual(current.Spec.Values.Skip(1))).ToList();
        return choices[(choices.IndexOf(current) + direction + choices.Count) % choices.Count];
    }

    /// <summary>Changes one option. When that combination does not exist, takes the one that keeps most of the others.</summary>
    internal Variant With(Variant current, int option, string value) =>
        _all.Where(v => v.Item == current.Item && v.Spec.Values[option] == value)
            .MaxBy(v => v.Spec.Values.Zip(current.Spec.Values).Count(pair => pair.First == pair.Second));

    /// <summary>Finds the variant's block, importing it from the library when the model does not have it yet.</summary>
    internal InstanceDefinition DefinitionFor(Variant variant)
    {
        if (!_definitions.ContainsKey(variant))
        {
            Library.ImportBlock(doc, variant.Item, variant.Spec);
            Index();
        }
        if (!_definitions.TryGetValue(variant, out var id) || doc.InstanceDefinitions.FindId(id) is not { } definition)
            throw new InvalidOperationException(Ui.Text($"無法載入圖塊「{variant.Spec.Block}」",
                $"Could not load the block '{variant.Spec.Block}'", $"ブロック「{variant.Spec.Block}」を読み込めません",
                $"'{variant.Spec.Block}' 블록을 불러올 수 없습니다"));
        if (variant.Spec.SizeMm is not null && definition.GetUserString(TagKey) != variant.Key)
            definition.SetUserString(TagKey, variant.Key);
        return definition;
    }

    /// <summary>Scale that gives the block its real size. Imported blocks keep their source units, so this differs per block.</summary>
    internal double? ScaleFor(Variant variant, InstanceDefinition definition)
    {
        if (variant.Spec.SizeMm is not { } size)
            return null;
        if (!RhinoObject.GetTightBoundingBox(definition.GetObjects(), out var bounds) ||
            bounds.Diagonal.MaximumCoordinate <= RhinoMath.ZeroTolerance)
            throw new InvalidOperationException(Ui.Text("無法取得面板尺寸", "Could not determine the panel size",
                "パネルのサイズを取得できません", "패널 크기를 확인할 수 없습니다"));
        return size.Max() * RhinoMath.UnitScale(UnitSystem.Millimeters, doc.ModelUnitSystem) / bounds.Diagonal.MaximumCoordinate;
    }
}
