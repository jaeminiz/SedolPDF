using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PdfEditor.App.Viewer.Annotations;

/// <summary>
/// 텍스트 상자·타자기·설명선의 글 편집 칸 (Popup 안에 놓여 상자 위에 겹친다). 여러 줄 입력.
/// Ctrl+Enter = 확정 요청, Esc = 취소 요청. 바깥 클릭(확정)은 Popup의 가벼운 닫기가 맡는다.
/// </summary>
public partial class FreeTextEditor : UserControl
{
    public FreeTextEditor()
    {
        InitializeComponent();
        Box.AddHandler(KeyDownEvent, OnBoxKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
#if IMEDIAG
        ImeDiag.Attach(this, Box);
#endif
        ToolTip.SetTip(SymbolToggle, PdfEditor.App.Resources.Strings.Tip_Symbols);
        Avalonia.Automation.AutomationProperties.SetName(SymbolToggle, PdfEditor.App.Resources.Strings.Tip_Symbols);
        SymbolToggle.IsCheckedChanged += (_, _) => ShowSymbols(SymbolToggle.IsChecked == true);
    }

    private string? _symbolCategory;

    /// <summary>특수문자 표가 펼쳐져 있는가 (테스트용).</summary>
    public bool IsSymbolPanelOpen => SymbolPanel.IsVisible;

    /// <summary>특수문자 표를 펼치거나 접는다. 펼칠 때마다 분류 단추와 글자 단추를 새로 만든다(최근 쓴 글자 반영).</summary>
    public void ShowSymbols(bool show)
    {
        if (SymbolToggle.IsChecked != show) SymbolToggle.IsChecked = show;
        SymbolPanel.IsVisible = show;
        if (!show) return;
        BuildSymbolCategories();
    }

    private void BuildSymbolCategories()
    {
        var cats = new List<(string Name, IReadOnlyList<string> Symbols)>();
        if (SymbolSets.RecentSymbols.Count > 0) cats.Add((PdfEditor.App.Resources.Strings.Sym_Recent, SymbolSets.RecentSymbols));
        cats.AddRange(SymbolSets.Categories());
        if (_symbolCategory is null || cats.All(c => c.Name != _symbolCategory)) _symbolCategory = cats[0].Name;
        SymbolCategories.Children.Clear();
        foreach (var (name, _) in cats)
        {
            var b = new ToggleButton
            {
                Content = name, Focusable = false, FontSize = PdfEditor.App.Styles.DesignTokens.FontCaption, Padding = new Avalonia.Thickness(5, 1), MinHeight = 20,
                IsChecked = name == _symbolCategory,
            };
            string captured = name;
            b.Click += (_, _) => { _symbolCategory = captured; BuildSymbolCategories(); };
            SymbolCategories.Children.Add(b);
        }
        SymbolGrid.Children.Clear();
        foreach (var s in cats.First(c => c.Name == _symbolCategory).Symbols)
        {
            var b = new Button
            {
                Content = s, Focusable = false, FontSize = PdfEditor.App.Styles.DesignTokens.FontSubtitle, Width = 30, Height = 28, Padding = new Avalonia.Thickness(0),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, Margin = new Avalonia.Thickness(1),
            };
            string sym = s;
            b.Click += (_, _) => InsertSymbol(sym);
            SymbolGrid.Children.Add(b);
        }
    }

    /// <summary>커서(선택 영역)에 글자를 넣고 커서를 그 뒤로 옮긴다. 포커스는 입력 칸에 둔다.</summary>
    public void InsertSymbol(string symbol)
    {
        var (text, caret) = SymbolSets.Insert(Box.Text ?? "", Box.SelectionStart, Box.SelectionEnd - Box.SelectionStart, symbol);
        Box.Text = text;
        Box.SelectionStart = Box.SelectionEnd = caret;
        Box.CaretIndex = caret;
        SymbolSets.Remember(symbol);
        Box.Focus();
    }

    public event Action? AcceptRequested;
    public event Action? CancelRequested;

    public string Text => Box.Text ?? "";

    /// <summary>화면 글자 크기(DIP) = FontSizePt × 화면 배율. 자동 줄바꿈은 타자기만 끈다.</summary>
    public void Load(string text, double fontSizeDip, double widthDip, double heightDip, Color foreground, bool wrap, TextAlignment align)
    {
        ShowSymbols(false);
        Box.Background = Brushes.White;
        Box.Text = text;
        Box.FontSize = Math.Max(fontSizeDip, 6);
        Box.Foreground = new SolidColorBrush(foreground);
        Box.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Box.TextAlignment = align;
        Box.MinWidth = Math.Max(widthDip, 40);
        Box.MinHeight = Math.Max(heightDip, Box.FontSize * 1.4 + 6);
        Box.Width = wrap ? Box.MinWidth : double.NaN;
        Box.CaretIndex = text.Length;
    }

    /// <summary>
    /// 글자 서식을 편집 칸에 미리 보인다(0.5.0): 굵게·기울임·밑줄·취소선·명조. 입력 칸은 시스템 글꼴을 쓰므로 모양이 저장 PDF와 완전히 같지는 않다
    /// (저장 모양은 앱 글꼴 Noto Sans/Serif KR + 합성 굵게·기울임). 편집을 끝내면 화면도 Painter 결과로 돌아온다.
    /// </summary>
    /// fontName(0.12.0): 고른 시스템 글꼴 이름. 있으면 그 글꼴로 보이고(없는 PC면 Avalonia가 기본 글꼴로 물러난다), 없으면 고딕/명조.
    public void ApplyFormat(bool bold, bool italic, bool underline, bool strike, bool serif, string? fontName = null)
    {
        Box.FontWeight = bold ? FontWeight.Bold : FontWeight.Normal;
        Box.FontStyle = italic ? FontStyle.Italic : FontStyle.Normal;
        var deco = new TextDecorationCollection();
        if (underline) deco.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
        if (strike) deco.Add(new TextDecoration { Location = TextDecorationLocation.Strikethrough });
        Box.SetValue(TextBlock.TextDecorationsProperty, deco.Count > 0 ? deco : null);
        string fallback = serif ? "Noto Serif KR, Batang, Times New Roman, serif" : "";
        Box.FontFamily = fontName is { Length: > 0 } && fontName.IndexOf(',') < 0
            ? new FontFamily(fallback.Length > 0 ? $"{fontName}, {fallback}" : fontName)
            : fallback.Length > 0 ? new FontFamily(fallback) : FontFamily.Default;
    }

    /// <summary>입력 칸 서식 확인용 (테스트).</summary>
    public (FontWeight Weight, FontStyle Style, bool Underline, bool Strike) EditorFormat => (Box.FontWeight, Box.FontStyle,
        Box.GetValue(TextBlock.TextDecorationsProperty)?.Any(d => d.Location == TextDecorationLocation.Underline) == true,
        Box.GetValue(TextBlock.TextDecorationsProperty)?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true);

    /// <summary>한 줄 모드(쪽 객체의 텍스트 편집·추가, M4): Enter = 확정, Esc = 취소. 줄바꿈 없음.</summary>
    public bool SingleLine { get; private set; }

    public void LoadLine(string text, double fontSizeDip, double minWidthDip, Color foreground)
    {
        Load(text, fontSizeDip, minWidthDip, 0, foreground, wrap: false, TextAlignment.Left);
        SingleLine = true;
        Box.AcceptsReturn = false;
        Box.MinHeight = 0;
    }

    /// <summary>입력칸 배경을 반투명으로 바꿔 아래의 원본 글이 비치게 한다(제자리 편집). 다음 Load에서 흰색으로 돌아온다.</summary>
    public void SetOverlayBackground(Color color) => Box.Background = new SolidColorBrush(color);

    /// <summary>입력칸 배경 확인용 (테스트).</summary>
    public IBrush? EditorBackground => Box.Background;

    /// <summary>입력칸 글을 바꾼다(테스트용).</summary>
    public void SetText(string text) { Box.Text = text; Box.CaretIndex = text.Length; }

    public void FocusBox() => Box.Focus();

    /// <summary>시험용: 입력칸의 IME 조합 판정 도우미.</summary>
    public PdfEditor.App.Viewer.ImeCompositionGuard ImeGuard => PdfEditor.App.Viewer.ImeCompositionGuard.For(Box);

    /// <summary>글자 모양 설정 확인용 (테스트).</summary>
    public double EditorFontSize => Box.FontSize;

    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (ImeGuard.Consume(e)) return;   // 조합 중이거나 방금 끝남: Enter/Esc는 조합만 끝낸다
        if (SingleLine)
        {
            if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.None }) { e.Handled = true; AcceptRequested?.Invoke(); }
            else if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) { e.Handled = true; CancelRequested?.Invoke(); }
            return;
        }
        if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.Control }) { e.Handled = true; AcceptRequested?.Invoke(); }
        else if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) { e.Handled = true; CancelRequested?.Invoke(); }
    }
}
