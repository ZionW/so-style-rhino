using System.Runtime.InteropServices;
using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.UI;

namespace SOStyleRhino;

[Guid("002c8c83-1110-40c0-a62c-4d4a527b58cf")]
public sealed class SoStylePanel : Panel, IPanel
{
    private readonly PanelFields _fields = new();
    private readonly CheckBox _floating = new() { Text = Ui.ShowFloating };

    public SoStylePanel(uint documentSerial)
    {
        Padding = new Padding(8);
        Button Launch(string text, string command)
        {
            var button = new Button { Text = text };
            button.Click += (_, _) =>
            {
                if (_fields.Document is { } doc)
                    RhinoApp.RunScript(doc.RuntimeSerialNumber, command, false);
            };
            button.KeyDown += _fields.HandleKey;
            return button;
        }

        _floating.Checked = FloatingWindow.Enabled;
        _floating.CheckedChanged += (_, _) => FloatingWindow.Enabled = _floating.Checked == true;
        KeyDown += _fields.HandleKey;
        Content = new StackLayout
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 6,
            Items =
            {
                _fields, _floating, Launch(Ui.NewPanel, "_SOStyleInsertPanel "),
                new TableLayout(new TableRow(
                    new TableCell(Launch(Ui.AddToLibrary, "_SOStyleAddToLibrary "), true),
                    new TableCell(Launch(Ui.ExportIfc, "_SOStyleExportIfc "), true))) { Spacing = new Size(4, 3) }
            }
        };
        _fields.Attach(documentSerial);
        _fields.RefreshCatalog();
    }

    public void PanelShown(uint documentSerialNumber, ShowPanelReason reason)
    {
        _floating.Checked = FloatingWindow.Enabled;
        _fields.Attach(documentSerialNumber);
        _fields.Watch();
    }

    public void PanelHidden(uint documentSerialNumber, ShowPanelReason reason) => _fields.StopWatching();

    public void PanelClosing(uint documentSerialNumber, bool onCloseDocument)
    {
        if (onCloseDocument)
            _fields.Release();
        else
            _fields.StopWatching();
    }
}
