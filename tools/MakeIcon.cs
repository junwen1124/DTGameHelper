// 图标生成器：把 Logo 矢量徽标渲染成多尺寸 .ico（供 /win32icon 与托盘使用）。
// 用法：MakeIcon.exe <out.ico> [preview.png]
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using GpxBg;

static class MakeIcon
{
    static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    [STAThread]
    static int Main(string[] args)
    {
        string outIco = args.Length > 0 ? args[0] : "app.ico";
        string preview = args.Length > 1 ? args[1] : null;

        // 有设计图就直接用图（项目根目录的 assets\logo.png 等），没有就用矢量兜底
        string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
        if (Logo.LoadPhotoAuto(root)) Console.WriteLine("using photo: " + root);

        var bitmaps = new Bitmap[Sizes.Length];
        for (int i = 0; i < Sizes.Length; i++) bitmaps[i] = Render(Sizes[i]);

        try
        {
            WriteIco(outIco, bitmaps);
            if (!string.IsNullOrEmpty(preview))
            {
                using (var big = Render(256)) big.Save(preview, ImageFormat.Png);
                SaveSizeSheet(Path.Combine(Path.GetDirectoryName(preview),
                    Path.GetFileNameWithoutExtension(preview) + "-sizes.png"));
            }
            Console.WriteLine("OK " + Path.GetFullPath(outIco));
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL " + ex.Message);
            return 1;
        }
        finally
        {
            foreach (var b in bitmaps) if (b != null) b.Dispose();
        }
    }

    static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            Logo.DrawMark(g, new RectangleF(0, 0, size, size));
        }
        return bmp;
    }

    /// <summary>实际尺寸拼版，用于检查 16/24/32/48/64/128 下的可读性。</summary>
    static void SaveSizeSheet(string path)
    {
        int[] show = { 16, 24, 32, 48 };
        int pad = 12, scale = 4, h = 48 * scale + pad * 2;
        int w = pad;
        foreach (int s in show) w += s * scale + pad;

        using (var sheet = new Bitmap(w, h))
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(24, 26, 34));
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            int x = pad;
            foreach (int s in show)
            {
                using (var bmp = Render(s))
                    g.DrawImage(bmp, new Rectangle(x, (h - s * scale) / 2, s * scale, s * scale));
                x += s * scale + pad;
            }
            sheet.Save(path, ImageFormat.Png);
        }
    }

    /* ---------------- ICO 编码 ---------------- */

    static void WriteIco(string path, Bitmap[] bmps)
    {
        int n = bmps.Length;
        var datas = new byte[n][];
        for (int i = 0; i < n; i++)
            datas[i] = bmps[i].Width >= 128 ? ToPng(bmps[i]) : ToDib(bmps[i]);

        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0);            // reserved
            bw.Write((ushort)1);            // type = icon
            bw.Write((ushort)n);

            int offset = 6 + 16 * n;
            for (int i = 0; i < n; i++)
            {
                int w = bmps[i].Width;
                bw.Write((byte)(w >= 256 ? 0 : w));
                bw.Write((byte)(w >= 256 ? 0 : w));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);        // planes
                bw.Write((ushort)32);       // bpp
                bw.Write(datas[i].Length);
                bw.Write(offset);
                offset += datas[i].Length;
            }
            foreach (var d in datas) bw.Write(d);
        }
    }

    static byte[] ToPng(Bitmap bmp)
    {
        using (var ms = new MemoryStream())
        {
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
    }

    /// <summary>32bpp BGRA + 全零 AND 掩码（透明由 alpha 决定）。</summary>
    static byte[] ToDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        byte[] xor = new byte[w * h * 4];

        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[Math.Abs(data.Stride)];
            for (int y = 0; y < h; y++)
            {
                IntPtr src = new IntPtr(data.Scan0.ToInt64() + (long)data.Stride * (h - 1 - y));
                Marshal.Copy(src, row, 0, w * 4);
                Buffer.BlockCopy(row, 0, xor, y * w * 4, w * 4);
            }
        }
        finally { bmp.UnlockBits(data); }

        int maskStride = ((w + 31) / 32) * 4;
        byte[] and = new byte[maskStride * h];

        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(40);                   // biSize
            bw.Write(w);                    // biWidth
            bw.Write(h * 2);                // biHeight（含掩码）
            bw.Write((ushort)1);            // biPlanes
            bw.Write((ushort)32);           // biBitCount
            bw.Write(0);                    // biCompression = BI_RGB
            bw.Write(xor.Length + and.Length);
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            bw.Write(xor);
            bw.Write(and);
            bw.Flush();
            return ms.ToArray();
        }
    }
}
