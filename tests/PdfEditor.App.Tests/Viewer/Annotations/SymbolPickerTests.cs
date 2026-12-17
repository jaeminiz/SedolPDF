using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using PdfEditor.App.Viewer.Annotations;

namespace PdfEditor.App.Tests.Viewer.Annotations;

/// <summary>주석 글 편집 칸의 특수문자 표(입력기 한자 후보창의 대안). 실제 입력기와의 동작은 사람이 확인해야 한다.</summary>
public sealed class SymbolPickerTests
{
    [Theory]
    [InlineData("abc", 1, 0, "°", "a°bc", 2)]       // 선택 없음: 커서 위치에 끼워 넣기
    [InlineData("abc", 0, 3, "Ø", "Ø", 1)]          // 전체 선택: 바꾸기
    [InlineData("abc", 3, 0, "㎡", "abc㎡", 4)]      // 끝
    [InlineData("abc", 2, -1, "±", "a±c", 2)]        // 거꾸로 선택(길이 음수)도 같은 범위
    [InlineData("abc", 99, 0, "※", "abc※", 4)]      // 범위가 글을 벗어나면 맞춘다
    [InlineData("", 0, 0, "①", "①", 1)]
    public void Insert_ReplacesSelectionAndMovesCaret(string text, int start, int len, string sym, string expected, int caret) =>
        Assert.Equal((expected, caret), SymbolSets.Insert(text, start, len, sym));

    [Fact]
    public void Recent_MovesRepeatedToFront_AndKeepsAtMost16()
    {
        SymbolSets.ClearRecent();
        for (int i = 0; i < 20; i++) SymbolSets.Remember(((char)('가' + i)).ToString());
        SymbolSets.Remember("가");
        var r = SymbolSets.RecentSymbols;
        Assert.Equal(SymbolSets.RecentMax, r.Count);
        Assert.Equal("가", r[0]);
        Assert.Equal(r.Count, r.Distinct().Count());
        SymbolSets.ClearRecent();
    }

    [Fact]
    public void Categories_HaveUniqueSymbols_AndStartWithUnits()
    {
        var cats = SymbolSets.Categories();
        Assert.True(cats.Count >= 4);
        Assert.All(cats, c => { Assert.NotEmpty(c.Symbols); Assert.Equal(c.Symbols.Count, c.Symbols.Distinct().Count()); });
        Assert.Contains("°", cats[0].Symbols);
        Assert.Contains("Ø", cats[0].Symbols);
    }

    private static T InEditor<T>(Func<FreeTextEditor, TextBox, T> act) => HeadlessUi.Run(() =>
    {
        if (!Avalonia.Application.Current!.Styles.OfType<Avalonia.Themes.Fluent.FluentTheme>().Any())
            Avalonia.Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        var ed = new FreeTextEditor();
        var w = new Window { Width = 400, Height = 400, Content = ed };
        w.Show();
        ed.Load("abc", 14, 100, 30, Avalonia.Media.Colors.Black, wrap: true, Avalonia.Media.TextAlignment.Left);
        w.UpdateLayout();
        var box = ed.FindControl<TextBox>("Box")!;
        try { return act(ed, box); } finally { w.Close(); }
    });

    [Fact]
    public void Editor_InsertSymbol_GoesAtCaret_KeepsFocusInBox_AndIsRemembered()
    {
        SymbolSets.ClearRecent();
        var (text, caret, focused, recent) = InEditor((ed, box) =>
        {
            box.Focus();
            box.SelectionStart = box.SelectionEnd = 1;
            ed.InsertSymbol("°");
            return (ed.Text, box.CaretIndex, box.IsFocused, SymbolSets.RecentSymbols.ToArray());
        });
        Assert.Equal("a°bc", text);
        Assert.Equal(2, caret);
        Assert.True(focused);
        Assert.Equal(["°"], recent);
        SymbolSets.ClearRecent();
    }

    [Fact]
    public void Editor_SymbolButtons_DoNotTakeFocus_AndLoadClosesThePanel()
    {
        SymbolSets.ClearRecent();
        var r = InEditor((ed, box) =>
        {
            box.Focus();
            ed.ShowSymbols(true);
            ed.UpdateLayout();
            var buttons = ed.GetVisualDescendants().OfType<Button>().Where(b => b is not Avalonia.Controls.Primitives.ToggleButton).ToList();
            bool anyFocusable = buttons.Any(b => b.Focusable);
            int count = buttons.Count;
            buttons[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            bool opened = ed.IsSymbolPanelOpen;
            bool inserted = ed.Text.Length == 4;
            ed.Load("x", 14, 100, 30, Avalonia.Media.Colors.Black, wrap: true, Avalonia.Media.TextAlignment.Left);
            return (anyFocusable, count, opened, inserted, closedAfterLoad: !ed.IsSymbolPanelOpen);
        });
        Assert.False(r.anyFocusable);
        Assert.True(r.count > 20);
        Assert.True(r.opened);
        Assert.True(r.inserted);
        Assert.True(r.closedAfterLoad);
        SymbolSets.ClearRecent();
    }
}
