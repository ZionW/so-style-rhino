using System.Globalization;
using System.Text;
using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.DocObjects;
using Rhino.UI;

namespace SOStyleRhino;

internal static class PanelQuantities
{
    internal static string Title => Ui.Text("面板數量", "Panel quantities", "パネル数量", "패널 수량");
    private static string Series => Ui.Text("系列", "Series", "シリーズ", "시리즈");
    private static string Variant => Ui.Text("款式", "Variant", "バリエーション", "종류");
    private static string Model => Ui.Text("型號", "Model number", "型番", "모델 번호");
    private static string Count => Ui.Text("數量", "Quantity", "数量", "수량");
    private static string Export => Ui.Text("匯出 CSV", "Export CSV", "CSVを書き出す", "CSV 내보내기");

    private sealed record Row(string Series, string Variant, string Model, int Count);

    private static Row[] CountPanels(RhinoDoc doc)
    {
        var catalog = new PanelCatalog(doc);
        catalog.Reload();
        return doc.Objects.GetObjectList(new ObjectEnumeratorSettings
            {
                ObjectTypeFilter = ObjectType.InstanceReference,
                HiddenObjects = true, LockedObjects = true, IdefObjects = false
            })
            .Where(obj => obj.Attributes.Space == ActiveSpace.ModelSpace)
            .Select(catalog.Identify).OfType<PanelCatalog.Match>()
            .GroupBy(match => match.Variant)
            .Select(group => new Row(group.Key.Item.Name, string.Join(" · ", group.Key.Spec.Values.Select(Ui.Value)),
                group.Key.Spec.ModelNo ?? "", group.Count()))
            .OrderBy(row => row.Series).ThenBy(row => row.Variant).ThenBy(row => row.Model).ToArray();
    }

    internal static void Show(RhinoDoc doc)
    {
        try
        {
            var rows = CountPanels(doc);
            var grid = new GridView { DataStore = rows, AllowMultipleSelection = false };
            grid.Columns.Add(Column(Series, row => row.Series, 125));
            grid.Columns.Add(Column(Variant, row => row.Variant, 215));
            grid.Columns.Add(Column(Model, row => row.Model, 155));
            grid.Columns.Add(Column(Count, row => row.Count.ToString(CultureInfo.CurrentCulture), 65));
            using var dialog = new Dialog { Title = Title, ClientSize = new Size(620, 350), Resizable = true };
            var close = new Button { Text = Ui.Text("關閉", "Close", "閉じる", "닫기") };
            close.Click += (_, _) => dialog.Close();
            dialog.AbortButton = close;
            var export = new Button { Text = Export, Enabled = rows.Length > 0 };
            export.Click += (_, _) => SaveCsv(dialog, doc.Name, rows);
            var total = rows.Sum(row => row.Count);
            dialog.Content = new TableLayout
            {
                Padding = new Padding(10), Spacing = new Size(6, 6),
                Rows =
                {
                    new TableRow(new Label { Text = Ui.Text($"共 {total} 件", $"{total} panels", $"合計 {total} 個", $"총 {total}개") }),
                    new TableRow(grid) { ScaleHeight = true },
                    new TableRow(new TableCell(null, true), export, close)
                }
            };
            dialog.ShowModal(RhinoEtoApp.MainWindowForDocument(doc));
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, Title);
        }
    }

    private static GridColumn Column(string heading, Func<Row, string> value, int width) => new()
    {
        HeaderText = heading, Width = width,
        DataCell = new TextBoxCell { Binding = Binding.Delegate(value) }
    };

    private static void SaveCsv(Window owner, string? documentName, Row[] rows)
    {
        try
        {
            using var picker = new Eto.Forms.SaveFileDialog
            {
                Title = Export,
                FileName = (Path.GetFileNameWithoutExtension(documentName) ?? "SO-STYLE") + "-quantities.csv"
            };
            picker.Filters.Add(new FileFilter("CSV", ".csv"));
            if (picker.ShowDialog(owner) != DialogResult.Ok)
                return;
            WriteCsv(Path.ChangeExtension(picker.FileName, ".csv"), rows);
        }
        catch (Exception error)
        {
            MessageBox.Show(owner, error.Message, Export);
        }
    }

    private static void WriteCsv(string path, Row[] rows)
    {
        using var output = new StreamWriter(path, false, new UTF8Encoding(true)) { NewLine = "\r\n" };
        output.WriteLine(string.Join(',', new[] { Series, Variant, Model, Count }.Select(CsvCell)));
        foreach (var row in rows)
            output.WriteLine(string.Join(',', CsvCell(row.Series), CsvCell(row.Variant), CsvCell(row.Model),
                row.Count.ToString(CultureInfo.InvariantCulture)));
    }

    private static string CsvCell(string value)
    {
        if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' ||
            value.FirstOrDefault() is '\t' or '\r' or '\n')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
