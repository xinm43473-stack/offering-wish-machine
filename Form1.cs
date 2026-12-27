using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// exe 的版本信息：资源管理器「属性 - 详细信息」里看到的程序名称、公司、版本、版权。
// 这些字段是编译时写进 exe 的 PE 资源，资源管理器只读展示，改不了；要改只能改这里重新打包。
[assembly: AssemblyTitle("上贡许愿机")]
[assembly: AssemblyDescription("给受供者上贡的桌面许愿机 / Offering Wish Machine（开发者 xinm）")]
[assembly: AssemblyProduct("上贡许愿机 / Offering Wish Machine")]
[assembly: AssemblyCompany("没有无")]
[assembly: AssemblyCopyright("Copyright © 2026 xinm")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: AssemblyInformationalVersion("1.3.0")]

namespace CyberWishMachine
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Form1 form;
            try
            {
                form = new Form1();
            }
            catch (Exception ex)
            {
                // 程序放在只读目录（如 Program Files）时，Assets 可能无法创建。
                // 以前这里直接抛未处理异常；现在给出能看懂的提示，不让用户只看到崩溃。
                try
                {
                    MessageBox.Show(
                        "上贡许愿机启动失败：无法在程序所在文件夹创建或写入 Assets 资源。\n\n" +
                        "请把程序（或整个文件夹）移到有写入权限的位置（例如桌面），或检查磁盘空间后重试。\n\n" +
                        "Failed to start: could not create or write the Assets folder next to the program.\n" +
                        "Move the program (or its folder) to a writable location such as the Desktop, or free some disk space, and try again.\n\n" +
                        ex.Message,
                        "上贡许愿机 - 启动失败 / Failed to start",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
                return;
            }
            try
            {
                Application.Run(form);
            }
            catch (Exception ex)
            {
                try { form.Dispose(); } catch { }
                try
                {
                    MessageBox.Show("程序遇到未处理的错误：\n" + ex.Message, "上贡许愿机 - 错误 / Error",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            }
        }
    }

    public class Form1 : Form
    {
        private static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

        // 资源根目录：程序目录下的 Assets，四个资源子目录都放在其中
        private readonly string _resourcesFolder;

        private readonly string _deitiesFolder;

        private readonly string _offeringsFolder;

        private readonly string _backgroundFolder;
        // 当前选中的背景文件名（Assets\background\ 下），为空时用目录里排序第一张
        private string _currentBackground;

        // 上贡日志
        private readonly string _logFolder;
        private string _logFile;
        private int _incenseCount;
        private int _logFailures;   // 连续写失败次数，达到上限后才放弃（磁盘恢复时还能继续写）

        private string _currentDeityFile;

        private string _currentOfferingFile;

        // Deity controls
        private FlatListBox _lstDeities;

        private PictureBox _pbDeity;

        private Label _lblDeities;

        private Label _lblOfferings;

        private Label _sep;

        private FlatTextBox _txtDeityName;

        private FlatTextBox _txtDeityTitle;

        private FlatTextBox _txtWish;

        // Offering controls (3 slots)
        private FlatListBox _lstOfferings;

        private PictureBox[] _pbOfferingSlots;

        private ComboBox[] _cmbOfferingSlots;

        // Buttons
        private Button _btnDeityNew;

        private Button _btnDeityDelete;

        private Button _btnOfferingNew;

        private Button _btnOfferingDelete;

        private Button _btnAutoIncense;

        private Button _btnIncense;

        // Animation
        private List<MeritOverlayForm> _activeOverlays;

        private Timer _animTimer;

        // ===== GIF 动图播放 =====
        // 一个共享定时器按各槽位自己的帧延时推进；槽位全是静态图时定时器不跑。
        private Timer _gifTimer;
        private int _gifLastTick;
        private GifAnimation _deityGif;
        private int _deityGifElapsed;
        private readonly GifAnimation[] _offeringGifs = new GifAnimation[3];
        private readonly int[] _offeringGifElapsed = new int[3];
        private GifAnimation _backgroundGif;
        private int _backgroundGifElapsed;

        private static readonly Color TXT_COLOR = Color.Black;

        // Auto offering
        private Timer _autoIncenseTimer;

        private bool _autoIncenseActive;

        // 自动上贡倍速（1~50）与切换快捷键（默认 F10）
        private const int SPEED_MIN = 1;
        private const int SPEED_MAX = 50;
        private int _autoIncenseSpeed = 1;
        private Keys _autoIncenseHotkey = Keys.F10;

        // 速度条：右栏底部的自绘滑块
        private FlatSlider _tbSpeed;
        private Label _lblSpeed;
        private bool _loadingSettings;

        // 设置：侧栏收起状态与列表透明背景（由齿轮菜单切换）
        private Button _btnSettings;
        private bool _btnSettingsShouldShow;   // 齿轮是否应显示（自身状态，不受窗口是否已显示影响）

        // 全局随机源
        private static readonly Random _rnd = new Random();
        private bool _leftCollapsed;
        private bool _rightCollapsed;
        private bool _transparentLists = true;

        // ================================================================
        //  Localization - 界面语言（中文 / English）
        // ================================================================
        // 三档模式存 Assets\ui.ini 的 language 键：auto / zh / en。
        // 只翻译界面文字；磁盘上的素材名（自己、白饭…）是用户数据，不翻译。
        internal const string LangAuto = "auto";
        internal const string LangZh = "zh";
        internal const string LangEn = "en";

        // 静态字段：界面文字、对话框、日志共用
        internal static bool UiEnglish;

        private string _languageMode = LangAuto;

        private static string T(string zh, string en)
        {
            return UiEnglish ? en : zh;
        }

        private static bool IsSystemEnglish()
        {
            try
            {
                CultureInfo c = CultureInfo.CurrentUICulture;
                if (c == null) return false;
                return string.Equals(c.TwoLetterISOLanguageName, "en", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        // 必须在创建控件前决定语言
        private void ApplyLanguageSetting()
        {
            _languageMode = ReadLanguageMode();
            UiEnglish = _languageMode == LangEn
                || (_languageMode == LangAuto && IsSystemEnglish());
        }

        private string ReadLanguageMode()
        {
            try
            {
                string ini = Path.Combine(_resourcesFolder, "ui.ini");
                if (!File.Exists(ini)) return LangAuto;
                foreach (string raw in File.ReadAllLines(ini, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    if (!string.Equals(line.Substring(0, eq).Trim(), "language", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string v = line.Substring(eq + 1).Trim().ToLowerInvariant();
                    return (v == LangZh || v == LangEn) ? v : LangAuto;
                }
            }
            catch
            {
                // 设置文件坏了就按跟随系统
            }
            return LangAuto;
        }

        // 上贡来源标识：仅内部判断用
        private const string AutoIncenseMode = "\u81ea\u52a8";

        private const int CENTER_X = 168;

        private const int CENTER_W = 364;

        private static readonly Color PH_COLOR = Color.FromArgb(160, 160, 160);

        public Form1() : this(Application.StartupPath)
        {
        }

        // 允许显式指定程序目录，默认取 exe 所在目录
        internal Form1(string appDir)
        {
            _resourcesFolder = Path.Combine(appDir, "Assets");
            _deitiesFolder = Path.Combine(_resourcesFolder, "Deities");
            _offeringsFolder = Path.Combine(_resourcesFolder, "Offerings");
            _backgroundFolder = Path.Combine(_resourcesFolder, "background");
            _logFolder = Path.Combine(_resourcesFolder, "logs");

            _pbOfferingSlots = new PictureBox[3];
            _cmbOfferingSlots = new ComboBox[3];

            // 语言先定下来
            ApplyLanguageSetting();
            InitializeComponent();
            ApplyWindowIcon();
            _loadingSettings = true;
            LoadSettings();
            // 设置载入后回填到控件（此时控件已存在）
            if (_tbSpeed != null) _tbSpeed.Value = _autoIncenseSpeed;
            if (_lblSpeed != null) _lblSpeed.Text = SpeedLabelText();
            _loadingSettings = false;
            // 先铺内嵌的初始素材，再按目录加载界面资源
            ApplyEmbeddedInitialAssets();
            LoadBackground();
            EnsureDefaults();
            StartIncenseLog();
            LoadDeities();
            LoadOfferings();
            InitOfferingSlots();
            ApplyListTransparency();

            this.Resize += Form1_Resize;
            Form1_Resize(this, EventArgs.Empty);
            FormClosing += (s, e) =>
            {
                if (_autoIncenseTimer != null) { _autoIncenseTimer.Stop(); _autoIncenseTimer.Dispose(); _autoIncenseTimer = null; }
                // 停掉飘字动画定时器
                if (_animTimer != null) { _animTimer.Stop(); _animTimer.Dispose(); _animTimer = null; }
                WriteLog(T("会话结束，本次共上贡 ", "Session ended, offered ") + _incenseCount + T(" 次", " times"));
                // 先停掉 GIF 定时器并释放动画对象（它们持有的当前帧 Image 会一并释放、控件置空），
                // 再释放剩下的静态图。
                ReleaseGifAnimations();
                if (_pbDeity.Image != null) { _pbDeity.Image.Dispose(); _pbDeity.Image = null; }
                for (int i = 0; i < 3; i++)
                    if (_pbOfferingSlots[i].Image != null)
                    {
                        _pbOfferingSlots[i].Image.Dispose();
                        _pbOfferingSlots[i].Image = null;
                    }
                if (this.BackgroundImage != null)
                {
                    this.BackgroundImage.Dispose();
                    this.BackgroundImage = null;
                }

                // 关掉仍在屏幕上的飘字窗口
                if (_activeOverlays != null)
                {
                    for (int i = _activeOverlays.Count - 1; i >= 0; i--)
                    {
                        var ov = _activeOverlays[i];
                        if (ov == null || ov.IsDisposed) continue;
                        ov.Close();
                        ov.Dispose();
                    }
                    _activeOverlays.Clear();
                }
            };
        }

        // 测试或外部直接调 Dispose（不走 Close）时也要停掉 GIF 定时器，
        // 否则已释放的 Image 还会被定时器继续 SelectActiveFrame。
        protected override void Dispose(bool disposing)
        {
            if (disposing) ReleaseGifAnimations();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            ClientSize = new Size(700, 480);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = true;      // 标题栏保留最小化按钮，游戏里挂机时可一键缩到任务栏
            MinimumSize = new Size(200, 240);
            DoubleBuffered = true;

            // 内容区几何：取自 CENTER_X / CENTER_W
            const int leftX = 10, leftW = 150;
            const int centerX = CENTER_X, centerW = CENTER_W;
            const int rightX = 540, rightW = 150;

            // ============ Left panel: Deities ============
            _lblDeities = new Label
            {
                Location = new Point(leftX, 8),
                Size = new Size(leftW, 18),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font(Font.FontFamily, 9F, FontStyle.Bold),
                BackColor = Color.Transparent
            };

            _lstDeities = new FlatListBox
            {
                Location = new Point(leftX, 28),
                Size = new Size(leftW, 250),
            };
            _lstDeities.SelectedIndexChanged += LstDeities_SelectedIndexChanged;
            BuildDeityListMenu();   // 右键菜单：重命名受供者

            _btnDeityNew = new Button { Location = new Point(leftX, 284), Size = new Size(72, 28) };
            _btnDeityNew.Click += BtnDeityNew_Click;

            _btnDeityDelete = new Button { Location = new Point(leftX + 78, 284), Size = new Size(72, 28) };
            _btnDeityDelete.Click += BtnDeityDelete_Click;

            // ============ Center panel ============
            // Deity name (above image)
            _txtDeityName = new FlatTextBox
            {
                Location = new Point(centerX, 6),
                Size = new Size(centerW, 24),
                TextAlign = HorizontalAlignment.Center,
                Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold)
            };

            // Wish textbox
            _txtWish = new FlatTextBox
            {
                Location = new Point(centerX, 34),
                Size = new Size(centerW, 24),
                TextAlign = HorizontalAlignment.Center
            };

            // Deity image 180x180
            _pbDeity = new PictureBox
            {
                Location = new Point(centerX + (centerW - 180) / 2, 64),
                Size = new Size(180, 176),
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.None,
                BackColor = Color.Transparent
            };

            // 把文件/文件夹/快捷方式拖进来就生成受供者；右键头像打开它的飘字文件夹
            _pbDeity.AllowDrop = true;
            _pbDeity.DragEnter += PbDeity_DragEnter;
            _pbDeity.DragDrop += PbDeity_DragDrop;
            _pbDeity.MouseDown += PbDeity_MouseDown;

            // Title textbox (below image)
            _txtDeityTitle = new FlatTextBox
            {
                Location = new Point(centerX, 245),
                Size = new Size(centerW, 24),
                TextAlign = HorizontalAlignment.Center
            };

            // Separator label
            _sep = new Label
            {
                Location = new Point(centerX, 274),
                Size = new Size(centerW, 14),
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.Gray,
                Font = new Font(Font.FontFamily, 8F),
                BackColor = Color.Transparent
            };

            // 3 offering slots
            int slotW = 104;
            int slotGap = (centerW - 3 * slotW) / 4;
            int slotImgY = 292;
            int slotComboY = 398;

            for (int i = 0; i < 3; i++)
            {
                int sx = centerX + slotGap + i * (slotW + slotGap);

                _pbOfferingSlots[i] = new PictureBox
                {
                    Location = new Point(sx, slotImgY),
                    Size = new Size(slotW, 100),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BorderStyle = BorderStyle.None,
                    BackColor = Color.Transparent
                };

                _cmbOfferingSlots[i] = new ComboBox
                {
                    Location = new Point(sx, slotComboY),
                    Size = new Size(slotW, 21),
                    DropDownStyle = ComboBoxStyle.DropDownList
                };
                int idx = i;
                _cmbOfferingSlots[i].SelectedIndexChanged += (s, e) => OfferingCombo_SelectedIndexChanged(idx);

                // 拖文件/文件夹/快捷方式/图片到贡品位：生成贡品并放进这一台
                int slot = i;
                _pbOfferingSlots[i].AllowDrop = true;
                _pbOfferingSlots[i].DragEnter += OfferingArea_DragEnter;
                _pbOfferingSlots[i].DragDrop += (s, e) => PbOfferingSlot_DragDrop(slot, e);
                _pbOfferingSlots[i].MouseDown += PbOfferingSlot_MouseDown;
                _cmbOfferingSlots[i].AllowDrop = true;
                _cmbOfferingSlots[i].DragEnter += OfferingArea_DragEnter;
                _cmbOfferingSlots[i].DragDrop += (s, e) => PbOfferingSlot_DragDrop(slot, e);
            }

            // ============ Right panel: Offerings ============
            _lblOfferings = new Label
            {
                Location = new Point(rightX, 8),
                Size = new Size(rightW, 18),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font(Font.FontFamily, 9F, FontStyle.Bold),
                BackColor = Color.Transparent,
            };

            _lstOfferings = new FlatListBox
            {
                Location = new Point(rightX, 28),
                Size = new Size(rightW, 250),
            };
            _lstOfferings.SelectedIndexChanged += LstOfferings_SelectedIndexChanged;
            // 拖到贡品列表：生成贡品并选中，不占用贡品位
            _lstOfferings.AllowDrop = true;
            _lstOfferings.DragEnter += OfferingArea_DragEnter;
            _lstOfferings.DragDrop += LstOfferings_DragDrop;
            BuildOfferingMenu();   // 右键菜单：重命名贡品

            _btnOfferingNew = new Button { Location = new Point(rightX, 284), Size = new Size(72, 28) };
            _btnOfferingNew.Click += BtnOfferingNew_Click;

            _btnOfferingDelete = new Button { Location = new Point(rightX + 78, 284), Size = new Size(72, 28) };
            _btnOfferingDelete.Click += BtnOfferingDelete_Click;

            // ============ Bottom buttons ============
            _btnAutoIncense = new Button
            {
                Location = new Point(centerX, 440),
                Size = new Size(90, 28),
            };
            _btnAutoIncense.Click += BtnAutoIncense_Click;

            _btnIncense = new Button
            {
                Location = new Point(centerX + centerW - 90, 440),
                Size = new Size(90, 28),
                Font = new Font(Font.FontFamily, 10F, FontStyle.Bold),
                ForeColor = Color.DarkRed,
            };
            _btnIncense.Click += BtnIncense_Click;

            // ============ 齿轮设置按钮（右下角） ============
            // 用 Segoe MDL2 Assets 的齿轮字形 EF15；该字体缺失时回落到文字
            bool hasMdl2 = false;
            foreach (var f in FontFamily.Families)
            {
                if (f.Name == "Segoe MDL2 Assets") { hasMdl2 = true; break; }
            }
            _btnSettings = new Button
            {
                Text = hasMdl2 ? "\uE713" : "\u2699",
                Font = hasMdl2 ? new Font("Segoe MDL2 Assets", 12F) : new Font("Segoe UI Symbol", 12F),
                Size = new Size(28, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.Transparent,
                ForeColor = Color.FromArgb(90, 90, 90),
                TabStop = false,
                Cursor = Cursors.Hand,
                // 锚定右下角：无论布局代码是否运行过，齿轮都贴在右下角
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Location = new Point(
                    Math.Max(0, ClientSize.Width - 28 - 6),
                    Math.Max(0, ClientSize.Height - 28 - 6)),
            };
            _btnSettings.FlatAppearance.BorderSize = 0;
            _btnSettings.Click += BtnSettings_Click;

            // ============ 右栏底部：自动上贡速度条 ============
            _lblSpeed = new Label
            {
                Location = new Point(rightX, 318),
                Size = new Size(rightW, 18),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font(Font.FontFamily, 9F, FontStyle.Bold),
                BackColor = Color.Transparent,
                ForeColor = Color.White,
            };

            _tbSpeed = new FlatSlider
            {
                Location = new Point(rightX, 336),
                Size = new Size(rightW, 24),
                Minimum = SPEED_MIN,
                Maximum = SPEED_MAX,
                Value = _autoIncenseSpeed,
            };
            _tbSpeed.ValueChanged += (s, e) => SpeedChanged();

            // ============ Add controls ============
            Controls.AddRange(new Control[]
            {
                _lblDeities, _lstDeities, _btnDeityNew, _btnDeityDelete,
                _lblOfferings, _lstOfferings, _btnOfferingNew, _btnOfferingDelete,
                _txtDeityName, _txtWish, _pbDeity, _txtDeityTitle,
                _sep, _lblSpeed, _tbSpeed
            });
            for (int i = 0; i < 3; i++)
            {
                Controls.Add(_pbOfferingSlots[i]);
                Controls.Add(_cmbOfferingSlots[i]);
            }
            Controls.Add(_btnAutoIncense);
            Controls.Add(_btnIncense);
            Controls.Add(_btnSettings);

            // Set transparent background on labels/pictureboxes
            SetControlsTransparent();

            // 头衔与心愿：输入即写回该受供者的文件夹
            _txtDeityTitle.InputTextChanged += TxtDeityTitle_InputTextChanged;
            _txtWish.InputTextChanged += TxtWish_InputTextChanged;

            // 名字：回车或离开输入框时才整体改名（要挪文件夹，不能边打边改）
            _txtDeityName.InputCommitted += TxtDeityName_InputCommitted;

            // 统一铺界面文字
            ApplyTexts();
        }

        // 窗口与任务栏图标（资源名 AppIcon.ico，取不到就保持默认）
        private void ApplyWindowIcon()
        {
            try
            {
                using (Stream s = typeof(Form1).Assembly.GetManifestResourceStream("AppIcon.ico"))
                {
                    if (s == null) return;
                    this.Icon = new Icon(s);
                }
            }
            catch { }
        }

        // 按当前语言铺所有常驻控件的文字
        internal void ApplyTexts()
        {
            Text = T("上贡许愿机", "Offering Wish Machine");

            _lblDeities.Text = T("受供者", "Deities");
            _btnDeityNew.Text = T("新建", "New");
            _btnDeityDelete.Text = T("删除", "Delete");

            _txtDeityName.Placeholder = T("此处输入受供者名称", "Enter deity name");
            _txtWish.Placeholder = T("此处输入心愿", "Enter your wish");
            _txtDeityTitle.Placeholder = T("此处输入头衔", "Enter title");

            _sep.Text = T("───── 贡品 ─────", "───── Offerings ─────");

            _lblOfferings.Text = T("贡品库", "Offerings");
            _btnOfferingNew.Text = T("新建", "New");
            _btnOfferingDelete.Text = T("删除", "Delete");

            _btnAutoIncense.Text = AutoIncenseButtonText();
            _btnIncense.Text = T("上贡", "Offer");

            _lblSpeed.Text = SpeedLabelText();

            BuildDeityListMenu();  // 右键菜单文字也跟着语言走
            BuildOfferingMenu();   // 右键菜单文字也跟着语言走

            // 文案变化后重排一次
            if (_pbDeity != null && _sep != null) Form1_Resize(this, EventArgs.Empty);
        }

        private string SpeedLabelText()
        {
            return T("上贡倍速  x", "Speed  x") + _autoIncenseSpeed;
        }

        private string AutoIncenseButtonText()
        {
            return _autoIncenseActive ? T("停止上贡", "Stop") : T("自动上贡", "Auto");
        }

        private void SetControlsTransparent()
        {
            foreach (Control c in Controls)
            {
                if (c is Label || c is PictureBox || c is FlatListBox)
                {
                    c.BackColor = Color.Transparent;
                }
            }
        }

        // ================================================================
        //  Settings - 齿轮菜单：侧栏收起 / 列表透明背景
        // ================================================================

        private void BtnSettings_Click(object sender, EventArgs e)
        {
            var menu = BuildSettingsMenu();
            menu.Show(_btnSettings, new Point(0, _btnSettings.Height));
        }

        // 独立方法，便于测试直接构造并触发
        internal ContextMenuStrip BuildSettingsMenu()
        {
            var menu = new ContextMenuStrip();
            var miLeft = new ToolStripMenuItem(T("收起左侧栏", "Collapse left panel")) { CheckOnClick = false, Checked = _leftCollapsed };
            var miRight = new ToolStripMenuItem(T("收起右侧栏", "Collapse right panel")) { CheckOnClick = false, Checked = _rightCollapsed };
            var miTrans = new ToolStripMenuItem(T("列表背景透明", "Transparent list background")) { CheckOnClick = false, Checked = _transparentLists };

            miLeft.Click += (s, a) =>
            {
                _leftCollapsed = !_leftCollapsed;
                ApplySideVisibility();
            };
            miRight.Click += (s, a) =>
            {
                _rightCollapsed = !_rightCollapsed;
                ApplySideVisibility();
            };
            miTrans.Click += (s, a) =>
            {
                _transparentLists = !_transparentLists;
                ApplyListTransparency();
            };

            menu.Items.Add(miLeft);
            menu.Items.Add(miRight);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miTrans);
            menu.Items.Add(new ToolStripSeparator());
            var miSpeed = new ToolStripMenuItem(T("上贡倍速　x", "Speed  x") + _autoIncenseSpeed) { CheckOnClick = false };
            miSpeed.Click += (s, a) => { if (_tbSpeed != null) _tbSpeed.Focus(); };
            menu.Items.Add(miSpeed);
            var miHotkey = new ToolStripMenuItem(T("上贡快捷键：", "Offering hotkey: ") + DescribeKey(_autoIncenseHotkey));
            miHotkey.Click += (s, a) => PromptAndSetHotkey();
            menu.Items.Add(miHotkey);

            // ---- 语言 ----
            menu.Items.Add(new ToolStripSeparator());
            var miLang = new ToolStripMenuItem(T("语言", "Language"));
            var miAuto = new ToolStripMenuItem(T("跟随系统", "Follow system")) { CheckOnClick = false, Checked = _languageMode == LangAuto };
            var miZh = new ToolStripMenuItem("中文") { CheckOnClick = false, Checked = _languageMode == LangZh };
            var miEn = new ToolStripMenuItem("English") { CheckOnClick = false, Checked = _languageMode == LangEn };
            miAuto.Click += (s, a) => SetLanguageMode(LangAuto);
            miZh.Click += (s, a) => SetLanguageMode(LangZh);
            miEn.Click += (s, a) => SetLanguageMode(LangEn);
            miLang.DropDownItems.Add(miAuto);
            miLang.DropDownItems.Add(miZh);
            miLang.DropDownItems.Add(miEn);
            menu.Items.Add(miLang);

            return menu;
        }

        // 切换语言：落盘后重铺界面
        internal void SetLanguageMode(string mode)
        {
            if (mode != LangZh && mode != LangEn) mode = LangAuto;
            _languageMode = mode;
            UiEnglish = mode == LangEn || (mode == LangAuto && IsSystemEnglish());
            SaveSettings();
            ApplyTexts();
            ApplyListTransparency();
        }

        // 关闭透明时给列表一个纯色底
        internal void ApplyListTransparency()
        {
            _lstDeities.OpaqueMode = !_transparentLists;
            _lstOfferings.OpaqueMode = !_transparentLists;
        }

        // 依据窗口宽度与收起状态，应用到四个侧栏控件的可见性
        private void ApplySideVisibility()
        {
            bool roomForSides = ClientSize.Width >= 560;
            SetSideVisible(true, roomForSides && !_leftCollapsed);
            SetSideVisible(false, roomForSides && !_rightCollapsed);
            Form1_Resize(this, EventArgs.Empty);
        }

        private void SetSideVisible(bool left, bool visible)
        {
            if (left)
            {
                _lblDeities.Visible = visible;
                _lstDeities.Visible = visible;
                _btnDeityNew.Visible = visible;
                _btnDeityDelete.Visible = visible;
            }
            else
            {
                _lblOfferings.Visible = visible;
                _lstOfferings.Visible = visible;
                _btnOfferingNew.Visible = visible;
                _btnOfferingDelete.Visible = visible;
                // 速度条跟随右栏一起收起
                if (_lblSpeed != null) _lblSpeed.Visible = visible;
                if (_tbSpeed != null) _tbSpeed.Visible = visible;
            }
        }

        // ================================================================
        //  Image loading
        // ================================================================

        // 读进内存再解码，避免占住文件句柄
        private static Image LoadImageUnlocked(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] bytes = new byte[fs.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int n = fs.Read(bytes, read, bytes.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                using (var ms = new MemoryStream(bytes, 0, read))
                using (var raw = Image.FromStream(ms))
                    return new Bitmap(raw);   // 复制一份，脱离对流的依赖
            }
        }

        // ================================================================
        //  GIF 动图
        // ================================================================

        // 只有「多帧 GIF」才走动画；单帧 GIF 与其它图片照旧走 LoadImageUnlocked。
        private static GifAnimation TryLoadGifAnimation(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (!string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase)) return null;
            return GifAnimation.TryLoad(path);
        }

        // 换头像图：gif 非空时显示它的当前帧（staticImage 传 null）；两者都为 null 表示清空。
        private void SetDeityPicture(GifAnimation gif, Image staticImage)
        {
            GifAnimation oldGif = _deityGif;
            Image oldImage = _pbDeity.Image;
            _deityGif = gif;
            _deityGifElapsed = 0;
            Image next = gif != null ? gif.Image : staticImage;
            _pbDeity.Image = next;
            if (oldGif != null) oldGif.Dispose();
            else if (oldImage != null && !ReferenceEquals(oldImage, next)) { try { oldImage.Dispose(); } catch { } }
            UpdateGifTimer();
        }

        // 换某个贡品槽位的图：语义同 SetDeityPicture。
        private void SetOfferingSlotPicture(int slotIndex, GifAnimation gif, Image staticImage)
        {
            if (slotIndex < 0 || slotIndex >= 3) return;
            PictureBox pb = _pbOfferingSlots[slotIndex];
            GifAnimation oldGif = _offeringGifs[slotIndex];
            Image oldImage = pb.Image;
            _offeringGifs[slotIndex] = gif;
            _offeringGifElapsed[slotIndex] = 0;
            Image next = gif != null ? gif.Image : staticImage;
            pb.Image = next;
            if (oldGif != null) oldGif.Dispose();
            else if (oldImage != null && !ReferenceEquals(oldImage, next)) { try { oldImage.Dispose(); } catch { } }
            UpdateGifTimer();
        }

        // 换背景图：gif 非空时显示它的当前帧（staticImage 传 null）；两者都为 null 表示清空。
        private void SetBackgroundPicture(GifAnimation gif, Image staticImage)
        {
            GifAnimation oldGif = _backgroundGif;
            Image oldImage = this.BackgroundImage;
            _backgroundGif = gif;
            _backgroundGifElapsed = 0;
            Image next = gif != null ? gif.Image : staticImage;
            this.BackgroundImage = next;
            if (oldGif != null) oldGif.Dispose();
            else if (oldImage != null && !ReferenceEquals(oldImage, next)) { try { oldImage.Dispose(); } catch { } }
            InvalidateBackgroundFrame();
            UpdateGifTimer();
        }

        // 停掉 GIF 定时器并释放所有动画对象；被动画占用的控件 Image 同时置空，
        // 调用方之后只需释放剩下的静态图。
        private void ReleaseGifAnimations()
        {
            if (_gifTimer != null) { _gifTimer.Stop(); _gifTimer.Dispose(); _gifTimer = null; }
            if (_deityGif != null)
            {
                if (_pbDeity != null && ReferenceEquals(_pbDeity.Image, _deityGif.Image)) _pbDeity.Image = null;
                _deityGif.Dispose();
                _deityGif = null;
            }
            for (int i = 0; i < 3; i++)
            {
                if (_offeringGifs[i] == null) continue;
                if (_pbOfferingSlots != null && _pbOfferingSlots[i] != null
                    && ReferenceEquals(_pbOfferingSlots[i].Image, _offeringGifs[i].Image))
                    _pbOfferingSlots[i].Image = null;
                _offeringGifs[i].Dispose();
                _offeringGifs[i] = null;
                _offeringGifElapsed[i] = 0;
            }
            if (_backgroundGif != null)
            {
                if (ReferenceEquals(this.BackgroundImage, _backgroundGif.Image)) this.BackgroundImage = null;
                _backgroundGif.Dispose();
                _backgroundGif = null;
            }
            _deityGifElapsed = 0;
            _backgroundGifElapsed = 0;
        }

        private bool HasActiveGif()
        {
            if (_deityGif != null || _backgroundGif != null) return true;
            for (int i = 0; i < 3; i++) if (_offeringGifs[i] != null) return true;
            return false;
        }

        // 有动图在播就确保共享定时器转起来；一个都没有就停掉，静态图不占 CPU。
        private void UpdateGifTimer()
        {
            if (HasActiveGif())
            {
                if (_gifTimer == null)
                {
                    _gifTimer = new Timer();
                    _gifTimer.Interval = 15;
                    _gifTimer.Tick += GifTimer_Tick;
                }
                if (!_gifTimer.Enabled)
                {
                    _gifLastTick = Environment.TickCount;
                    _gifTimer.Start();
                }
            }
            else if (_gifTimer != null)
            {
                _gifTimer.Stop();
                _gifTimer.Dispose();
                _gifTimer = null;
            }
        }

        private void GifTimer_Tick(object sender, EventArgs e)
        {
            int now = Environment.TickCount;
            int dt = unchecked(now - _gifLastTick);
            _gifLastTick = now;
            if (dt < 0 || dt > 1000) dt = 0;   // 挂起/睡眠恢复后不追帧，重新计时
            AdvanceGifAnimations(dt);
        }

        // 按经过的毫秒推进每个动图槽位；一次调用每个槽位最多换一帧，
        // 剩余时间留到下一次，卡顿后不会一下子跳好几帧。返回 true 表示至少有一帧变化。
        // 定时器与验证脚本共用这个入口：脚本可以直接喂时间，不依赖真实等待。
        internal bool AdvanceGifAnimations(int elapsedMs)
        {
            if (elapsedMs < 0) elapsedMs = 0;
            bool changed = false;

            if (_deityGif != null)
            {
                if (_pbDeity == null || !ReferenceEquals(_pbDeity.Image, _deityGif.Image))
                {
                    _deityGif.Dispose(); _deityGif = null;   // 控件上的图被换成别的了：停掉旧动画
                }
                else if (StepGif(_deityGif, ref _deityGifElapsed, elapsedMs))
                {
                    _pbDeity.Invalidate();
                    changed = true;
                }
            }

            for (int i = 0; i < 3; i++)
            {
                GifAnimation gif = _offeringGifs[i];
                if (gif == null) continue;
                PictureBox pb = _pbOfferingSlots != null ? _pbOfferingSlots[i] : null;
                if (pb == null || !ReferenceEquals(pb.Image, gif.Image))
                {
                    gif.Dispose(); _offeringGifs[i] = null; _offeringGifElapsed[i] = 0;
                }
                else if (StepGif(gif, ref _offeringGifElapsed[i], elapsedMs))
                {
                    pb.Invalidate();
                    changed = true;
                }
            }

            if (_backgroundGif != null)
            {
                if (!ReferenceEquals(this.BackgroundImage, _backgroundGif.Image))
                {
                    _backgroundGif.Dispose(); _backgroundGif = null;
                }
                else if (StepGif(_backgroundGif, ref _backgroundGifElapsed, elapsedMs))
                {
                    InvalidateBackgroundFrame();
                    changed = true;
                }
            }

            if (!HasActiveGif() && _gifTimer != null) _gifTimer.Stop();
            return changed;
        }

        private static bool StepGif(GifAnimation gif, ref int elapsedMs, int deltaMs)
        {
            // 用 long 累加并钳制：内部入口若一次传入极大的 elapsedMs，int 溢出成负数会让动画永久卡住。
            long total = (long)elapsedMs + Math.Max(0, deltaMs);
            if (total > int.MaxValue - 60000) total = int.MaxValue - 60000;
            elapsedMs = (int)total;
            int delay = gif.CurrentDelayMs;
            if (elapsedMs < delay) return false;
            elapsedMs -= delay;
            if (elapsedMs >= delay) elapsedMs = 0;   // 长时间卡顿后不连跳，下一帧重新计满
            return gif.Advance();
        }

        // 背景动图换帧：列表控件按「Image 引用」缓存裁剪出来的背景，引用没变但内容变了，
        // 必须显式清缓存；透明子控件是向父窗体借背景画的，所以连子控件一起重绘。
        private void InvalidateBackgroundFrame()
        {
            if (IsDisposed) return;
            if (_lstDeities != null) _lstDeities.InvalidateBackgroundCache();
            if (_lstOfferings != null) _lstOfferings.InvalidateBackgroundCache();
            if (IsHandleCreated) Invalidate(true);
        }

        // ================================================================
        //  Embedded initial assets - exe 内嵌的初始素材
        // ================================================================

        // build.ps1 把 Assets 素材以 "init/<相对路径>" 编进 exe，启动时铺到 Assets 下。
        // Assets\.initpack 记录已铺过的包标识：用户删掉的素材不会复活，换包后才重铺。
        private const string InitPackResourcePrefix = "init/";
        private const string InitPackStampFile = ".initpack";

        private void ApplyEmbeddedInitialAssets()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string[] names = asm.GetManifestResourceNames();
                if (names.Length == 0) return;

                var packed = names
                    .Where(n => n.StartsWith(InitPackResourcePrefix, StringComparison.Ordinal))
                    .ToArray();
                if (packed.Length == 0) return;

                string stampPath = Path.Combine(_resourcesFolder, InitPackStampFile);
                string stamp = BuildInitPackStamp(asm, packed);
                if (File.Exists(stampPath))
                {
                    try
                    {
                        if (File.ReadAllText(stampPath).Trim() == stamp) return;   // 同一包已铺过
                    }
                    catch { }
                }

                Directory.CreateDirectory(_resourcesFolder);
                bool allOk = true;
                foreach (string res in packed)
                {
                    string rel = res.Substring(InitPackResourcePrefix.Length);
                    string dest = Path.Combine(_resourcesFolder, rel.Replace('/', Path.DirectorySeparatorChar));
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using (Stream src = asm.GetManifestResourceStream(res))
                        {
                            if (src == null) { allOk = false; continue; }
                            // 先落临时文件再替换，避免中途失败留下半张图
                            string tmp = dest + ".tmp";
                            using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                                src.CopyTo(dst);
                            // 用户可能已经改过/替换过这些素材：只在缺失时补，绝不覆盖
                            if (File.Exists(dest)) { try { File.Delete(tmp); } catch { } }
                            else File.Move(tmp, dest);
                        }
                    }
                    catch { allOk = false; }   // 单个素材写失败不影响启动
                }

                // 只有全部素材都铺成功才写 .initpack 标记；否则下次启动还要补齐缺失的素材。
                if (allOk)
                {
                    try { File.WriteAllText(stampPath, stamp, new UTF8Encoding(false)); }
                    catch { }
                }
            }
            catch
            {
                // 任何异常都不能挡住界面
            }
        }

        // 包标识 = 资源名 + 长度的哈希
        private static string BuildInitPackStamp(Assembly asm, string[] resources)
        {
            var sb = new StringBuilder();
            foreach (string n in resources.OrderBy(x => x, StringComparer.Ordinal))
            {
                long len = 0;
                try
                {
                    using (Stream s = asm.GetManifestResourceStream(n))
                        if (s != null) len = s.Length;
                }
                catch { }
                sb.Append(n).Append(':').Append(len).Append('\n');
            }
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return BitConverter.ToString(hash).Replace("-", "").Substring(0, 32);
            }
        }

        // ================================================================
        //  Background
        // ================================================================

        private void LoadBackground()
        {
            try
            {
                if (Directory.Exists(_backgroundFolder))
                {
                    string chosen = ResolveBackgroundPath();
                    if (chosen != null)
                    {
                        GifAnimation gif = TryLoadGifAnimation(chosen);
                        if (gif != null) SetBackgroundPicture(gif, null);
                        else SetBackgroundImage(LoadImageUnlocked(chosen));
                        this.BackgroundImageLayout = ImageLayout.Stretch;
                        return;
                    }
                }
            }
            catch { }

            // Default: white background
            this.BackColor = Color.White;
            SetBackgroundImage(null);
        }

        // 图库：Assets\background\ 下的所有可用图片（按文件名排序）
        private string[] GetBackgroundFiles()
        {
            if (!Directory.Exists(_backgroundFolder)) return new string[0];
            return Directory.GetFiles(_backgroundFolder)
                .Where(f => ImageExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        // 当前背景：优先用设置里记下的那张；文件没了就退回排序第一张
        private string ResolveBackgroundPath()
        {
            string[] files = GetBackgroundFiles();
            if (files.Length == 0)
            {
                _currentBackground = null;
                return null;
            }

            if (!string.IsNullOrEmpty(_currentBackground))
            {
                foreach (string f in files)
                {
                    if (string.Equals(Path.GetFileName(f), _currentBackground, StringComparison.OrdinalIgnoreCase))
                        return f;
                }
            }

            string first = Path.GetFileName(files[0]);
            if (!string.Equals(first, _currentBackground, StringComparison.OrdinalIgnoreCase))
            {
                _currentBackground = first;
                SaveSettings();
            }
            return files[0];
        }

        // 换背景（静态图）时释放旧图，避免 GDI 句柄越积越多；GIF 动图走 SetBackgroundPicture
        private void SetBackgroundImage(Image image)
        {
            SetBackgroundPicture(null, image);
        }

        // ================================================================
        //  Background menu - 壁纸右键更换背景
        // ================================================================

        private ContextMenuStrip BuildBackgroundMenu()
        {
            var menu = new ContextMenuStrip();

            var change = new ToolStripMenuItem(T("添加背景图片…", "Add background image…"));
            change.Click += (s, e) => PromptChangeBackground();
            menu.Items.Add(change);

            // 图库列表：点哪张就换哪张，不删除任何文件
            ResolveBackgroundPath();
            string[] files = GetBackgroundFiles();
            if (files.Length > 0)
            {
                menu.Items.Add(new ToolStripSeparator());
                foreach (string f in files)
                {
                    string name = Path.GetFileName(f);
                    var item = new ToolStripMenuItem(name);
                    item.Checked = string.Equals(name, _currentBackground, StringComparison.OrdinalIgnoreCase);
                    item.Click += (s, e) => SetBackgroundByName(name);
                    menu.Items.Add(item);
                }
            }
            return menu;
        }

        // 从图库里挑一张当背景（只记选择，不删除、不移动任何文件）
        internal bool SetBackgroundByName(string fileName)
        {
            LastBackgroundError = null;
            try
            {
                if (string.IsNullOrEmpty(fileName)) { LastBackgroundError = "背景图片文件名为空"; return false; }
                string full = Path.Combine(_backgroundFolder, fileName);
                if (!File.Exists(full)) { LastBackgroundError = "背景图片不存在: " + fileName; return false; }

                // 图库里的文件也可能被外部改成坏图：解码失败必须按「换背景失败」处理，
                // 不能让异常从菜单点击事件里冒出去（WinForms 未捕获异常会直接结束程序）。
                Image probe = LoadImageUnlocked(full);
                if (probe == null) { LastBackgroundError = "图片无法解码: " + fileName; ReportBackgroundFailure(); return false; }
                probe.Dispose();

                _currentBackground = Path.GetFileName(full);
                SaveSettings();
                LoadBackground();
                return true;
            }
            catch (Exception ex)
            {
                LastBackgroundError = ex.ToString();
                ReportBackgroundFailure();
                return false;
            }
        }

        // 换背景失败时给用户一个明确提示；自检脚本里 QuietBackgroundErrors=true，只记录不弹窗
        private static void ReportBackgroundFailure()
        {
            if (QuietBackgroundErrors) return;
            MessageBox.Show(
                string.Format(T("更换背景失败：{0}", "Failed to change background: {0}"),
                    LastBackgroundError ?? ""),
                T("错误", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void PromptChangeBackground()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = T("图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif", "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif");
                dlg.Title = T("选择背景图片", "Select background image");
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                SetBackgroundFromFile(dlg.FileName);
            }
        }

        // 把选中的图片复制进 Assets\background\ 图库并设为当前背景（不删除、不移动任何已有图片）
        // 最近一次失败的原因，供自检脚本判断（界面上面向用户的仍是弹窗提示）
        internal static string LastBackgroundError;
        // 自检脚本里置 true，失败时只记录不弹窗（否则无人值守会卡在模态对话框上）
        private static bool _quietBackgroundErrors;
        internal static bool QuietBackgroundErrors
        {
            get { return _quietBackgroundErrors; }
            set { _quietBackgroundErrors = value; }
        }

        internal bool SetBackgroundFromFile(string sourceFile)
        {
            LastBackgroundError = null;
            try
            {
                if (string.IsNullOrEmpty(sourceFile)) { LastBackgroundError = "路径为空"; return false; }
                if (!File.Exists(sourceFile)) { LastBackgroundError = "文件不存在: " + sourceFile; return false; }

                string ext = Path.GetExtension(sourceFile);
                if (string.IsNullOrEmpty(ext)) ext = ".png";
                ext = ext.ToLowerInvariant();
                if (!ImageExts.Contains(ext)) { LastBackgroundError = "不支持的扩展名: " + ext; return false; }

                // 先确认这张图真的能解码，别把背景换成坏文件
                Image probe = LoadImageUnlocked(sourceFile);
                if (probe == null) { LastBackgroundError = "图片无法解码"; return false; }
                probe.Dispose();

                Directory.CreateDirectory(_backgroundFolder);

                // 复制进图库，文件名沿用原图名；重名时加序号，绝不覆盖已有图片
                string baseName = Path.GetFileNameWithoutExtension(sourceFile);
                if (string.IsNullOrEmpty(baseName)) baseName = "background";
                foreach (char c in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(c, '_');

                string candidate = baseName + ext;
                int n = 2;
                while (File.Exists(Path.Combine(_backgroundFolder, candidate)))
                    candidate = baseName + " (" + n++ + ")" + ext;

                string dest = Path.Combine(_backgroundFolder, candidate);
                File.Copy(sourceFile, dest, false);

                _currentBackground = Path.GetFileName(dest);
                SaveSettings();
                LoadBackground();
                return true;
            }
            catch (Exception ex)
            {
                LastBackgroundError = ex.ToString();
                if (!QuietBackgroundErrors)
                {
                    MessageBox.Show(
                        string.Format(T("更换背景失败：{0}", "Failed to change background: {0}"), ex.Message),
                        T("错误", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return false;
            }
        }

        // 在壁纸（窗体空白处）右键才弹菜单；子控件会自己吃掉鼠标事件，所以不会误弹
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Right) return;
            BuildBackgroundMenu().Show(this, e.Location);
        }

        // ================================================================
        //  Default generation
        // ================================================================

        // 兜底飘字：受供者没有配 txt 时使用，随语言变化
        private static string DefaultMeritText
        {
            get { return T("功德 +1", "Merit +1"); }
        }

        // 取该受供者文件夹里随机一个 txt；null 表示用默认文字或不要文字效果，bool 表示是否用了默认文字
        private string ResolveMeritText(out bool isDefaultText)
        {
            string name = _lstDeities != null && _lstDeities.SelectedItem != null
                ? _lstDeities.SelectedItem.ToString()
                : null;
            // 是否「默认文字」必须问数据来源（有没有配 txt），不能拿内容去和 DefaultMeritText 比对：
            // 用户自己写的 txt 内容恰好也是「功德 +1」时，那样会被误判成默认文字。
            return GetDeityResponseTextWithDefault(name, out isDefaultText);
        }

        // 新建受供者时随专属文件夹写入的默认弹出文字
        private static readonly string[] DefaultResponseTexts = { "\u51fa\u91d1", "\u4e0d\u6b6a" };

        // 所有贡品都被删除时自动生成的默认贡品
        private const string DefaultOfferingName = "\u767d\u996d";   // 白饭

        // 默认受供者「自己」：无任何素材时自动生成，形象为纯黑
        private const string DefaultDeityName = "\u81ea\u5df1";              // 自己
        private const string DefaultDeityTitle = "\u6c42\u5df1\u4e0d\u5982\u6c42\u4eba";   // 求己不如求人
        private static readonly string[] DefaultDeityTexts =
        {
            "\u65e0",              // 无
            "\u65e0\u65e0",        // 无无
            "\u65e0\u65e0\u65e0",  // 无无无
        };

        private void EnsureDefaults()
        {
            Directory.CreateDirectory(_deitiesFolder);
            Directory.CreateDirectory(_offeringsFolder);

            if (GetDeityNames().Count == 0)
            {
                // 默认受供者：Assets\Deities\自己\ 内含纯黑形象、头衔与弹出文字。
                // 只有目录和目录内容都不存在时才重建——用户删了图但留着 .meta/.wish 时，
                // 不能把他的头衔和弹出文字重置成默认值。
                string dir = DeityFolder(_deitiesFolder, DefaultDeityName);
                bool defDirHasFiles = Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length > 0;
                if (!defDirHasFiles)
                {
                    Directory.CreateDirectory(dir);
                    CreateSolidColorImage(Path.Combine(dir, DefaultDeityName + ".png"), Color.Black, 512, 512);
                    File.WriteAllText(Path.Combine(dir, DefaultDeityName + ".meta"), DefaultDeityTitle);
                    WriteResponseTexts(dir, DefaultDeityTexts);
                }
            }

            bool hasOfferingImg = Directory.GetFiles(_offeringsFolder)
                .Any(f => ImageExts.Contains(Path.GetExtension(f).ToLowerInvariant()));

            // 所有贡品都被删除时，生成默认贡品「白饭」
            if (!hasOfferingImg)
            {
                string imgPath = Path.Combine(_offeringsFolder, DefaultOfferingName + ".png");
                CreatePlaceholderImage(imgPath, DefaultOfferingName, Color.WhiteSmoke, 128, 128);
            }
        }

        // 为新受供者写入默认弹出文字，使其开箱即用
        private void WriteDefaultResponseTexts(string deityFolder)
        {
            WriteResponseTexts(deityFolder, DefaultResponseTexts);
        }

        private void WriteResponseTexts(string deityFolder, string[] texts)
        {
            for (int i = 0; i < texts.Length; i++)
            {
                string p = Path.Combine(deityFolder, (i + 1) + ".txt");
                if (!File.Exists(p)) File.WriteAllText(p, texts[i]);
            }
        }

        // 纯色图（默认受供者「自己」用纯黑形象）
        private void CreateSolidColorImage(string path, Color color, int w, int h)
        {
            using (var bmp = new Bitmap(w, h))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(color);
                bmp.Save(path, ImageFormat.Png);
            }
        }

        private void CreatePlaceholderImage(string path, string text, Color bgColor, int w, int h)
        {
            using (var bmp = new Bitmap(w, h))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(bgColor);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

                float fontSize = Math.Min(w, h) > 180 ? 36F : 24F;
                using (var font = new Font("Microsoft YaHei", fontSize, FontStyle.Bold, GraphicsUnit.Point))
                using (var brush = new SolidBrush(Color.White))
                {
                    var sz = g.MeasureString(text, font);
                    g.DrawString(text, font, brush,
                        (w - sz.Width) / 2,
                        (h - sz.Height) / 2);
                }

                bmp.Save(path, ImageFormat.Png);
            }
        }

        // ================================================================
        //  File helpers
        // ================================================================

        private string FindImageFile(string folder, string name)
        {
            foreach (var ext in ImageExts)
            {
                string f = Path.Combine(folder, name + ext);
                if (File.Exists(f)) return f;
            }
            return null;
        }

        private string[] GetImageFiles(string folder)
        {
            if (!Directory.Exists(folder)) return new string[0];
            return Directory.GetFiles(folder)
                .Where(f => ImageExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f => Path.GetFileNameWithoutExtension(f))
                .ToArray();
        }

        // ---------------- 受供者：每人一个专属文件夹 ----------------
        // Assets\Deities\<名字>\  内含  <名字>.<图片扩展名>、<名字>.meta、若干 *.txt（上贡时弹出的文字）

        private static string DeityFolder(string deitiesRoot, string name)
        {
            return Path.Combine(deitiesRoot, name);
        }

        // 该受供者文件夹里代表其形象的图片：优先同名文件，否则取第一张图片
        private string FindDeityImage(string name)
        {
            string dir = DeityFolder(_deitiesFolder, name);
            if (!Directory.Exists(dir)) return null;

            foreach (var ext in ImageExts)
            {
                string same = Path.Combine(dir, name + ext);
                if (File.Exists(same)) return same;
            }
            var any = GetImageFiles(dir);
            return any.Length > 0 ? any[0] : null;
        }

        // 迁移只在进程内做一次
        private bool _legacyMigrated;

        private void MigrateLegacyDeityFilesOnce()
        {
            if (_legacyMigrated) return;
            _legacyMigrated = true;
            MigrateLegacyDeityFiles();
        }

        // 把早期"平铺在 Deities 下"的图片与 meta 收进各自专属文件夹，兼容旧素材
        private void MigrateLegacyDeityFiles()
        {
            if (!Directory.Exists(_deitiesFolder)) return;

            foreach (string f in GetImageFiles(_deitiesFolder))
            {
                string name = Path.GetFileNameWithoutExtension(f);
                try
                {
                    string dir = DeityFolder(_deitiesFolder, name);
                    Directory.CreateDirectory(dir);
                    string dest = Path.Combine(dir, Path.GetFileName(f));
                    if (!string.Equals(f, dest, StringComparison.OrdinalIgnoreCase))
                        File.Move(f, dest);

                    // 早期版本把 meta、心愿、槽位记忆都平铺在 Deities 根下，一并收进专属文件夹
                    foreach (string ext in new[] { ".meta", ".wish", ".offerings" })
                    {
                        string src = Path.Combine(_deitiesFolder, name + ext);
                        string dst = Path.Combine(dir, name + ext);
                        if (File.Exists(src) && !string.Equals(src, dst, StringComparison.OrdinalIgnoreCase))
                            File.Move(src, dst);
                    }
                }
                catch { }   // 迁移失败不影响启动
            }

            // 早期平铺在 Deities 根下的 1.txt 没有名字可归属：
            // 只有目录里恰好一个受供者时才敢搬进去，多选会搬错。
            try
            {
                string flatText = Path.Combine(_deitiesFolder, "1.txt");
                if (File.Exists(flatText))
                {
                    string[] dirs = Directory.GetDirectories(_deitiesFolder);
                    if (dirs.Length == 1)
                    {
                        string dst = Path.Combine(dirs[0], "1.txt");
                        if (!File.Exists(dst)) File.Move(flatText, dst);
                    }
                }
            }
            catch { }
        }

        private List<string> GetDeityNames()
        {
            var names = new List<string>();
            if (!Directory.Exists(_deitiesFolder)) return names;

            foreach (string dir in Directory.GetDirectories(_deitiesFolder))
            {
                string name = Path.GetFileName(dir);
                if (FindDeityImage(name) != null)
                    names.Add(name);
            }
            names.Sort(StringComparer.CurrentCulture);
            return names;
        }

        private string GetTitle(string deityName)
        {
            string meta = Path.Combine(DeityFolder(_deitiesFolder, deityName), deityName + ".meta");
            return File.Exists(meta) ? File.ReadAllText(meta).Trim() : "";
        }

        private void SetTitle(string deityName, string title)
        {
            Directory.CreateDirectory(DeityFolder(_deitiesFolder, deityName));
            string meta = Path.Combine(DeityFolder(_deitiesFolder, deityName), deityName + ".meta");
            // 读的时候 GetTitle 会 Trim，写的时候也必须先 Trim，否则首尾空白存进去再读就"对不上"，
            // 出现「没改过也被当成改过」的重复写盘与状态判断错误。
            string text = (title ?? "").Trim();
            if (File.Exists(meta) && string.Equals(File.ReadAllText(meta), text, StringComparison.Ordinal)) return;
            File.WriteAllText(meta, text);
        }

        // 每个受供者的心愿单独存一份：<名字>.wish
        private string GetWish(string deityName)
        {
            string path = Path.Combine(DeityFolder(_deitiesFolder, deityName), deityName + ".wish");
            return File.Exists(path) ? File.ReadAllText(path) : "";
        }

        private void SetWish(string deityName, string wish)
        {
            Directory.CreateDirectory(DeityFolder(_deitiesFolder, deityName));
            string path = Path.Combine(DeityFolder(_deitiesFolder, deityName), deityName + ".wish");
            string text = wish ?? "";
            if (File.Exists(path) && string.Equals(File.ReadAllText(path), text, StringComparison.Ordinal)) return;
            File.WriteAllText(path, text);
        }

        // 每个受供者记住三台贡品位分别摆什么：<名字>.offerings，三行。
        // 返回 null 表示这个受供者还没有记录；缺的行补空串。
        private string[] GetOfferingSlots(string deityName)
        {
            string path = Path.Combine(DeityFolder(_deitiesFolder, deityName), deityName + ".offerings");
            if (!File.Exists(path)) return null;
            try
            {
                string[] lines = File.ReadAllLines(path);
                var slots = new string[3];
                for (int i = 0; i < 3; i++) slots[i] = i < lines.Length ? lines[i] : "";
                return slots;
            }
            catch { return null; }
        }

        private void SetOfferingSlots(string deityName, string[] slots)
        {
            if (slots == null || slots.Length < 3) return;
            Directory.CreateDirectory(DeityFolder(_deitiesFolder, deityName));
            string path = Path.Combine(DeityFolder(_deitiesFolder, deityName), deityName + ".offerings");
            string text = string.Join("\n", slots);
            if (File.Exists(path) && string.Equals(File.ReadAllText(path), text, StringComparison.Ordinal)) return;
            File.WriteAllText(path, text);
        }

        // 取该受供者文件夹里随机一个 txt：null 表示用默认文字或不要文字效果。
        // 高倍速下缓存各受供者的 txt 内容，避免频繁读盘。
        private const int MERIT_CACHE_TTL_MS = 300;

        private string _meritCacheName;
        private string[] _meritCacheTexts;
        private long _meritCacheStamp;

        // 注意：不要给 GetDeityResponseText 加重载——自检脚本用
        // typeof(Form1).GetMethod("GetDeityResponseText", ...) 反射取方法，
        // 有重载时会抛 AmbiguousMatchException 把语言回归整段打崩。
        private string GetDeityResponseText(string deityName)
        {
            bool usedDefault;
            return GetDeityResponseTextWithDefault(deityName, out usedDefault);
        }

        // usedDefault = 这次用的是兜底默认文字（没有文件夹 / 没有 txt / txt 全都读不了）。
        // 返回 null 且 usedDefault=false 表示「用户配了空白 txt，不要飘字效果」。
        private string GetDeityResponseTextWithDefault(string deityName, out bool usedDefault)
        {
            usedDefault = true;
            if (string.IsNullOrEmpty(deityName)) return DefaultMeritText;

            long now = Stopwatch.GetTimestamp();
            bool cacheValid = _meritCacheTexts != null
                && string.Equals(_meritCacheName, deityName, StringComparison.Ordinal)
                && (now - _meritCacheStamp) * 1000.0 / Stopwatch.Frequency < MERIT_CACHE_TTL_MS;
            if (!cacheValid)
            {
                _meritCacheName = deityName;
                _meritCacheTexts = ReadDeityResponseTexts(deityName);
                _meritCacheStamp = now;
            }

            string[] texts = _meritCacheTexts;
            if (texts == null || texts.Length == 0) return DefaultMeritText;   // 没有文件夹或没有 txt
            usedDefault = false;
            string picked = texts[_rnd.Next(texts.Length)];
            // 文件夹里确实配了 txt：以它的内容为准，内容为空就是「无文字效果」
            return string.IsNullOrEmpty(picked) ? null : picked;
        }

        // 返回 null 表示「没有文件夹 / 没有 txt / 所有 txt 都读不了」，返回空数组表示「txt 全为空」
        private string[] ReadDeityResponseTexts(string deityName)
        {
            string dir = DeityFolder(_deitiesFolder, deityName);
            if (!Directory.Exists(dir)) return null;
            try
            {
                var files = Directory.GetFiles(dir, "*.txt");
                if (files.Length == 0) return null;

                // 逐个文件读：某个 txt 被别的程序锁住/损坏时只跳过它。
                // 原来整个循环套一个 try，坏一个文件就 return null，其它能正常读的飘字也一起丢了，
                // 界面会从「用户配的文字」突然退回「功德 +1」。
                var texts = new string[files.Length];
                int ok = 0;
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        texts[ok] = File.ReadAllText(files[i]).Trim();
                        ok++;
                    }
                    catch
                    {
                        // 读不了就跳过这一个文件
                    }
                }
                if (ok == 0) return null;          // 一个都读不了，当成没配 txt
                if (ok != texts.Length) Array.Resize(ref texts, ok);
                return texts;
            }
            catch
            {
                return null;
            }
        }

        // ================================================================
        //  Drag & drop - 拖入文件/文件夹/快捷方式生成受供者
        // ================================================================

        // 拖入生成时的默认飘字。属于素材数据，不随界面语言翻译。
        internal const string DraggedDeityDefaultText = "这次一定过";

        // 上一次拖入导入里真正失败（坏图、取不到图标、写盘失败）的数量与首个名字。
        // 只给 DragDrop 弹提示用；自检脚本直接反射调 Import* 方法，不经过 DragDrop，不受影响。
        private static int _lastImportFailures;
        private static string _lastImportFailureSample;

        private static void ReportImportFailures()
        {
            int failed = _lastImportFailures;
            if (failed <= 0) return;
            string sample = _lastImportFailureSample;
            _lastImportFailures = 0;
            _lastImportFailureSample = null;
            MessageBox.Show(
                string.Format(T("有 {0} 项拖入失败（例如「{1}」）：文件可能已损坏或无法读取。",
                        "{0} item(s) failed to import (e.g. \"{1}\"): the file may be corrupt or unreadable."),
                    failed, sample ?? ""),
                T("拖入失败", "Import failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void PbDeity_DragEnter(object sender, DragEventArgs e)
        {
            e.Effect = e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        private void PbDeity_DragDrop(object sender, DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            ImportDeitiesFromPaths(paths);
            ReportImportFailures();
        }

        // 把一批路径各自变成一个受供者，返回真正新建的数量。
        // 同名受供者已存在时只选中它：不覆盖、不生成「(2)」。
        internal int ImportDeitiesFromPaths(string[] paths)
        {
            if (paths == null || paths.Length == 0) return 0;

            _lastImportFailures = 0;
            _lastImportFailureSample = null;

            int created = 0;
            string last = null;

            foreach (string raw in paths)
            {
                if (string.IsNullOrEmpty(raw)) continue;

                string path = raw;
                try { path = Path.GetFullPath(raw); } catch { }

                string name = SuggestDeityName(path);
                if (string.IsNullOrEmpty(name)) name = UniqueFallbackDeityName();

                string dir = DeityFolder(_deitiesFolder, name);
                if (FindDeityImage(name) != null)
                {
                    last = name;   // 已经有了：选中它，不覆盖
                    continue;
                }

                // 同名目录还在但没有图片：可能是用户删了图、目录里还留着
                // .meta/.wish/1.txt 等数据。只补图片，不能整目录删掉。
                bool dirExisted = Directory.Exists(dir);
                bool madeDir = false;
                try
                {
                    Directory.CreateDirectory(dir);
                    madeDir = !dirExisted;

                    if (!TrySaveDraggedImage(path, dir, name))
                    {
                        // 不是图片（或图片坏了）：取它在资源管理器里显示的样子。
                        // 文件夹在资源管理器里显示的是里面图片拼成的缩略图，不是黄色图标；
                        // 快捷方式先取 .lnk 自身的图标（shell 会用它自定义的 IconLocation，
                        // 例如 Edge 的 PWA 快捷方式指向 msedge_proxy.exe，但显示的是站点图标），
                        // 取不到才回退到目标文件的图标。
                        using (Bitmap icon = CreateShellIconFromPath(path))
                        {
                            if (icon == null) throw new InvalidOperationException("无法提取图标");
                            icon.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
                        }
                    }

                    // 只有全新目录才写默认头衔与弹字；旧目录里的是用户数据，保留
                    if (madeDir)
                    {
                        SetTitle(name, "");
                        File.WriteAllText(Path.Combine(dir, "1.txt"), DraggedDeityDefaultText);
                    }
                    created++;
                    last = name;
                }
                catch
                {
                    // 失败就清掉半成品文件夹，别留下无法显示的空受供者
                    if (madeDir) { try { Directory.Delete(dir, true); } catch { } }
                    _lastImportFailures++;
                    if (_lastImportFailureSample == null) _lastImportFailureSample = name;
                }
            }

            if (last != null)
            {
                LoadDeities();
                int idx = _lstDeities.Items.IndexOf(last);
                if (idx >= 0) _lstDeities.SelectedIndex = idx;
            }
            return created;
        }

        // 图片文件直接复制原图，保住原有清晰度与格式；返回 false 表示要走图标提取
        private bool TrySaveDraggedImage(string path, string dir, string name)
        {
            if (!File.Exists(path)) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (!ImageExts.Contains(ext)) return false;

            // 扩展名像图片不等于文件真能解码：坏图/被截断的图在这里会抛 ArgumentException。
            // 必须当成「不是图片」返回 false 交给后面的图标提取，
            // 否则异常会传到 ImportDeitiesFromPaths 的 catch，整个导入被静默丢弃。
            try
            {
                Image probe = LoadImageUnlocked(path);
                if (probe == null) return false;
                probe.Dispose();
            }
            catch
            {
                return false;
            }

            try
            {
                File.Copy(path, Path.Combine(dir, name + ext), false);
                return true;
            }
            catch
            {
                return false;   // 复制失败（被占用等）同样退回图标提取
            }
        }

        // 取一个路径在资源管理器里显示的样子：文件夹是里面图片拼成的缩略图，
        // 快捷方式优先它自己的图标（shell 会用它的 IconLocation，也就没有小箭头），
        // 其它文件用关联图标。
        private static Bitmap CreateShellIconFromPath(string path)
        {
            try
            {
                Bitmap icon = null;
                if (Directory.Exists(path))
                {
                    icon = ShellThumbnailExtractor.Extract(path);
                    // 缩略图缓存里还没有这张图时，shell 只给一个空文件夹图标；
                    // 改用文件夹里的图片自己拼一张，头像才看得出里面有什么
                    if (icon == null || FolderPreview.IsPlainFolderIcon(icon, path))
                    {
                        if (icon != null) icon.Dispose();
                        icon = FolderPreview.Build(path, 256);
                    }
                }
                if (icon == null) icon = ShellIconExtractor.Extract(path);
                if (icon == null)
                {
                    string iconTarget = ResolveShortcutTarget(path);
                    if (iconTarget != null) icon = ShellIconExtractor.Extract(iconTarget);
                }
                return icon;
            }
            catch
            {
                // 路径解析失败（损坏的快捷方式、无权限目录、里层图片坏掉）时退回「无法提取图标」，
                // 让调用方走正常的失败清理，而不是让异常穿透整个拖入流程。
                return null;
            }
        }

        // ================================================================
        //  贡品区拖入：文件/文件夹/快捷方式/图片 -> 同名贡品
        // ================================================================

        private void OfferingArea_DragEnter(object sender, DragEventArgs e)
        {
            e.Effect = e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        private void PbOfferingSlot_DragDrop(int slotIndex, DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            ImportOfferingsFromPaths(paths, slotIndex);
            ReportImportFailures();
        }

        private void LstOfferings_DragDrop(object sender, DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            ImportOfferingsFromPaths(paths, -1);
            ReportImportFailures();
        }

        // 把一批路径各自变成一个贡品，返回真正新建的数量。
        // slotIndex >= 0 表示把最后成功的那件放进这台贡品位；-1 表示只选中列表。
        // 同名贡品已存在时只选中它：不覆盖、不生成「(2)」。
        internal int ImportOfferingsFromPaths(string[] paths, int slotIndex)
        {
            if (paths == null || paths.Length == 0) return 0;

            _lastImportFailures = 0;
            _lastImportFailureSample = null;

            int created = 0;
            string last = null;

            foreach (string raw in paths)
            {
                if (string.IsNullOrEmpty(raw)) continue;

                string path = raw;
                try { path = Path.GetFullPath(raw); } catch { }

                string name = SuggestDeityName(path);
                if (string.IsNullOrEmpty(name)) name = UniqueFallbackOfferingName();

                if (FindImageFile(_offeringsFolder, name) != null)
                {
                    last = name;   // 已经有了：选中它，不覆盖
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(_offeringsFolder);

                    // 图片直接复制原图；其它取它在资源管理器里的图标存成 png
                    if (!TryCopyOfferingImage(path, _offeringsFolder, name))
                    {
                        using (Bitmap icon = CreateShellIconFromPath(path))
                        {
                            if (icon == null)
                            {
                                // 取不到图标就不留空壳，但要记下来，拖入结束后告诉用户哪一项没进来
                                _lastImportFailures++;
                                if (_lastImportFailureSample == null) _lastImportFailureSample = name;
                                continue;
                            }
                            icon.Save(Path.Combine(_offeringsFolder, name + ".png"), ImageFormat.Png);
                        }
                    }

                    created++;
                    last = name;
                }
                catch
                {
                    // 失败别留下半截文件
                    foreach (string ext in ImageExts)
                    {
                        try { File.Delete(Path.Combine(_offeringsFolder, name + ext)); } catch { }
                    }
                    _lastImportFailures++;
                    if (_lastImportFailureSample == null) _lastImportFailureSample = name;
                }
            }

            if (last != null)
            {
                LoadOfferings();
                RefreshOfferingCombos();
                if (slotIndex >= 0 && slotIndex < 3)
                {
                    int slotIdx = _cmbOfferingSlots[slotIndex].Items.IndexOf(last);
                    if (slotIdx >= 0)
                    {
                        _cmbOfferingSlots[slotIndex].SelectedIndex = slotIdx;
                        OfferingCombo_SelectedIndexChanged(slotIndex);   // 索引没变时事件不触发，补一次
                    }
                }
                int listIdx = _lstOfferings.Items.IndexOf(last);
                if (listIdx >= 0) _lstOfferings.SelectedIndex = listIdx;
            }
            return created;
        }

        // 图片文件直接复制原图；返回 false 表示要走图标提取
        private bool TryCopyOfferingImage(string path, string folder, string name)
        {
            if (!File.Exists(path)) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (!ImageExts.Contains(ext)) return false;

            // 坏图/截断的图这里会抛 ArgumentException，按「不是图片」返回 false 走图标兜底
            try
            {
                Image probe = LoadImageUnlocked(path);
                if (probe == null) return false;
                probe.Dispose();
            }
            catch
            {
                return false;
            }

            try
            {
                File.Copy(path, Path.Combine(folder, name + ext), false);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // 连文件名都拿不到时用「贡品」「贡品 (2)」…
        private string UniqueFallbackOfferingName()
        {
            string baseName = T("贡品", "Offering");
            string candidate = baseName;
            for (int n = 2; FindImageFile(_offeringsFolder, candidate) != null; n++)
            {
                candidate = baseName + " (" + n + ")";
            }
            return candidate;
        }

        // 名字取文件/文件夹名去掉扩展名；非法字符换成下划线，过长的截断。
        // 有些快捷方式名字整串都是不可见字符（UWP/封装工具生成的空白名 .lnk），
        // Trim 后为空，这时退回它指向的目标文件名，别让拖入静默失败。
        private static string SuggestDeityName(string path)
        {
            string trimmed = path.TrimEnd('\\', '/');
            string name = Directory.Exists(trimmed)
                ? Path.GetFileName(trimmed)
                : Path.GetFileNameWithoutExtension(trimmed);
            if (string.IsNullOrEmpty(name)) name = Path.GetFileName(trimmed);

            name = CleanDeityName(name);
            if (string.IsNullOrEmpty(name)) name = CleanDeityName(ShortcutTargetFileName(trimmed));
            return string.IsNullOrEmpty(name) ? null : name;
        }

        // 名字里不能出现的字符换成下划线、去掉首尾空白和末尾的点、限制长度
        private static string CleanDeityName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim();
            if (name.Length > 60) name = name.Substring(0, 60);
            name = name.TrimEnd(' ', '.');   // 先截断再去尾点，否则截断后可能又以点结尾
            if (name.Length == 0) return null;
            if (IsReservedDeviceName(name)) name += "_";   // CON、NUL、COM1 这些不能当名字
            return name;
        }

        // Windows 保留设备名（不区分大小写，带扩展名同样保留）不能做文件/目录名
        private static bool IsReservedDeviceName(string name)
        {
            string bare = Path.GetFileNameWithoutExtension(name).ToUpperInvariant();
            switch (bare)
            {
                case "CON": case "PRN": case "AUX": case "NUL":
                case "COM1": case "COM2": case "COM3": case "COM4": case "COM5":
                case "COM6": case "COM7": case "COM8": case "COM9":
                case "LPT1": case "LPT2": case "LPT3": case "LPT4": case "LPT5":
                case "LPT6": case "LPT7": case "LPT8": case "LPT9":
                    return true;
            }
            return false;
        }

        // 空白名 .lnk 的兜底名字：取它真正指向的文件名（如 WeChat.exe → WeChat）
        private static string ShortcutTargetFileName(string path)
        {
            if (!string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase)) return null;
            string target = ReadShortcutTargetParsingPath(path);
            if (string.IsNullOrEmpty(target)) return null;
            string name = Path.GetFileNameWithoutExtension(target.TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(name) ? null : name;
        }

        // 用 shell 自己的解析结果拿 lnk 目标：WScript.Shell 对这类空白名快捷方式
        // 的 TargetPath 是空串，但 System.Link.TargetParsingPath 仍能拿到目标。
        private static string ReadShortcutTargetParsingPath(string path)
        {
            object shell = null, ns = null, item = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType == null) return null;

                shell = Activator.CreateInstance(shellType);
                ns = shellType.InvokeMember("Namespace", BindingFlags.InvokeMethod, null, shell,
                    new object[] { Path.GetDirectoryName(path) });
                if (ns == null) return null;

                item = ns.GetType().InvokeMember("ParseName", BindingFlags.InvokeMethod, null, ns,
                    new object[] { Path.GetFileName(path) });
                if (item == null) return null;

                object value = item.GetType().InvokeMember("ExtendedProperty", BindingFlags.InvokeMethod, null, item,
                    new object[] { "System.Link.TargetParsingPath" });
                return value as string;
            }
            catch
            {
                return null;
            }
            finally
            {
                ReleaseCom(ns);
                ReleaseCom(item);
                ReleaseCom(shell);
            }
        }

        private static void ReleaseCom(object o)
        {
            if (o == null || !Marshal.IsComObject(o)) return;
            try { Marshal.ReleaseComObject(o); } catch { }
        }

        // 连文件名都拿不到时（目标也不可解析）用「快捷方式」「快捷方式 (2)」…
        // 每个拖入仍然各生成一个受供者，不互相覆盖
        private string UniqueFallbackDeityName()
        {
            string baseName = T("快捷方式", "Shortcut");
            string candidate = baseName;
            for (int n = 2; Directory.Exists(DeityFolder(_deitiesFolder, candidate))
                || FindDeityImage(candidate) != null; n++)
            {
                candidate = baseName + " (" + n + ")";
            }
            return candidate;
        }

        // .lnk 指向的目标：拿到目标路径后取目标的图标，避免快捷方式的小箭头
        private static string ResolveShortcutTarget(string path)
        {
            if (!string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase)) return null;
            object shell = null, shortcut = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return null;

                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod,
                    null, shell, new object[] { path });
                string target = shortcut.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty,
                    null, shortcut, null) as string;
                if (string.IsNullOrEmpty(target)) return null;
                return File.Exists(target) || Directory.Exists(target) ? target : null;
            }
            catch
            {
                return null;   // 解析不了就退回快捷方式自身的图标
            }
            finally
            {
                ReleaseCom(shortcut);
                ReleaseCom(shell);
            }
        }

        // 右键头像：编辑该受供者目录下的飘字文件（*.txt，每个文件一条候选文字）
        internal ContextMenuStrip BuildDeityMenu()
        {
            var menu = new ContextMenuStrip();
            string name = CurrentDeityName();
            var edit = new ToolStripMenuItem(T("编辑飘字…", "Edit popping texts…"));
            edit.Enabled = !string.IsNullOrEmpty(name);
            edit.Click += (s, e) => EditDeityTexts();
            menu.Items.Add(edit);

            var open = new ToolStripMenuItem(T("打开受供者文件夹", "Open deity folder"));
            open.Enabled = !string.IsNullOrEmpty(name);
            open.Click += (s, e) => OpenDeityTextFolder();
            menu.Items.Add(open);

            var cutout = new ToolStripMenuItem(T("自动抠图（去白/黑底）", "Auto cutout (remove white/black background)"));
            cutout.Enabled = !string.IsNullOrEmpty(name) && FindDeityImage(name) != null;
            string cutoutName = name;
            cutout.Click += (s, e) => RunDeityAutoCutout(cutoutName);
            menu.Items.Add(cutout);
            return menu;
        }

        private void PbDeity_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || _pbDeity == null) return;
            BuildDeityMenu().Show(_pbDeity, e.Location);
        }

        // 打开飘字编辑窗口：直接改 txt 内容，不经过系统资源管理器
        private void EditDeityTexts()
        {
            string name = CurrentDeityName();
            if (string.IsNullOrEmpty(name)) return;

            string dir = DeityFolder(_deitiesFolder, name);
            if (!Directory.Exists(dir))
            {
                MessageBox.Show(string.Format(T("找不到受供者文件夹：{0}", "Deity folder not found: {0}"), dir),
                    T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (var dlg = new DeityTextEditorForm(dir, name))
            {
                dlg.ShowDialog(this);
            }
        }

        // 打开受供者文件夹：交给系统资源管理器；失败时提示可改用“编辑飘字…”
        private void OpenDeityTextFolder()
        {
            string name = CurrentDeityName();
            if (string.IsNullOrEmpty(name)) return;

            string dir = DeityFolder(_deitiesFolder, name);
            if (!Directory.Exists(dir))
            {
                MessageBox.Show(string.Format(T("找不到受供者文件夹：{0}", "Deity folder not found: {0}"), dir),
                    T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex)
            {
                WriteLog("打开飘字文件夹失败: " + dir + " | " + ex.Message);
                MessageBox.Show(string.Format(
                    T("打开文件夹失败：{0}\n\n可以改用右键菜单里的“编辑飘字…”。",
                      "Failed to open folder: {0}\n\nTry “Edit popping texts…” in the context menu instead."),
                    ex.Message),
                    T("错误", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // 飘字编辑窗口：左侧列出目录下的 *.txt，右侧改内容，保存写回。
        // 不新起 explorer.exe，也不走 Shell COM，避开 0xc0000142 / COM 卡死。
        private sealed class DeityTextEditorForm : Form
        {
            private readonly string _dir;
            private readonly ListBox _list;
            private readonly TextBox _editor;
            private readonly Label _hint;
            private string _current;
            private string _loadedText;
            // ReloadFiles 重建列表时会连续触发 SelectedIndexChanged，
            // 那期间必须禁止「把编辑框内容写回上一个文件」的自动保存逻辑。
            private bool _suppressCommit;
            // 保存失败后要把列表选中项拨回旧文件；这次赋值引起的 LoadSelected 必须跳过，
            // 否则会用磁盘上的旧内容覆盖编辑框里尚未保存的修改。
            private bool _revertingSelection;

            internal DeityTextEditorForm(string dir, string name)
            {
                _dir = dir;
                Text = T("编辑飘字 - ", "Edit popping texts - ") + name;
                ClientSize = new Size(620, 420);
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.Sizable;
                MaximizeBox = true;
                MinimizeBox = false;
                ShowInTaskbar = false;
                Font = new Font("Microsoft YaHei UI", 9F);

                var lblFiles = new Label
                {
                    Text = T("飘字文件", "Text files"),
                    Location = new Point(12, 10),
                    Size = new Size(170, 20)
                };
                _list = new ListBox
                {
                    Location = new Point(12, 32),
                    Size = new Size(170, 310),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom,
                    IntegralHeight = false
                };
                _list.SelectedIndexChanged += (s, e) => LoadSelected();

                var lblText = new Label
                {
                    Text = T("内容（一行一条，留空则不飘字）", "Content (one line each; empty = no popping text)"),
                    Location = new Point(194, 10),
                    Size = new Size(414, 20)
                };
                _editor = new TextBox
                {
                    Multiline = true,
                    ScrollBars = ScrollBars.Vertical,
                    AcceptsReturn = true,
                    Location = new Point(194, 32),
                    Size = new Size(414, 278),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
                };
                _hint = new Label
                {
                    Location = new Point(194, 316),
                    Size = new Size(414, 26),
                    Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
                    ForeColor = Color.Gray,
                    AutoEllipsis = true,
                    Text = dir
                };

                Controls.Add(lblFiles);
                Controls.Add(_list);
                Controls.Add(lblText);
                Controls.Add(_editor);
                Controls.Add(_hint);

                AddButton(T("新建", "New"), 194, delegate { NewFile(); });
                AddButton(T("删除", "Delete"), 282, delegate { DeleteFile(); });
                AddButton(T("保存", "Save"), 370, delegate { SaveCurrent(); });
                AddButton(T("关闭", "Close"), 458, delegate { Close(); });

                FormClosing += (s, e) => { if (!CommitPending()) e.Cancel = true; };
                ReloadFiles(null);
            }

            private void AddButton(string text, int x, EventHandler onClick)
            {
                var btn = new Button
                {
                    Text = text,
                    Location = new Point(x, ClientSize.Height - 40),
                    Size = new Size(80, 28),
                    Anchor = AnchorStyles.Left | AnchorStyles.Bottom
                };
                btn.Click += onClick;
                Controls.Add(btn);
            }

            private static int CompareTextFiles(string a, string b)
            {
                int na, nb;
                if (int.TryParse(Path.GetFileNameWithoutExtension(a), out na)
                    && int.TryParse(Path.GetFileNameWithoutExtension(b), out nb))
                {
                    return na.CompareTo(nb);
                }
                return string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
            }

            private void ReloadFiles(string selectPath)
            {
                // Items.Clear/SelectedIndex 变化都会同步触发 SelectedIndexChanged→LoadSelected，
                // 这里先关掉自动提交，避免把正在编辑的旧文件内容误写到新选中的文件上。
                _suppressCommit = true;
                try
                {
                    string[] files;
                    try
                    {
                        files = Directory.GetFiles(_dir, "*.txt");
                    }
                    catch
                    {
                        files = new string[0];
                    }
                    Array.Sort(files, CompareTextFiles);

                    _list.BeginUpdate();
                    _list.Items.Clear();
                    foreach (string f in files) _list.Items.Add(Path.GetFileName(f));
                    _list.EndUpdate();

                    int index = -1;
                    if (selectPath != null)
                    {
                        for (int i = 0; i < files.Length; i++)
                        {
                            if (string.Equals(files[i], selectPath, StringComparison.OrdinalIgnoreCase))
                            {
                                index = i;
                                break;
                            }
                        }
                    }
                    if (index < 0 && files.Length > 0) index = 0;
                    _list.SelectedIndex = index;
                    if (index < 0)
                    {
                        _current = null;
                        _loadedText = "";
                        _editor.Text = "";
                        _editor.Enabled = false;
                    }
                }
                finally
                {
                    _suppressCommit = false;
                }
            }

            private void LoadSelected()
            {
                if (_revertingSelection) return;   // 仅用于保存失败后的选中项回退，不能重读磁盘覆盖编辑框
                // 切换前先把当前文件改到一半的内容写回去（ReloadFiles 期间已被抑制）
                if (!CommitPending())
                {
                    // 保存失败：别切文件，否则编辑框里的内容会被下一个文件覆盖
                    int back = _current == null ? -1 : _list.Items.IndexOf(Path.GetFileName(_current));
                    if (back >= 0 && back != _list.SelectedIndex)
                    {
                        _suppressCommit = true;
                        _revertingSelection = true;
                        try { _list.SelectedIndex = back; }
                        finally { _revertingSelection = false; _suppressCommit = false; }
                    }
                    return;
                }

                int index = _list.SelectedIndex;
                if (index < 0)
                {
                    _current = null;
                    _loadedText = "";
                    _editor.Text = "";
                    _editor.Enabled = false;
                    return;
                }

                string file = Path.Combine(_dir, _list.Items[index].ToString());
                _current = file;
                _editor.Enabled = true;
                try
                {
                    _editor.Text = File.Exists(file) ? File.ReadAllText(file) : "";
                }
                catch
                {
                    _editor.Text = "";
                }
                _loadedText = _editor.Text;
            }

            private void SaveCurrent()
            {
                if (_current == null) return;
                try
                {
                    File.WriteAllText(_current, _editor.Text, new UTF8Encoding(false));
                    _loadedText = _editor.Text;
                    _hint.Text = T("已保存：", "Saved: ") + _current;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, T("保存失败", "Save failed"),
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }

            // 把编辑框里尚未保存的改动写回 _current。切换文件/新建/关闭前都要先调一次，
            // 否则改了 1.txt 直接点 2.txt，1.txt 的修改就被 LoadSelected 直接覆盖丢掉了。
            private bool CommitPending()
            {
                if (_suppressCommit || _current == null) return true;
                if (string.Equals(_editor.Text, _loadedText, StringComparison.Ordinal)) return true;
                try
                {
                    File.WriteAllText(_current, _editor.Text, new UTF8Encoding(false));
                    _loadedText = _editor.Text;
                    return true;
                }
                catch (Exception ex)
                {
                    // 以前这里静默吞掉，只看得到「切过去内容没了」。现在提示出来，
                    // 关闭窗口时也会因此取消关闭，给用户补救机会。
                    MessageBox.Show(this, string.Format(T("保存「{0}」失败：{1}\n修改还在编辑框里，请重试或复制备份。",
                            "Failed to save \"{0}\": {1}\nYour edits are still in the editor; retry or copy them out."),
                            Path.GetFileName(_current), ex.Message),
                        T("保存失败", "Save failed"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
            }

            private void NewFile()
            {
                if (!CommitPending()) return;   // 新建会切走当前文件，保存失败就别切

                int n = 1;
                while (File.Exists(Path.Combine(_dir, n + ".txt"))) n++;
                string path = Path.Combine(_dir, n + ".txt");
                try
                {
                    File.WriteAllText(path, "", new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, T("新建失败", "New file failed"),
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                ReloadFiles(path);
                _editor.Focus();
            }

            private void DeleteFile()
            {
                if (_current == null) return;
                if (MessageBox.Show(this, string.Format(T("确定删除 {0}？", "Delete {0}?"),
                        Path.GetFileName(_current)),
                    T("删除飘字文件", "Delete text file"), MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    return;
                }

                try
                {
                    File.Delete(_current);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, T("删除失败", "Delete failed"),
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                _current = null;
                ReloadFiles(null);
            }
        }

        // 取 Windows 资源管理器里显示的真实图标（256px 优先，逐级回退）。
        // 不按扩展名套预设：文件夹、exe、无扩展名文件都交给 shell 决定。
        private static class ShellIconExtractor
        {
            private const uint SHGFI_ICON = 0x000000100;
            private const uint SHGFI_LARGEICON = 0x000000000;
            private const uint SHGFI_SYSICONINDEX = 0x000004000;
            private const int SHIL_EXTRALARGE = 0x2;
            private const int SHIL_JUMBO = 0x4;
            private const int ILD_TRANSPARENT = 0x00000001;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            private struct SHFILEINFO
            {
                public IntPtr hIcon;
                public int iIcon;
                public uint dwAttributes;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
                public string szDisplayName;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
                public string szTypeName;
            }

            [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
            private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
                ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
            private static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppv);

            [DllImport("user32.dll")]
            private static extern bool DestroyIcon(IntPtr hIcon);

            // IImageList 的前 7 个方法用不到，但仍要占住 vtable 槽位，GetIcon 才会落在第 8 个
            [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"),
             InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            private interface IImageList
            {
                [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
                [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, ref int pi);
                [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
                [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
                [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
                [PreserveSig] int Draw(IntPtr internal1, int i, IntPtr hdc, int x, int y, int cx, int cy, int x0, int y0, int fStyle);
                [PreserveSig] int Remove(int i);
                [PreserveSig] int GetIcon(int i, int flags, out IntPtr picon);
            }

            // 返回调用方负责 Dispose 的位图；取不到返回 null
            internal static Bitmap Extract(string path)
            {
                if (string.IsNullOrEmpty(path)) return null;
                Bitmap bmp = FromImageList(path) ?? FromLargeIcon(path) ?? FromAssociatedIcon(path);
                return NormalizeIcon(bmp);
            }

            // 没有 256px 资源的旧 exe，shell 会把 32px 图标画在 256 画布的左上角，
            // 直接存下来头像里就是一块贴边的小图。这里裁掉透明边、等比放大、居中。
            // 本来就用满画布的图标（内容占比 >= 60%）原样返回。
            private static Bitmap NormalizeIcon(Bitmap src)
            {
                if (src == null) return null;
                try
                {
                    int minX = src.Width, minY = src.Height, maxX = -1, maxY = -1;
                    for (int y = 0; y < src.Height; y++)
                    {
                        for (int x = 0; x < src.Width; x++)
                        {
                            if (src.GetPixel(x, y).A <= 8) continue;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                    if (maxX < 0) { src.Dispose(); return null; }   // 全透明：当没取到

                    int w = maxX - minX + 1;
                    int h = maxY - minY + 1;
                    if (w >= src.Width * 0.6 && h >= src.Height * 0.6) return src;

                    var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.Clear(Color.Transparent);
                        float scale = Math.Min((float)src.Width / w, (float)src.Height / h);
                        int nw = Math.Max(1, (int)Math.Round(w * scale));
                        int nh = Math.Max(1, (int)Math.Round(h * scale));
                        g.DrawImage(src, new Rectangle((src.Width - nw) / 2, (src.Height - nh) / 2, nw, nh),
                            new Rectangle(minX, minY, w, h), GraphicsUnit.Pixel);
                    }
                    src.Dispose();
                    return dst;
                }
                catch
                {
                    return src;
                }
            }

            private static Bitmap FromImageList(string path)
            {
                try
                {
                    var info = new SHFILEINFO();
                    uint size = (uint)Marshal.SizeOf(typeof(SHFILEINFO));
                    if (SHGetFileInfo(path, 0, ref info, size, SHGFI_SYSICONINDEX) == IntPtr.Zero)
                        return null;

                    Guid iid = typeof(IImageList).GUID;
                    IntPtr listPtr;
                    if (SHGetImageList(SHIL_JUMBO, ref iid, out listPtr) != 0 || listPtr == IntPtr.Zero)
                    {
                        if (SHGetImageList(SHIL_EXTRALARGE, ref iid, out listPtr) != 0 || listPtr == IntPtr.Zero)
                            return null;
                    }

                    var list = (IImageList)Marshal.GetObjectForIUnknown(listPtr);
                    try
                    {
                        IntPtr hIcon;
                        if (list.GetIcon(info.iIcon, ILD_TRANSPARENT, out hIcon) != 0 || hIcon == IntPtr.Zero)
                            return null;
                        try
                        {
                            using (var ico = Icon.FromHandle(hIcon))
                                return ico.ToBitmap();
                        }
                        finally { DestroyIcon(hIcon); }
                    }
                    finally { Marshal.ReleaseComObject(list); }
                }
                catch
                {
                    return null;
                }
            }

            private static Bitmap FromLargeIcon(string path)
            {
                try
                {
                    var info = new SHFILEINFO();
                    uint size = (uint)Marshal.SizeOf(typeof(SHFILEINFO));
                    if (SHGetFileInfo(path, 0, ref info, size, SHGFI_ICON | SHGFI_LARGEICON) == IntPtr.Zero
                        || info.hIcon == IntPtr.Zero)
                        return null;
                    try
                    {
                        using (var ico = Icon.FromHandle(info.hIcon))
                            return ico.ToBitmap();
                    }
                    finally { DestroyIcon(info.hIcon); }
                }
                catch
                {
                    return null;
                }
            }

            private static Bitmap FromAssociatedIcon(string path)
            {
                try
                {
                    using (var ico = Icon.ExtractAssociatedIcon(path))
                        return ico == null ? null : ico.ToBitmap();
                }
                catch
                {
                    return null;
                }
            }
        }

        // ================================================================
        //  Shell 缩略图（与资源管理器显示一致）
        //  文件夹在桌面/资源管理器里显示的是里面图片拼成的缩略图，而不是黄色图标；
        //  这里用 IShellItemImageFactory 取同一张缩略图。没有缩略图时返回 null，
        //  调用方再回退到普通的 shell 图标。
        // ================================================================
        private static class ShellThumbnailExtractor
        {
            private const int SIIGBF_BIGGERSIZEOK = 0x01;
            private const int SIIGBF_THUMBNAILONLY = 0x08;

            [StructLayout(LayoutKind.Sequential)]
            private struct SIZE { public int cx; public int cy; }

            [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),
             InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            private interface IShellItemImageFactory
            {
                [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
            }

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
            private static extern int SHCreateItemFromParsingName(
                [MarshalAs(UnmanagedType.LPWStr)] string pszPath, IntPtr pbc,
                ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);

            [DllImport("gdi32.dll")]
            private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, ref BITMAP lpvObject);
            [DllImport("gdi32.dll")]
            private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines,
                IntPtr lpvBits, ref BITMAPINFO lpbi, uint uUsage);
            [DllImport("gdi32.dll")]
            private static extern bool DeleteObject(IntPtr hObject);
            [DllImport("gdi32.dll")]
            private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
            [DllImport("gdi32.dll")]
            private static extern bool DeleteDC(IntPtr hdc);

            [StructLayout(LayoutKind.Sequential)]
            private struct BITMAP
            {
                public int bmType, bmWidth, bmHeight, bmWidthBytes;
                public ushort bmPlanes, bmBitsPixel;
                public IntPtr bmBits;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct BITMAPINFOHEADER
            {
                public int biSize, biWidth, biHeight;
                public ushort biPlanes, biBitCount;
                public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct BITMAPINFO
            {
                public BITMAPINFOHEADER bmiHeader;
                public int bmiColors;
            }

            // 返回调用方负责 Dispose 的位图；没有缩略图返回 null
            internal static Bitmap Extract(string path)
            {
                if (string.IsNullOrEmpty(path)) return null;
                object factoryObj = null;
                IntPtr hbmp = IntPtr.Zero;
                try
                {
                    Guid iid = typeof(IShellItemImageFactory).GUID;
                    if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factoryObj) != 0) return null;
                    var factory = factoryObj as IShellItemImageFactory;
                    if (factory == null) return null;

                    int flags = SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK;
                    if (factory.GetImage(new SIZE { cx = 256, cy = 256 }, flags, out hbmp) != 0) return null;
                    return hbmp == IntPtr.Zero ? null : FromHBitmap(hbmp);
                }
                catch
                {
                    return null;
                }
                finally
                {
                    if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
                    if (factoryObj != null)
                    {
                        try { Marshal.ReleaseComObject(factoryObj); } catch { }
                    }
                }
            }

            // HBITMAP -> 32bpp 位图；缩略图没有 alpha 通道时（全 0）按不透明处理
            private static Bitmap FromHBitmap(IntPtr hbmp)
            {
                var bm = new BITMAP();
                if (GetObject(hbmp, Marshal.SizeOf(typeof(BITMAP)), ref bm) == 0) return null;
                int w = Math.Abs(bm.bmWidth);
                int h = Math.Abs(bm.bmHeight);
                if (w <= 0 || h <= 0) return null;

                int stride = w * 4;
                var info = new BITMAPINFO();
                info.bmiHeader.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                info.bmiHeader.biWidth = w;
                info.bmiHeader.biHeight = -h;   // 负数表示自上而下
                info.bmiHeader.biPlanes = 1;
                info.bmiHeader.biBitCount = 32;
                info.bmiHeader.biCompression = 0;

                IntPtr buf = Marshal.AllocHGlobal(stride * h);
                IntPtr hdc = CreateCompatibleDC(IntPtr.Zero);
                try
                {
                    if (GetDIBits(hdc, hbmp, 0, (uint)h, buf, ref info, 0) == 0) return null;

                    var data = new byte[stride * h];
                    Marshal.Copy(buf, data, 0, data.Length);

                    bool anyAlpha = false;
                    for (int i = 3; i < data.Length; i += 4)
                    {
                        if (data[i] != 0) { anyAlpha = true; break; }
                    }
                    if (!anyAlpha)
                    {
                        for (int i = 3; i < data.Length; i += 4) data[i] = 255;
                    }

                    var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                    BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try { Marshal.Copy(data, 0, bd.Scan0, data.Length); }
                    finally { bmp.UnlockBits(bd); }
                    return bmp;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                    if (hdc != IntPtr.Zero) DeleteDC(hdc);
                }
            }
        }

        // 文件夹里图片拼成的缩略图。shell 的文件夹缩略图缓存还没生成时（刚拖进来的
        // 新文件夹很常见），IShellItemImageFactory 只会返回一个空文件夹图标；
        // 这时自己拼一张，格子划分与资源管理器一致：
        // 1 张铺满、2 张左右平分、3 张左边一张大 + 右边上下两张、4 张 2x2。
        private static class FolderPreview
        {
            internal static Bitmap Build(string folder, int size)
            {
                string[] files = PickImages(folder, 4);
                if (files.Length == 0) return null;

                Rectangle[] rects = Layout(files.Length, size);
                var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.White);
                    for (int i = 0; i < files.Length; i++)
                    {
                        // 单张图坏掉/被占用时只跳过这一格。原来异常会从 using 里抛出去，
                        // 既让整个文件夹缩略图生成失败，又没有释放 bmp。
                        try
                        {
                            using (Image img = LoadImageUnlocked(files[i]))
                            {
                                if (img != null) DrawFilled(g, img, rects[i]);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                return bmp;
            }

            // shell 返回的是不是「空文件夹图标」：和普通图标几乎一模一样，说明缓存里
            // 没有真正的缩略图，得自己拼
            internal static bool IsPlainFolderIcon(Bitmap thumb, string path)
            {
                Bitmap plain = null;
                try
                {
                    plain = ShellIconExtractor.Extract(path);
                    if (plain == null || thumb.Width != plain.Width || thumb.Height != plain.Height) return false;

                    int diff = 0, total = 0;
                    for (int y = 0; y < thumb.Height; y += 8)
                    {
                        for (int x = 0; x < thumb.Width; x += 8)
                        {
                            Color a = thumb.GetPixel(x, y);
                            Color b = plain.GetPixel(x, y);
                            if (Math.Abs(a.A - b.A) + Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 30) diff++;
                            total++;
                        }
                    }
                    return total > 0 && diff <= total / 100;
                }
                catch
                {
                    return false;
                }
                finally
                {
                    if (plain != null) plain.Dispose();
                }
            }

            // 文件夹里最多取 4 张图片，按资源管理器一样的自然顺序排
            private static string[] PickImages(string folder, int max)
            {
                var list = new List<string>();
                try
                {
                    foreach (string f in Directory.GetFiles(folder))
                    {
                        if (Array.IndexOf(ImageExts, Path.GetExtension(f).ToLowerInvariant()) < 0) continue;
                        list.Add(f);
                    }
                }
                catch { }
                list.Sort(NaturalCompare);
                if (list.Count > max) list.RemoveRange(max, list.Count - max);
                return list.ToArray();
            }

            private static int NaturalCompare(string a, string b)
            {
                try { return StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b)); }
                catch { return string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase); }
            }

            [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
            private static extern int StrCmpLogicalW(string x, string y);

            private static Rectangle[] Layout(int count, int size)
            {
                int half = size / 2;
                Rectangle[] cells;
                if (count == 1)
                {
                    cells = new[] { new Rectangle(0, 0, size, size) };
                }
                else if (count == 2)
                {
                    cells = new[]
                    {
                        new Rectangle(0, 0, half, size),
                        new Rectangle(half, 0, size - half, size)
                    };
                }
                else if (count == 3)
                {
                    cells = new[]
                    {
                        new Rectangle(0, 0, half, size),
                        new Rectangle(half, 0, size - half, half),
                        new Rectangle(half, half, size - half, size - half)
                    };
                }
                else
                {
                    cells = new[]
                    {
                        new Rectangle(0, 0, half, half),
                        new Rectangle(half, 0, size - half, half),
                        new Rectangle(0, half, half, size - half),
                        new Rectangle(half, half, size - half, size - half)
                    };
                }

                // 拼贴之间留 1px 白缝（单张图不留）
                if (count == 1) return cells;
                for (int i = 0; i < cells.Length; i++)
                    cells[i] = Rectangle.Inflate(cells[i], -1, -1);
                return cells;
            }

            // 与资源管理器一致：等比缩放铺满格子，多出来的部分居中裁掉
            private static void DrawFilled(Graphics g, Image img, Rectangle cell)
            {
                if (cell.Width <= 0 || cell.Height <= 0) return;
                float scale = Math.Max((float)cell.Width / img.Width, (float)cell.Height / img.Height);
                int w = Math.Max(1, (int)Math.Round(img.Width * scale));
                int h = Math.Max(1, (int)Math.Round(img.Height * scale));
                var dest = new Rectangle(cell.X + (cell.Width - w) / 2, cell.Y + (cell.Height - h) / 2, w, h);
                GraphicsState state = g.Save();
                g.SetClip(cell);
                g.DrawImage(img, dest);
                g.Restore(state);
            }
        }

        // ================================================================
        //  Offering log - 上贡日志
        //  写到 Assets\logs\incense.log，每次上贡追加一行，自动切分旧日志
        // ================================================================

        private const long LOG_MAX_BYTES = 512 * 1024;

        private void StartIncenseLog()
        {
            _logFile = Path.Combine(_logFolder, "incense.log");
            WriteLog(T("会话开始", "Session started"));
        }

        // 追加一行；出错就静默关闭日志
        private bool _logFolderReady;
        private long _logBytes = -1;

        private void WriteLog(string message)
        {
            if (string.IsNullOrEmpty(_logFile) || _logFailures >= 20) return;
            try
            {
                if (!_logFolderReady)
                {
                    Directory.CreateDirectory(_logFolder);
                    _logFolderReady = true;
                }

                // 首次写入时读取真实长度，之后按追加字节数自行累加
                if (_logBytes < 0)
                    _logBytes = File.Exists(_logFile) ? new FileInfo(_logFile).Length : 0;

                if (_logBytes > LOG_MAX_BYTES)
                {
                    RotateLog();
                    _logBytes = 0;
                }

                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + "\r\n";
                File.AppendAllText(_logFile, line, new System.Text.UTF8Encoding(false));
                _logBytes += System.Text.Encoding.UTF8.GetByteCount(line);
                _logFailures = 0;   // 写成功就清零，磁盘恢复后日志能继续记
            }
            catch
            {
                // 偶尔失败（文件被占用、磁盘满）不该永久关闭日志，
                // 连续失败 20 次才放弃，避免每次上贡都抛异常拖慢界面
                _logFailures++;
            }
        }

        // 切分：incense.log -> incense.1.log（只保留一代，避免无限增长）
        private void RotateLog()
        {
            try
            {
                string bak = Path.Combine(_logFolder, "incense.1.log");
                if (File.Exists(bak)) File.Delete(bak);
                if (File.Exists(_logFile)) File.Move(_logFile, bak);
            }
            catch
            {
                // 备份失败（文件被占用等）就清空当前日志，至少让它还能继续写
                try { File.WriteAllText(_logFile, "", new System.Text.UTF8Encoding(false)); } catch { }
            }
        }

        // 记录一次上贡
        private void LogIncense(string deityName, string text, string mode, bool defaultText)
        {
            _incenseCount++;
            // mode 是内部标识，日志里换成界面语言
            string modeText = mode == AutoIncenseMode ? T("自动", "auto") : T("手动", "manual");
            WriteLog(string.Format(T("#{0}  [{1}]  受供者={2}  文字={3}{4}",
                    "#{0}  [{1}]  deity={2}  text={3}{4}"),
                _incenseCount, modeText,
                string.IsNullOrEmpty(deityName) ? T("<未选择>", "<none>") : deityName,
                string.IsNullOrEmpty(text) ? T("<无>", "<empty>") : text,
                defaultText ? T("（默认文字）", " (default)") : ""));
        }


        // 保持选中项时不重复触发 SelectedIndexChanged
        private bool _suppressListEvents;
        // 回填输入框期间不写盘
        private bool _syncingDeityFields;
        // 还原贡品位期间不写盘，避免把别的受供者的配置覆盖过来
        private bool _restoringOfferingSlots;
        // 现在这三台贡品位属于谁（切换前用它把旧值落盘）
        private string _offeringSlotsDeity;

        private void LoadDeities()
        {
            _currentDeityFile = null;
            MigrateLegacyDeityFilesOnce();   // 兼容早期平铺素材：仅在首次加载时收进专属文件夹
            _suppressListEvents = true;
            try
            {
                _lstDeities.Items.Clear();
                foreach (string name in GetDeityNames())
                    _lstDeities.Items.Add(name);
            }
            finally
            {
                _suppressListEvents = false;
            }

            // 先退到 -1 再选，确保首项也会触发加载
            if (_lstDeities.Items.Count > 0)
            {
                _lstDeities.SelectedIndex = -1;
                _lstDeities.SelectedIndex = 0;
            }
            else
            {
                _lstDeities.SelectedIndex = -1;
            }
        }

        private void LoadOfferings()
        {
            _currentOfferingFile = null;
            _suppressListEvents = true;
            try
            {
                _lstOfferings.Items.Clear();
                foreach (string f in GetImageFiles(_offeringsFolder))
                    _lstOfferings.Items.Add(Path.GetFileNameWithoutExtension(f));
            }
            finally
            {
                _suppressListEvents = false;
            }
        }

        private void InitOfferingSlots()
        {
            var names = GetImageFiles(_offeringsFolder)
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .ToArray();

            _restoringOfferingSlots = true;   // 填默认值不算用户改配置
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    _cmbOfferingSlots[i].Items.Clear();
                    _cmbOfferingSlots[i].Items.AddRange(names);

                    if (i < names.Length)
                        _cmbOfferingSlots[i].SelectedIndex = i;
                    else if (names.Length > 0)
                        _cmbOfferingSlots[i].SelectedIndex = 0;
                }
            }
            finally
            {
                _restoringOfferingSlots = false;
            }

            // 构造时 LoadDeities 先跑，那时下拉框还是空的；这里填好之后补一次还原
            string current = CurrentDeityName();
            if (current != null)
            {
                RestoreOfferingSlotsFor(current);
                _offeringSlotsDeity = current;
            }
        }

        private void RefreshOfferingCombos()
        {
            var names = GetImageFiles(_offeringsFolder)
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .ToArray();

            // Items.Clear/SelectedIndex 会触发 OfferingCombo_SelectedIndexChanged，
            // 那一刻下拉框还是半截状态，写盘会把别的贡品记进当前受供者的槽位。
            bool oldSuppress = _suppressListEvents;
            bool oldRestoring = _restoringOfferingSlots;
            _suppressListEvents = true;
            _restoringOfferingSlots = true;
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    string prev = _cmbOfferingSlots[i].SelectedItem as string;
                    _cmbOfferingSlots[i].Items.Clear();
                    _cmbOfferingSlots[i].Items.AddRange(names);

                    if (prev != null && names.Contains(prev))
                        _cmbOfferingSlots[i].SelectedItem = prev;
                    else if (names.Length > 0)
                        _cmbOfferingSlots[i].SelectedIndex = Math.Min(i, names.Length - 1);
                }
            }
            finally
            {
                _suppressListEvents = oldSuppress;
                _restoringOfferingSlots = oldRestoring;
            }
        }

        // ================================================================
        //  Selection handlers
        // ================================================================

        private string CurrentDeityName()
        {
            return _lstDeities != null && _lstDeities.SelectedItem != null
                ? _lstDeities.SelectedItem.ToString()
                : null;
        }

        // 头衔：边打字边存（InputTextChanged 见 FlatTextBox）
        private void TxtDeityTitle_InputTextChanged(object sender, EventArgs e)
        {
            if (_syncingDeityFields) return;
            string name = CurrentDeityName();
            if (string.IsNullOrEmpty(name)) return;
            try { SetTitle(name, _txtDeityTitle.InputText.Trim()); }
            catch { }   // 磁盘不可写时不打扰用户，界面照常可用
        }

        // 心愿：同上
        private void TxtWish_InputTextChanged(object sender, EventArgs e)
        {
            if (_syncingDeityFields) return;
            string name = CurrentDeityName();
            if (string.IsNullOrEmpty(name)) return;
            try { SetWish(name, _txtWish.InputText); }
            catch { }
        }

        // 名字框回车/离开焦点：把当前受供者的专属文件夹整体改名，左边列表同步。
        // 名字即目录名，所以这里必须挪目录，而不是只改显示。
        private void TxtDeityName_InputCommitted(object sender, EventArgs e)
        {
            if (_syncingDeityFields) return;

            string oldName = CurrentDeityName();
            if (string.IsNullOrEmpty(oldName)) return;

            string newName = CleanDeityName(_txtDeityName.InputText);
            if (string.IsNullOrEmpty(newName))
            {
                _txtDeityName.InputText = oldName;   // 名字不能留空
                return;
            }
            if (string.Equals(newName, oldName, StringComparison.Ordinal))
            {
                _txtDeityName.InputText = oldName;   // 顺手回填去掉空白后的规范名字
                return;
            }

            // 只有大小写不同也算改名（Windows 目录本来不分大小写），其余重名直接拒绝
            if (!string.Equals(newName, oldName, StringComparison.OrdinalIgnoreCase)
                && GetDeityNames().Any(n => string.Equals(n, newName, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(string.Format(T("已存在名为「{0}」的受供者！", "A deity named \"{0}\" already exists!"), newName),
                    T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtDeityName.InputText = oldName;
                return;
            }

            string err = ApplyDeityRename(oldName, newName);
            if (err != null)
            {
                WriteLog("受供者改名失败: " + oldName + " -> " + newName + " | " + err);
                MessageBox.Show(string.Format(T("改名失败：{0}", "Rename failed: {0}"), err),
                    T("错误", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                // 可能目录已经挪过去了，回填以列表当前实际选中项为准
                _txtDeityName.InputText = CurrentDeityName() ?? oldName;
                return;
            }

            _txtDeityName.InputText = newName;   // 回填清理后的正式名字
        }

        // 受供者改名：整体挪动专属文件夹，并把文件夹内以旧名命名的文件（形象图、头衔、
        // 心愿、贡品位记忆）一并换成新名前缀。返回 null 表示成功。
        internal string ApplyDeityRename(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(newName)) return T("名称不能为空", "Name cannot be empty");

            string oldDir = DeityFolder(_deitiesFolder, oldName);
            string newDir = DeityFolder(_deitiesFolder, newName);
            if (!Directory.Exists(oldDir)) return T("找不到受供者文件夹", "Deity folder not found");

            bool caseOnly = string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase);

            try
            {
                if (!caseOnly && Directory.Exists(newDir))
                    return T("已存在同名受供者", "A deity with that name already exists");

                FlushOfferingSlots();   // 三台位先落盘，随后随文件一起改名

                if (caseOnly)
                {
                    // 只改大小写：Windows 路径不分大小写，直接 Move 不会生效，先绕临时目录
                    string temp = oldDir + ".renaming";
                    if (Directory.Exists(temp)) Directory.Delete(temp, true);
                    Directory.Move(oldDir, temp);
                    Directory.Move(temp, newDir);
                }
                else
                {
                    Directory.Move(oldDir, newDir);
                }
                RenameDeityInnerFiles(newDir, oldName, newName);
            }
            catch (Exception ex)
            {
                // 目录可能已经挪过去、内部文件还没改完：先尽量回滚到旧名，
                // 别留下「列表还是旧名、磁盘半新半旧」这种对不上的状态。
                string rollbackErr = TryRollbackDeityRename(oldDir, newDir, oldName, newName, caseOnly);
                _offeringSlotsDeity = null;
                try
                {
                    string actual = Directory.Exists(newDir) ? newName : oldName;
                    LoadDeities();
                    int i = _lstDeities.Items.IndexOf(actual);
                    if (i >= 0) _lstDeities.SelectedIndex = i;
                }
                catch { }
                if (rollbackErr == null)
                    return ex.Message + T("（已回滚到原名）", " (rolled back to the old name)");
                return ex.Message + string.Format(T("（回滚失败：{0}）", " (rollback failed: {0})"), rollbackErr);
            }

            // 只替换列表里这一项再按名字重排，选中项跟着走，不整表重载
            int index = _lstDeities.Items.IndexOf(oldName);
            if (index >= 0)
            {
                _lstDeities.ReplaceItem(index, newName);
                _lstDeities.Reorder(StringComparer.CurrentCulture);
            }

            _currentDeityFile = FindDeityImage(newName);
            _meritCacheName = null;   // 飘字缓存按名字记，改名后作废
            _meritCacheTexts = null;
            _offeringSlotsDeity = newName;
            WriteLog("受供者改名: " + oldName + " -> " + newName);
            return null;
        }

        // 改名失败后的回滚：把磁盘状态尽量恢复到旧名字。
        // 返回 null 表示已恢复（或本来就没动过），返回错误消息表示回滚也失败了。
        private static string TryRollbackDeityRename(string oldDir, string newDir, string oldName, string newName, bool caseOnly)
        {
            try
            {
                string temp = oldDir + ".renaming";

                if (caseOnly)
                {
                    // 大小写改写：可能停在临时目录，也可能已经落到 newDir
                    if (Directory.Exists(temp) && !Directory.Exists(oldDir))
                        Directory.Move(temp, oldDir);
                    else if (Directory.Exists(newDir) && !Directory.Exists(oldDir))
                    {
                        Directory.Move(newDir, temp);
                        Directory.Move(temp, oldDir);
                    }
                    if (Directory.Exists(oldDir))
                        RenameDeityInnerFiles(oldDir, newName, oldName);
                    return null;
                }

                if (!Directory.Exists(newDir)) return null;   // 还没挪过去，无需回滚
                RenameDeityInnerFiles(newDir, newName, oldName);
                if (Directory.Exists(oldDir)) Directory.Delete(oldDir, true);
                Directory.Move(newDir, oldDir);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        // 文件夹内以旧名命名的文件（形象图、.meta、.wish、.offerings）改成新名
        private static void RenameDeityInnerFiles(string dir, string oldName, string newName)
        {
            foreach (string file in Directory.GetFiles(dir))
            {
                if (!string.Equals(Path.GetFileNameWithoutExtension(file), oldName, StringComparison.OrdinalIgnoreCase))
                    continue;

                string dest = Path.Combine(dir, newName + Path.GetExtension(file));
                if (string.Equals(file, dest, StringComparison.Ordinal)) continue;

                if (string.Equals(file, dest, StringComparison.OrdinalIgnoreCase))
                {
                    string temp = dest + ".renaming";   // 仅大小写不同：经临时文件中转
                    if (File.Exists(temp)) File.Delete(temp);
                    File.Move(file, temp);
                    File.Move(temp, dest);
                }
                else if (!File.Exists(dest))
                {
                    File.Move(file, dest);
                }
            }
        }

        private void LstDeities_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressListEvents) return;

            _syncingDeityFields = true;
            try
            {
                if (_lstDeities.SelectedItem == null)
                {
                    SetDeityPicture(null, null);
                    _txtDeityName.InputText = "";
                    _txtDeityName.ForeColor = PH_COLOR;
                    _txtDeityTitle.InputText = "";
                    _txtDeityTitle.ForeColor = PH_COLOR;
                    _txtWish.InputText = "";
                    _txtWish.ForeColor = PH_COLOR;

                    _currentDeityFile = null;
                    FlushOfferingSlots();
                    _offeringSlotsDeity = null;
                    return;
                }

                string name = _lstDeities.SelectedItem.ToString();
                FlushOfferingSlots();          // 旧受供者此刻的三台位先存下
                _currentDeityFile = FindDeityImage(name);

                // 头像依赖图片文件，名字/头衔/心愿只依赖名字，两部分必须分开处理。
                // 图片被外部删掉或损坏时头像空着即可，但名字框一定要跟着列表变，
                // 否则会出现「列表选中了乙、名字框还停在甲」的错位（而 CurrentDeityName() 已经返回乙）。
                GifAnimation gif = null;
                Image img = null;
                if (_currentDeityFile != null)
                {
                    gif = TryLoadGifAnimation(_currentDeityFile);
                    if (gif == null) { try { img = LoadImageUnlocked(_currentDeityFile); } catch { } }
                }
                SetDeityPicture(gif, img);

                _txtDeityName.InputText = name;
                _txtDeityName.ForeColor = TXT_COLOR;

                string title = null;
                try { title = GetTitle(name); } catch { }   // 只读一次盘，避免同一文件读两遍
                _txtDeityTitle.InputText = title ?? "";
                _txtDeityTitle.ForeColor = string.IsNullOrEmpty(title) ? PH_COLOR : TXT_COLOR;

                string wish = null;
                try { wish = GetWish(name); } catch { }
                _txtWish.InputText = wish ?? "";
                _txtWish.ForeColor = string.IsNullOrEmpty(wish) ? PH_COLOR : TXT_COLOR;

                try { RestoreOfferingSlotsFor(name); } catch { }
                _offeringSlotsDeity = name;
            }
            finally
            {
                _syncingDeityFields = false;
            }
        }

        private void LstOfferings_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressListEvents) return;
            if (_lstOfferings.SelectedItem == null)
            {
                _currentOfferingFile = null;
                return;
            }
            string name = _lstOfferings.SelectedItem.ToString();
            _currentOfferingFile = FindImageFile(_offeringsFolder, name);
        }

        private void OfferingCombo_SelectedIndexChanged(int slotIndex)
        {
            string name = _cmbOfferingSlots[slotIndex].SelectedItem as string;
            if (name == null)
            {
                SetOfferingSlotPicture(slotIndex, null, null);
            }
            else
            {
                string file = FindImageFile(_offeringsFolder, name);
                if (file != null)
                {
                    GifAnimation gif = TryLoadGifAnimation(file);
                    Image img = null;
                    if (gif == null) { try { img = LoadImageUnlocked(file); } catch { } }
                    SetOfferingSlotPicture(slotIndex, gif, img);
                }
                else
                {
                    // 图片被外部删除但下拉框仍留着名字：清掉上一个贡品的图和 GIF，不能继续显示旧图。
                    SetOfferingSlotPicture(slotIndex, null, null);
                }
            }
            if (!_restoringOfferingSlots) SaveCurrentOfferingSlots();
        }

        // 把此刻三台位写进当前受供者
        private void SaveCurrentOfferingSlots()
        {
            string name = CurrentDeityName();
            if (string.IsNullOrEmpty(name)) return;
            SaveOfferingSlotsFor(name);
            _offeringSlotsDeity = name;
        }

        private void SaveOfferingSlotsFor(string deityName)
        {
            if (string.IsNullOrEmpty(deityName)) return;
            var slots = new string[3];
            for (int i = 0; i < 3; i++) slots[i] = _cmbOfferingSlots[i].SelectedItem as string ?? "";
            try { SetOfferingSlots(deityName, slots); } catch { }
        }

        // 切换受供者前，把旧受供者此刻的三台位存下来
        private void FlushOfferingSlots()
        {
            if (!string.IsNullOrEmpty(_offeringSlotsDeity)) SaveOfferingSlotsFor(_offeringSlotsDeity);
        }

        // 读这个受供者的记录并逐槽还原；没有记录就保持现状
        private void RestoreOfferingSlotsFor(string deityName)
        {
            if (string.IsNullOrEmpty(deityName)) return;
            string[] saved = GetOfferingSlots(deityName);
            // 没有记录也不能沿用上一个受供者的台位：那等于把 A 的贡品带到了 B 身上。
            // 用空数组走下面的默认逻辑（idx<0 → Math.Min(i, count-1)）重置三台位。
            if (saved == null) saved = new string[3];

            _restoringOfferingSlots = true;
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    int count = _cmbOfferingSlots[i].Items.Count;
                    if (count == 0) continue;

                    int idx = string.IsNullOrEmpty(saved[i]) ? -1 : _cmbOfferingSlots[i].Items.IndexOf(saved[i]);
                    if (idx < 0) idx = Math.Min(i, count - 1);
                    _cmbOfferingSlots[i].SelectedIndex = idx;
                    OfferingCombo_SelectedIndexChanged(i);   // 索引没变时事件不触发，补一次
                }
            }
            finally
            {
                _restoringOfferingSlots = false;
            }
        }

        // ================================================================
        //  Input dialog helper
        // ================================================================

        private string PromptInput(string caption, string prompt, string defaultValue = "")
        {
            using (var form = new Form
            {
                Text = caption,
                ClientSize = new Size(380, 120),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false
            })
            {
                var lbl = new Label
                {
                    Text = prompt,
                    Location = new Point(12, 12),
                    Size = new Size(350, 20)
                };
                var txt = new TextBox
                {
                    Text = defaultValue,
                    Location = new Point(12, 35),
                    Size = new Size(350, 22)
                };
                var ok = new Button
                {
                    Text = T("确定", "OK"),
                    DialogResult = DialogResult.OK,
                    Location = new Point(190, 70),
                    Size = new Size(80, 25)
                };
                var cancel = new Button
                {
                    Text = T("取消", "Cancel"),
                    DialogResult = DialogResult.Cancel,
                    Location = new Point(278, 70),
                    Size = new Size(80, 25)
                };

                form.Controls.Add(lbl);
                form.Controls.Add(txt);
                form.Controls.Add(ok);
                form.Controls.Add(cancel);
                form.AcceptButton = ok;
                form.CancelButton = cancel;

                // 弹出来就把默认名字全选，直接打字即可覆盖（重命名时少一步 Ctrl+A）
                form.Shown += (s, e) =>
                {
                    txt.Focus();
                    txt.SelectAll();
                };

                return form.ShowDialog(this) == DialogResult.OK ? txt.Text.Trim() : null;
            }
        }

        // ================================================================
        //  New
        // ================================================================

        private void BtnDeityNew_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Filter = T("图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif", "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif"),
                Title = T("选择受供者图片", "Select deity image")
            })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;

                string raw = PromptInput(T("新建受供者", "New deity"), T("请输入受供者名称：", "Deity name:"));
                if (raw == null) return;   // 用户取消

                // 名字会直接当文件夹名用：非法字符换成下划线、去掉首尾空白、限制长度，
                // 否则含 | \ 之类的名字会让 CreateDirectory / File.Copy 直接抛异常。
                string name = CleanDeityName(raw);
                if (string.IsNullOrEmpty(name))
                {
                    MessageBox.Show(T("受供者名称不能为空。", "Deity name cannot be empty."), T("提示", "Notice"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (FindDeityImage(name) != null)
                {
                    MessageBox.Show(T("该名称已存在！", "That name already exists!"), T("提示", "Notice"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // 每个受供者独占一个文件夹，内含形象图片、头衔与上贡弹出文字
                string dir = DeityFolder(_deitiesFolder, name);
                bool madeDir = false;
                try
                {
                    // 目录已存在但没有图（上次失败的残留）时照样往里写，成功后自然恢复正常
                    if (!Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                        madeDir = true;
                    }
                    string ext = Path.GetExtension(dlg.FileName);
                    File.Copy(dlg.FileName, Path.Combine(dir, name + ext), false);
                    SetTitle(name, "");
                    WriteDefaultResponseTexts(dir);
                }
                catch (Exception ex)
                {
                    // 失败就清掉刚建的半成品文件夹，别留下列表里看不见、下次又挡住同名的空目录
                    if (madeDir) { try { Directory.Delete(dir, true); } catch { } }
                    WriteLog("新建受供者失败: " + name + " | " + ex.Message);
                    MessageBox.Show(string.Format(T("新建受供者失败：{0}", "Failed to create deity: {0}"), ex.Message),
                        T("错误", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                LoadDeities();
                int idx = _lstDeities.Items.IndexOf(name);
                if (idx >= 0) _lstDeities.SelectedIndex = idx;
            }
        }

        private void BtnOfferingNew_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Filter = T("图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif", "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif"),
                Title = T("选择贡品图片", "Select offering image")
            })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;

                string raw = PromptInput(T("新建贡品", "New offering"), T("请输入贡品名称：", "Offering name:"));
                if (raw == null) return;   // 用户取消

                // 贡品名同样直接当图片文件名，必须先清洗非法字符
                string name = CleanDeityName(raw);
                if (string.IsNullOrEmpty(name))
                {
                    MessageBox.Show(T("贡品名称不能为空。", "Offering name cannot be empty."), T("提示", "Notice"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (FindImageFile(_offeringsFolder, name) != null)
                {
                    MessageBox.Show(T("该名称已存在！", "That name already exists!"), T("提示", "Notice"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string ext = Path.GetExtension(dlg.FileName);
                string dest = Path.Combine(_offeringsFolder, name + ext);
                try
                {
                    Directory.CreateDirectory(_offeringsFolder);
                    File.Copy(dlg.FileName, dest, false);
                }
                catch (Exception ex)
                {
                    try { File.Delete(dest); } catch { }
                    WriteLog("新建贡品失败: " + name + " | " + ex.Message);
                    MessageBox.Show(string.Format(T("新建贡品失败：{0}", "Failed to create offering: {0}"), ex.Message),
                        T("错误", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                LoadOfferings();
                RefreshOfferingCombos();
            }
        }

        // ================================================================
        //  Delete
        // ================================================================

        private void BtnDeityDelete_Click(object sender, EventArgs e)
        {
            if (_lstDeities.SelectedItem == null) return;

            string name = _lstDeities.SelectedItem.ToString();
            string file = FindDeityImage(name);
            if (file == null)
            {
                // 形象图被外部删掉了，列表里却还显示着它：此时点删除毫无反应会让人以为按钮坏了。
                MessageBox.Show(string.Format(T("受供者「{0}」的形象图片已丢失，正在重新加载列表。\n（同名文件夹里的其它文件不受影响，可重新拖入图片恢复。）",
                        "The image for deity \"{0}\" is missing. Reloading the list.\n(Other files in its folder are untouched; drag an image in to restore it.)"), name),
                    T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                LoadDeities();
                return;
            }

            var result = MessageBox.Show(string.Format(T("确定删除受供者「{0}」？\n其专属文件夹（含形象、头衔、弹出文字）将被删除。",
                    "Delete deity \"{0}\"?\nIts folder (image, title and popping texts) will be removed."), name),
                T("确认删除", "Confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes) return;

            try
            {
                // 该受供者的专属文件夹整体删除（含形象、头衔与其上贡弹出文字）
                _offeringSlotsDeity = null;   // 这个受供者已经没了，别让随后的 Flush 把槽位写回它名下
                string dir = DeityFolder(_deitiesFolder, name);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);

                _currentDeityFile = null;
                LoadDeities();
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(T("删除失败：{0}", "Delete failed: {0}"), ex.Message), T("错误", "Error"),
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void BtnOfferingDelete_Click(object sender, EventArgs e)
        {
            if (_lstOfferings.SelectedItem == null) return;

            string name = _lstOfferings.SelectedItem.ToString();
            string file = FindImageFile(_offeringsFolder, name);
            if (file == null)
            {
                // 图片被外部删掉了：列表还显示着它，点删除没反应会显得按钮失效
                MessageBox.Show(string.Format(T("贡品「{0}」的图片文件已丢失，正在重新加载列表。",
                        "The image for offering \"{0}\" is missing. Reloading the list."), name),
                    T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                LoadOfferings();
                RefreshOfferingCombos();
                return;
            }

            var result = MessageBox.Show(string.Format(T("确定删除贡品「{0}」？\n图片文件将被删除。",
                    "Delete offering \"{0}\"?\nThe image file will be removed."), name),
                T("确认删除", "Confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes) return;

            try
            {
                File.Delete(file);
                _currentOfferingFile = null;
                LoadOfferings();
                RefreshOfferingCombos();
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(T("删除失败：{0}", "Delete failed: {0}"), ex.Message), T("错误", "Error"),
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ================================================================
        //  Rename - 右键受供者列表重命名受供者
        // ================================================================

        private ContextMenuStrip _menuDeities;

        private void BuildDeityListMenu()
        {
            // 菜单只建一次，事件也只挂一次
            if (_menuDeities == null)
            {
                _menuDeities = new ContextMenuStrip();
                var rename = new ToolStripMenuItem();
                rename.Click += (s, a) => RenameSelectedDeity();
                _menuDeities.Items.Add(rename);
                _lstDeities.ContextMenuStrip = _menuDeities;

                // 右键先选中光标下的项，跟贡品库一致
                _lstDeities.MouseDown += (s, e) =>
                {
                    if (e.Button == MouseButtons.Right) _lstDeities.SelectItemAt(e.Y);
                };

                // 没有选中项时（空列表）重命名没有意义，置灰
                _menuDeities.Opening += (s, e) =>
                {
                    _menuDeities.Items[0].Enabled = _lstDeities.SelectedItem != null;
                };
            }
            _menuDeities.Items[0].Text = T("重命名", "Rename");
        }

        private void RenameSelectedDeity()
        {
            if (_lstDeities.SelectedItem == null) return;

            string oldName = _lstDeities.SelectedItem.ToString();
            if (FindDeityImage(oldName) == null) return;

            string input = PromptInput(T("重命名受供者", "Rename deity"),
                string.Format(T("请输入「{0}」的新名称：", "New name for \"{0}\":"), oldName), oldName);
            if (string.IsNullOrEmpty(input)) return;

            string newName = CleanDeityName(input);
            if (string.IsNullOrEmpty(newName) || string.Equals(newName, oldName, StringComparison.Ordinal)) return;

            // 只有大小写不同也算改名（Windows 目录本来不分大小写），其余重名直接拒绝
            if (!string.Equals(newName, oldName, StringComparison.OrdinalIgnoreCase)
                && GetDeityNames().Any(n => string.Equals(n, newName, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(string.Format(T("已存在名为「{0}」的受供者！", "A deity named \"{0}\" already exists!"), newName),
                    T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string err = ApplyDeityRename(oldName, newName);
            if (err != null)
            {
                WriteLog("受供者改名失败: " + oldName + " -> " + newName + " | " + err);
                MessageBox.Show(string.Format(T("改名失败：{0}", "Rename failed: {0}"), err),
                    T("错误", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                _txtDeityName.InputText = CurrentDeityName() ?? oldName;
                return;
            }

            _txtDeityName.InputText = newName;   // 中间名字框同步
        }

        // ================================================================
        //  Rename - 右键贡品库重命名贡品
        // ================================================================

        // 与齿轮菜单同样的写法
        private ContextMenuStrip _menuOfferings;

        private void BuildOfferingMenu()
        {
            // 菜单只建一次，事件也只挂一次
            if (_menuOfferings == null)
            {
                _menuOfferings = new ContextMenuStrip();
                var rename = new ToolStripMenuItem();
                rename.Click += (s, a) => RenameSelectedOffering();
                _menuOfferings.Items.Add(rename);
                _lstOfferings.ContextMenuStrip = _menuOfferings;

                // 右键先选中光标下的项
                _lstOfferings.MouseDown += (s, e) =>
                {
                    if (e.Button == MouseButtons.Right) _lstOfferings.SelectItemAt(e.Y);
                };
            }
            _menuOfferings.Items[0].Text = T("重命名", "Rename");
        }

        private void RenameSelectedOffering()
        {
            if (_lstOfferings.SelectedItem == null) return;

            string oldName = _lstOfferings.SelectedItem.ToString();
            string oldFile = FindImageFile(_offeringsFolder, oldName);
            if (oldFile == null) return;

            string newName = PromptInput(T("重命名贡品", "Rename offering"),
                string.Format(T("请输入「{0}」的新名称：", "New name for \"{0}\":"), oldName), oldName);
            if (string.IsNullOrEmpty(newName) || newName == oldName) return;

            // 查重与非法字符处理统一交给 ApplyOfferingRename（它会按所有图片扩展名查找）
            string err = ApplyOfferingRename(oldName, newName);
            if (err != null)
            {
                MessageBox.Show(string.Format(T("重命名失败：{0}", "Rename failed: {0}"), err), T("错误", "Error"),
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // 改名后刷新列表与槽位下拉框，尽量保持各槽位原先选中的贡品；返回 null 表示成功
        internal string ApplyOfferingRename(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName))
                return T("贡品名称不能为空", "Offering name cannot be empty");

            // 改出来的名字同样要能当文件名
            newName = CleanDeityName(newName);
            if (string.IsNullOrEmpty(newName)) return T("贡品名称不合法", "Invalid offering name");
            if (string.Equals(newName, oldName, StringComparison.Ordinal)) return null;

            string oldFile = FindImageFile(_offeringsFolder, oldName);
            if (oldFile == null) return T("找不到原贡品文件", "Original offering file not found");

            // 关键：按「名字」查重，而不是按「新名 + 原扩展名」查。
            // 贡品甲.png 已存在时，把 贡品乙.jpg 改名成「贡品甲」也必须拒绝，
            // 否则列表里会出现两个同名贡品，之后按名字找文件会永远只命中 .png 那一个。
            string existing = FindImageFile(_offeringsFolder, newName);
            if (existing != null && !string.Equals(existing, oldFile, StringComparison.OrdinalIgnoreCase))
                return T("已存在同名贡品", "An offering with that name already exists");

            string newFile = Path.Combine(_offeringsFolder, newName + Path.GetExtension(oldFile));

            // 记录各槽位当前选中的贡品，重命名后尽量保持
            var slotNames = new string[3];
            for (int i = 0; i < 3; i++)
                slotNames[i] = _cmbOfferingSlots[i].SelectedItem as string;
            bool wasUsed = false;
            for (int i = 0; i < 3; i++)
                if (slotNames[i] == oldName) { slotNames[i] = newName; wasUsed = true; }

            // 同目录改名优先用 Move，失败再退回 Copy+Delete（兼容跨卷等情形）。
            // 两条路都失败时也必须保住原文件，并清掉可能已写出的半截新文件；
            // 以前这里的 Copy/Delete 在 catch 里再抛异常会直接逃逸到消息循环。
            try
            {
                File.Move(oldFile, newFile);
            }
            catch
            {
                try
                {
                    File.Copy(oldFile, newFile);
                    File.Delete(oldFile);
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(newFile)) File.Delete(newFile); } catch { }
                    return string.Format(T("改名失败：{0}", "Rename failed: {0}"), ex.Message);
                }
            }

            _currentOfferingFile = null;

            // 其他受供者的 .offerings 里也可能记着旧名字；不改的话，下次切过去会找不到该项，
            // 回退成默认贡品并把旧关联覆盖掉。这里同步所有受供者目录（包括当前受供者）。
            try
            {
                foreach (string dir in Directory.GetDirectories(_deitiesFolder))
                {
                    string deity = Path.GetFileName(dir);
                    try
                    {
                        string[] savedSlots = GetOfferingSlots(deity);
                        if (savedSlots == null) continue;
                        bool changed = false;
                        for (int i = 0; i < 3; i++)
                        {
                            if (string.Equals(savedSlots[i], oldName, StringComparison.Ordinal))
                            {
                                savedSlots[i] = newName;
                                changed = true;
                            }
                        }
                        if (changed) SetOfferingSlots(deity, savedSlots);
                    }
                    catch { }   // 单个受供者记录写失败不影响改名和其他受供者
                }
            }
            catch { }

            // 先抑制事件再重建下拉框，避免加载已删除的旧文件
            _suppressListEvents = true;
            try
            {
                LoadOfferings();
                RefreshOfferingCombos();
                if (wasUsed)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        if (slotNames[i] == null) continue;
                        int idx = _cmbOfferingSlots[i].Items.IndexOf(slotNames[i]);
                        if (idx < 0) continue;
                        _cmbOfferingSlots[i].SelectedIndex = idx;
                        OfferingCombo_SelectedIndexChanged(i);   // 手动补一次，重新载入槽位图片
                    }
                }
            }
            finally
            {
                _suppressListEvents = false;
            }

            int sel = _lstOfferings.Items.IndexOf(newName);
            if (sel >= 0) _lstOfferings.SelectedIndex = sel;
            return null;
        }

        // ================================================================
        //  Auto Offering - 自动上贡
        // ================================================================

        private const int AUTO_INCENSE_INTERVAL = 250; // 1 倍速：250ms 一次，即每秒 4 次

        // 定时器 15ms 一跳，实际节奏由 Stopwatch 累积推进
        private const int AUTO_INCENSE_TICK_MS = 15;
        private const int MAX_INCENSE_PER_TICK = 24;   // 卡顿后不补做太多，避免雪崩
        // 同屏飘字条数上限：50 倍速下每帧新增数十条，不封顶会拖垮合成
        private const int MAX_MERIT_ITEMS = 160;

        private long _autoIncenseLastTicks;
        private double _autoIncenseAccumMs;

        private double IncenseIntervalMs
        {
            get { return Math.Max(1.0, AUTO_INCENSE_INTERVAL / (double)_autoIncenseSpeed); }
        }

        private void BtnAutoIncense_Click(object sender, EventArgs e)
        {
            ToggleAutoIncense();
        }

        // 按钮与快捷键共用同一个入口
        private void ToggleAutoIncense()
        {
            if (_autoIncenseActive)
            {
                StopAutoIncense();
                return;
            }
            if (_lstDeities.SelectedItem == null)
            {
                MessageBox.Show(T("请先选择受供者！", "Please select a deity first!"), T("提示", "Notice"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _autoIncenseActive = true;
            _btnAutoIncense.Text = T("停止上贡", "Stop");
            if (_autoIncenseTimer == null)
            {
                _autoIncenseTimer = new Timer();
                _autoIncenseTimer.Interval = AUTO_INCENSE_TICK_MS;
                _autoIncenseTimer.Tick += AutoIncenseTick;
            }
            _autoIncenseAccumMs = 0;
            _autoIncenseLastTicks = Stopwatch.GetTimestamp();
            _autoIncenseTimer.Start();
        }

        private void StopAutoIncense()
        {
            _autoIncenseActive = false;
            if (_autoIncenseTimer != null)
            {
                _autoIncenseTimer.Stop();
                _autoIncenseTimer.Dispose();
                _autoIncenseTimer = null;
            }
            if (_btnAutoIncense != null)
                _btnAutoIncense.Text = AutoIncenseButtonText();
        }

        private void AutoIncenseTick(object sender, EventArgs e)
        {
            if (!_autoIncenseActive || _lstDeities.SelectedItem == null)
            {
                StopAutoIncense();
                return;
            }

            long now = Stopwatch.GetTimestamp();
            long delta = now - _autoIncenseLastTicks;
            _autoIncenseLastTicks = now;
            double elapsedMs = delta * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < 0) elapsedMs = 0;

            _autoIncenseAccumMs += elapsedMs;
            double interval = IncenseIntervalMs;

            // 长时间卡顿后不追补太多：宁可少补，也不要把界面彻底堵死
            double backlogLimit = interval * MAX_INCENSE_PER_TICK;
            if (_autoIncenseAccumMs > backlogLimit) _autoIncenseAccumMs = backlogLimit;

            int due = 0;
            while (_autoIncenseAccumMs >= interval && due < MAX_INCENSE_PER_TICK)
            {
                _autoIncenseAccumMs -= interval;
                due++;
            }
            for (int i = 0; i < due && _autoIncenseActive; i++)
                Incense(AutoIncenseMode);   // 自动
        }

        // ================================================================
        //  Offering - Animation
        // ================================================================

        private void BtnIncense_Click(object sender, EventArgs e)
        {
            if (_lstDeities.SelectedItem == null)
            {
                MessageBox.Show(T("请先选择受供者！", "Please select a deity first!"), T("提示", "Notice"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Incense("\u624b\u52a8");   // 手动（内部标识，不翻译）
        }

        // 一次上贡：先记日志，再飘字
        private void Incense(string mode)
        {
            bool isDefaultText;
            string text = ResolveMeritText(out isDefaultText);

            string deityName = _lstDeities != null && _lstDeities.SelectedItem != null
                ? _lstDeities.SelectedItem.ToString()
                : null;
            LogIncense(deityName, text, mode, isDefaultText);

            ShowMeritAnimation(text, MeritCopiesForCurrentSpeed(mode));
        }

        // 5 倍速以上，一次上贡可能飘出多段文字
        private int MeritCopiesForCurrentSpeed(string mode)
        {
            if (mode != AutoIncenseMode) return 1;      // 手动上贡保持原样
            if (_autoIncenseSpeed <= 5) return 1;

            double t = (_autoIncenseSpeed - 5) / (double)(SPEED_MAX - 5);   // 5→0, 50→1
            double chance = 0.25 + 0.6 * t;
            if (_rnd.NextDouble() >= chance) return 1;

            int maxCopies = 2 + (int)Math.Round(6 * t);                      // 最多 8 段
            return 1 + _rnd.Next(1, maxCopies);
        }

        private void ShowMeritAnimation(string text, int copies)
        {
            // 该受供者的文字效果为"无"：不生成飘字层，弹都不弹
            if (string.IsNullOrEmpty(text)) return;

            if (_activeOverlays == null)
                _activeOverlays = new List<MeritOverlayForm>();

            MeritOverlayForm overlay;
            if (_activeOverlays.Count == 0 || _activeOverlays[0] == null || _activeOverlays[0].IsDisposed)
            {
                _activeOverlays.Clear();
                overlay = new MeritOverlayForm(this);
                _activeOverlays.Add(overlay);
                overlay.ShowLayer();
            }
            else
            {
                overlay = _activeOverlays[0];
            }

            int w = ClientSize.Width;
            int h = ClientSize.Height;
            for (int i = 0; i < copies; i++)
            {
                float sx = (float)_rnd.Next(50, Math.Max(51, w - 50));
                float sy = (float)_rnd.Next(30, Math.Max(31, h / 2));
                overlay.Add(text, sx, sy);
            }

            // 同屏最多保留这么多条：再多也只是互相盖住，纯属拖慢合成
            overlay.TrimTo(MAX_MERIT_ITEMS);

            // 动画定时器未运行时立刻推一帧，其余交给 30ms Tick 统一渲染
            bool needImmediateFrame = _animTimer == null;

            if (needImmediateFrame)
            {
                overlay.Render();
                _animTimer = new Timer();
                _animTimer.Interval = 30;
                _animTimer.Tick += AnimationTick;
                _animTimer.Start();
            }
        }

        private void AnimationTick(object sender, EventArgs e)
        {
            if (_activeOverlays == null || _activeOverlays.Count == 0)
            {
                if (_animTimer != null) { _animTimer.Stop(); _animTimer.Dispose(); _animTimer = null; }
                return;
            }

            var ov = _activeOverlays[0];
            if (ov == null || ov.IsDisposed)
            {
                _activeOverlays.Clear();
                if (_animTimer != null) { _animTimer.Stop(); _animTimer.Dispose(); _animTimer = null; }
                return;
            }

            if (ov.Tick())
            {
                ov.Render();
            }
            else
            {
                // 这一层用完了要真正关掉并释放：只 Hide 会让窗口和 512x512 表面一直挂着，
                // 每轮上贡泄漏一个窗口（句柄和托管+非托管内存都涨）。
                ov.HideLayer();
                ov.Clear();
                _activeOverlays.Clear();
                try { ov.Close(); } catch { }
                try { if (!ov.IsDisposed) ov.Dispose(); } catch { }
                if (_animTimer != null) { _animTimer.Stop(); _animTimer.Dispose(); _animTimer = null; }
            }
        }

        // ================================================================
        //  上贡倍速 / 快捷键设置
        // ================================================================

        // 档位与倍速一一对应：滑块 1 格就是 1 倍速
        private void SpeedChanged()
        {
            if (_tbSpeed == null) return;
            _autoIncenseSpeed = Math.Max(SPEED_MIN, Math.Min(SPEED_MAX, _tbSpeed.Value));

            if (_lblSpeed != null)
            {
                _lblSpeed.Text = SpeedLabelText();
            }

            SaveSettings();
        }

        private string SettingsFile
        {
            get { return Path.Combine(_resourcesFolder, "ui.ini"); }
        }

        private void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsFile)) return;
                foreach (string raw in File.ReadAllLines(SettingsFile, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    if (string.Equals(key, "speed", StringComparison.OrdinalIgnoreCase))
                    {
                        int v;
                        if (int.TryParse(val, out v))
                            _autoIncenseSpeed = Math.Max(SPEED_MIN, Math.Min(SPEED_MAX, v));
                    }
                    else if (string.Equals(key, "hotkey", StringComparison.OrdinalIgnoreCase))
                    {
                        int v;
                        if (int.TryParse(val, out v))
                        {
                            // 旧版本可能把字母/数字存成了快捷键，那种键会吞掉输入框的按键，
                            // 读回来时校验一遍，不合法就保持默认 F10。
                            Keys saved = (Keys)v;
                            if (IsValidHotkey(saved)) _autoIncenseHotkey = saved;
                        }
                    }
                    else if (string.Equals(key, "background", StringComparison.OrdinalIgnoreCase))
                    {
                        _currentBackground = string.IsNullOrEmpty(val) ? null : val;
                    }
                }
            }
            catch
            {
                // 设置文件坏了就用默认值，不影响启动
            }
        }

        private void SaveSettings()
        {
            if (_loadingSettings) return;
            try
            {
                Directory.CreateDirectory(_resourcesFolder);
                var sb = new StringBuilder();
                sb.AppendLine(T("# 上贡许愿机界面设置，删除此文件即恢复默认",
                    "# Offering Wish Machine UI settings. Delete this file to restore defaults."));
                sb.AppendLine("speed=" + _autoIncenseSpeed);
                sb.AppendLine("hotkey=" + (int)_autoIncenseHotkey);
                sb.AppendLine("language=" + _languageMode);
                sb.AppendLine("background=" + (_currentBackground ?? ""));
                File.WriteAllText(SettingsFile, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
                // 写不了就算了，不能因为保存设置影响上贡
            }
        }

        // 让快捷键不受「当前焦点在哪个控件」与 WinForms 的 F10 菜单激活逻辑影响
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // 只有仍然是合法功能键时才拦截：旧版设置文件里可能存着字母/数字，
            // 那种键必须留给输入框，否则整个界面的打字都会被吞掉。
            if (IsValidHotkey(_autoIncenseHotkey) && keyData != Keys.None && keyData == _autoIncenseHotkey)
            {
                ToggleAutoIncense();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // 适合当全局快捷键的只有不产生文字输入的功能键。
        // 字母/数字会把输入框里的按键吃掉，Esc/Enter/Tab 会让对话框失效，
        // 方向键/Home/End 会破坏光标移动，所以一律不接受。
        private static bool IsValidHotkey(Keys key)
        {
            if (key == Keys.None) return false;
            Keys code = key & Keys.KeyCode;
            if (code >= Keys.F1 && code <= Keys.F24) return true;
            switch (code)
            {
                case Keys.Pause:
                case Keys.Scroll:
                case Keys.PrintScreen:
                case Keys.Insert:
                    return true;
            }
            return false;
        }

        // 捕获「按一个键」：用于自定义快捷键
        private Keys PromptHotkey(Keys current)
        {
            using (var dlg = new Form())
            {
                dlg.Text = T("设置快捷键", "Set hotkey");
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.ClientSize = new Size(320, 108);
                dlg.MinimizeBox = false;
                dlg.MaximizeBox = false;
                dlg.KeyPreview = true;
                dlg.Font = new Font("Microsoft YaHei UI", 9F);

                var lbl = new Label
                {
                    Text = T("请按下一个按键作为「自动上贡」开关\r\n当前：",
                        "Press a key to toggle auto offering\r\nCurrent: ") + DescribeKey(current),
                    Location = new Point(12, 12),
                    Size = new Size(296, 44),
                    TextAlign = ContentAlignment.MiddleCenter,
                };

                var btnOk = new Button { Text = T("确定", "OK"), Location = new Point(56, 70), Size = new Size(90, 28), DialogResult = DialogResult.OK };
                var btnCancel = new Button { Text = T("取消", "Cancel"), Location = new Point(174, 70), Size = new Size(90, 28), DialogResult = DialogResult.Cancel };

                Keys captured = current;
                bool hasCaptured = false;

                dlg.KeyDown += (s, e) =>
                {
                    KeyEventArgs ke = e;
                    // 单独的修饰键不作为快捷键
                    if (ke.KeyCode == Keys.ControlKey || ke.KeyCode == Keys.ShiftKey ||
                        ke.KeyCode == Keys.Menu || ke.KeyCode == Keys.None)
                        return;

                    // 字母/数字/Esc/Enter 这些键必须留给输入框，
                    // 否则设成快捷键后整个界面都打不出字、对话框也关不掉
                    if (!IsValidHotkey(ke.KeyCode))
                    {
                        lbl.Text = T("这个键会占用打字输入，请改用 F1-F24 之类的功能键\r\n当前：",
                            "That key would block typing; use F1-F24\r\nCurrent: ") + DescribeKey(captured);
                        ke.Handled = true;
                        ke.SuppressKeyPress = true;
                        return;
                    }

                    captured = ke.KeyCode;
                    hasCaptured = true;
                    lbl.Text = T("请按下一个按键作为「自动上贡」开关\r\n当前：",
                        "Press a key to toggle auto offering\r\nCurrent: ") + DescribeKey(captured);
                    ke.Handled = true;
                    ke.SuppressKeyPress = true;
                };

                dlg.Controls.AddRange(new Control[] { lbl, btnOk, btnCancel });
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;

                if (dlg.ShowDialog(this) != DialogResult.OK || !hasCaptured)
                    return current;
                return captured;
            }
        }

        private static string DescribeKey(Keys key)
        {
            return key == Keys.None ? T("（未设置）", "(not set)") : key.ToString();
        }

        private void PromptAndSetHotkey()
        {
            Keys k = PromptHotkey(_autoIncenseHotkey);
            if (!IsValidHotkey(k) || k == _autoIncenseHotkey) return;
            _autoIncenseHotkey = k;
            SaveSettings();
        }

        // ================================================================

        private void Form1_Resize(object sender, EventArgs e)
        {
            if (_pbDeity == null || _sep == null) return;

            int w = ClientSize.Width;
            int h = ClientSize.Height;

            float scale = Math.Min(w / 700f, h / 480f);
            if (scale > 1.0f) scale = 1.0f;
            if (scale < 0.3f) scale = 0.3f;

            // 窗口过窄时两侧自动隐藏；齿轮菜单可再分别收起左右侧栏
            bool roomForSides = w >= 560;
            bool showLeft = roomForSides && !_leftCollapsed;
            bool showRight = roomForSides && !_rightCollapsed;

            if (_lstDeities == null || _lstOfferings == null) return;
            SetSideVisible(true, showLeft);
            SetSideVisible(false, showRight);

            int tw = CENTER_W;
            int cx = CENTER_X;
            if (showLeft || showRight)
            {
                // 在可见的侧栏之间居中；已收起的侧栏不再占位
                int midLeft = showLeft ? SideLeft() + SIDE_W + 8 : SIDE_MARGIN;
                int midRight = showRight ? SideRight(w) - 8 : w - SIDE_MARGIN;
                int midW = Math.Max(120, midRight - midLeft);
                // 窗口不够宽时收窄中间内容，避免被侧栏盖住
                if (midW < tw) tw = midW;
                cx = midLeft + (midW - tw) / 2;
            }
            else
            {
                // 无侧栏时整窗居中
                tw = Math.Max(120, Math.Min(CENTER_W, w - 16));
                cx = (w - tw) / 2;
            }

            if (showLeft || showRight)
            {
                int rightX = SideRight(w);
                int listH = Math.Min(250, Math.Max(80, h - 28 - 34 - 6));
                _lstDeities.Height = listH;
                _lstOfferings.Height = listH;
                _lblOfferings.Location = new Point(rightX, 8);
                _lstOfferings.Location = new Point(rightX, 28);
                int sideBtnY = _lstDeities.Bottom + 4;
                _btnDeityNew.Location = new Point(SideLeft(), sideBtnY);
                _btnDeityDelete.Location = new Point(SideLeft() + 78, sideBtnY);
                _btnOfferingNew.Location = new Point(rightX, sideBtnY);
                _btnOfferingDelete.Location = new Point(rightX + 78, sideBtnY);
                // 速度条跟在右栏按钮下方；窗口太矮时隐藏，避免压到上贡按钮上
                if (_lblSpeed != null && _tbSpeed != null)
                {
                    int speedTop = sideBtnY + 28 + 10;
                    bool roomForSpeed = showRight && speedTop + 18 + 24 <= h - 8;
                    _lblSpeed.Visible = roomForSpeed;
                    _tbSpeed.Visible = roomForSpeed;
                    if (roomForSpeed)
                    {
                        // 窗口矮时缩短轨道，给齿轮让位
                        int speedW = SIDE_W;
                        if (_btnSettings != null)
                        {
                            int gearTop = Math.Max(0, h - _btnSettings.Height - 6);
                            int gearLeft = Math.Max(0, w - _btnSettings.Width - 6);
                            if (speedTop + 16 + 24 > gearTop)
                            {
                                int fit = gearLeft - 4 - rightX;
                                if (fit > 60 && fit < speedW) speedW = fit;
                            }
                        }
                        _lblSpeed.Width = speedW;
                        _tbSpeed.Width = speedW;
                        _lblSpeed.Location = new Point(rightX, speedTop);
                        _tbSpeed.Location = new Point(rightX, speedTop + 16);
                        // 采样标签那一条的亮度
                        Color speedFg = SettingsForeColorAt(rightX, speedTop, SIDE_W, 18);
                        _lblSpeed.ForeColor = speedFg;
                        // 文字是浅色 → 说明背景偏深，轨道也用浅色；反之用深色
                        _tbSpeed.TrackColor = speedFg.R > 130
                            ? Color.FromArgb(150, 255, 255, 255)
                            : Color.FromArgb(150, 40, 40, 40);
                        _lblSpeed.Refresh();
                        _tbSpeed.Invalidate();
                    }
                }
            }
            const int btnH = 28;          // 上贡/自动上贡按钮高度
            const int bottomMargin = 4;   // 按钮距窗口底部留白
            const int comboH = 21;        // 槽位下拉框高度
            const int slotsGap = 3;       // 槽位图片与下拉框之间
            const int slotsBtnGap = 8;    // 下拉框/图片与按钮行之间至少留出的间距

            int nameY = 6;
            int wishY = nameY + 24 + 4;
            int deity = (int)Math.Round(200 * scale);
            if (deity < 50) deity = 50;
            // 受供者图不能比自己所在的中间区还宽，否则会顶到侧栏上
            if (deity > tw) deity = tw;
            int deityY = wishY + 24 + 8;
            int titleY = deityY + deity + 5;
            int sepY = titleY + 24 + 6;
            int afterSepY = sepY + 14 + 4;

            int offW = (int)Math.Round(104 * scale);
            if (offW < 26) offW = 26;
            int offH = (int)Math.Round(100 * scale);
            if (offH < 25) offH = 25;
            // 三列贡品必须整排塞进中间区，否则第三列会越过右栏边界
            int maxOffW = (tw - 8) / 3;
            if (offW > maxOffW) offW = Math.Max(26, maxOffW);
            int gap = (tw - 3 * offW) / 4;
            if (gap < 2) gap = 2;

            // 按钮锚定底部，构成不可侵占的按钮行
            int btnY = Math.Max(0, h - bottomMargin - btnH);

            // 纵向空间不足时：先压扁贡品图，再隐藏图片，最后隐藏下拉框
            int slotsBottomLimit = btnY - slotsBtnGap;
            while (offH > 40 && afterSepY + offH + slotsGap + comboH > slotsBottomLimit)
                offH -= 2;

            // 图片只要放得下就显示（不要求连下拉框一起放下，否则会与按钮重叠）
            bool showOfferImgs = afterSepY + offH <= slotsBottomLimit;
            int afterSlotsY = showOfferImgs ? afterSepY + offH + slotsGap : afterSepY;

            bool showCombos = showOfferImgs
                && scale >= 0.55
                && afterSlotsY + comboH <= slotsBottomLimit;

            int slotsY = afterSepY;
            int combosY = afterSlotsY;

            // ---- 按上述坐标摆放控件 ----
            _txtDeityName.Width = tw;
            _txtDeityName.Location = new Point(cx, nameY);

            _txtWish.Width = tw;
            _txtWish.Location = new Point(cx, wishY);

            _pbDeity.Size = new Size(deity, deity);
            _pbDeity.Location = new Point(cx + (tw - deity) / 2, deityY);

            _txtDeityTitle.Width = tw;
            _txtDeityTitle.Location = new Point(cx, titleY);

            _sep.Width = tw;
            _sep.Location = new Point(cx, sepY);
            _sep.Visible = scale >= 0.5;

            for (int i = 0; i < 3; i++)
            {
                int sx = cx + gap + i * (offW + gap);
                _pbOfferingSlots[i].Size = new Size(offW, offH);
                _pbOfferingSlots[i].Location = new Point(sx, slotsY);
                _pbOfferingSlots[i].Visible = showOfferImgs;
            }

            for (int i = 0; i < 3; i++)
            {
                int sx = cx + gap + i * (offW + gap);
                _cmbOfferingSlots[i].Width = offW;
                _cmbOfferingSlots[i].Location = new Point(sx, combosY);
                _cmbOfferingSlots[i].Visible = showCombos;
            }

            // 窄窗口下自适应按钮宽度，保证两个按钮并排且始终完整在窗口内
            int btnW = Math.Min(90, (tw - 4) / 2);
            int btnGap = Math.Max(2, (tw - 2 * btnW) / 3);
            int autoX = cx + btnGap;
            int incenseX = cx + btnGap * 2 + btnW;

            // 极窄高度下按钮仍不可压到槽位图片上，必要时整体下移
            int buttonsY = btnY;
            if (showOfferImgs)
            {
                int slotsBottom = afterSepY + offH;
                if (buttonsY < slotsBottom) buttonsY = Math.Min(slotsBottom, Math.Max(0, h - btnH));
            }

            _btnAutoIncense.Location = new Point(autoX, buttonsY);
            _btnIncense.Location = new Point(incenseX, buttonsY);
            _btnAutoIncense.BringToFront();
            _btnIncense.BringToFront();

            // 齿轮固定在右下角，始终在最上层；窗口过窄时隐藏
            if (_btnSettings != null)
            {
                _btnSettingsShouldShow = w >= 360;
                _btnSettings.Visible = _btnSettingsShouldShow;
                if (_btnSettingsShouldShow)
                {
                    _btnSettings.Location = new Point(
                        Math.Max(0, w - _btnSettings.Width - 6),
                        Math.Max(0, h - _btnSettings.Height - 6));
                    _btnSettings.ForeColor = SettingsForeColorAt(
                        _btnSettings.Left, _btnSettings.Top, _btnSettings.Width);
                    _btnSettings.Refresh();
                }
            }

            // 放在最后：确保齿轮压在所有控件之上，不会被侧栏列表遮挡
            BringSettingsToFront();
        }

        private void BringSettingsToFront()
        {
            // 不能用 Control.Visible 判断（窗口未显示时恒为 false）
            if (_btnSettings != null && _btnSettingsShouldShow)
                _btnSettings.BringToFront();
        }

        // 左右侧栏的横坐标：侧栏宽 150，距边 10
        private const int SIDE_W = 150;
        private const int SIDE_MARGIN = 10;

        private static int SideLeft() { return SIDE_MARGIN; }

        private static int SideRight(int clientWidth) { return clientWidth - SIDE_MARGIN - SIDE_W; }

        // 齿轮前景色跟随其所在位置的背景明暗，避免在深色壁纸上“看不见”
        private Color SettingsForeColorAt(int x, int y, int size)
        {
            return SettingsForeColorAt(x, y, size, size);
        }

        // 采样一块矩形区域的平均亮度：宽高分开传，避免顺带采到下方的按钮
        private Color SettingsForeColorAt(int x, int y, int width, int height)
        {
            Image img = BackgroundImage;
            if (img == null || ClientSize.Width <= 0 || ClientSize.Height <= 0)
                return Color.FromArgb(90, 90, 90);

            var r = new Rectangle(x, y, Math.Max(1, width), Math.Max(1, height));
            r.Intersect(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
            if (r.Width <= 0 || r.Height <= 0) return Color.FromArgb(90, 90, 90);

            double sum = 0;
            int n = 0;
            // 背景为 Stretch：按比例换算到源图坐标后再采样
            float fx = (float)img.Width / ClientSize.Width;
            float fy = (float)img.Height / ClientSize.Height;
            var src = new Rectangle(
                (int)(r.Left * fx), (int)(r.Top * fy),
                Math.Max(1, (int)(r.Width * fx)), Math.Max(1, (int)(r.Height * fy)));
            src.Intersect(new Rectangle(0, 0, img.Width, img.Height));
            if (src.Width <= 0 || src.Height <= 0) return Color.FromArgb(90, 90, 90);

            using (var small = new Bitmap(4, 4, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var gg = Graphics.FromImage(small))
                    gg.DrawImage(img, new Rectangle(0, 0, 4, 4), src, GraphicsUnit.Pixel);

                // 一次性取出 16 个像素：比 16 次 GetPixel（每次都要跨 GDI+ 调用）快得多
                System.Drawing.Imaging.BitmapData data = small.LockBits(
                    new Rectangle(0, 0, 4, 4),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    for (int sy = 0; sy < 4; sy++)
                    {
                        IntPtr row = new IntPtr(data.Scan0.ToInt64() + (long)sy * data.Stride);
                        for (int sx = 0; sx < 4; sx++)
                        {
                            int argb = System.Runtime.InteropServices.Marshal.ReadInt32(row, sx * 4);
                            int b = argb & 0xFF;
                            int gg2 = (argb >> 8) & 0xFF;
                            int rr = (argb >> 16) & 0xFF;
                            sum += 0.299 * rr + 0.587 * gg2 + 0.114 * b;   // 感知亮度
                            n++;
                        }
                    }
                }
                finally
                {
                    small.UnlockBits(data);
                }
            }
            double luma = n > 0 ? sum / n : 255;
            return luma > 140 ? Color.FromArgb(60, 60, 60) : Color.FromArgb(235, 235, 235);
        }

        // ================================================================
        //  飘字渲染：整个主窗体只有一个分层窗口，逐像素 alpha
        // ================================================================

        // 一条飘字：文字、横向中心、起点与当前纵坐标、当前不透明度
        internal sealed class MeritText
        {
            public string Text;
            public float CenterX;
            public float StartY;
            public float Y;
            public float Opacity;
            // 文字宽度缓存：同一段文字只需测量一次，之后各帧复用
            public float Width;
            public bool WidthMeasured;
        }

        private class MeritOverlayForm : Form
        {
            [StructLayout(LayoutKind.Sequential)]
            private struct POINT { public int X; public int Y; }

            [StructLayout(LayoutKind.Sequential)]
            private struct SIZE { public int cx; public int cy; }

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private struct BLENDFUNCTION
            {
                public byte BlendOp;
                public byte BlendFlags;
                public byte SourceConstantAlpha;
                public byte AlphaFormat;
            }

            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
                ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc,
                int crKey, ref BLENDFUNCTION pblend, int dwFlags);

            [DllImport("user32.dll")]
            private static extern IntPtr GetDC(IntPtr hWnd);

            [DllImport("user32.dll")]
            private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

            [DllImport("gdi32.dll")]
            private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

            [DllImport("gdi32.dll")]
            private static extern bool DeleteDC(IntPtr hdc);

            [DllImport("gdi32.dll")]
            private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

            [DllImport("gdi32.dll")]
            private static extern bool DeleteObject(IntPtr hObject);

            private const int WS_EX_LAYERED = 0x00080000;
            private const int WS_EX_TRANSPARENT = 0x00000020;
            private const int WS_EX_NOACTIVATE = 0x08000000;
            private const int WS_EX_TOOLWINDOW = 0x00000080;
            private const int ULW_ALPHA = 0x00000002;
            private const byte AC_SRC_OVER = 0x00;
            private const byte AC_SRC_ALPHA = 0x01;

            // 每帧位移与淡出步长：与旧实现完全一致（30ms 一帧，约 1.65 秒走完）
            private const float STEP_Y = 2f;
            private const float STEP_OPACITY = 0.018f;
            private const float TRAVEL_LIMIT = 120f;

            public readonly List<MeritText> Items = new List<MeritText>();

            private readonly Form _owner;
            private Bitmap _surface;
            private Graphics _surfaceGraphics;
            private bool _visiblePushed;

            public MeritOverlayForm(Form owner)
            {
                _owner = owner;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                ShowIcon = false;
                StartPosition = FormStartPosition.Manual;
                Owner = owner;
                Location = owner.PointToScreen(Point.Empty);
                Size = owner.ClientSize;
                // 分层窗口的内容完全由 UpdateLayeredWindow 提供，自身的绘制不参与显示
                SetStyle(ControlStyles.Opaque, true);
            }

            // 不抢焦点：点击穿透且永不激活，避免挂机时把主窗体挤到后台
            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                    return cp;
                }
            }

            private static readonly Font MeritFont = new Font("Microsoft YaHei UI", 24F, FontStyle.Bold);
            // 每帧只改颜色（alpha 逐条不同），复用同一个画笔
            private static readonly SolidBrush MeritBrush = new SolidBrush(Color.Gold);

            public void Clear()
            {
                Items.Clear();
            }

            public void Add(string text, float centerX, float startY)
            {
                Items.Add(new MeritText
                {
                    Text = text,
                    CenterX = centerX,
                    StartY = startY,
                    Y = startY,
                    Opacity = 1f,
                });
            }

            // 推进一帧；返回 false 表示已全部结束，可以停止定时器
            public bool Tick()
            {
                for (int i = Items.Count - 1; i >= 0; i--)
                {
                    var it = Items[i];
                    it.Y -= STEP_Y;
                    it.Opacity -= STEP_OPACITY;
                    if (it.Y < it.StartY - TRAVEL_LIMIT || it.Opacity <= 0f)
                        Items.RemoveAt(i);
                }
                return Items.Count > 0;
            }

            // 超过上限时丢掉最老的一条
            public void TrimTo(int maxCount)
            {
                int extra = Items.Count - maxCount;
                if (extra > 0) Items.RemoveRange(0, extra);
            }

            // 把当前所有飘字合成到分层窗口
            public void Render()
            {
                if (_owner == null || _owner.IsDisposed || IsDisposed) return;

                Size want = _owner.ClientSize;
                if (want.Width <= 0 || want.Height <= 0) return;
                EnsureSurface(want);

                _surfaceGraphics.Clear(Color.Transparent);
                _surfaceGraphics.TextRenderingHint = TextRenderingHint.AntiAlias;

                for (int i = 0; i < Items.Count; i++)
                {
                    var it = Items[i];
                    int alpha = (int)(255f * it.Opacity);
                    if (alpha <= 0) continue;
                    if (alpha > 255) alpha = 255;

                    // 宽度只在第一帧量一次；之后每帧都 MeasureString 会在高倍速下白烧 CPU
                    if (!it.WidthMeasured)
                    {
                        it.Width = _surfaceGraphics.MeasureString(it.Text, MeritFont).Width;
                        it.WidthMeasured = true;
                    }

                    MeritBrush.Color = Color.FromArgb(alpha, 255, 215, 0);   // Gold
                    _surfaceGraphics.DrawString(it.Text, MeritFont, MeritBrush,
                        it.CenterX - it.Width / 2f, it.Y);
                }

                Push(want);
            }

            private void EnsureSurface(Size want)
            {
                if (_surface != null && _surface.Width == want.Width && _surface.Height == want.Height)
                    return;

                if (_surfaceGraphics != null) { _surfaceGraphics.Dispose(); _surfaceGraphics = null; }
                if (_surface != null) { _surface.Dispose(); _surface = null; }

                // 每次都新建到完全相同尺寸，避免残留上一帧的像素
                _surface = new Bitmap(want.Width, want.Height, PixelFormat.Format32bppArgb);
                _surfaceGraphics = Graphics.FromImage(_surface);
                Size = want;
            }

            // 逐像素 alpha 推送，不会有粉边
            private void Push(Size want)
            {
                Point dst = _owner.PointToScreen(Point.Empty);
                IntPtr hBitmap = IntPtr.Zero;
                IntPtr screenDc = IntPtr.Zero;
                IntPtr memDc = IntPtr.Zero;
                IntPtr oldObj = IntPtr.Zero;
                try
                {
                    hBitmap = _surface.GetHbitmap(Color.FromArgb(0));
                    screenDc = GetDC(IntPtr.Zero);
                    memDc = CreateCompatibleDC(screenDc);
                    oldObj = SelectObject(memDc, hBitmap);

                    var pptDst = new POINT { X = dst.X, Y = dst.Y };
                    var psize = new SIZE { cx = want.Width, cy = want.Height };
                    var pptSrc = new POINT { X = 0, Y = 0 };
                    var blend = new BLENDFUNCTION
                    {
                        BlendOp = AC_SRC_OVER,
                        BlendFlags = 0,
                        SourceConstantAlpha = 255,
                        AlphaFormat = AC_SRC_ALPHA,
                    };

                    UpdateLayeredWindow(Handle, screenDc, ref pptDst, ref psize,
                        memDc, ref pptSrc, 0, ref blend, ULW_ALPHA);
                    Location = dst;   // 与系统记录的位置保持一致，便于调试与验证
                }
                catch
                {
                    // 任何一步失败都不应影响主界面
                }
                finally
                {
                    if (oldObj != IntPtr.Zero) SelectObject(memDc, oldObj);
                    if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                    if (memDc != IntPtr.Zero) DeleteDC(memDc);
                    if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
                }
            }

            // 显示/隐藏由主窗体控制：没有飘字时隐藏，避免挂机时白占一个合成图层
            public void ShowLayer()
            {
                if (!_visiblePushed)
                {
                    _visiblePushed = true;
                    Show();
                }
            }

            public void HideLayer()
            {
                if (_visiblePushed)
                {
                    _visiblePushed = false;
                    Hide();
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    if (_surfaceGraphics != null) { _surfaceGraphics.Dispose(); _surfaceGraphics = null; }
                    if (_surface != null) { _surface.Dispose(); _surface = null; }
                }
                base.Dispose(disposing);
            }
        }
    // 真透明的列表控件：从窗体背景图上裁剪对应区域自绘
    private class FlatListBox : Control
    {
        public const int ItemHeight = 20;

        private const int statusH = 15;   // 底部预留状态条区域

        private readonly List<string> _items = new List<string>();
        private int _selectedIndex = -1;
        private bool _opaqueMode;
        private int _scroll;
        private bool _dragging;
        private int _dragStartY;
        private int _dragStartScroll;

        // 复用画笔：选中/未选中只有两种文字色，无需每帧每项 new
        private static readonly SolidBrush SelectedTextBrush = new SolidBrush(Color.White);
        private static readonly SolidBrush NormalTextBrush = new SolidBrush(Color.Black);
        private static readonly SolidBrush SelectedBackBrush = new SolidBrush(Color.FromArgb(80, 0, 100, 200));
        private static readonly SolidBrush OpaqueBackBrush = new SolidBrush(Color.White);
        private static readonly SolidBrush ScrollBarBrush = new SolidBrush(Color.FromArgb(140, 0, 0, 0));
        private static readonly SolidBrush ScrollTextBrush = new SolidBrush(Color.FromArgb(190, 0, 0, 0));
        // 焦点下划线用的是「选中文字色 + 120 alpha」，选中文字恒为白色，故可直接固化
        private static readonly Pen SelectedFocusPen = new Pen(Color.FromArgb(120, Color.White));

        // 背景裁剪缓存：尺寸与源区域不变时复用上一次的位图，避免每次重绘都分配 Width*Height
        private Bitmap _bgCache;
        private Image _bgCacheSrc;
        private Rectangle _bgCacheRect;
        private Size _bgCacheSize;

        public event EventHandler SelectedIndexChanged;

        public FlatListBox()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            TabStop = true;
        }

        public IList<string> Items { get { return _items; } }

        public bool OpaqueMode
        {
            get { return _opaqueMode; }
            set { _opaqueMode = value; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                int v = (value < -1 || value >= _items.Count) ? -1 : value;
                if (v == _selectedIndex) return;
                _selectedIndex = v;
                EnsureVisible();
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        public object SelectedItem
        {
            get { return _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null; }
        }

        public int Count { get { return _items.Count; } }

        public int IndexOf(string item) { return _items.IndexOf(item); }

        public void Add(string item)
        {
            int index = _items.Count;
            _items.Add(item ?? "");
            if (_selectedIndex < 0) SelectedIndex = index;   // 首项自动选中，保持与原 ListBox 行为一致
            Invalidate();
        }

        // 只替换某一项的文本（如受供者改名），不重排、不重载，选中项不会跳走
        internal void ReplaceItem(int index, string item)
        {
            if (index < 0 || index >= _items.Count) return;
            _items[index] = item ?? "";
            Invalidate();
        }

        // 按名字重排（改名后列表顺序才不会乱），选中项跟着原来的名字走
        internal void Reorder(IComparer<string> comparer)
        {
            string selected = SelectedItem as string;
            _items.Sort(comparer);
            _selectedIndex = selected == null ? -1 : _items.IndexOf(selected);
            EnsureVisible();
            Invalidate();
        }

        public void Clear()
        {
            _items.Clear();
            _selectedIndex = -1;
            _scroll = 0;
            Invalidate();
        }

        private int VisibleCount { get { return Math.Max(1, (Height - statusH) / ItemHeight); } }

        // 把滚动位置夹回合法范围：窗口放大后可见条数变多，原来的 _scroll 可能越过末尾，
        // 导致更新后第一项都是空白。以前只有滚轮/选中时才会夹取。
        private void ClampScroll()
        {
            int visible = VisibleCount;
            _scroll = Math.Max(0, Math.Min(_scroll, Math.Max(0, _items.Count - visible)));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClampScroll();
            Invalidate();
        }

        private void EnsureVisible()
        {
            if (_selectedIndex < 0)
            {
                _scroll = 0;
                return;
            }
            int visible = VisibleCount;
            if (_selectedIndex < _scroll) _scroll = _selectedIndex;
            else if (_selectedIndex >= _scroll + visible) _scroll = _selectedIndex - visible + 1;
            ClampScroll();
        }

        private int IndexAt(int y)
        {
            // 底部 statusH 那一条是「1-12/40」状态条，不属于任何条目。
            // 原来只判 y<0，点在状态条上会被算成最后一条可见项，凭空选中/切换受供者。
            if (y < 0 || y >= Height - statusH) return -1;
            int i = _scroll + y / ItemHeight;
            return (i >= 0 && i < _items.Count) ? i : -1;
        }

        // 供右键菜单使用：把指定 y 坐标处的条目选中
        internal void SelectItemAt(int y)
        {
            int i = IndexAt(y);
            if (i >= 0) SelectedIndex = i;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            // 先按点击位置算出目标条目：下面的 Focus() 会让名字输入框失焦并提交，
            // 提交里的 ReplaceItem+Reorder 会重排列表，之后再 IndexAt 就可能选中隔壁那个。
            int hit = IndexAt(e.Y);
            string hitName = hit >= 0 ? _items[hit] : null;

            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left) return;

            if (hitName != null)
            {
                int again = _items.IndexOf(hitName);
                if (again >= 0) { SelectedIndex = again; _dragging = false; return; }
            }
            _dragging = true;   // 空白处按住可拖动
            _dragStartY = e.Y;
            _dragStartScroll = _scroll;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging || (e.Button & MouseButtons.Left) == 0) return;
            _scroll = Math.Max(0, Math.Min(_dragStartScroll + (_dragStartY - e.Y) / ItemHeight,
                                          Math.Max(0, _items.Count - VisibleCount)));
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scroll = Math.Max(0, Math.Min(_scroll - Math.Sign(e.Delta),
                                          Math.Max(0, _items.Count - VisibleCount)));
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                case Keys.Home:
                case Keys.End:
                case Keys.PageUp:
                case Keys.PageDown:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_items.Count == 0) return;

            int index = _selectedIndex;
            switch (e.KeyCode)
            {
                case Keys.Up: index--; break;
                case Keys.Down: index++; break;
                case Keys.Home: index = 0; break;
                case Keys.End: index = _items.Count - 1; break;
                case Keys.PageUp: index -= VisibleCount; break;
                case Keys.PageDown: index += VisibleCount; break;
                default: return;
            }

            e.Handled = true;
            if (index < 0) index = 0;
            if (index > _items.Count - 1) index = _items.Count - 1;
            SelectedIndex = index;
        }

        // 背景动图换帧时由窗体调用：同一张 Image 引用里画面已经变了，
        // 裁剪缓存必须作废并重绘（否则列表那块背景会一直停在旧帧）。
        internal void InvalidateBackgroundCache()
        {
            if (_bgCache != null) { _bgCache.Dispose(); _bgCache = null; }
            _bgCacheSrc = null;
            if (IsHandleCreated && !IsDisposed) Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 关闭透明时用纯色底，保证文字在花哨背景图上依然可读
            if (_opaqueMode)
            {
                e.Graphics.FillRectangle(OpaqueBackBrush, ClientRectangle);
                return;
            }

            Image img = null;
            Size hostSize = Size.Empty;
            var form = FindForm();
            if (form != null)
            {
                img = form.BackgroundImage;
                hostSize = form.ClientSize;
            }

            if (img != null && hostSize.Width > 0 && hostSize.Height > 0)
            {
                // 窗体背景为 Stretch：按窗体客户区尺寸等比，取本控件所占的那一块
                float sx = (float)img.Width / hostSize.Width;
                float sy = (float)img.Height / hostSize.Height;
                var topLeft = form.PointToClient(PointToScreen(Point.Empty));
                var src = new Rectangle(
                    (int)Math.Round(topLeft.X * sx), (int)Math.Round(topLeft.Y * sy),
                    (int)Math.Round(Width * sx), (int)Math.Round(Height * sy));

                // 只在源图、源区域或控件尺寸变化时重建位图；重绘本身不再分配内存
                if (_bgCache == null || !ReferenceEquals(_bgCacheSrc, img)
                    || _bgCacheRect != src || _bgCacheSize != Size)
                {
                    if (_bgCache != null) { _bgCache.Dispose(); _bgCache = null; }
                    if (Width > 0 && Height > 0 && src.Width > 0 && src.Height > 0)
                    {
                        _bgCache = new Bitmap(Width, Height);
                        using (var g = Graphics.FromImage(_bgCache))
                            g.DrawImage(img, new Rectangle(0, 0, Width, Height), src, GraphicsUnit.Pixel);
                        _bgCacheSrc = img;
                        _bgCacheRect = src;
                        _bgCacheSize = Size;
                    }
                }

                if (_bgCache != null)
                {
                    e.Graphics.DrawImageUnscaled(_bgCache, 0, 0);
                    return;
                }
            }

            base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

            ClampScroll();   // 尺寸/条目数变化后保证从合法位置开始画
            int visible = VisibleCount;
            int last = Math.Min(_items.Count, _scroll + visible);

            for (int i = _scroll; i < last; i++)
            {
                int y = (i - _scroll) * ItemHeight;
                bool selected = (i == _selectedIndex);

                if (selected)
                    g.FillRectangle(SelectedBackBrush, 0, y, Width, ItemHeight);

                SolidBrush brush = selected ? SelectedTextBrush : NormalTextBrush;
                g.DrawString(_items[i], Font, brush, 3, y + 2);
                // 焦点提示：仅画一条下划线，避免在透明背景上出现不透明焦点框
                if (selected && Focused)
                {
                    g.DrawLine(SelectedFocusPen, 2, y + ItemHeight - 2, Width - 3, y + ItemHeight - 2);
                }
            }

            // 内容超出时的滚动条与计数
            if (_items.Count > visible)
            {
                int trackH = Math.Max(1, visible * ItemHeight);
                g.FillRectangle(Brushes.LightGray, Width - 3, 0, 3, trackH);
                int barH = Math.Max(12, trackH * visible / _items.Count);
                int barY = _items.Count > visible
                    ? (_scroll * (trackH - barH) / (_items.Count - visible))
                    : 0;
                g.FillRectangle(ScrollBarBrush, Width - 3, barY, 3, barH);
                g.DrawString((_scroll + 1) + "-" + last + "/" + _items.Count, Font, ScrollTextBrush, 3, Height - statusH);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _bgCache != null) { _bgCache.Dispose(); _bgCache = null; }
            base.Dispose(disposing);
        }
    }
    // 真透明的水平滑块：自绘轨道 + 圆形滑块
    private class FlatSlider : Control
    {
        private int _minimum;
        private int _maximum = 100;
        private int _value;
        private bool _dragging;

        private static readonly Pen FillPen = new Pen(Color.FromArgb(255, 255, 214, 92), 3f);
        private static readonly SolidBrush KnobBrush = new SolidBrush(Color.FromArgb(255, 255, 214, 92));

        // 轨道颜色可随背景明暗调整；只在实际变化时重建画笔，避免每个控件常驻一支 Pen
        private Color _trackColor = Color.FromArgb(120, 255, 255, 255);
        private Pen _trackPen;

        public event EventHandler ValueChanged;

        // 轨道颜色跟着背景切换：浅色壁纸上用白色轨道会几乎看不见
        public Color TrackColor
        {
            get { return _trackColor; }
            set
            {
                if (_trackColor == value) return;
                _trackColor = value;
                if (_trackPen != null) { _trackPen.Dispose(); _trackPen = null; }
                Invalidate();
            }
        }

        private Pen TrackPen
        {
            get
            {
                if (_trackPen == null) _trackPen = new Pen(_trackColor, 3f);
                return _trackPen;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _trackPen != null) { _trackPen.Dispose(); _trackPen = null; }
            base.Dispose(disposing);
        }

        public FlatSlider()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Size = new Size(150, 24);
            TabStop = false;
        }

        public int Minimum
        {
            get { return _minimum; }
            set { _minimum = value; if (_value < _minimum) Value = _minimum; Invalidate(); }
        }

        public int Maximum
        {
            get { return _maximum; }
            set { _maximum = value; if (_value > _maximum) Value = _maximum; Invalidate(); }
        }

        public int Value
        {
            get { return _value; }
            set
            {
                int v = Math.Max(_minimum, Math.Min(_maximum, value));
                if (v == _value) return;
                _value = v;
                Invalidate();
                var h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        // 轨道两端留出的半径，保证滑块在任何取值下都完整可见
        private int KnobRadius { get { return 7; } }

        private int TrackLeft { get { return KnobRadius + 1; } }

        private int TrackWidth { get { return Math.Max(1, Width - 2 * (KnobRadius + 1)); } }

        private float Ratio
        {
            get
            {
                int span = _maximum - _minimum;
                return span <= 0 ? 0f : (float)(_value - _minimum) / span;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int y = Height / 2;
            int x0 = TrackLeft;
            int x1 = TrackLeft + TrackWidth;
            int knobX = x0 + (int)Math.Round(TrackWidth * Ratio);

            g.DrawLine(TrackPen, x0, y, x1, y);
            if (knobX > x0) g.DrawLine(FillPen, x0, y, knobX, y);

            int r = KnobRadius;
            g.FillEllipse(KnobBrush, knobX - r, y - r, 2 * r, 2 * r);
        }

        private void SetValueFromX(int x)
        {
            int x0 = TrackLeft;
            int w = TrackWidth;
            float ratio = w <= 0 ? 0f : (float)(x - x0) / w;
            if (ratio < 0f) ratio = 0f;
            if (ratio > 1f) ratio = 1f;
            Value = _minimum + (int)Math.Round((_maximum - _minimum) * ratio);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if ((e.Button & MouseButtons.Left) == 0) return;
            _dragging = true;
            Focus();
            SetValueFromX(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging || (e.Button & MouseButtons.Left) == 0) return;
            SetValueFromX(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
        }

        // 滑块自身不可获得焦点外观，但需要接收方向键微调
        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Home:
                case Keys.End:
                case Keys.PageUp:
                case Keys.PageDown:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: Value = _value - 1; break;
                case Keys.Right: Value = _value + 1; break;
                case Keys.Home: Value = _minimum; break;
                case Keys.End: Value = _maximum; break;
                case Keys.PageUp: Value = _value + 5; break;
                case Keys.PageDown: Value = _value - 5; break;
                default: return;
            }
            e.Handled = true;
        }
    }

    // 内联编辑的单行文本框，自行绘制并处理按键
    private class FlatTextBox : Control
    {
        private string _inputText = "";
        private string _placeholder = "";
        private bool _isEditing;
        private string _editStartText = "";   // 本次编辑开始前的文本，ESC 用它取消输入
        private int _caret;          // 光标位置（字符索引）
        private int _selStart = -1;  // 全选等选区起点，-1 表示无选区
        private readonly List<string> _undoStack = new List<string>();   // 编辑期间的撤销历史
        private bool _dragSelecting;   // 鼠标按住拖动选字
        private const int UndoLimit = 50;

        // 绘制资源复用：正文只有「占位灰」与「正文黑」两种色，对齐方式也只有三种
        private static readonly SolidBrush PlaceholderBrush = new SolidBrush(Color.FromArgb(160, 160, 160));
        private static readonly SolidBrush InputTextBrush = new SolidBrush(Color.Black);
        private static readonly Pen CaretPen = new Pen(Color.Black);

        private static StringFormat CreateFormat(StringAlignment align)
        {
            return new StringFormat
            {
                Alignment = align,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap,
            };
        }

        private static readonly StringFormat NearFormat = CreateFormat(StringAlignment.Near);
        private static readonly StringFormat CenterFormat = CreateFormat(StringAlignment.Center);
        private static readonly StringFormat FarFormat = CreateFormat(StringAlignment.Far);

        public FlatTextBox()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            TabStop = true;
        }

        // 文本内容变化时通知外部（用户输入、粘贴、退格与程序赋值都会触发），
        // 供 Form1 把「头衔」「心愿」这类内容即时写回磁盘。
        public event EventHandler InputTextChanged;

        private void NotifyInputTextChanged()
        {
            Invalidate();
            EventHandler handler = InputTextChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        // 用户「提交」了文本（回车或离开输入框）时通知外部。
        // 用于改名这类要按整体生效的操作，而不是每敲一个字就动一次磁盘。
        public event EventHandler InputCommitted;

        private void NotifyInputCommitted()
        {
            EventHandler handler = InputCommitted;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        public string InputText
        {
            get { return _inputText; }
            set
            {
                string next = value ?? "";
                if (string.Equals(_inputText, next, StringComparison.Ordinal)) return;   // 内容没变就不打扰调用方
                _inputText = next;
                if (_caret > _inputText.Length) _caret = _inputText.Length;
                if (_caret < 0) _caret = 0;
                // 文本被程序改写后旧选区可能已经越界，留着会让下次打字/删除/复制抛 ArgumentOutOfRangeException
                if (_selStart > _inputText.Length) _selStart = -1;
                NotifyInputTextChanged();
            }
        }

        public string Placeholder
        {
            get { return _placeholder; }
            set { _placeholder = value ?? ""; Invalidate(); }
        }

        public HorizontalAlignment TextAlign { get; set; }

        // 选区两端都必须落在当前文本范围内；否则复制/删除会越界把程序打崩
        private bool HasSelection
        {
            get
            {
                return _selStart >= 0 && _selStart <= _inputText.Length
                    && _caret >= 0 && _caret <= _inputText.Length
                    && _selStart != _caret;
            }
        }

        // 取当前选区；越界时当作没有选区并清掉旧下标
        private bool TryGetSelection(out int start, out int length)
        {
            start = 0;
            length = 0;
            if (!HasSelection) return false;
            start = Math.Min(_selStart, _caret);
            length = Math.Abs(_caret - _selStart);
            if (length <= 0 || start + length > _inputText.Length)
            {
                _selStart = -1;
                return false;
            }
            return true;
        }

        private void DeleteSelection()
        {
            int a, n;
            if (!TryGetSelection(out a, out n)) return;
            PushUndo();
            _inputText = _inputText.Remove(a, n);
            _caret = a;
            _selStart = -1;
            NotifyInputTextChanged();
        }

        private void PushUndo()
        {
            if (_undoStack.Count > 0 && string.Equals(_undoStack[_undoStack.Count - 1], _inputText, StringComparison.Ordinal))
                return;
            _undoStack.Add(_inputText);
            if (_undoStack.Count > UndoLimit) _undoStack.RemoveAt(0);
        }

        // 开始编辑：光标置于末尾；若原本为空则显示占位文字（此处不再绘制占位）
        private void BeginEditing()
        {
            _isEditing = true;
            _editStartText = _inputText;
            _selStart = -1;
            _caret = _inputText.Length;
            _undoStack.Clear();   // 撤销只在本次编辑内有效
            Invalidate();
        }

        private void CommitEditing()
        {
            if (!_isEditing) return;
            _isEditing = false;
            _selStart = -1;
            Invalidate();
        }

        // 按横坐标找最近的字符位置（把点击位置换算成光标索引）
        private int IndexAtPoint(int x)
        {
            if (string.IsNullOrEmpty(_inputText)) return 0;
            using (var g = CreateGraphics())
            {
                float left = 0;
                float full = g.MeasureString(_inputText, Font).Width;
                if (TextAlign == HorizontalAlignment.Center) left = (Width - full) / 2f;
                else if (TextAlign == HorizontalAlignment.Right) left = Width - full;

                int best = 0;
                float bestDist = float.MaxValue;
                for (int i = 0; i <= _inputText.Length; i++)
                {
                    float w = g.MeasureString(_inputText.Substring(0, i), Font).Width;
                    float dist = Math.Abs(left + w - x);
                    if (dist < bestDist) { bestDist = dist; best = i; }
                }
                return best;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            Focus();
            if (!_isEditing) BeginEditing();

            // 点在文字上就把光标挪过去，并开始一次可拖动的选区
            if (e.Button == MouseButtons.Left)
            {
                _caret = IndexAtPoint(e.X);
                _selStart = _caret;
                _dragSelecting = true;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragSelecting || (e.Button & MouseButtons.Left) == 0) return;
            _caret = IndexAtPoint(e.X);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragSelecting = false;
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (!_isEditing) BeginEditing();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            if (!_isEditing) return;
            CommitEditing();
            if (!IsDisposed && !Disposing) NotifyInputCommitted();
        }

        private bool IsHandledKey(Keys k)
        {
            switch (k)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Home:
                case Keys.End:
                case Keys.Back:
                case Keys.Delete:
                case Keys.Enter:
                    return true;
            }
            return false;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (IsHandledKey(keyData & Keys.KeyCode)) return true;
            if ((keyData & Keys.Control) == Keys.Control)
            {
                Keys k = keyData & Keys.KeyCode;
                if (k == Keys.A || k == Keys.C || k == Keys.X || k == Keys.Z) return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!_isEditing || char.IsControl(e.KeyChar)) return;

            if (HasSelection) DeleteSelection();
            else PushUndo();   // 撤销一步回到敲这个字之前
            if (_caret > _inputText.Length) _caret = _inputText.Length;
            _inputText = _inputText.Insert(_caret, e.KeyChar.ToString());
            _caret++;
            e.Handled = true;
            NotifyInputTextChanged();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!_isEditing) { if (IsHandledKey(e.KeyCode)) e.Handled = true; return; }

            // 全选
            if (e.KeyCode == Keys.A && e.Control) { _selStart = 0; _caret = _inputText.Length; e.Handled = true; Invalidate(); return; }

            // 复制 / 剪切 / 撤销
            if (e.Control)
            {
                int selStart, selLen;
                string selected = TryGetSelection(out selStart, out selLen) ? _inputText.Substring(selStart, selLen) : null;
                if (e.KeyCode == Keys.C && selected != null)
                {
                    try { Clipboard.SetText(selected); } catch { }
                    e.Handled = true;
                    return;
                }
                if (e.KeyCode == Keys.X && selected != null)
                {
                    try { Clipboard.SetText(selected); } catch { }
                    DeleteSelection();
                    e.Handled = true;
                    Invalidate();
                    return;
                }
                if (e.KeyCode == Keys.Z)
                {
                    if (_undoStack.Count > 0)
                    {
                        _inputText = _undoStack[_undoStack.Count - 1];
                        _undoStack.RemoveAt(_undoStack.Count - 1);
                        _selStart = -1;
                        _caret = _inputText.Length;
                        NotifyInputTextChanged();
                    }
                    e.Handled = true;
                    return;
                }
            }

            switch (e.KeyCode)
            {
                case Keys.Left:
                    _selStart = -1;
                    if (_caret > 0) _caret--;
                    e.Handled = true;
                    break;
                case Keys.Right:
                    _selStart = -1;
                    if (_caret < _inputText.Length) _caret++;
                    e.Handled = true;
                    break;
                case Keys.Home:
                    _selStart = -1; _caret = 0; e.Handled = true; break;
                case Keys.End:
                    _selStart = -1; _caret = _inputText.Length; e.Handled = true; break;
                case Keys.Back:
                    if (HasSelection) DeleteSelection();
                    else if (_caret > 0)
                    {
                        PushUndo();
                        _inputText = _inputText.Remove(_caret - 1, 1);
                        _caret--;
                    }
                    e.Handled = true;
                    NotifyInputTextChanged();
                    break;
                case Keys.Delete:
                    if (HasSelection) DeleteSelection();
                    else if (_caret < _inputText.Length) { PushUndo(); _inputText = _inputText.Remove(_caret, 1); }
                    e.Handled = true;
                    NotifyInputTextChanged();
                    break;
                case Keys.Enter:
                    CommitEditing();
                    NotifyInputCommitted();
                    var f = FindForm();
                    if (f != null) f.Select();
                    e.Handled = true;
                    break;
                case Keys.Escape:
                    // ESC 是取消：退回本次编辑前的内容，别留一个「显示改了但没生效」的名字
                    if (!string.Equals(_inputText, _editStartText, StringComparison.Ordinal))
                    {
                        _inputText = _editStartText;
                        _caret = _inputText.Length;
                        NotifyInputTextChanged();
                    }
                    CommitEditing();
                    // 焦点还在输入框里：重新进入编辑态并以回退后的文字作为新起点，
                    // 否则接下来打字会被 OnKeyPress/OnKeyDown 的 !_isEditing 分支直接忽略。
                    BeginEditing();
                    e.Handled = true;
                    break;
                default:
                    // Ctrl+V 粘贴
                    if (e.KeyCode == Keys.V && e.Control)
                    {
                        try
                        {
                            string pasted = Clipboard.GetText();
                            if (!string.IsNullOrEmpty(pasted))
                            {
                                if (HasSelection) DeleteSelection();
                                else PushUndo();
                                _inputText = _inputText.Insert(
                                    Math.Min(_caret, _inputText.Length), pasted.Replace("\r", "").Replace("\n", ""));
                                _caret += pasted.Replace("\r", "").Replace("\n", "").Length;
                                if (_caret > _inputText.Length) _caret = _inputText.Length;
                            }
                        }
                        catch { }
                        e.Handled = true;
                        NotifyInputTextChanged();
                    }
                    break;
            }
            Invalidate();
        }

        // 未编辑时显示（自身文字 or 灰色占位）；编辑时不显示占位，避免与输入内容叠加
        private string DisplayText()
        {
            if (_isEditing) return _inputText;
            return string.IsNullOrEmpty(_inputText) ? _placeholder : _inputText;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            string display = DisplayText();
            if (string.IsNullOrEmpty(display)) return;

            bool placeholder = !_isEditing && string.IsNullOrEmpty(_inputText);
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

            StringFormat sf = TextAlign == HorizontalAlignment.Left ? NearFormat
                            : TextAlign == HorizontalAlignment.Right ? FarFormat
                            : CenterFormat;

            // 编辑中文本可能比框宽：让内容跟着光标横向滚动，
            // 否则超出的部分会被 DrawString 裁掉，正在输入的字看不见。
            int offset = 0;
            if (_isEditing && TextAlign == HorizontalAlignment.Left)
            {
                float full = g.MeasureString(_inputText, Font).Width;
                if (full > Width)
                {
                    float head = g.MeasureString(_inputText.Substring(0, Math.Max(0, Math.Min(_caret, _inputText.Length))), Font).Width;
                    int max = (int)Math.Max(0, full - Width + 6);
                    offset = (int)Math.Max(0, Math.Min(max, head - (Width - 6)));
                }
            }

            System.Drawing.Region oldClip = g.Clip;
            g.SetClip(ClientRectangle, System.Drawing.Drawing2D.CombineMode.Replace);
            if (offset > 0) g.TranslateTransform(-offset, 0);
            g.DrawString(display, Font, placeholder ? PlaceholderBrush : InputTextBrush, ClientRectangle, sf);

            // 编辑中绘制光标
            if (_isEditing && Focused)
            {
                string head = _inputText.Substring(0, Math.Max(0, Math.Min(_caret, _inputText.Length)));
                float headWidth = g.MeasureString(head, Font).Width;
                float fullWidth = g.MeasureString(_inputText, Font).Width;
                float left;
                if (TextAlign == HorizontalAlignment.Left) left = 0;
                else if (TextAlign == HorizontalAlignment.Right) left = Width - fullWidth - 2;
                else left = (Width - fullWidth) / 2f;
                left += headWidth;
                if (left >= 0 && left <= Width)
                    g.DrawLine(CaretPen, left, 4, left, Height - 4);
            }

            if (offset > 0) g.TranslateTransform(offset, 0);
            g.Clip = oldClip;
            oldClip.Dispose();
        }
    }

        // ================================================================
        //  Auto cutout - 右键图片自动抠图（只去成片的白底或黑底）
        //  纯 GDI+ 像素处理，不引外部依赖；识别不到就报错并保留原图，不产出半成品。
        // ================================================================

        private void PbOfferingSlot_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || sender == null) return;
            int slotIndex = -1;
            for (int i = 0; i < 3; i++)
                if (ReferenceEquals(_pbOfferingSlots[i], sender)) { slotIndex = i; break; }
            if (slotIndex < 0) return;
            BuildOfferingSlotMenu(slotIndex).Show(_pbOfferingSlots[slotIndex], e.Location);
        }

        // 右键贡品槽位图片：对该槽位当前选中的贡品做自动抠图。
        internal ContextMenuStrip BuildOfferingSlotMenu(int slotIndex)
        {
            var menu = new ContextMenuStrip();
            string name = null;
            if (slotIndex >= 0 && slotIndex < 3 && _cmbOfferingSlots[slotIndex] != null)
                name = _cmbOfferingSlots[slotIndex].SelectedItem as string;

            var cutout = new ToolStripMenuItem(T("自动抠图（去白/黑底）", "Auto cutout (remove white/black background)"));
            cutout.Enabled = !string.IsNullOrEmpty(name) && FindImageFile(_offeringsFolder, name) != null;
            string cutoutName = name;
            cutout.Click += (s, e) => RunOfferingAutoCutout(cutoutName);
            menu.Items.Add(cutout);
            return menu;
        }

        private void RunDeityAutoCutout(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            ShowCutoutResult(ApplyAutoCutoutToDeity(name));
        }

        private void RunOfferingAutoCutout(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            ShowCutoutResult(ApplyAutoCutoutToOffering(name));
        }

        private void ShowCutoutResult(CutoutApplyResult res)
        {
            if (res == null) return;
            if (res.Success)
            {
                string colorWord = res.RemovedWhite ? T("白色", "white") : T("黑色", "black");
                MessageBox.Show(string.Format(
                    T("已自动去除{0}背景（{1} 个像素）。\n\n透明图片已保存为：\n{2}\n\n原图已备份到：\n{3}",
                      "Removed the {0} background automatically ({1} pixels).\n\nTransparent image saved as:\n{2}\n\nOriginal image backed up to:\n{3}"),
                    colorWord, res.RemovedPixels, res.OutputPath, res.BackupPath),
                    T("自动抠图", "Auto cutout"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (!string.IsNullOrEmpty(res.Error))
            {
                MessageBox.Show(res.Error, T("自动抠图", "Auto cutout"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        // 对当前选中的受供者头像自动抠图；成功后若仍是同一人，立即刷新头像预览（列表名字不变）。
        internal CutoutApplyResult ApplyAutoCutoutToDeity(string name)
        {
            if (string.IsNullOrEmpty(name))
                return CutoutFailure(T("请先选择一个受供者。", "Select a deity first."));
            string file = FindDeityImage(name);
            if (file == null || !File.Exists(file))
                return CutoutFailure(T("找不到受供者图片，可能已被移动或删除。", "Deity image not found; it may have been moved or deleted."));

            CutoutApplyResult res = ApplyCutoutToFile(file);
            if (!res.Success) return res;

            try
            {
                if (string.Equals(CurrentDeityName(), name, StringComparison.Ordinal))
                {
                    Image img = LoadImageUnlocked(res.OutputPath);
                    SetDeityPicture(null, img);
                    _currentDeityFile = res.OutputPath;
                }
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.Error = string.Format(T("透明图片已保存，但刷新头像预览失败：{0}\n\n新文件：{1}", "The transparent image was saved, but refreshing the preview failed: {0}\n\nNew file: {1}"), ex.Message, res.OutputPath);
                return res;
            }

            WriteCutoutLog("受供者 " + name, res);
            return res;
        }

        // 对指定贡品自动抠图；成功后刷新贡品列表、三个槽位与列表选中项（名字不变，只是文件变成 .png）。
        internal CutoutApplyResult ApplyAutoCutoutToOffering(string name)
        {
            if (string.IsNullOrEmpty(name))
                return CutoutFailure(T("请先选择一个贡品。", "Select an offering first."));
            string file = FindImageFile(_offeringsFolder, name);
            if (file == null || !File.Exists(file))
                return CutoutFailure(T("找不到贡品图片，可能已被移动或删除。", "Offering image not found; it may have been moved or deleted."));

            CutoutApplyResult res = ApplyCutoutToFile(file);
            if (!res.Success) return res;

            try
            {
                string selectedName = _lstOfferings.SelectedItem as string;
                int selectedIndex = _lstOfferings.SelectedIndex;
                _currentOfferingFile = null;
                bool oldSuppress = _suppressListEvents;
                _suppressListEvents = true;
                try
                {
                    LoadOfferings();
                    RefreshOfferingCombos();
                    // 下拉框重建后逐槽重新载入图片：旧 .jpg 已被换成了同名 .png
                    for (int i = 0; i < 3; i++) OfferingCombo_SelectedIndexChanged(i);
                }
                finally
                {
                    _suppressListEvents = oldSuppress;
                }

                // 先在原索引恢复（同名不同扩展的列表项也能回到用户点的那一项），索引失效时才按名字找。
                if (selectedIndex >= 0 && selectedIndex < _lstOfferings.Items.Count)
                {
                    _lstOfferings.SelectedIndex = selectedIndex;
                }
                else if (selectedName != null)
                {
                    int sel = _lstOfferings.Items.IndexOf(selectedName);
                    if (sel >= 0) _lstOfferings.SelectedIndex = sel;
                }
                // LoadOfferings 在抑制事件期间重新选中后会记住 _selectedIndex；若目标项恰好已是该项，
                // 再赋同一个 SelectedIndex 不会触发 SelectedIndexChanged，这里显式同步当前贡品文件。
                string currentName = _lstOfferings.SelectedItem as string;
                _currentOfferingFile = currentName == null ? null : FindImageFile(_offeringsFolder, currentName);
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.Error = string.Format(T("透明图片已保存，但刷新贡品列表失败：{0}\n\n新文件：{1}\n原图备份：{2}", "The transparent image was saved, but refreshing the offering list failed: {0}\n\nNew file: {1}\nBackup: {2}"), ex.Message, res.OutputPath, res.BackupPath);
                return res;
            }

            WriteCutoutLog("贡品 " + name, res);
            return res;
        }

        private static CutoutApplyResult CutoutFailure(string message)
        {
            var res = new CutoutApplyResult();
            res.Error = message;
            return res;
        }

        private void WriteCutoutLog(string subject, CutoutApplyResult res)
        {
            try
            {
                WriteLog("自动抠图: " + subject + " -> " + res.OutputPath + " | " + (res.RemovedWhite ? "去白底" : "去黑底") + " | 去除像素 " + res.RemovedPixels + " | 备份 " + res.BackupPath);
            }
            catch { }
        }

        // 把图片文件换成透明 PNG：原图移进 Assets\cutout_backups 备份，再原子换入新文件；任何一步失败都尽量回滚原图。
        private CutoutApplyResult ApplyCutoutToFile(string originalPath)
        {
            var res = new CutoutApplyResult();
            try
            {
                if (string.IsNullOrEmpty(originalPath) || !File.Exists(originalPath))
                {
                    res.Error = T("找不到要抠图的图片文件，可能已被移动或删除。", "Image file not found; it may have been moved or deleted.");
                    return res;
                }

                // 多帧 GIF 的每帧有独立调色板/局部帧叠加，重建成本高且容易出错，先明确拒绝。
                // 按内容解码而不是按扩展名判断：多帧 GIF 改名成 .png/.jpg 后同样要拦住，
                // 否则会被当成静态图只抠首帧，原动画被悄悄换掉。
                GifAnimation gif = GifAnimation.TryLoad(originalPath);
                if (gif != null)
                {
                    gif.Dispose();
                    res.Error = T("GIF 动图暂不支持自动抠图，请换成静态图片后再试。", "Animated GIFs are not supported for auto cutout yet. Please use a static image.");
                    return res;
                }

                string dir = Path.GetDirectoryName(originalPath);
                string baseName = Path.GetFileNameWithoutExtension(originalPath);
                string destPath = Path.Combine(dir, baseName + ".png");
                bool samePath = string.Equals(originalPath, destPath, StringComparison.OrdinalIgnoreCase);
                if (!samePath && (File.Exists(destPath) || Directory.Exists(destPath)))
                {
                    res.Error = string.Format(T("同目录已有同名文件或文件夹 {0}，为避免覆盖，图片未修改。", "A file or folder named {0} already exists in the same folder; the image was not changed to avoid overwriting it."), Path.GetFileName(destPath));
                    return res;
                }

                string tempPath = Path.Combine(dir, "." + baseName + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".cutout.tmp");
                bool white = false;
                int removed = 0;
                try
                {
                    using (Image src = LoadImageUnlocked(originalPath))
                    {
                        Bitmap cutout;
                        string error = null;
                        if (!TryAutoCutout(src, out cutout, out white, out removed, out error))
                        {
                            res.Error = error;
                            return res;
                        }
                        try { cutout.Save(tempPath, ImageFormat.Png); }
                        finally { cutout.Dispose(); }
                    }

                    // 备份集中放在 Assets\cutout_backups，不放进 Deities/Offerings，免得被当成素材。
                    string backupDir = Path.Combine(_resourcesFolder, "cutout_backups");
                    Directory.CreateDirectory(backupDir);
                    string backupName = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + "_" + Path.GetFileName(originalPath);
                    string backupPath = Path.Combine(backupDir, backupName);

                    bool movedOriginal = false;
                    try
                    {
                        File.Move(originalPath, backupPath);
                        movedOriginal = true;
                        File.Move(tempPath, destPath);
                    }
                    catch (Exception ex)
                    {
                        // 只有原图真的移回原路径才算恢复成功；原路径被外部重建或备份不见时不能谎报已恢复。
                        bool restored = !movedOriginal;
                        if (movedOriginal)
                        {
                            try
                            {
                                if (File.Exists(backupPath) && !File.Exists(originalPath))
                                {
                                    File.Move(backupPath, originalPath);
                                    restored = true;
                                }
                            }
                            catch { restored = false; }
                        }
                        if (restored)
                            res.Error = string.Format(T("保存透明图片失败：{0}", "Failed to save the transparent image: {0}"), ex.Message);
                        else
                            res.Error = string.Format(T("保存透明图片失败：{0}\n原图备份位置：{1}", "Failed to save the transparent image: {0}\nOriginal image backup location: {1}"), ex.Message, backupPath);
                        return res;
                    }
                    finally
                    {
                        try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                    }

                    res.Success = true;
                    res.RemovedWhite = white;
                    res.RemovedPixels = removed;
                    res.OutputPath = destPath;
                    res.BackupPath = backupPath;
                    return res;
                }
                finally
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                }
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.Error = string.Format(T("自动抠图失败：{0}", "Auto cutout failed: {0}"), ex.Message);
                return res;
            }
        }

        // 纯像素处理：只选白底或黑底其中一种主背景，从四边与背景连通的区域做 4 邻域洪泛；
        // 再紧贴背景做最多两圈「中性灰过渡像素」羽化。识别不到、整图同色或已经是透明底时返回 false，
        // 原图与 source 都不动，out cutout 为 null。removedPixels 为洪泛掉的实心背景像素数。
        internal static bool TryAutoCutout(Image source, out Bitmap cutout, out bool removedWhite, out int removedPixels, out string error)
        {
            cutout = null;
            removedWhite = false;
            removedPixels = 0;
            error = null;
            if (source == null) { error = T("找不到图片。", "Image not found."); return false; }

            int w = source.Width;
            int h = source.Height;
            if (w <= 0 || h <= 0 || (long)w * h > 16000000)
            {
                error = T("图片尺寸不受支持（最大 1600 万像素）。", "Unsupported image size (16 megapixels max).");
                return false;
            }

            Bitmap bmp = null;
            try
            {
                bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(source, new Rectangle(0, 0, w, h));
                }

                int n = w * h;
                int[] px = new int[n];
                Rectangle rect = new Rectangle(0, 0, w, h);
                BitmapData bd = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < h; y++)
                        Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), px, y * w, w);
                }
                finally { bmp.UnlockBits(bd); }

                // 统计四条边：有多少近纯白/近纯黑的像素，以及图片是不是本来就带透明底。
                bool[] border = new bool[n];
                for (int x = 0; x < w; x++) { border[x] = true; border[(h - 1) * w + x] = true; }
                for (int y = 0; y < h; y++) { border[y * w] = true; border[y * w + w - 1] = true; }
                int borderTotal = 0, opaque = 0, transparent = 0, strongW = 0, strongB = 0;
                for (int i = 0; i < n; i++)
                {
                    if (!border[i]) continue;
                    borderTotal++;
                    int p = px[i];
                    int a = (p >> 24) & 255;
                    if (a < 128) { transparent++; continue; }
                    opaque++;
                    int r = (p >> 16) & 255, gg = (p >> 8) & 255, b = p & 255;
                    int mn = Math.Min(r, Math.Min(gg, b));
                    int mx = Math.Max(r, Math.Max(gg, b));
                    int spread = mx - mn;
                    if (mn >= 235 && spread <= 26) strongW++;
                    if (mx <= 24 && spread <= 20) strongB++;
                }

                if (opaque == 0 || transparent * 2 >= borderTotal)
                {
                    error = T("这张图片已经是透明背景，不需要抠图。", "This image already has a transparent background; no cutout is needed.");
                    bmp.Dispose();
                    return false;
                }

                bool white;
                if (strongW >= strongB && strongW * 100 >= opaque * 35) white = true;
                else if (strongB > strongW && strongB * 100 >= opaque * 35) white = false;
                else
                {
                    error = T("没有识别到成片的白底或黑底，图片未修改。", "No solid white or black background was detected; the image was not changed.");
                    bmp.Dispose();
                    return false;
                }

                // 只从边缘起洪泛与边缘连通的同色背景：画面内部同色的主体/高光/眼睛不会被吃掉。
                bool[] bg = new bool[n];
                int[] queue = new int[n];
                int head = 0, tail = 0;
                for (int i = 0; i < n; i++)
                {
                    if (border[i] && IsCutoutCore(px[i], white)) { bg[i] = true; queue[tail++] = i; }
                }
                while (head < tail)
                {
                    int idx = queue[head++];
                    int x = idx % w;
                    int y = idx / w;
                    if (x > 0) CutoutEnqueue(idx - 1, px, bg, queue, ref tail, white);
                    if (x < w - 1) CutoutEnqueue(idx + 1, px, bg, queue, ref tail, white);
                    if (y > 0) CutoutEnqueue(idx - w, px, bg, queue, ref tail, white);
                    if (y < h - 1) CutoutEnqueue(idx + w, px, bg, queue, ref tail, white);
                }
                if (tail == 0)
                {
                    error = T("没有识别到与边缘连通的成片白底或黑底，图片未修改。", "No solid white or black background connected to the edges was detected; the image was not changed.");
                    bmp.Dispose();
                    return false;
                }
                for (int i = 0; i < n; i++) if (bg[i]) px[i] = px[i] & 0x00FFFFFF;

                // 白/黑底与主体之间的抗锯齿过渡像素：只处理紧挨背景、颜色接近中性的灰阶，按亮度给半透明。
                bool[] fringe = new bool[n];
                for (int pass = 0; pass < 2; pass++)
                {
                    // 每轮只认上一轮结束时的背景/过渡圈，避免同一轮里刚标上的过渡像素继续向内扩散
                    bool[] prevFringe = (bool[])fringe.Clone();
                    bool changed = false;
                    for (int i = 0; i < n; i++)
                    {
                        if (bg[i] || fringe[i]) continue;
                        int p = px[i];
                        int a = (p >> 24) & 255;
                        if (a < 128) continue;
                        if (!HasCutoutNeighbor(i, w, h, bg, prevFringe)) continue;
                        int newAlpha;
                        if (!TryCutoutFeather(p, white, out newAlpha)) continue;
                        px[i] = (newAlpha << 24) | (p & 0x00FFFFFF);
                        fringe[i] = true;
                        changed = true;
                    }
                    if (!changed) break;
                }

                int opaqueLeft = 0;
                for (int i = 0; i < n; i++) if (((px[i] >> 24) & 255) > 0) opaqueLeft++;
                if (opaqueLeft == 0)
                {
                    error = T("整张图片都是白色或黑色背景，没有找到可保留的主体，图片未修改。", "The whole image is white or black background, so no subject was left to keep; the image was not changed.");
                    bmp.Dispose();
                    return false;
                }

                bd = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < h; y++)
                        Marshal.Copy(px, y * w, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), w);
                }
                finally { bmp.UnlockBits(bd); }

                cutout = bmp;
                removedWhite = white;
                removedPixels = tail;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                if (bmp != null) { try { bmp.Dispose(); } catch { } }
                cutout = null;
                error = string.Format(T("自动抠图失败：{0}", "Auto cutout failed: {0}"), ex.Message);
                return false;
            }
        }

        // 背景核心色：不透明、接近纯白/纯黑且 RGB 三通道足够接近（容忍 JPEG 压缩噪声）。
        private static bool IsCutoutCore(int p, bool white)
        {
            if (((p >> 24) & 255) < 128) return false;
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            int mn = Math.Min(r, Math.Min(g, b));
            int mx = Math.Max(r, Math.Max(g, b));
            int spread = mx - mn;
            if (white) return mn >= 235 && spread <= 26;
            return mx <= 24 && spread <= 20;
        }

        private static void CutoutEnqueue(int idx, int[] px, bool[] bg, int[] queue, ref int tail, bool white)
        {
            if (bg[idx] || !IsCutoutCore(px[idx], white)) return;
            bg[idx] = true;
            queue[tail++] = idx;
        }

        private static bool HasCutoutNeighbor(int idx, int w, int h, bool[] bg, bool[] fringe)
        {
            int x = idx % w;
            int y = idx / w;
            if (x > 0 && (bg[idx - 1] || fringe[idx - 1])) return true;
            if (x < w - 1 && (bg[idx + 1] || fringe[idx + 1])) return true;
            if (y > 0 && (bg[idx - w] || fringe[idx - w])) return true;
            if (y < h - 1 && (bg[idx + w] || fringe[idx + w])) return true;
            return false;
        }

        // 过渡像素：白底取 201..234 的中性浅灰（越接近白越透明），黑底取 25..54 的中性深灰（越接近黑越透明）。
        // 只动与背景相邻的一两圈，浅色/暗色的彩色主体（通道差大）不会被误伤。
        private static bool TryCutoutFeather(int p, bool white, out int newAlpha)
        {
            newAlpha = 255;
            int a = (p >> 24) & 255;
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            int mn = Math.Min(r, Math.Min(g, b));
            int mx = Math.Max(r, Math.Max(g, b));
            int spread = mx - mn;
            double factor;
            if (white)
            {
                if (mn < 190 || spread > 24) return false;
                factor = (255.0 - mn) / 55.0;
            }
            else
            {
                if (mx > 65 || mx <= 24 || spread > 24) return false;
                factor = mx / 55.0;
            }
            if (factor < 0) factor = 0;
            if (factor > 1) factor = 1;
            int na = (int)Math.Round(a * factor);
            if (na < 0) na = 0;
            if (na >= a) return false;
            newAlpha = na;
            return true;
        }
    }

    // 多帧 GIF 的播放对象：持有带全部帧的 Image、内存流（Image 存活期间流不能关）和每帧延时。
    // 换帧直接对同一张 Image 调 SelectActiveFrame，所以控件上挂的 Image 引用始终不变；
    // 谁拿到这张 Image（PictureBox.Image / Form.BackgroundImage）都直接看到当前帧。
    internal sealed class GifAnimation : IDisposable
    {
        private readonly MemoryStream _stream;
        private readonly Image _image;
        private readonly int[] _delaysMs;
        private int _frame;
        private bool _disposed;

        public Image Image { get { return _image; } }
        public int FrameCount { get { return _delaysMs.Length; } }
        public int CurrentFrame { get { return _frame; } }
        public int CurrentDelayMs { get { return _delaysMs[_frame]; } }
        public bool IsDisposed { get { return _disposed; } }

        private GifAnimation(MemoryStream stream, Image image, int[] delaysMs)
        {
            _stream = stream;
            _image = image;
            _delaysMs = delaysMs;
        }

        // 只有「能解出 2 帧以上」的 GIF 才返回动画对象；单帧 GIF、坏图、读取失败一律返回 null，
        // 由调用方退回原来的静态加载路径（坏图的异常处理也与以前完全一致）。
        internal static GifAnimation TryLoad(string path)
        {
            Image image = null;
            MemoryStream stream = null;
            try
            {
                if (string.IsNullOrEmpty(path)) return null;
                byte[] bytes;
                // 先整个读进内存再解码：不占文件句柄，运行中文件被改名/删除也不影响已播的动画
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bytes = new byte[fs.Length];
                    int read = 0;
                    while (read < bytes.Length)
                    {
                        int n = fs.Read(bytes, read, bytes.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read <= 0) return null;
                    if (read != bytes.Length) Array.Resize(ref bytes, read);
                }

                stream = new MemoryStream(bytes, false);
                image = Image.FromStream(stream);   // 不能包 using：GDI+ 要求解码 GIF 的流一直开着

                int count = 1;
                try { count = image.GetFrameCount(FrameDimension.Time); } catch { count = 1; }
                if (count <= 1)
                {
                    image.Dispose();
                    stream.Dispose();
                    return null;
                }

                int[] delays = ReadFrameDelays(image, count);
                try { image.SelectActiveFrame(FrameDimension.Time, 0); } catch { }
                return new GifAnimation(stream, image, delays);
            }
            catch
            {
                if (image != null) { try { image.Dispose(); } catch { } }
                if (stream != null) { try { stream.Dispose(); } catch { } }
                return null;
            }
        }

        // GDI+ 把每帧延时存在 0x5100 属性里（单位 1/100 秒，每帧 4 字节小端）：
        // 没写、写 0 或小于 20ms 的按 100ms 兜底（跟浏览器一样避免 0ms 空转）；异常大的钳到 60 秒。
        private static int[] ReadFrameDelays(Image image, int count)
        {
            int[] delays = new int[count];
            for (int i = 0; i < count; i++) delays[i] = 100;
            try
            {
                PropertyItem item = image.GetPropertyItem(0x5100);
                byte[] value = item != null ? item.Value : null;
                if (value == null) return delays;
                for (int i = 0; i < count; i++)
                {
                    int cs = (i * 4 + 4 <= value.Length) ? BitConverter.ToInt32(value, i * 4) : 0;
                    if (cs < 0) cs = 0;
                    long ms = (long)cs * 10;
                    if (ms < 20) ms = 100;
                    if (ms > 60000) ms = 60000;
                    delays[i] = (int)ms;
                }
            }
            catch { }
            return delays;
        }

        // 切到下一帧，到末尾回到第一帧循环播放；返回 true 表示帧号真的变了。
        public bool Advance()
        {
            if (_disposed || _delaysMs.Length <= 1) return false;
            int next = (_frame + 1) % _delaysMs.Length;
            try
            {
                _image.SelectActiveFrame(FrameDimension.Time, next);
            }
            catch
            {
                return false;   // 某一帧损坏：停在当前帧，不让定时器事件把程序带崩
            }
            _frame = next;
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _image.Dispose(); } catch { }
            try { _stream.Dispose(); } catch { }
        }
    }

    // 自动抠图的结果：文件是否替换成功、去的是白底还是黑底、去除的背景像素数、新文件与备份路径、失败原因。
    internal sealed class CutoutApplyResult
    {
        public bool Success;
        public bool RemovedWhite;
        public int RemovedPixels;
        public string OutputPath;
        public string BackupPath;
        public string Error;
    }
}
