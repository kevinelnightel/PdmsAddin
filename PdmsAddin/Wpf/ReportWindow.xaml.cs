using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;

namespace PdmsAddin.Wpf
{
    /// <summary>
    /// 「文件生成统计」预览窗口。
    ///
    /// 用 WPF Window 而不是 WinForms 窗体：内容本来就是 WPF，
    /// 不必再套一层 ElementHost。PDMS 进程里没有 System.Windows.Application，
    /// 但 Window 不依赖它，只要线程上有 Dispatcher（ElementHost 已经建好了）就能弹。
    ///
    /// 导出走的是和材料表同一条通道：写统计 TSV → 调 MaterialHandle.exe --report → 生成真 xlsx。
    /// </summary>
    public partial class ReportWindow : Window
    {
        private readonly IList<PipelineFileStat> _stats;
        private readonly string _outputDir;
        private readonly ReportView _view;

        public ReportWindow(IList<PipelineFileStat> stats, string outputDir)
        {
            InitializeComponent();

            _stats = stats ?? new List<PipelineFileStat>();
            _outputDir = outputDir ?? string.Empty;

            // 内容用代码塞（XAML 里 clr-namespace 引用会被同名的 PdmsAddin 类遮蔽）
            _view = new ReportView();
            Content = _view;

            _view.SetReport(_stats, _outputDir);
            _view.ExportRequested += OnExportRequested;
            _view.OpenFolderRequested += OnOpenFolderRequested;
            _view.CloseRequested += OnCloseRequested;

            TrySetOwnerToPdms();
        }

        /// <summary>把窗口挂到 PDMS 主窗口上，免得弹在 PDMS 后面。</summary>
        private void TrySetOwnerToPdms()
        {
            try
            {
                IntPtr handle = Process.GetCurrentProcess().MainWindowHandle;
                if (handle != IntPtr.Zero)
                    new System.Windows.Interop.WindowInteropHelper(this).Owner = handle;
            }
            catch (Exception)
            {
                // 拿不到主窗口就算了，不影响功能
            }
        }

        // ══════════════ 导出 Excel ══════════════

        private void OnExportRequested(object sender, EventArgs e)
        {
            if (_stats.Count == 0)
            {
                System.Windows.Forms.MessageBox.Show("还没有统计数据。", "导出",
                    System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information);
                return;
            }

            string target;
            using (System.Windows.Forms.SaveFileDialog dialog = new System.Windows.Forms.SaveFileDialog())
            {
                dialog.Title = "导出文件生成统计";
                dialog.Filter = "Excel 工作簿 (*.xlsx)|*.xlsx";
                dialog.FileName = "文件生成统计.xlsx";
                dialog.OverwritePrompt = true;
                if (Directory.Exists(_outputDir)) dialog.InitialDirectory = _outputDir;

                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                target = dialog.FileName;
            }

            try
            {
                // 导出工具和 PdmsAddin.dll 放在同一个目录，由 DLL 自己的位置推出来
                string materialHandleExe = Tools.AddinPaths.MaterialHandleExe;

                if (!File.Exists(materialHandleExe))
                {
                    System.Windows.Forms.MessageBox.Show(
                        "找不到导出工具，无法生成 Excel：\r\n\r\n" + materialHandleExe +
                        "\r\n\r\n请把它放在 PdmsAddin.dll 同一个目录下。",
                        "导出失败", System.Windows.Forms.MessageBoxButtons.OK,
                        System.Windows.Forms.MessageBoxIcon.Error);
                    return;
                }

                // 统计结果先写成 TSV，交给 MaterialHandle.exe 用 ClosedXML 生成 xlsx
                string tsvPath = Path.Combine(Path.GetTempPath(), "PdmsAddin_fileReport.tsv");
                File.WriteAllText(tsvPath, BuildTsv(_stats), new UTF8Encoding(true));

                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = materialHandleExe,
                    Arguments = "--report \"" + tsvPath + "\" \"" + target + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                string error;
                using (Process process = Process.Start(startInfo))
                {
                    process.StandardOutput.ReadToEnd();
                    error = process.StandardError.ReadToEnd();
                    process.WaitForExit();

                    if (process.ExitCode != 0)
                    {
                        System.Windows.Forms.MessageBox.Show(
                            "导出失败（ExitCode=" + process.ExitCode + "）：\r\n\r\n" + error,
                            "导出失败", System.Windows.Forms.MessageBoxButtons.OK,
                            System.Windows.Forms.MessageBoxIcon.Error);
                        return;
                    }
                }

                System.Windows.Forms.MessageBox.Show("已导出：\r\n\r\n" + target, "导出成功",
                    System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show("导出失败：\r\n\r\n" + ex, "导出失败",
                    System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// 每行 4 列：管线号 \t 文件名 \t 字节数 \t 状态。
        /// 没产出文件的管线也用一行占位（文件名为空、字节数 0），这样汇总表里看得到它。
        /// </summary>
        private static string BuildTsv(IList<PipelineFileStat> stats)
        {
            StringBuilder sb = new StringBuilder();

            foreach (PipelineFileStat stat in stats)
            {
                string status = Sanitize(stat.Failed ? stat.Status : "成功");
                string pipeline = Sanitize(stat.Pipeline);

                if (stat.Files.Count == 0)
                {
                    sb.Append(pipeline).Append('\t').Append('\t').Append('0')
                      .Append('\t').Append(status).Append("\r\n");
                    continue;
                }

                foreach (FileEntry file in stat.Files)
                {
                    sb.Append(pipeline).Append('\t').Append(Sanitize(file.Name)).Append('\t')
                      .Append(file.Bytes).Append('\t').Append(status).Append("\r\n");
                }
            }

            return sb.ToString();
        }

        /// <summary>制表符和换行会把 TSV 拆坏，换成空格。</summary>
        private static string Sanitize(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        // ══════════════ 其它按钮 ══════════════

        private void OnOpenFolderRequested(object sender, EventArgs e)
        {
            try
            {
                if (Directory.Exists(_outputDir))
                    Process.Start("explorer.exe", "\"" + _outputDir + "\"");
                else
                    System.Windows.Forms.MessageBox.Show("无该路径：\r\n\r\n" + _outputDir, "打开输出目录",
                        System.Windows.Forms.MessageBoxButtons.OK,
                        System.Windows.Forms.MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show("打开目录失败：\r\n\r\n" + ex.Message, "打开输出目录",
                    System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
            }
        }

        private void OnCloseRequested(object sender, EventArgs e)
        {
            Close();
        }
    }
}
