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
    private readonly CheckBox _symbolHeight = new() { Text = Ui.ShowSymbolHeight };
    private readonly CheckBox _remember = new() { Text = Ui.RememberInsert };
    private bool _settingChecks;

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
        _symbolHeight.CheckedChanged += (_, _) =>
        {
            if (!_settingChecks && _fields.Document is { } doc)
                PlanSymbols.SetShowHeight(doc, _symbolHeight.Checked == true);
        };
        _remember.CheckedChanged += (_, _) =>
        {
            if (!_settingChecks)
                PanelInsertion.RememberLast = _remember.Checked == true;
        };
        KeyDown += _fields.HandleKey;
        var quantities = new Button { Text = PanelQuantities.Title };
        quantities.Click += (_, _) =>
        {
            if (_fields.Document is { } doc)
                PanelQuantities.Show(doc);
        };
        Content = new Scrollable
        {
            Border = BorderType.None,
            ExpandContentWidth = true,
            ExpandContentHeight = false,
            Content = new StackLayout
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Spacing = 6,
                Items =
                {
                    _fields, _floating, _symbolHeight, _remember, Launch(Ui.NewPanel, "_SOStyleInsertPanel "), quantities,
                    new TableLayout(new TableRow(
                        new TableCell(Launch(Ui.AddToLibrary, "_SOStyleAddToLibrary "), true),
                        new TableCell(Launch(Ui.ExportIfc, "_SOStyleExportIfc "), true))) { Spacing = new Size(4, 3) }
                }
            }
        };
        _fields.Attach(documentSerial);
        RefreshSettings();
        _fields.RefreshCatalog();
    }

    public void PanelShown(uint documentSerialNumber, ShowPanelReason reason)
    {
        _floating.Checked = FloatingWindow.Enabled;
        _fields.Attach(documentSerialNumber);
        RefreshSettings();
        _fields.Watch();
    }

    private void RefreshSettings()
    {
        _settingChecks = true;
        try
        {
            _symbolHeight.Enabled = _fields.Document is not null;
            _symbolHeight.Checked = _fields.Document is { } doc && PlanSymbols.ShowHeight(doc);
            _remember.Checked = PanelInsertion.RememberLast;
        }
        finally
        {
            _settingChecks = false;
        }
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
