using Rhino.ApplicationSettings;

namespace SOStyleRhino;

internal static class Ui
{
    private static int Language => (AppearanceSettings.LanguageIdentifier & 0x3ff) switch
    {
        0x04 => 0,
        0x11 => 2,
        0x12 => 3,
        _ => 1
    };

    internal static string Text(string zh, string en, string ja, string ko) => Language switch
    {
        0 => zh,
        2 => ja,
        3 => ko,
        _ => en
    };

    /// <summary>Translates the built-in option names and values; the user's own text is shown as written.</summary>
    internal static string Value(string value) =>
        Terms.TryGetValue(value, out var names) ? names[Language] : value;

    internal static string Orientation(bool horizontal) => horizontal
        ? Text("橫式", "Landscape", "横向き", "가로")
        : Text("直式", "Portrait", "縦向き", "세로");

    internal static string OrientationLabel => Text("方向", "Orientation", "向き", "방향");
    internal static string[] Orientations => [Orientation(false), Orientation(true),
        Text("正面朝上", "Face up", "表面を上向き", "정면 위로"),
        Text("正面朝上 90°", "Face up 90°", "表面を上向き 90°", "정면 위로 90°")];
    internal static string HeightLabel => Text("高度", "Height", "高さ", "높이");
    internal static string CustomHeight => Text("自訂高度 (cm)", "Custom height (cm)", "高さを入力 (cm)", "높이 직접 입력 (cm)");
    internal static string ApplyHeight => Text("套用", "Apply", "適用", "적용");
    internal static string InvalidHeight => Text("請輸入有效的高度（cm）", "Enter a valid height in centimeters",
        "有効な高さを入力してください（cm）", "유효한 높이를 입력하세요 (cm)");

    internal static string BasisLabel => Text("高度基準", "Height from", "高さの基準", "높이 기준");
    internal static string[] Bases => [Text("面板中心", "Panel center", "パネル中心", "패널 중심"), Text("面板底端", "Panel bottom", "パネル下端", "패널 하단")];
    internal static string SymbolLabel => Text("水電圖示", "Plan symbol", "配線記号", "배선 기호");
    internal static string[] Symbols => PlanSymbols.Kinds.Select(Value).Prepend(Text("無", "None", "なし", "없음")).ToArray();
    internal static string ShowSymbolHeight => Text("在水電圖示顯示高度", "Show height on plan symbols",
        "配線記号に高さを表示", "배선 기호에 높이 표시");
    internal static string RememberInsert => Text("記住上次生成設定", "Remember last insertion settings",
        "前回の配置設定を記憶", "마지막 배치 설정 기억");

    internal static string Height(double mm) => $"{mm / 10:0.##} cm";

    /// <summary>Heights to offer: every step from the floor to 3 m, or the steps around the current height
    /// when it is outside that range. The current height is always one of them.</summary>
    internal static double[] Heights(double stepMm, double? currentMm = null)
    {
        const double top = 3000;
        var current = currentMm ?? 0;
        var steps = top / stepMm <= 60 && current is >= 0 and <= top
            ? Enumerable.Range(0, (int)(top / stepMm + 1e-6) + 1).Select(i => i * stepMm)
            : Enumerable.Range(-10, 21).Select(i => (Math.Round(current / stepMm) + i) * stepMm);
        return (currentMm is null ? steps : steps.Where(h => Math.Abs(h - current) > 0.01).Append(current)).Order().ToArray();
    }

    internal static string NewPanel => Text("＋ 新生成面板", "+ New panel", "＋ パネルを作成", "＋ 패널 만들기");
    internal static string AddToLibrary => Text("加入資料庫…", "Add to library…", "ライブラリに追加…", "라이브러리에 추가…");
    internal static string ExportIfc => Text("匯出 IFC…", "Export IFC…", "IFCを書き出し…", "IFC 내보내기…");
    internal static string ShowFloating => Text("在物件旁顯示浮動視窗", "Show floating window by the object",
        "オブジェクトの横にフローティングウィンドウを表示", "객체 옆에 플로팅 창 표시");
    internal static string UndoName => Text("SO-STYLE 面板", "SO-STYLE panel", "SO-STYLE パネル", "SO-STYLE 패널");

    private static readonly Dictionary<string, string[]> Terms = new string[][]
    {
        ["顏色", "Color", "色", "색상"],
        ["類型", "Type", "タイプ", "유형"],
        ["霧黑", "Matte black", "マットブラック", "무광 블랙"],
        ["霧灰", "Matte gray", "マットグレー", "무광 그레이"],
        ["霧白", "Matte white", "マットホワイト", "무광 화이트"],
        ["110V專迴", "110V dedicated circuit", "110V専用回路", "110V 전용 회로"],
        ["220V專迴", "220V dedicated circuit", "220V専用回路", "220V 전용 회로"],
        ["單開", "1 switch", "1連スイッチ", "1구 스위치"],
        ["雙開", "2 switches", "2連スイッチ", "2구 스위치"],
        ["三開", "3 switches", "3連スイッチ", "3구 스위치"],
        ["四開", "4 switches", "4連スイッチ", "4구 스위치"],
        ["五開", "5 switches", "5連スイッチ", "5구 스위치"],
        ["六開", "6 switches", "6連スイッチ", "6구 스위치"],
        ["一開一插", "Switch + outlet", "スイッチ＋コンセント", "스위치 + 콘센트"],
        ["接地單插", "Grounded outlet", "接地コンセント", "접지 콘센트"],
        ["接地單插+資訊Cat6", "Grounded outlet + Cat6", "接地コンセント＋Cat6", "접지 콘센트 + Cat6"],
        ["接地單插+電視中繼", "Grounded outlet + TV", "接地コンセント＋テレビ端子", "접지 콘센트 + TV 단자"],
        ["資訊Cat6+電視中繼", "Cat6 + TV", "Cat6＋テレビ端子", "Cat6 + TV 단자"],
        ["電話+資訊Cat6", "Telephone + Cat6", "電話端子＋Cat6", "전화 단자 + Cat6"],
        ["電話+資訊Cat6+電視中繼", "Telephone + Cat6 + TV", "電話端子＋Cat6＋テレビ端子", "전화 단자 + Cat6 + TV 단자"],
        ["USB+TypeC+接地單插", "USB + USB-C + grounded outlet", "USB＋USB-C＋接地コンセント", "USB + USB-C + 접지 콘센트"],
        ["72W-USB+TypeC+接地單插", "72 W USB + USB-C + grounded outlet", "72 W USB＋USB-C＋接地コンセント", "72 W USB + USB-C + 접지 콘센트"]
    }.ToDictionary(row => row[0]);
}
