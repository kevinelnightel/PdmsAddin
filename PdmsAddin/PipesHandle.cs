using Aveva.Pdms.Database;
using Aveva.Pdms.Shared;
using Aveva.Pdms.Utilities.CommandLine;
using Aveva.PDMS.Database.Filters;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using static System.Windows.Forms.LinkLabel;

namespace PdmsAddin
{

    public class rowMessage //构筑一个类用来存放每一行的表格数据
    {
        public string name;
    }

    public class PipesHandle
    {
        // 一批任务里第一条管线要先 OVERWRITE 把 mess 建出来，后面的再 APPEND 累积
        private bool _messageFileCreated;

        public void GetProjectMessage()
        {
            List<string> message = new List<string>();  //用一个空的列表来存放信息
            string optProjectPathName = Project.CurrentProject.Name + "iso";    //获取项目的名称
            string optProjectPath = Environment.GetEnvironmentVariable(optProjectPathName);  //获取项目文件夹下的配置文件夹路径
            MessageBox.Show(Tools.PdmsPaths.BuildConfigDirectory(optProjectPath));

            //return message;
        }

        public List<String> AddPipes()  //添加管道
        {
            //获取当前
            DbElement currentElement = CurrentElement.Element;
            //加一个类型过滤器
            TypeFilter pipeTypeFilter = new TypeFilter(DbElementTypeInstance.PIPE);
            //从当前的范围，获取过滤器设置的类型的对象
            DBElementCollection pipeCollection = new DBElementCollection(currentElement, pipeTypeFilter);
            //设置一个要获取的属性，这里是全名
            DbAttribute attName = DbAttributeInstance.FLNN;
            //实例化一个列表用来存放管线名
            List<String> pipeList = new List<String>();

            foreach (DbElement element in pipeCollection)
            {
                string name = element.GetString(attName);
                pipeList.Add(name);
            }
            //返回这个管线名
            return pipeList;
        }

        public void GenerateMaterialList(string optSavePath, string fileSavePath, string pipeLine)  //根据选择的管线名和opt文件，输出matl文件
        {
            this.RunCommand("ISODRAFTMODE");
            this.LoadIsoOptions(optSavePath);
            this.RunCommand("File   \"" + fileSavePath + "\\temp\"  SINGLE"); //这个文件是必须生成的，临时生成一个文件，后面删除
            this.RunCommand("MatlistFile \"" + fileSavePath + "\\matl\" OVERWRITE with 55 lines");   //生成一个matl文件，通过拓展的方式
            this.RunCommand("MessageFile \"" + fileSavePath + "\\mess\" OVERWRITE");
            this.RunCommand("MaterialList  ON");
            this.RunCommand("MaterialList TableDefinition Column 1 PARTNUMBER with Width 20");
            this.RunCommand("Column 2 DESCRIPTION with Width 150");
            this.RunCommand("Column 4 ITEMCODE with Width 20");
            this.RunCommand("Column 5 QUANTITY in Metres with Width 20");
            this.RunCommand("detail   /" + pipeLine);
            this.RunCommand("exit");

            foreach (string file in Directory.GetFiles(fileSavePath))   //生成文件之后除了matl都删除掉
            {
                if(!file.Contains("matl"))
                {
                    File.Delete(file);
                }
            }

        }

        public void GenerateIso(string optSavePath,string fileSavePath ,string pipeLine)    //根据输入的管线名和OPT文件，输出dxf文件
        {
            this.RunCommand("ISODRAFTMODE");
            this.LoadIsoOptions(optSavePath);

            string new1PipeLine = pipeLine.Replace("\"", "'");   //如果管线名里有"符号，替换成'
            string new2PipeLine = new1PipeLine.Replace("/", ".");   //如果管线名里有/符号，替换成.

            this.RunCommand("File dxf  \"" + fileSavePath + "\\" + new2PipeLine + "-\"  SINGLE");

            // 【顺序是关键】必须等 File 之后再设消息文件：
            // File 开新的出图文件时会把会话里已经设好的消息文件重置掉，
            // 放在它前面设等于白设（选项文件里的 MessageFile 也一样会被冲掉）。
            this.SetMessageFile(fileSavePath);

            this.RunCommand("detail   /" + pipeLine);
            this.RunCommand("exit");
        }

