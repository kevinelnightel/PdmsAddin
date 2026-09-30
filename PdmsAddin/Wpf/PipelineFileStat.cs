using System;
using System.Collections.Generic;

namespace PdmsAddin.Wpf
{
    /// <summary>一个产出文件（名字 + 字节数）。</summary>
    public class FileEntry
    {
        public FileEntry(string name, long bytes)
        {
            Name = name ?? string.Empty;
            Bytes = bytes;
        }

        public string Name { get; private set; }
        public long Bytes { get; private set; }

        /// <summary>给界面绑定用。</summary>
        public string SizeText { get { return PipelineFileStat.FormatSize(Bytes); } }
    }

    /// <summary>
    /// 一根管线这次出图的统计结果。
    /// 纯数据、不依赖 PDMS，界面直接绑定它。
    /// </summary>
    public class PipelineFileStat
    {
        private readonly List<FileEntry> _files = new List<FileEntry>();

        public PipelineFileStat(int index, string pipeline)
        {
            Index = index;
            Pipeline = pipeline ?? string.Empty;
            Status = string.Empty;
        }

        public int Index { get; private set; }
        public string Pipeline { get; private set; }

        /// <summary>失败原因；成功时是空串。</summary>
        public string Status { get; set; }

        public long TotalBytes { get; set; }

        public bool Failed
        {
            get { return Status.Length > 0; }
        }

        public IList<FileEntry> Files
        {
            get { return _files; }
        }

        public void AddFile(string name, long bytes)
        {
            _files.Add(new FileEntry(name, bytes));
            TotalBytes += bytes;
        }

        // ── 下面几个是给 WPF 绑定用的只读属性（绑定只认属性，不认字段）──

        public string IndexText { get { return Index.ToString(); } }
        public int FileCount { get { return _files.Count; } }
        public string SizeText { get { return FormatSize(TotalBytes); } }
        public string StatusText { get { return Failed ? "失败" : "成功"; } }

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024L * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
            return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.0") + " GB";
        }

        /// <summary>
        /// 非出图文件的名字前缀，统计时要排除掉。
        ///
        /// mess 是插件自己写进输出目录的 ISODRAFT 消息文件（MessageFile "&lt;输出目录&gt;\mess"），
        /// 它恰好在**第一条管线**出图的过程中产生 —— 不过滤就会被算成第一条管线的轴测图。
        ///
        /// transfer / cllength / cutpipelist 是 ISODRAFT 另外几类清单文件
        /// （选项文件里的 TransferFile / CllengthFile / CutpipelistFile），也不是轴测图。
        /// 轴测图本身是以管线名开头的，不会撞上这些前缀。
        /// </summary>
        private static readonly string[] NonPlotPrefixes =
        {
            "mess", "transfer", "cllength", "cutpipelist"
        };

        /// <summary>输出目录里的某个文件算不算"这条管线出的轴测图"。</summary>
        public static bool IsPlotOutput(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return false;

            string name = System.IO.Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrEmpty(name)) return false;

            foreach (string prefix in NonPlotPrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
    }
}
