using Avalonia.Media.Imaging;
using Pdf.Native;
using PdfEditor.App.Resources;
using PdfEditor.App.Viewer;
using PdfEditor.Document;
using SkiaSharp;

namespace PdfEditor.App.Documents;

public enum ImageExportFormat { Png, Jpeg }

/// <summary>내보내기 대화상자의 결과. PageIndices는 쪽 번호(0부터), Folder는 저장할 폴더.</summary>
public sealed record ImageExportRequest(IReadOnlyList<int> PageIndices, ImageExportFormat Format, int Dpi, int JpegQuality, string Folder);

/// <summary>이미지로 내보내기의 대화상자들. 실제 구현은 Dialogs/AvaloniaImageExportDialogs, 시험에서는 가짜로 바꾼다.</summary>
public interface IImageExportDialogs
{
    /// <summary>무엇을 어떻게 내보낼지 묻는다. 취소하면 null. currentPage는 1부터.</summary>
    Task<ImageExportRequest?> AskAsync(string defaultFolder, int pageCount, int currentPage);

    /// <summary>같은 이름의 파일이 이미 있을 때 덮어쓸지 묻는다.</summary>
    Task<bool> ConfirmOverwriteAsync(int existingCount);
}

/// <summary>
/// 파일 → 다른 형식으로 저장 → 이미지로 내보내기. 고른 쪽을 화면과 같은 모양(주석 포함)으로 그려 PNG 또는 JPEG 파일로 저장한다.
/// 파일 이름은 "문서이름_001.png"(쪽 번호). UI 스레드에서 부른다.
/// </summary>
public sealed class ImageExportWorkflow(IImageExportDialogs ui, IUserPrompts prompts)
{
    /// <summary>docName은 문서 표시 이름(확장자 포함 가능), docPath는 저장된 문서면 그 경로(기본 폴더용).</summary>
    public async Task RunAsync(DocumentSession s, string docName, string? docPath, int currentPageIndex)
    {
        int count = s.Pages.Length;
        if (count == 0) return;
        string folder = DefaultFolder(docPath);
        var req = await ui.AskAsync(folder, count, Math.Clamp(currentPageIndex, 0, count - 1) + 1);
        if (req is null || req.PageIndices.Count == 0) return;
        LastFolder = req.Folder;   // 다음에 열 때 이 폴더가 기본으로 뜬다

        string baseName = SafeName(Path.GetFileNameWithoutExtension(docName));
        var targets = req.PageIndices.Select(i => (Index: i, Path: Path.Combine(req.Folder, FileName(baseName, i + 1, count, req.Format)))).ToList();
        Directory.CreateDirectory(req.Folder);
        int existing = targets.Count(t => File.Exists(t.Path));
        if (existing > 0 && !await ui.ConfirmOverwriteAsync(existing)) return;

        int done = 0;
        bool finished = await prompts.RunWithProgressAsync(Strings.Msg_ExpProgressTitle, Strings.Msg_ExpProgress, targets.Count, async (progress, ct) =>
        {
            foreach (var (index, path) in targets)
            {
                ct.ThrowIfCancellationRequested();
                await ExportPageAsync(s, index, path, req.Format, req.Dpi, req.JpegQuality).ConfigureAwait(true);
                progress.Report(++done);
            }
        });
        if (finished) await prompts.ShowInfoAsync(string.Format(Strings.Msg_ExpDone, done, req.Folder));
        else await prompts.ShowInfoAsync(string.Format(Strings.Msg_ExpCancelled, done));
    }

    /// <summary>한 쪽을 그려 path에 쓴다(있으면 덮어씀).</summary>
    public static async Task ExportPageAsync(DocumentSession s, int pageIndex, string path, ImageExportFormat format, int dpi, int jpegQuality)
    {
        var id = s.Pages[pageIndex].Id;
        using var rtb = await SnapshotRenderer.RenderAsync(s, id, new PdfRectF(-100000, -100000, 100000, 100000), dpi / 72.0)
            ?? throw new InvalidOperationException("The page could not be rendered.");
        byte[] bytes = Encode(rtb, format, jpegQuality);
        await File.WriteAllBytesAsync(path, bytes);
    }

    public static byte[] Encode(RenderTargetBitmap bmp, ImageExportFormat format, int jpegQuality)
    {
        using var png = new MemoryStream();
        bmp.Save(png, new PngBitmapEncoderOptions());
        return format == ImageExportFormat.Png ? png.ToArray() : PngToJpeg(png.ToArray(), jpegQuality);
    }

    /// <summary>PNG 바이트를 JPEG로 바꾼다(흰 바탕에 합쳐 투명 부분이 검게 되지 않게 한다).</summary>
    public static byte[] PngToJpeg(byte[] png, int quality)
    {
        using var src = SKBitmap.Decode(png) ?? throw new InvalidDataException("PNG could not be decoded.");
        using var flat = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(flat))
        {
            c.Clear(SKColors.White);
            c.DrawBitmap(src, 0, 0);
        }
        using var img = SKImage.FromBitmap(flat);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 1, 100)) ?? throw new InvalidOperationException("JPEG encoding failed.");
        return data.ToArray();
    }

    /// <summary>"이름_007.png" — 쪽 번호는 문서 쪽 수의 자릿수(최소 3자리)로 0을 채운다.</summary>
    public static string FileName(string baseName, int pageNumber, int pageCount, ImageExportFormat format)
    {
        int digits = Math.Max(3, pageCount.ToString().Length);
        return $"{baseName}_{pageNumber.ToString().PadLeft(digits, '0')}{(format == ImageExportFormat.Png ? ".png" : ".jpg")}";
    }

    private static string SafeName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "page" : name.Trim();
    }

    /// <summary>직전에 내보낸 폴더(앱을 켠 동안 기억, 2026-12-17 사용자 요청). 없어졌으면 무시한다.</summary>
    public static string? LastFolder { get; set; }

    private static string DefaultFolder(string? docPath)
    {
        if (!string.IsNullOrEmpty(LastFolder) && Directory.Exists(LastFolder)) return LastFolder;
        if (!string.IsNullOrEmpty(docPath) && Path.GetDirectoryName(docPath) is { Length: > 0 } dir && Directory.Exists(dir)) return dir;
        return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
    }
}
