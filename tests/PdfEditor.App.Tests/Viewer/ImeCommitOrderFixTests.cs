using PdfEditor.App.Viewer;

namespace PdfEditor.App.Tests.Viewer;

/// <summary>
/// 한글 입력기 후보창(한자키)에서 고른 글자가 입력칸에 들어가지 않던 문제(2026-12-17 사용자 보고, 로그로 확인):
/// Windows는 후보를 고르면 "후보창 닫힘 → 조합 종료 → 고른 글자를 담은 결과 메시지" 순으로 보내는데, Avalonia는 조합 종료에서 미리 저장한 원래 글자(ㅎ)를 확정하고
/// 조합 상태를 끝내 뒤따르는 결과 메시지를 버린다. 보정: 후보창을 닫은 직후의 조합 종료(고른 글자가 이미 준비됨)는 삼켰다가, 결과 메시지 뒤로 미룬다.
/// 실제 입력기와의 동작은 사람이 확인해야 한다(여기서는 메시지 순서 판정만 확인).
/// </summary>
public sealed class ImeCommitOrderFixTests
{
    private const uint End = 0x010E, Comp = 0x010F, Notify = 0x0282;
    private static readonly IntPtr H = new(42);

    private sealed class Rig
    {
        public readonly List<string> Posted = [];
        public readonly List<Action> Timers = [];
        public string? ResultAtEnd = "Φ";
        public readonly ImeCommitOrderFix Fix;
        public Rig() => Fix = new ImeCommitOrderFix(_ => ResultAtEnd, h => Posted.Add("END"), a => Timers.Add(a));
        public bool Send(uint msg, long w = 0, long l = 0) => Fix.Handle(H, msg, new IntPtr(w), new IntPtr(l));
    }

    [Fact]
    public void CandidatePicked_EndIsSwallowed_ThenReplayedAfterResultMessage()
    {
        var r = new Rig();
        Assert.False(r.Send(Notify, 4));            // 후보창 닫힘
        Assert.True(r.Send(End));                   // 조합 종료: 삼킨다
        Assert.Empty(r.Posted);
        Assert.False(r.Send(Comp, 0x3A6, 0x800));   // 결과 메시지: Avalonia가 그대로 처리하게 둔다
        Assert.Equal(["END"], r.Posted);            // 그 뒤에 조합 종료를 다시 보낸다
        Assert.False(r.Send(End));                  // 다시 온 조합 종료는 그대로 통과
        Assert.False(r.Send(End));                  // 그 뒤의 조합 종료는 보통 처리(삼킨 것 없음)
    }

    [Fact]
    public void NormalEnd_WithoutCandidateList_IsNeverTouched()
    {
        var r = new Rig();
        Assert.False(r.Send(End));
        Assert.False(r.Send(Comp, 0xAC00, 0x800));
        Assert.Empty(r.Posted);
    }

    [Fact]
    public void EndAfterCandidateClose_WithNoResult_IsNotDeferred()
    {
        var r = new Rig { ResultAtEnd = null };      // 후보창만 닫고(Esc) 결과가 없으면 건드리지 않는다
        Assert.False(r.Send(Notify, 4));
        Assert.False(r.Send(End));
        Assert.Empty(r.Posted);
    }

    [Fact]
    public void CandidateCloseFlag_IsUsedOnce()
    {
        var r = new Rig();
        r.Send(Notify, 4);
        Assert.True(r.Send(End));
        r.Send(Comp, 0x3A6, 0x800);
        r.Send(End);                                 // 다시 온 것
        Assert.False(r.Send(End));                   // 후보창 신호 없이 온 다음 종료는 통과
    }

    [Fact]
    public void ResultNeverArrives_FallbackTimerReplaysEnd()
    {
        var r = new Rig();
        r.Send(Notify, 4);
        Assert.True(r.Send(End));
        Assert.Single(r.Timers);
        r.Timers[0]();                               // 시간이 지나도 결과가 안 오면
        Assert.Equal(["END"], r.Posted);             // 조합 상태가 멈추지 않게 종료를 다시 보낸다
        Assert.False(r.Send(End));                   // 그 종료는 통과
        r.Timers[0]();                               // 이미 처리됐으면 두 번 보내지 않는다
        Assert.Single(r.Posted);
    }

    [Fact]
    public void CompositionWithoutResultFlag_DoesNotReplay()
    {
        var r = new Rig();
        r.Send(Notify, 4);
        r.Send(End);
        r.Send(Comp, 0x314E, 0x8);                   // 조합 글자만 바뀜(결과 없음)
        Assert.Empty(r.Posted);
        r.Send(Comp, 0x3A6, 0x800);
        Assert.Single(r.Posted);
    }
}
