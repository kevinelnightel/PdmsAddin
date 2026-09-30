using System;
using System.IO;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdmsAddin.Wpf;

namespace PdmsAddin.UiPreview
{
    /// <summary>
    /// 界面预览器：用和 PDMS 里完全一样的方式（WinForms 窗体 + ElementHost）
    /// 把 <see cref="MyToolsView"/> 显示出来。
    ///
    /// 只加载 PdmsAddin.dll 里的 WPF 视图类，不碰任何 Aveva/PDMS 类型，
    /// 所以不需要装 PDMS、也不需要进 PDMS 就能看界面。
    ///
    /// 用法：
    ///   PdmsAddin.UiPreview.exe                    正常打开窗口
    ///   PdmsAddin.UiPreview.exe --smoke            打开 1.5 秒后自动关闭（构建冒烟测试）
    ///   PdmsAddin.UiPreview.exe --shot out.png     渲染一张 PNG 后退出，不用手动截图
    ///   PdmsAddin.UiPreview.exe --tab 1 --shot o.png   直接渲染「材料表」页
    ///   PdmsAddin.UiPreview.exe --diag a.xaml b.png    把一份松散 XAML 渲染成 PNG（开发期试错用）
    /// </summary>
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // --paths：打印插件外部工具的解析结果（核对"跟着 PdmsAddin.dll 走"）
            if (Array.IndexOf(args, "--paths") >= 0)
                return RunPathCheck();

            // --checkconfig：核对项目配置目录的拼装（UNC 网络路径、结尾多余反斜杠等）
            if (Array.IndexOf(args, "--checkconfig") >= 0)
                return RunConfigPathCheck();

            // --checkplot <目录> [输出txt]：核对统计过滤规则（哪些文件算"轴测图产出"）
            int cpIndex = Array.IndexOf(args, "--checkplot");
            if (cpIndex >= 0 && cpIndex + 1 < args.Length)
            {
                string cpOut = (cpIndex + 2 < args.Length && !args[cpIndex + 2].StartsWith("--"))
                    ? args[cpIndex + 2] : null;
                return RunCheckPlot(args[cpIndex + 1], cpOut);
            }

            // --report-window：冒烟验证「没有 System.Windows.Application 的进程里能不能弹 WPF 窗口」
            if (Array.IndexOf(args, "--report-window") >= 0)
                return RunReportWindowSmoke();

            // --report-view <png>：渲染「文件生成统计」预览界面（用示范数据），然后退出
            int rvIndex = Array.IndexOf(args, "--report-view");
            if (rvIndex >= 0 && rvIndex + 1 < args.Length)
                return RunReportView(args[rvIndex + 1]);

            // --checkopt <选项文件> [输出txt]：列出选项文件里引用的、本机不存在的目录，然后退出。
            // 开发期用来核对 FindMissingOptionFileDirectories 的解析是否正确。
            int checkIndex = Array.IndexOf(args, "--checkopt");
            if (checkIndex >= 0 && checkIndex + 1 < args.Length)
            {
                string outTxt = (checkIndex + 2 < args.Length && !args[checkIndex + 2].StartsWith("--"))
                    ? args[checkIndex + 2] : null;
                return RunCheckOpt(args[checkIndex + 1], outTxt);
            }

            // ── 开发期诊断通道：先处理，避免落到 Application.Run 里挂着不退出 ──
            int diagIndex = Array.IndexOf(args, "--diag");
            if (diagIndex >= 0 && diagIndex + 2 < args.Length)
                return RunDiag(args[diagIndex + 1], args[diagIndex + 2]);

            bool smoke = Array.IndexOf(args, "--smoke") >= 0;

            string shotPath = null;
            int shotIndex = Array.IndexOf(args, "--shot");
            if (shotIndex >= 0 && shotIndex + 1 < args.Length)
                shotPath = args[shotIndex + 1];

            int tab = 0;
            int tabIndex = Array.IndexOf(args, "--tab");
            if (tabIndex >= 0 && tabIndex + 1 < args.Length)
                int.TryParse(args[tabIndex + 1], out tab);

