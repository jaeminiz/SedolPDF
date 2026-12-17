using PdfEditor.App.Resources;

namespace PdfEditor.App.Viewer.Annotations;

/// <summary>
/// 주석 글 편집 칸의 "특수문자" 표(2026-12-17 사용자 요청). 한글 입력기의 ㅎ+한자키 후보창이 일부 환경에서 안 먹으므로 입력기와 무관하게 글자를 넣는 대안이다.
/// 분류 이름은 화면 언어를 따르고, 최근 쓴 글자는 앱을 켜 둔 동안 기억한다.
/// </summary>
public static class SymbolSets
{
    public const int RecentMax = 16;

    private static readonly List<string> Recent = [];

    /// <summary>분류 이름과 글자 목록(분류는 화면 언어를 따르므로 매번 만든다). 맨 앞은 도면에서 자주 쓰는 단위·기호.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<string> Symbols)> Categories() =>
    [
        (Strings.Sym_Units, Split("° ± × ÷ Ø ø ㎜ ㎝ ㎞ ㎡ ㎥ ㎏ ㎖ ℃ ℉ ‰ µ Ω ≤ ≥ ≠ ≈ ∞ √ ∑ π Δ ∠ ⊥ ∥ ² ³ ½ ¼ ¾")),
        (Strings.Sym_Common, Split("※ ○ ● ◎ ◇ ◆ □ ■ △ ▲ ▽ ▼ ☆ ★ → ← ↑ ↓ ↔ ⇒ ⇔ · • … 〃 ‥ ※ ♠ ♣ ♥ ♦ ☎ ☏ ✓ ✔ ✗ ✘ § ¶ © ® ™ € £ ¥ ￦")),
        (Strings.Sym_Circled, Split("① ② ③ ④ ⑤ ⑥ ⑦ ⑧ ⑨ ⑩ ⑪ ⑫ ⑬ ⑭ ⑮ ⑯ ⑰ ⑱ ⑲ ⑳ ㉠ ㉡ ㉢ ㉣ ㉤ ㉥ ㉦ ㉧ ㉨ ㉩ ㉪ ㉫ ㉬ ㉭")),
        (Strings.Sym_Shapes, Split("【 】 『 』 「 」 〈 〉 《 》 〔 〕 ［ ］ ｛ ｝ ─ │ ┌ ┐ └ ┘ ├ ┤ ┬ ┴ ┼ ━ ┃ ═ ║")),
    ];

    /// <summary>"최근" 분류의 글자(최근 것이 앞).</summary>
    public static IReadOnlyList<string> RecentSymbols => Recent.ToArray();

    /// <summary>글자를 골랐다고 기억한다. 이미 있으면 맨 앞으로, 최대 RecentMax개.</summary>
    public static void Remember(string symbol)
    {
        Recent.Remove(symbol);
        Recent.Insert(0, symbol);
        if (Recent.Count > RecentMax) Recent.RemoveRange(RecentMax, Recent.Count - RecentMax);
    }

    /// <summary>시험용: 최근 기록을 비운다.</summary>
    public static void ClearRecent() => Recent.Clear();

    /// <summary>text의 선택 영역(start, length)을 symbol로 바꾼 새 글과 바뀐 뒤 커서 위치. 범위는 글 안으로 맞춘다.</summary>
    public static (string Text, int Caret) Insert(string text, int selStart, int selLength, string symbol)
    {
        text ??= "";
        int a = Math.Clamp(Math.Min(selStart, selStart + selLength), 0, text.Length);
        int b = Math.Clamp(Math.Max(selStart, selStart + selLength), 0, text.Length);
        return (string.Concat(text.AsSpan(0, a), symbol, text.AsSpan(b)), a + symbol.Length);
    }

    private static string[] Split(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
}
