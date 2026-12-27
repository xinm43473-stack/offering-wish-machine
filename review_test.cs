using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CyberWishMachine;

// 审查修复回归（第六段）：覆盖 2026-12 代码审查后新增的边界修复。
// 全部在运行时临时目录 _review_test 内进行，不触碰仓库里的 Assets。
static class ReviewTest
{
    static int _pass = 0;
    static int _fail = 0;
    const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) { _pass++; Console.WriteLine("PASS  " + name); }
        else { _fail++; Console.WriteLine("FAIL  " + name + (detail != "" ? "  [" + detail + "]" : "")); }
    }

    static void Section(string name) { Console.WriteLine("---- " + name + " ----"); }

    static void Pump(int ms)
    {
        int elapsed = 0;
        while (elapsed < ms) { Thread.Sleep(10); Application.DoEvents(); elapsed += 10; }
    }

    // ---------- 反射辅助 ----------
    static object GetField(object obj, string name)
    {
        Type t = obj.GetType();
        while (t != null)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (f != null) return f.GetValue(obj);
            t = t.BaseType;
        }
        throw new Exception("找不到字段: " + name);
    }

    static T GetField<T>(object obj, string name) { return (T)GetField(obj, name); }

    static void SetField(object obj, string name, object value)
    {
        Type t = obj.GetType();
        while (t != null)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (f != null) { f.SetValue(obj, value); return; }
            t = t.BaseType;
        }
        throw new Exception("找不到字段: " + name);
    }

    static object InvokeMethod(object target, string name, params object[] args)
    {
        Type t = target.GetType();
        while (t != null)
        {
            MethodInfo[] methods = t.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            foreach (MethodInfo m in methods)
            {
                if (m.Name != name) continue;
                if (m.GetParameters().Length != args.Length) continue;
                return m.Invoke(target, args);
            }
            t = t.BaseType;
        }
        throw new Exception("找不到方法: " + name + " (" + target.GetType().FullName + ")");
    }

    static IList ListItems(object list) { return (IList)list.GetType().GetProperty("Items").GetValue(list, null); }
    static int ListSelected(object list) { return (int)list.GetType().GetProperty("SelectedIndex").GetValue(list, null); }
    static void SetListSelected(object list, int index) { list.GetType().GetProperty("SelectedIndex").SetValue(list, index, null); }

    // ---------- 图像辅助 ----------
    static Color Rgb(int r, int g, int b) { return Color.FromArgb(r, g, b); }

    static Bitmap NewBitmap(int w, int h, Color c)
    {
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b)) { g.Clear(c); }
        return b;
    }

    static void FillRect(Bitmap b, int x, int y, int w, int h, Color c)
    {
        using (Graphics g = Graphics.FromImage(b)) { using (SolidBrush br = new SolidBrush(c)) { g.FillRectangle(br, x, y, w, h); } }
    }

    // 白底 + 红色方块，能被自动抠图识别为「去白底」
    static void SaveCuttableWhite(string path, int size)
    {
        using (Bitmap b = NewBitmap(size, size, Color.White))
        {
            int s = size * 5 / 12;
            int o = (size - s) / 2;
            FillRect(b, o, o, s, s, Rgb(220, 30, 30));
            b.Save(path, ImageFormat.Png);
        }
    }

    static void SaveSolidPng(string path, Color c, int size)
    {
        using (Bitmap b = NewBitmap(size, size, c)) { b.Save(path, ImageFormat.Png); }
    }

    static string ShaFile(string path)
    {
        using (SHA256 sha = SHA256.Create())
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            return BitConverter.ToString(sha.ComputeHash(fs));
        }
    }

    static int CountFilesRecursive(string dir, string pattern)
    {
        if (!Directory.Exists(dir)) return 0;
        return Directory.GetFiles(dir, pattern, SearchOption.AllDirectories).Length;
    }
    static int CountBackups(string appDir) { return CountFilesRecursive(Path.Combine(appDir, "Assets", "cutout_backups"), "*"); }
    static int CountTempFiles(string dir) { return CountFilesRecursive(dir, "*.cutout.tmp"); }

    static CutoutApplyResult InvokeApplyCutoutToFile(Form1 form, string path)
    {
        return (CutoutApplyResult)InvokeMethod(form, "ApplyCutoutToFile", path);
    }

    // ---------- Win32 窗口辅助（A1 保存失败弹窗 / A3 启动失败弹窗） ----------
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    static IntPtr FindWindowForPid(int pid, string[] titleParts, bool dialogClassOnly)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint p;
            GetWindowThreadProcessId(h, out p);
            if ((int)p != pid) return true;
            if (dialogClassOnly)
            {
                StringBuilder cn = new StringBuilder(64);
                GetClassName(h, cn, cn.Capacity);
                if (cn.ToString() != "#32770") return true;
            }
            StringBuilder sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            string t = sb.ToString();
            for (int i = 0; i < titleParts.Length; i++)
            {
                if (t.IndexOf(titleParts[i], StringComparison.OrdinalIgnoreCase) >= 0) { found = h; return false; }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // ================================================================
    //  A4：FlatTextBox 按 Esc 取消后焦点还在，继续输入应恢复正常
    // ================================================================
    static void TestFlatTextBoxEscape()
    {
        Type ft = typeof(Form1).GetNestedType("FlatTextBox", BindingFlags.NonPublic);
        if (ft == null) { Check("A4 找到 FlatTextBox 内部类", false, "GetNestedType 返回 null"); return; }
        object tb = Activator.CreateInstance(ft, true);
        try
        {
            PropertyInfo ip = ft.GetProperty("InputText");
            ip.SetValue(tb, "旧标题", null);
            InvokeMethod(tb, "BeginEditing");
            InvokeMethod(tb, "OnKeyPress", new KeyPressEventArgs('甲'));
            Check("A4 进入编辑后能正常输入", (string)ip.GetValue(tb, null) == "旧标题甲", (string)ip.GetValue(tb, null));

            InvokeMethod(tb, "OnKeyDown", new KeyEventArgs(Keys.Escape));
            Check("A4 Esc 回退到编辑前文字", (string)ip.GetValue(tb, null) == "旧标题", (string)ip.GetValue(tb, null));

            InvokeMethod(tb, "OnKeyPress", new KeyPressEventArgs('乙'));
            Check("A4 Esc 后焦点仍在时继续输入有效", (string)ip.GetValue(tb, null) == "旧标题乙", (string)ip.GetValue(tb, null));

            InvokeMethod(tb, "OnKeyDown", new KeyEventArgs(Keys.Escape));
            Check("A4 再次 Esc 仍能回退到本次编辑前", (string)ip.GetValue(tb, null) == "旧标题", (string)ip.GetValue(tb, null));
        }
        finally
        {
            IDisposable d = tb as IDisposable;
            if (d != null) { try { d.Dispose(); } catch { } }
        }
    }

    // ================================================================
    //  G3：StepGif 用 long 累加并钳制，避免 elapsedMs 加溢出变负后动画卡死
    // ================================================================
    static void TestGifOverflow(string root)
    {
        string appDir = Path.Combine(root, "g3");
        string dd = Path.Combine(appDir, "Assets", "Deities", "动");
        Directory.CreateDirectory(dd);
        WriteGif(Path.Combine(dd, "动.gif"), 32, 32, new int[] { 10, 10 }, new int[] { 0, 2 });

        Form1 form = null;
        try
        {
            form = new Form1(appDir);
            form.Show();
            Pump(80);
            System.Windows.Forms.Timer timer = GetField<System.Windows.Forms.Timer>(form, "_gifTimer");
            if (timer != null) timer.Stop();
            GifAnimation gif = GetField<GifAnimation>(form, "_deityGif");
            PictureBox pb = GetField<PictureBox>(form, "_pbDeity");
            Check("G3 前置：头像动图已加载并绑定图片框", gif != null && pb.Image != null && ReferenceEquals(pb.Image, gif.Image));

            SetField(form, "_deityGifElapsed", 100);
            bool advanced1 = (bool)InvokeMethod(form, "AdvanceGifAnimations", int.MaxValue);
            int elapsed1 = GetField<int>(form, "_deityGifElapsed");
            Check("G3 传入 int.MaxValue：不溢出为负数且动画推进", advanced1 && elapsed1 >= 0, "advanced=" + advanced1 + " elapsed=" + elapsed1);

            bool advanced2 = (bool)InvokeMethod(form, "AdvanceGifAnimations", 60000);
            int elapsed2 = GetField<int>(form, "_deityGifElapsed");
            Check("G3 极端输入后动画仍能继续推进", advanced2 && elapsed2 >= 0, "advanced=" + advanced2 + " elapsed=" + elapsed2);
        }
        finally
        {
            if (form != null) { try { form.Close(); } catch { } try { form.Dispose(); } catch { } }
        }
    }

    // ================================================================
    //  G2：贡品图片被外部删除后，下拉框仍留名字时槽位旧图/旧 GIF 必须清空
    // ================================================================
    static void TestOfferingSlotMissingFile(string root)
    {
        string appDir = Path.Combine(root, "g2");
        string dd = Path.Combine(appDir, "Assets", "Deities", "甲");
        string od = Path.Combine(appDir, "Assets", "Offerings");
        Directory.CreateDirectory(dd);
        Directory.CreateDirectory(od);
        SaveSolidPng(Path.Combine(dd, "甲.png"), Rgb(40, 120, 200), 32);
        string gifPath = Path.Combine(od, "动贡.gif");
        WriteGif(gifPath, 16, 16, new int[] { 30, 60 }, new int[] { 0, 2 });

        Form1 form = null;
        try
        {
            form = new Form1(appDir);
            form.Show();
            Pump(80);
            ComboBox[] combos = GetField<ComboBox[]>(form, "_cmbOfferingSlots");
            PictureBox[] slots = GetField<PictureBox[]>(form, "_pbOfferingSlots");
            int gi = combos[0].Items.IndexOf("动贡");
            Check("G2 前置：下拉框含动贡", gi >= 0, "idx=" + gi);
            combos[0].SelectedIndex = gi;
            Application.DoEvents();
            InvokeMethod(form, "OfferingCombo_SelectedIndexChanged", 0);
            Application.DoEvents();
            Pump(20);

            GifAnimation[] gifs = GetField<GifAnimation[]>(form, "_offeringGifs");
            Check("G2 前置：槽位 0 已加载动图 GIF", gifs[0] != null && slots[0].Image != null && ReferenceEquals(slots[0].Image, gifs[0].Image));

            string savedName = Convert.ToString(combos[0].SelectedItem);
            File.Delete(gifPath);
            Check("G2 前置：外部删除成功", !File.Exists(gifPath));

            InvokeMethod(form, "OfferingCombo_SelectedIndexChanged", 0);
            Application.DoEvents();
            Pump(20);

            gifs = GetField<GifAnimation[]>(form, "_offeringGifs");
            Check("G2 图片丢失后槽位 0 旧图被清空", slots[0].Image == null);
            Check("G2 图片丢失后槽位 0 旧 GIF 引用被清空", gifs[0] == null);
            Check("G2 下拉框仍保留原名（不篡改用户选择）", Convert.ToString(combos[0].SelectedItem) == savedName && savedName == "动贡", Convert.ToString(combos[0].SelectedItem));
        }
        finally
        {
            if (form != null) { try { form.Close(); } catch { } try { form.Dispose(); } catch { } }
        }
    }

    // ================================================================
    //  A2：贡品改名后同步迁移所有受供者 .offerings 里的旧名字
    // ================================================================
    static void TestOfferingRenameMigratesAllDeities(string root)
    {
        string appDir = Path.Combine(root, "a2");
        string assets = Path.Combine(appDir, "Assets");
        string dd = Path.Combine(assets, "Deities");
        string od = Path.Combine(assets, "Offerings");
        Directory.CreateDirectory(dd);
        Directory.CreateDirectory(od);
        File.WriteAllText(Path.Combine(assets, "ui.ini"), "language=zh" + Environment.NewLine, new UTF8Encoding(false));

        string[] names = new string[] { "甲", "乙", "丙" };
        for (int i = 0; i < names.Length; i++)
        {
            string dir = Path.Combine(dd, names[i]);
            Directory.CreateDirectory(dir);
            // 丙没有图片：故意如此，验证按目录遍历而不是只遍历有图的受供者
            if (i < 2) SaveSolidPng(Path.Combine(dir, names[i] + ".png"), i == 0 ? Rgb(220, 60, 60) : Rgb(60, 180, 90), 32);
            File.WriteAllText(Path.Combine(dir, names[i] + ".offerings"), "贡品A\n贡品B\n", new UTF8Encoding(false));
        }
        SaveSolidPng(Path.Combine(od, "贡品A.png"), Rgb(230, 180, 40), 32);
        SaveSolidPng(Path.Combine(od, "贡品B.png"), Rgb(80, 90, 220), 32);

        Form1 form = null;
        try
        {
            form = new Form1(appDir);
            form.Show();
            Pump(100);
            ComboBox[] combos = GetField<ComboBox[]>(form, "_cmbOfferingSlots");
            Check("A2 前置：初始槽位 0 为贡品A", Convert.ToString(combos[0].SelectedItem) == "贡品A", Convert.ToString(combos[0].SelectedItem));
            Check("A2 前置：初始槽位 1 为贡品B", Convert.ToString(combos[1].SelectedItem) == "贡品B", Convert.ToString(combos[1].SelectedItem));

            string oldFile = Path.Combine(od, "贡品A.png");
            string newFile = Path.Combine(od, "贡品A2.png");
            string err = form.ApplyOfferingRename("贡品A", "贡品A2");
            Check("A2 改名成功（返回 null）", err == null, err == null ? "" : err);
            Check("A2 文件已从 贡品A.png 改为 贡品A2.png", File.Exists(newFile) && !File.Exists(oldFile));

            for (int i = 0; i < names.Length; i++)
            {
                string p = Path.Combine(dd, names[i], names[i] + ".offerings");
                string[] lines = File.Exists(p) ? File.ReadAllLines(p) : new string[0];
                string joined = string.Join("|", lines);
                Check("A2 " + names[i] + ".offerings 槽位 0 更新为 贡品A2", lines.Length >= 1 && lines[0] == "贡品A2", joined);
                Check("A2 " + names[i] + ".offerings 槽位 1 仍为 贡品B", lines.Length >= 2 && lines[1] == "贡品B", joined);
                Check("A2 " + names[i] + ".offerings 不再含旧名项 贡品A", Array.IndexOf(lines, "贡品A") < 0, joined);
            }

            Check("A2 界面槽位 0 显示新名 贡品A2", Convert.ToString(combos[0].SelectedItem) == "贡品A2", Convert.ToString(combos[0].SelectedItem));
            Check("A2 界面槽位 1 仍为 贡品B", Convert.ToString(combos[1].SelectedItem) == "贡品B", Convert.ToString(combos[1].SelectedItem));

            object lst = GetField(form, "_lstOfferings");
            IList items = ListItems(lst);
            bool hasNew = false, hasOld = false;
            for (int i = 0; i < items.Count; i++)
            {
                string s = Convert.ToString(items[i]);
                if (s == "贡品A2") hasNew = true;
                if (s == "贡品A") hasOld = true;
            }
            Check("A2 贡品列表只显示新名", hasNew && !hasOld);
        }
        finally
        {
            if (form != null) { try { form.Close(); } catch { } try { form.Dispose(); } catch { } }
        }
    }

    // ================================================================
    //  A1：飘字编辑器保存失败时回退选中项不得重读磁盘覆盖编辑框
    // ================================================================
    static void TestTextEditorSaveFailureKeepsEdits(string root)
    {
        string dir = Path.Combine(root, "a1");
        Directory.CreateDirectory(dir);
        string f1 = Path.Combine(dir, "1.txt");
        string f2 = Path.Combine(dir, "2.txt");
        File.WriteAllText(f1, "一", new UTF8Encoding(false));
        File.WriteAllText(f2, "二", new UTF8Encoding(false));

        Type t = typeof(Form1).GetNestedType("DeityTextEditorForm", BindingFlags.NonPublic);
        if (t == null) { Check("A1 找到 DeityTextEditorForm 内部类", false, "GetNestedType 返回 null"); return; }
        Form dlg = null;
        FileStream lockStream = null;
        System.Threading.Timer closer = null;
        int closedDialogs = 0;
        try
        {
            dlg = (Form)Activator.CreateInstance(t, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new object[] { dir, "测试" }, null);
            dlg.Show();
            Application.DoEvents();
            Pump(30);

            ListBox list = GetField<ListBox>(dlg, "_list");
            TextBox editor = GetField<TextBox>(dlg, "_editor");
            string cur0 = GetField<string>(dlg, "_current");
            Check("A1 前置：打开第一个文件 1.txt", list.SelectedIndex == 0 && Path.GetFileName(cur0) == "1.txt" && editor.Text == "一", "idx=" + list.SelectedIndex + " cur=" + cur0 + " text=" + editor.Text);

            editor.Text = "改过的1";

            // 只允许别人读、不允许写：编辑器自动保存会失败，但我们仍可读磁盘确认原文件未变
            lockStream = new FileStream(f1, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            closer = new System.Threading.Timer(delegate(object state)
            {
                try
                {
                    IntPtr h = FindWindowForPid(Process.GetCurrentProcess().Id, new string[] { "保存失败", "Save failed" }, true);
                    if (h != IntPtr.Zero)
                    {
                        PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);
                        Interlocked.Increment(ref closedDialogs);
                    }
                }
                catch { }
            }, null, 100, 60);

            // 触发切到 2.txt：内部 CommitPending 写 1.txt 失败 → 弹保存失败提示（由后台定时器关闭）→ 回退选中项
            list.SelectedIndex = 1;
            Application.DoEvents();
            if (closer != null) { closer.Change(Timeout.Infinite, Timeout.Infinite); closer.Dispose(); closer = null; }

            Check("A1 保存失败时弹出了保存失败提示并被关闭", closedDialogs >= 1, "closed=" + closedDialogs);
            Check("A1 保存失败后选中项回退到 1.txt", list.SelectedIndex == 0, "idx=" + list.SelectedIndex);
            Check("A1 保存失败后编辑框仍保留未保存的修改", editor.Text == "改过的1", editor.Text);
            Check("A1 保存失败后 _current 仍指向 1.txt", Path.GetFileName(GetField<string>(dlg, "_current")) == "1.txt", GetField<string>(dlg, "_current"));
            string diskAfterFail;
            using (FileStream rs = new FileStream(f1, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (StreamReader sr = new StreamReader(rs, Encoding.UTF8)) { diskAfterFail = sr.ReadToEnd(); }
            Check("A1 保存失败后磁盘上的 1.txt 仍为原内容", diskAfterFail == "一", diskAfterFail);
            Check("A1 保存失败后编辑框未显示 2.txt 的内容", editor.Text != "二", editor.Text);

            // 解除占用后再切到 2.txt：这次应先把修改成功保存回 1.txt，再加载 2.txt
            lockStream.Dispose();
            lockStream = null;
            list.SelectedIndex = 1;
            Application.DoEvents();
            Pump(30);

            Check("A1 解除占用后重试切换成功并保存 1.txt", File.ReadAllText(f1) == "改过的1", File.ReadAllText(f1));
            Check("A1 重试成功后加载 2.txt", editor.Text == "二" && Path.GetFileName(GetField<string>(dlg, "_current")) == "2.txt" && list.SelectedIndex == 1, "text=" + editor.Text + " cur=" + GetField<string>(dlg, "_current") + " idx=" + list.SelectedIndex);

            dlg.Close();
            Pump(30);
        }
        finally
        {
            if (closer != null) { try { closer.Dispose(); } catch { } }
            if (lockStream != null) { try { lockStream.Dispose(); } catch { } }
            if (dlg != null) { try { if (!dlg.IsDisposed) dlg.Dispose(); } catch { } }
        }
    }

    // ================================================================
    //  C2 / C3：抠图文件级边界——同名目录冲突、假扩展名多帧 GIF
    // ================================================================
    static void TestCutoutBoundaries(string root)
    {
        string appDir = Path.Combine(root, "c23");
        string dd = Path.Combine(appDir, "Assets", "Deities", "甲");
        string od = Path.Combine(appDir, "Assets", "Offerings");
        Directory.CreateDirectory(dd);
        Directory.CreateDirectory(od);
        SaveSolidPng(Path.Combine(dd, "甲.png"), Rgb(40, 120, 200), 32);
        Directory.CreateDirectory(Path.Combine(appDir, "Assets", "extra_cases"));
        string extra = Path.Combine(appDir, "Assets", "extra_cases");

        Form1 form = null;
        try
        {
            form = new Form1(appDir);
            form.Show();
            Pump(80);

            Section("C2 同名冲突：目标 png 路径是同名目录");
            string yJpg = Path.Combine(extra, "Y.jpg");
            using (Bitmap b = NewBitmap(48, 48, Color.White))
            {
                FillRect(b, 14, 14, 20, 20, Rgb(30, 80, 230));
                b.Save(yJpg, ImageFormat.Jpeg);
            }
            string yDir = Path.Combine(extra, "Y.png");
            Directory.CreateDirectory(yDir);
            string ySha = ShaFile(yJpg);
            int backupsBeforeC2 = CountBackups(appDir);
            CutoutApplyResult rC2 = InvokeApplyCutoutToFile(form, yJpg);
            Check("C2 同名目录存在：返回失败且提示含「同名」与「文件夹」",
                rC2 != null && !rC2.Success && rC2.Error != null && rC2.Error.IndexOf("同名") >= 0 && rC2.Error.IndexOf("文件夹") >= 0,
                rC2 == null ? "null" : rC2.Error);
            Check("C2 同名目录存在：原 jpg 字节不变", File.Exists(yJpg) && ShaFile(yJpg) == ySha);
            Check("C2 同名目录存在：不产生备份和临时文件", CountBackups(appDir) == backupsBeforeC2 && CountTempFiles(extra) == 0, "backups=" + CountBackups(appDir) + " temp=" + CountTempFiles(extra));
            Check("C2 同名目录仍完整保留、未被当作文件删除", Directory.Exists(yDir));

            Section("C3 多帧 GIF 改成 .png 扩展名：按内容识别并拒绝抠图");
            string zPng = Path.Combine(extra, "Z.png");
            WriteGif(zPng, 16, 16, new int[] { 10, 10 }, new int[] { 0, 2 });
            string zSha = ShaFile(zPng);
            int backupsBeforeC3 = CountBackups(appDir);
            CutoutApplyResult rC3 = InvokeApplyCutoutToFile(form, zPng);
            Check("C3 假扩展名多帧 GIF：返回失败且提示含 GIF",
                rC3 != null && !rC3.Success && rC3.Error != null && rC3.Error.IndexOf("GIF") >= 0,
                rC3 == null ? "null" : rC3.Error);
            Check("C3 假扩展名多帧 GIF：原文件字节不变", File.Exists(zPng) && ShaFile(zPng) == zSha);
            Check("C3 假扩展名多帧 GIF：不产生备份和临时文件", CountBackups(appDir) == backupsBeforeC3 && CountTempFiles(extra) == 0, "backups=" + CountBackups(appDir) + " temp=" + CountTempFiles(extra));
        }
        finally
        {
            if (form != null) { try { form.Close(); } catch { } try { form.Dispose(); } catch { } }
        }
    }

    // ================================================================
    //  C4：同名多扩展名贡品（X.png + X.jpg）抠图后选中索引不跳到第一个
    // ================================================================
    static void TestCutoutKeepsDuplicateNameSelection(string root)
    {
        string appDir = Path.Combine(root, "c4");
        string dd = Path.Combine(appDir, "Assets", "Deities", "甲");
        string od = Path.Combine(appDir, "Assets", "Offerings");
        Directory.CreateDirectory(dd);
        Directory.CreateDirectory(od);
        SaveSolidPng(Path.Combine(dd, "甲.png"), Rgb(40, 120, 200), 32);
        string xPng = Path.Combine(od, "X.png");
        string xJpg = Path.Combine(od, "X.jpg");
        SaveCuttableWhite(xPng, 48);
        SaveSolidPng(Path.Combine(appDir, "Assets", "placeholder_for_jpeg.png"), Rgb(1, 2, 3), 4);
        using (Bitmap b = NewBitmap(16, 16, Rgb(200, 120, 40))) { b.Save(xJpg, ImageFormat.Jpeg); }

        Form1 form = null;
        try
        {
            form = new Form1(appDir);
            form.Show();
            Pump(100);
            object lst = GetField(form, "_lstOfferings");
            IList items = ListItems(lst);
            int count = 0, lastX = -1;
            for (int i = 0; i < items.Count; i++)
            {
                if (Convert.ToString(items[i]) == "X") { count++; lastX = i; }
            }
            Check("C4 前置：贡品列表出现两个同名 X", count == 2, "count=" + count + " total=" + items.Count);
            if (count != 2 || lastX <= 0) return;

            SetListSelected(lst, lastX);
            Application.DoEvents();
            Pump(20);
            Check("C4 前置：选中第二个 X", ListSelected(lst) == lastX, "idx=" + ListSelected(lst) + " expected=" + lastX);

            CutoutApplyResult res = form.ApplyAutoCutoutToOffering("X");
            Check("C4 同名多扩展贡品抠图成功", res != null && res.Success, res == null ? "null" : res.Error);
            Check("C4 抠图后仍选中原来的第二个同名项（不跳回第一个）", ListSelected(lst) == lastX, "idx=" + ListSelected(lst) + " expected=" + lastX);
            Check("C4 抠图后列表仍是两个 X", CountOfName(lst, "X") == 2, "count=" + CountOfName(lst, "X"));
            Check("C4 被抠的是 X.png（已替换并备份），X.jpg 原样保留", File.Exists(xPng) && File.Exists(xJpg) && CountBackups(appDir) >= 1, "backups=" + CountBackups(appDir));
            Check("C4 抠图后 _currentOfferingFile 指向 X.png", Path.GetFileName(GetField<string>(form, "_currentOfferingFile")) == "X.png", Convert.ToString(GetField(form, "_currentOfferingFile")));
        }
        finally
        {
            if (form != null) { try { form.Close(); } catch { } try { form.Dispose(); } catch { } }
        }
    }

    static int CountOfName(object list, string name)
    {
        IList items = ListItems(list);
        int c = 0;
        for (int i = 0; i < items.Count; i++) if (Convert.ToString(items[i]) == name) c++;
        return c;
    }

    // ================================================================
    //  A6：内嵌素材部分写入失败时不写 .initpack，下次启动补齐
    // ================================================================
    static void TestEmbeddedAssetsPartialFailure(string root)
    {
        string appDir = Path.Combine(root, "a6");
        string assets = Path.Combine(appDir, "Assets");
        Directory.CreateDirectory(assets);
        string blockedDir = Path.Combine(assets, "blocked.bin");
        Directory.CreateDirectory(blockedDir);

        Assembly asm = Assembly.GetExecutingAssembly();
        string[] resNames = asm.GetManifestResourceNames();
        bool hasGood = false, hasBlocked = false;
        for (int i = 0; i < resNames.Length; i++)
        {
            if (resNames[i] == "init/good.bin") hasGood = true;
            if (resNames[i] == "init/blocked.bin") hasBlocked = true;
        }
        Check("A6 前置：测试程序嵌入了 init/good.bin 与 init/blocked.bin", hasGood && hasBlocked, string.Join(",", resNames));
        if (!hasGood || !hasBlocked) return;

        using (Form1 f1 = new Form1(appDir)) { }
        string good = Path.Combine(assets, "good.bin");
        string blocked = Path.Combine(assets, "blocked.bin");
        string stamp = Path.Combine(assets, ".initpack");
        Check("A6 部分资源失败时，其余资源仍尽量写入", File.Exists(good) && File.ReadAllText(good) == "GOOD-RESOURCE-CONTENT");
        Check("A6 被目录占用的资源保持未写入状态", Directory.Exists(blocked) && !File.Exists(blocked));
        Check("A6 部分失败时不写 .initpack 完成标记", !File.Exists(stamp));

        Directory.Delete(blockedDir, true);
        using (Form1 f2 = new Form1(appDir)) { }
        Check("A6 再次启动会补写缺失资源", File.Exists(blocked) && !Directory.Exists(blocked) && File.ReadAllText(blocked) == "BLOCKED-RESOURCE-CONTENT");
        Check("A6 全部写入成功后才写 .initpack", File.Exists(stamp) && File.ReadAllText(stamp).Trim().Length > 0);
        Check("A6 已存在的资源内容不被覆盖", File.Exists(good) && File.ReadAllText(good) == "GOOD-RESOURCE-CONTENT");
    }

    // ================================================================
    //  A3：程序目录不可写（Assets 被同名文件占用）时给出启动失败提示并正常退出
    // ================================================================
    static void TestStartupFailureMessage(string root, string appExePath)
    {
        string appDir = Path.Combine(root, "a3");
        Directory.CreateDirectory(appDir);
        if (!File.Exists(appExePath))
        {
            Check("A3 前置：存在单独编译的程序副本 _review_app.exe", false, appExePath);
            return;
        }
        string childExe = Path.Combine(appDir, "app.exe");
        File.Copy(appExePath, childExe, true);
        File.WriteAllText(Path.Combine(appDir, "Assets"), "blocker file, not a folder", new UTF8Encoding(false));

        Process p = null;
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(childExe);
            psi.WorkingDirectory = appDir;
            psi.UseShellExecute = false;
            psi.WindowStyle = ProcessWindowStyle.Normal;
            p = Process.Start(psi);

            bool saw = false;
            DateTime deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                if (p.HasExited) break;
                IntPtr h = FindWindowForPid(p.Id, new string[] { "启动失败", "Failed to start" }, true);
                if (h != IntPtr.Zero)
                {
                    saw = true;
                    PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    break;
                }
                Thread.Sleep(100);
            }
            bool exited = p.WaitForExit(8000);
            int exitCode = exited ? p.ExitCode : -999;
            if (!exited) { try { p.Kill(); } catch { } }
            Check("A3 不可写目录启动时显示「启动失败」提示窗而不是静默崩溃", saw, "exitedEarly=" + p.HasExited + " exitCode=" + exitCode);
            Check("A3 关闭提示后进程正常退出（退出码 0）", exited && exitCode == 0, "exited=" + exited + " exitCode=" + exitCode);
        }
        catch (Exception ex)
        {
            Check("A3 启动失败提示测试未抛异常", false, ex.Message);
        }
        finally
        {
            if (p != null) { try { if (!p.HasExited) p.Kill(); } catch { } try { p.Dispose(); } catch { } }
        }
    }

    // ================================================================
    //  最小多帧 GIF 生成（与 cutout_test.cs 相同的 GIF89a 写法）
    // ================================================================
    static void Le16(Stream s, int v) { s.WriteByte((byte)(v & 0xFF)); s.WriteByte((byte)((v >> 8) & 0xFF)); }

    static void WriteGif(string path, int width, int height, int[] delayCs, int[] colorIndex)
    {
        byte[][] palette = new byte[4][];
        palette[0] = new byte[] { 255, 0, 0 };
        palette[1] = new byte[] { 0, 0, 255 };
        palette[2] = new byte[] { 0, 255, 0 };
        palette[3] = new byte[] { 255, 255, 0 };
        using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        {
            fs.Write(Encoding.ASCII.GetBytes("GIF89a"), 0, 6);
            Le16(fs, width); Le16(fs, height);
            fs.WriteByte(0x91); fs.WriteByte(0); fs.WriteByte(0);
            for (int c = 0; c < 4; c++) fs.Write(palette[c], 0, 3);
            fs.WriteByte(0x21); fs.WriteByte(0xFF); fs.WriteByte(11);
            fs.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"), 0, 11);
            fs.WriteByte(3); fs.WriteByte(1); Le16(fs, 0); fs.WriteByte(0);
            for (int f = 0; f < colorIndex.Length; f++)
            {
                fs.WriteByte(0x21); fs.WriteByte(0xF9); fs.WriteByte(4);
                fs.WriteByte(0); Le16(fs, delayCs[f]); fs.WriteByte(0); fs.WriteByte(0);
                fs.WriteByte(0x2C); Le16(fs, 0); Le16(fs, 0); Le16(fs, width); Le16(fs, height); fs.WriteByte(0);
                fs.WriteByte(2);
                List<byte> raw = new List<byte>();
                for (int y = 0; y < height; y++) { raw.Add((byte)(colorIndex[f] & 3)); }
                for (int y = 0; y < height; y++) { raw.Add((byte)(1 + (colorIndex[f] & 3))); }
                WriteLzw(fs, raw.ToArray());
                fs.WriteByte(0);
            }
            fs.WriteByte(0x3B);
        }
    }

    static void WriteLzw(Stream s, byte[] indices)
    {
        int minCode = 2, clear = 1 << minCode, eoi = clear + 1;
        int codeSize = minCode + 1, next = eoi + 1;
        var bits = new List<bool>();
        Action<int, int> emit = delegate(int code, int n) { for (int i = 0; i < n; i++) bits.Add(((code >> i) & 1) != 0); };
        emit(clear, codeSize);
        var table = new Dictionary<string, int>();
        string cur = indices[0].ToString();
        for (int i = 1; i < indices.Length; i++)
        {
            string nextChar = indices[i].ToString();
            string combined = cur + "," + nextChar;
            if (table.ContainsKey(combined)) { cur = combined; continue; }
            emit(GetCode(cur, table), codeSize);
            if (next < 4096) { table[combined] = next++; if (next > (1 << codeSize) && codeSize < 12) codeSize++; }
            cur = nextChar;
        }
        emit(GetCode(cur, table), codeSize);
        emit(eoi, codeSize);
        List<byte> bytes = new List<byte>();
        for (int i = 0; i < bits.Count; i += 8)
        {
            byte b = 0;
            for (int j = 0; j < 8 && i + j < bits.Count; j++) if (bits[i + j]) b |= (byte)(1 << j);
            bytes.Add(b);
        }
        for (int i = 0; i < bytes.Count; i += 255)
        {
            int n = Math.Min(255, bytes.Count - i);
            s.WriteByte((byte)n); s.Write(bytes.ToArray(), i, n);
        }
    }

    static int GetCode(string seq, Dictionary<string, int> table)
    {
        int v;
        if (table.TryGetValue(seq, out v)) return v;
        return int.Parse(seq);
    }

    // ================================================================
    //  主入口
    // ================================================================
    [STAThread]
    static int Main(string[] args)
    {
        string root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        string work = Path.Combine(root, "_review_test");
        string appExe = args.Length > 0 ? args[0] : Path.Combine(root, "_review_app.exe");
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);

            Section("A4 FlatTextBox Esc 后继续输入");
            Try("A4", delegate { TestFlatTextBoxEscape(); });

            Section("G3 GIF 计时大 delta 溢出防护");
            Try("G3", delegate { TestGifOverflow(work); });

            Section("G2 贡品图丢失时清空槽位旧图/旧 GIF");
            Try("G2", delegate { TestOfferingSlotMissingFile(work); });

            Section("A2 贡品改名迁移所有受供者槽位记录");
            Try("A2", delegate { TestOfferingRenameMigratesAllDeities(work); });

            Section("A1 飘字编辑器保存失败保留编辑");
            Try("A1", delegate { TestTextEditorSaveFailureKeepsEdits(work); });

            Section("C2/C3 抠图：同名目录冲突与假扩展名 GIF");
            Try("C2C3", delegate { TestCutoutBoundaries(work); });

            Section("C4 抠图：同名多扩展贡品保持选中索引");
            Try("C4", delegate { TestCutoutKeepsDuplicateNameSelection(work); });

            Section("A6 内嵌素材部分失败不写完成标记");
            Try("A6", delegate { TestEmbeddedAssetsPartialFailure(work); });

            Section("A3 不可写目录启动失败提示");
            Try("A3", delegate { TestStartupFailureMessage(work, appExe); });
        }
        catch (Exception ex)
        {
            Check("测试运行未抛未捕获异常", false, ex.ToString());
        }
        finally
        {
            for (int i = 0; i < 5; i++)
            {
                try { if (Directory.Exists(work)) Directory.Delete(work, true); break; }
                catch { Thread.Sleep(100); }
            }
        }
        Console.WriteLine("REVIEW PASS=" + _pass + " FAIL=" + _fail);
        if (_fail == 0) Console.WriteLine("RESULT_OK");
        return _fail == 0 ? 0 : 1;
    }

    static void Try(string tag, Action a)
    {
        try { a(); }
        catch (Exception ex)
        {
            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            Check(tag + " 测试段未抛未捕获异常", false, inner.GetType().Name + ": " + inner.Message);
        }
    }
}