            // 配置文件目录：默认用 exe 所在目录，这样一打开就能看到下拉效果。
            // 想看真实项目的配置就传：
            //   --config "E:\AVEVA\PDMSProject\<项目>\<代码>iso\std"
            // 想看「无配置」状态就传一个不存在的目录。
            string configDir = AppDomain.CurrentDomain.BaseDirectory;
            int cfgIndex = Array.IndexOf(args, "--config");
            if (cfgIndex >= 0 && cfgIndex + 1 < args.Length)
                configDir = args[cfgIndex + 1];

            // --pick N：模拟用户在下拉框里选第 N 项（用来看"选好之后"的样子）
            int pick = -1;
            int pickIndex = Array.IndexOf(args, "--pick");
            if (pickIndex >= 0 && pickIndex + 1 < args.Length)
                int.TryParse(args[pickIndex + 1], out pick);

            string logPath = Path.Combine(Path.GetTempPath(), "PdmsAddin.UiPreview.log");

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                MyToolsView view = new MyToolsView();
                view.SetProjectName("PREVIEW");
                view.AddPipes(new string[]
                {
                    "/AREA-A-PIPE-001-A1A",
                    "/AREA-A-PIPE-002-B1A",
                    "/AREA-B-PIPE-0106-C1A",
                    "/AREA-B-PIPE-0200-D1A",
                    "/AREA-C-PIPE-3301-A1A"
                });
                view.SetStatus("预览模式：按钮只会触发事件，不会真的操作 PDMS");
                view.SetProgress(45);
                view.SelectToolTab(tab);
                // 这一步会把状态栏改成「配置目录下有 N 个配置文件，请先选择」
                view.SetConfigDirectory(configDir);
                if (pick >= 0) SelectConfig(view, pick);

                ElementHost host = new ElementHost();
                host.Dock = DockStyle.Fill;
                host.Child = view;

                Form form = new Form();
                form.Text = "PdmsAddin 界面预览（不依赖 PDMS）";
                form.Width = 560;
                form.Height = 940;
                form.StartPosition = FormStartPosition.CenterScreen;
                form.BackColor = System.Drawing.Color.White;
                form.Controls.Add(host);

                if (shotPath != null)
                {
                    form.Show();
                    PumpMessages(12);
                    view.UpdateLayout();
                    SavePng(view, shotPath);
                    form.Close();
                    return 0;
                }

                if (smoke)
                {
                    // 必须先 Show，控件 Loaded 之后 IsDropDownOpen 才置得上位
                    form.Show();
                    PumpMessages(8);

                    // 自定义 ComboBox 模板里的 Popup 是独立顶层窗口，RenderTargetBitmap 截不到，
                    // 所以这里实打实地展开一次，检查它真的弹出来且有尺寸。
                    string problem = CheckConfigDropDown(view);
                    if (problem != null)
                    {
                        File.WriteAllText(logPath, "下拉框自检失败：" + problem);
                        return 2;
                    }

                    Timer timer = new Timer();
                    timer.Interval = 1500;
                    timer.Tick += delegate
                    {
                        timer.Stop();
                        form.Close();
                    };
                    timer.Start();
                }

