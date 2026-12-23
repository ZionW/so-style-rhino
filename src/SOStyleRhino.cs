using System.Runtime.InteropServices;
using Rhino;
using Rhino.Commands;
using Rhino.PlugIns;

[assembly: Guid("a27c8d99-4d7b-4e02-9699-3e3f7234bd24")]
[assembly: PlugInDescription(DescriptionType.Organization, "ZionW")]
[assembly: PlugInDescription(DescriptionType.WebSite, "https://github.com/ZionW/so-style-rhino")]

namespace SOStyleRhino;

public sealed class SoStylePlugin : PlugIn
{
    internal static string PackageFile(string name) =>
        Path.Combine(Path.GetDirectoryName(typeof(SoStylePlugin).Assembly.Location)!, name);

    public override PlugInLoadTime LoadTime => PlugInLoadTime.AtStartup;

    protected override LoadReturnCode OnLoad(ref string errorMessage)
    {
        RhinoApp.Idle += LoadToolbar;
        return LoadReturnCode.Success;
    }

    private static void LoadToolbar(object? sender, EventArgs args)
    {
        RhinoApp.Idle -= LoadToolbar;
        var toolbarPath = PackageFile("so-style-rhino.rui");
        if (!File.Exists(toolbarPath))
            return;

        var toolbars = RhinoApp.ToolbarFiles;
        if (toolbars.FindByPath(toolbarPath) is not null)
            return;

        var toolbar = toolbars.Open(toolbarPath);
        if (toolbar is null)
            return;

        for (var index = 0; index < toolbar.GroupCount; index++)
            toolbar.GetGroup(index).Visible = true;
    }
}

[CommandStyle(Style.ScriptRunner)]
public sealed class SoStyleControlCommand : Command
{
    public override string EnglishName => "SOStyleControl";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        var path = SoStylePlugin.PackageFile("PanelControls.py");
        if (!File.Exists(path))
        {
            RhinoApp.WriteLine("找不到 SO-STYLE 面板控制程式，請重新安裝套件。");
            return Result.Failure;
        }

        return RhinoApp.RunScript(doc.RuntimeSerialNumber, $"_-ScriptEditor _Run \"{path}\" ", false)
            ? Result.Success : Result.Failure;
    }
}

[CommandStyle(Style.ScriptRunner)]
public sealed class SoStyleOpenSampleCommand : Command
{
    public override string EnglishName => "SOStyleOpenSample";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        var path = SoStylePlugin.PackageFile("SO-STYLE-Sample.3dm");
        if (!File.Exists(path))
        {
            RhinoApp.WriteLine("找不到 SO-STYLE 範例模型，請重新安裝套件。");
            return Result.Failure;
        }

        return RhinoApp.RunScript(doc.RuntimeSerialNumber, $"_-Open \"{path}\" ", false)
            ? Result.Success : Result.Failure;
    }
}
