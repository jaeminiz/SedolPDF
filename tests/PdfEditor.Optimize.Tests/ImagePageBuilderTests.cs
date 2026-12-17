using Pdf.Native;
using SkiaSharp;

namespace PdfEditor.Optimize.Tests;

public sealed class ImagePageBuilderTests : IDisposable
{
    private readonly PdfiumThread _t = new();

    public void Dispose() => _t.Dispose();

    /// <summary>왼쪽 절반 빨강·오른쪽 절반 파랑인 w×h 그림.</summary>
    private static SKBitmap TwoColor(int w, int h)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Red);
        using var p = new SKPaint { Color = SKColors.Blue };
        c.DrawRect(w / 2f, 0, w / 2f, h, p);
        return bmp;
    }

    private static byte[] Encode(SKBitmap bmp, SKEncodedImageFormat f, int q = 90)
    {
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(f, q).ToArray();
    }

    /// <summary>만든 PDF 한 쪽을 쪽 크기와 같은 픽셀(1pt = 1px)로 그려 (너비, 높이, BGRA)를 돌려준다.</summary>
    private (int W, int H, byte[] Bgra) RenderFirstPage(byte[] pdf)
    {
        return _t.InvokeAsync(() =>
        {
            using var doc = PdfDocument.OpenBytes(_t, pdf);
            Assert.Equal(1, doc.PageCount);
            using var page = doc.LoadPage(0);
            var b = page.BoundsPt;
            int w = (int)Math.Round(b.Width), h = (int)Math.Round(b.Height);
            return (w, h, page.RenderTile(1.0, 0, 0, w, h, false));
        }).GetAwaiter().GetResult();
    }

    private static (byte R, byte G, byte B) Px(byte[] bgra, int w, int x, int y)
    {
        int i = (y * w + x) * 4;
        return (bgra[i + 2], bgra[i + 1], bgra[i]);
    }

    [Fact]
    public void Png_LandscapeImage_BecomesLandscapeA4FittedPage()
    {
        using var bmp = TwoColor(400, 200);
        var r = ImagePageBuilder.Build(Encode(bmp, SKEncodedImageFormat.Png));
        Assert.Equal(842.0, r.WidthPt, 1);
        Assert.Equal(421.0, r.HeightPt, 1);   // 2:1 비율을 지킨다
        var (w, h, px) = RenderFirstPage(r.Pdf);
        var left = Px(px, w, w / 4, h / 2);
        var right = Px(px, w, 3 * w / 4, h / 2);
        Assert.True(left.R > 200 && left.B < 60, "왼쪽은 빨강");
        Assert.True(right.B > 200 && right.R < 60, "오른쪽은 파랑");
    }

    [Fact]
    public void Png_PortraitImage_FitsPortraitA4()
    {
        using var bmp = TwoColor(300, 600);
        var r = ImagePageBuilder.Build(Encode(bmp, SKEncodedImageFormat.Png));
        Assert.Equal(421.0, r.WidthPt, 1);
        Assert.Equal(842.0, r.HeightPt, 1);
    }

    [Fact]
    public void Jpeg_WithoutRotation_IsEmbeddedAsIs()
    {
        using var bmp = TwoColor(320, 240);
        byte[] jpeg = Encode(bmp, SKEncodedImageFormat.Jpeg);
        var r = ImagePageBuilder.Build(jpeg);
        var s = System.Text.Encoding.Latin1.GetString(r.Pdf);
        Assert.Contains("/DCTDecode", s);
        Assert.DoesNotContain("/FlateDecode /ColorSpace", s);
        // 원본 JPEG 바이트가 그대로 들어 있다.
        Assert.True(IndexOf(r.Pdf, jpeg) >= 0);
        var (w, h, px) = RenderFirstPage(r.Pdf);
        Assert.True(Px(px, w, w / 4, h / 2).R > 180);
    }

    [Fact]
    public void Gif_TransparentPixels_AreFlattenedOntoWhite()
    {
        using var bmp = new SKBitmap(new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp)) c.Clear(SKColors.Transparent);
        var r = ImagePageBuilder.Build(Encode(bmp, SKEncodedImageFormat.Png));
        var (w, h, px) = RenderFirstPage(r.Pdf);
        var p = Px(px, w, w / 2, h / 2);
        Assert.True(p.R > 245 && p.G > 245 && p.B > 245, "투명한 곳은 흰색");
    }

    [Fact]
    public void NotAnImage_Throws()
    {
        Assert.Throws<InvalidDataException>(() => ImagePageBuilder.Build([1, 2, 3, 4, 5, 6, 7, 8]));
    }

    [Theory]
    [InlineData("a.PNG", true)]
    [InlineData("a.jpeg", true)]
    [InlineData("a.pdf", false)]
    [InlineData("a", false)]
    public void IsImagePath(string path, bool expected) => Assert.Equal(expected, ImagePageBuilder.IsImagePath(path));

    [Theory]
    [InlineData(SKEncodedOrigin.TopLeft, 4, 2, 0, 0, 0, 0)]   // 원본 (0,0) → 그대로
    [InlineData(SKEncodedOrigin.TopRight, 4, 2, 0, 0, 4, 0)]  // 좌우 뒤집기: 왼쪽 위 → 오른쪽 위
    [InlineData(SKEncodedOrigin.BottomRight, 4, 2, 0, 0, 4, 2)]
    [InlineData(SKEncodedOrigin.RightTop, 4, 2, 0, 0, 2, 0)]  // 시계 방향 90도: 왼쪽 위 → 오른쪽 위(높이 2가 새 너비)
    [InlineData(SKEncodedOrigin.LeftBottom, 4, 2, 0, 0, 0, 4)] // 반시계 90도: 왼쪽 위 → 왼쪽 아래
    public void OriginMatrix_MapsTopLeftCorner(SKEncodedOrigin o, int w, int h, float x, float y, float ex, float ey)
    {
        var m = ImagePageBuilder.OriginMatrix(o, w, h);
        var p = m.MapPoint(x, y);
        Assert.Equal(ex, p.X, 3);
        Assert.Equal(ey, p.Y, 3);
    }

    [Fact]
    public void TryReadJpeg_RejectsNonJpegAndReadsComponents()
    {
        Assert.False(ImagePageBuilder.TryReadJpeg([0x89, 0x50, 0x4E, 0x47], out _));
        using var bmp = TwoColor(64, 64);
        Assert.True(ImagePageBuilder.TryReadJpeg(Encode(bmp, SKEncodedImageFormat.Jpeg), out int comps));
        Assert.Equal(3, comps);
    }

    private static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Length; i++)
        {
            if (hay[i] != needle[0]) continue;
            if (hay.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        }
        return -1;
    }
}
