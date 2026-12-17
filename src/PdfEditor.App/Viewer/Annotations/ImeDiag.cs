#if IMEDIAG
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace PdfEditor.App.Viewer.Annotations;

/// <summary>
/// 진단 전용(출시 안 함, 빌드 상수 IMEDIAG일 때만 포함): 글 편집 칸에서 한글 입력기 한자 후보창을 쓸 때 앱에 들어오는 키·조합 글자·포커스·창 활성 변화를
/// 바탕화면의 sedol-ime-log3.txt에 시간순으로 적는다. 입력 칸에 친 글자와 키 이름만 담고 문서 내용은 담지 않는다.
/// </summary>
internal static class ImeDiag
{
    private static readonly string Path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "sedol-ime-log3.txt");
    private static readonly object Gate = new();
    private static readonly long T0 = Environment.TickCount64;

    public static void Log(string msg)
    {
        try
        {
            lock (Gate) File.AppendAllText(Path, $"{Environment.TickCount64 - T0,8} ms  {msg}{Environment.NewLine}", Encoding.UTF8);
        }
        catch { /* 기록 실패는 무시 */ }
    }

    private static string Printable(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "(none)";
        var sb = new StringBuilder();
        foreach (char c in s) sb.Append($"{c}(U+{(int)c:X4}) ");
        return sb.ToString().TrimEnd();
    }

    public static void Attach(UserControl editor, TextBox box)
    {
        Log("=== ImeDiag attached to FreeTextEditor ===");
        box.AddHandler(InputElement.KeyDownEvent, (_, e) => Log($"Box KeyDown key={e.Key} physical={e.PhysicalKey} symbol={e.KeySymbol} mods={e.KeyModifiers} handled={e.Handled} composing={IsComposing(box)}"), RoutingStrategies.Tunnel, handledEventsToo: true);
        box.AddHandler(InputElement.KeyUpEvent, (_, e) => Log($"Box KeyUp   key={e.Key} physical={e.PhysicalKey} handled={e.Handled}"), RoutingStrategies.Tunnel, handledEventsToo: true);
        box.AddHandler(InputElement.TextInputEvent, (_, e) => Log($"Box TextInput text={Printable(e.Text)} handled={e.Handled}"), RoutingStrategies.Tunnel, handledEventsToo: true);
        box.GotFocus += (_, _) => Log("Box GotFocus");
        box.LostFocus += (_, _) => Log($"Box LostFocus  focusedNow={FocusedName(box)}");
        box.TextChanged += (_, _) => Log($"Box TextChanged len={box.Text?.Length ?? 0}");
        box.TemplateApplied += (_, _) => HookPresenter(box);
        HookPresenter(box);

        editor.AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(editor) is not { } top) return;
            Log($"editor attached to toplevel {top.GetType().Name}");
            HookWndProc(top);
            top.AddHandler(InputElement.PointerPressedEvent, (_, e) => Log($"TopLevel PointerPressed at={e.GetPosition(top)} source={e.Source?.GetType().Name} handled={e.Handled}"), RoutingStrategies.Tunnel, handledEventsToo: true);
            if (top is WindowBase wb)
            {
                wb.Activated += (_, _) => Log("Window Activated");
                wb.Deactivated += (_, _) => Log("Window Deactivated");
            }
            top.GotFocus += (_, e) => Log($"TopLevel GotFocus source={e.Source?.GetType().Name}");
            top.LostFocus += (_, e) => Log($"TopLevel LostFocus source={e.Source?.GetType().Name}");
        };
    }

    // ---- Windows 입력기 메시지 기록 (IMM32): 후보 선택 결과가 어디서 사라지는지 보려는 것 ----

    [System.Runtime.InteropServices.DllImport("imm32.dll")] private static extern IntPtr ImmGetContext(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("imm32.dll")] private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr himc);
    [System.Runtime.InteropServices.DllImport("imm32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int ImmGetCompositionStringW(IntPtr himc, int index, byte[]? buf, int len);

    private static readonly HashSet<TopLevel> Hooked = [];

    private static void HookWndProc(TopLevel top)
    {
        if (!Hooked.Add(top)) return;
        try
        {
            var t = typeof(Control).Assembly.GetTypes().FirstOrDefault(x => x.Name == "Win32Properties");
            var add = t?.GetMethod("AddWndProcHookCallback");
            if (add is null) { Log("Win32Properties.AddWndProcHookCallback not found"); return; }
            var dt = add.GetParameters()[1].ParameterType;
            var d = Delegate.CreateDelegate(dt, typeof(ImeDiag).GetMethod(nameof(WndProcHook), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!);
            add.Invoke(null, [top, d]);
            Log("WndProc hook installed");
        }
        catch (Exception ex) { Log($"WndProc hook failed: {ex.GetType().Name} {ex.Message}"); }
    }

    private static string CompStr(IntPtr hWnd, int index)
    {
        IntPtr himc = ImmGetContext(hWnd);
        if (himc == IntPtr.Zero) return "(no himc)";
        try
        {
            int n = ImmGetCompositionStringW(himc, index, null, 0);
            if (n <= 0) return "(empty)";
            var buf = new byte[n];
            ImmGetCompositionStringW(himc, index, buf, n);
            return Printable(Encoding.Unicode.GetString(buf));
        }
        finally { ImmReleaseContext(hWnd, himc); }
    }

    private static IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        try
        {
            switch (msg)
            {
                case 0x010D: Log("WM_IME_STARTCOMPOSITION"); break;
                case 0x010E: Log($"WM_IME_ENDCOMPOSITION  compStr={CompStr(hWnd, 0x0008)} resultStr={CompStr(hWnd, 0x0800)}"); break;
                case 0x010F:
                    long f = lParam.ToInt64();
                    Log($"WM_IME_COMPOSITION wParam=U+{wParam.ToInt64():X4} flags=0x{f:X} (RESULTSTR={(f & 0x800) != 0} COMPSTR={(f & 0x8) != 0}) compStr={CompStr(hWnd, 0x0008)} resultStr={CompStr(hWnd, 0x0800)}");
                    break;
                case 0x0282: Log($"WM_IME_NOTIFY wParam=0x{wParam.ToInt64():X} ({NotifyName(wParam.ToInt64())})"); break;
                case 0x0286: Log($"WM_IME_CHAR wParam=U+{wParam.ToInt64():X4}"); break;
                case 0x0102: Log($"WM_CHAR wParam=U+{wParam.ToInt64():X4}"); break;
            }
        }
        catch { /* 기록 실패는 무시 */ }
        return IntPtr.Zero;
    }

    private static string NotifyName(long w) => w switch
    {
        0x1 => "CLOSESTATUSWINDOW", 0x2 => "OPENSTATUSWINDOW", 0x3 => "CHANGECANDIDATE", 0x4 => "CLOSECANDIDATE", 0x5 => "OPENCANDIDATE",
        0x6 => "SETCONVERSIONMODE", 0x8 => "SETOPENSTATUS", 0xF => "PRIVATE", _ => "?"
    };

    private static string FocusedName(Visual v) =>
        TopLevel.GetTopLevel(v)?.FocusManager?.GetFocusedElement()?.GetType().Name ?? "(null)";

    private static bool IsComposing(TextBox box) =>
        box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault() is { } p && !string.IsNullOrEmpty(p.PreeditText);

    private static TextPresenter? _hooked;

    private static void HookPresenter(TextBox box)
    {
        var p = box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
        if (p is null || ReferenceEquals(p, _hooked)) return;
        _hooked = p;
        p.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextPresenter.PreeditTextProperty) Log($"Preedit changed -> {Printable(p.PreeditText)}");
        };
        Log("presenter hooked");
    }
}
#endif
