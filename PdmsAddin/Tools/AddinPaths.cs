using System;
using System.IO;

namespace PdmsAddin.Tools
{
    /// <summary>
    /// 插件自带的外部工具（MaterialHandle.exe / MergeDxfAndDwg.exe）的路径解析。
    ///
    /// 原来这两条路径是写死的 C:\AVEVA\PdmsAddin\...，插件只要装到别的目录就全找不到。
    /// 改成：工具和 PdmsAddin.dll 放在同一个目录，用本程序集自己的位置去推 ——
    /// DLL 在哪，工具就在哪，不用再做任何配置。
    /// </summary>
    public static class AddinPaths
    {
        private static string _baseDirectory;

        /// <summary>PdmsAddin.dll 所在目录（配套工具也放在这里）。</summary>
        public static string BaseDirectory
        {
            get
            {
                if (_baseDirectory == null)
                {
                    string dir = null;
                    try
                    {
                        dir = Path.GetDirectoryName(typeof(AddinPaths).Assembly.Location);
                    }
                    catch (Exception)
                    {
                        // 程序集是以字节数组加载的（Location 为空）之类，下面有兜底
                    }

                    if (string.IsNullOrEmpty(dir))
                    {
                        try { dir = AppDomain.CurrentDomain.BaseDirectory; }
                        catch (Exception) { }
                    }

                    _baseDirectory = dir ?? string.Empty;
                }
                return _baseDirectory;
            }
        }

        /// <summary>材料表 / 统计 Excel 的生成工具。</summary>
        public static string MaterialHandleExe { get { return Combine("MaterialHandle.exe"); } }

        /// <summary>DXF 合并到底图 DWG 的工具。</summary>
        public static string MergeDxfAndDwgExe { get { return Combine("MergeDxfAndDwg.exe"); } }

        private static string Combine(string fileName)
        {
            string dir = BaseDirectory;
            return dir.Length == 0 ? fileName : Path.Combine(dir, fileName);
        }
    }
}
