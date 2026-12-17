using Avalonia.Threading;
using Pdf.Native;
using PdfEditor.App.Documents;
using PdfEditor.App.Tests.Viewer.Annotations;
using PdfEditor.Document;
using PdfEditor.TestFixtures;
using SkiaSharp;

namespace PdfEditor.App.Tests.Documents;

/// <summary>이미지로 내보내기(파일 → 다른 형식으로 저장): 파일 이름, JPEG 변환, 쪽을 실제로 그려 파일로 쓰는 흐름. 대화상자는 가짜로 바꾼다(화면 동작은 검증 필요).</summary>
public sealed class ImageExportTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pdfeditor-imgexp-" + Guid.NewGuid().ToString("N"));
    private readonly PdfiumThread _t = new();
    private readonly List<DocumentSession> _sessions = [];

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        ImageExportWorkflow.LastFolder = null;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        ImageExportWorkflow.LastFolder = null;
        foreach (var s in _sessions) await s.DisposeAsync();
        _t.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private async Task<DocumentSession> OpenAsync(int pages = 3)
    {
        string p = Path.Combine(_dir, "doc.pdf");
        TestPdfFactory.CreateLabeled(p, Enumerable.Range(0, pages).Select(i => (200f + 20 * i, 100f)).ToList());
        var s = await DocumentSession.OpenAsync(_t, p, null);
        _sessions.Add(s);
        return s;
    }

    private static void Pump(Func<bool> done, int ms = 20000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Dispatcher.UIThread.RunJobs();
            if (done()) return;
            Thread.Sleep(15);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(done(), "timed out");
    }

    private sealed class FakeDialogs(ImageExportRequest? answer, bool overwrite = true) : IImageExportDialogs
    {
        public int OverwriteAsks { get; private set; }
        public int? ExistingReported { get; private set; }
        public (string Folder, int Pages, int Current)? Asked { get; private set; }
        public Task<ImageExportRequest?> AskAsync(string defaultFolder, int pageCount, int currentPage)
        {
            Asked = (defaultFolder, pageCount, currentPage);
            return Task.FromResult(answer);
        }
        public Task<bool> ConfirmOverwriteAsync(int existingCount)
        {
            OverwriteAsks++;
            ExistingReported = existingCount;
            return Task.FromResult(overwrite);
        }
    }

    [Theory]
    [InlineData(1, 9, ImageExportFormat.Png, "doc_001.png")]
    [InlineData(12, 120, ImageExportFormat.Jpeg, "doc_012.jpg")]
    [InlineData(5, 1200, ImageExportFormat.Png, "doc_0005.png")]
    public void FileName_PadsPageNumber(int page, int count, ImageExportFormat f, string expected) =>
        Assert.Equal(expected, ImageExportWorkflow.FileName("doc", page, count, f));

    [Fact]
    public void PngToJpeg_ProducesJpegOfSameSize()
    {
        using var bmp = new SKBitmap(new SKImageInfo(40, 30, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp)) c.Clear(SKColors.Transparent);
        using var img = SKImage.FromBitmap(bmp);
        byte[] png = img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
        byte[] jpg = ImageExportWorkflow.PngToJpeg(png, 80);
        Assert.Equal(0xFF, jpg[0]);
        Assert.Equal(0xD8, jpg[1]);
        using var back = SKBitmap.Decode(jpg);
        Assert.Equal((40, 30), (back.Width, back.Height));
        var px = back.GetPixel(20, 15);
        Assert.True(px.Red > 240 && px.Green > 240 && px.Blue > 240, "투명한 곳은 흰색으로 합쳐진다");
    }

    [Fact]
    public async Task Workflow_ExportsChosenPagesAsPng_AtRequestedResolution()
    {
        var s = await OpenAsync();
        var prompts = new FakePrompts();
        string outDir = Path.Combine(_dir, "out");
        var dialogs = new FakeDialogs(new ImageExportRequest([0, 2], ImageExportFormat.Png, 72, 90, outDir));
        var wf = new ImageExportWorkflow(dialogs, prompts);
        HeadlessUi.Run(() =>
        {
            var task = wf.RunAsync(s, "doc.pdf", s.FilePath, 1);
            Pump(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
            return 0;
        });
        Assert.Equal((_dir, 3, 2), dialogs.Asked);   // 저장된 문서면 그 폴더가 기본, 현재 쪽은 1부터
        Assert.Equal(["doc_001.png", "doc_003.png"], Directory.GetFiles(outDir).Select(f => Path.GetFileName(f)!).Order().ToArray());
        using var first = SKBitmap.Decode(Path.Combine(outDir, "doc_001.png"));
        using var third = SKBitmap.Decode(Path.Combine(outDir, "doc_003.png"));
        Assert.Equal(200, first.Width);   // 72dpi = 1쪽 pt당 1픽셀
        Assert.Equal(100, first.Height);
        Assert.Equal(240, third.Width);
        Assert.Single(prompts.Infos);
    }

    [Fact]
    public async Task Workflow_ExistingFiles_AskOverwrite_DeclineLeavesThemUntouched()
    {
        var s = await OpenAsync(1);
        string outDir = Path.Combine(_dir, "out");
        Directory.CreateDirectory(outDir);
        string existing = Path.Combine(outDir, "doc_001.jpg");
        File.WriteAllText(existing, "keep");
        var dialogs = new FakeDialogs(new ImageExportRequest([0], ImageExportFormat.Jpeg, 72, 90, outDir), overwrite: false);
        var prompts = new FakePrompts();
        var wf = new ImageExportWorkflow(dialogs, prompts);
        HeadlessUi.Run(() =>
        {
            var task = wf.RunAsync(s, "doc.pdf", s.FilePath, 0);
            Pump(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
            return 0;
        });
        Assert.Equal(1, dialogs.ExistingReported);
        Assert.Equal("keep", File.ReadAllText(existing));
        Assert.Empty(prompts.Infos);
        Assert.Equal(0, prompts.ProgressRuns);
    }

    [Fact]
    public async Task Workflow_NextRun_OffersTheFolderUsedLastTime()
    {
        var s = await OpenAsync(1);
        string outDir = Path.Combine(_dir, "chosen");
        var first = new FakeDialogs(new ImageExportRequest([0], ImageExportFormat.Png, 72, 90, outDir));
        var second = new FakeDialogs(null);
        HeadlessUi.Run(() =>
        {
            foreach (var d in new[] { first, second })
            {
                var task = new ImageExportWorkflow(d, new FakePrompts()).RunAsync(s, "doc.pdf", s.FilePath, 0);
                Pump(() => task.IsCompleted);
                task.GetAwaiter().GetResult();
            }
            return 0;
        });
        Assert.Equal(_dir, first.Asked!.Value.Folder);
        Assert.Equal(outDir, second.Asked!.Value.Folder);
    }

    [Fact]
    public async Task Workflow_Cancelled_ChangesNothing()
    {
        var s = await OpenAsync(1);
        var prompts = new FakePrompts();
        var wf = new ImageExportWorkflow(new FakeDialogs(null), prompts);
        HeadlessUi.Run(() =>
        {
            var task = wf.RunAsync(s, "doc.pdf", s.FilePath, 0);
            Pump(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
            return 0;
        });
        Assert.Empty(prompts.Infos);
        Assert.False(Directory.Exists(Path.Combine(_dir, "out")));
    }
}
