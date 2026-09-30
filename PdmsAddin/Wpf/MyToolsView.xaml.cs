using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PdmsAddin.Wpf
{
    /// <summary>
    /// PdmsAddin 主界面（WPF）。
    ///
    /// 刻意不引用任何 Aveva/PDMS 类型，业务全部通过事件交回
    /// WinForms 宿主 <see cref="PdmsAddinUserControl"/> 处理。
    /// 这样这个视图可以脱离 PDMS 单独跑起来做界面预览。
    ///
    /// 宿主需要调用 <see cref="SetConfigDirectory"/> 把项目的默认配置目录传进来，
    /// 两个「OPT 配置」下拉框会自动列出该目录下的所有文件：
    ///   · 目录不存在或没有文件  → 显示「无配置」并禁用
    ///   · 有文件但还没选        → 显示灰色的「请选择配置」水印（刻意不预选）
    ///   · 选好之后              → <see cref="IsoOptPath"/> / <see cref="MatlOptPath"/> 给出完整路径
    /// </summary>
    public partial class MyToolsView : UserControl
    {
        // 全量管线（去重用） + 绑定到 ListBox 的可见集合
        private readonly List<string> _allPipes = new List<string>();
        private readonly ObservableCollection<string> _pipes = new ObservableCollection<string>();

        // 防止 Dispatcher 泵被重入
        private bool _pumping;

        // 项目的默认配置目录（%<项目>iso%\std\），两个下拉框都是枚举它下面的文件
        private string _configDir;

        // 这个目录下扫到几个文件（两个下拉框共用，0 表示「无配置」）
        private int _configFileCount;

        // 重新填充下拉框时 SelectionChanged 会乱触发，用这个挡一下
        private bool _fillingOptCombo;

        /// <summary>配置目录里一个文件都没有时，下拉框显示的文字。</summary>
        private const string NoConfigText = "无配置";

        // ─────────────── 交给宿主处理的动作 ───────────────
        public event EventHandler AddPipesRequested;
        public event EventHandler RemovePipesRequested;
        public event EventHandler ClearPipesRequested;
        public event EventHandler GenerateIsoRequested;
        public event EventHandler MergeUnderlayRequested;
        public event EventHandler GenerateMaterialRequested;

        /// <summary>点「查看统计」：宿主把最近一次的文件生成统计窗口弹出来。</summary>
        public event EventHandler ShowReportRequested;

        public MyToolsView()
        {
            InitializeComponent();
            lstPipes.ItemsSource = _pipes;
            UpdateCount();
        }

        // ═══════════════ 路径属性 ═══════════════

        /// <summary>当前选中的 ISO 配置文件完整路径；没得选时是空串。</summary>
        public string IsoOptPath
        {
            get { return SelectedConfigPath(cboIsoOpt); }
        }

        public string IsoOutputDir
        {
            get { return txtIsoOut.Text; }
            set { txtIsoOut.Text = value ?? string.Empty; }
        }

        public string UnderlayDwgPath
        {
            get { return txtDwg.Text; }
            set { txtDwg.Text = value ?? string.Empty; }
        }

        /// <summary>当前选中的材料表配置文件完整路径；没得选时是空串。</summary>
        public string MatlOptPath
        {
            get { return SelectedConfigPath(cboMatlOpt); }
        }

        public string MatlOutputDir
        {
            get { return txtMatlOut.Text; }
            set { txtMatlOut.Text = value ?? string.Empty; }
        }

        // ═══════════════ 配置文件（项目默认配置目录下的所有文件） ═══════════════

        /// <summary>当前扫描的配置目录。</summary>
        public string ConfigDirectory
        {
            get { return _configDir ?? string.Empty; }
        }

        /// <summary>
        /// 配置目录里到底有没有文件。
        /// 用来区分两种"选不出配置"的情况：目录本来就是空的（无配置），
        /// 还是目录里有文件但用户还没选（请选择配置）。
        /// </summary>
        public bool HasConfigFiles
        {
            get { return _configFileCount > 0; }
        }

        /// <summary>
        /// 指定项目的默认配置目录（宿主从 PDMS 的 %&lt;项目&gt;iso%\std\ 环境变量拿到），
        /// 并把目录下的文件填进两个下拉框。
        /// </summary>
        public void SetConfigDirectory(string directory)
        {
            _configDir = string.IsNullOrEmpty(directory) ? null : directory;
            RefreshConfigList();
        }

        /// <summary>重新扫描配置目录（对应界面上的「刷新」按钮）。</summary>
        public void RefreshConfigList()
        {
            OnUi(delegate
            {
                List<string> files = ScanConfigFiles();
                _configFileCount = files.Count;

                // 重新扫描会清掉当前选择，缩回「请选择配置」状态
                FillOptCombo(cboIsoOpt, files);
                FillOptCombo(cboMatlOpt, files);
                UpdateConfigHints();

                string tip = ConfigDirectory.Length == 0
                    ? "未指定配置目录"
                    : "配置目录：" + ConfigDirectory;

                cboIsoOpt.ToolTip = tip;
                cboMatlOpt.ToolTip = tip;

                if (files.Count == 0)
                    SetStatus("配置目录下没有找到配置文件：" + ConfigDirectory);
                else
                    SetStatus("配置目录下有 " + files.Count + " 个配置文件，请先选择");
            });
        }

        /// <summary>下拉框选择变化时刷新水印提示，并在状态栏回显选中的是谁。</summary>
        private void OnOptSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateConfigHints();

            if (_fillingOptCombo) return;

            ComboBox combo = sender as ComboBox;
            if (combo == null || combo.SelectedIndex < 0) return;

            string name = combo.SelectedItem as string;
            if (string.IsNullOrEmpty(name)) return;

            SetStatus("已选择配置：" + name);
        }

        /// <summary>
        /// 「请选择配置」水印只在"下拉框可用但还没选"时显示。
        /// 无配置时下拉框里显示的是「无配置」且被禁用，不需要水印。
        /// </summary>
        private void UpdateConfigHints()
        {
            ShowHint(hintIsoOpt, cboIsoOpt);
            ShowHint(hintMatlOpt, cboMatlOpt);
        }

        private static void ShowHint(System.Windows.UIElement hint, ComboBox combo)
        {
            bool show = combo.IsEnabled && combo.SelectedIndex < 0;
            hint.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>枚举配置目录下的所有文件（按名称排序）。目录不存在就返回空表。</summary>
        private List<string> ScanConfigFiles()
        {
            List<string> names = new List<string>();
            string dir = ConfigDirectory;
            if (dir.Length == 0 || !Directory.Exists(dir)) return names;

            try
            {
                string[] files = Directory.GetFiles(dir);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    string name = System.IO.Path.GetFileName(file);
                    if (!string.IsNullOrEmpty(name)) names.Add(name);
                }
            }
            catch (Exception)
            {
                // 目录没权限之类：当作没配置，不要因为列个文件把界面搞崩
            }
            return names;
        }

        private void FillOptCombo(ComboBox combo, List<string> files)
        {
            _fillingOptCombo = true;
            try
            {
                // 记住刷新前选的是哪个；重新扫描后如果它还在，就还原回去，
                // 别让用户点一下「刷新」就把刚选好的配置清掉。
                string previous = combo.SelectedItem as string;
                if (previous == NoConfigText) previous = null;

                combo.Items.Clear();

                if (files.Count == 0)
                {
                    // 没配置：显示「无配置」，并禁用，免得让人以为它能选
                    combo.Items.Add(NoConfigText);
                    combo.SelectedIndex = 0;
                    combo.IsEnabled = false;
                }
                else
                {
                    // 【刻意不预选】目录里的文件哪个才是本次要用的，插件猜不出来，
                    // 随便选中一个（尤其是 "xxx - 副本.TXT" 这种）反而会静默用错配置。
                    // 所以首次留空，由用户明确选一个；刷新时则保留原有选择。
                    foreach (string name in files) combo.Items.Add(name);

                    bool kept = previous != null && combo.Items.Contains(previous);
                    combo.SelectedIndex = kept ? combo.Items.IndexOf(previous) : -1;
                    combo.IsEnabled = true;
                }
            }
            finally
            {
                _fillingOptCombo = false;
            }
        }

        /// <summary>下拉框当前选中项对应的完整路径；空态返回空串。</summary>
        private string SelectedConfigPath(ComboBox combo)
        {
            if (_fillingOptCombo) return string.Empty;
            if (!combo.IsEnabled || combo.SelectedIndex < 0) return string.Empty;

            string name = combo.SelectedItem as string;
            if (string.IsNullOrEmpty(name) || name == NoConfigText) return string.Empty;

            string dir = ConfigDirectory;
            if (dir.Length == 0) return string.Empty;

            return System.IO.Path.Combine(dir, name);
        }

        // ═══════════════ 管线列表 ═══════════════

        /// <summary>当前列表里的管线全名（顺序即执行顺序）。</summary>
        public IList<string> PipeLines
        {
            get { return _pipes; }
        }

        /// <summary>追加管线，自动去重、忽略空值。</summary>
        public void AddPipes(IEnumerable<string> names)
        {
            OnUi(delegate
            {
                if (names == null) return;
                foreach (string name in names)
                {
                    if (string.IsNullOrEmpty(name)) continue;
                    if (_allPipes.Contains(name)) continue;
                    _allPipes.Add(name);
                    _pipes.Add(name);
                }
                UpdateCount();
            });
        }

        /// <summary>移除列表中所有选中的管线。</summary>
        public void RemoveSelectedPipes()
        {
            OnUi(delegate
            {
                List<string> selected = new List<string>();
                foreach (object item in lstPipes.SelectedItems)
                {
                    string s = item as string;
                    if (s != null) selected.Add(s);
                }
                foreach (string s in selected)
                {
                    _allPipes.Remove(s);
                    _pipes.Remove(s);
                }
                UpdateCount();
            });
        }

        /// <summary>清空列表。</summary>
        public void ClearPipes()
        {
            OnUi(delegate
            {
                _allPipes.Clear();
                _pipes.Clear();
                UpdateCount();
            });
        }

        private void UpdateCount()
        {
            txtCount.Text = _pipes.Count + " 条";
            txtEmptyHint.Visibility = _pipes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>切换工具选项卡（0=ISO 工具，1=材料表）。主界面用不到，预览器用。</summary>
        public void SelectToolTab(int index)
        {
            OnUi(delegate
            {
                if (index < 0 || index >= tabTools.Items.Count) return;
                tabTools.SelectedIndex = index;
            });
        }

        // ═══════════════ 状态区 ═══════════════

        public void SetProjectName(string name)
        {
            OnUi(delegate
            {
                txtProject.Text = string.IsNullOrEmpty(name) ? "—" : name;
            });
        }

        /// <summary>设置状态文字（不改变左侧状态灯颜色）。</summary>
        public void SetStatus(string message)
        {
            OnUi(delegate
            {
                txtStatus.Text = message ?? string.Empty;
                Pump();
            });
        }

        /// <summary>设置进度；传 -1 表示隐藏进度条。</summary>
        public void SetProgress(int percent)
        {
            OnUi(delegate
            {
                if (percent < 0)
                {
                    barProgress.Visibility = Visibility.Collapsed;
                    txtPercent.Text = string.Empty;
                    return;
                }

                if (percent > 100) percent = 100;
                if (percent < 0) percent = 0;

                barProgress.Visibility = Visibility.Visible;
                barProgress.Value = percent;
                txtPercent.Text = percent + "%";

                // WPF 不会像 WinForms 的 ProgressBar 那样在赋值时强制重绘，
                // 这里用一次低优先级 Dispatcher 调用把渲染队列排空，等价于 DoEvents。
                Pump();
            });
        }

        /// <summary>进入/退出忙碌状态：禁用输入区、切换状态灯颜色。</summary>
        public void SetBusy(bool busy)
        {
            OnUi(delegate
            {
                pnlPipes.IsEnabled = !busy;
                tabTools.IsEnabled = !busy;
                dotStatus.Fill = Brush(busy ? "Accent" : "Success");

                if (busy)
                {
                    barProgress.Value = 0;
                    barProgress.Visibility = Visibility.Visible;
                    txtPercent.Text = "0%";
                }
                else
                {
                    barProgress.Visibility = Visibility.Collapsed;
                    txtPercent.Text = string.Empty;
                }

                Pump();
            });
        }

        /// <summary>显示一条错误（状态灯变红）。</summary>
        public void SetError(string message)
        {
            OnUi(delegate
            {
                dotStatus.Fill = Brush("Danger");
                txtStatus.Text = message ?? "出错";
                Pump();
            });
        }

        // ═══════════════ 内部工具 ═══════════════

        private void OnUi(Action action)
        {
            if (Dispatcher.CheckAccess()) action();
            else Dispatcher.Invoke(DispatcherPriority.Normal, action);
        }

        private Brush Brush(string resourceKey)
        {
            return (Brush)FindResource(resourceKey);
        }

        /// <summary>把 Dispatcher 队列里优先级高于 Background 的项跑一遍（含渲染）。</summary>
        private void Pump()
        {
            if (_pumping) return;
            _pumping = true;
            try
            {
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            }
            catch (Exception)
            {
                // Dispatcher 正在关闭等情况：忽略，不能因为刷新界面把主流程搞挂
            }
            finally
            {
                _pumping = false;
            }
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null) handler(this, EventArgs.Empty);
        }

        // ═══════════════ 按钮事件 ═══════════════

        private void OnAddPipes(object sender, RoutedEventArgs e) { Raise(AddPipesRequested); }

        private void OnRemovePipes(object sender, RoutedEventArgs e) { Raise(RemovePipesRequested); }

        private void OnClearPipes(object sender, RoutedEventArgs e) { Raise(ClearPipesRequested); }

        private void OnGenerateIso(object sender, RoutedEventArgs e) { Raise(GenerateIsoRequested); }

        private void OnMergeUnderlay(object sender, RoutedEventArgs e) { Raise(MergeUnderlayRequested); }

        private void OnGenerateMaterial(object sender, RoutedEventArgs e) { Raise(GenerateMaterialRequested); }

        private void OnShowReport(object sender, RoutedEventArgs e) { Raise(ShowReportRequested); }

        // ═══════════════ 文件 / 目录选择 ═══════════════

        /// <summary>ISO 页和材料表页的「刷新」按钮：重新扫描配置目录。</summary>
        private void OnRefreshConfig(object sender, RoutedEventArgs e)
        {
            RefreshConfigList();
        }

        private void OnBrowseIsoOut(object sender, RoutedEventArgs e)
        {
            string picked = PickFolder("选择轴测图 DXF 的输出目录", txtIsoOut.Text);
            if (picked != null) txtIsoOut.Text = picked;
        }

        private void OnBrowseDwg(object sender, RoutedEventArgs e)
        {
            string picked = PickFile("选择要合并的底图 DWG", txtDwg.Text);
            if (picked != null) txtDwg.Text = picked;
        }

        private void OnBrowseMatlOut(object sender, RoutedEventArgs e)
        {
            string picked = PickFolder("选择材料表的输出目录", txtMatlOut.Text);
            if (picked != null) txtMatlOut.Text = picked;
        }

        /// <summary>
        /// 宿主是 WinForms（PDMS），这里直接用 WinForms 的对话框最稳：
        /// WPF 3.5 没有选目录的对话框。
        /// </summary>
        private static string PickFile(string title, string current)
        {
            using (System.Windows.Forms.OpenFileDialog dlg = new System.Windows.Forms.OpenFileDialog())
            {
                dlg.Title = title;
                dlg.Filter = "所有文件 (*.*)|*.*";
                dlg.CheckFileExists = true;

                string dir = ExistingDirectory(current);
                if (dir != null) dlg.InitialDirectory = dir;

                return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.FileName : null;
            }
        }

        private static string PickFolder(string title, string current)
        {
            using (System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = title;
                dlg.ShowNewFolderButton = true;

                if (!string.IsNullOrEmpty(current) && Directory.Exists(current))
                    dlg.SelectedPath = current;

                return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
            }
        }

        private static string ExistingDirectory(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                if (File.Exists(path)) return System.IO.Path.GetDirectoryName(path);
                if (Directory.Exists(path)) return path;
            }
            catch (Exception)
            {
                // 路径里有非法字符之类，忽略即可
            }
            return null;
        }
    }
}
