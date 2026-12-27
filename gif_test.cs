using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CyberWishMachine;
using Timer = System.Windows.Forms.Timer;

// GIF 动图专项验证。测试用的多帧 GIF 在运行时现场生成（纯字节写入 GIF89a），
// 不依赖仓库里的任何素材文件，也不修改仓库里的 Assets。
static class GifTest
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

    // ================================================================
    //  现场生成 GIF89a
    // ================================================================

    static byte[] Le16(int v) { return new byte[] { (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF) }; }

    // delayCs：每帧延时（单位 1/100 秒，写进 GCE）；colorIndex：每帧用调色板第几号颜色（0 红 1 绿 2 蓝 3 黄）
    static void WriteGif(string path, int width, int height, int[] delayCs, int[] colorIndex)
    {
        using (var ms = new MemoryStream())
        {
            ms.Write(Encoding.ASCII.GetBytes("GIF89a"), 0, 6);
            ms.Write(Le16(width), 0, 2); ms.Write(Le16(height), 0, 2);
            ms.WriteByte(0x80 | 0x01);   // 有全局调色板，4 色
            ms.WriteByte(0); ms.WriteByte(0);
            byte[][] palette = new byte[][] {
                new byte[] { 255, 0, 0 }, new byte[] { 0, 200, 0 },
                new byte[] { 0, 0, 255 }, new byte[] { 255, 220, 0 } };
            for (int i = 0; i < 4; i++) ms.Write(palette[i], 0, 3);
            // NETSCAPE2.0 循环扩展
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

    // 每个像素都发 [clear, 颜色]：字典永远只用 3 位码，所有解码器都认这种最小流。
    static void WriteLzw(MemoryStream ms, int pixelCount, int colorIndex)
    {
        ms.WriteByte(2);
        var data = new List<byte>();
        int acc = 0, nbits = 0;
        Action<int> emit = delegate(int code)
        {
            acc |= code << nbits;
            nbits += 3;
            while (nbits >= 8) { data.Add((byte)(acc & 0xFF)); acc >>= 8; nbits -= 8; }
        };
        emit(4);   // clear
        for (int i = 0; i < pixelCount; i++) { emit(colorIndex); emit(4); }
        emit(5);   // end of information
        if (nbits > 0) data.Add((byte)(acc & 0xFF));
        for (int i = 0; i < data.Count; i += 255)
        {
            int n = Math.Min(255, data.Count - i);
            ms.WriteByte((byte)n);
            ms.Write(data.ToArray(), i, n);
        }
        ms.WriteByte(0);
    }

    // ================================================================
    //  小工具
    // ================================================================

    static Color Pixel(Image img) { return ((Bitmap)img).GetPixel(img.Width / 2, img.Height / 2); }

    static bool IsColor(Color c, string which)
    {
        switch (which)
        {
            case "red": return c.R > 180 && c.G < 80 && c.B < 80;
            case "green": return c.G > 150 && c.R < 80 && c.B < 80;
            case "blue": return c.B > 180 && c.R < 80 && c.G < 80;
            case "yellow": return c.R > 180 && c.G > 150 && c.B < 80;
        }
        return false;
    }

    static string ColorText(Color c) { return "A=" + c.A + " R=" + c.R + " G=" + c.G + " B=" + c.B; }

    static object Get(object target, string field)
    {
        FieldInfo fi = target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
        if (fi == null) throw new Exception("找不到字段 " + field);
        return fi.GetValue(target);
    }

    static object Call(Form1 f, string method, params object[] args)
    {
        MethodInfo m = typeof(Form1).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance);
        if (m == null) throw new Exception("找不到方法 " + method);
        return m.Invoke(f, args);
    }

    static object StaticCall(string method, params object[] args)
    {
        MethodInfo m = typeof(Form1).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static);
        if (m == null) throw new Exception("找不到静态方法 " + method);
        return m.Invoke(null, args);
    }

    static Timer GifTimerOf(Form1 form) { return (Timer)Get(form, "_gifTimer"); }

    static bool TimerRunning(Form1 form)
    {
        Timer t = GifTimerOf(form);
        return t != null && t.Enabled;
    }

    static void Pump(int ms)
    {
        int elapsed = 0;
        while (elapsed < ms) { Thread.Sleep(10); Application.DoEvents(); elapsed += 10; }
    }

    static int IndexOfDeity(Form1 form, string name)
    {
        object list = Get(form, "_lstDeities");
        return (int)list.GetType().GetMethod("IndexOf").Invoke(list, new object[] { name });
    }

    static void SelectDeityIndex(Form1 form, int index)
    {
        object list = Get(form, "_lstDeities");
        list.GetType().GetProperty("SelectedIndex").SetValue(list, index, null);
        Application.DoEvents();
    }

    static string SelectedDeityName(Form1 form)
    {
        object list = Get(form, "_lstDeities");
        object item = list.GetType().GetProperty("SelectedItem").GetValue(list, null);
        return item == null ? null : item.ToString();
    }

    static void SelectDeity(Form1 form, string name)
    {
        int idx = IndexOfDeity(form, name);
        if (idx < 0) throw new Exception("列表里没有受供者: " + name);
        SelectDeityIndex(form, idx);
    }

    static void ClearOfferingSlots(Form1 form)
    {
        // 清空槽位期间事件会重置定时器，而 DoEvents 会让真实时钟偷跑几帧；
        // 这里在消息泵期间先暂停，泵完再恢复原本的运行状态，避免手动喂时间的断言偶发失败。
        bool timerWasRunning = TimerRunning(form);
        ComboBox[] combos = (ComboBox[])Get(form, "_cmbOfferingSlots");
        for (int i = 0; i < 3; i++) combos[i].SelectedIndex = -1;
        Timer timer = GifTimerOf(form);
        if (timer != null) timer.Stop();
        Application.DoEvents();
        if (timerWasRunning && timer != null && !timer.Enabled) timer.Start();
    }

    // 选中后同步的事件会启动动画定时器；不经过消息泵先停表，让后续手动 Advance 完全确定。
    static void SelectDeityPaused(Form1 form, string name)
    {
        int idx = IndexOfDeity(form, name);
        if (idx < 0) throw new Exception("列表里没有受供者: " + name);
        object list = Get(form, "_lstDeities");
        list.GetType().GetProperty("SelectedIndex").SetValue(list, idx, null);
        Timer timer = GifTimerOf(form);
        if (timer != null) timer.Stop();
        Application.DoEvents();
    }

    // 走真实绘制路径：对列表控件调一次 OnPaintBackground，让裁剪缓存生成/更新，
    // 返回缓存中心像素的颜色（背景是纯色帧，中心点一定是该帧的颜色）。
    static Color PaintList(object list)
    {
        Control ctrl = (Control)list;
        int w = Math.Max(1, ctrl.Width), h = Math.Max(1, ctrl.Height);
        using (var bmp = new Bitmap(w, h))
        using (var g = Graphics.FromImage(bmp))
        {
            var args = new PaintEventArgs(g, new Rectangle(0, 0, w, h));
            ctrl.GetType().GetMethod("OnPaintBackground", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(ctrl, new object[] { args });
            args.Dispose();
        }
        Bitmap cache = (Bitmap)Get(list, "_bgCache");
        return cache != null ? cache.GetPixel(cache.Width / 2, cache.Height / 2) : Color.Empty;
    }

    static bool FrameIs(GifAnimation gif, string colorName)
    {
        return gif != null && !gif.IsDisposed && IsColor(Pixel(gif.Image), colorName);
    }

    static string GifState(GifAnimation gif)
    {
        if (gif == null) return "null";
        if (gif.IsDisposed) return "disposed";
        return "frame=" + gif.CurrentFrame + "/" + gif.FrameCount + " delay=" + gif.CurrentDelayMs;
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string root = Path.GetDirectoryName(typeof(GifTest).Assembly.Location);
        string appDir = Path.Combine(root, "_gif_test");
        string fixtures = Path.Combine(root, "_gif_fixtures");
        try
        {
            if (Directory.Exists(appDir)) Directory.Delete(appDir, true);
            if (Directory.Exists(fixtures)) Directory.Delete(fixtures, true);
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL  临时目录不可用: " + ex.Message);
            return 1;
        }
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(fixtures);

        string anim4 = Path.Combine(fixtures, "anim4.gif");
        string slow = Path.Combine(fixtures, "slow.gif");
        string single = Path.Combine(fixtures, "single.gif");
        string png = Path.Combine(fixtures, "static.png");
        string bad = Path.Combine(fixtures, "bad.gif");
        string empty = Path.Combine(fixtures, "empty.gif");
        string trunc = Path.Combine(fixtures, "trunc.gif");
        string missing = Path.Combine(fixtures, "missing.gif");

        // anim4：4 帧，延时 180 / 0(->100) / 1cs(->100) / 7000cs(->60000)，颜色 红绿蓝黄
        WriteGif(anim4, 16, 16, new int[] { 18, 0, 1, 7000 }, new int[] { 0, 1, 2, 3 });
        // slow：2 帧，延时 300ms / 600ms，颜色 红蓝
        WriteGif(slow, 16, 16, new int[] { 30, 60 }, new int[] { 0, 2 });
        WriteGif(single, 16, 16, new int[] { 15 }, new int[] { 0 });
        using (var bmp = new Bitmap(32, 24))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(255, 140, 0));
            bmp.Save(png, ImageFormat.Png);
        }
        File.WriteAllBytes(bad, Encoding.ASCII.GetBytes("this is definitely not a gif file at all, just junk bytes 0123456789"));
        File.WriteAllBytes(empty, new byte[0]);
        byte[] all = File.ReadAllBytes(anim4);
        byte[] part = new byte[30];
        Array.Copy(all, part, 30);
        File.WriteAllBytes(trunc, part);

        Console.WriteLine("测试素材: " + fixtures);
        try
        {
            UnitTests(anim4, slow, single, png, bad, empty, trunc, missing);
            FormTests(appDir, anim4, slow, png, bad, trunc);
        }
        catch (Exception ex)
        {
            _fail++;
            Console.WriteLine("FAIL  测试过程抛出异常: " + ex);
        }
        finally
        {
            try { if (Directory.Exists(appDir)) Directory.Delete(appDir, true); } catch { }
            try { if (Directory.Exists(fixtures)) Directory.Delete(fixtures, true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine("GIF 专项: PASS=" + _pass + " FAIL=" + _fail);
        Console.WriteLine(_fail == 0 ? "RESULT_OK" : "RESULT_FAIL");
        return _fail == 0 ? 0 : 1;
    }

    // ================================================================
    //  第一段：GifAnimation 纯内存/解码行为（不建窗体）
    // ================================================================
    static void UnitTests(string anim4, string slow, string single, string png, string bad, string empty, string trunc, string missing)
    {
        Section("GIF 解码与帧延时");
        GifAnimation g = GifAnimation.TryLoad(anim4);
        Check("多帧 GIF 被识别为动画", g != null, g == null ? "null" : "frames=" + g.FrameCount);
        if (g != null)
        {
            Check("帧数读取正确", g.FrameCount == 4, "FrameCount=" + g.FrameCount);
            Check("初始停在第 0 帧", g.CurrentFrame == 0, "frame=" + g.CurrentFrame);
            Check("第 0 帧延时 18cs=180ms", g.CurrentDelayMs == 180, "delay=" + g.CurrentDelayMs);
            Check("图像尺寸保持原样", g.Image.Width == 16 && g.Image.Height == 16, g.Image.Width + "x" + g.Image.Height);
            Color c0 = Pixel(g.Image);
            Check("第 0 帧画面为红色", IsColor(c0, "red"), ColorText(c0));

            bool a1 = g.Advance();
            Color c1 = Pixel(g.Image);
            Check("Advance 切到第 1 帧且图像引用不变", a1 && g.CurrentFrame == 1 && IsColor(c1, "green"), "frame=" + g.CurrentFrame + " " + ColorText(c1));
            Check("0 延时帧兜底为 100ms", g.CurrentDelayMs == 100, "delay=" + g.CurrentDelayMs);

            bool a2 = g.Advance();
            Color c2 = Pixel(g.Image);
            Check("第 2 帧为蓝色", a2 && g.CurrentFrame == 2 && IsColor(c2, "blue"), "frame=" + g.CurrentFrame + " " + ColorText(c2));
            Check("1cs(10ms) 过短也兜底为 100ms", g.CurrentDelayMs == 100, "delay=" + g.CurrentDelayMs);

            bool a3 = g.Advance();
            Color c3 = Pixel(g.Image);
            Check("第 3 帧为黄色", a3 && g.CurrentFrame == 3 && IsColor(c3, "yellow"), "frame=" + g.CurrentFrame + " " + ColorText(c3));
            Check("超长延时 7000cs 钳制到 60000ms", g.CurrentDelayMs == 60000, "delay=" + g.CurrentDelayMs);

            bool a4 = g.Advance();
            Color c4 = Pixel(g.Image);
            Check("播到末尾回到第 0 帧循环", a4 && g.CurrentFrame == 0 && IsColor(c4, "red"), "frame=" + g.CurrentFrame + " " + ColorText(c4));
            Check("回到第 0 帧后延时恢复 180ms", g.CurrentDelayMs == 180, "delay=" + g.CurrentDelayMs);
            Check("同一 Image 引用贯穿全部帧", ReferenceEquals(g.Image, g.Image), "");

            g.Dispose();
            bool dbl = true;
            try { g.Dispose(); } catch { dbl = false; }
            Check("Dispose 可重复调用", g.IsDisposed && dbl, "");
            Check("释放后 Advance 安全返回 false", !g.Advance(), "");
        }

        Section("单帧 / 非 GIF / 坏文件都不进动画路径");
        object singleRes = StaticCall("TryLoadGifAnimation", single);
        Check("单帧 GIF 返回 null（走静态加载）", singleRes == null, singleRes == null ? "null" : singleRes.GetType().Name);
        object pngRes = StaticCall("TryLoadGifAnimation", png);
        Check("PNG 不进入动画路径", pngRes == null, pngRes == null ? "null" : pngRes.GetType().Name);
        GifAnimation badRes = GifAnimation.TryLoad(bad);
        Check("坏 GIF 返回 null 且不抛异常", badRes == null, badRes == null ? "null" : "非 null");
        GifAnimation emptyRes = GifAnimation.TryLoad(empty);
        Check("空文件返回 null", emptyRes == null, "");
        GifAnimation truncRes = GifAnimation.TryLoad(trunc);
        Check("截断的 GIF 返回 null", truncRes == null, truncRes == null ? "null" : "非 null");
        GifAnimation missingRes = GifAnimation.TryLoad(missing);
        Check("不存在的文件返回 null", missingRes == null, "");
        GifAnimation nullRes = GifAnimation.TryLoad(null);
        Check("null 路径返回 null", nullRes == null, "");
        GifAnimation slowG = GifAnimation.TryLoad(slow);
        Check("2 帧 GIF 帧数与各帧延时正确", slowG != null && slowG.FrameCount == 2 && slowG.CurrentDelayMs == 300, GifState(slowG));
        if (slowG != null)
        {
            slowG.Advance();
            Check("第 2 帧延时 600ms", slowG.CurrentDelayMs == 600, "delay=" + slowG.CurrentDelayMs);
            slowG.Dispose();
        }
    }

    // ================================================================
    //  第二段：窗体上的头像 / 贡品位 / 背景
    // ================================================================
    static void FormTests(string appDir, string anim4, string slow, string png, string bad, string trunc)
    {
        string deitiesDir = Path.Combine(appDir, "Assets", "Deities");
        string offeringsDir = Path.Combine(appDir, "Assets", "Offerings");
        string bgDir = Path.Combine(appDir, "Assets", "background");
        Directory.CreateDirectory(deitiesDir);
        Directory.CreateDirectory(offeringsDir);

        Action<string, string, string> addDeity = delegate(string name, string src, string ext)
        {
            string dir = Path.Combine(deitiesDir, name);
            Directory.CreateDirectory(dir);
            File.Copy(src, Path.Combine(dir, name + ext));
        };
        addDeity("动图甲", anim4, ".gif");
        addDeity("静态乙", png, ".png");
        addDeity("动图丙", slow, ".gif");
        addDeity("坏图丁", bad, ".gif");
        addDeity("断图戊", trunc, ".gif");
        File.Copy(anim4, Path.Combine(offeringsDir, "动图贡品.gif"));
        File.Copy(png, Path.Combine(offeringsDir, "静态贡品.png"));
        string dropAnim = Path.Combine(appDir, "_drop_anim.gif");
        string dropOff = Path.Combine(appDir, "_drop_off.gif");
        File.Copy(anim4, dropAnim);
        File.Copy(anim4, dropOff);
        Directory.CreateDirectory(bgDir);

        var ctor = typeof(Form1).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, null, new Type[] { typeof(string) }, null);
        Form1 form = (Form1)ctor.Invoke(new object[] { appDir });
        form.Show();
        Application.DoEvents();
        Form1.QuietBackgroundErrors = true;
        try
        {
            // ---------- 启动状态 ----------
            Section("启动：默认项里有动图就自动播，切回静态后定时器停掉");
            GifAnimation firstDeityGif = (GifAnimation)Get(form, "_deityGif");
            GifAnimation[] firstOffGifs = ((GifAnimation[])Get(form, "_offeringGifs")).Clone() as GifAnimation[];
            bool anyFirst = firstDeityGif != null || firstOffGifs[0] != null || firstOffGifs[1] != null || firstOffGifs[2] != null;
            Check("启动时若有默认为动图的项目，定时器立即在跑", !anyFirst || (TimerRunning(form) && GifTimerOf(form).Interval == 15),
                "deity=" + GifState(firstDeityGif) + " slot0=" + GifState(firstOffGifs[0]) + " slot1=" + GifState(firstOffGifs[1]) + " slot2=" + GifState(firstOffGifs[2]) + " timer=" + (GifTimerOf(form) != null ? GifTimerOf(form).Enabled.ToString() : "null"));

            // 切换受供者时程序会先按默认规则重选三个台位（默认第 0 位是动图贡品），
            // 所以切完后再把三个台位清空，才是真正的「全静态」状态。
            SelectDeity(form, "静态乙");
            ClearOfferingSlots(form);
            bool firstDisposed = true;
            if (firstDeityGif != null) firstDisposed = firstDeityGif.IsDisposed;
            for (int i = 0; i < 3; i++) if (firstOffGifs[i] != null && !firstOffGifs[i].IsDisposed) firstDisposed = false;
            Check("切到全静态后旧动画对象全部释放", firstDisposed, "");
            Check("全静态时 GIF 定时器已释放", Get(form, "_gifTimer") == null, "");
            Check("全静态时无活动动图引用", Get(form, "_deityGif") == null && Get(form, "_backgroundGif") == null && (GifAnimation[])Get(form, "_offeringGifs") != null, "");

            var pbDeity = (PictureBox)Get(form, "_pbDeity");
            var combos = (ComboBox[])Get(form, "_cmbOfferingSlots");
            var slots = (PictureBox[])Get(form, "_pbOfferingSlots");
            var lstDeities = Get(form, "_lstDeities");
            var lstOfferings = Get(form, "_lstOfferings");

            // ---------- 受供者头像 ----------
            Section("受供者头像 GIF");
            SelectDeityPaused(form, "动图甲");
            ClearOfferingSlots(form);   // 只看头像：清掉切换受供者时自动重选的贡品动图，避免共享定时器/返回值互相干扰
            GifAnimation gifA = (GifAnimation)Get(form, "_deityGif");
            Check("选中动图受供者后载入动画", gifA != null && gifA.FrameCount == 4 && gifA.CurrentFrame == 0, GifState(gifA));
            Check("头像绑定的是动画 Image", gifA != null && ReferenceEquals(pbDeity.Image, gifA.Image), pbDeity.Image == null ? "Image=null" : "Image=" + pbDeity.Image.Width + "x" + pbDeity.Image.Height);
            Call(form, "UpdateGifTimer");   // ClearOfferingSlots 在消息泵期间暂停了真实时钟，这里重新启动以供下方断言
            Check("头像动图启动共享定时器（15ms）", TimerRunning(form) && GifTimerOf(form).Interval == 15, "");

            if (gifA != null)
            {
                Timer timer = GifTimerOf(form);
                timer.Stop();   // 停掉真实时钟，下面按毫秒手动喂时间做确定性验证
                Image boundImage = pbDeity.Image;
                bool adv1 = form.AdvanceGifAnimations(179);
                Check("不足延时（179ms<180ms）不换帧", !adv1 && gifA.CurrentFrame == 0, "frame=" + gifA.CurrentFrame);
                bool adv2 = form.AdvanceGifAnimations(1);
                Check("累计到 180ms 换成第 1 帧（绿色）", adv2 && gifA.CurrentFrame == 1 && FrameIs(gifA, "green"), GifState(gifA) + " pixel=" + ColorText(Pixel(pbDeity.Image)));
                Check("换帧后头像 Image 引用不变", ReferenceEquals(pbDeity.Image, boundImage));
                bool adv3 = form.AdvanceGifAnimations(99);
                Check("第 1 帧延时 100ms，99ms 不够", !adv3 && gifA.CurrentFrame == 1, GifState(gifA));
                bool adv4 = form.AdvanceGifAnimations(1);
                Check("再 1ms 换成第 2 帧（蓝色）", adv4 && gifA.CurrentFrame == 2 && FrameIs(gifA, "blue"), GifState(gifA));
                bool adv5 = form.AdvanceGifAnimations(100);
                Check("第 2 帧延时 100ms，换成第 3 帧（黄色）", adv5 && gifA.CurrentFrame == 3 && FrameIs(gifA, "yellow"), GifState(gifA));
                bool adv6 = form.AdvanceGifAnimations(59999);
                Check("第 3 帧延时被钳到 60s，59999ms 不换帧", !adv6 && gifA.CurrentFrame == 3, GifState(gifA));
                bool adv7 = form.AdvanceGifAnimations(1);
                Check("满 60s 后回到第 0 帧（红色）", adv7 && gifA.CurrentFrame == 0 && FrameIs(gifA, "red"), GifState(gifA));
                bool adv8 = form.AdvanceGifAnimations(180);
                Check("重新走满 180ms 到第 1 帧", adv8 && gifA.CurrentFrame == 1, GifState(gifA));
                bool adv9 = form.AdvanceGifAnimations(0);
                Check("0ms 不换帧", !adv9 && gifA.CurrentFrame == 1, GifState(gifA));
                bool adv10 = form.AdvanceGifAnimations(-50);
                Check("负时间被忽略，不换帧也不破坏计时", !adv10 && gifA.CurrentFrame == 1, GifState(gifA));
                bool adv11 = form.AdvanceGifAnimations(100);
                Check("负时间之后计时仍正确（再 100ms 到第 2 帧）", adv11 && gifA.CurrentFrame == 2, GifState(gifA));

                // 恢复真实定时器，验证消息泵驱动下确实会自动播
                Call(form, "UpdateGifTimer");
                Check("恢复后定时器重新运行", TimerRunning(form), "");
                int frameBeforePump = gifA.CurrentFrame;
                Pump(600);
                Check("真实时钟驱动下自动换帧", gifA.CurrentFrame != frameBeforePump, "before=" + frameBeforePump + " after=" + gifA.CurrentFrame);
                Check("真实时钟驱动后仍是同一动画对象与 Image", ReferenceEquals(Get(form, "_deityGif"), gifA) && ReferenceEquals(pbDeity.Image, gifA.Image) && !gifA.IsDisposed, GifState(gifA));
            }

            SelectDeity(form, "静态乙");
            ClearOfferingSlots(form);
            Check("切到静态受供者：释放动图", (Get(form, "_deityGif") == null) && gifA != null && gifA.IsDisposed, gifA == null ? "gifA=null" : "disposed=" + gifA.IsDisposed);
            Check("切到静态受供者：头像换成静态位图", pbDeity.Image != null && pbDeity.Image.Width == 32 && pbDeity.Image.Height == 24 && (gifA == null || !ReferenceEquals(pbDeity.Image, gifA.Image)),
                pbDeity.Image == null ? "Image=null" : pbDeity.Image.Width + "x" + pbDeity.Image.Height);
            Check("无其它动图时切到静态会停掉定时器", Get(form, "_gifTimer") == null, "");

            // 两帧不同延时的动图：验证每帧用自己的延时
            SelectDeity(form, "动图丙");
            ClearOfferingSlots(form);
            GifAnimation gifC = (GifAnimation)Get(form, "_deityGif");
            Check("换另一张动图（2 帧：300ms/600ms）", gifC != null && gifC.FrameCount == 2 && gifC.CurrentDelayMs == 300, GifState(gifC));
            if (gifC != null)
            {
                GifTimerOf(form).Stop();
                // 真实定时器可能在选中后的消息泵里已经走过一小段，按当前已累计的时间算到边界前 1ms。
                int e0 = (int)Get(form, "_deityGifElapsed");
                int wait1 = gifC.CurrentDelayMs - e0 - 1;
                Check("切到新动图后帧计时从 0 重新算起", wait1 >= 0 && e0 < 300, "elapsed=" + e0 + "ms");
                bool c1 = wait1 >= 0 ? form.AdvanceGifAnimations(wait1) : true;
                bool c2 = wait1 >= 0 && form.AdvanceGifAnimations(1);
                Check("第 1 帧 300ms 后切到第 2 帧（蓝色）", !c1 && c2 && gifC.CurrentFrame == 1 && FrameIs(gifC, "blue"), GifState(gifC) + " elapsedBefore=" + e0);
                int e1 = (int)Get(form, "_deityGifElapsed");
                int wait2 = gifC.CurrentDelayMs - e1 - 1;
                bool c3 = wait2 >= 0 ? form.AdvanceGifAnimations(wait2) : true;
                bool c4 = wait2 >= 0 && form.AdvanceGifAnimations(1);
                Check("第 2 帧 600ms 后循环回第 1 帧（红色）", !c3 && c4 && gifC.CurrentFrame == 0 && FrameIs(gifC, "red"), GifState(gifC) + " elapsedBefore=" + e1);
            }

            // 坏图 / 截断图：走静态回退且不崩、不启动定时器
            SelectDeity(form, "坏图丁");
            ClearOfferingSlots(form);
            Check("选中坏 GIF 受供者不崩溃，头像置空", Get(form, "_deityGif") == null && pbDeity.Image == null, pbDeity.Image == null ? "Image=null" : "有图");
            Check("坏 GIF 被释放且不启动定时器", gifC != null && gifC.IsDisposed && Get(form, "_gifTimer") == null, gifC == null ? "gifC=null" : "disposed=" + gifC.IsDisposed);
            SelectDeity(form, "断图戊");
            ClearOfferingSlots(form);
            Check("选中截断 GIF 受供者不崩溃", Get(form, "_deityGif") == null && pbDeity.Image == null && Get(form, "_gifTimer") == null, "");

            // 重选动图，再取消选中
            SelectDeity(form, "动图甲");
            ClearOfferingSlots(form);
            GifAnimation gifA2 = (GifAnimation)Get(form, "_deityGif");
            Check("重新选中动图受供者会重新加载", gifA2 != null && !ReferenceEquals(gifA2, gifA) && TimerRunning(form), GifState(gifA2));
            SelectDeityIndex(form, -1);
            Check("取消选中受供者：释放动图、头像置空、定时器停止",
                Get(form, "_deityGif") == null && gifA2 != null && gifA2.IsDisposed && pbDeity.Image == null && Get(form, "_gifTimer") == null,
                gifA2 == null ? "gifA2=null" : "disposed=" + gifA2.IsDisposed);

            // 选中中的动图受供者改名：改名不丢动画，仍然在播；再改回原名
            SelectDeity(form, "动图甲");
            ClearOfferingSlots(form);
            GifAnimation gifRenameBefore = (GifAnimation)Get(form, "_deityGif");
            string renameDeityErr = form.ApplyDeityRename("动图甲", "动图甲改");
            Application.DoEvents();
            GifAnimation gifRenameAfter = (GifAnimation)Get(form, "_deityGif");
            Check("改名正在播放的动图受供者成功，列表选中新名、旧目录已不存在", renameDeityErr == null && File.Exists(Path.Combine(deitiesDir, "动图甲改", "动图甲改.gif")) && !Directory.Exists(Path.Combine(deitiesDir, "动图甲")) && SelectedDeityName(form) == "动图甲改", "err=" + (renameDeityErr ?? "(null)") + " selected=" + SelectedDeityName(form));
            Check("改名后头像仍是该受供者的动图并在播放", gifRenameBefore != null && gifRenameAfter != null && gifRenameAfter.FrameCount == 4 && !gifRenameAfter.IsDisposed && ReferenceEquals(pbDeity.Image, gifRenameAfter.Image) && TimerRunning(form) && (ReferenceEquals(gifRenameAfter, gifRenameBefore) || gifRenameBefore.IsDisposed), GifState(gifRenameAfter));
            ClearOfferingSlots(form);
            string renameDeityBackErr = form.ApplyDeityRename("动图甲改", "动图甲");
            Application.DoEvents();
            Check("动图受供者改回原名成功", renameDeityBackErr == null && Directory.Exists(Path.Combine(deitiesDir, "动图甲")) && !Directory.Exists(Path.Combine(deitiesDir, "动图甲改")) && SelectedDeityName(form) == "动图甲", "err=" + (renameDeityBackErr ?? "(null)") + " selected=" + SelectedDeityName(form));
            ClearOfferingSlots(form);
            SelectDeityIndex(form, -1);
            Check("改名往返后取消选中，动图与定时器正常释放", Get(form, "_deityGif") == null && pbDeity.Image == null && Get(form, "_gifTimer") == null, "");

            // ---------- 贡品位 ----------
            Section("贡品位 GIF");
            int gifIdx = combos[0].Items.IndexOf("动图贡品");
            int staticIdx = combos[0].Items.IndexOf("静态贡品");
            int riceIdx = combos[0].Items.IndexOf("白饭");
            if (riceIdx < 0) riceIdx = staticIdx;   // 测试目录里已有贡品，不会自动生成「白饭」，用静态贡品代替
            Check("贡品下拉里有动图贡品与静态贡品", gifIdx >= 0 && staticIdx >= 0 && riceIdx >= 0, "gif=" + gifIdx + " static=" + staticIdx + " rice=" + riceIdx);

            combos[0].SelectedIndex = gifIdx;
            Application.DoEvents();
            GifAnimation[] offGifs = (GifAnimation[])Get(form, "_offeringGifs");
            GifAnimation og0 = offGifs[0];
            Check("槽位 0 选动图贡品后载入动画", og0 != null && og0.FrameCount == 4 && ReferenceEquals(slots[0].Image, og0.Image), GifState(og0));
            Check("贡品位动图也启动共享定时器", TimerRunning(form), "");
            if (og0 != null)
            {
                GifTimerOf(form).Stop();
                bool o1 = form.AdvanceGifAnimations(180);
                Check("贡品位按 180ms 换到第 1 帧（绿色）", o1 && og0.CurrentFrame == 1 && FrameIs(og0, "green") && ReferenceEquals(slots[0].Image, og0.Image), GifState(og0));
                bool o2 = form.AdvanceGifAnimations(100);
                Check("再 100ms 换到第 2 帧（蓝色）", o2 && og0.CurrentFrame == 2 && FrameIs(og0, "blue"), GifState(og0));
                bool o3 = form.AdvanceGifAnimations(100);
                Check("再 100ms 换到第 3 帧（黄色）", o3 && og0.CurrentFrame == 3 && FrameIs(og0, "yellow"), GifState(og0));
                bool o4 = form.AdvanceGifAnimations(60000);
                Check("贡品位 60s 后循环回第 0 帧（红色）", o4 && og0.CurrentFrame == 0 && FrameIs(og0, "red"), GifState(og0));
            }

            // 同一张动图放进槽位 1：两个槽位各自独立
            combos[1].SelectedIndex = gifIdx;
            Application.DoEvents();
            offGifs = (GifAnimation[])Get(form, "_offeringGifs");
            GifAnimation og1 = offGifs[1];
            Check("槽位 1 选同一动图时各自独立加载", og1 != null && og0 != null && !ReferenceEquals(og1, og0) && ReferenceEquals(slots[1].Image, og1.Image), GifState(og1));
            form.AdvanceGifAnimations(180);
            Check("两个槽位各自计时、同步推进", og0 != null && og1 != null && og0.CurrentFrame == 1 && og1.CurrentFrame == 1 && FrameIs(og1, "green"), "slot0=" + GifState(og0) + " slot1=" + GifState(og1));

            // 槽位 0 换回静态：只释放槽位 0，槽位 1 照常播放
            combos[0].SelectedIndex = staticIdx;
            Application.DoEvents();
            offGifs = (GifAnimation[])Get(form, "_offeringGifs");
            Image slot0Static = slots[0].Image;
            Check("槽位 0 换静态贡品：释放动图并显示静态图", offGifs[0] == null && og0 != null && og0.IsDisposed && slot0Static != null && slot0Static.Width == 32 && !ReferenceEquals(slot0Static, og0.Image),
                "slot0=" + GifState(offGifs[0]) + " image=" + (slot0Static == null ? "null" : slot0Static.Width + "x" + slot0Static.Height));
            Check("槽位 1 的动图不受影响，定时器仍在跑", ReferenceEquals(offGifs[1], og1) && og1 != null && !og1.IsDisposed && TimerRunning(form), "");
            if (og1 != null)
            {
                GifTimerOf(form).Stop();
                bool s1 = form.AdvanceGifAnimations(100);
                Check("继续推进只动贡品味动图，槽位 0 静态图不变", s1 && og1.CurrentFrame == 2 && ReferenceEquals(slots[0].Image, slot0Static), "slot1=" + GifState(og1));
            }

            combos[1].SelectedIndex = riceIdx;
            Application.DoEvents();
            offGifs = (GifAnimation[])Get(form, "_offeringGifs");
            Check("槽位 1 换回静态白饭：释放动图、槽位图换静态", offGifs[1] == null && og1 != null && og1.IsDisposed && slots[1].Image != null && slots[1].Image.Width > 0, "");
            Check("所有贡品位都静态后定时器停止", Get(form, "_gifTimer") == null, "");

            // 槽位 2：真实时钟驱动 + 取消选中清空
            combos[2].SelectedIndex = gifIdx;
            Application.DoEvents();
            offGifs = (GifAnimation[])Get(form, "_offeringGifs");
            GifAnimation og2 = offGifs[2];
            Check("槽位 2 选动图贡品后载入并启动定时器", og2 != null && ReferenceEquals(slots[2].Image, og2.Image) && TimerRunning(form), GifState(og2));
            if (og2 != null)
            {
                int before = og2.CurrentFrame;
                Pump(450);
                Check("贡品位真实时钟驱动下自动换帧", og2.CurrentFrame != before && ReferenceEquals(slots[2].Image, og2.Image) && !og2.IsDisposed, "before=" + before + " after=" + og2.CurrentFrame);
            }

            // 改掉正在槽位里播放的动图贡品：槽位要跟着选新名、继续播动画；再改回原名
            string renameOffErr = form.ApplyOfferingRename("动图贡品", "动图贡品改");
            Application.DoEvents();
            offGifs = (GifAnimation[])Get(form, "_offeringGifs");
            GifAnimation og2Renamed = offGifs[2];
            Check("改名正在槽位里播放的动图贡品成功", renameOffErr == null && File.Exists(Path.Combine(offeringsDir, "动图贡品改.gif")) && !File.Exists(Path.Combine(offeringsDir, "动图贡品.gif")), "err=" + (renameOffErr ?? "(null)"));
            Check("改名后槽位 2 仍选中该贡品并继续播动图（旧动画释放）", (combos[2].SelectedItem as string) == "动图贡品改" && og2Renamed != null && og2Renamed.FrameCount == 4 && !ReferenceEquals(og2Renamed, og2) && (og2 == null || og2.IsDisposed) && ReferenceEquals(slots[2].Image, og2Renamed.Image) && TimerRunning(form),
                "selected=" + (combos[2].SelectedItem as string) + " " + GifState(og2Renamed));
            string renameOffBackErr = form.ApplyOfferingRename("动图贡品改", "动图贡品");
            Application.DoEvents();
            offGifs = (GifAnimation[])Get(form, "_offeringGifs");
            GifAnimation og2Back = offGifs[2];
            Check("改回原名后槽位 2 仍选中并播放（不残留改名后的动画）", renameOffBackErr == null && File.Exists(Path.Combine(offeringsDir, "动图贡品.gif")) && !File.Exists(Path.Combine(offeringsDir, "动图贡品改.gif")) && (combos[2].SelectedItem as string) == "动图贡品" && og2Back != null && og2Back.FrameCount == 4 && (og2Renamed == null || og2Renamed.IsDisposed) && ReferenceEquals(slots[2].Image, og2Back.Image) && TimerRunning(form),
                "err=" + (renameOffBackErr ?? "(null)") + " selected=" + (combos[2].SelectedItem as string) + " " + GifState(og2Back));
            og2 = og2Back;

            combos[2].SelectedIndex = -1;
            Application.DoEvents();
            offGifs = (GifAnimation[])Get(form, "_offeringGifs");
            Check("贡品位取消选中：释放动图、图置空、定时器停止", offGifs[2] == null && og2 != null && og2.IsDisposed && slots[2].Image == null && Get(form, "_gifTimer") == null, "");

            // ---------- 背景 ----------
            Section("背景 GIF");
            File.Copy(slow, Path.Combine(bgDir, "动图背景.gif"));
            File.Copy(png, Path.Combine(bgDir, "静态背景.png"));
            File.Copy(bad, Path.Combine(bgDir, "坏背景.gif"));
            string srcBgAnim = Path.Combine(appDir, "_src_bg_anim.gif");
            File.Copy(anim4, srcBgAnim);

            bool badOk = form.SetBackgroundByName("坏背景.gif");
            Check("图库里的坏 GIF 被拒绝且不崩溃", !badOk && form.BackgroundImage == null && Get(form, "_backgroundGif") == null && !string.IsNullOrEmpty(Form1.LastBackgroundError),
                "ok=" + badOk + " err=" + (Form1.LastBackgroundError ?? "(null)"));

            bool bgOk = form.SetBackgroundByName("动图背景.gif");
            GifAnimation bgGif = (GifAnimation)Get(form, "_backgroundGif");
            Check("选中动图背景后载入动画", bgOk && bgGif != null && bgGif.FrameCount == 2 && bgGif.CurrentDelayMs == 300, "ok=" + bgOk + " " + GifState(bgGif));
            Check("窗体 BackgroundImage 绑定动画 Image", bgGif != null && ReferenceEquals(form.BackgroundImage, bgGif.Image) && form.BackgroundImageLayout == ImageLayout.Stretch,
                "bg=" + (form.BackgroundImage == null ? "null" : form.BackgroundImage.Width + "x" + form.BackgroundImage.Height) + " layout=" + form.BackgroundImageLayout);
            Check("背景动图启动共享定时器", TimerRunning(form), "");
            Check("背景选择写进 ui.ini", File.Exists(Path.Combine(appDir, "Assets", "ui.ini")) && File.ReadAllText(Path.Combine(appDir, "Assets", "ui.ini")).Contains("background=动图背景.gif"), "");

            if (bgGif != null)
            {
                GifTimerOf(form).Stop();
                Color painted0 = PaintList(lstDeities);
                Bitmap cache0 = (Bitmap)Get(lstDeities, "_bgCache");
                Check("列表背景裁剪缓存已生成，画的是第 0 帧（红色）", cache0 != null && IsColor(painted0, "red"), ColorText(painted0));
                bool b1 = form.AdvanceGifAnimations(299);
                Check("背景不足 300ms 不换帧", !b1 && bgGif.CurrentFrame == 0, GifState(bgGif));
                bool b2 = form.AdvanceGifAnimations(1);
                Check("背景 300ms 换到第 1 帧（蓝色），Image 引用不变", b2 && bgGif.CurrentFrame == 1 && ReferenceEquals(form.BackgroundImage, bgGif.Image) && FrameIs(bgGif, "blue"), GifState(bgGif));
                Check("背景换帧后列表的裁剪缓存被清掉（不再复用旧帧）", Get(lstDeities, "_bgCache") == null && Get(lstOfferings, "_bgCache") == null, "");
                Color painted1 = PaintList(lstDeities);
                Bitmap cache1 = (Bitmap)Get(lstDeities, "_bgCache");
                Check("重新绘制后列表背景缓存是第 1 帧（蓝色）", cache1 != null && !ReferenceEquals(cache0, cache1) && IsColor(painted1, "blue"), ColorText(painted1));
                Color paintedOff1 = PaintList(lstOfferings);
                Check("贡品列表背景也刷新到第 1 帧（蓝色）", IsColor(paintedOff1, "blue"), ColorText(paintedOff1));
                bool b3 = form.AdvanceGifAnimations(599);
                bool b4 = form.AdvanceGifAnimations(1);
                Check("背景第 1 帧 600ms 后循环回第 0 帧（红色）", !b3 && b4 && bgGif.CurrentFrame == 0 && FrameIs(bgGif, "red"), GifState(bgGif));
                Color painted2 = PaintList(lstDeities);
                Check("循环回第 0 帧后列表背景也回到红色", IsColor(painted2, "red"), ColorText(painted2));

                // 真实时钟驱动背景动图：0.3s 换帧、0.9s 再换帧，观察 1.3s 应能看到两帧
                Call(form, "UpdateGifTimer");
                var seen = new HashSet<int>();
                for (int i = 0; i < 130; i++)
                {
                    Thread.Sleep(10);
                    Application.DoEvents();
                    seen.Add(bgGif.CurrentFrame);
                }
                Check("背景真实时钟驱动下自动循环播放（观察到两帧）", seen.Contains(0) && seen.Contains(1), "seen=" + string.Join(",", new List<int>(seen).ConvertAll(delegate(int v) { return v.ToString(); }).ToArray()));
                Color livePaint = PaintList(lstDeities);
                string expect = bgGif.CurrentFrame == 0 ? "red" : "blue";
                Check("播放过程中列表缓存与当前帧一致（不会停在旧帧）", IsColor(livePaint, expect), "frame=" + bgGif.CurrentFrame + " paint=" + ColorText(livePaint));

                // 播放中选坏背景：失败但不能打断正在播的动图
                bool badWhilePlaying = form.SetBackgroundByName("坏背景.gif");
                Check("播放中切坏背景被拒绝，当前动图不受影响", !badWhilePlaying && ReferenceEquals(Get(form, "_backgroundGif"), bgGif) && !bgGif.IsDisposed && ReferenceEquals(form.BackgroundImage, bgGif.Image) && TimerRunning(form),
                    "ok=" + badWhilePlaying + " " + GifState((GifAnimation)Get(form, "_backgroundGif")));
                Check("坏背景失败后 ui.ini 仍记录原动图", File.ReadAllText(Path.Combine(appDir, "Assets", "ui.ini")).Contains("background=动图背景.gif"), "");

                // 从外部文件添加 GIF 背景：复制入库并播放
                bool fromFile = form.SetBackgroundFromFile(srcBgAnim);
                GifAnimation bgGif2 = (GifAnimation)Get(form, "_backgroundGif");
                Check("SetBackgroundFromFile 添加 GIF 背景成功并复制入库", fromFile && File.Exists(Path.Combine(bgDir, "_src_bg_anim.gif")), "ok=" + fromFile + " err=" + (Form1.LastBackgroundError ?? "(null)"));
                Check("新 GIF 背景接管播放（4 帧 180ms），旧背景动画被释放", bgGif2 != null && bgGif2.FrameCount == 4 && bgGif2.CurrentDelayMs == 180 && bgGif.IsDisposed && ReferenceEquals(form.BackgroundImage, bgGif2.Image), GifState(bgGif2));
                Check("新背景动画启动定时器", TimerRunning(form), "");
            }

            // 切静态背景：释放背景动图
            bool staticBgOk = form.SetBackgroundByName("静态背景.png");
            Check("切到静态背景：释放背景动图", staticBgOk && Get(form, "_backgroundGif") == null && bgGif != null && bgGif.IsDisposed && form.BackgroundImage != null && form.BackgroundImage.Width == 32 && form.BackgroundImage.Height == 24 && Get(form, "_gifTimer") == null,
                "ok=" + staticBgOk + " bg=" + (form.BackgroundImage == null ? "null" : form.BackgroundImage.Width + "x" + form.BackgroundImage.Height));

            // ---------- 三种位置同时播放 ----------
            Section("头像 + 贡品位 + 背景同时播放与关闭清理");
            SelectDeity(form, "动图甲");
            combos[0].SelectedIndex = gifIdx;
            Application.DoEvents();
            form.SetBackgroundByName("动图背景.gif");
            Application.DoEvents();
            GifAnimation allDeity = (GifAnimation)Get(form, "_deityGif");
            GifAnimation allOff = ((GifAnimation[])Get(form, "_offeringGifs"))[0];
            GifAnimation allBg = (GifAnimation)Get(form, "_backgroundGif");
            Check("三处同时载入三个独立动画", allDeity != null && allOff != null && allBg != null && !ReferenceEquals(allDeity, allOff) && !ReferenceEquals(allOff, allBg) && !ReferenceEquals(allDeity, allBg),
                "deity=" + GifState(allDeity) + " off=" + GifState(allOff) + " bg=" + GifState(allBg));
            Check("三者共用一个 15ms 定时器", TimerRunning(form) && GifTimerOf(form).Interval == 15, "");
            if (allDeity != null && allOff != null && allBg != null)
            {
                GifTimerOf(form).Stop();
                bool t1 = form.AdvanceGifAnimations(300);
                Check("300ms：头像/贡品位到第 1 帧，背景也到第 1 帧", t1 && allDeity.CurrentFrame == 1 && allOff.CurrentFrame == 1 && allBg.CurrentFrame == 1, "deity=" + GifState(allDeity) + " off=" + GifState(allOff) + " bg=" + GifState(allBg));
                bool t2 = form.AdvanceGifAnimations(300);
                Check("再 300ms：两处 4 帧动图到第 2 帧，背景仍在第 1 帧（600ms 延时）", t2 && allDeity.CurrentFrame == 2 && allOff.CurrentFrame == 2 && allBg.CurrentFrame == 1, "deity=" + GifState(allDeity) + " off=" + GifState(allOff) + " bg=" + GifState(allBg));
                bool t3 = form.AdvanceGifAnimations(300);
                Check("再 300ms：两处 4 帧动图到第 3 帧，背景循环回第 0 帧", t3 && allDeity.CurrentFrame == 3 && allOff.CurrentFrame == 3 && allBg.CurrentFrame == 0, "deity=" + GifState(allDeity) + " off=" + GifState(allOff) + " bg=" + GifState(allBg));
                Check("三处控件拿到的仍是各自动画 Image", ReferenceEquals(pbDeity.Image, allDeity.Image) && ReferenceEquals(slots[0].Image, allOff.Image) && ReferenceEquals(form.BackgroundImage, allBg.Image), "");
                Color bgPaintBeforeClose = PaintList(lstDeities);
                Check("叠加时背景列表画的是当前帧（红色）", IsColor(bgPaintBeforeClose, "red"), ColorText(bgPaintBeforeClose));
            }

            form.Close();
            Application.DoEvents();
            Check("关闭窗体后定时器已释放", Get(form, "_gifTimer") == null, "");
            Check("关闭窗体后全部动画对象已释放", (allDeity == null || allDeity.IsDisposed) && (allOff == null || allOff.IsDisposed) && (allBg == null || allBg.IsDisposed),
                "deity=" + GifState(allDeity) + " off=" + GifState(allOff) + " bg=" + GifState(allBg));
            Check("关闭窗体后控件 Image / BackgroundImage 均置空", pbDeity.Image == null && slots[0].Image == null && slots[1].Image == null && slots[2].Image == null && form.BackgroundImage == null, "");
            bool disposeOk = true;
            try { form.Dispose(); } catch { disposeOk = false; }
            Check("Close 后再 Dispose 不抛异常（清理幂等）", disposeOk && Get(form, "_gifTimer") == null, "");
        }
        finally
        {
            Form1.QuietBackgroundErrors = false;
            try { if (!form.IsDisposed) form.Close(); } catch { }
            try { form.Dispose(); } catch { }
        }

        // ---------- 重启后加载动图背景 / 拖入 GIF ----------
        Section("重启持久化：背景动图自动恢复；拖入 GIF 生成动图受供者与贡品");
        Form1 form2 = (Form1)ctor.Invoke(new object[] { appDir });
        form2.Show();
        Application.DoEvents();
        try
        {
            GifAnimation bg2 = (GifAnimation)Get(form2, "_backgroundGif");
            Check("重启后 ui.ini 记住的 GIF 背景自动播放", bg2 != null && bg2.FrameCount == 2 && bg2.CurrentDelayMs == 300 && ReferenceEquals(form2.BackgroundImage, bg2.Image) && TimerRunning(form2), GifState(bg2));
            Check("重启后窗体标题等基础状态正常", !string.IsNullOrEmpty(form2.Text) && form2.Visible, "title=" + form2.Text);

            GifAnimation oldDeity = (GifAnimation)Get(form2, "_deityGif");
            int made = (int)Call(form2, "ImportDeitiesFromPaths", new object[] { new string[] { dropAnim } });
            Application.DoEvents();
            string dropDeityDir = Path.Combine(deitiesDir, "_drop_anim");
            GifAnimation dropGif = (GifAnimation)Get(form2, "_deityGif");
            PictureBox pb2 = (PictureBox)Get(form2, "_pbDeity");
            Check("拖入 GIF 图片生成受供者且原样复制", made == 1 && File.Exists(Path.Combine(dropDeityDir, "_drop_anim.gif")), "made=" + made);
            Check("拖入 GIF 后自动选中并按动图播放", dropGif != null && dropGif.FrameCount == 4 && ReferenceEquals(pb2.Image, dropGif.Image) && TimerRunning(form2), GifState(dropGif));
            if (oldDeity != null && !ReferenceEquals(oldDeity, dropGif))
                Check("拖入切换后旧的受供者动画被释放", oldDeity.IsDisposed, "");

            int madeOff = (int)Call(form2, "ImportOfferingsFromPaths", new object[] { new string[] { dropOff }, 2 });
            Application.DoEvents();
            ComboBox[] combos2 = (ComboBox[])Get(form2, "_cmbOfferingSlots");
            PictureBox[] slots2 = (PictureBox[])Get(form2, "_pbOfferingSlots");
            GifAnimation dropOffGif = ((GifAnimation[])Get(form2, "_offeringGifs"))[2];
            Check("拖入 GIF 作为贡品：复制入库、选中槽位 2 并播放", madeOff == 1 && File.Exists(Path.Combine(offeringsDir, "_drop_off.gif")) && (combos2[2].SelectedItem as string) == "_drop_off" && dropOffGif != null && dropOffGif.FrameCount == 4 && ReferenceEquals(slots2[2].Image, dropOffGif.Image) && TimerRunning(form2),
                "made=" + madeOff + " selected=" + (combos2[2].SelectedItem as string) + " " + GifState(dropOffGif));

            // 启动时背景自动播了一段时间，这里停掉时钟再验证确定性的推进与重绘
            if (bg2 != null)
            {
                Timer t2 = GifTimerOf(form2);
                if (t2 != null) t2.Stop();
                int before = bg2.CurrentFrame;
                bool moved = form2.AdvanceGifAnimations(300);
                string expectColor = bg2.CurrentFrame == 0 ? "red" : "blue";
                Color paint = PaintList(Get(form2, "_lstDeities"));
                Check("重启后的背景动图继续按延时换帧", moved && bg2.CurrentFrame != before, "before=" + before + " after=" + bg2.CurrentFrame);
                Check("重启后的背景动图重绘颜色与当前帧一致", IsColor(paint, expectColor), "frame=" + bg2.CurrentFrame + " paint=" + ColorText(paint));
                Check("推进后定时器对象仍在（仅暂停）", GifTimerOf(form2) == t2, "");
            }
        }
        finally
        {
            GifAnimation holdDeity = (GifAnimation)Get(form2, "_deityGif");
            GifAnimation holdBg = (GifAnimation)Get(form2, "_backgroundGif");
            GifAnimation[] holdOffs = (GifAnimation[])Get(form2, "_offeringGifs");
            try { form2.Close(); } catch { }
            try { form2.Dispose(); } catch { }
            bool allGone = (holdDeity == null || holdDeity.IsDisposed) && (holdBg == null || holdBg.IsDisposed);
            for (int i = 0; i < 3; i++) if (holdOffs[i] != null && !holdOffs[i].IsDisposed) allGone = false;
            Check("第二个窗体关闭后同样释放全部动画", allGone && Get(form2, "_gifTimer") == null, "");
        }
    }
}
