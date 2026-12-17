using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;

namespace PdfEditor.App.Viewer;

/// <summary>
/// 한글 입력기(Windows IMM32) 후보창에서 한자·특수문자를 골랐는데 원래 조합 글자(ㅎ)만 들어가던 문제의 보정(2026-12-17).
/// 후보를 고르면 Windows는 "후보창 닫힘 → 조합 종료(WM_IME_ENDCOMPOSITION) → 고른 글자가 든 결과(WM_IME_COMPOSITION, GCS_RESULTSTR)" 순으로 보낸다.
/// Avalonia는 조합 종료에서 저장해 둔 원래 글자를 확정하고 조합 상태를 끝내므로, 뒤따르는 결과 메시지는 "조합 중이 아님"으로 버려진다.
/// 그래서 후보창을 닫은 직후에 오는 조합 종료 중 결과 글자가 이미 준비된 것만 삼켜 두었다가, 결과 메시지가 Avalonia에서 처리된 뒤에 조합 종료를 다시 보낸다.
/// 결과가 끝내 오지 않으면 일정 시간 뒤 조합 종료를 다시 보내 조합 상태가 멈추지 않게 한다. 그 밖의 모든 메시지는 건드리지 않는다.
/// </summary>
public sealed class ImeCommitOrderFix
{
    private const uint WM_IME_ENDCOMPOSITION = 0x010E, WM_IME_COMPOSITION = 0x010F, WM_IME_NOTIFY = 0x0282;
    private const long IMN_CLOSECANDIDATE = 4, GCS_RESULTSTR = 0x800;
    public const int FallbackMs = 300;

    private readonly Func<IntPtr, string?> _readResult;
    private readonly Action<IntPtr> _postEnd;
    private readonly Action<Action> _later;
    private bool _candidateJustClosed, _deferred, _passNextEnd;

    /// <param name="readResult">조합 종료 시점의 결과 글자(없으면 null/빈 글)</param>
    /// <param name="postEnd">창에 WM_IME_ENDCOMPOSITION을 다시 보낸다</param>
    /// <param name="later">FallbackMs 뒤에 UI 스레드에서 실행할 일을 예약한다</param>
    public ImeCommitOrderFix(Func<IntPtr, string?> readResult, Action<IntPtr> postEnd, Action<Action> later)
    {
        _readResult = readResult;
        _postEnd = postEnd;
        _later = later;
    }

    /// <summary>창 메시지를 본다. true면 이 메시지를 Avalonia에 넘기지 않는다(삼킴).</summary>
    public bool Handle(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_IME_NOTIFY:
                if (wParam.ToInt64() == IMN_CLOSECANDIDATE) _candidateJustClosed = true;
                return false;

            case WM_IME_ENDCOMPOSITION:
                if (_passNextEnd) { _passNextEnd = false; _candidateJustClosed = false; return false; }
                bool afterCandidate = _candidateJustClosed;
                _candidateJustClosed = false;
                if (!afterCandidate || string.IsNullOrEmpty(_readResult(hWnd))) return false;
                _deferred = true;
                _later(() => Replay(hWnd));
                return true;

            case WM_IME_COMPOSITION:
                if (_deferred && (lParam.ToInt64() & GCS_RESULTSTR) != 0) Replay(hWnd);
                return false;

            default:
                return false;
        }
    }

    private void Replay(IntPtr hWnd)
    {
        if (!_deferred) return;
        _deferred = false;
        _passNextEnd = true;
        _postEnd(hWnd);
    }

    // ---- Windows 연결 ----

    [DllImport("imm32.dll")] private static extern IntPtr ImmGetContext(IntPtr hWnd);
    [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr himc);
    [DllImport("imm32.dll", CharSet = CharSet.Unicode)] private static extern int ImmGetCompositionStringW(IntPtr himc, int index, byte[]? buf, int len);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static string? ReadResultString(IntPtr hWnd)
    {
        IntPtr himc = ImmGetContext(hWnd);
        if (himc == IntPtr.Zero) return null;
        try
        {
            int n = ImmGetCompositionStringW(himc, (int)GCS_RESULTSTR, null, 0);
            if (n <= 0) return null;
            var buf = new byte[n];
            ImmGetCompositionStringW(himc, (int)GCS_RESULTSTR, buf, n);
            return Encoding.Unicode.GetString(buf);
        }
        finally { ImmReleaseContext(hWnd, himc); }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopLevel, ImeCommitOrderFix> Installed = new();

    /// <summary>
    /// 창에 보정을 단다(Windows만, 한 창에 한 번). Avalonia의 창 메시지 훅(Win32Properties)을 쓰며, 없거나 실패하면 아무것도 하지 않는다(앱은 그대로 동작).
    /// </summary>
    public static void Install(TopLevel top)
    {
        if (!OperatingSystem.IsWindows() || Installed.TryGetValue(top, out _)) return;
        try
        {
            var t = typeof(Control).Assembly.GetTypes().FirstOrDefault(x => x.Name == "Win32Properties");
            var add = t?.GetMethod("AddWndProcHookCallback");
            if (add is null) return;
            var fix = new ImeCommitOrderFix(
                ReadResultString,
                h => PostMessageW(h, WM_IME_ENDCOMPOSITION, IntPtr.Zero, IntPtr.Zero),
                a => Avalonia.Threading.DispatcherTimer.RunOnce(a, TimeSpan.FromMilliseconds(FallbackMs)));
            var holder = new Hook(fix);
            var dt = add.GetParameters()[1].ParameterType;
            var d = Delegate.CreateDelegate(dt, holder, typeof(Hook).GetMethod(nameof(Hook.Callback))!);
            add.Invoke(null, [top, d]);
            Installed.Add(top, fix);
        }
        catch (Exception) { /* 보정을 못 달아도 입력은 기존처럼 동작한다 */ }
    }

    private sealed class Hook(ImeCommitOrderFix fix)
    {
        public IntPtr Callback(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            try { if (fix.Handle(hWnd, msg, wParam, lParam)) handled = true; }
            catch (Exception) { /* 훅은 앱을 멈추지 않는다 */ }
            return IntPtr.Zero;
        }
    }
}
