using Aveva.Pdms.Database;
using PdmsAddin.Wpf;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PdmsAddin
{
    /// <summary>
    /// PDMS DockedWindow 里承载的 WinForms UserControl。
    ///
    /// 界面已经全部换成 WPF（<see cref="MyToolsView"/>，通过 ElementHost 嵌进来），
    /// 这个类现在只做两件事：
    ///   1. 把 WPF 视图的事件接到 PDMS 业务上；
    ///   2. 保留原来的公共接口 ShowLabelMessage / ShowProgressBarSchdule。
    ///
    /// 业务逻辑（PipesHandle / MaterialHandle.exe 的命令行、参数、顺序）
    /// 与原 WinForm 版本完全一致，只是补上了异常显示——
    /// 原来失败是静默的，排查不了。
    /// </summary>
    public partial class PdmsAddinUserControl : UserControl
    {
        private readonly MyToolsView _view;

        // 最近一次「生成轴测图」的统计结果，供「查看统计」按钮再打开
        private List<PipelineFileStat> _lastReport;
        private string _lastReportOutputDir = string.Empty;

        public PdmsAddinUserControl()
        {
            InitializeComponent();

            // ── 把 WPF 视图挂进 ElementHost ──
            _view = new MyToolsView();
            elementHost.Child = _view;

            _view.AddPipesRequested += OnAddPipesRequested;
            _view.RemovePipesRequested += OnRemovePipesRequested;
            _view.ClearPipesRequested += OnClearPipesRequested;
            _view.GenerateIsoRequested += OnGenerateIsoRequested;
            _view.MergeUnderlayRequested += OnMergeUnderlayRequested;
            _view.GenerateMaterialRequested += OnGenerateMaterialRequested;
            _view.ShowReportRequested += OnShowReportRequested;

            string currentProjectName = Project.CurrentProject.Name;    //获取项目的名称
            _view.SetProjectName(currentProjectName);

            // 默认的 ISO 配置目录 = 环境变量 %<项目名>iso% + \std
            // 【注意】这里不能再做 Replace(@"\\", @"\") 那种"消重复反斜杠"——
            // 它是全局替换，会把 UNC 路径（\\192.168.x.x\share\...）开头的 \\ 也吃掉一个。
            string projectIsoRoot = Environment.GetEnvironmentVariable(currentProjectName + "iso");
            string optProjectPath = Tools.PdmsPaths.BuildConfigDirectory(projectIsoRoot);

            // 这个目录就是项目的默认配置路径，里面的文件全部列成下拉选项，
            // 不用再手动打开文件夹去挑（目录不存在或为空时界面显示「无配置」）
            _view.SetConfigDirectory(optProjectPath);
        }

        // ══════════════ 保留的公共接口（原样） ══════════════

        public void ShowProgressBarSchdule(int progress) //设置进度条
        {
            _view.SetProgress(progress);
        }

        public void ShowLabelMessage(string message)    //设置内容
        {
            _view.SetStatus(message);
        }

        // ══════════════ 管线列表 ══════════════

        private void OnAddPipesRequested(object sender, EventArgs e)
        {
            try
            {
                //实例化这个类，并且获取当前对象下的所有管线名
                PipesHandle pipesHandle = new PipesHandle();
                List<String> pipeList = pipesHandle.AddPipes();

                // 视图内部会按管线名去重，等价于原来"表格里已经有了就不再加"的逻辑
                _view.AddPipes(pipeList);
                _view.SetStatus("已从 PDMS 读取 " + pipeList.Count + " 条管线");
            }
            catch (Exception ex)
            {
                ReportError("读取管线失败", ex);
            }
        }

        private void OnRemovePipesRequested(object sender, EventArgs e)
        {
            _view.RemoveSelectedPipes();
            _view.SetStatus("已移除选中管线");
        }

        private void OnClearPipesRequested(object sender, EventArgs e)
        {
            _view.ClearPipes();
            _view.SetStatus("列表已清空");
        }

        // ══════════════ 轴测图 ══════════════

        private void OnGenerateIsoRequested(object sender, EventArgs e)
        {
            PipesHandle pipesHandle = new PipesHandle();    //处理工具的类先实例化
            string savePath = _view.IsoOutputDir;
            string optPath = _view.IsoOptPath;

            // 配置没准备好就拦住，别白白把输出目录清空再失败
            if (string.IsNullOrEmpty(optPath))
            {
                ReportConfigNotReady("ISO 工具");
                return;
            }

            // 输出目录不存在就只提示「无该路径」，不要让 DirectoryNotFoundException 炸出来
            if (!EnsureDirectory("ISO 工具", savePath, "轴测图输出目录"))
                return;

            // 选项文件里写死的目录（例如 D:\PDMSISO）在本机不存在时，$m 会在中途失败，
            // 后面一大半 ISODRAFT 选项都不会生效。先提示「无该路径」并问要不要创建。
            if (!ConfirmMissingOptionDirectories(optPath, "ISO 工具"))
                return;

            bool finished = false;

            try
            {
                pipesHandle.ClearFilePathFiles(savePath);   //先把文件夹里清空

                _view.SetBusy(true);
                _view.SetStatus("正在生成轴测图");

                IList<string> pipes = _view.PipeLines;
                int total = pipes.Count;
                List<PipelineFileStat> report = new List<PipelineFileStat>();

                for (int i = 0; i < total; i++)
                {
                    string pipeLine = pipes[i];
                    PipelineFileStat stat = new PipelineFileStat(i + 1, pipeLine);

                    // 出图前先给目录拍个快照；出图后对比新增的文件，就能把它们归到这条管线上
                    // （不依赖 PDMS 的命名规则，它给一条管线出几个文件都数得准）
                    HashSet<string> before = SnapshotFiles(savePath);

                    try
                    {
                        pipesHandle.GenerateIso(optPath, savePath, pipeLine);  //依次去抽轴测图
                    }
                    catch (Exception ex)
                    {
                        // 单条管线失败不再中断整批，失败原因进统计表
                        stat.Status = ex.Message;
                    }

                    CollectNewFiles(savePath, before, stat);
                    report.Add(stat);

                    _view.SetProgress(total > 0 ? (int)((double)(i + 1) / total * 100) : 100);
                }

                _lastReport = report;
                _lastReportOutputDir = savePath;
                finished = true;

                int failed = 0;
                foreach (PipelineFileStat stat in report)
                    if (stat.Failed) failed++;

                _view.SetStatus(failed == 0
                    ? "完成：已生成 " + total + " 张轴测图"
                    : "完成：共 " + total + " 条，其中 " + failed + " 条失败（详见统计）");
            }
            catch (Exception ex)
            {
                ReportError("生成轴测图失败", ex);
            }
            finally
            {
                _view.SetBusy(false);
            }

            // 生成完直接把统计窗口弹出来，不用再点一次
            if (finished) ShowReportWindow();
        }

        /// <summary>给出图目录拍快照，用来把新增文件归因到某条管线。</summary>
        private static HashSet<string> SnapshotFiles(string directory)
        {
            HashSet<string> files = new HashSet<string>();
            try
            {
                foreach (string file in Directory.GetFiles(directory)) files.Add(file);
            }
            catch (Exception)
            {
                // 目录读不了就当空的，统计表里会体现成 0 个文件
            }
            return files;
        }

        /// <summary>把快照之后新增的文件记到这条管线的统计里。</summary>
        private static void CollectNewFiles(string directory, HashSet<string> before, PipelineFileStat stat)
        {
            try
            {
                foreach (string file in Directory.GetFiles(directory))
                {
                    if (before.Contains(file)) continue;

                    // mess 是插件自己写的 ISODRAFT 消息文件，它恰好在第一条管线出图时产生，
                    // 不过滤就会被算成第一条管线的产出。其它非出图文件同理。
                    if (!PipelineFileStat.IsPlotOutput(file)) continue;

                    FileInfo info = new FileInfo(file);
                    stat.AddFile(info.Name, info.Length);
                }
            }
            catch (Exception)
            {
                // 统计不到就算了，不能因此把出图流程搞挂
            }
        }

        private void OnShowReportRequested(object sender, EventArgs e)
        {
            ShowReportWindow();
        }

        private void ShowReportWindow()
        {
            if (_lastReport == null || _lastReport.Count == 0)
            {
                MessageBox.Show("还没有生成记录。请先点「生成轴测图」。", "文件生成统计",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                ReportWindow window = new ReportWindow(_lastReport, _lastReportOutputDir);
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                ReportError("打开统计窗口失败", ex);
            }
        }

        private void OnMergeUnderlayRequested(object sender, EventArgs e)
        {
            // 路径不对只提示，不抛异常
            if (!EnsureDirectory("合并底图", _view.IsoOutputDir, "轴测图输出目录（DXF 所在目录）"))
                return;
            if (!EnsurePath("合并底图", _view.UnderlayDwgPath, "底图 DWG（文件或目录）"))
                return;

            try
            {
                _view.SetBusy(true);
                _view.SetStatus("正在合并底图");

                string[] files = Directory.GetFiles(_view.IsoOutputDir, "*.dxf");
                int size = files.Length;

                for (int i = 0; i < size; i++)
                {
                    _view.SetProgress(size > 0 ? (int)((double)(i + 1) / size * 100) : 100);
                    PipesHandle.MergeDxfIntoDwg(files[i], _view.UnderlayDwgPath);
                }

                _view.SetStatus("完成：已合并 " + size + " 个 DXF");
                MessageBox.Show("完成");
            }
            catch (Exception ex)
            {
                ReportError("合并底图失败", ex);
            }
            finally
            {
                _view.SetBusy(false);
            }
        }

        // ══════════════ 材料表 ══════════════
        // 说明：这一段的外部流程（目录、exe 路径、命令行、JSON 拼接方式）
        //       与改动前完全一致，没有动材料表的解析逻辑。

        private void OnGenerateMaterialRequested(object sender, EventArgs e)
        {
            PipesHandle pipesHandle = new PipesHandle();    //处理工具的类先实例化
            string matlSavePath = _view.MatlOutputDir;
            string matlOptPath = _view.MatlOptPath;

            // 配置没准备好就拦住，别白白把输出目录清空再失败
            if (string.IsNullOrEmpty(matlOptPath))
            {
                ReportConfigNotReady("材料表");
                return;
            }

            // 输出目录不存在就只提示「无该路径」
            if (!EnsureDirectory("材料表", matlSavePath, "材料表输出目录"))
                return;

            // 同上：选项文件里写死的目录缺了就提示并询问
            if (!ConfirmMissingOptionDirectories(matlOptPath, "材料表"))
                return;

            // 生成 Excel 用的外部工具，和 PdmsAddin.dll 放在同一个目录
            string materialHandleExe = Tools.AddinPaths.MaterialHandleExe;
            if (!File.Exists(materialHandleExe))
            {
                _view.SetError("材料表：找不到生成工具 MaterialHandle.exe");
                MessageBox.Show(
                    "找不到生成工具：\r\n" + materialHandleExe +
                    "\r\n\r\n请把它放在 PdmsAddin.dll 同一个目录下。",
                    "材料表", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                pipesHandle.ClearFilePathFiles(matlSavePath);   //先把文件夹里清空

                _view.SetBusy(true);
                _view.SetStatus("正在生成材料文件");

                IList<string> pipes = _view.PipeLines;
                int rowSize = pipes.Count;
                int i = 0;

                string matlpath = matlSavePath + @"\temp";
                if (!Directory.Exists(matlpath))
                {
                    Directory.CreateDirectory(matlpath);
                }

                string jsonpath = matlSavePath + @"\json";
                if (!Directory.Exists(jsonpath))
                {
                    Directory.CreateDirectory(jsonpath);
                }
                string tempAllJsonDir = jsonpath + @"\all.json";
                string pipeFile = matlpath + "\\matl";
                var jsonFiles = new List<string>();

                for (int n = 0; n < pipes.Count; n++) //再依次去执行输出材料文件
                {
                    string pipeLine = pipes[n];    //获取管线名
                    pipesHandle.GenerateMaterialList(matlOptPath, matlpath, pipeLine);  //依次去抽材料表

                    i++;
                    _view.SetProgress(rowSize > 0 ? (int)((double)i / rowSize * 100) : 100);

                    string outJson = @"D:\temp\" + pipeLine + ".json";
                    jsonFiles.Add(outJson);

                    var psi = new ProcessStartInfo
                    {
                        FileName = materialHandleExe,
                        Arguments = "--parse \"" + pipeFile + "\" \"" + outJson + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    var p = Process.Start(psi);
                    p.WaitForExit();
                }

                var sb = new StringBuilder();
                sb.Append("[");
                for (int j = 0; j < jsonFiles.Count; j++)
                {
                    var t = System.IO.File.ReadAllText(jsonFiles[j]).Trim();
                    if (t.StartsWith("[")) t = t.Substring(1);
                    if (t.EndsWith("]")) t = t.Substring(0, t.Length - 1);
                    if (!string.IsNullOrEmpty(t))
                    { if (j > 0) sb.Append(","); sb.Append(t); }
                }
                sb.Append("]");
                System.IO.File.WriteAllText(tempAllJsonDir, sb.ToString());

                var psi2 = new ProcessStartInfo
                {
                    FileName = materialHandleExe,
                    Arguments = "--generate \"" + tempAllJsonDir + "\" \"" + matlSavePath + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                var p2 = Process.Start(psi2);
                string result = p2.StandardOutput.ReadToEnd();
                p2.WaitForExit();

                if (p2.ExitCode != 0)
                {
                    // 原来这里是空的（/* 失败 */），失败了界面上什么都看不到
                    _view.SetError("MaterialHandle 生成 Excel 失败（ExitCode=" + p2.ExitCode + "）：" + result);
                    MessageBox.Show("材料表生成失败。\r\n\r\n" + result, "失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                _view.SetStatus("完成：材料表已生成到 " + matlSavePath);
            }
            catch (Exception ex)
            {
                ReportError("生成材料表失败", ex);
            }
            finally
            {
                _view.SetBusy(false);
            }
        }

        // ══════════════ 通用 ══════════════

        /// <summary>
        /// 把异常显式报出来。原来的代码没有任何 try/catch，
        /// 一旦失败界面上毫无反应，只能去猜。
        /// </summary>
        private void ReportError(string title, Exception ex)
        {
            _view.SetError(title + "：" + ex.Message);
            MessageBox.Show(title + "\r\n\r\n" + ex, "错误",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        /// <summary>
        /// 配置没准备好时提示，分两种情况：
        ///   目录里本来就没有文件  → 「无配置」
        ///   有文件但用户还没选    → 「请先选择配置文件」（下拉框刻意不预选）
        /// </summary>
        private void ReportConfigNotReady(string title)
        {
            if (!_view.HasConfigFiles)
            {
                ReportMissingConfig(title);
                return;
            }

            _view.SetError(title + "：请先选择配置文件");
            MessageBox.Show(
                "请先在「OPT 配置」下拉框里选择一个配置文件。",
                title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>项目的默认配置目录里一个文件都没有时，别去跑 PML，直接提示。</summary>
        private void ReportMissingConfig(string title)
        {
            string dir = _view.ConfigDirectory;
            _view.SetError(title + "：没有可用的配置文件");

            MessageBox.Show(
                "配置目录里没有找到任何配置文件，无法执行。\r\n\r\n配置目录：\r\n" +
                (string.IsNullOrEmpty(dir) ? "(未指定)" : dir) +
                "\r\n\r\n请把配置文件放进该目录，或点界面上的「刷新」重新扫描。",
                title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>
        /// 目录必须存在。不存在时只提示「无该路径」，不抛异常 ——
        /// 原来直接走到 Directory.GetFiles 会抛 DirectoryNotFoundException，
        /// 弹出来是一屏堆栈，不是人看的。
        /// </summary>
        private bool EnsureDirectory(string title, string path, string what)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) return true;
            ReportNoSuchPath(title, path, what);
            return false;
        }

        /// <summary>路径必须存在；文件或目录都算（底图既可以是一个 dwg，也可以是一个目录）。</summary>
        private bool EnsurePath(string title, string path, string what)
        {
            if (!string.IsNullOrEmpty(path) && (File.Exists(path) || Directory.Exists(path))) return true;
            ReportNoSuchPath(title, path, what);
            return false;
        }

        private void ReportNoSuchPath(string title, string path, string what)
        {
            string shown = string.IsNullOrEmpty(path) ? "（未设置）" : path;
            _view.SetError(title + "：无该路径 " + shown);
            MessageBox.Show(
                "无该路径：\r\n" + shown + "\r\n\r\n请先设置好" + what + "。",
                title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>
        /// 选项文件里可能写死了消息文件的绝对路径，比如
        ///     MessageFile "D:/PDMSISO/mess" APPEND
        /// 目标机器上没有 D:\PDMSISO 时这一行会失败，而它通常在文件中段
        /// （inch.TXT 是第 76 / 共 242 行），$m 就此中断 ——
        /// 后面一大半 ISODRAFT 选项根本没生效，出图结果会静默地不对。
        ///
        /// 所以先提示「无该路径」并询问是否创建。
        /// 返回 false 表示用户选了不创建（或创建失败），调用方应当中止。
        /// </summary>
        private bool ConfirmMissingOptionDirectories(string optFilePath, string title)
        {
            List<string> missing = PipesHandle.FindMissingOptionFileDirectories(optFilePath);
            if (missing.Count == 0) return true;

            string list = string.Join("\r\n", missing.ToArray());

            DialogResult answer = MessageBox.Show(
                "选项文件里引用了下面这些路径，但它们在本机不存在：\r\n\r\n" + list +
                "\r\n\r\n不创建的话，加载选项文件会在中途失败，" +
                "后面一大半 ISODRAFT 选项不会生效，出图结果会不对。\r\n\r\n是否现在创建？",
                title + " - 无该路径", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (answer != DialogResult.Yes)
            {
                _view.SetError(title + "：无该路径 " + string.Join("、", missing.ToArray()));
                return false;
            }

            List<string> failed = new List<string>();
            foreach (string dir in missing)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                }
                catch (Exception)
                {
                    failed.Add(dir);
                }
            }

            if (failed.Count > 0)
            {
                string failedList = string.Join("\r\n", failed.ToArray());
                _view.SetError(title + "：目录创建失败 " + string.Join("、", failed.ToArray()));
                MessageBox.Show("这些目录创建失败：\r\n\r\n" + failedList, title,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            _view.SetStatus("已创建目录：" + string.Join("、", missing.ToArray()));
            return true;
        }
    }
}
