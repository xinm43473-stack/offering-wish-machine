using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using CyberWishMachine;

// 针对速度条、多飘字、自定义快捷键与设置持久化的专项验证。
// 用临时资源目录，避免污染仓库里的 Assets\logs。
static class FeatureTest
{
    static int _fail;

    static void Check(string name, bool ok, string detail)
    {
        if (!ok) _fail++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + "  " + detail);
    }

    static bool IsImageExt(string path)
    {
        string e = Path.GetExtension(path).ToLowerInvariant();
        return e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".bmp" || e == ".gif";
    }

    static string[] GetImageFiles(string dir)
    {
        if (!Directory.Exists(dir)) return new string[0];
        var list = new List<string>();
        foreach (string f in Directory.GetFiles(dir))
            if (IsImageExt(f)) list.Add(f);
        return list.ToArray();
    }

    static string FileNames(string[] files)
    {
        var parts = new List<string>();
        foreach (string f in files) parts.Add(Path.GetFileName(f));
        return string.Join(",", parts.ToArray());
    }

    static bool IsNear(System.Drawing.Color a, System.Drawing.Color b)
    {
        return Math.Abs(a.R - b.R) < 40 && Math.Abs(a.G - b.G) < 40 && Math.Abs(a.B - b.B) < 40;
    }

    static bool SetSlot(System.Windows.Forms.ComboBox[] combos, int slot, string name)
    {
        int idx = combos[slot].Items.IndexOf(name);
        if (idx < 0) return false;
        combos[slot].SelectedIndex = idx;
        return true;
    }

    static object Get(Form1 f, string field)
    {
        return typeof(Form1).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(f);
    }

    static void Set(Form1 f, string field, object v)
    {
        typeof(Form1).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(f, v);
    }

    static object Call(Form1 f, string method, params object[] args)
    {
        var m = typeof(Form1).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance);
        return m.Invoke(f, args);
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 临时资源目录放在程序目录下（用完即删）：有些受限环境里 %TEMP% 不可写。
        string appDir = Path.Combine(
            Path.GetDirectoryName(typeof(FeatureTest).Assembly.Location), "_feature_test");
        try
        {
            if (Directory.Exists(appDir)) Directory.Delete(appDir, true);
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL  临时目录不可用: " + ex.Message);
            return 1;
        }

        var ctor = typeof(Form1).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, null, new Type[] { typeof(string) }, null);
        var form = (Form1)ctor.Invoke(new object[] { appDir });
        form.Show();
        Application.DoEvents();

        var slider = (Control)Get(form, "_tbSpeed");
        var lbl = (Label)Get(form, "_lblSpeed");

        Console.WriteLine("--- 速度条 ---");
        Check("速度条存在且可见", slider != null && slider.Visible, "Visible=" + (slider != null && slider.Visible));
        Check("标签存在", lbl != null, lbl == null ? "null" : lbl.Text);

        // 通过控件的 Value 走真实的 ValueChanged 链路
        var valueProp = slider.GetType().GetProperty("Value");
        var minProp = slider.GetType().GetProperty("Minimum");
        var maxProp = slider.GetType().GetProperty("Maximum");

        Console.WriteLine("--- 速度条 ---  Minimum=" + minProp.GetValue(slider, null)
            + " Maximum=" + maxProp.GetValue(slider, null));

        // 边界：设为最小 / 最大
        valueProp.SetValue(slider, 1, null);
        Application.DoEvents();
        int s1 = (int)Get(form, "_autoIncenseSpeed");
        double iv1 = (double)typeof(Form1).GetProperty("IncenseIntervalMs",
            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form, null);
        Check("x1 生效", s1 == 1, "speed=" + s1 + " interval=" + iv1.ToString("0.0") + "ms（应为 250）");

        valueProp.SetValue(slider, 50, null);
        Application.DoEvents();
        int s50 = (int)Get(form, "_autoIncenseSpeed");
        double iv50 = (double)typeof(Form1).GetProperty("IncenseIntervalMs",
            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form, null);
        Check("x50 生效", s50 == 50, "speed=" + s50 + " interval=" + iv50.ToString("0.0") + "ms（应为 5）");
        Check("标签同步显示", lbl != null && lbl.Text.Contains("x50"), "label='" + (lbl == null ? "" : lbl.Text) + "'");

        // 越界保护
        valueProp.SetValue(slider, 999, null);
        Application.DoEvents();
        Check("超过上限被钳制", (int)Get(form, "_autoIncenseSpeed") <= 50,
            "speed=" + Get(form, "_autoIncenseSpeed"));

        Console.WriteLine();
        Console.WriteLine("--- 伪加速：每次上贡的飘字段数 ---");
        var copiesMethod = typeof(Form1).GetMethod("MeritCopiesForCurrentSpeed",
            BindingFlags.NonPublic | BindingFlags.Instance);

        valueProp.SetValue(slider, 1, null); Application.DoEvents();
        int maxAt1 = 1;
        long totalAt1 = 0;
        for (int i = 0; i < 2000; i++)
        {
            int c = (int)copiesMethod.Invoke(form, new object[] { "自动" });
            totalAt1 += c;
            if (c > maxAt1) maxAt1 = c;
        }
        Check("x1 时每次只飘 1 段", maxAt1 == 1, "最大段数=" + maxAt1 + " 平均=" + (totalAt1 / 2000.0).ToString("0.00"));

        valueProp.SetValue(slider, 5, null); Application.DoEvents();
        int maxAt5 = 1;
        for (int i = 0; i < 2000; i++)
        {
            int c = (int)copiesMethod.Invoke(form, new object[] { "自动" });
            if (c > maxAt5) maxAt5 = c;
        }
        Check("x5 时仍只飘 1 段（阈值为「超过 5 倍」）", maxAt5 == 1, "最大段数=" + maxAt5);

        valueProp.SetValue(slider, 50, null); Application.DoEvents();
        int maxAt50 = 1;
        long totalAt50 = 0;
        for (int i = 0; i < 4000; i++)
        {
            int c = (int)copiesMethod.Invoke(form, new object[] { "自动" });
            totalAt50 += c;
            if (c > maxAt50) maxAt50 = c;
        }
        double avg50 = totalAt50 / 4000.0;
        Check("x50 时明显多段", maxAt50 >= 3 && avg50 > 2.0,
            "最大段数=" + maxAt50 + " 平均=" + avg50.ToString("0.00") + " 段/次");

        // 手动上贡不受伪加速影响
        int manualMax = 1;
        for (int i = 0; i < 500; i++)
        {
            int c = (int)copiesMethod.Invoke(form, new object[] { "手动" });
            if (c > manualMax) manualMax = c;
        }
        Check("手动上贡始终只飘 1 段", manualMax == 1, "最大段数=" + manualMax);

        Console.WriteLine();
        Console.WriteLine("--- 速率累计（直接驱动 tick，不等待真实时间） ---");
        var intervalProp = typeof(Form1).GetProperty("IncenseIntervalMs",
            BindingFlags.NonPublic | BindingFlags.Instance);
        var tickMethod = typeof(Form1).GetMethod("AutoIncenseTick",
            BindingFlags.NonPublic | BindingFlags.Instance);

        valueProp.SetValue(slider, 25, null); Application.DoEvents();
        double iv25 = (double)intervalProp.GetValue(form, null);
        int before;

        Set(form, "_autoIncenseActive", true);
        // 必须同时把 lastTicks 对齐到现在，否则 tick 会把「距上次切换的真实耗时」也算进去，
        // 测的就不是预置的积压量了。
        Set(form, "_autoIncenseLastTicks", Stopwatch.GetTimestamp());
        Set(form, "_autoIncenseAccumMs", iv25 * 10);
        before = (int)Get(form, "_incenseCount");
        tickMethod.Invoke(form, new object[] { null, EventArgs.Empty });
        int delta = (int)Get(form, "_incenseCount") - before;
        Check("x25 一次 tick 补做 10 次上贡", delta == 10, "实际=" + delta + " 次");

        // 上限保护：塞入远超允许的积压
        Set(form, "_autoIncenseActive", true);
        Set(form, "_autoIncenseLastTicks", Stopwatch.GetTimestamp());
        Set(form, "_autoIncenseAccumMs", iv25 * 10000);
        before = (int)Get(form, "_incenseCount");
        tickMethod.Invoke(form, new object[] { null, EventArgs.Empty });
        delta = (int)Get(form, "_incenseCount") - before;
        Check("卡顿后不会雪崩补做", delta <= 24, "实际=" + delta + " 次（上限 24）");

        Console.WriteLine();
        Console.WriteLine("--- 同屏飘字条数上限 ---");
        var overlaysField = typeof(Form1).GetField("_activeOverlays", BindingFlags.NonPublic | BindingFlags.Instance);
        valueProp.SetValue(slider, 50, null); Application.DoEvents();
        Set(form, "_autoIncenseActive", true);
        var incenseMethod = typeof(Form1).GetMethod("Incense", BindingFlags.NonPublic | BindingFlags.Instance);
        for (int i = 0; i < 300; i++) incenseMethod.Invoke(form, new object[] { "自动" });
        Application.DoEvents();

        var overlays = overlaysField.GetValue(form) as IList;
        int itemCount = -1;
        if (overlays != null && overlays.Count > 0)
        {
            var ov = overlays[0];
            var items = ov.GetType().GetField("Items", BindingFlags.Public | BindingFlags.Instance).GetValue(ov) as IList;
            itemCount = items == null ? -1 : items.Count;
        }
        Check("飘字条数被限制在 160 以内", itemCount >= 0 && itemCount <= 160, "当前条数=" + itemCount);
        Check("300 次上贡后仍有飘字层", overlays != null && overlays.Count > 0,
            "层数=" + (overlays == null ? -1 : overlays.Count));

        Console.WriteLine();
        Console.WriteLine("--- 快捷键 ---");
        var processCmdKey = typeof(Form1).GetMethod("ProcessCmdKey",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Keys hotkey = (Keys)Get(form, "_autoIncenseHotkey");
        Check("默认快捷键是 F10", hotkey == Keys.F10, "当前=" + hotkey);

        // 先确保处于停止状态
        Call(form, "StopAutoIncense");
        Application.DoEvents();
        bool activeBefore = (bool)Get(form, "_autoIncenseActive");

        var msg = new Message();
        var args = new object[] { msg, Keys.F10 };
        processCmdKey.Invoke(form, args);
        Application.DoEvents();
        bool activeAfter = (bool)Get(form, "_autoIncenseActive");
        string btnText = ((Button)Get(form, "_btnAutoIncense")).Text;
        Check("按 F10 开启自动上贡", !activeBefore && activeAfter, "前=" + activeBefore + " 后=" + activeAfter + " 按钮='" + btnText + "'");

        args = new object[] { new Message(), Keys.F10 };
        processCmdKey.Invoke(form, args);
        Application.DoEvents();
        bool activeAfter2 = (bool)Get(form, "_autoIncenseActive");
        string btnText2 = ((Button)Get(form, "_btnAutoIncense")).Text;
        Check("再按 F10 停止自动上贡", activeAfter && !activeAfter2, "后=" + activeAfter2 + " 按钮='" + btnText2 + "'");

        // 其它键不应触发
        args = new object[] { new Message(), Keys.F9 };
        processCmdKey.Invoke(form, args);
        Application.DoEvents();
        Check("无关按键不触发", !(bool)Get(form, "_autoIncenseActive"), "激活=" + Get(form, "_autoIncenseActive"));

        // 自定义快捷键后 F10 失效、新键生效
        Set(form, "_autoIncenseHotkey", Keys.F8);
        args = new object[] { new Message(), Keys.F10 };
        processCmdKey.Invoke(form, args);
        Application.DoEvents();
        bool afterOld = (bool)Get(form, "_autoIncenseActive");
        args = new object[] { new Message(), Keys.F8 };
        processCmdKey.Invoke(form, args);
        Application.DoEvents();
        bool afterNew = (bool)Get(form, "_autoIncenseActive");
        Check("改成 F8 后 F10 失效、F8 生效", !afterOld && afterNew,
            "F10后=" + afterOld + "  F8后=" + afterNew);

        // 菜单文字跟随
        Call(form, "StopAutoIncense");
        var menu = (ContextMenuStrip)typeof(Form1).GetMethod("BuildSettingsMenu",
            BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form, null);
        string found = "(未找到)";
        foreach (ToolStripItem it in menu.Items)
        {
            if (it.Text != null && (it.Text.Contains("快捷键") || it.Text.Contains("Hotkey"))) found = it.Text;
        }
        Check("菜单显示当前快捷键", found.Contains("F8"), "菜单项='" + found + "'");

        Console.WriteLine();
        Console.WriteLine("--- 设置持久化 ---");
        string ini = Path.Combine(appDir, "Assets", "ui.ini");
        valueProp.SetValue(slider, 33, null);
        Application.DoEvents();
        Check("设置文件已写出", File.Exists(ini), ini);
        if (File.Exists(ini))
        {
            string content = File.ReadAllText(ini);
            Check("文件含 speed=33", content.Contains("speed=33"), content.Replace("\r\n", " | "));
            Check("文件含 hotkey=119（F8）", content.Contains("hotkey=119"), "");
        }

        // 重新开一个窗体，验证读回
        var form2 = (Form1)ctor.Invoke(new object[] { appDir });
        Check("重启后速度恢复", (int)Get(form2, "_autoIncenseSpeed") == 33,
            "speed=" + Get(form2, "_autoIncenseSpeed"));
        Check("重启后快捷键恢复", (Keys)Get(form2, "_autoIncenseHotkey") == Keys.F8,
            "hotkey=" + Get(form2, "_autoIncenseHotkey"));
        var slider2 = (Control)Get(form2, "_tbSpeed");
        Check("重启后滑块位置恢复", (int)valueProp.GetValue(slider2, null) == 33,
            "滑块=" + valueProp.GetValue(slider2, null));
        Check("重启后标签恢复", ((Label)Get(form2, "_lblSpeed")).Text.Contains("x33"),
            "'" + ((Label)Get(form2, "_lblSpeed")).Text + "'");
        form2.Dispose();

        // 坏的设置文件不应崩溃
        File.WriteAllText(ini, "speed=abc\nhotkey=xyz\n乱码行\n");
        var form3 = (Form1)ctor.Invoke(new object[] { appDir });
        Check("设置文件损坏时回退默认值",
            (int)Get(form3, "_autoIncenseSpeed") == 1 && (Keys)Get(form3, "_autoIncenseHotkey") == Keys.F10,
            "speed=" + Get(form3, "_autoIncenseSpeed") + " hotkey=" + Get(form3, "_autoIncenseHotkey"));
        form3.Dispose();

        Console.WriteLine();
        Console.WriteLine("--- 头衔与心愿按受供者保存 ---");
        {
            var lstDeities = Get(form, "_lstDeities");
            var titleBox = Get(form, "_txtDeityTitle");
            var wishBox = Get(form, "_txtWish");
            var titleTextProp = titleBox.GetType().GetProperty("InputText");
            var wishTextProp = wishBox.GetType().GetProperty("InputText");
            var selIndexProp = lstDeities.GetType().GetProperty("SelectedIndex");
            var indexOfM = lstDeities.GetType().GetMethod("IndexOf");

            // 造第二个受供者，用来验证「切换时各load各的」
            string deitiesDir = Path.Combine(appDir, "Assets", "Deities");
            string second = "测试乙";
            string secondDir = Path.Combine(deitiesDir, second);
            Directory.CreateDirectory(secondDir);
            File.Copy(Path.Combine(deitiesDir, "自己", "自己.png"),
                Path.Combine(secondDir, second + ".png"), true);
            Call(form, "LoadDeities");
            Application.DoEvents();

            int iSelf = (int)indexOfM.Invoke(lstDeities, new object[] { "自己" });
            int iSecond = (int)indexOfM.Invoke(lstDeities, new object[] { second });
            Check("两个受供者都在列表里", iSelf >= 0 && iSecond >= 0, "自己=" + iSelf + " " + second + "=" + iSecond);

            selIndexProp.SetValue(lstDeities, iSelf, null);
            Application.DoEvents();
            wishTextProp.SetValue(wishBox, "我要中彩票", null);
            titleTextProp.SetValue(titleBox, "财神爷", null);
            Application.DoEvents();

            string selfWishFile = Path.Combine(deitiesDir, "自己", "自己.wish");
            string selfMetaFile = Path.Combine(deitiesDir, "自己", "自己.meta");
            Check("心愿写进磁盘", File.Exists(selfWishFile) && File.ReadAllText(selfWishFile) == "我要中彩票",
                File.Exists(selfWishFile) ? "'" + File.ReadAllText(selfWishFile) + "'" : "(文件不存在)");
            Check("头衔写进磁盘", File.Exists(selfMetaFile) && File.ReadAllText(selfMetaFile) == "财神爷",
                File.Exists(selfMetaFile) ? "'" + File.ReadAllText(selfMetaFile) + "'" : "(文件不存在)");

            // 切到另一个受供者：右侧应换成它自己的（都为空）
            selIndexProp.SetValue(lstDeities, iSecond, null);
            Application.DoEvents();
            string wishAfterSwitch = (string)wishTextProp.GetValue(wishBox, null);
            string titleAfterSwitch = (string)titleTextProp.GetValue(titleBox, null);
            Check("切换后心愿为空", wishAfterSwitch == "", "'" + wishAfterSwitch + "'");
            Check("切换后头衔为空", titleAfterSwitch == "", "'" + titleAfterSwitch + "'");

            wishTextProp.SetValue(wishBox, "乙的心愿", null);
            titleTextProp.SetValue(titleBox, "乙的头衔", null);
            Application.DoEvents();

            // 再切回来：应恢复自己的那一份
            selIndexProp.SetValue(lstDeities, iSelf, null);
            Application.DoEvents();
            string wishBack = (string)wishTextProp.GetValue(wishBox, null);
            string titleBack = (string)titleTextProp.GetValue(titleBox, null);
            Check("切回后心愿恢复", wishBack == "我要中彩票", "'" + wishBack + "'");
            Check("切回后头衔恢复", titleBack == "财神爷", "'" + titleBack + "'");

            // 重新开一个窗体：内容必须从磁盘读回，而不是只存在内存里
            var formW = (Form1)ctor.Invoke(new object[] { appDir });
            var lstW = Get(formW, "_lstDeities");
            var wishW = Get(formW, "_txtWish");
            var titleW = Get(formW, "_txtDeityTitle");
            var indexOfW = lstW.GetType().GetMethod("IndexOf");
            ((System.Windows.Forms.Control)formW).CreateControl();
            lstW.GetType().GetProperty("SelectedIndex")
                .SetValue(lstW, (int)indexOfW.Invoke(lstW, new object[] { "自己" }), null);
            Application.DoEvents();
            string wishReload = (string)wishW.GetType().GetProperty("InputText").GetValue(wishW, null);
            string titleReload = (string)titleW.GetType().GetProperty("InputText").GetValue(titleW, null);
            Check("重启后心愿还在", wishReload == "我要中彩票", "'" + wishReload + "'");
            Check("重启后头衔还在", titleReload == "财神爷", "'" + titleReload + "'");
            formW.Dispose();
        }

        Console.WriteLine();
        Console.WriteLine("--- 背景图库：多张共存与选择切换 ---");
        {
            string bgDir = Path.Combine(appDir, "Assets", "background");
            string src1 = Path.Combine(appDir, "_bg_src1.png");
            string src2 = Path.Combine(appDir, "_bg_src2.png");
            Form1.QuietBackgroundErrors = true;

            using (var bmp = new System.Drawing.Bitmap(80, 50))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.DarkRed);
                bmp.Save(src1, System.Drawing.Imaging.ImageFormat.Png);
            }
            using (var bmp = new System.Drawing.Bitmap(120, 70))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.DarkBlue);
                bmp.Save(src2, System.Drawing.Imaging.ImageFormat.Png);
            }

            int beforeCount = GetImageFiles(bgDir).Length;

            bool ok1 = form.SetBackgroundFromFile(src1);
            Application.DoEvents();
            string[] files1 = GetImageFiles(bgDir);
            Check("加入新背景成功", ok1, "err=" + (Form1.LastBackgroundError ?? "(无)"));
            Check("图库只增不减", files1.Length == beforeCount + 1, "之前 " + beforeCount + " 现在 " + files1.Length + ": " + FileNames(files1));
            Check("新图按原名入库", Array.Exists(files1, f => string.Equals(Path.GetFileName(f), "_bg_src1.png", StringComparison.OrdinalIgnoreCase)), FileNames(files1));
            Check("背景立即换成新图", form.BackgroundImage != null && form.BackgroundImage.Width == 80 && form.BackgroundImage.Height == 50,
                form.BackgroundImage == null ? "(null)" : form.BackgroundImage.Width + "x" + form.BackgroundImage.Height);

            bool ok2 = form.SetBackgroundFromFile(src2);
            Application.DoEvents();
            string[] files2 = GetImageFiles(bgDir);
            Check("再加一张仍然保留旧图", ok2 && files2.Length == beforeCount + 2, "共 " + files2.Length + " 个: " + FileNames(files2));

            bool okPick = form.SetBackgroundByName("_bg_src1.png");
            Application.DoEvents();
            Check("从图库切回第一张", okPick && form.BackgroundImage != null && form.BackgroundImage.Width == 80,
                form.BackgroundImage == null ? "(null)" : form.BackgroundImage.Width + "x" + form.BackgroundImage.Height);
            Check("图库切换不删图", GetImageFiles(bgDir).Length == beforeCount + 2, "共 " + GetImageFiles(bgDir).Length + " 个");

            string settingsFile = Path.Combine(appDir, "Assets", "ui.ini");
            Check("背景选择写进 ui.ini",
                File.Exists(settingsFile) && File.ReadAllText(settingsFile).Contains("background=_bg_src1.png"),
                File.Exists(settingsFile) ? File.ReadAllText(settingsFile).Replace("\r", "").Replace("\n", " | ") : "(文件不存在)");

            bool okBad = form.SetBackgroundFromFile(Path.Combine(appDir, "_not_exists.png"));
            Check("无效路径被拒绝", !okBad, "ok=" + okBad);

            form.SetBackgroundFromFile(src1);
            Application.DoEvents();
            string[] files3 = GetImageFiles(bgDir);
            Check("重名自动加序号不覆盖", Array.Exists(files3, f => string.Equals(Path.GetFileName(f), "_bg_src1 (2).png", StringComparison.OrdinalIgnoreCase)), FileNames(files3));

            // 删掉背景图后重载：回白底
            foreach (string f in Directory.GetFiles(bgDir)) File.Delete(f);
            Call(form, "LoadBackground");
            Application.DoEvents();
            Check("没有背景图时回白底", form.BackgroundImage == null && form.BackColor == System.Drawing.Color.White,
                "bg=" + (form.BackgroundImage == null ? "null" : "有") + " color=" + form.BackColor);

            File.Delete(src1);
            File.Delete(src2);
            Form1.QuietBackgroundErrors = false;
        }

        Console.WriteLine();
        Console.WriteLine("--- 速度条文字随背景明暗自适应 ---");
        {
            var resize = typeof(Form1).GetMethod("Form1_Resize",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var sliderOf = (Control)Get(form, "_tbSpeed");
            var lblOf = (Label)Get(form, "_lblSpeed");
            var trackProp = sliderOf.GetType().GetProperty("TrackColor");

            // 纯白壁纸 → 文字应为深色（否则白字白底看不见）
            var whiteBg = new System.Drawing.Bitmap(700, 480);
            using (var g = System.Drawing.Graphics.FromImage(whiteBg))
                g.Clear(System.Drawing.Color.White);
            form.BackgroundImage = whiteBg;
            resize.Invoke(form, new object[] { form, EventArgs.Empty });
            Application.DoEvents();
            var fgLight = lblOf.ForeColor;
            var tcLight = (System.Drawing.Color)trackProp.GetValue(sliderOf, null);
            Check("白底用深色文字", fgLight.R < 128,
                "R=" + fgLight.R + " G=" + fgLight.G + " B=" + fgLight.B);
            Check("白底用深色轨道", tcLight.R < 200, "R=" + tcLight.R + " A=" + tcLight.A);

            // 纯黑壁纸 → 文字应为浅色
            var blackBg = new System.Drawing.Bitmap(700, 480);
            using (var g = System.Drawing.Graphics.FromImage(blackBg))
                g.Clear(System.Drawing.Color.Black);
            form.BackgroundImage = blackBg;
            resize.Invoke(form, new object[] { form, EventArgs.Empty });
            Application.DoEvents();
            var fgDark = lblOf.ForeColor;
            var tcDark = (System.Drawing.Color)trackProp.GetValue(sliderOf, null);
            Check("黑底用浅色文字", fgDark.R > 128,
                "R=" + fgDark.R + " G=" + fgDark.G + " B=" + fgDark.B);
            Check("黑底用浅色轨道", tcDark.R > 200, "R=" + tcDark.R + " A=" + tcDark.A);

            whiteBg.Dispose();
            blackBg.Dispose();
        }

        Console.WriteLine();
        Console.WriteLine("--- 窄窗口布局不重叠 ---");
        {
            // 背景图已释放，先摘掉再重新布局，避免采样到已 Dispose 的位图
            form.BackgroundImage = null;
            var resize2 = typeof(Form1).GetMethod("Form1_Resize",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var layoutSlots = (System.Windows.Forms.PictureBox[])Get(form, "_pbOfferingSlots");
            var layoutSlider = (Control)Get(form, "_tbSpeed");
            var layoutGear = (Control)Get(form, "_btnSettings");
            var layoutOffNew = (Control)Get(form, "_btnOfferingNew");

            int[,] sizes = new int[,] { { 560, 400 }, { 600, 370 }, { 620, 380 }, { 700, 480 } };
            for (int si = 0; si < sizes.GetLength(0); si++)
            {
                int pw = sizes[si, 0], ph = sizes[si, 1];
                form.ClientSize = new System.Drawing.Size(pw, ph);
                resize2.Invoke(form, new object[] { form, EventArgs.Empty });
                Application.DoEvents();
                string tag = pw + "x" + ph;

                // 中间区（三列贡品）不能越过右栏左边界
                var last = layoutSlots[layoutSlots.Length - 1];
                int slotRight = last.Left + last.Width;
                Check("布局 " + tag + " 贡品不越右栏", slotRight <= layoutOffNew.Left,
                    "槽位右=" + slotRight + " 右栏左=" + layoutOffNew.Left);

                // 速度条不能压住贡品图，也不能被右下角的齿轮压住
                bool hitSlot = false;
                foreach (var slot in layoutSlots)
                {
                    var r = System.Drawing.Rectangle.Intersect(layoutSlider.Bounds, slot.Bounds);
                    if (r.Width > 0 && r.Height > 0) hitSlot = true;
                }
                var rg = System.Drawing.Rectangle.Intersect(layoutSlider.Bounds, layoutGear.Bounds);
                bool hitGear = rg.Width > 0 && rg.Height > 0;
                Check("布局 " + tag + " 速度条不压贡品", !hitSlot,
                    "滑块=" + layoutSlider.Bounds + " 槽位0=" + layoutSlots[0].Bounds);
                Check("布局 " + tag + " 速度条不被齿轮压住", !hitGear,
                    "滑块=" + layoutSlider.Bounds + " 齿轮=" + layoutGear.Bounds);
            }

            form.ClientSize = new System.Drawing.Size(700, 480);
            resize2.Invoke(form, new object[] { form, EventArgs.Empty });
        }

        Console.WriteLine();
        Console.WriteLine("--- 拖入生成受供者 / 右键飘字文件夹 ---");
        {
            var avatar = (System.Windows.Forms.PictureBox)Get(form, "_pbDeity");
            Check("头像区接受拖放", avatar != null && avatar.AllowDrop,
                "AllowDrop=" + (avatar != null && avatar.AllowDrop));

            string deitiesDir = Path.Combine(appDir, "Assets", "Deities");

            // 一张 64x48 的临时图片：拖入后应原样复制，不走图标提取
            string srcImg = Path.Combine(appDir, "_drop_source.png");
            using (var bmp = new System.Drawing.Bitmap(64, 48))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.CornflowerBlue);
                bmp.Save(srcImg, System.Drawing.Imaging.ImageFormat.Png);
            }

            int created = (int)Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { srcImg } });
            string imgDir = Path.Combine(deitiesDir, "_drop_source");
            Check("拖入图片生成一个受供者", created == 1 && Directory.Exists(imgDir),
                "created=" + created + " dir=" + imgDir);
            Check("受供者名取文件名去扩展名", Path.GetFileName(imgDir) == "_drop_source",
                Path.GetFileName(imgDir));
            Check("图片原样复制为形象", File.Exists(Path.Combine(imgDir, "_drop_source.png")), "");
            Check("默认飘字是「这次一定过」",
                File.Exists(Path.Combine(imgDir, "1.txt"))
                && File.ReadAllText(Path.Combine(imgDir, "1.txt")) == "这次一定过", "");

            // 文件夹：没有原图可复制，必须取 shell 图标
            string folder = Path.Combine(appDir, "_drop_folder");
            Directory.CreateDirectory(folder);
            int createdDir = (int)Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { folder } });
            string folderDir = Path.Combine(deitiesDir, "_drop_folder");
            Check("拖入文件夹生成一个受供者", createdDir == 1 && Directory.Exists(folderDir),
                "created=" + createdDir);
            Check("文件夹受供者有图标形象", File.Exists(Path.Combine(folderDir, "_drop_folder.png")), "");

            // 拖入后自动选中该受供者
            var list = Get(form, "_lstDeities");
            object selected = list.GetType()
                .GetProperty("SelectedItem", BindingFlags.Public | BindingFlags.Instance)
                .GetValue(list, null);
            Check("拖入后选中该受供者", selected != null && selected.ToString() == "_drop_folder",
                selected == null ? "null" : selected.ToString());

            // exe：取真实程序图标，而不是按扩展名给的通用图标
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (File.Exists(exe))
            {
                int createdExe = (int)Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { exe } });
                string exeDir = Path.Combine(deitiesDir, "explorer");
                string exePng = Path.Combine(exeDir, "explorer.png");
                Check("拖入 exe 生成一个受供者", createdExe == 1 && Directory.Exists(exeDir),
                    "created=" + createdExe);
                bool iconOk = false;
                if (File.Exists(exePng))
                {
                    using (var im = System.Drawing.Image.FromFile(exePng))
                        iconOk = im.Width >= 32 && im.Height >= 32;
                }
                Check("exe 形象是真实图标（≥32px）", iconOk, exePng);
            }

            // 同名再拖一次：不覆盖、不重复、不生成 (2)
            int again = (int)Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { srcImg } });
            bool hasDup = false;
            foreach (string d in Directory.GetDirectories(deitiesDir))
                if (Path.GetFileName(d) == "_drop_source (2)") hasDup = true;
            Check("同名受供者不重复创建", again == 0 && !hasDup, "created=" + again + " dup=" + hasDup);
            Check("同名时保留原默认飘字",
                File.ReadAllText(Path.Combine(imgDir, "1.txt")) == "这次一定过", "");

            // 右键头像的菜单：编辑飘字 + 打开文件夹 + 自动抠图，且当前有选中受供者时可用
            var deityMenu = (System.Windows.Forms.ContextMenuStrip)Call(form, "BuildDeityMenu");
            Check("右键头像有三项菜单", deityMenu.Items.Count == 3, "count=" + deityMenu.Items.Count);
            bool textOk = deityMenu.Items.Count == 3
                && deityMenu.Items[0].Text.IndexOf("飘字", StringComparison.Ordinal) >= 0;
            Check("第一项是编辑飘字", textOk, deityMenu.Items.Count == 3 ? deityMenu.Items[0].Text : "");
            bool folderOk = deityMenu.Items.Count == 3
                && deityMenu.Items[1].Text.IndexOf("文件夹", StringComparison.Ordinal) >= 0;
            Check("第二项是打开文件夹", folderOk, deityMenu.Items.Count == 3 ? deityMenu.Items[1].Text : "");
            bool cutoutOk = deityMenu.Items.Count == 3
                && deityMenu.Items[2].Text.IndexOf("抠图", StringComparison.Ordinal) >= 0;
            Check("第三项是自动抠图", cutoutOk, deityMenu.Items.Count == 3 ? deityMenu.Items[2].Text : "");
            Check("有选中受供者时菜单可用",
                deityMenu.Items.Count == 3 && deityMenu.Items[0].Enabled && deityMenu.Items[1].Enabled && deityMenu.Items[2].Enabled, "");

            // 空白名快捷方式：名字整串是不可见字符（UWP/封装工具生成的 .lnk 很常见），
            // Trim 后为空，WScript 的 TargetPath 也是空，要靠 shell 的
            // System.Link.TargetParsingPath 解出目标，用目标文件名兜底命名
            string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
            string blankLnk = Path.Combine(appDir, "\u00A0\u00A0\u00A0.lnk");
            string srcLnk = Path.Combine(appDir, "_blank_src.lnk");
            bool madeLnk = false;
            if (File.Exists(notepad))
            {
                try
                {
                    Type wshType = Type.GetTypeFromProgID("WScript.Shell");
                    if (wshType != null)
                    {
                        object wsh = Activator.CreateInstance(wshType);
                        // WScript 直接保存成整串 U+00A0 的文件名会失败，先存正常名再改名
                        object sc = wshType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, wsh, new object[] { srcLnk });
                        sc.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { notepad });
                        sc.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                        if (File.Exists(srcLnk))
                        {
                            File.Move(srcLnk, blankLnk);
                            madeLnk = File.Exists(blankLnk);
                        }
                    }
                }
                catch { madeLnk = false; }
            }

            if (madeLnk)
            {
                int createdBlank = (int)Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { blankLnk } });
                string blankDir = Path.Combine(deitiesDir, "notepad");
                Check("空白名快捷方式也能生成受供者", createdBlank == 1 && Directory.Exists(blankDir),
                    "created=" + createdBlank + " 期望目录=notepad");
                Check("空白名快捷方式用目标文件名兜底命名",
                    File.Exists(Path.Combine(blankDir, "notepad.png")), blankDir);
                int againBlank = (int)Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { blankLnk } });
                bool dupBlank = false;
                foreach (string d in Directory.GetDirectories(deitiesDir))
                    if (Path.GetFileName(d) == "notepad (2)") dupBlank = true;
                Check("空白名快捷方式同名时不重复创建", againBlank == 0 && !dupBlank, "created=" + againBlank);
            }
            else
            {
                Check("空白名快捷方式测试环境可用", false, "无法创建测试用 .lnk");
            }

            // 文件夹缩略图兜底：shell 缩略图缓存还没生成时只会给一张空文件夹图标，
            // 这时要用文件夹里的图片自己拼（1 张铺满 / 2 张左右 / 3 张左大右二 / 4 张 2x2）
            string previewDir = Path.Combine(appDir, "_preview_src");
            Directory.CreateDirectory(previewDir);
            System.Drawing.Color[] quad = {
                System.Drawing.Color.FromArgb(255, 220, 30, 40),
                System.Drawing.Color.FromArgb(255, 30, 60, 220),
                System.Drawing.Color.FromArgb(255, 40, 200, 80),
                System.Drawing.Color.FromArgb(255, 240, 210, 40) };
            for (int qi = 0; qi < quad.Length; qi++)
            {
                using (var bmp = new System.Drawing.Bitmap(80, 80))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp)) g.Clear(quad[qi]);
                    bmp.Save(Path.Combine(previewDir, "q" + qi + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }

            Type previewType = typeof(Form1).GetNestedType("FolderPreview", BindingFlags.NonPublic);
            Check("FolderPreview 类型存在", previewType != null, previewType == null ? "null" : "ok");
            if (previewType != null)
            {
                MethodInfo buildPrev = previewType.GetMethod("Build", BindingFlags.Static | BindingFlags.NonPublic);
                using (var prev = (System.Drawing.Bitmap)buildPrev.Invoke(null, new object[] { previewDir, 256 }))
                {
                    Check("四张图片拼成 256x256", prev != null && prev.Width == 256 && prev.Height == 256,
                        prev == null ? "null" : prev.Width + "x" + prev.Height);
                    if (prev != null)
                    {
                        bool q0 = IsNear(prev.GetPixel(50, 50), quad[0]);
                        bool q1 = IsNear(prev.GetPixel(200, 50), quad[1]);
                        bool q2 = IsNear(prev.GetPixel(50, 200), quad[2]);
                        bool q3 = IsNear(prev.GetPixel(200, 200), quad[3]);
                        Check("四格按 2x2 排布", q0 && q1 && q2 && q3, "q=" + q0 + q1 + q2 + q3);
                    }
                }

                // 单张图片铺满整张缩略图
                string oneDir = Path.Combine(appDir, "_preview_one");
                Directory.CreateDirectory(oneDir);
                using (var bmp = new System.Drawing.Bitmap(120, 60))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp)) g.Clear(quad[2]);
                    bmp.Save(Path.Combine(oneDir, "only.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                using (var prevOne = (System.Drawing.Bitmap)buildPrev.Invoke(null, new object[] { oneDir, 256 }))
                {
                    bool okOne = prevOne != null && prevOne.Width == 256
                        && IsNear(prevOne.GetPixel(128, 128), quad[2])
                        && IsNear(prevOne.GetPixel(8, 8), quad[2]);
                    Check("单张图片铺满缩略图", okOne, prevOne == null ? "null" : "ok");
                }

                // 空文件夹：shell 图标自身应被判成「纯图标」；自己拼的图不能误判
                string emptyDir = Path.Combine(appDir, "_preview_empty");
                Directory.CreateDirectory(emptyDir);
                Type iconExtractor = typeof(Form1).GetNestedType("ShellIconExtractor", BindingFlags.NonPublic);
                MethodInfo extractIcon = iconExtractor.GetMethod("Extract", BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo isPlain = previewType.GetMethod("IsPlainFolderIcon", BindingFlags.Static | BindingFlags.NonPublic);
                using (var folderIcon = (System.Drawing.Bitmap)extractIcon.Invoke(null, new object[] { emptyDir }))
                {
                    Check("能取到空文件夹图标", folderIcon != null,
                        folderIcon == null ? "null" : folderIcon.Width + "x" + folderIcon.Height);
                    if (folderIcon != null)
                    {
                        bool plain = (bool)isPlain.Invoke(null, new object[] { folderIcon, emptyDir });
                        Check("空文件夹图标被判为纯图标", plain, "");
                    }
                }
                using (var prev = (System.Drawing.Bitmap)buildPrev.Invoke(null, new object[] { previewDir, 256 }))
                {
                    if (prev != null)
                    {
                        bool plainCollage = (bool)isPlain.Invoke(null, new object[] { prev, previewDir });
                        Check("自拼拼贴不被误判为纯图标", !plainCollage, "");
                    }
                }
            }

            // 真正走一遍拖入：文件夹头像必须是完整图片，不能是空壳
            int createdPreview = (int)Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { previewDir } });
            string previewDeity = Path.Combine(deitiesDir, "_preview_src");
            string previewPng = Path.Combine(previewDeity, "_preview_src.png");
            bool previewOk = false;
            if (File.Exists(previewPng))
            {
                using (var im = System.Drawing.Image.FromFile(previewPng))
                    previewOk = im.Width == 256 && im.Height == 256;
            }
            Check("拖入文件夹生成 256x256 形象", createdPreview == 1 && previewOk,
                "created=" + createdPreview + " png=" + File.Exists(previewPng));
        }

        Console.WriteLine();
        Console.WriteLine("--- 受供者改名 ---");
        {
            string deitiesRoot = Path.Combine(appDir, "Assets", "Deities");
            object deityList = Get(form, "_lstDeities");
            IList deityItems = (IList)deityList.GetType().GetProperty("Items").GetValue(deityList, null);

            string renameSrc = Path.Combine(appDir, "_rename_src.png");
            using (var bmp = new System.Drawing.Bitmap(64, 64))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.DarkOrange);
                bmp.Save(renameSrc, System.Drawing.Imaging.ImageFormat.Png);
            }

            int madeRename = (int)Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { renameSrc } });
            Check("改名测试用的受供者已生成",
                madeRename == 1 && Directory.Exists(Path.Combine(deitiesRoot, "_rename_src")), "made=" + madeRename);

            Call(form, "SetTitle", new object[] { "_rename_src", "旧头衔" });

            string renameErr = (string)Call(form, "ApplyDeityRename", new object[] { "_rename_src", "_renamed_src" });
            string renamedDir = Path.Combine(deitiesRoot, "_renamed_src");
            Check("受供者改名成功",
                renameErr == null && Directory.Exists(renamedDir) && !Directory.Exists(Path.Combine(deitiesRoot, "_rename_src")),
                "err=" + (renameErr ?? "null"));
            Check("改名后形象图跟着改名",
                File.Exists(Path.Combine(renamedDir, "_renamed_src.png"))
                && !File.Exists(Path.Combine(renamedDir, "_rename_src.png")), "");
            Check("改名后头衔文件跟着改名且内容不变",
                File.Exists(Path.Combine(renamedDir, "_renamed_src.meta"))
                && File.ReadAllText(Path.Combine(renamedDir, "_renamed_src.meta")) == "旧头衔", "");
            Check("改名后左边列表同步",
                deityItems.Contains("_renamed_src") && !deityItems.Contains("_rename_src"), "");

            // 名字框回车/失焦改名：用户实际走的就是这条路
            object nameBox = Get(form, "_txtDeityName");
            PropertyInfo inputProp = nameBox.GetType().GetProperty("InputText");
            inputProp.SetValue(nameBox, "_renamed_ui", null);
            Call(form, "TxtDeityName_InputCommitted", new object[] { null, EventArgs.Empty });
            string uiDir = Path.Combine(deitiesRoot, "_renamed_ui");
            Check("名字框提交后改名生效",
                Directory.Exists(uiDir) && !Directory.Exists(renamedDir), "dir=" + Directory.Exists(uiDir));
            Check("名字框改名后左边列表同步",
                deityItems.Contains("_renamed_ui") && !deityItems.Contains("_renamed_src"), "");

            // 已有同名受供者时必须拒绝，不能覆盖别人
            string otherImg = Path.Combine(appDir, "_rename_other.png");
            using (var bmp = new System.Drawing.Bitmap(64, 64))
                bmp.Save(otherImg, System.Drawing.Imaging.ImageFormat.Png);
            Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { otherImg } });
            string dupErr = (string)Call(form, "ApplyDeityRename", new object[] { "_rename_other", "_renamed_ui" });
            Check("重名时不覆盖已有受供者",
                dupErr != null && Directory.Exists(Path.Combine(deitiesRoot, "_rename_other")) && Directory.Exists(uiDir),
                "err=" + (dupErr ?? "null"));

            // 名字里的非法字符会被清成下划线，不会把目录结构带歪
            // （导入 _rename_other 时列表已切到它，这里显式切回 _renamed_ui 再改）
            int uiIndex = deityItems.IndexOf("_renamed_ui");
            deityList.GetType().GetProperty("SelectedIndex").SetValue(deityList, uiIndex, null);
            inputProp.SetValue(nameBox, "改名/测试*?", null);
            Call(form, "TxtDeityName_InputCommitted", new object[] { null, EventArgs.Empty });
            Check("改名时非法字符被清理",
                Directory.Exists(Path.Combine(deitiesRoot, "改名_测试__")),
                "dir=" + Directory.Exists(Path.Combine(deitiesRoot, "改名_测试__")));

            // 右键受供者列表：重命名
            object deityMenuStrip = Get(form, "_menuDeities");
            var deityMenu = deityMenuStrip as System.Windows.Forms.ContextMenuStrip;
            Check("受供者列表有右键重命名菜单",
                deityMenu != null && deityMenu.Items.Count == 1
                && deityMenu.Items[0].Text.IndexOf("重命名", StringComparison.Ordinal) >= 0,
                deityMenu == null ? "null" : deityMenu.Items[0].Text);
            Check("右键菜单挂在受供者列表上",
                deityMenu != null && object.ReferenceEquals(
                    deityList.GetType().GetProperty("ContextMenuStrip").GetValue(deityList, null), deityMenu), "");

            // Windows 保留设备名（CON/NUL/COM1…）不能做目录名，清理时应自动加后缀
            MethodInfo cleanNameMethod = typeof(Form1).GetMethod("CleanDeityName", BindingFlags.NonPublic | BindingFlags.Static);
            string reservedName = (string)cleanNameMethod.Invoke(null, new object[] { "CON" });
            Check("Windows 保留设备名会被清理", reservedName == "CON_", "name=" + (reservedName ?? "null"));

            // 改名后列表要按名字重排，不能停在原来的位置上
            var listOrder = new List<string>();
            foreach (object item in deityItems) listOrder.Add(item == null ? "" : item.ToString());
            var listSorted = new List<string>(listOrder);
            listSorted.Sort(StringComparer.CurrentCulture);
            Check("改名后受供者列表按名字重排",
                string.Join("|", listOrder) == string.Join("|", listSorted), string.Join(",", listOrder));

            // 形象图被别的程序独占打开时：改名必须失败，但列表不能与磁盘对不上
            string lockImg = Path.Combine(appDir, "_lock_src.png");
            using (var bmp = new System.Drawing.Bitmap(64, 64))
                bmp.Save(lockImg, System.Drawing.Imaging.ImageFormat.Png);
            Call(form, "ImportDeitiesFromPaths", new object[] { new string[] { lockImg } });
            string lockedPng = Path.Combine(deitiesRoot, "_lock_src", "_lock_src.png");
            string lockedErr;
            using (var fs = new FileStream(lockedPng, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                lockedErr = (string)Call(form, "ApplyDeityRename", new object[] { "_lock_src", "_lock_dst" });
            }
            Check("图片被占用时改名返回错误而不是假成功",
                lockedErr != null && Directory.Exists(Path.Combine(deitiesRoot, "_rename_other")),
                "err=" + (lockedErr ?? "null"));
            Check("改名失败后列表仍与磁盘一致",
                deityItems.Contains("_lock_src") && !Directory.Exists(Path.Combine(deitiesRoot, "_lock_dst")), "");
        }

        Console.WriteLine();
        Console.WriteLine("--- 贡品区拖入生成贡品 ---");
        {
            var slots = (System.Windows.Forms.PictureBox[])Get(form, "_pbOfferingSlots");
            var combos = (System.Windows.Forms.ComboBox[])Get(form, "_cmbOfferingSlots");
            object list = Get(form, "_lstOfferings");
            Check("三个贡品位接受拖放",
                slots[0].AllowDrop && slots[1].AllowDrop && slots[2].AllowDrop,
                "slots=" + slots[0].AllowDrop + slots[1].AllowDrop + slots[2].AllowDrop);
            Check("贡品位下拉框接受拖放",
                combos[0].AllowDrop && combos[1].AllowDrop && combos[2].AllowDrop, "");
            Check("贡品库列表接受拖放",
                (bool)list.GetType().GetProperty("AllowDrop").GetValue(list, null), "");

            string offeringsDir = Path.Combine(appDir, "Assets", "Offerings");
            object slot0Before = combos[0].SelectedItem;

            // 图片：原样复制，生成贡品并放进第 2 台
            string offImg = Path.Combine(appDir, "_offering_drop.png");
            using (var bmp = new System.Drawing.Bitmap(80, 40))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.SeaGreen);
                bmp.Save(offImg, System.Drawing.Imaging.ImageFormat.Png);
            }
            int madeImg = (int)Call(form, "ImportOfferingsFromPaths",
                new object[] { new string[] { offImg }, 1 });
            Check("拖入图片生成贡品",
                madeImg == 1 && File.Exists(Path.Combine(offeringsDir, "_offering_drop.png")),
                "made=" + madeImg);
            Check("贡品名取文件名去扩展名",
                (combos[1].SelectedItem as string) == "_offering_drop",
                "" + (combos[1].SelectedItem as string));
            Check("拖到第 2 台只改第 2 台",
                object.Equals(combos[0].SelectedItem, slot0Before),
                "" + (combos[0].SelectedItem as string));
            Check("槽位图已载入贡品", slots[1].Image != null, "");

            // 同名再拖一次：不覆盖、不生成 (2)
            int again = (int)Call(form, "ImportOfferingsFromPaths",
                new object[] { new string[] { offImg }, 2 });
            Check("同名贡品不重复创建",
                again == 0 && !File.Exists(Path.Combine(offeringsDir, "_offering_drop (2).png")),
                "again=" + again);

            // exe：不是图片，走图标提取
            string notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            int madeExe = (int)Call(form, "ImportOfferingsFromPaths",
                new object[] { new string[] { notepad }, -1 });
            string exePng = Path.Combine(offeringsDir, "notepad.png");
            bool exeOk = false;
            if (File.Exists(exePng))
            {
                using (var im = System.Drawing.Image.FromFile(exePng))
                    exeOk = im.Width >= 32 && im.Height >= 32;
            }
            Check("拖入 exe 生成图标贡品", madeExe == 1 && exeOk,
                "made=" + madeExe + " png=" + File.Exists(exePng));

            // 拖到列表：只生成并选中
            string off2 = Path.Combine(appDir, "_offering_list.png");
            using (var bmp = new System.Drawing.Bitmap(30, 30))
                bmp.Save(off2, System.Drawing.Imaging.ImageFormat.Png);
            int madeList = (int)Call(form, "ImportOfferingsFromPaths",
                new object[] { new string[] { off2 }, -1 });
            object selected = list.GetType().GetProperty("SelectedItem").GetValue(list, null);
            Check("拖入列表生成并选中",
                madeList == 1 && (selected as string) == "_offering_list", "sel=" + selected);
        }

        Console.WriteLine();
        Console.WriteLine("--- 贡品位按受供者记忆 ---");
        {
            var lst = Get(form, "_lstDeities");
            var combosM = (System.Windows.Forms.ComboBox[])Get(form, "_cmbOfferingSlots");
            var selProp = lst.GetType().GetProperty("SelectedIndex");
            var idxM = lst.GetType().GetMethod("IndexOf");
            string deitiesRoot = Path.Combine(appDir, "Assets", "Deities");

            // 从贡品库里挑三个不同的名字
            var picks = new List<string>();
            foreach (object o in combosM[0].Items)
            {
                string s = o as string;
                if (s != null && !picks.Contains(s)) picks.Add(s);
            }
            Check("记忆测试需要至少三个贡品", picks.Count >= 3, "count=" + picks.Count);

            int iSelf = (int)idxM.Invoke(lst, new object[] { "自己" });
            int iOther = (int)idxM.Invoke(lst, new object[] { "测试乙" });
            Check("记忆测试需要两个受供者", iSelf >= 0 && iOther >= 0,
                "自己=" + iSelf + " 测试乙=" + iOther);

            if (picks.Count >= 3 && iSelf >= 0 && iOther >= 0)
            {
                string[] ga = new string[] { picks[0], picks[1], picks[2] };
                string[] gb = new string[] { picks[2], picks[0], picks[1] };

                selProp.SetValue(lst, iSelf, null);
                Application.DoEvents();
                bool okA = SetSlot(combosM, 0, ga[0]) & SetSlot(combosM, 1, ga[1]) & SetSlot(combosM, 2, ga[2]);
                Application.DoEvents();
                string fileSelf = Path.Combine(deitiesRoot, "自己", "自己.offerings");
                string[] savedA = File.Exists(fileSelf) ? File.ReadAllLines(fileSelf) : null;
                Check("三台贡品位写进受供者文件夹",
                    okA && savedA != null && savedA.Length == 3
                        && savedA[0] == ga[0] && savedA[1] == ga[1] && savedA[2] == ga[2],
                    savedA == null ? "(没有文件)" : string.Join("|", savedA));

                selProp.SetValue(lst, iOther, null);
                Application.DoEvents();
                bool okB = SetSlot(combosM, 0, gb[0]) & SetSlot(combosM, 1, gb[1]) & SetSlot(combosM, 2, gb[2]);
                Application.DoEvents();
                Check("另一受供者可以各摆各的", okB,
                    (combosM[0].SelectedItem as string) + "|" + (combosM[1].SelectedItem as string) + "|" + (combosM[2].SelectedItem as string));

                selProp.SetValue(lst, iSelf, null);
                Application.DoEvents();
                Check("切回原受供者三台恢复",
                    (combosM[0].SelectedItem as string) == ga[0]
                    && (combosM[1].SelectedItem as string) == ga[1]
                    && (combosM[2].SelectedItem as string) == ga[2],
                    (combosM[0].SelectedItem as string) + "|" + (combosM[1].SelectedItem as string) + "|" + (combosM[2].SelectedItem as string));

                selProp.SetValue(lst, iOther, null);
                Application.DoEvents();
                Check("再切过去仍是它自己那组",
                    (combosM[0].SelectedItem as string) == gb[0]
                    && (combosM[1].SelectedItem as string) == gb[1]
                    && (combosM[2].SelectedItem as string) == gb[2],
                    (combosM[0].SelectedItem as string) + "|" + (combosM[1].SelectedItem as string) + "|" + (combosM[2].SelectedItem as string));

                // 重新开一个窗体：必须从磁盘读回
                var formR = (Form1)ctor.Invoke(new object[] { appDir });
                ((System.Windows.Forms.Control)formR).CreateControl();
                var lstR = Get(formR, "_lstDeities");
                var combosR = (System.Windows.Forms.ComboBox[])Get(formR, "_cmbOfferingSlots");
                var idxR = lstR.GetType().GetMethod("IndexOf");
                lstR.GetType().GetProperty("SelectedIndex")
                    .SetValue(lstR, (int)idxR.Invoke(lstR, new object[] { "自己" }), null);
                Application.DoEvents();
                Check("重启后受供者的三台还在",
                    (combosR[0].SelectedItem as string) == ga[0]
                    && (combosR[1].SelectedItem as string) == ga[1]
                    && (combosR[2].SelectedItem as string) == ga[2],
                    (combosR[0].SelectedItem as string) + "|" + (combosR[1].SelectedItem as string) + "|" + (combosR[2].SelectedItem as string));
                formR.Dispose();
            }
        }

        form.Close();
        form.Dispose();
        try { Directory.Delete(appDir, true); } catch { }

        Console.WriteLine();
        if (_fail == 0) { Console.WriteLine("RESULT_OK"); return 0; }
        Console.WriteLine("RESULT_FAILED  失败项=" + _fail);
        return 1;
    }
}