        /// <summary>
        /// 把 ISODRAFT 的消息文件指到插件自己的输出目录下（&lt;输出目录&gt;\mess）。
        ///
        /// 【位置】由 GenerateIso 在 File 命令之后调用，这是关键 —— 见那里的注释。
        ///
        /// 【模式】一批任务里第一条管线用 OVERWRITE 先把 mess 建出来
        /// （不依赖"APPEND 能创建不存在的文件"这个假设），之后的管线用 APPEND 累积，
        /// 这样整批的消息都留在一个文件里，方便回查。
        /// 调用方在整批开始前会清空输出目录，所以每批都是一个干净的 mess。
        /// </summary>
        private void SetMessageFile(string outputDir)
        {
            if (string.IsNullOrEmpty(outputDir))
                throw new InvalidOperationException("没有指定轴测图输出目录。");

            string path = outputDir.TrimEnd('\\', '/') + "\\mess";
            string mode = _messageFileCreated ? "APPEND" : "OVERWRITE";
            string commandLine = "MessageFile \"" + path + "\" " + mode;

            string error;
            if (!this.RunCommand(commandLine, out error))
            {
                throw new InvalidOperationException(
                    "设置 ISODRAFT 消息文件失败。\r\n\r\n命令：" + commandLine +
                    "\r\n错误：" + (error ?? "(PDMS 没有返回错误信息)"));
            }

            _messageFileCreated = true;
        }

        /// <summary>
        /// 载入 ISODRAFT 选项文件。
        ///
        /// 【路径必须加双引号】文件名里只要有空格（例如 "0100-DXF - 副本.TXT"），
        /// 写成 $m E:\...\0100-DXF - 副本.TXT 时 PML 只会取到第一个空格之前的部分，
        /// 于是它去读一个不存在的文件 —— 选项文件等于根本没加载，
        /// MessageFile 没被设置，紧接着就报 "(33,193) Message file not set"。
        /// AVEVA 自己的宏（例如 $m "%AVEVA_DESIGN_DFLTS%/STEEL/AISC-CATA"）都是带引号的。
        ///
        /// 顺带检查命令结果：原来 RunCommand 的返回值被完全忽略，
        /// $m 失败时界面上一点提示都没有。
        /// </summary>
        private void LoadIsoOptions(string optFilePath)
        {
            if (string.IsNullOrEmpty(optFilePath))
                throw new InvalidOperationException("没有指定 ISO 选项文件。");

            string commandLine = "$m \"" + optFilePath + "\"";
            string error;
            if (!this.RunCommand(commandLine, out error))
            {
                throw new InvalidOperationException(
                    "载入 ISO 选项文件失败。\r\n\r\n命令：" + commandLine +
                    "\r\n错误：" + (error ?? "(PDMS 没有返回错误信息)"));
            }
        }

        /// <summary>
        /// 找出选项文件里写死、但在本机并不存在的目录。
        ///
        /// 选项文件里常写 MessageFile "D:/PDMSISO/mess" APPEND 这种绝对路径。
        /// 目标机器上没有 D:\PDMSISO 时这一行就失败：
        ///     (44,34) Directory not found for file D:/PDMSISO/mess
        /// 而它通常位于文件中段（inch.TXT 是第 76 / 共 242 行），$m 就此中断 ——
        /// 后面一大半 ISODRAFT 选项根本没生效，出图结果会静默地不对。
        ///
        /// 含 %变量% 的路径（例如 %PDMSUSER%\mess）由 PDMS 自己展开，这里跳过；
        /// 相对路径也不碰。不改用户的配置文件，只是把缺的目录找出来。
        /// </summary>
        public static List<string> FindMissingOptionFileDirectories(string optFilePath)
        {
            List<string> missing = new List<string>();
            if (string.IsNullOrEmpty(optFilePath) || !File.Exists(optFilePath)) return missing;

            string[] lines;
            try
            {
                lines = File.ReadAllLines(optFilePath);
            }
            catch (Exception)
            {
                return missing;   // 读不了就交给 $m 去报原始错误
            }

            foreach (string raw in lines)
            {
                string path = ExtractMessageFilePath(raw);
                if (path == null) continue;
                if (path.IndexOf('%') >= 0) continue;               // PDMS 变量，管不了
                if (!System.IO.Path.IsPathRooted(path)) continue;   // 相对路径，不碰

                string dir;
                try
                {
                    dir = System.IO.Path.GetDirectoryName(path);
                }
                catch (Exception)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir) && !missing.Contains(dir))
                    missing.Add(dir);
            }

