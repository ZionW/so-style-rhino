#! python 3
# -*- coding: utf-8 -*-
import json
import math

import Rhino
import scriptcontext
import Eto.Drawing as drawing
import Eto.Forms as forms
from Rhino.DocObjects import InstanceObject, ObjectType
from Rhino.Geometry import BoundingBox, InstanceReferenceGeometry, Transform, Vector3d
from Rhino.UI import EtoExtensions, RhinoEtoApp
from System import Guid


COLORS = ("霧黑", "霧灰", "霧白")
WRAPPER_PREFIX = "SO-STYLE_可切換_"
SOURCE_PREFIX = "開關插座_國際牌SO-STYLE_"
TYPES = (
    "單開", "雙開", "三開", "四開", "五開", "六開", "一開一插", "接地單插",
    "接地單插+資訊Cat6", "接地單插+電視中繼", "資訊Cat6+電視中繼",
    "電話+資訊Cat6", "電話+資訊Cat6+電視中繼", "USB+TypeC+接地單插",
    "72W-USB+TypeC+接地單插",
)
WINDOW_WIDTH = 264
CATALOG_KEY = "SO-STYLE.CustomPanels"


def read_custom_panels(doc):
    data = doc.Strings.GetValue(CATALOG_KEY)
    return json.loads(data) if data else []


def read_catalog(doc):
    definitions = {d.Name: d for d in doc.InstanceDefinitions if d and not d.IsDeleted}
    variants = {}
    for color in COLORS:
        for index, panel_type in enumerate(TYPES):
            size = "116x120mm" if 3 <= index <= 5 else "70x120mm"
            name = "{}{}_{}_{}_3D".format(SOURCE_PREFIX, panel_type, color, size)
            if name in definitions:
                variants[color, panel_type] = definitions[name].Id
    for entry in read_custom_panels(doc):
        definition = doc.InstanceDefinitions.FindId(Guid(entry["id"]))
        if definition is None or definition.IsDeleted:
            definition = definitions.get(entry["definition"])
        if definition is not None:
            variants[entry["color"], entry["style"]] = definition.Id
    return variants


def panel_variant(obj, variants_by_id):
    if not isinstance(obj, InstanceObject) or obj.Attributes.IsInstanceDefinitionObject:
        return None
    definition = obj.InstanceDefinition
    if definition.Name.startswith(WRAPPER_PREFIX):
        children = definition.GetObjects()
        if len(children) == 1 and isinstance(children[0], InstanceObject):
            child = children[0]
            variant = variants_by_id.get(child.InstanceDefinition.Id)
            if variant is not None:
                return variant, obj.InstanceXform * child.InstanceXform
    variant = variants_by_id.get(definition.Id)
    return (variant, obj.InstanceXform) if variant is not None else None


class RegisterPanel(forms.Dialog):
    def __init__(self, definition_name):
        super().__init__()
        self.Title = "新增 SO-STYLE 款式"
        self.Padding = drawing.Padding(10)
        self.Resizable = False
        self.style_name = forms.TextBox()
        self.style_name.Text = definition_name
        self.style_name.Width = 222
        self.color = forms.DropDown()
        self.color.DataStore = list(COLORS)
        self.color.SelectedIndex = 0
        save = forms.Button()
        save.Text = "登錄"
        cancel = forms.Button()
        cancel.Text = "取消"
        self.DefaultButton = save
        self.AbortButton = cancel
        self.accepted = False

        def accept(sender, args):
            self.accepted = True
            self.Close()

        save.Click += accept
        cancel.Click += lambda sender, args: self.Close()
        layout = forms.DynamicLayout()
        layout.Spacing = drawing.Size(6, 4)
        style_label = forms.Label()
        style_label.Text = "款式"
        color_label = forms.Label()
        color_label.Text = "顏色"
        layout.AddRow(style_label, self.style_name)
        layout.AddRow(color_label, self.color)
        layout.AddRow(cancel, save)
        self.Content = layout


