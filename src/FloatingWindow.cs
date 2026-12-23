using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.ApplicationSettings;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.UI;

namespace SOStyleRhino;

/// <summary>Shows the fields next to the selected object, on a background that fades out at the edges.</summary>
internal static class FloatingWindow
{
    private const string SettingKey = "FloatingWindow";
    private const int Fade = 24;
    private const int Gap = 12;
    private const int GumballReach = 85;
    private static Form? _form;
    private static PanelFields? _fields;
    private static Guid _objectId;
    private static uint _boundsSerial;
    private static BoundingBox _bounds;
    private static bool _enabled;
    private static bool _rescan = true;

    internal static bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            _rescan = true;
            SoStylePlugin.Instance!.Settings.SetBool(SettingKey, value);
            SoStylePlugin.Instance.SaveSettings();
            if (!value)
                Close();
        }
    }

    internal static void Start()
    {
        _enabled = SoStylePlugin.Instance!.Settings.GetBool(SettingKey, true);
        RhinoDoc.SelectObjects += (_, _) => _rescan = true;
        RhinoDoc.CloseDocument += (_, args) =>
        {
            if (_fields?.Document?.RuntimeSerialNumber == args.DocumentSerialNumber)
                Close();
        };
        Rhino.Commands.Command.BeginCommand += (_, _) => Hide();
        Rhino.Commands.Command.EndCommand += (_, _) => _rescan = true;
        RhinoApp.Idle += (_, _) => Update();
    }

    /// <summary>Runs on every idle, so it follows the camera, the gumball and view changes as well as the selection.</summary>
    private static void Update()
    {
        if (!_enabled || Rhino.Commands.Command.InCommand() || RhinoDoc.ActiveDoc is not { } doc)
        {
            Hide();
            return;
        }
        try
        {
            if (_fields?.Document != doc)
            {
                Close();
                _rescan = true;
            }
            var obj = doc.Objects.FindId(_objectId) as InstanceObject;
            if (_rescan || (_objectId != Guid.Empty && obj?.IsSelected(false) is null or 0))
            {
                _rescan = false;
                if (_fields is null)
                {
                    if (!doc.Objects.GetSelectedObjects(false, false).OfType<InstanceObject>().Any())
                        return;
                    Create(doc);
                }
                obj = _fields!.SelectedAnchor();
                _objectId = obj?.Id ?? Guid.Empty;
            }
            if (obj is null || _objectId == Guid.Empty || Position(doc, obj) is not { } location)
            {
                Hide();
                return;
            }
            if (_form!.Location != location)
                _form.Location = location;
            if (!_form.Visible)
                _form.Visible = true;
        }
        catch (Exception error)
        {
            // This runs constantly: switch off instead of repeating the same failure.
            Enabled = false;
            RhinoApp.WriteLine($"SO-STYLE: {error.Message}");
        }
    }

    private static void Create(RhinoDoc doc)
    {
        _fields = new PanelFields(compact: true) { Width = 230 };
        _fields.Attach(doc.RuntimeSerialNumber);
        _fields.Watch();
        var surface = new Drawable { Padding = new Padding(Fade), Content = _fields };
        surface.Paint += PaintBackground;
        _form = new Form
        {
            Title = "SO-STYLE",
            WindowStyle = WindowStyle.None,
            Resizable = false,
            ShowInTaskbar = false,
            ShowActivated = false,
            CanFocus = false,
            Owner = RhinoEtoApp.MainWindowForDocument(doc),
            Content = surface
        };
        if (Eto.Platform.Instance.IsMac)
        {
            // Eto keeps the window opaque even with a transparent background.
            _form.BackgroundColor = Colors.Transparent;
            var window = _form.ControlObject;
            window.GetType().GetProperty("IsOpaque")?.SetValue(window, false);
            window.GetType().GetProperty("HasShadow")?.SetValue(window, false);
        }
        var form = _form;
        void Fit()
        {
            var size = Size.Ceiling(surface.GetPreferredSize());
            if (form.ClientSize != size)
                form.ClientSize = size;
        }
        _fields.LayoutChanged += Fit;
        Fit();
        _form.Show();
        _form.Visible = false;
    }

    /// <summary>Stacks rounded rectangles so the opacity rises smoothly from the edge to the content.</summary>
    private static void PaintBackground(object? sender, PaintEventArgs args)
    {
        var size = ((Drawable)sender!).Size;
        var color = SystemColors.ControlBackground;
        var reached = 0f;
        for (var i = 0; i < Fade; i++)
        {
            var t = (i + 1f) / Fade;
            var opacity = 0.95f * t * t * (3 - 2 * t);
            using var path = GraphicsPath.GetRoundRect(new RectangleF(i, i, size.Width - 2 * i, size.Height - 2 * i), Fade + 6 - i);
            args.Graphics.FillPath(new Color(color, 1 - (1 - opacity) / (1 - reached)), path);
            reached = opacity;
        }
    }

    private static Eto.Drawing.Point? Position(RhinoDoc doc, InstanceObject obj)
    {
        if (doc.Views.ActiveView is not { } view || view is RhinoPageView)
            return null;
        if (_boundsSerial != obj.RuntimeSerialNumber)
        {
            _boundsSerial = obj.RuntimeSerialNumber;
            _bounds = obj.Geometry.GetBoundingBox(true);
        }
        var viewport = view.ActiveViewport;
        if (!_bounds.IsValid || !viewport.IsVisible(_bounds))
            return null;

        // Rhino reports views in physical pixels; Eto places windows in logical ones.
        var scale = Eto.Platform.Instance.IsMac ? _form!.Owner.Screen.LogicalPixelSize : 1;
        var area = view.ScreenRectangle;
        var (left, top, right, bottom) = (area.Left / scale, area.Top / scale, area.Right / scale, area.Bottom / scale);
        var corners = _bounds.GetCorners().Select(viewport.WorldToClient).ToArray();
        var minX = left + corners.Min(p => p.X) / scale;
        var maxX = left + corners.Max(p => p.X) / scale;
        var middleX = (minX + maxX) / 2;
        var middleY = top + (corners.Min(p => p.Y) + corners.Max(p => p.Y)) / 2 / scale;
        if (ModelAidSettings.AutoGumballEnabled)
        {
            minX = Math.Min(minX, middleX - GumballReach);
            maxX = Math.Max(maxX, middleX + GumballReach);
        }

        // Stay over the viewports, clear of Rhino's side panels.
        var views = doc.Views.Select(v => v.ScreenRectangle).ToArray();
        var (viewsLeft, viewsRight) = (views.Min(v => v.Left) / scale, views.Max(v => v.Right) / scale);

        // Right of the object, else left of it, else inside the view when the object fills it.
        var size = _form!.Size;
        var x = maxX + Gap - Fade / 2;
        if (maxX > right || x + size.Width > viewsRight)
            x = minX - Gap + Fade / 2 - size.Width;
        if (x < viewsLeft || minX < left)
            x = maxX > right ? right - size.Width : maxX + Gap - Fade / 2;
        x = Math.Max(viewsLeft, Math.Min(x, viewsRight - size.Width));
        var y = Math.Max(top, Math.Min(middleY - size.Height / 2.0, bottom - size.Height));
        return new Eto.Drawing.Point((int)Math.Round(x), (int)Math.Round(y));
    }

    private static void Hide()
    {
        if (_form?.Visible == true)
            _form.Visible = false;
    }

    private static void Close()
    {
        _objectId = Guid.Empty;
        _fields?.Release();
        _form?.Close();
        _form?.Dispose();
        _form = null;
        _fields = null;
    }
}
