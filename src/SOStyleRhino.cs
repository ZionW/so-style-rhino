using System.Runtime.InteropServices;
using Rhino;
using Rhino.ApplicationSettings;
using Rhino.Commands;
using Rhino.PlugIns;
using Rhino.UI;

[assembly: Guid("a27c8d99-4d7b-4e02-9699-3e3f7234bd24")]
[assembly: PlugInDescription(DescriptionType.Organization, "ZionW")]
[assembly: PlugInDescription(DescriptionType.WebSite, "https://github.com/ZionW/so-style-rhino")]

namespace SOStyleRhino;

public sealed class SoStylePlugin : PlugIn
{
    internal static SoStylePlugin? Instance { get; private set; }

    public SoStylePlugin() => Instance = this;

    internal static string PackageFile(string name) =>
        Path.Combine(Path.GetDirectoryName(typeof(SoStylePlugin).Assembly.Location)!, name);

    public override PlugInLoadTime LoadTime => PlugInLoadTime.AtStartup;

    protected override LoadReturnCode OnLoad(ref string errorMessage)
    {
        Panels.RegisterPanel(this, typeof(SoStylePanel), "SO-STYLE",
            typeof(SoStylePlugin).Assembly, "SOStyleRhino.Panel.ico", PanelType.PerDoc);
        const string alias = "SOStylePanels";
        if (CommandAliasList.GetMacro(alias)?.TrimEnd().EndsWith("SO-STYLE 面板控制.py\"", StringComparison.Ordinal) == true)
            CommandAliasList.SetMacro(alias, "_SOStyleControl");
        RhinoApp.Idle += LoadToolbar;
        PlanSymbols.Start();
        FloatingWindow.Start();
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

public sealed class SoStyleControlCommand : Command
{
    public override string EnglishName => "SOStyleControl";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        // OpenPanelAsSibling always returns false on Rhino 9.2 for macOS, so target the Layers dock bar directly.
        var panel = typeof(SoStylePanel).GUID;
        var dockBar = Panels.PanelDockBar(PanelIds.Layers);
        if (dockBar == Guid.Empty || Panels.OpenPanel(dockBar, panel, true) == Guid.Empty)
            Panels.OpenPanel(panel, true);
        return Result.Success;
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
            RhinoApp.WriteLine(Ui.Text("找不到 SO-STYLE 範例模型，請重新安裝套件。",
                "The SO-STYLE sample is missing. Reinstall the package.",
                "SO-STYLE サンプルが見つかりません。パッケージを再インストールしてください。",
                "SO-STYLE 예제 파일이 없습니다. 패키지를 다시 설치하세요."));
            return Result.Failure;
        }

        return RhinoApp.RunScript(doc.RuntimeSerialNumber, $"_-Open \"{path}\" ", false)
            ? Result.Success : Result.Failure;
    }
}
