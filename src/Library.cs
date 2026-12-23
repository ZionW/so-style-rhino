using System.Text.Json;
using Rhino;
using Rhino.Commands;
using Rhino.DocObjects;
using Rhino.FileIO;
using Rhino.Geometry;

namespace SOStyleRhino;

internal sealed class LibraryVariant
{
    public string Id { get; init; } = "";
    public string[] Values { get; init; } = [];
    public string Block { get; init; } = "";
    public double[]? SizeMm { get; init; }
    public string? ModelNo { get; init; }
    /// <summary>Optional file for this variant only; otherwise the item's Model is used.</summary>
    public string? Model { get; init; }
    public LibraryIfc? Ifc { get; init; }
}

internal sealed class LibraryPlacement
{
    public bool Rotate { get; init; } = true;
    public double StepMm { get; init; } = 300;
}

/// <summary>One item.json. Variant values follow the order of Options; the first option gets the panel buttons.</summary>
internal sealed class LibraryItem
{
    public int Schema { get; init; }
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string Model { get; init; } = "model.3dm";
    public string[] Options { get; init; } = [];
    public LibraryVariant[] Variants { get; init; } = [];
    public LibraryPlacement Placement { get; init; } = new();
    public LibraryIfc? Ifc { get; init; }
    internal string Folder { get; private set; } = "";
    internal bool IsUserItem => Path.GetDirectoryName(Folder) == Library.UserFolder;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    internal static LibraryItem Read(string folder) =>
        Parse(File.ReadAllText(Path.Combine(folder, "item.json")), folder);

    internal static LibraryItem Parse(string json, string folder)
    {
        var item = JsonSerializer.Deserialize<LibraryItem>(json, Json)
            ?? throw new InvalidDataException("empty file");
        item.Folder = folder;
        item.Validate();
        return item;
    }

    private void Validate()
    {
        static void Require(bool valid, string message)
        {
            if (!valid)
                throw new InvalidDataException(message);
        }

        static bool IsFileName(string? name) => !string.IsNullOrEmpty(name) && Path.GetFileName(name) == name;

        // Explicit nulls in the JSON bypass the property defaults.
        Require(Schema == 1, "schema must be 1");
        Require(!string.IsNullOrWhiteSpace(Id) && !Id.Contains('/'), "id is missing or contains '/'");
        Require(!string.IsNullOrWhiteSpace(Name), "name is missing");
        Require(IsFileName(Model), "model must be a file name in the item folder");
        Require(Options is { Length: > 0 } && Options.All(o => !string.IsNullOrWhiteSpace(o)), "options is missing");
        Require(Variants is { Length: > 0 }, "variants is missing");
        Require(Placement is { StepMm: > 0 }, "placement.step_mm must be positive");
        var ids = new HashSet<string>();
        var values = new HashSet<string>();
        foreach (var variant in Variants)
        {
            Require(!string.IsNullOrWhiteSpace(variant?.Id) && ids.Add(variant.Id), $"variant id is missing or repeated: {variant?.Id}");
            Require(!string.IsNullOrWhiteSpace(variant!.Block), $"{variant.Id}: block is missing");
            Require(variant.Model is null || IsFileName(variant.Model), $"{variant.Id}: model must be a file name in the item folder");
            Require(variant.Values?.Length == Options.Length && variant.Values.All(v => !string.IsNullOrWhiteSpace(v)),
                $"{variant.Id}: values must match options");
            Require(values.Add(string.Join('\n', variant.Values!)), $"{variant.Id}: values are repeated");
            Require(variant.SizeMm is { Length: 3 } size && size.All(v => v >= 0) && size.Max() > 0,
                $"{variant.Id}: size_mm must be [x, y, z]");
            LibraryIfc.Validate(this, variant);
        }
    }
}

internal static class Library
{
    private static readonly HashSet<string> Reported = [];