class PanelControls(forms.Form):
    def __init__(self, doc, variants, variants_by_id, initial, window_key):
        super().__init__()
        self.doc = doc
        self.variants = variants
        self.variants_by_id = variants_by_id
        self.object_id = initial.Id
        self.window_key = window_key
        self.units_per_cm = Rhino.RhinoMath.UnitScale(
            Rhino.UnitSystem.Centimeters, doc.ModelUnitSystem
        )

        self.Title = "SO-STYLE"
        self.Resizable = False
        self.Minimizable = False
        self.Maximizable = False
        self.ShowInTaskbar = False
        self.Padding = drawing.Padding(8)
        self.Width = WINDOW_WIDTH

        self.status = forms.Label()
        self.keyboard_buttons = []
        colors = [
            self.button(color, "目前面板換成" + color, lambda color=color: self.recolor(color))
            for color in COLORS
        ]
        previous = self.button("←", "上一款", lambda: self.cycle(-1))
        following = self.button("→", "下一款", lambda: self.cycle(1))
        raise_panel = self.button("↑ 30", "沿世界 Z 軸升高 30 cm", lambda: self.move(1))
        lower = self.button("↓ 30", "沿世界 Z 軸降低 30 cm", lambda: self.move(-1))
        vertical = self.button("直式", "切換為直式", lambda: self.orient(False))
        horizontal = self.button("橫式", "切換為橫式", lambda: self.orient(True))
        register = forms.Button()
        register.Text = "＋ 新增款式"
        register.ToolTip = "在 Rhino 選取自製圖塊後，登錄到此模型"
        register.Click += lambda sender, args: self.run(self.register)
        self.keyboard_buttons.append(register)

        layout = forms.DynamicLayout()
        layout.Spacing = drawing.Size(4, 3)
        layout.AddRow(self.status)
        controls = forms.DynamicLayout()
        controls.Spacing = drawing.Size(4, 3)
        controls.AddRow(*colors)
        controls.AddRow(previous, following, vertical)
        controls.AddRow(raise_panel, lower, horizontal)
        layout.AddRow(controls)
        layout.AddRow(register)
        self.Content = layout

        self.keys = {
            int(forms.Keys.Left): lambda: self.cycle(-1),
            int(forms.Keys.Right): lambda: self.cycle(1),
            int(forms.Keys.Up): lambda: self.move(1),
            int(forms.Keys.Down): lambda: self.move(-1),
        }
        self.KeyDown += self.key_pressed
        for button in self.keyboard_buttons:
            button.KeyDown += self.key_pressed
        self.refresh()

    def bind(self):
        self.Closed += self.closed
        Rhino.RhinoDoc.SelectObjects += self.selected
        Rhino.RhinoDoc.CloseDocument += self.document_closed
        Rhino.Commands.Command.EndCommand += self.command_ended

    def closed(self, sender, args):
        Rhino.RhinoDoc.SelectObjects -= self.selected
        Rhino.RhinoDoc.CloseDocument -= self.document_closed
        Rhino.Commands.Command.EndCommand -= self.command_ended
        scriptcontext.sticky.pop(self.window_key, None)

    def document_closed(self, sender, args):
        if args.Document.RuntimeSerialNumber == self.doc.RuntimeSerialNumber:
            self.Close()

    def selected(self, sender, args):
        if args.Document.RuntimeSerialNumber != self.doc.RuntimeSerialNumber:
            return
        panel = next((obj for obj in args.RhinoObjects if panel_variant(obj, self.variants_by_id)), None)
        if panel is not None:
            self.object_id = panel.Id
            self.refresh()

    def command_ended(self, sender, args):
        if args.CommandEnglishName in ("Undo", "Redo"):
            self.reload_catalog()
            self.refresh()

    def button(self, title, tooltip, action):
        button = forms.Button()
        button.Text = title
        button.ToolTip = tooltip
        button.Click += lambda sender, args: self.run(action)
        self.keyboard_buttons.append(button)
        return button

    def run(self, action):
        serial = self.doc.BeginUndoRecord("SO-STYLE 面板")
        try:
            action()
            self.refresh()
            self.doc.Views.Redraw()
        except Exception as error:
            self.status.Text = str(error) + "\n "
        finally:
            if serial:
                self.doc.EndUndoRecord(serial)

    def key_pressed(self, sender, args):
        action = self.keys.get(int(args.KeyData))
        if action is not None and not args.Handled:
            args.Handled = True
            self.run(action)

    def target(self):
        obj = self.doc.Objects.FindId(self.object_id)
        if panel_variant(obj, self.variants_by_id):
            return obj
        return None

    def current(self):
        obj = self.target()
        if obj is None:
            raise ValueError("請在 Rhino 視窗選取面板")
        return obj

    def recolor(self, color):
        obj = self.current()
        (old_color, style), pose = panel_variant(obj, self.variants_by_id)
        if old_color != color:
            self.change_variant(obj, pose, color, style)

    def cycle(self, direction):
        obj = self.current()
        (color, style), pose = panel_variant(obj, self.variants_by_id)
        styles = [name for variant_color, name in self.variants if variant_color == color]
        if len(styles) > 1:
            next_style = styles[(styles.index(style) + direction) % len(styles)]
            self.change_variant(obj, pose, color, next_style)

    def change_variant(self, obj, pose, color, style):
        definition_id = self.variants.get((color, style))
        if definition_id is None:
            raise ValueError("「{}」尚未登錄{}".format(style, color))
        reference = InstanceReferenceGeometry(definition_id, pose)
        object_id = obj.Id
        if not self.doc.Objects.Replace(object_id, reference, False):
            raise ValueError("無法換色或換款，請確認面板及圖層已解鎖")
        new_obj = self.doc.Objects.FindId(object_id)
        attrs = new_obj.Attributes
        if (attrs.Name or "").startswith(WRAPPER_PREFIX):
            attrs = attrs.Duplicate()
            attrs.Name = "SO-STYLE 面板"
            self.doc.Objects.ModifyAttributes(object_id, attrs, True)

    def reload_catalog(self):
        self.variants = read_catalog(self.doc)
        self.variants_by_id = {value: key for key, value in self.variants.items()}

    def register(self):
        selection = list(self.doc.Objects.GetSelectedObjects(False, False))
        if len(selection) != 1 or not isinstance(selection[0], InstanceObject):
            raise ValueError("請先在 Rhino 選取一個自製圖塊")
        obj = selection[0]
        definition = obj.InstanceDefinition
        if panel_variant(obj, self.variants_by_id):
            raise ValueError("這個圖塊已在 SO-STYLE 清單中")

        dialog = RegisterPanel(definition.Name)
        try:
            dialog.ShowModal(self)
            if dialog.accepted:
                style = dialog.style_name.Text.strip()
                color = COLORS[dialog.color.SelectedIndex]
                self.register_definition(definition, color, style)
                self.object_id = obj.Id
        finally:
            dialog.Dispose()

    def register_definition(self, definition, color, style):
        if not style:
            raise ValueError("請輸入款式名稱")
        if style in TYPES or (color, style) in self.variants:
            raise ValueError("款式「{}」的{}已登錄".format(style, color))
        if definition.Id in self.variants_by_id or definition.Name.startswith(WRAPPER_PREFIX):
            raise ValueError("這個圖塊已在 SO-STYLE 清單中")
        entries = read_custom_panels(self.doc)
        entries.append({
            "id": str(definition.Id),
            "definition": definition.Name,
            "style": style,
            "color": color,
        })
        self.doc.Strings.SetString(CATALOG_KEY, json.dumps(entries, ensure_ascii=False))
        self.reload_catalog()

    def move(self, direction):
        offset = direction * 30 * self.units_per_cm
        self.transform_panel(self.current(), Transform.Translation(0, 0, offset))
        view = self.doc.Views.ActiveView
        if view is not None:
            viewport = view.ActiveViewport
            obj = self.current()
            if not viewport.IsVisible(obj.InsertionPoint):
                bounds = BoundingBox.Empty
                for panel in self.doc.Objects.GetObjectList(ObjectType.InstanceReference):
                    if panel_variant(panel, self.variants_by_id):
                        bounds.Union(panel.GetBoundingBox(viewport))
                if bounds.IsValid:
                    viewport.ZoomBoundingBox(bounds)

    def orient(self, horizontal):
        obj = self.current()
        up, wall_up, normal = self.panel_axes(obj)
        target_up = Vector3d.CrossProduct(normal, wall_up) if horizontal else wall_up
        angle = math.atan2(
            normal * Vector3d.CrossProduct(up, target_up), up * target_up
        )
        if abs(angle) > 1e-9:
            self.transform_panel(obj, Transform.Rotation(angle, normal, obj.InsertionPoint))

    @staticmethod
    def panel_axes(obj):
        transform = obj.InstanceXform
        right = Vector3d(transform.M00, transform.M10, transform.M20)
        up = Vector3d(transform.M02, transform.M12, transform.M22)
        normal = Vector3d.CrossProduct(right, up)
        if not up.Unitize() or not normal.Unitize():
            raise ValueError("面板的放置平面無效")
        reference = Vector3d.YAxis if abs(normal.Z) > 0.999999 else Vector3d.ZAxis
        wall_up = reference - normal * (reference * normal)
        wall_up.Unitize()
        return up, wall_up, normal

    def transform_panel(self, obj, transform):
        new_id = self.doc.Objects.Transform(obj.Id, transform, True)
        if new_id == Guid.Empty:
            raise ValueError("無法移動面板，請確認面板及圖層已解鎖")
        self.object_id = new_id

    def refresh(self):
        obj = self.target()
        if obj is None:
            self.status.Text = "請在 Rhino 視窗選取面板\n "
            return
        (color, style), _ = panel_variant(obj, self.variants_by_id)
        height = obj.InsertionPoint.Z / self.units_per_cm
        up, wall_up, _ = self.panel_axes(obj)
        orientation = "直式" if abs(up * wall_up) >= math.sqrt(0.5) else "橫式"
        self.status.Text = "{} · {}\n{} · Z {:g} cm".format(
            color, style, orientation, height
        )
        self.status.ToolTip = self.status.Text


def main():
    doc = scriptcontext.doc
    window_key = ("SO-STYLE", doc.RuntimeSerialNumber)
    existing = scriptcontext.sticky.get(window_key)
    if existing is not None:
        existing.Focus()
        return

    parent = RhinoEtoApp.MainWindowForDocument(doc)
    variants = read_catalog(doc)
    variants_by_id = {definition_id: variant for variant, definition_id in variants.items()}
    panels = [
        obj for obj in doc.Objects.GetObjectList(ObjectType.InstanceReference)
        if panel_variant(obj, variants_by_id)
    ]
    if not panels:
        forms.MessageBox.Show(parent, "請先開啟「SO-STYLE 可切換面板.3dm」。")
        return

    initial = next((obj for obj in panels if obj.IsSelected(False)), panels[0])
    panel = PanelControls(doc, variants, variants_by_id, initial, window_key)
    EtoExtensions.UseRhinoStyle(panel)
    EtoExtensions.Show(panel, doc)
    panel.Location = drawing.Point(parent.Location.X + max(0, parent.Width - panel.Width - 18),
                                   parent.Location.Y + 115)
    scriptcontext.sticky[window_key] = panel
    panel.bind()


if __name__ == "__main__":
    main()