                Application.Run(form);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(logPath, ex.ToString());
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }

        /// <summary>--checkconfig：核对项目配置目录的拼装（重点：UNC 网络路径不能丢开头的 \\）。</summary>
        private static int RunConfigPathCheck()
        {
            string[] samples =
            {
                @"\\192.168.1.10\pdms\HGJ\hgjiso",        // UNC —— 最要紧的一条
                @"\\192.168.1.10\pdms\HGJ\hgjiso\",       // UNC + 结尾多一个 \
                @"\\192.168.1.10\pdms\HGJ\hgjiso\\",      // UNC + 结尾多两个 \
                @"E:\AVEVA\PDMSProject\base\HGJ\hgjiso",  // 本地盘
                @"E:\AVEVA\PDMSProject\base\HGJ\hgjiso\", // 本地盘 + 结尾 \
                @"E:/AVEVA/PDMSProject/base/HGJ/hgjiso",  // 正斜杠
                @"E:\",                                    // 只有盘根
                "",                                        // 环境变量设成空
                null,                                      // 环境变量没设
            };

            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            lines.Add("=== 项目默认配置目录：%<项目>iso% + \\std ===");
            foreach (string sample in samples)
            {
                string shown = sample == null ? "(null)" : (sample.Length == 0 ? "(空)" : sample);
                string result = global::PdmsAddin.Tools.PdmsPaths.BuildConfigDirectory(sample);
                lines.Add("  [" + shown + "]");
                lines.Add("      -> [" + result + "]");
            }

            lines.Add("");
            lines.Add("=== 选项文件里的路径规范化 ===");
            string[] optionPaths =
            {
                "/%PDMSUSER%/mess",                 // 选项文件里常见写法
                @"\%PDMSUSER%\mess",
                @"\\192.168.1.10\share\iso\mess",   // UNC，两个反斜杠必须保留
                "D:/PDMSISO/mess",
                "mess",                              // 纯文件名
            };
            foreach (string sample in optionPaths)
            {
                string result = global::PdmsAddin.Tools.PdmsPaths.NormalizeOptionFilePath(sample);
                lines.Add("  [" + sample + "]  ->  [" + result + "]");
            }

            string outPath = Path.Combine(Path.GetTempPath(), "PdmsAddin.checkconfig.txt");
            File.WriteAllText(outPath, string.Join("\r\n", lines.ToArray()));
            return 0;
        }

        /// <summary>--paths：打印外部工具的解析结果，核对"工具跟着 PdmsAddin.dll 走"。</summary>
        private static int RunPathCheck()
        {
            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();

            lines.Add("PdmsAddin.dll 位置:");
            lines.Add("  " + typeof(global::PdmsAddin.Wpf.ReportView).Assembly.Location);
            lines.Add("");
            lines.Add("解析出的工具目录（应与上面同目录）:");
            lines.Add("  " + global::PdmsAddin.Tools.AddinPaths.BaseDirectory);
            lines.Add("");
            lines.Add("MaterialHandle.exe  : " + global::PdmsAddin.Tools.AddinPaths.MaterialHandleExe);
            lines.Add("    存在 = " + File.Exists(global::PdmsAddin.Tools.AddinPaths.MaterialHandleExe));
            lines.Add("MergeDxfAndDwg.exe : " + global::PdmsAddin.Tools.AddinPaths.MergeDxfAndDwgExe);
            lines.Add("    存在 = " + File.Exists(global::PdmsAddin.Tools.AddinPaths.MergeDxfAndDwgExe));
            lines.Add("");
            lines.Add("本进程 exe 目录:");
            lines.Add("  " + AppDomain.CurrentDomain.BaseDirectory);

            string outPath = Path.Combine(Path.GetTempPath(), "PdmsAddin.paths.txt");
            File.WriteAllText(outPath, string.Join("\r\n", lines.ToArray()));
            return 0;
        }

        /// <summary>--checkplot：列出目录里每个文件算不算"轴测图产出"，核对过滤规则。</summary>
        private static int RunCheckPlot(string directory, string outPath)
        {
            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            lines.Add("目录: " + directory);

            if (Directory.Exists(directory))
            {
                string[] files = Directory.GetFiles(directory);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    lines.Add((PipelineFileStat.IsPlotOutput(file) ? "  [算产出] " : "  [已排除] ")
                              + Path.GetFileName(file));
                }
            }
            else
            {
                lines.Add("  (目录不存在)");
            }

            if (string.IsNullOrEmpty(outPath))
                outPath = Path.Combine(Path.GetTempPath(), "PdmsAddin.checkplot.txt");

            File.WriteAllText(outPath, string.Join("\r\n", lines.ToArray()));
            return 0;
        }

        /// <summary>
        /// 冒烟验证：在一个"没有 System.Windows.Application"的进程里，
        /// 能不能真的把 ReportWindow 弹出来 —— PDMS 里就是这种情况。
        /// </summary>
        private static int RunReportWindowSmoke()
        {
            string logPath = Path.Combine(Path.GetTempPath(), "PdmsAddin.UiPreview.log");
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // 模拟 PDMS 的宿主机（WinForms）
                Form host = new Form();
                host.Text = "host";
                host.Width = 640;
                host.Height = 480;
                host.StartPosition = FormStartPosition.CenterScreen;
                host.Show();

                ReportWindow window = new ReportWindow(BuildSampleReport(), @"D:\PDMSISO\DXF");
                window.Show();
                PumpMessages(10);

                if (!window.IsVisible)
                {
                    File.WriteAllText(logPath, "ReportWindow.Show() 之后 IsVisible 仍然是 false");
                    return 3;
                }

                window.Close();
                PumpMessages(3);
                host.Close();
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(logPath, ex.ToString());
                return 1;
            }
        }

        /// <summary>渲染「文件生成统计」预览界面（示范数据，含一条失败记录）。</summary>
        private static int RunReportView(string pngPath)
        {
            string logPath = Path.Combine(Path.GetTempPath(), "PdmsAddin.UiPreview.log");
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                ReportView view = new ReportView();
                view.SetReport(BuildSampleReport(), @"D:\PDMSISO\DXF");

                ElementHost host = new ElementHost();
                host.Dock = DockStyle.Fill;
                host.Child = view;

                Form form = new Form();
                form.Text = "report";
                form.Width = 840;
                form.Height = 680;
                form.StartPosition = FormStartPosition.CenterScreen;
                form.BackColor = System.Drawing.Color.White;
                form.Controls.Add(host);
                form.Show();

                PumpMessages(12);
                view.UpdateLayout();
                SavePng(view, pngPath);
                form.Close();
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(logPath, ex.ToString());
                return 1;
            }
        }

        private static PipelineFileStat MakeStat(int index, string pipeline, params string[] files)
        {
            PipelineFileStat stat = new PipelineFileStat(index, pipeline);
            long size = 30000L + index * 41000L;
            foreach (string file in files)
            {
                stat.AddFile(file, size);
                size = size * 2 / 3 + 5000;
            }
            return stat;
        }

        private static System.Collections.Generic.List<PipelineFileStat> BuildSampleReport()
        {
            System.Collections.Generic.List<PipelineFileStat> list =
                new System.Collections.Generic.List<PipelineFileStat>();

            list.Add(MakeStat(1, "/AREA-A-PIPE-001-A1A",
                "AREA-A-PIPE-001-A1A-1.dxf", "AREA-A-PIPE-001-A1A-2.dxf", "AREA-A-PIPE-001-A1A-3.dxf"));
            list.Add(MakeStat(2, "/AREA-A-PIPE-002-B1A",
                "AREA-A-PIPE-002-B1A-1.dxf", "AREA-A-PIPE-002-B1A-2.dxf"));

            PipelineFileStat failed = MakeStat(3, "/AREA-B-PIPE-0106-C1A");
            failed.Status = "(44,34) Directory not found for file D:/PDMSISO/mess";
            list.Add(failed);

            list.Add(MakeStat(4, "/AREA-B-PIPE-0200-D1A", "AREA-B-PIPE-0200-D1A-1.dxf"));
            list.Add(MakeStat(5, "/AREA-C-PIPE-3301-A1A",
                "AREA-C-PIPE-3301-A1A-1.dxf", "AREA-C-PIPE-3301-A1A-2.dxf"));
            return list;
        }

        /// <summary>--checkopt：列出选项文件里引用的、本机不存在的目录。</summary>
        private static int RunCheckOpt(string optFilePath, string outPath)
        {
            System.Collections.Generic.List<string> missing =
                global::PdmsAddin.PipesHandle.FindMissingOptionFileDirectories(optFilePath);

            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            lines.Add("选项文件: " + optFilePath);
            if (missing.Count == 0)
            {
                lines.Add("  (没有缺失的目录)");
            }
            else
            {
                foreach (string dir in missing) lines.Add("  缺失目录: " + dir);
            }

            if (string.IsNullOrEmpty(outPath))
                outPath = Path.Combine(Path.GetTempPath(), "PdmsAddin.checkopt.txt");

            File.WriteAllText(outPath, string.Join("\r\n", lines.ToArray()));
            return 0;
        }

        /// <summary>模拟用户在下拉框里选一项（水印消失，看得出"选好之后"的样子）。</summary>
        private static void SelectConfig(MyToolsView view, int index)
        {
            System.Windows.Controls.ComboBox combo =
                view.FindName("cboIsoOpt") as System.Windows.Controls.ComboBox;
            if (combo == null || index >= combo.Items.Count) return;
            combo.SelectedIndex = index;
        }

        /// <summary>跑几轮消息循环，让 ElementHost 完成 WPF 的测量/排布。</summary>
        private static void PumpMessages(int rounds)
        {
            for (int i = 0; i < rounds; i++)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(30);
            }
        }

        /// <summary>
        /// 展开「OPT 配置」下拉框并检查自定义模板是否正常。返回 null 表示没问题。
        /// </summary>
        private static string CheckConfigDropDown(MyToolsView view)
        {
            System.Windows.Controls.ComboBox combo =
                view.FindName("cboIsoOpt") as System.Windows.Controls.ComboBox;
            if (combo == null) return "界面上找不到 cboIsoOpt";
            if (!combo.IsEnabled) return null;   // 「无配置」状态本来就是禁用的

            combo.IsDropDownOpen = true;
            PumpMessages(4);

            if (!combo.IsDropDownOpen) return "IsDropDownOpen 置不上位";

            System.Windows.Controls.Primitives.Popup popup =
                combo.Template.FindName("PART_Popup", combo) as System.Windows.Controls.Primitives.Popup;
            if (popup == null) return "自定义模板里没有 PART_Popup";

            System.Windows.FrameworkElement panel = popup.Child as System.Windows.FrameworkElement;
            if (panel == null) return "PART_Popup 没有内容";
            if (panel.ActualWidth <= 0 || panel.ActualHeight <= 0)
                return "下拉面板尺寸为 0（宽 " + panel.ActualWidth + " 高 " + panel.ActualHeight + "）";

            combo.IsDropDownOpen = false;
            PumpMessages(2);
            return null;
        }

        /// <summary>
        /// 诊断模式：用 XamlReader 加载一份松散 XAML（走和正式界面完全一样的
        /// WinForms + ElementHost 通道），渲染成 PNG。
        /// 用它就能一次对比多个样式变体，不用反复改 XAML 重编译。
        /// </summary>
        private static int RunDiag(string xamlPath, string pngPath)
        {
            string logPath = Path.Combine(Path.GetTempPath(), "PdmsAddin.UiPreview.log");
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // 这个进程里没有 System.Windows.Application，pack: 方案不会自动注册，
                // 读一下 UriSchemePack 把 UriParser 注册上。
                // 注意：ResourceAssembly 在 WPF 首次使用时已被赋过值，不能再改，
                // 好在我们用的是带程序集名的绝对形式（/PdmsAddin;component/...），不依赖它。
                string packScheme = System.IO.Packaging.PackUriHelper.UriSchemePack;

                ParserContext context = new ParserContext();
                context.BaseUri = new Uri(packScheme + "://application:,,,/PdmsAddin;component/Wpf/Diag.xaml");

                System.Windows.FrameworkElement root;
                using (MemoryStream stream = new MemoryStream(File.ReadAllBytes(xamlPath)))
                {
                    root = (System.Windows.FrameworkElement)XamlReader.Load(stream, context);
                }

                ElementHost host = new ElementHost();
                host.Dock = DockStyle.Fill;
                host.Child = root;

                Form form = new Form();
                form.Text = "diag";
                form.Width = 760;
                form.Height = 1000;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(4, 4);
                form.ShowInTaskbar = false;
                form.Controls.Add(host);
                form.Show();

                PumpMessages(12);
                root.UpdateLayout();
                SavePng(root, pngPath);
                form.Close();
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(logPath, ex.ToString());
                return 1;
            }
        }

        private static void SavePng(System.Windows.FrameworkElement element, string path)
        {
            int width = (int)Math.Ceiling(element.ActualWidth);
            int height = (int)Math.Ceiling(element.ActualHeight);
            if (width <= 0) width = 520;
            if (height <= 0) height = 880;

            RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element);

            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            using (FileStream fs = new FileStream(path, FileMode.Create))
            {
                encoder.Save(fs);
            }
        }
    }
}
