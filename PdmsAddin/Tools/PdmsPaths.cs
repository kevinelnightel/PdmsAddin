using System;

namespace PdmsAddin.Tools
{
    /// <summary>PDMS 侧路径的拼装与规范化。</summary>
    public static class PdmsPaths
    {
        /// <summary>
        /// 拼出项目的默认 ISO 配置目录：环境变量 %&lt;项目名&gt;iso% + \std
        ///
        /// 【为什么不能再用 Replace(@"\\", @"\")】
        /// 原来那行是想消掉"多出来的一个反斜杠"—— 环境变量本身以 \ 结尾时，
        /// 再拼上 "\std\" 就会出现连续的 \\。但 Replace 是**全局**替换，
        /// 它会把 UNC 路径（网络共享）开头的那两个反斜杠也吃掉一个：
        ///     \\192.168.1.10\share\hgjiso   →   \192.168.1.10\share\hgjiso   ✗ 读不到
        ///
        /// 所以改成：只去掉**结尾**多余的分隔符，开头的 UNC 前缀原样保留。
        /// </summary>
        public static string BuildConfigDirectory(string projectIsoEnvValue)
        {
            if (string.IsNullOrEmpty(projectIsoEnvValue)) return string.Empty;

            // TrimEnd 只动结尾，碰不到开头的 \\
            string root = projectIsoEnvValue.TrimEnd('\\', '/');
            if (root.Length == 0) return string.Empty;

            return root + @"\std";
        }

        /// <summary>
        /// 规范化选项文件里引用的路径：统一成反斜杠，并去掉写在最前面的那一个分隔符
        /// （选项文件里常见 /%PDMSUSER%/mess 这种写法）。
        ///
        /// 但 UNC 路径（\\server\share\...）开头的两个反斜杠必须保留 ——
        /// 用 TrimStart('\\') 会把它们全删掉，路径就废了。
        /// </summary>
        public static string NormalizeOptionFilePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;

            path = path.Replace('/', '\\');
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return path;   // UNC，原样保留

            return path.TrimStart('\\');
        }
    }
}
