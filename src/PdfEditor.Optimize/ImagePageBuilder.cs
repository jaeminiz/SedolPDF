using System.IO.Compression;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;

namespace PdfEditor.Optimize;

/// <summary>이미지 한 장으로 만든 한 쪽짜리 PDF와 그 쪽 크기(pt).</summary>
public sealed record ImagePagePdf(byte[] Pdf, double WidthPt, double HeightPt);

/// <summary>
/// 이미지 파일(PNG·JPEG·BMP·GIF·WebP)을 쪽 한 장짜리 PDF로 바꾼다 — 쪽 삽입에 이미지를 바로 넣을 때 쓴다.
/// 쪽은 이미지와 같은 가로세로 비율로, A4 안에 꽉 차게 맞춘다(가로로 긴 그림이면 가로 A4). 사진의 회전 정보(EXIF)를 따른다.
/// 회전이 없고 RGB·회색인 JPEG는 원본 바이트를 그대로 넣어 화질과 용량을 지킨다. 그 밖의 형식은 흰 바탕에 합쳐 무손실(Flate)로 넣는다.
/// </summary>
public static class ImagePageBuilder
{
    /// <summary>쪽 삽입에서 이미지로 받는 확장자(소문자).</summary>
    public static readonly IReadOnlyList<string> Extensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];

    public static bool IsImagePath(string path) =>
        Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    private const double A4Short = 595.0, A4Long = 842.0;

    /// <summary>읽을 수 없는 이미지면 InvalidDataException.</summary>
    public static ImagePagePdf Build(byte[] imageBytes)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(imageBytes))
            ?? throw new InvalidDataException("Unsupported or corrupt image.");
        var origin = codec.EncodedOrigin;
        bool swap = origin >= SKEncodedOrigin.LeftTop;
        int srcW = codec.Info.Width, srcH = codec.Info.Height;
        int w = swap ? srcH : srcW, h = swap ? srcW : srcH;
        if (w <= 0 || h <= 0) throw new InvalidDataException("Empty image.");

        var (pageW, pageH) = FitA4(w, h);
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = new XUnitPt(pageW);
        page.Height = new XUnitPt(pageH);

        var img = new PdfDictionary(doc);
        img.Elements["/Type"] = new PdfName("/XObject");
        img.Elements["/Subtype"] = new PdfName("/Image");
        img.Elements["/Width"] = new PdfInteger(w);
        img.Elements["/Height"] = new PdfInteger(h);
        img.Elements["/BitsPerComponent"] = new PdfInteger(8);

        if (origin == SKEncodedOrigin.TopLeft && TryReadJpeg(imageBytes, out int comps))
        {
            img.Elements["/ColorSpace"] = new PdfName(comps == 1 ? "/DeviceGray" : "/DeviceRGB");
            img.Elements["/Filter"] = new PdfName("/DCTDecode");
            img.CreateStream(imageBytes);
        }
        else
        {
            img.Elements["/ColorSpace"] = new PdfName("/DeviceRGB");
            img.Elements["/Filter"] = new PdfName("/FlateDecode");
            img.CreateStream(Deflate(FlattenRgb(codec, origin, w, h)));
        }
        doc.Internals.AddObject(img);
        var xo = new PdfDictionary(doc);
        xo.Elements["/Im0"] = img.Reference!;
        page.Resources.Elements["/XObject"] = xo;
        string ops = FormattableString.Invariant($"q {pageW:0.####} 0 0 {pageH:0.####} 0 0 cm /Im0 Do Q\n");
        page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(ops));

        using var ms = new MemoryStream();
        doc.Save(ms, false);
        return new ImagePagePdf(ms.ToArray(), pageW, pageH);
    }

    /// <summary>이미지 비율을 지키며 A4(그림 방향에 맞춰 세로 또는 가로) 안에 꽉 차는 쪽 크기.</summary>
    internal static (double W, double H) FitA4(int w, int h)
    {
        double maxW = w >= h ? A4Long : A4Short, maxH = w >= h ? A4Short : A4Long;
        double s = Math.Min(maxW / w, maxH / h);
        return (w * s, h * s);
    }

    /// <summary>JPEG이면 true와 색 성분 수(1·3). 성분이 4(CMYK)거나 8비트가 아니면 false — 그런 파일은 다시 그려서 넣는다.</summary>
    internal static bool TryReadJpeg(byte[] b, out int components)
    {
        components = 0;
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return false;
        int i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF) { i++; continue; }
            int m = b[i + 1];
            if (m == 0xFF) { i++; continue; }
            if (m is 0x01 or (>= 0xD0 and <= 0xD8)) { i += 2; continue; }
            int len = (b[i + 2] << 8) | b[i + 3];
            bool sof = m is >= 0xC0 and <= 0xCF && m is not (0xC4 or 0xC8 or 0xCC);
            if (sof)
            {
                if (i + 10 > b.Length) return false;
                int precision = b[i + 4], comps = b[i + 9];
                if (precision != 8 || comps is not (1 or 3)) return false;
                components = comps;
                return true;
            }
            if (m == 0xDA) return false;   // 화면 데이터가 시작될 때까지 SOF가 없음
            i += 2 + len;
        }
        return false;
    }

    private static byte[] FlattenRgb(SKCodec codec, SKEncodedOrigin origin, int w, int h)
    {
        using var src = SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidDataException("Image could not be decoded.");
        using var dst = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(dst))
        {
            canvas.Clear(SKColors.White);
            canvas.SetMatrix(OriginMatrix(origin, src.Width, src.Height));
            canvas.DrawBitmap(src, 0, 0);
        }
        var px = dst.GetPixelSpan();
        var rgb = new byte[w * h * 3];
        int rowBytes = dst.RowBytes;
        for (int y = 0; y < h; y++)
        {
            int s = y * rowBytes, d = y * w * 3;
            for (int x = 0; x < w; x++, s += 4, d += 3)
            {
                rgb[d] = px[s]; rgb[d + 1] = px[s + 1]; rgb[d + 2] = px[s + 2];
            }
        }
        return rgb;
    }

    /// <summary>EXIF 방향 값 → 원본(w×h) 좌표를 똑바로 선 그림 좌표로 옮기는 행렬.</summary>
    internal static SKMatrix OriginMatrix(SKEncodedOrigin o, int w, int h) => o switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity,
    };

    private static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return ms.ToArray();
    }
}