    // Outside the package folder, so updating or uninstalling the plug-in keeps the user's items.
    internal static string UserFolder => Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "SO-STYLE", "Library");

    /// <summary>Built-in item first, then the user's folder. A user item with a built-in id replaces it.</summary>
    internal static List<LibraryItem> Load()
    {
        var items = new List<LibraryItem>();
        var userIds = new HashSet<string>();
        TryRead(SoStylePlugin.PackageFile(""), items.Add);
        if (Directory.Exists(UserFolder))
            foreach (var folder in Directory.GetDirectories(UserFolder).Order(StringComparer.Ordinal))
                if (File.Exists(Path.Combine(folder, "item.json")))
                    TryRead(folder, item =>
                    {
                        if (!userIds.Add(item.Id))
                            throw new InvalidDataException($"id is already used: {item.Id}");
                        var index = items.FindIndex(i => i.Id == item.Id);
                        if (index >= 0)
                            items[index] = item;
                        else
                            items.Add(item);
                    });
        return items;
    }

    private static void TryRead(string folder, Action<LibraryItem> add)
    {
        try
        {
            add(LibraryItem.Read(folder));
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            var message = $"SO-STYLE Library: {Path.Combine(folder, "item.json")}: {error.Message}";
            if (Reported.Add(message))
                RhinoApp.WriteLine(message);
        }
    }

    /// <summary>Imports one block, its nested blocks, and only the layers and materials they use.</summary>
    internal static void ImportBlock(RhinoDoc doc, LibraryItem item, LibraryVariant variant)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"sostyle-{Guid.NewGuid():N}.3dm");
        try
        {
            CopyBlock(Path.Combine(item.Folder, variant.Model ?? item.Model), temp, variant.Block);
            if (!doc.Import(temp))
                throw new InvalidOperationException(Ui.Text("無法載入圖塊庫", "Could not load the block library",
                    "ブロックライブラリを読み込めません", "블록 라이브러리를 불러올 수 없습니다"));
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Copies one block between 3dm files, leaving out everything it does not use.</summary>
    internal static void CopyBlock(string source, string target, string block)
    {
        using var file = File3dm.Read(source);
        var name = Path.GetFileName(source);
        var definitions = file?.AllInstanceDefinitions.ToDictionary(d => d.Id);
        var root = definitions?.Values.FirstOrDefault(d => d.Name == block);
        if (file is null || definitions is null || root is null)
            throw new InvalidOperationException(Ui.Text($"「{name}」裡沒有圖塊「{block}」",
                $"'{name}' has no block '{block}'", $"「{name}」にブロック「{block}」がありません",
                $"'{name}'에 '{block}' 블록이 없습니다"));

        var keepDefinitions = new HashSet<Guid>();
        var keepObjects = new HashSet<Guid>();
        var pending = new Stack<InstanceDefinitionGeometry>([root]);
        while (pending.TryPop(out var definition))
        {
            if (!keepDefinitions.Add(definition.Id))
                continue;
            foreach (var id in definition.GetObjectIds())
            {
                keepObjects.Add(id);
                if (file.Objects.FindId(id)?.Geometry is InstanceReferenceGeometry child &&
                    definitions.TryGetValue(child.ParentIdefId, out var nested))
                    pending.Push(nested);
            }
        }

        // Linked blocks keep their geometry in another file, so there is nothing to copy.
        if (keepDefinitions.Any(id => definitions[id].GetObjectIds().Length == 0))
            throw new InvalidOperationException(Ui.Text($"圖塊「{block}」沒有內嵌的幾何，請先把連結式圖塊改為內嵌",
                $"Block '{block}' has no embedded geometry. Change linked blocks to embedded first.",
                $"ブロック「{block}」に埋め込みジオメトリがありません。リンクブロックを埋め込みに変更してください。",
                $"'{block}' 블록에 포함된 지오메트리가 없습니다. 링크된 블록을 포함으로 변경하세요."));

        foreach (var definition in definitions.Values.Where(d => !keepDefinitions.Contains(d.Id)))
            file.AllInstanceDefinitions.Delete(definition);
        foreach (var id in file.Objects.Select(o => o.Id).Where(id => !keepObjects.Contains(id)).ToArray())
            file.Objects.Delete(id);

        // Rhino imports empty group records too. The library only supplies block definitions.
        foreach (var obj in file.Objects)
            obj.Attributes.RemoveFromAllGroups();
        foreach (var group in file.AllGroups.ToArray())
            file.AllGroups.Delete(group);

        var layers = file.AllLayers.ToDictionary(l => l.Id);
        var keepLayers = new HashSet<Guid>();
        var keepMaterials = new HashSet<int>();
        foreach (var attributes in file.Objects.Select(o => o.Attributes))
        {
            keepMaterials.Add(attributes.MaterialIndex);
            var layer = file.AllLayers.FindIndex(attributes.LayerIndex);
            while (layer is not null && keepLayers.Add(layer.Id))
            {
                keepMaterials.Add(layer.RenderMaterialIndex);
                layer = layers.GetValueOrDefault(layer.ParentLayerId);
            }
        }
        foreach (var layer in layers.Values.Where(l => !keepLayers.Contains(l.Id)))
            file.AllLayers.Delete(layer);
        foreach (var material in file.AllMaterials.Where(m => !keepMaterials.Contains(m.Index)).ToArray())
            file.AllMaterials.Delete(material);

        if (!file.Write(target, 9))
            throw new IOException(Ui.Text($"無法寫入「{target}」", $"Could not write '{target}'",
                $"「{target}」に書き込めません", $"'{target}'에 쓸 수 없습니다"));
    }
}

public sealed class SoStyleOpenLibraryCommand : Command
{
    public override string EnglishName => "SOStyleOpenLibrary";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        try
        {
            Directory.CreateDirectory(Library.UserFolder);
            RhinoApp.WriteLine(Library.UserFolder);
            using var _ = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(Library.UserFolder) { UseShellExecute = true });
            return Result.Success;
        }
        catch (Exception error)
        {
            RhinoApp.WriteLine(error.Message);
            return Result.Failure;
        }
    }
}
