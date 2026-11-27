using System.Globalization;
using System.Text;

namespace Eccm.Web.Services;

/// <summary>
/// Joins certificate photos (JPEG, already resized / converted in the browser) into one PDF, one photo per A4 page,
/// portrait or landscape to suit the photo. The JPEG bytes go into the PDF unchanged (DCTDecode), so no imaging library.
/// </summary>
public static class PhotoPdf
{
    private const double A4Short = 595.28, A4Long = 841.89, Margin = 18;

    public static byte[] FromJpegs(IReadOnlyList<byte[]> jpegs)
    {
        if (jpegs.Count == 0) throw new ArgumentException("No photos to join.", nameof(jpegs));
        var ms = new MemoryStream();
        var offsets = new List<long>();
        void W(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        void Obj(Action body) { offsets.Add(ms.Position); W($"{offsets.Count} 0 obj\n"); body(); W("\nendobj\n"); }
        void Stream(string dict, byte[] data) { W($"<< {dict} /Length {data.Length} >>\nstream\n"); ms.Write(data); W("\nendstream"); }
        static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        ms.Write([0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0x0A, 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]);   // %PDF-1.4 + binary marker
        var n = jpegs.Count;
        // objects: 1 catalog, 2 page tree, then per page k: 3+3k page, 4+3k content, 5+3k image
        Obj(() => W("<< /Type /Catalog /Pages 2 0 R >>"));
        Obj(() => W($"<< /Type /Pages /Count {n} /Kids [{string.Join(" ", Enumerable.Range(0, n).Select(k => $"{3 + 3 * k} 0 R"))}] >>"));
        for (var k = 0; k < n; k++)
        {
            var jpg = jpegs[k];
            var (w, h, comps) = JpegInfo(jpg);
            var landscape = w > h;
            double pw = landscape ? A4Long : A4Short, ph = landscape ? A4Short : A4Long;
            var scale = Math.Min((pw - 2 * Margin) / w, (ph - 2 * Margin) / h);
            double dw = w * scale, dh = h * scale, x = (pw - dw) / 2, y = (ph - dh) / 2;
            var content = Encoding.ASCII.GetBytes($"q {F(dw)} 0 0 {F(dh)} {F(x)} {F(y)} cm /Im0 Do Q");
            var cs = comps switch { 1 => "/DeviceGray", 4 => "/DeviceCMYK /Decode [1 0 1 0 1 0 1 0]", _ => "/DeviceRGB" };
            var kk = k;
            Obj(() => W($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(pw)} {F(ph)}] /Resources << /XObject << /Im0 {5 + 3 * kk} 0 R >> >> /Contents {4 + 3 * kk} 0 R >>"));
            Obj(() => Stream("", content));
            Obj(() => Stream($"/Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace {cs} /BitsPerComponent 8 /Filter /DCTDecode", jpg));
        }
        var xref = ms.Position;
        W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    public static bool IsJpeg(byte[] b) => b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8;

    /// <summary>Width, height and colour components from the JPEG frame header (SOFn).</summary>
    public static (int Width, int Height, int Components) JpegInfo(byte[] b)
    {
        if (!IsJpeg(b)) throw new InvalidOperationException("Not a JPEG image.");
        var i = 2;
        while (i + 9 < b.Length)
        {
            if (b[i] != 0xFF) { i++; continue; }
            var m = b[i + 1];
            if (m == 0xFF) { i++; continue; }
            if (m is 0xD8 or 0x01 || m is >= 0xD0 and <= 0xD7) { i += 2; continue; }
            var len = (b[i + 2] << 8) | b[i + 3];
            if (m is >= 0xC0 and <= 0xCF && m is not (0xC4 or 0xC8 or 0xCC))
                return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6], b[i + 9]);
            i += 2 + len;
        }
        throw new InvalidOperationException("JPEG size not found.");
    }
}