            return missing;
        }

        /// <summary>从一行 MessageFile / messagefilename 里取出路径参数；不是这种行就返回 null。</summary>
        private static string ExtractMessageFilePath(string rawLine)
        {
            string line = rawLine.Trim();
            if (!line.StartsWith("messagefile", StringComparison.OrdinalIgnoreCase))
                return null;

            int sp = line.IndexOfAny(new char[] { ' ', '\t' });
            if (sp < 0) return null;

            string args = line.Substring(sp + 1).TrimStart();
            if (args.Length == 0) return null;

            string path;
            if (args[0] == '"')
            {
                int end = args.IndexOf('"', 1);
                if (end < 0) return null;
                path = args.Substring(1, end - 1);
            }
            else
            {
                int sp2 = args.IndexOfAny(new char[] { ' ', '\t' });
                path = sp2 < 0 ? args : args.Substring(0, sp2);
            }

            path = Tools.PdmsPaths.NormalizeOptionFilePath(path);
            return path.Length == 0 ? null : path;
        }

        public void ClearFilePathFiles(string fileSavePath)    //用来请问对应文件夹内的所有文件
        {
            foreach (string file in Directory.GetFiles(fileSavePath))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"删除文件 {file} 失败：{ex.Message}");
                }
            }
        }
 
        /// <summary>执行一条 PML 命令（原来的调用方式，不关心结果）。</summary>
        public void RunCommand(string commandLine)       //用来执行PML代码
        {
            string ignored;
            this.RunCommand(commandLine, out ignored);
        }

        /// <summary>
        /// 执行一条 PML 命令并返回是否成功。
        /// 失败时 error 形如 "(33,193) Message file not set"。
        /// </summary>
        public bool RunCommand(string commandLine, out string error)
        {
            Command myCommand = Command.CreateCommand(commandLine);
            bool ok = myCommand.Run();
            error = ok ? null : DescribeError(myCommand);
            return ok;
        }

        /// <summary>
        /// 把 PML 错误拼成 "(模块号,消息号) 文本"。
        /// PDMS 界面上显示的 "(33,193)" 就是这两个号。
        /// </summary>
        private static string DescribeError(Command command)
        {
            try
            {
                Aveva.Pdms.Utilities.Messaging.PdmsMessage message = command.Error;
                if (message == null)
                {
                    // Command.Error 有时是空的，退回上一次全局错误
                    message = Aveva.Pdms.Utilities.Messaging.PdmsMessage.GetLastError();
                }
                if (message == null) return null;

                return FormatMessage(message);
            }
            catch (Exception)
            {
                // 取错误信息本身不该再把主流程搞挂
                return null;
            }
        }

        private static string FormatMessage(Aveva.Pdms.Utilities.Messaging.PdmsMessage message)
        {
            try
            {
                string code = "(" + message.ModuleNumber + "," + message.MessageNumber + ")";
                string text = message.MessageText();
                return string.IsNullOrEmpty(text) ? code : code + " " + text;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static bool MergeDxfIntoDwg(string dxfPath, string dwgPath)  //用来合并dxf图纸和dwg底图
        {
            // 合并工具和 PdmsAddin.dll 放在同一个目录，由 DLL 自己的位置推出来
            string exePath = Tools.AddinPaths.MergeDxfAndDwgExe;

            // 检查 exe 是否存在
            if (!System.IO.File.Exists(exePath))
            {
                MessageBox.Show("合并工具未找到：\r\n" + exePath +
                    "\r\n\r\n请把它放在 PdmsAddin.dll 同一个目录下。");
                return false;
            }

            // 参数：用双引号括起路径，以处理空格
            string args = $"\"{dxfPath}\" \"{dwgPath}\"";

            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo();
                startInfo.FileName = exePath;
                startInfo.Arguments = args;
                startInfo.UseShellExecute = false;          // 不使用系统 Shell
                startInfo.RedirectStandardOutput = true;    // 捕获输出
                startInfo.RedirectStandardError = true;     // 捕获错误
                startInfo.CreateNoWindow = true;            // 不显示控制台窗口

                using (Process process = Process.Start(startInfo))
                {
                    // 等待进程结束
                    process.WaitForExit();

                    // 读取输出信息
                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();

                    PipesHandle mypPpeHandle = new PipesHandle();

                    if (process.ExitCode == 0)
                    {
                        string filename = Path.GetFileNameWithoutExtension(dxfPath);
                        mypPpeHandle.RunCommand("$P " + filename + " is merged");
                        return true;
                    }
                    else
                    {
                        MessageBox.Show($"合并失败 (ExitCode: {process.ExitCode})\n错误信息: {error}", "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"启动外部进程时出错: {ex.Message}", "异常", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        //用来测试代码
        public void TestCode(string commandLine)
        {
            Command myCommand;
            myCommand = Command.CreateCommand("$p " + commandLine);
            myCommand.Run();
        }
    }
}
