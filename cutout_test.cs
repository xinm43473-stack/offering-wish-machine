using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CyberWishMachine;

// 自动抠图专项验证：纯内存算法 / 真实窗体与文件替换 / 备份与回滚 / 右键菜单 / 失败不改原图。
// 测试素材全部运行时在 _cutout_test 临时目录生成，不触碰仓库里的 Assets。
static class CutoutTest
{
    static int _pass, _fail;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (detail == "" ? "" : "  " + detail));
    }

    static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine("--- " + title + " ---");
    }

    static Color Rgb(int r, int g, int b) { return Color.FromArgb(255, r, g, b); }

    static Bitmap NewBitmap(int w, int h, Color bg)
    {
        Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp)) g.Clear(bg);
        return bmp;
    }

    static void FillRect(Bitmap bmp, int x, int y, int w, int h, Color c)
    {
        using (Graphics g = Graphics.FromImage(bmp))
        using (SolidBrush brush = new SolidBrush(c))
        {
            g.FillRectangle(brush, x, y, w, h);
        }
    }

    static bool PixelNear(Image img, int x, int y, int a, int r, int g, int b, int tol)
    {
        if (img == null) return false;
        Color c = ((Bitmap)img).GetPixel(x, y);
        return c.A == a && Math.Abs(c.R - r) <= tol && Math.Abs(c.G - g) <= tol && Math.Abs(c.B - b) <= tol;
    }

    static bool AlphaIn(Image img, int x, int y, int lo, int hi)
    {
        if (img == null) return false;
        int a = ((Bitmap)img).GetPixel(x, y).A;
        return a >= lo && a <= hi;
    }

    static string ColorText(Color c) { return "A=" + c.A + " R=" + c.R + " G=" + c.G + " B=" + c.B; }

    static int CountAlphaAbove(Image img, int threshold)
    {
        Bitmap bmp = (Bitmap)img;
        int count = 0;
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
                if (bmp.GetPixel(x, y).A > threshold) count++;
        return count;
    }

    static string ShaFile(string path)
    {
        using (SHA256 sha = SHA256.Create())
        using (FileStream fs = File.OpenRead(path))
        {
            byte[] hash = sha.ComputeHash(fs);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("X2"));
            return sb.ToString();
        }
    }

    static object Get(object target, string field)
    {
        FieldInfo fi = target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
        if (fi == null) throw new Exception("找不到字段 " + field);
        return fi.GetValue(target);
    }

    static T Field<T>(object target, string field) { return (T)Get(target, field); }

    static int CountBackups(string appDir)
    {
        string dir = Path.Combine(appDir, "Assets", "cutout_backups");
        return Directory.Exists(dir) ? Directory.GetFiles(dir).Length : 0;
    }

    static int CountTempFiles(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        string[] files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
        int count = 0;
        for (int i = 0; i < files.Length; i++)
            if (files[i].EndsWith(".cutout.tmp", StringComparison.OrdinalIgnoreCase)) count++;
        return count;
    }

    static bool SamePath(string a, string b)
    {
        if (a == null || b == null) return false;
        return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    }

    static int BackupCountFor(string appDir, string originalFileName)
    {
        string dir = Path.Combine(appDir, "Assets", "cutout_backups");
        if (!Directory.Exists(dir)) return 0;
        string[] files = Directory.GetFiles(dir);
        int count = 0;
        for (int i = 0; i < files.Length; i++)
            if (files[i].EndsWith("_" + originalFileName, StringComparison.OrdinalIgnoreCase)) count++;
        return count;
    }

    // ================================================================
    //  现场生成最小 GIF89a（用于验证动图被拒绝）
    // ================================================================

    static byte[] Le16(int v) { return new byte[] { (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF) }; }

    static void WriteGif(string path, int width, int height, int[] delayCs, int[] colorIndex)
    {
        using (MemoryStream ms = new MemoryStream())
        {
            ms.Write(Encoding.ASCII.GetBytes("GIF89a"), 0, 6);
            ms.Write(Le16(width), 0, 2); ms.Write(Le16(height), 0, 2);
            ms.WriteByte(0x80 | 0x01);
            ms.WriteByte(0); ms.WriteByte(0);
            byte[][] palette = new byte[][] {
                new byte[] { 255, 0, 0 }, new byte[] { 0, 200, 0 },
                new byte[] { 0, 0, 255 }, new byte[] { 255, 220, 0 } };
            for (int i = 0; i < 4; i++) ms.Write(palette[i], 0, 3);
            ms.WriteByte(0x21); ms.WriteByte(0xFF); ms.WriteByte(11);
            ms.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"), 0, 11);
            ms.WriteByte(3); ms.WriteByte(1); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0);
            for (int f = 0; f < colorIndex.Length; f++)
            {
                int d = delayCs[f];
                ms.WriteByte(0x21); ms.WriteByte(0xF9); ms.WriteByte(4);
                ms.WriteByte(0);
                ms.WriteByte((byte)(d & 0xFF)); ms.WriteByte((byte)((d >> 8) & 0xFF));
                ms.WriteByte(0); ms.WriteByte(0);
                ms.WriteByte(0x2C);
                ms.Write(Le16(0), 0, 2); ms.Write(Le16(0), 0, 2);
                ms.Write(Le16(width), 0, 2); ms.Write(Le16(height), 0, 2);
                ms.WriteByte(0);
                WriteLzw(ms, width * height, colorIndex[f]);
            }
            ms.WriteByte(0x3B);
            File.WriteAllBytes(path, ms.ToArray());
        }
    }

    static void WriteLzw(MemoryStream ms, int pixelCount, int colorIndex)
    {
        ms.WriteByte(2);
        List<byte> data = new List<byte>();
        int acc = 0, nbits = 0;
        Action<int> emit = delegate(int code)
        {
            acc |= code << nbits;
            nbits += 3;
            while (nbits >= 8) { data.Add((byte)(acc & 0xFF)); acc >>= 8; nbits -= 8; }
        };
        emit(4);
        for (int i = 0; i < pixelCount; i++) { emit(colorIndex); emit(4); }
        emit(5);
        if (nbits > 0) data.Add((byte)(acc & 0xFF));
        byte[] arr = data.ToArray();
        for (int i = 0; i < arr.Length; i += 255)
        {
            int n = Math.Min(255, arr.Length - i);
            ms.WriteByte((byte)n);
            ms.Write(arr, i, n);
        }
        ms.WriteByte(0);
    }

    // ================================================================
    //  第一段：纯内存算法
    // ================================================================

    static void AlgorithmTests()
    {
        Section("自动抠图算法（纯内存）");
        Bitmap cut = null;
        bool white = false;
        int removed = 0;
        string error = null;
        bool ok;

        // 1. 标准白底 + 彩色主体
        using (Bitmap src = NewBitmap(40, 40, Color.White))
        {
            FillRect(src, 12, 12, 16, 16, Rgb(230, 30, 30));
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("白底：识别成功并产出结果", ok && cut != null, "ok=" + ok + " error=" + error);
            Check("白底：判定为去白底", ok && white);
            Check("白底：去除像素数=外圈背景", ok && removed == 1344, "removed=" + removed);
            if (cut != null)
            {
                Check("白底：输出 32bppArgb 且尺寸不变", cut.PixelFormat == PixelFormat.Format32bppArgb && cut.Width == 40 && cut.Height == 40, cut.PixelFormat + " " + cut.Width + "x" + cut.Height);
                Color corner = cut.GetPixel(0, 0);
                Check("白底：角落背景 alpha=0", corner.A == 0, ColorText(corner));
                Check("白底：背景紧邻主体的外沿也透明", cut.GetPixel(11, 20).A == 0 && cut.GetPixel(20, 11).A == 0);
                Check("白底：主体中心保持不透明原色", PixelNear(cut, 20, 20, 255, 230, 30, 30, 2), ColorText(cut.GetPixel(20, 20)));
                Check("白底：主体边缘像素保持不透明", cut.GetPixel(12, 12).A == 255 && cut.GetPixel(27, 27).A == 255);
                cut.Dispose(); cut = null;
            }
            Color orig = src.GetPixel(0, 0);
            Check("白底：不修改传入的源图", orig.A == 255 && orig.R == 255 && orig.G == 255 && orig.B == 255, ColorText(orig));
        }

        // 2. 白底 + 黑色主体：只吃与边缘连通的白底，不碰同色主体
        using (Bitmap src = NewBitmap(32, 32, Color.White))
        {
            FillRect(src, 8, 8, 16, 16, Color.Black);
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("白底黑主体：识别成功", ok && white && cut != null, "error=" + error);
            Check("白底黑主体：只去除外部白底", ok && removed == 768, "removed=" + removed);
            if (cut != null)
            {
                Color corner = cut.GetPixel(0, 0);
                Color center = cut.GetPixel(16, 16);
                Check("白底黑主体：外部透明", corner.A == 0, ColorText(corner));
                Check("白底黑主体：内部黑色主体完整保留", center.A == 255 && center.R < 8 && center.G < 8 && center.B < 8, ColorText(center));
                Check("白底黑主体：不透明像素恰为主体面积", CountAlphaAbove(cut, 0) == 256, "opaque=" + CountAlphaAbove(cut, 0));
                cut.Dispose(); cut = null;
            }
        }

        // 3. 黑底 + 白色主体：同理不倒过来吃掉白主体
        using (Bitmap src = NewBitmap(32, 32, Color.Black))
        {
            FillRect(src, 8, 8, 16, 16, Color.White);
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("黑底白主体：识别为去黑底", ok && !white && cut != null, "error=" + error);
            Check("黑底白主体：只去除外部黑底", ok && removed == 768, "removed=" + removed);
            if (cut != null)
            {
                Color corner = cut.GetPixel(0, 0);
                Color center = cut.GetPixel(16, 16);
                Check("黑底白主体：外部透明", corner.A == 0, ColorText(corner));
                Check("黑底白主体：内部白色主体完整保留", center.A == 255 && center.R == 255 && center.G == 255 && center.B == 255, ColorText(center));
                Check("黑底白主体：不透明像素恰为主体面积", CountAlphaAbove(cut, 0) == 256, "opaque=" + CountAlphaAbove(cut, 0));
                cut.Dispose(); cut = null;
            }
        }

        // 4. 带 JPEG 式噪声的米白背景
        using (Bitmap src = NewBitmap(40, 40, Color.White))
        {
            for (int y = 0; y < 40; y++)
                for (int x = 0; x < 40; x++)
                {
                    int d = ((x * 7 + y * 13) % 9) - 4;
                    src.SetPixel(x, y, Rgb(247 + d, 246 + d, 245 + d));
                }
            FillRect(src, 12, 12, 12, 12, Rgb(20, 160, 60));
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("米白噪声底：识别成功", ok && white && cut != null, "error=" + error);
            Check("米白噪声底：噪声背景全部归为连通背景", ok && removed == 1456, "removed=" + removed);
            if (cut != null)
            {
                Check("米白噪声底：四角透明", cut.GetPixel(0, 0).A == 0 && cut.GetPixel(39, 0).A == 0 && cut.GetPixel(0, 39).A == 0 && cut.GetPixel(39, 39).A == 0);
                Check("米白噪声底：绿色主体保持不透明", PixelNear(cut, 17, 17, 255, 20, 160, 60, 2) && cut.GetPixel(12, 12).A == 255);
                cut.Dispose(); cut = null;
            }
        }

        // 5. 白底上的中性灰主体：紧贴背景两圈渐变半透明，内部不受影响
        using (Bitmap src = NewBitmap(32, 32, Color.White))
        {
            FillRect(src, 13, 13, 10, 10, Rgb(220, 220, 220));
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("白底灰边：识别成功", ok && white && cut != null, "error=" + error);
            if (cut != null)
            {
                Color boundary = cut.GetPixel(13, 17);
                Color ring1 = cut.GetPixel(14, 17);
                Color ring2 = cut.GetPixel(15, 17);
                Color center = cut.GetPixel(17, 17);
                Check("白底灰边：第一圈灰边半透明（约 162）", boundary.A >= 150 && boundary.A <= 175, ColorText(boundary));
                Check("白底灰边：第二圈灰边半透明（约 162）", ring1.A >= 150 && ring1.A <= 175, ColorText(ring1));
                Check("白底灰边：第三圈起恢复完全不透明", ring2.A == 255 && center.A == 255, ColorText(ring2) + " / " + ColorText(center));
                Check("白底灰边：半透明像素未丢原色", boundary.R == 220 && boundary.G == 220 && boundary.B == 220, ColorText(boundary));
                Check("白底灰边：只统计实心背景像素", removed == 924, "removed=" + removed);
                cut.Dispose(); cut = null;
            }
        }

        // 6. 浅粉色主体：虽然够亮但通道差大，不能被羽化误伤
        using (Bitmap src = NewBitmap(32, 32, Color.White))
        {
            FillRect(src, 13, 13, 10, 10, Rgb(255, 225, 225));
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("白底浅粉主体：识别成功", ok && white && cut != null, "error=" + error);
            if (cut != null)
            {
                Color boundary = cut.GetPixel(13, 17);
                Color center = cut.GetPixel(17, 17);
                Check("白底浅粉主体：边界像素保持完全不透明", boundary.A == 255 && center.A == 255, ColorText(boundary) + " / " + ColorText(center));
                Check("白底浅粉主体：不透明像素恰为方形面积", CountAlphaAbove(cut, 0) == 100, "opaque=" + CountAlphaAbove(cut, 0));
                Check("白底浅粉主体：背景像素数正确", removed == 924, "removed=" + removed);
                cut.Dispose(); cut = null;
            }
        }

        // 7. 黑底上的深灰主体：紧贴背景两圈与白底对称
        using (Bitmap src = NewBitmap(32, 32, Color.Black))
        {
            FillRect(src, 11, 11, 10, 10, Rgb(40, 40, 40));
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("黑底深灰边：识别成功", ok && !white && cut != null, "error=" + error);
            if (cut != null)
            {
                Color boundary = cut.GetPixel(11, 16);
                Color ring1 = cut.GetPixel(12, 16);
                Color ring2 = cut.GetPixel(13, 16);
                Color center = cut.GetPixel(15, 15);
                Check("黑底深灰边：第一圈半透明（约 185）", boundary.A >= 175 && boundary.A <= 195, ColorText(boundary));
                Check("黑底深灰边：第二圈半透明（约 185）", ring1.A >= 175 && ring1.A <= 195, ColorText(ring1));
                Check("黑底深灰边：第三圈起恢复不透明", ring2.A == 255 && center.A == 255, ColorText(ring2) + " / " + ColorText(center));
                cut.Dispose(); cut = null;
            }
        }

        // 8. 已经是透明背景
        using (Bitmap src = NewBitmap(32, 32, Color.Transparent))
        {
            FillRect(src, 10, 10, 12, 12, Rgb(230, 30, 30));
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("透明图：直接放弃不肯二次处理", !ok && cut == null && error != null && error.IndexOf("透明") >= 0, "ok=" + ok + " error=" + error);
            cut = null;
        }

        // 9. 没有成片白底/黑底
        using (Bitmap src = NewBitmap(32, 32, Rgb(40, 120, 200)))
        {
            FillRect(src, 8, 8, 16, 16, Rgb(255, 140, 0));
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("彩底图：识别不到白/黑底并放弃", !ok && cut == null && error != null && (error.IndexOf("白底") >= 0 || error.IndexOf("黑底") >= 0), "ok=" + ok + " error=" + error);
            Check("彩底图：报错文字说明未修改", error != null && error.IndexOf("未修改") >= 0, error);
            cut = null;
        }

        // 10. 整张纯白 / 纯黑（没有主体）
        using (Bitmap src = NewBitmap(24, 24, Color.White))
        {
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("整张纯白：判为没有主体并放弃", !ok && cut == null && error != null && error.IndexOf("主体") >= 0, "ok=" + ok + " error=" + error);
            cut = null;
        }
        using (Bitmap src = NewBitmap(24, 24, Color.Black))
        {
            ok = Form1.TryAutoCutout(src, out cut, out white, out removed, out error);
            Check("整张纯黑：判为没有主体并放弃", !ok && cut == null && error != null && error.IndexOf("主体") >= 0, "ok=" + ok + " error=" + error);
            cut = null;
        }

        // 11. 空引用安全
        ok = Form1.TryAutoCutout(null, out cut, out white, out removed, out error);
        Check("null 输入：返回失败不抛异常", !ok && cut == null && !string.IsNullOrEmpty(error), "error=" + error);
        cut = null;
    }

    // ================================================================
    //  窗体辅助
    // ================================================================

    static void Pump(int ms)
    {
        int elapsed = 0;
        while (elapsed < ms) { Thread.Sleep(10); Application.DoEvents(); elapsed += 10; }
    }

    static Image DeityImage(Form1 form)
    {
        PictureBox pb = Field<PictureBox>(form, "_pbDeity");
        return pb.Image;
    }

    static int IndexOfList(Form1 form, string field, string name)
    {
        object list = Get(form, field);
        MethodInfo mi = list.GetType().GetMethod("IndexOf");
        return (int)mi.Invoke(list, new object[] { name });
    }

    static string SelectedOfList(Form1 form, string field)
    {
        object list = Get(form, field);
        object item = list.GetType().GetProperty("SelectedItem").GetValue(list, null);
        return item == null ? null : item.ToString();
    }

    static int CountOfList(Form1 form, string field)
    {
        object list = Get(form, field);
        return (int)list.GetType().GetProperty("Count").GetValue(list, null);
    }

    static void SelectListItem(Form1 form, string field, string name)
    {
        int idx = IndexOfList(form, field, name);
        if (idx < 0) throw new Exception("列表 " + field + " 里没有项: " + name);
        object list = Get(form, field);
        list.GetType().GetProperty("SelectedIndex").SetValue(list, idx, null);
        Application.DoEvents();
    }

    static void SelectDeity(Form1 form, string name) { SelectListItem(form, "_lstDeities", name); Pump(20); }
    static void SelectOffering(Form1 form, string name) { SelectListItem(form, "_lstOfferings", name); Pump(20); }

    static void SetSlot(Form1 form, int slot, string name)
    {
        ComboBox[] combos = Field<ComboBox[]>(form, "_cmbOfferingSlots");
        int idx = combos[slot].Items.IndexOf(name);
        if (idx < 0) throw new Exception("贡品下拉框里没有: " + name);
        combos[slot].SelectedIndex = idx;
        Application.DoEvents();
    }

    static string CurrentDeityName(Form1 form)
    {
        MethodInfo mi = typeof(Form1).GetMethod("CurrentDeityName", BindingFlags.NonPublic | BindingFlags.Instance);
        return (string)mi.Invoke(form, null);
    }

    static string FindDeityImageOf(Form1 form, string name)
    {
        MethodInfo mi = typeof(Form1).GetMethod("FindDeityImage", BindingFlags.NonPublic | BindingFlags.Instance);
        return (string)mi.Invoke(form, new object[] { name });
    }

    static CutoutApplyResult InvokeApplyCutoutToFile(Form1 form, string path)
    {
        MethodInfo mi = typeof(Form1).GetMethod("ApplyCutoutToFile", BindingFlags.NonPublic | BindingFlags.Instance);
        if (mi == null) throw new Exception("找不到 ApplyCutoutToFile");
        return (CutoutApplyResult)mi.Invoke(form, new object[] { path });
    }

    // ================================================================
    //  第二段：真实窗体 + 文件 + 菜单
    // ================================================================

    static void SetupFixtures(string appDir, out string deitiesDir, out string offeringsDir)
    {
        string assetsDir = Path.Combine(appDir, "Assets");
        deitiesDir = Path.Combine(assetsDir, "Deities");
        offeringsDir = Path.Combine(assetsDir, "Offerings");
        Directory.CreateDirectory(deitiesDir);
        Directory.CreateDirectory(offeringsDir);
        File.WriteAllText(Path.Combine(assetsDir, "ui.ini"), "language=zh" + Environment.NewLine, new UTF8Encoding(false));

        // 受供者 1：白底 + 橙色方块（PNG）
        string d1 = Path.Combine(deitiesDir, "白底甲");
        Directory.CreateDirectory(d1);
        using (Bitmap b = NewBitmap(64, 64, Color.White))
        {
            FillRect(b, 22, 22, 20, 20, Rgb(255, 140, 0));
            b.Save(Path.Combine(d1, "白底甲.png"), ImageFormat.Png);
        }

        // 受供者 2：黑底 + 黄色方块（JPG，含压缩噪声）
        string d2 = Path.Combine(deitiesDir, "黑底乙");
        Directory.CreateDirectory(d2);
        using (Bitmap b = NewBitmap(72, 72, Color.Black))
        {
            FillRect(b, 24, 24, 24, 24, Rgb(255, 220, 0));
            b.Save(Path.Combine(d2, "黑底乙.jpg"), ImageFormat.Jpeg);
        }

        // 受供者 3：彩色底，既非白底也非黑底
        string d3 = Path.Combine(deitiesDir, "彩图丙");
        Directory.CreateDirectory(d3);
        using (Bitmap b = NewBitmap(64, 64, Rgb(40, 120, 200)))
        {
            FillRect(b, 22, 22, 20, 20, Rgb(255, 140, 0));
            b.Save(Path.Combine(d3, "彩图丙.png"), ImageFormat.Png);
        }

        // 受供者 4：本来就是透明底
        string d4 = Path.Combine(deitiesDir, "透明丁");
        Directory.CreateDirectory(d4);
        using (Bitmap b = NewBitmap(64, 64, Color.Transparent))
        {
            FillRect(b, 22, 22, 20, 20, Rgb(230, 30, 30));
            b.Save(Path.Combine(d4, "透明丁.png"), ImageFormat.Png);
        }

        // 受供者 5：两帧 GIF 动图（必须被拒绝抠图）
        string d5 = Path.Combine(deitiesDir, "动图庚");
        Directory.CreateDirectory(d5);
        WriteGif(Path.Combine(d5, "动图庚.gif"), 16, 16, new int[] { 30, 60 }, new int[] { 0, 2 });

        // 贡品 1：白底 + 蓝色方块（PNG）
        using (Bitmap b = NewBitmap(48, 48, Color.White))
        {
            FillRect(b, 16, 16, 16, 16, Rgb(30, 80, 230));
            b.Save(Path.Combine(offeringsDir, "白底贡品.png"), ImageFormat.Png);
        }
        // 贡品 2：黑底 + 绿色方块（JPG）
        using (Bitmap b = NewBitmap(48, 48, Color.Black))
        {
            FillRect(b, 16, 16, 16, 16, Rgb(0, 190, 60));
            b.Save(Path.Combine(offeringsDir, "黑底贡品.jpg"), ImageFormat.Jpeg);
        }
        // 贡品 3：彩色底 + 黄色方块
        using (Bitmap b = NewBitmap(48, 48, Rgb(200, 50, 150)))
        {
            FillRect(b, 16, 16, 16, 16, Rgb(255, 220, 0));
            b.Save(Path.Combine(offeringsDir, "彩底贡品.png"), ImageFormat.Png);
        }
    }

    static void FormTests(string appDir, string deitiesDir, string offeringsDir)
    {
        string backupDir = Path.Combine(appDir, "Assets", "cutout_backups");
        string deity1Dir = Path.Combine(deitiesDir, "白底甲");
        string deity1Png = Path.Combine(deity1Dir, "白底甲.png");
        string deity2Dir = Path.Combine(deitiesDir, "黑底乙");
        string deity2Jpg = Path.Combine(deity2Dir, "黑底乙.jpg");
        string deity2Png = Path.Combine(deity2Dir, "黑底乙.png");
        string deityGifPath = Path.Combine(deitiesDir, "动图庚", "动图庚.gif");
        string deity3Png = Path.Combine(deitiesDir, "彩图丙", "彩图丙.png");
        string deity4Png = Path.Combine(deitiesDir, "透明丁", "透明丁.png");
        string offWhitePng = Path.Combine(offeringsDir, "白底贡品.png");
        string offBlackJpg = Path.Combine(offeringsDir, "黑底贡品.jpg");
        string offBlackPng = Path.Combine(offeringsDir, "黑底贡品.png");
        string offColorPng = Path.Combine(offeringsDir, "彩底贡品.png");
        string offColorSha = ShaFile(offColorPng);

        Form1 form = null;
        try
        {
            form = new Form1(appDir);
            form.Show();
            Pump(100);

            Section("启动与右键菜单");
            Check("启动后列表：5 位受供者", CountOfList(form, "_lstDeities") == 5, "count=" + CountOfList(form, "_lstDeities"));
            Check("启动后列表：3 个贡品", CountOfList(form, "_lstOfferings") == 3, "count=" + CountOfList(form, "_lstOfferings"));
            PictureBox[] slots = Field<PictureBox[]>(form, "_pbOfferingSlots");
            ComboBox[] combos = Field<ComboBox[]>(form, "_cmbOfferingSlots");
            Check("三个贡品槽位与下拉框就位", slots.Length == 3 && combos.Length == 3);

            SelectDeity(form, "白底甲");
            Check("能选中白底甲", SelectedOfList(form, "_lstDeities") == "白底甲" && CurrentDeityName(form) == "白底甲");
            Check("白底甲初始头像是原白底图", PixelNear(DeityImage(form), 0, 0, 255, 255, 255, 255, 2) && PixelNear(DeityImage(form), 32, 32, 255, 255, 140, 0, 2));

            using (ContextMenuStrip menu = form.BuildDeityMenu())
            {
                Check("头像右键菜单有 3 项", menu.Items.Count == 3, "Count=" + menu.Items.Count);
                Check("头像右键第 3 项是自动抠图", menu.Items.Count == 3 && menu.Items[2].Text.IndexOf("抠图") >= 0, menu.Items.Count == 3 ? menu.Items[2].Text : "");
                Check("静态头像的自动抠图可用", menu.Items.Count == 3 && menu.Items[2].Enabled);
            }

            // 动图拒绝
            SelectDeity(form, "动图庚");
            Check("动图庚以 GIF 动画加载", Get(form, "_deityGif") != null);
            string gifSha = ShaFile(deityGifPath);
            int backupsBeforeGif = CountBackups(appDir);
            CutoutApplyResult rGif = form.ApplyAutoCutoutToDeity("动图庚");
            Check("GIF 动图：拒绝自动抠图", !rGif.Success && !string.IsNullOrEmpty(rGif.Error) && rGif.Error.IndexOf("GIF") >= 0, rGif.Error);
            Check("GIF 动图：原文件字节不变", File.Exists(deityGifPath) && ShaFile(deityGifPath) == gifSha);
            Check("GIF 动图：不产生备份或临时文件", CountBackups(appDir) == backupsBeforeGif && CountTempFiles(appDir) == 0);
            Check("GIF 动图：拒绝后动画对象仍在", Get(form, "_deityGif") != null);
            using (ContextMenuStrip menu = form.BuildDeityMenu())
            {
                Check("GIF 选中时菜单仍有三项", menu.Items.Count == 3, "Count=" + menu.Items.Count);
            }
            SelectDeity(form, "白底甲");
            Check("从动图切回静态头像后 GIF 动画被释放", Get(form, "_deityGif") == null);

            Section("受供者头像：去白底 PNG 原地替换");
            string shaDeity1 = ShaFile(deity1Png);
            int backupsBefore1 = CountBackups(appDir);
            Image imgBefore1 = DeityImage(form);
            CutoutApplyResult r1 = form.ApplyAutoCutoutToDeity("白底甲");
            Check("白底PNG：头像抠图成功", r1.Success, r1.Error);
            if (r1.Success)
            {
                Check("白底PNG：识别为去白底", r1.RemovedWhite);
                Check("白底PNG：去除像素数 = 64*64 - 20*20", r1.RemovedPixels == 3696, "removed=" + r1.RemovedPixels);
                Check("白底PNG：输出仍是同名 png", SamePath(r1.OutputPath, deity1Png));
                Check("白底PNG：原图已备份", !string.IsNullOrEmpty(r1.BackupPath) && File.Exists(r1.BackupPath) && r1.BackupPath.StartsWith(backupDir, StringComparison.OrdinalIgnoreCase));
                Check("白底PNG：备份内容与原图字节一致", File.Exists(r1.BackupPath) && ShaFile(r1.BackupPath) == shaDeity1);
                Check("白底PNG：备份文件名保留原文件名", BackupCountFor(appDir, "白底甲.png") == 1, "count=" + BackupCountFor(appDir, "白底甲.png"));
                Check("白底PNG：备份数量 +1", CountBackups(appDir) == backupsBefore1 + 1);
                Check("白底PNG：新文件已替换旧文件", File.Exists(deity1Png) && ShaFile(deity1Png) != shaDeity1);
                Check("白底PNG：无临时文件残留", CountTempFiles(appDir) == 0);
                using (Bitmap chk = new Bitmap(deity1Png))
                {
                    Check("白底PNG：磁盘新图四角透明", chk.GetPixel(0, 0).A == 0 && chk.GetPixel(63, 0).A == 0 && chk.GetPixel(0, 63).A == 0 && chk.GetPixel(63, 63).A == 0);
                    Check("白底PNG：磁盘新图中心为不透明橙色", PixelNear(chk, 32, 32, 255, 255, 140, 0, 2), ColorText(chk.GetPixel(32, 32)));
                    Check("白底PNG：磁盘新图主体外沿 1px 透明", chk.GetPixel(21, 32).A == 0 && chk.GetPixel(32, 21).A == 0);
                    Check("白底PNG：磁盘新图主体边缘不透明", chk.GetPixel(22, 32).A == 255 && chk.GetPixel(41, 32).A == 255);
                }
                Image imgAfter1 = DeityImage(form);
                Check("白底PNG：界面头像已换成新对象", imgAfter1 != null && !ReferenceEquals(imgAfter1, imgBefore1));
                Check("白底PNG：界面头像角落透明、主体不透明", imgAfter1 != null && ((Bitmap)imgAfter1).GetPixel(0, 0).A == 0 && PixelNear(imgAfter1, 32, 32, 255, 255, 140, 0, 2));
                Check("白底PNG：当前头像文件指针指向 png", SamePath((string)Get(form, "_currentDeityFile"), deity1Png), (string)Get(form, "_currentDeityFile"));
                Check("白底PNG：列表选择与名字保持", SelectedOfList(form, "_lstDeities") == "白底甲" && CurrentDeityName(form) == "白底甲");
                Check("白底PNG：没有误启动 GIF 定时器", Get(form, "_gifTimer") == null);
                Check("白底PNG：目录内不残留临时文件", CountTempFiles(deity1Dir) == 0);
            }
            string logPath = Path.Combine(appDir, "Assets", "logs", "incense.log");
            Check("抠图操作写入运行日志", File.Exists(logPath) && File.ReadAllText(logPath).IndexOf("自动抠图") >= 0, logPath);

            Section("受供者头像：去黑底 JPG 转 PNG、界面刷新与改名");
            SelectDeity(form, "黑底乙");
            Check("黑底乙以原 JPG 加载", SamePath((string)Get(form, "_currentDeityFile"), deity2Jpg) && PixelNear(DeityImage(form), 36, 36, 255, 255, 220, 0, 50));
            string shaDeity2 = ShaFile(deity2Jpg);
            int backupsBefore2 = CountBackups(appDir);
            Image imgBefore2 = DeityImage(form);
            CutoutApplyResult r2 = form.ApplyAutoCutoutToDeity("黑底乙");
            Check("黑底JPG：头像抠图成功", r2.Success, r2.Error);
            if (r2.Success)
            {
                Check("黑底JPG：识别为去黑底", !r2.RemovedWhite);
                Check("黑底JPG：去除的实心背景像素数合理", r2.RemovedPixels >= 4000 && r2.RemovedPixels <= 4608, "removed=" + r2.RemovedPixels);
                Check("黑底JPG：输出转成同名 png", SamePath(r2.OutputPath, deity2Png));
                Check("黑底JPG：新 png 存在、旧 jpg 已移走", File.Exists(deity2Png) && !File.Exists(deity2Jpg));
                Check("黑底JPG：备份保留原 .jpg 且字节一致", !string.IsNullOrEmpty(r2.BackupPath) && File.Exists(r2.BackupPath) && r2.BackupPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) && ShaFile(r2.BackupPath) == shaDeity2);
                Check("黑底JPG：备份数量 +1", CountBackups(appDir) == backupsBefore2 + 1);
                Check("黑底JPG：旧目录无 jpg 残留", Directory.GetFiles(deity2Dir, "*.jpg").Length == 0);
                Check("黑底JPG：无临时文件残留", CountTempFiles(appDir) == 0);
                using (Bitmap chk = new Bitmap(deity2Png))
                {
                    Color c00 = chk.GetPixel(0, 0), c70 = chk.GetPixel(71, 0), c07 = chk.GetPixel(0, 71), c77 = chk.GetPixel(71, 71);
                    Check("黑底JPG：磁盘新图四角透明", c00.A == 0 && c70.A == 0 && c07.A == 0 && c77.A == 0, ColorText(c00) + " " + ColorText(c70) + " " + ColorText(c07) + " " + ColorText(c77));
                    Check("黑底JPG：远离主体处背景透明", chk.GetPixel(8, 8).A == 0 && chk.GetPixel(63, 8).A == 0 && chk.GetPixel(8, 63).A == 0 && chk.GetPixel(63, 63).A == 0);
                    Check("黑底JPG：黄色主体中心不透明", PixelNear(chk, 36, 36, 255, 255, 220, 0, 12), ColorText(chk.GetPixel(36, 36)));
                    Check("黑底JPG：主体边缘保持不透明", chk.GetPixel(24, 36).A == 255 && chk.GetPixel(47, 36).A == 255 && chk.GetPixel(36, 24).A == 255 && chk.GetPixel(36, 47).A == 255);
                    int opaqueCount = CountAlphaAbove(chk, 0);
                    Check("黑底JPG：仍保留成片不透明主体", opaqueCount >= 576, "opaque=" + opaqueCount);
                }
                Image imgAfter2 = DeityImage(form);
                Check("黑底JPG：界面头像已换成透明 png", imgAfter2 != null && !ReferenceEquals(imgAfter2, imgBefore2) && ((Bitmap)imgAfter2).GetPixel(0, 0).A == 0 && PixelNear(imgAfter2, 36, 36, 255, 255, 220, 0, 12));
                Check("黑底JPG：当前文件指针已改为 png", SamePath((string)Get(form, "_currentDeityFile"), deity2Png), (string)Get(form, "_currentDeityFile"));
                Check("黑底JPG：FindDeityImage 优先找到 png", SamePath(FindDeityImageOf(form, "黑底乙"), deity2Png));
                Check("黑底JPG：列表项数不变、名字不变", CountOfList(form, "_lstDeities") == 5 && SelectedOfList(form, "_lstDeities") == "黑底乙" && CurrentDeityName(form) == "黑底乙");
                Check("黑底JPG：目录只保留 png 与附属文件", File.Exists(deity2Png) && !File.Exists(deity2Jpg));
            }
            string renameErr = form.ApplyDeityRename("黑底乙", "黑底乙改");
            string renamedPng = Path.Combine(deitiesDir, "黑底乙改", "黑底乙改.png");
            Check("抠图后的受供者仍可改名", renameErr == null && File.Exists(renamedPng) && Directory.Exists(Path.Combine(deitiesDir, "黑底乙改")), renameErr == null ? "" : renameErr);
            Check("改名后仍是抠好的透明图", File.Exists(renamedPng) && DeityImage(form) != null && ((Bitmap)DeityImage(form)).GetPixel(0, 0).A == 0 && PixelNear(DeityImage(form), 36, 36, 255, 255, 220, 0, 12));
            Check("改名后当前选中与名字同步", SelectedOfList(form, "_lstDeities") == "黑底乙改" && CurrentDeityName(form) == "黑底乙改");

            Section("受供者头像：失败时原图与界面完全不动");
            SelectDeity(form, "彩图丙");
            string shaDeity3 = ShaFile(deity3Png);
            Image imgBefore3 = DeityImage(form);
            int backupsBefore3 = CountBackups(appDir);
            CutoutApplyResult r3 = form.ApplyAutoCutoutToDeity("彩图丙");
            Check("彩底头像：识别不出白/黑底并放弃", !r3.Success && !string.IsNullOrEmpty(r3.Error) && (r3.Error.IndexOf("白底") >= 0 || r3.Error.IndexOf("黑底") >= 0), r3.Error);
            Check("彩底头像：原文件字节不变", File.Exists(deity3Png) && ShaFile(deity3Png) == shaDeity3);
            Check("彩底头像：不产生备份或临时文件", CountBackups(appDir) == backupsBefore3 && CountTempFiles(appDir) == 0);
            Check("彩底头像：界面图片对象未被替换", ReferenceEquals(DeityImage(form), imgBefore3));
            Check("彩底头像：当前指针保持原文件", SamePath((string)Get(form, "_currentDeityFile"), deity3Png));

            SelectDeity(form, "透明丁");
            string shaDeity4 = ShaFile(deity4Png);
            Image imgBefore4 = DeityImage(form);
            int backupsBefore4 = CountBackups(appDir);
            CutoutApplyResult r4 = form.ApplyAutoCutoutToDeity("透明丁");
            Check("透明头像：识别为已透明并放弃", !r4.Success && !string.IsNullOrEmpty(r4.Error) && r4.Error.IndexOf("透明") >= 0, r4.Error);
            Check("透明头像：原文件字节不变", File.Exists(deity4Png) && ShaFile(deity4Png) == shaDeity4);
            Check("透明头像：不产生备份或临时文件", CountBackups(appDir) == backupsBefore4 && CountTempFiles(appDir) == 0);
            Check("透明头像：界面图片对象未被替换", ReferenceEquals(DeityImage(form), imgBefore4));

            CutoutApplyResult rMissD = form.ApplyAutoCutoutToDeity("不存在的受供者");
            Check("不存在的受供者：返回失败提示", !rMissD.Success && !string.IsNullOrEmpty(rMissD.Error), rMissD.Error);
            CutoutApplyResult rEmptyD = form.ApplyAutoCutoutToDeity("");
            Check("空名字受供者：返回失败提示", !rEmptyD.Success && !string.IsNullOrEmpty(rEmptyD.Error), rEmptyD.Error);

            Section("贡品槽位右键菜单与三槽初始化");
            SetSlot(form, 0, "白底贡品");
            SetSlot(form, 1, "黑底贡品");
            SetSlot(form, 2, "彩底贡品");
            Pump(30);
            Check("槽0 选中白底贡品", (string)combos[0].SelectedItem == "白底贡品");
            Check("槽1 选中黑底贡品", (string)combos[1].SelectedItem == "黑底贡品");
            Check("槽2 选中彩底贡品", (string)combos[2].SelectedItem == "彩底贡品");
            Check("三槽初始都显示了图片", slots[0].Image != null && slots[1].Image != null && slots[2].Image != null);
            Check("槽0 初始为白底蓝方块", PixelNear(slots[0].Image, 1, 1, 255, 255, 255, 255, 2) && PixelNear(slots[0].Image, 24, 24, 255, 30, 80, 230, 3));
            Check("槽1 初始为黑底绿方块", PixelNear(slots[1].Image, 1, 1, 255, 0, 0, 0, 12) && PixelNear(slots[1].Image, 24, 24, 255, 0, 190, 60, 12));
            Check("槽2 初始为彩底黄方块", PixelNear(slots[2].Image, 1, 1, 255, 200, 50, 150, 2) && PixelNear(slots[2].Image, 24, 24, 255, 255, 220, 0, 12));

            using (ContextMenuStrip sm0 = form.BuildOfferingSlotMenu(0))
            {
                Check("贡品位右键菜单恰有 1 项", sm0.Items.Count == 1, "Count=" + sm0.Items.Count);
                Check("贡品位右键菜单项是自动抠图且可用", sm0.Items.Count == 1 && sm0.Items[0].Text.IndexOf("抠图") >= 0 && sm0.Items[0].Enabled, sm0.Items.Count == 1 ? sm0.Items[0].Text : "");
            }
            using (ContextMenuStrip sm1 = form.BuildOfferingSlotMenu(1))
            {
                Check("槽1 的右键抠图可用", sm1.Items.Count == 1 && sm1.Items[0].Enabled);
            }
            using (ContextMenuStrip sm2 = form.BuildOfferingSlotMenu(2))
            {
                Check("槽2 的右键抠图可用", sm2.Items.Count == 1 && sm2.Items[0].Enabled);
            }
            using (ContextMenuStrip smBad = form.BuildOfferingSlotMenu(3))
            {
                Check("越界槽位菜单项为禁用态", smBad.Items.Count == 1 && !smBad.Items[0].Enabled);
            }
            using (ContextMenuStrip smNeg = form.BuildOfferingSlotMenu(-1))
            {
                Check("负槽位菜单项为禁用态", smNeg.Items.Count == 1 && !smNeg.Items[0].Enabled);
            }

            Section("贡品：去白底与三槽/列表刷新");
            SelectOffering(form, "白底贡品");
            Check("贡品列表能选中白底贡品", SelectedOfList(form, "_lstOfferings") == "白底贡品");
            string shaOffWhite = ShaFile(offWhitePng);
            int backupsBefore5 = CountBackups(appDir);
            Image slot0Before = slots[0].Image;
            CutoutApplyResult r5 = form.ApplyAutoCutoutToOffering("白底贡品");
            Check("贡品去白底：抠图成功", r5.Success, r5.Error);
            if (r5.Success)
            {
                Check("贡品去白底：识别为去白底", r5.RemovedWhite);
                Check("贡品去白底：去除像素数 = 48*48 - 16*16", r5.RemovedPixels == 2048, "removed=" + r5.RemovedPixels);
                Check("贡品去白底：输出为同名 png", SamePath(r5.OutputPath, offWhitePng));
                Check("贡品去白底：备份为原图字节", !string.IsNullOrEmpty(r5.BackupPath) && File.Exists(r5.BackupPath) && ShaFile(r5.BackupPath) == shaOffWhite && BackupCountFor(appDir, "白底贡品.png") == 1);
                Check("贡品去白底：备份数量 +1", CountBackups(appDir) == backupsBefore5 + 1);
                Check("贡品去白底：磁盘新图四角透明、中心蓝色", File.Exists(offWhitePng) && ShaFile(offWhitePng) != shaOffWhite);
                using (Bitmap chk = new Bitmap(offWhitePng))
                {
                    Check("贡品去白底：磁盘图透明与主体正确", chk.GetPixel(0, 0).A == 0 && chk.GetPixel(47, 47).A == 0 && PixelNear(chk, 24, 24, 255, 30, 80, 230, 2));
                }
                Check("贡品去白底：槽0 已换成新图对象", slots[0].Image != null && !ReferenceEquals(slots[0].Image, slot0Before));
                Check("贡品去白底：槽0 显示透明底蓝方块", slots[0].Image != null && ((Bitmap)slots[0].Image).GetPixel(0, 0).A == 0 && PixelNear(slots[0].Image, 24, 24, 255, 30, 80, 230, 2));
                Check("贡品去白底：槽1 仍显示黑底绿方块", slots[1].Image != null && ((Bitmap)slots[1].Image).GetPixel(1, 1).A == 255 && PixelNear(slots[1].Image, 24, 24, 255, 0, 190, 60, 15));
                Check("贡品去白底：槽2 仍显示彩底黄方块", slots[2].Image != null && PixelNear(slots[2].Image, 1, 1, 255, 200, 50, 150, 2));
                Check("贡品去白底：三槽下拉选择保持不变", (string)combos[0].SelectedItem == "白底贡品" && (string)combos[1].SelectedItem == "黑底贡品" && (string)combos[2].SelectedItem == "彩底贡品");
                Check("贡品去白底：列表仍选中白底贡品", SelectedOfList(form, "_lstOfferings") == "白底贡品");
                Check("贡品去白底：当前贡品指针指向新 png", SamePath((string)Get(form, "_currentOfferingFile"), offWhitePng), (string)Get(form, "_currentOfferingFile"));
                Check("贡品去白底：列表项数不变", CountOfList(form, "_lstOfferings") == 3);
                Check("贡品去白底：无临时文件残留", CountTempFiles(appDir) == 0);
            }

            Section("贡品：去黑底 JPG 转 PNG，同时保持列表选中别的贡品");
            SelectOffering(form, "彩底贡品");
            Check("先选中彩底贡品（供后续校验选中不跳走）", SelectedOfList(form, "_lstOfferings") == "彩底贡品" && SamePath((string)Get(form, "_currentOfferingFile"), offColorPng));
            string shaOffBlack = ShaFile(offBlackJpg);
            int backupsBefore6 = CountBackups(appDir);
            Image slot1Before = slots[1].Image;
            CutoutApplyResult r6 = form.ApplyAutoCutoutToOffering("黑底贡品");
            Check("贡品去黑底：JPG 抠图成功", r6.Success, r6.Error);
            if (r6.Success)
            {
                Check("贡品去黑底：识别为去黑底", !r6.RemovedWhite);
                Check("贡品去黑底：去除的实心背景像素数合理", r6.RemovedPixels >= 1700 && r6.RemovedPixels <= 2048, "removed=" + r6.RemovedPixels);
                Check("贡品去黑底：输出为同名 png 且旧 jpg 已移走", SamePath(r6.OutputPath, offBlackPng) && File.Exists(offBlackPng) && !File.Exists(offBlackJpg));
                Check("贡品去黑底：备份保留原 jpg 字节", !string.IsNullOrEmpty(r6.BackupPath) && File.Exists(r6.BackupPath) && r6.BackupPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) && ShaFile(r6.BackupPath) == shaOffBlack);
                Check("贡品去黑底：备份数量 +1", CountBackups(appDir) == backupsBefore6 + 1);
                Check("贡品去黑底：无临时文件残留", CountTempFiles(appDir) == 0);
                Check("贡品去黑底：槽1 换成新图对象且透明底正确", slots[1].Image != null && !ReferenceEquals(slots[1].Image, slot1Before) && ((Bitmap)slots[1].Image).GetPixel(0, 0).A == 0 && PixelNear(slots[1].Image, 24, 24, 255, 0, 190, 60, 20), slots[1].Image == null ? "null" : ColorText(((Bitmap)slots[1].Image).GetPixel(24, 24)));
                Check("贡品去黑底：槽0 仍是已抠好的透明蓝方块", slots[0].Image != null && ((Bitmap)slots[0].Image).GetPixel(0, 0).A == 0 && PixelNear(slots[0].Image, 24, 24, 255, 30, 80, 230, 4));
                Check("贡品去黑底：槽2 仍是彩底黄方块", slots[2].Image != null && PixelNear(slots[2].Image, 1, 1, 255, 200, 50, 150, 2));
                Check("贡品去黑底：三槽下拉选择保持不变", (string)combos[0].SelectedItem == "白底贡品" && (string)combos[1].SelectedItem == "黑底贡品" && (string)combos[2].SelectedItem == "彩底贡品");
                Check("贡品去黑底：列表仍选中彩底贡品且指针不变", SelectedOfList(form, "_lstOfferings") == "彩底贡品" && SamePath((string)Get(form, "_currentOfferingFile"), offColorPng), "selected=" + SelectedOfList(form, "_lstOfferings") + " current=" + (string)Get(form, "_currentOfferingFile"));
                Check("贡品去黑底：列表项数不变、无 jpg 残留", CountOfList(form, "_lstOfferings") == 3 && Directory.GetFiles(offeringsDir, "*.jpg").Length == 0);
            }

            Section("贡品：失败或不存在时不动界面");
            Image slot2BeforeFail = slots[2].Image;
            int backupsBefore7 = CountBackups(appDir);
            CutoutApplyResult r7 = form.ApplyAutoCutoutToOffering("彩底贡品");
            Check("贡品彩底：识别不出白/黑底并放弃", !r7.Success && !string.IsNullOrEmpty(r7.Error) && (r7.Error.IndexOf("白底") >= 0 || r7.Error.IndexOf("黑底") >= 0), r7.Error);
            Check("贡品彩底：原文件字节不变", File.Exists(offColorPng) && ShaFile(offColorPng) == offColorSha);
            Check("贡品彩底：不产生备份或临时文件", CountBackups(appDir) == backupsBefore7 && CountTempFiles(appDir) == 0);
            Check("贡品彩底：槽2 图片对象未被替换", ReferenceEquals(slots[2].Image, slot2BeforeFail));
            Check("贡品彩底：列表选择与当前指针保持", SelectedOfList(form, "_lstOfferings") == "彩底贡品" && SamePath((string)Get(form, "_currentOfferingFile"), offColorPng));
            CutoutApplyResult rMissO = form.ApplyAutoCutoutToOffering("不存在的贡品");
            Check("不存在的贡品：返回失败提示", !rMissO.Success && !string.IsNullOrEmpty(rMissO.Error), rMissO.Error);
            CutoutApplyResult rEmptyO = form.ApplyAutoCutoutToOffering("");
            Check("空名字贡品：返回失败提示", !rEmptyO.Success && !string.IsNullOrEmpty(rEmptyO.Error), rEmptyO.Error);

            Section("文件级保护：同名冲突、坏图、丢失文件");
            string extraDir = Path.Combine(appDir, "extra_cases");
            Directory.CreateDirectory(extraDir);
            string conflictJpg = Path.Combine(extraDir, "冲突.jpg");
            using (Bitmap b = NewBitmap(32, 32, Color.White))
            {
                FillRect(b, 8, 8, 16, 16, Rgb(30, 80, 230));
                b.Save(conflictJpg, ImageFormat.Jpeg);
            }
            string conflictPng = Path.Combine(extraDir, "冲突.png");
            using (Bitmap b = NewBitmap(8, 8, Rgb(200, 50, 150))) b.Save(conflictPng, ImageFormat.Png);
            string conflictJpgSha = ShaFile(conflictJpg);
            string conflictPngSha = ShaFile(conflictPng);
            int backupsBefore9 = CountBackups(appDir);
            CutoutApplyResult r9 = InvokeApplyCutoutToFile(form, conflictJpg);
            Check("同名 png 已存在：拒绝覆盖", r9 != null && !r9.Success && !string.IsNullOrEmpty(r9.Error) && (r9.Error.IndexOf("同名") >= 0 || r9.Error.IndexOf("已有") >= 0), r9 == null ? "null" : r9.Error);
            Check("同名冲突：jpg 与已有 png 都原样保留", File.Exists(conflictJpg) && File.Exists(conflictPng) && ShaFile(conflictJpg) == conflictJpgSha && ShaFile(conflictPng) == conflictPngSha);
            Check("同名冲突：不产生备份或临时文件", CountBackups(appDir) == backupsBefore9 && CountTempFiles(appDir) == 0);

            string badPath = Path.Combine(extraDir, "坏图.png");
            File.WriteAllBytes(badPath, Encoding.ASCII.GetBytes("this is not a valid image file at all 0123456789"));
            string badSha = ShaFile(badPath);
            int backupsBeforeBad = CountBackups(appDir);
            CutoutApplyResult rBad = InvokeApplyCutoutToFile(form, badPath);
            Check("坏图：失败但不抛未捕获异常", rBad != null && !rBad.Success && !string.IsNullOrEmpty(rBad.Error), rBad == null ? "null" : rBad.Error);
            Check("坏图：原文件保留且不产生备份/临时文件", File.Exists(badPath) && ShaFile(badPath) == badSha && CountBackups(appDir) == backupsBeforeBad && CountTempFiles(appDir) == 0);

            CutoutApplyResult rMissing = InvokeApplyCutoutToFile(form, Path.Combine(extraDir, "没有这个文件.png"));
            Check("丢失文件：返回失败提示", rMissing != null && !rMissing.Success && !string.IsNullOrEmpty(rMissing.Error), rMissing == null ? "null" : rMissing.Error);

            Section("收尾：备份目录不混入素材列表");
            Check("备份都在 Assets/cutout_backups 下", Directory.Exists(backupDir) && CountBackups(appDir) >= 4, "backups=" + CountBackups(appDir));
            Check("备份目录未改变受供者/贡品列表项数", CountOfList(form, "_lstDeities") == 5 && CountOfList(form, "_lstOfferings") == 3);
            Check("全程未在素材目录留下临时文件", CountTempFiles(Path.Combine(appDir, "Assets", "Deities")) == 0 && CountTempFiles(Path.Combine(appDir, "Assets", "Offerings")) == 0);

            form.Close();
            Pump(30);
            form.Dispose();
            form = null;
        }
        finally
        {
            if (form != null)
            {
                try { form.Close(); } catch { }
                try { form.Dispose(); } catch { }
            }
        }
    }

    // ================================================================
    //  入口
    // ================================================================

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string root = Path.GetDirectoryName(typeof(CutoutTest).Assembly.Location);
        string appDir = Path.Combine(root, "_cutout_test");
        try
        {
            if (Directory.Exists(appDir)) Directory.Delete(appDir, true);
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL  临时目录不可用: " + ex.Message);
            return 1;
        }
        Directory.CreateDirectory(appDir);
        try
        {
            AlgorithmTests();
            string deitiesDir, offeringsDir;
            SetupFixtures(appDir, out deitiesDir, out offeringsDir);
            FormTests(appDir, deitiesDir, offeringsDir);
        }
        catch (Exception ex)
        {
            _fail++;
            Console.WriteLine("FAIL  测试过程抛出异常: " + ex);
        }
        finally
        {
            try { if (Directory.Exists(appDir)) Directory.Delete(appDir, true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine("自动抠图专项: PASS=" + _pass + " FAIL=" + _fail);
        Console.WriteLine(_fail == 0 ? "RESULT_OK" : "RESULT_FAIL");
        return _fail == 0 ? 0 : 1;
    }
}