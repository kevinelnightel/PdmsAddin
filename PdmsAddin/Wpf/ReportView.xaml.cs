using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace PdmsAddin.Wpf
{
    /// <summary>
    /// 文件生成统计的预览界面（纯 WPF，不含任何 PDMS 依赖）。
    /// 数据用 SetReport() 灌进来；导出/打开目录/关闭都通过事件交回宿主。
    /// </summary>
    public partial class ReportView : UserControl
    {
        private IList<PipelineFileStat> _stats = new List<PipelineFileStat>();
        private string _outputDir = string.Empty;

        public event EventHandler ExportRequested;
        public event EventHandler OpenFolderRequested;
        public event EventHandler CloseRequested;

        public ReportView()
        {
            InitializeComponent();
        }

        public string OutputDirectory
        {
            get { return _outputDir; }
        }

        public IList<PipelineFileStat> Stats
        {
            get { return _stats; }
        }

        /// <summary>灌入统计结果。</summary>
        public void SetReport(IList<PipelineFileStat> stats, string outputDir)
        {
            _stats = stats ?? new List<PipelineFileStat>();
            _outputDir = outputDir ?? string.Empty;

            lstStats.ItemsSource = _stats;

            int totalFiles = 0;
            long totalBytes = 0;
            int failed = 0;
            foreach (PipelineFileStat stat in _stats)
            {
                totalFiles += stat.FileCount;
                totalBytes += stat.TotalBytes;
                if (stat.Failed) failed++;
            }

            string subtitle = _stats.Count + " 条管线 · 共 " + totalFiles + " 个文件 · "
                              + PipelineFileStat.FormatSize(totalBytes);
            if (failed > 0) subtitle += " · 失败 " + failed + " 条";
            if (_outputDir.Length > 0) subtitle += "    输出目录：" + _outputDir;
            txtSubtitle.Text = subtitle;

            btnExport.IsEnabled = _stats.Count > 0;

            if (_stats.Count > 0)
                lstStats.SelectedIndex = 0;
            else
                ShowDetail(null);

            AdjustColumns();
        }

        private void OnListSizeChanged(object sender, SizeChangedEventArgs e)
        {
            AdjustColumns();
        }

        /// <summary>
        /// GridViewColumn 不支持星号宽度，只能自己算：
        /// 把"管线号"那一列撑满剩余宽度，否则窗口一拉宽右边就空一大片。
        /// </summary>
        private void AdjustColumns()
        {
            GridView grid = lstStats.View as GridView;
            if (grid == null || grid.Columns.Count < 5) return;

            double used = 0;
            for (int i = 0; i < grid.Columns.Count; i++)
            {
                if (i != 1) used += grid.Columns[i].Width;
            }

            double available = lstStats.ActualWidth - used - 24;   // 24：竖向滚动条 + 内边距
            grid.Columns[1].Width = available < 220 ? 220 : available;
        }

        private void OnStatSelected(object sender, SelectionChangedEventArgs e)
        {
            ShowDetail(lstStats.SelectedItem as PipelineFileStat);
        }

        private void ShowDetail(PipelineFileStat stat)
        {
            if (stat == null)
            {
                txtDetailTitle.Text = "（没有记录）";
                lstFiles.ItemsSource = null;
                txtDetailError.Visibility = Visibility.Collapsed;
                return;
            }

            txtDetailTitle.Text = stat.Index + ". " + stat.Pipeline
                                  + "　（" + stat.FileCount + " 个文件 · " + stat.SizeText + "）";
            lstFiles.ItemsSource = stat.Files;

            if (stat.Failed)
            {
                txtDetailError.Text = "失败原因：" + stat.Status;
                txtDetailError.Visibility = Visibility.Visible;
            }
            else
            {
                txtDetailError.Visibility = Visibility.Collapsed;
            }
        }

        private void OnExport(object sender, RoutedEventArgs e) { Raise(ExportRequested); }

        private void OnOpenFolder(object sender, RoutedEventArgs e) { Raise(OpenFolderRequested); }

        private void OnClose(object sender, RoutedEventArgs e) { Raise(CloseRequested); }

        private void Raise(EventHandler handler)
        {
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
