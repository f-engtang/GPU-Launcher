using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GpuLauncher
{
    // =====================================================================
    //  程序入口：无参数 = 图形界面；--set / --launch / --list = 命令行
    // =====================================================================
    static class Program
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && (args[0].StartsWith("--", StringComparison.Ordinal) || args[0] == "-h"))
                return RunCli(args);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string initial = null;
            if (args.Length > 0 && args[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                initial = args[0];

            Application.Run(new MainForm(initial));
            return 0;
        }

        static int RunCli(string[] args)
        {
            List<string> log = new List<string>();
            int code = RunCliCore(args, log);

            bool console = AttachConsole(-1);
            if (console)
            {
                try
                {
                    using (StreamWriter w = new StreamWriter(Console.OpenStandardOutput()))
                    {
                        w.AutoFlush = true;
                        foreach (string l in log) w.WriteLine(l);
                    }
                }
                catch { }
            }
            else
            {
                MessageBox.Show(string.Join("\r\n", log.ToArray()), "GPU 启动器",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return code;
        }

        static int RunCliCore(string[] args, List<string> log)
        {
            string cmd = args[0].ToLowerInvariant();

            if (cmd == "--set")
            {
                if (args.Length < 3)
                {
                    log.Add("用法: --set igpu|dgpu|default \"C:\\path\\app.exe\"");
                    return 2;
                }
                int pref;
                string mode = args[1].ToLowerInvariant();
                if (mode == "igpu" || mode == "核显" || mode == "1") pref = 1;
                else if (mode == "dgpu" || mode == "独显" || mode == "2") pref = 2;
                else if (mode == "default" || mode == "默认" || mode == "0") pref = 0;
                else { log.Add("未知显卡选项: " + mode + "（可用 igpu / dgpu / default）"); return 2; }

                string exe;
                if (!TryFullPath(args[2], log, out exe)) return 1;

                try
                {
                    GpuPrefs.Set(exe, pref);
                    log.Add(exe);
                    log.Add("  -> " + GpuPrefs.Describe(pref) + "（下次启动生效）");
                    return 0;
                }
                catch (Exception ex)
                {
                    log.Add("写入失败: " + ex.Message);
                    return 1;
                }
            }

            if (cmd == "--launch")
            {
                if (args.Length < 2)
                {
                    log.Add("用法: --launch \"C:\\path\\app.exe\"");
                    return 2;
                }
                string exe;
                if (!TryFullPath(args[1], log, out exe)) return 1;
                try
                {
                    Launcher.Start(exe, false);
                    log.Add("已启动 " + System.IO.Path.GetFileName(exe) + "  ·  " + GpuPrefs.DescribeOf(exe));
                    return 0;
                }
                catch (Exception ex)
                {
                    log.Add("启动失败: " + ex.Message);
                    return 1;
                }
            }

            if (cmd == "--list")
            {
                List<string> paths = AppStore.Load();
                if (paths.Count == 0)
                {
                    log.Add("（列表为空）");
                }
                else
                {
                    foreach (string p in paths)
                    {
                        log.Add(p);
                        log.Add("  -> " + GpuPrefs.DescribeOf(p));
                    }
                }
                return 0;
            }

            if (cmd == "--scan")
            {
                List<ScanItem> items = AppScanner.Scan();
                if (items.Count == 0)
                {
                    log.Add("没有扫描到可用的程序");
                }
                else
                {
                    log.Add("共 " + items.Count + " 个程序：");
                    foreach (ScanItem it in items)
                    {
                        log.Add(it.Name);
                        log.Add("  " + it.ExePath);
                    }
                }
                return 0;
            }

            if (cmd == "--help" || cmd == "-h" || cmd == "/?")
            {
                log.Add("GPU 启动器  -  分别用核显 / 独显启动程序");
                log.Add("");
                log.Add("  直接运行            打开图形界面（可把 .exe 拖到窗口或窗口快捷方式上）");
                log.Add("  --set igpu <exe>    设为核显（省电）");
                log.Add("  --set dgpu <exe>    设为独显（高性能）");
                log.Add("  --set default <exe> 恢复系统默认");
                log.Add("  --launch <exe>      按当前偏好启动程序");
                log.Add("  --list              列出已收藏的程序及其偏好");
                log.Add("  --scan              扫描本机已安装的程序（开始菜单 + 注册表）");
                return 0;
            }

            log.Add("未知参数: " + args[0] + "，使用 --help 查看用法");
            return 2;
        }

        static bool TryFullPath(string arg, List<string> log, out string full)
        {
            full = null;
            try
            {
                full = System.IO.Path.GetFullPath(arg);
            }
            catch
            {
                log.Add("路径无效: " + arg);
                return false;
            }
            if (!File.Exists(full))
            {
                log.Add("文件不存在: " + full);
                return false;
            }
            return true;
        }
    }

    // =====================================================================
    //  启动程序
    // =====================================================================
    static class Launcher
    {
        public static void Start(string exe, bool asAdmin)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe);
            string dir = System.IO.Path.GetDirectoryName(exe);
            if (!string.IsNullOrEmpty(dir)) psi.WorkingDirectory = dir;
            psi.UseShellExecute = true;
            if (asAdmin) psi.Verb = "runas";
            Process.Start(psi);
        }
    }

    // =====================================================================
    //  显卡偏好（HKCU\...\DirectX\UserGpuPreferences）
    // =====================================================================
    static class GpuPrefs
    {
        const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";

        public static int Get(string exe)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    if (k == null) return 0;
                    object v = k.GetValue(exe);
                    if (v == null) return 0;
                    string s = Convert.ToString(v);
                    if (s.IndexOf("GpuPreference=2", StringComparison.OrdinalIgnoreCase) >= 0) return 2;
                    if (s.IndexOf("GpuPreference=1", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
                    return 0;
                }
            }
            catch { return 0; }
        }

        public static void Set(string exe, int pref)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                if (pref <= 0)
                {
                    if (k.GetValue(exe) != null) k.DeleteValue(exe, false);
                }
                else
                {
                    k.SetValue(exe, "GpuPreference=" + pref + ";", RegistryValueKind.String);
                }
            }
        }

        public static string Describe(int pref)
        {
            if (pref == 1) return "核显（省电）";
            if (pref == 2) return "独显（高性能）";
            return "系统默认";
        }

        public static string DescribeOf(string exe)
        {
            return Describe(Get(exe));
        }
    }

    // =====================================================================
    //  收藏列表 / 设置的持久化
    // =====================================================================
    static class AppStore
    {
        public static string DataDir
        {
            get
            {
                return System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GpuLauncher");
            }
        }

        static string AppsFile { get { return System.IO.Path.Combine(DataDir, "apps.txt"); } }
        static string SettingsFile { get { return System.IO.Path.Combine(DataDir, "settings.txt"); } }

        public static List<string> Load()
        {
            List<string> res = new List<string>();
            try
            {
                if (File.Exists(AppsFile))
                {
                    foreach (string line in File.ReadAllLines(AppsFile, Encoding.UTF8))
                    {
                        string p = line.Trim().TrimStart('\uFEFF');
                        if (p.Length > 0) res.Add(p);
                    }
                }
            }
            catch { }
            return res;
        }

        public static void Save(List<string> paths)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllLines(AppsFile, paths.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static bool LoadAdmin()
        {
            try
            {
                if (File.Exists(SettingsFile))
                    foreach (string line in File.ReadAllLines(SettingsFile))
                        if (line.Trim() == "admin=1") return true;
            }
            catch { }
            return false;
        }

        public static void SaveAdmin(bool value)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(SettingsFile, value ? "admin=1" : "admin=0");
            }
            catch { }
        }
    }

    public class AppEntry
    {
        public string ExePath;

        public string Name
        {
            get { return System.IO.Path.GetFileNameWithoutExtension(ExePath); }
        }

        public bool Exists
        {
            get { return File.Exists(ExePath); }
        }
    }

    // =====================================================================
    //  已安装程序扫描：开始菜单快捷方式 + 注册表卸载项
    // =====================================================================
    public class ScanItem
    {
        public string Name;
        public string ExePath;
    }

    static class AppScanner
    {
        static readonly string[] Noise = new string[]
        {
            "unins", "uninstall", "setup", "installer", "vcredist", "dxsetup",
            "updater", "update.exe", "crash", "report", "unpack", "卸载"
        };

        public static List<ScanItem> Scan()
        {
            Dictionary<string, ScanItem> found = new Dictionary<string, ScanItem>(StringComparer.OrdinalIgnoreCase);

            object shell = null;
            Type shellType = null;
            try
            {
                shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType != null) shell = Activator.CreateInstance(shellType);
            }
            catch { shell = null; shellType = null; }

            foreach (string dir in StartMenuDirs())
            {
                List<string> links = new List<string>();
                Walk(dir, links);
                foreach (string lnk in links)
                {
                    if (shell == null) break;
                    string exe = ResolveLnk(shell, shellType, lnk);
                    if (!IsUsable(exe)) continue;
                    Add(found, System.IO.Path.GetFileNameWithoutExtension(lnk), exe);
                }
            }

            if (shell != null)
            {
                try { Marshal.ReleaseComObject(shell); }
                catch { }
            }

            ScanUninstall(found);

            List<ScanItem> res = new List<ScanItem>();
            foreach (ScanItem it in found.Values) res.Add(it);
            res.Sort(delegate(ScanItem a, ScanItem b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return res;
        }

        static List<string> StartMenuDirs()
        {
            List<string> dirs = new List<string>();
            string[] roots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
            };
            foreach (string r in roots)
            {
                if (string.IsNullOrEmpty(r)) continue;
                if (Directory.Exists(r)) dirs.Add(r);
                string p = System.IO.Path.Combine(r, "Programs");
                if (Directory.Exists(p)) dirs.Add(p);
            }
            return dirs;
        }

        static void Walk(string dir, List<string> links)
        {
            try
            {
                string[] files = Directory.GetFiles(dir, "*.lnk");
                foreach (string f in files) links.Add(f);
                foreach (string d in Directory.GetDirectories(dir)) Walk(d, links);
            }
            catch { }
        }

        static string ResolveLnk(object shell, Type shellType, string lnk)
        {
            object sc = null;
            try
            {
                sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                    new object[] { lnk });
                if (sc == null) return null;
                object target = sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null);
                string s = Convert.ToString(target);
                if (string.IsNullOrEmpty(s)) return null;
                return Environment.ExpandEnvironmentVariables(s);
            }
            catch { return null; }
            finally
            {
                if (sc != null) { try { Marshal.ReleaseComObject(sc); } catch { } }
            }
        }

        static bool IsUsable(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return false;
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                if (!File.Exists(exe)) return false;
            }
            catch { return false; }

            string file = System.IO.Path.GetFileName(exe).ToLowerInvariant();
            foreach (string bad in Noise)
                if (file.IndexOf(bad, StringComparison.OrdinalIgnoreCase) >= 0) return false;

            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(win)
                && exe.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase)) return false;

            if (exe.IndexOf("\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return true;
        }

        static void Add(Dictionary<string, ScanItem> found, string name, string exe)
        {
            if (found.ContainsKey(exe)) return;
            if (string.IsNullOrEmpty(name)) name = System.IO.Path.GetFileNameWithoutExtension(exe);
            ScanItem it = new ScanItem();
            it.Name = name;
            it.ExePath = exe;
            found[exe] = it;
        }

        static void ScanUninstall(Dictionary<string, ScanItem> found)
        {
            string[] roots = new string[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            RegistryKey[] hives = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };

            foreach (RegistryKey hive in hives)
            {
                foreach (string root in roots)
                {
                    try
                    {
                        using (RegistryKey k = hive.OpenSubKey(root))
                        {
                            if (k == null) continue;
                            foreach (string sub in k.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey app = k.OpenSubKey(sub))
                                    {
                                        if (app == null) continue;
                                        if (Convert.ToString(app.GetValue("SystemComponent")) == "1") continue;
                                        string name = Convert.ToString(app.GetValue("DisplayName"));
                                        if (string.IsNullOrEmpty(name)) continue;

                                        string exe = IconToExe(Convert.ToString(app.GetValue("DisplayIcon")));
                                        if (!IsUsable(exe))
                                            exe = GuessExe(Convert.ToString(app.GetValue("InstallLocation")), name);
                                        if (!IsUsable(exe)) continue;
                                        Add(found, name.Trim(), exe);
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        static string IconToExe(string icon)
        {
            if (string.IsNullOrEmpty(icon)) return null;
            string s = icon.Trim();
            if (s.StartsWith("\""))
            {
                int e = s.IndexOf('"', 1);
                if (e > 1) s = s.Substring(1, e - 1);
            }
            else if (s.EndsWith(".exe") == false)
            {
                int c = s.LastIndexOf(',');
                if (c > 0) s = s.Substring(0, c);
            }
            try { return Environment.ExpandEnvironmentVariables(s.Trim()); }
            catch { return null; }
        }

        static string GuessExe(string installDir, string displayName)
        {
            if (string.IsNullOrEmpty(installDir)) return null;
            try
            {
                if (!Directory.Exists(installDir)) return null;
                string want = Normalize(displayName);
                string best = null;
                int bestScore = 0;
                List<string> files = new List<string>();
                try
                {
                    foreach (string f in Directory.GetFiles(installDir, "*.exe")) files.Add(f);
                }
                catch { }
                foreach (string f in files)
                {
                    string n = Normalize(System.IO.Path.GetFileNameWithoutExtension(f));
                    int score = 0;
                    if (n.Length > 0 && want.Length > 0)
                    {
                        if (n == want) score = 100;
                        else if (want.StartsWith(n) || n.StartsWith(want)) score = 60;
                        else if (want.IndexOf(n) >= 0) score = 40;
                    }
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = f;
                    }
                }
                return bestScore >= 40 ? best : null;
            }
            catch { return null; }
        }

        static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }
    }

    // =====================================================================
    //  扫描结果选择窗口
    // =====================================================================
    public class ScanDialog : Form
    {
        readonly List<ScanItem> all = new List<ScanItem>();
        readonly List<string> existing;

        ListView lv;
        TextBox filter;
        Label lblCount;
        Button btnOk;
        bool busy = true;

        public List<string> Chosen = new List<string>();

        public ScanDialog(List<string> existingPaths)
        {
            existing = existingPaths == null ? new List<string>() : existingPaths;

            Text = "扫描已安装的程序";
            ClientSize = new Size(780, 540);
            MinimumSize = new Size(600, 400);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Color.FromArgb(248, 249, 251);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Fill;
            bar.AutoSize = true;
            bar.WrapContents = false;
            bar.Padding = new Padding(10, 8, 10, 2);

            Label lab = new Label();
            lab.Text = "筛选（名称或路径）：";
            lab.AutoSize = true;
            lab.Margin = new Padding(0, 6, 4, 0);

            filter = new TextBox();
            filter.Width = 380;
            filter.Margin = new Padding(0, 3, 12, 0);
            filter.TextChanged += delegate { FillList(); };

            Button btnAll = SmallButton("全选");
            btnAll.Click += delegate
            {
                if (busy) return;
                lv.BeginUpdate();
                foreach (ListViewItem i in lv.Items) i.Selected = true;
                lv.EndUpdate();
                UpdateCount();
            };
            Button btnNone = SmallButton("全不选");
            btnNone.Click += delegate
            {
                if (busy) return;
                List<ListViewItem> sel = new List<ListViewItem>();
                foreach (ListViewItem i in lv.SelectedItems) sel.Add(i);
                foreach (ListViewItem i in sel) i.Selected = false;
                UpdateCount();
            };

            bar.Controls.Add(lab);
            bar.Controls.Add(filter);
            bar.Controls.Add(btnAll);
            bar.Controls.Add(btnNone);

            lv = new ListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.MultiSelect = true;
            lv.HideSelection = false;
            lv.BorderStyle = BorderStyle.FixedSingle;
            lv.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lv.Columns.Add("程序", 260);
            lv.Columns.Add("路径", 470);
            lv.Margin = new Padding(10, 2, 10, 4);
            lv.SelectedIndexChanged += delegate { UpdateCount(); };
            lv.DoubleClick += delegate { Accept(); };

            FlowLayoutPanel foot = new FlowLayoutPanel();
            foot.Dock = DockStyle.Fill;
            foot.AutoSize = false;
            foot.Height = 50;
            foot.WrapContents = false;
            foot.Padding = new Padding(10, 2, 10, 10);

            btnOk = new Button();
            btnOk.Text = "添加所选";
            btnOk.AutoSize = true;
            btnOk.Padding = new Padding(14, 5, 14, 5);
            btnOk.Margin = new Padding(0, 4, 8, 4);
            btnOk.FlatStyle = FlatStyle.Flat;
            btnOk.BackColor = Color.FromArgb(0, 120, 212);
            btnOk.ForeColor = Color.White;
            btnOk.FlatAppearance.BorderColor = Color.FromArgb(0, 120, 212);
            btnOk.UseVisualStyleBackColor = false;
            btnOk.Click += delegate { Accept(); };

            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.AutoSize = true;
            btnCancel.Padding = new Padding(14, 5, 14, 5);
            btnCancel.Margin = new Padding(0, 4, 8, 4);
            btnCancel.FlatStyle = FlatStyle.Flat;
            btnCancel.BackColor = Color.White;
            btnCancel.UseVisualStyleBackColor = false;
            btnCancel.DialogResult = DialogResult.Cancel;

            lblCount = new Label();
            lblCount.AutoSize = true;
            lblCount.Margin = new Padding(8, 9, 0, 0);
            lblCount.ForeColor = Color.FromArgb(110, 116, 125);
            lblCount.Text = "正在扫描…";

            foot.Controls.Add(btnOk);
            foot.Controls.Add(btnCancel);
            foot.Controls.Add(lblCount);

            root.Controls.Add(bar, 0, 0);
            root.Controls.Add(lv, 0, 1);
            root.Controls.Add(foot, 0, 2);
            Controls.Add(root);

            CancelButton = btnCancel;
            AcceptButton = btnOk;
            Load += delegate { StartScan(); };
        }

        Button SmallButton(string text)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.Padding = new Padding(8, 3, 8, 3);
            b.Margin = new Padding(0, 3, 6, 0);
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.White;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        void StartScan()
        {
            Thread t = new Thread(delegate()
            {
                List<ScanItem> res = null;
                try { res = AppScanner.Scan(); }
                catch { res = new List<ScanItem>(); }

                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        all.Clear();
                        foreach (ScanItem it in res)
                        {
                            bool dup = false;
                            foreach (string p in existing)
                                if (string.Equals(p, it.ExePath, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                            if (!dup) all.Add(it);
                        }
                        busy = false;
                        FillList();
                        UpdateCount();
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void FillList()
        {
            string q = filter.Text.Trim().ToLowerInvariant();
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (ScanItem it in all)
            {
                if (q.Length > 0
                    && it.Name.ToLowerInvariant().IndexOf(q) < 0
                    && it.ExePath.ToLowerInvariant().IndexOf(q) < 0) continue;

                ListViewItem lvi = new ListViewItem(it.Name);
                lvi.SubItems.Add(it.ExePath);
                lvi.Tag = it;
                lv.Items.Add(lvi);
            }
            lv.EndUpdate();
            UpdateCount();
        }

        void UpdateCount()
        {
            int sel = busy ? 0 : lv.SelectedItems.Count;
            if (busy)
                lblCount.Text = "正在扫描…";
            else
                lblCount.Text = "共 " + all.Count + " 个程序"
                    + (lv.Items.Count != all.Count ? "（显示 " + lv.Items.Count + " 个）" : "")
                    + "，已选 " + sel + " 个    Ctrl / Shift 多选";
            btnOk.Enabled = !busy;
        }

        void Accept()
        {
            if (busy || lv.SelectedItems.Count == 0)
            {
                System.Media.SystemSounds.Beep.Play();
                return;
            }
            Chosen.Clear();
            foreach (ListViewItem i in lv.SelectedItems)
            {
                ScanItem it = (ScanItem)i.Tag;
                if (it != null) Chosen.Add(it.ExePath);
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // =====================================================================
    //  主窗口
    // =====================================================================
    public class MainForm : Form
    {
        readonly List<AppEntry> apps = new List<AppEntry>();

        string integratedName;
        string discreteName;

        ListView lv;
        Label lblGpus;
        Label lblHint;
        ToolStripStatusLabel statusLabel;
        CheckBox chkAdmin;

        public MainForm(string initialPath)
        {
            DetectGpus();
            BuildUi();
            chkAdmin.Checked = AppStore.LoadAdmin();
            LoadApps();
            RefreshList();

            if (!string.IsNullOrEmpty(initialPath))
            {
                string full = null;
                try { full = System.IO.Path.GetFullPath(initialPath); }
                catch { }
                if (full != null && File.Exists(full))
                {
                    AddPaths(new string[] { full });
                    SelectPath(full);
                }
            }
        }

        // ------------------------------------------------------------------ UI

        void BuildUi()
        {
            Text = "GPU 启动器  ·  核显 / 独显 分别调用";
            ClientSize = new Size(840, 560);
            MinimumSize = new Size(720, 440);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Color.FromArgb(248, 249, 251);
            AllowDrop = true;
            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;
            KeyPreview = true;
            KeyDown += OnKeyDown;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.Padding = new Padding(0);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // --- 顶部：GPU 信息
            Panel top = new Panel();
            top.Dock = DockStyle.Fill;
            top.AutoSize = true;
            top.Padding = new Padding(0, 10, 0, 6);
            top.Margin = new Padding(12, 0, 12, 0);

            Label lblTitle = new Label();
            lblTitle.Text = "选择程序，再决定用哪块显卡启动";
            lblTitle.AutoSize = true;
            lblTitle.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            lblTitle.Location = new Point(0, 6);

            lblGpus = new Label();
            lblGpus.AutoSize = true;
            lblGpus.ForeColor = Color.FromArgb(90, 96, 105);
            lblGpus.Location = new Point(2, 34);
            lblGpus.Text = GpuSummary();

            top.Controls.Add(lblTitle);
            top.Controls.Add(lblGpus);

            // --- 中部：列表
            lv = new ListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.MultiSelect = false;
            lv.BorderStyle = BorderStyle.FixedSingle;
            lv.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lv.Columns.Add("程序", 190);
            lv.Columns.Add("图形偏好", 130);
            lv.Columns.Add("路径", 470);
            lv.Margin = new Padding(12, 2, 12, 2);
            lv.DoubleClick += delegate { LaunchSelected(); };
            lv.AllowDrop = true;
            lv.DragEnter += OnDragEnter;
            lv.DragDrop += OnDragDrop;
            lv.SelectedIndexChanged += delegate { UpdateStatus(); };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("启动", null, delegate { LaunchSelected(); });
            menu.Items.Add("设为核显", null, delegate { SetPrefSelected(1); });
            menu.Items.Add("设为独显", null, delegate { SetPrefSelected(2); });
            menu.Items.Add("恢复系统默认", null, delegate { SetPrefSelected(0); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("打开所在文件夹", null, delegate { OpenContainingFolder(); });
            menu.Items.Add("移除", null, delegate { RemoveSelected(); });
            lv.ContextMenuStrip = menu;

            // --- 按钮
            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Fill;
            buttons.AutoSize = true;
            buttons.FlowDirection = FlowDirection.LeftToRight;
            buttons.WrapContents = false;
            buttons.Margin = new Padding(12, 2, 12, 2);

            buttons.Controls.Add(MakeButton("btnAdd", "添加程序…", delegate { AddPrograms(); }));
            buttons.Controls.Add(MakeButton("btnScan", "扫描已安装程序", delegate { ScanPrograms(); }));
            buttons.Controls.Add(MakeButton("btnLaunch", "启动", delegate { LaunchSelected(); }, true));
            buttons.Controls.Add(MakeButton("btnIgpu", "设为核显", delegate { SetPrefSelected(1); }));
            buttons.Controls.Add(MakeButton("btnDgpu", "设为独显", delegate { SetPrefSelected(2); }));
            buttons.Controls.Add(MakeButton("btnDefault", "恢复默认", delegate { SetPrefSelected(0); }));
            buttons.Controls.Add(MakeButton("btnRemove", "移除", delegate { RemoveSelected(); }));
            buttons.Controls.Add(MakeButton("btnSys", "系统图形设置", delegate
            {
                try { Process.Start("ms-settings:display-advancedgraphics"); }
                catch { try { Process.Start("ms-settings:display"); } catch { } }
            }));

            // --- 脚注：提示 + 管理员选项
            TableLayoutPanel foot = new TableLayoutPanel();
            foot.Dock = DockStyle.Fill;
            foot.AutoSize = true;
            foot.ColumnCount = 2;
            foot.RowCount = 1;
            foot.Margin = new Padding(0);
            foot.Padding = new Padding(12, 6, 12, 8);
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            lblHint = new Label();
            lblHint.AutoSize = false;
            lblHint.Dock = DockStyle.Fill;
            lblHint.Height = 34;
            lblHint.ForeColor = Color.FromArgb(120, 126, 135);
            lblHint.Text = "提示：偏好写入当前用户的 DirectX 设置，下次启动该程序时生效；也可以把 .exe 直接拖进窗口。"
                + "\r\n显示器插在主板接口时由核显输出画面，独显只负责渲染。";

            chkAdmin = new CheckBox();
            chkAdmin.Text = "以管理员身份启动";
            chkAdmin.AutoSize = true;
            chkAdmin.Margin = new Padding(12, 6, 0, 0);
            chkAdmin.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            chkAdmin.CheckedChanged += delegate { AppStore.SaveAdmin(chkAdmin.Checked); };

            foot.Controls.Add(lblHint, 0, 0);
            foot.Controls.Add(chkAdmin, 1, 0);

            root.Controls.Add(top, 0, 0);
            root.Controls.Add(lv, 0, 1);
            root.Controls.Add(buttons, 0, 2);
            root.Controls.Add(foot, 0, 3);
            Controls.Add(root);

            StatusStrip strip = new StatusStrip();
            strip.SizingGrip = false;
            strip.BackColor = Color.FromArgb(240, 242, 245);
            statusLabel = new ToolStripStatusLabel("");
            statusLabel.Spring = true;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            strip.Items.Add(statusLabel);
            Controls.Add(strip);
        }

        Button MakeButton(string name, string text, EventHandler onClick, bool accent = false)
        {
            Button b = new Button();
            b.Name = name;
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(12, 5, 12, 5);
            b.Margin = new Padding(0, 5, 8, 5);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(206, 210, 217);
            b.BackColor = Color.White;
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            if (accent)
            {
                b.BackColor = Color.FromArgb(0, 120, 212);
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderColor = Color.FromArgb(0, 120, 212);
                b.Font = new Font(Font, FontStyle.Bold);
            }
            b.Click += onClick;
            return b;
        }

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { LaunchSelected(); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete) { RemoveSelected(); e.Handled = true; }
            else if (e.KeyCode == Keys.F5) { RefreshList(); e.Handled = true; }
        }

        // --------------------------------------------------------------- GPU 探测

        void DetectGpus()
        {
            List<string> ig = new List<string>();
            List<string> dg = new List<string>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT Name FROM Win32_VideoController"))
                {
                    foreach (ManagementBaseObject o in s.Get())
                    {
                        string n = Convert.ToString(o["Name"]);
                        if (string.IsNullOrEmpty(n)) continue;
                        string l = n.ToLowerInvariant();
                        if (l.Contains("gameviewer") || l.Contains("parsec") || l.Contains("virtual")
                            || l.Contains("basic display") || l.Contains("idd") || l.Contains("remote")
                            || l.Contains("mirage") || l.Contains("indirect")) continue;

                        if (l.Contains("nvidia") || l.Contains("geforce") || l.Contains("quadro"))
                            dg.Add(n);
                        else if (l.Contains("intel")) ig.Add(n);
                        else if (l.Contains("radeon"))
                        {
                            if (l.Contains("rx ") || l.Contains("pro ") || l.Contains("vii") || l.Contains("xt"))
                                dg.Add(n);
                            else ig.Add(n);
                        }
                        else ig.Add(n);
                    }
                }
            }
            catch { }

            integratedName = ig.Count > 0 ? ig[0] : null;
            discreteName = dg.Count > 0 ? dg[0] : null;
        }

        string GpuSummary()
        {
            return "核显：" + (integratedName == null ? "未检测到" : integratedName)
                + "        独显：" + (discreteName == null ? "未检测到" : discreteName);
        }

        // ------------------------------------------------------------------ 列表

        void LoadApps()
        {
            apps.Clear();
            foreach (string p in AppStore.Load())
            {
                AppEntry a = new AppEntry();
                a.ExePath = p;
                apps.Add(a);
            }
        }

        void SaveApps()
        {
            List<string> paths = new List<string>();
            foreach (AppEntry a in apps) paths.Add(a.ExePath);
            AppStore.Save(paths);
        }

        void RefreshList()
        {
            string sel = null;
            int top = TopIndex();
            if (lv.SelectedItems.Count > 0)
                sel = ((AppEntry)lv.SelectedItems[0].Tag).ExePath;

            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (AppEntry a in apps)
            {
                ListViewItem it = new ListViewItem(a.Name);
                it.SubItems.Add(GpuPrefs.DescribeOf(a.ExePath));
                it.SubItems.Add(a.ExePath);
                it.Tag = a;
                if (!a.Exists)
                {
                    it.ForeColor = Color.FromArgb(150, 150, 150);
                    it.SubItems[1].Text = "文件不存在";
                }
                lv.Items.Add(it);
                if (sel != null && string.Equals(sel, a.ExePath, StringComparison.OrdinalIgnoreCase))
                    it.Selected = true;
            }
            lv.EndUpdate();

            // 重建列表后把滚动位置放回原处，避免"跳回顶部"
            SetTopIndex(top);
            UpdateStatus();
        }

        // 记录/恢复列表顶部所在行
        int TopIndex()
        {
            try
            {
                if (lv.TopItem != null) return lv.TopItem.Index;
            }
            catch { }
            return 0;
        }

        void SetTopIndex(int index)
        {
            if (index <= 0 || index >= lv.Items.Count) return;
            try
            {
                lv.EnsureVisible(index);
                lv.TopItem = lv.Items[index];
            }
            catch { }
        }

        void SelectPath(string exe)
        {
            foreach (ListViewItem it in lv.Items)
            {
                AppEntry a = (AppEntry)it.Tag;
                if (string.Equals(a.ExePath, exe, StringComparison.OrdinalIgnoreCase))
                {
                    it.Selected = true;
                    it.Focused = true;
                    lv.EnsureVisible(it.Index);
                    lv.Focus();
                    break;
                }
            }
            UpdateStatus();
        }

        void UpdateStatus()
        {
            if (lv.SelectedItems.Count == 0)
                statusLabel.Text = "共 " + apps.Count + " 个程序     ·     双击启动，Enter 启动，Delete 移除，F5 刷新";
        }

        void SetStatus(string text)
        {
            statusLabel.Text = text;
        }

        AppEntry Selected()
        {
            if (lv.SelectedItems.Count == 0)
            {
                SetStatus("请先在列表中选择一个程序");
                return null;
            }
            return (AppEntry)lv.SelectedItems[0].Tag;
        }

        void SetPrefSelected(int pref)
        {
            AppEntry a = Selected();
            if (a == null) return;
            try
            {
                GpuPrefs.Set(a.ExePath, pref);

                // 只更新这一行，不重建列表 —— 否则滚动位置和选中行都会丢
                ListViewItem it = lv.SelectedItems[0];
                if (a.Exists) it.SubItems[1].Text = GpuPrefs.Describe(pref);

                string who = pref == 1 ? (integratedName == null ? "核显" : "核显 " + integratedName)
                    : pref == 2 ? (discreteName == null ? "独显" : "独显 " + discreteName)
                    : "系统默认";
                SetStatus(a.Name + "  →  " + who + "（下次启动生效）");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "写入显卡偏好失败：" + ex.Message, "出错",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void LaunchSelected()
        {
            AppEntry a = Selected();
            if (a == null) return;
            if (!a.Exists)
            {
                MessageBox.Show(this, "文件不存在：\r\n" + a.ExePath, "无法启动",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                Launcher.Start(a.ExePath, chkAdmin.Checked);
                SetStatus("已启动 " + a.Name + "  ·  " + GpuPrefs.DescribeOf(a.ExePath));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "启动失败：" + ex.Message, "出错",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void AddPrograms()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择要加入启动器的程序";
                dlg.Filter = "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*";
                dlg.Multiselect = true;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    AddPaths(dlg.FileNames);
            }
        }

        void ScanPrograms()
        {
            List<string> current = new List<string>();
            foreach (AppEntry a in apps) current.Add(a.ExePath);

            using (ScanDialog dlg = new ScanDialog(current))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (dlg.Chosen.Count == 0)
                {
                    SetStatus("没有选择任何程序");
                    return;
                }
                AddPaths(dlg.Chosen.ToArray());
                SetStatus("已从扫描结果添加 " + dlg.Chosen.Count + " 个程序");
            }
        }

        void AddPaths(string[] paths)
        {
            List<string> added = new List<string>();
            foreach (string p in paths)
            {
                if (p == null) continue;
                if (!p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                bool dup = false;
                foreach (AppEntry e in apps)
                    if (string.Equals(e.ExePath, p, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (dup) continue;
                AppEntry a = new AppEntry();
                a.ExePath = p;
                apps.Add(a);
                added.Add(p);
            }
            if (added.Count > 0)
            {
                SaveApps();
                RefreshList();
                SelectPath(added[0]);
                SetStatus("已添加 " + added.Count + " 个程序");
            }
        }

        void RemoveSelected()
        {
            AppEntry a = Selected();
            if (a == null) return;
            int index = lv.SelectedItems[0].Index;
            apps.Remove(a);
            SaveApps();
            RefreshList();
            if (lv.Items.Count > 0)
            {
                int next = Math.Min(index, lv.Items.Count - 1);
                lv.Items[next].Selected = true;
                lv.Items[next].Focused = true;
                lv.EnsureVisible(next);
            }
            SetStatus("已从列表移除 " + a.Name);
        }

        void OpenContainingFolder()
        {
            AppEntry a = Selected();
            if (a == null) return;
            try { Process.Start("explorer.exe", "/select,\"" + a.ExePath + "\""); }
            catch { }
        }

        // ------------------------------------------------------------- 拖放支持

        void OnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] f = (string[])e.Data.GetData(DataFormats.FileDrop);
                foreach (string p in f)
                {
                    if (p != null && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        e.Effect = DragDropEffects.Copy;
                        return;
                    }
                }
            }
            e.Effect = DragDropEffects.None;
        }

        void OnDragDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            AddPaths((string[])e.Data.GetData(DataFormats.FileDrop));
        }
    }
}
