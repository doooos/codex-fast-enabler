using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CodexFastEnabler
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                return RunCli(args);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static int RunCli(string[] args)
        {
            string cmd = args[0].Trim().ToLowerInvariant();
            string resultJsonPath = GetOption(args, "--result");

            if (cmd == "--help" || cmd == "-h" || cmd == "help")
            {
                Console.WriteLine("Codex App Fast 模式一键开启工具 (CLI)");
                Console.WriteLine("用法:");
                Console.WriteLine("  detect [--result <json>]");
                Console.WriteLine("  status --path <dir|exe> [--result <json>]");
                Console.WriteLine("  apply  --path <dir|exe> [--mode copy|inplace] [--copy-root <dir>] [--no-shortcut] [--shortcut <lnk>] [--no-close] [--result <json>]");
                Console.WriteLine("  restore --path <dir|exe> [--no-close] [--result <json>]");
                return 0;
            }

            try
            {
                if (cmd == "detect")
                {
                    List<CodexInstallInfo> list = CodexLocator.DetectAll();
                    WriteOutput(resultJsonPath, list);
                    return 0;
                }

                if (cmd == "status")
                {
                    string path = GetOption(args, "--path");
                    StatusReport status = PatchEngine.Inspect(path);
                    WriteOutput(resultJsonPath, status);
                    return status.Install != null ? 0 : 1;
                }

                if (cmd == "apply")
                {
                    string path = GetOption(args, "--path");
                    string modeStr = GetOption(args, "--mode");
                    string copyRoot = GetOption(args, "--copy-root");
                    string shortcutPath = GetOption(args, "--shortcut");
                    bool noShortcut = HasFlag(args, "--no-shortcut");
                    bool noClose = HasFlag(args, "--no-close");

                    PatchOptions options = new PatchOptions
                    {
                        SourcePath = path,
                        Mode = string.Equals(modeStr, "inplace", StringComparison.OrdinalIgnoreCase)
                            ? PatchMode.InPlaceMode
                            : PatchMode.CopyMode,
                        CopyOutputRoot = copyRoot,
                        CreateDesktopShortcut = !noShortcut,
                        ShortcutPathOverride = shortcutPath,
                        CloseRunningCodex = !noClose
                    };

                    PatchResult result = PatchEngine.Apply(options, null, null);
                    WriteOutput(resultJsonPath, result);
                    return result.Success ? 0 : 1;
                }

                if (cmd == "restore")
                {
                    string path = GetOption(args, "--path");
                    bool noClose = HasFlag(args, "--no-close");
                    RestoreResult result = PatchEngine.Restore(path, !noClose, null);
                    WriteOutput(resultJsonPath, result);
                    return result.Success ? 0 : 1;
                }

                WriteOutput(resultJsonPath, new { Success = false, ErrorMessage = "未知命令：" + cmd });
                return 1;
            }
            catch (Exception ex)
            {
                WriteOutput(resultJsonPath, new { Success = false, ErrorMessage = ex.Message });
                return 1;
            }
        }

        private static string GetOption(string[] args, string name)
        {
            for (int i = 1; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return string.Empty;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void WriteOutput(string jsonPath, object payload)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            string json = serializer.Serialize(payload);
            if (!string.IsNullOrWhiteSpace(jsonPath))
            {
                string parent = Path.GetDirectoryName(Path.GetFullPath(jsonPath));
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }
                File.WriteAllText(jsonPath, json, new UTF8Encoding(false));
            }
            else
            {
                Console.WriteLine(json);
            }
        }
    }
}
