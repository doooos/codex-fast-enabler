using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace CodexFastEnabler
{
    public static class CodexLocator
    {
        public static string GetDefaultCopyOutputRoot()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "CodexFast");
        }

        public static List<CodexInstallInfo> DetectAll()
        {
            List<CodexInstallInfo> results = new List<CodexInstallInfo>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Check Microsoft Store / MSIX packages from Registry (fast, no subprocess)
            foreach (string pkgRoot in FindMsixPackageRootsFromRegistry())
            {
                CodexInstallInfo info = TryResolveFromPath(pkgRoot);
                if (info != null && seen.Add(info.AppDir))
                {
                    results.Add(info);
                }
            }

            // 2. Fallback: PowerShell Get-AppxPackage if registry found none
            if (results.Count == 0)
            {
                foreach (string pkgRoot in FindMsixPackageRootsFromPowerShell())
                {
                    CodexInstallInfo info = TryResolveFromPath(pkgRoot);
                    if (info != null && seen.Add(info.AppDir))
                    {
                        results.Add(info);
                    }
                }
            }

            // 3. Check standard Electron installation directories
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            List<string> standardCandidates = new List<string>
            {
                Path.Combine(localAppData, "Programs", "Codex"),
                Path.Combine(localAppData, "Programs", "OpenAI Codex"),
                Path.Combine(localAppData, "Codex"),
                Path.Combine(programFiles, "Codex"),
                Path.Combine(programFiles, "OpenAI Codex"),
                Path.Combine(programFilesX86, "Codex")
            };

            // Also inspect Squirrel-style app-* folders under %LocalAppData%\Codex
            string squirrelRoot = Path.Combine(localAppData, "Codex");
            if (Directory.Exists(squirrelRoot))
            {
                try
                {
                    string[] appDirs = Directory.GetDirectories(squirrelRoot, "app-*");
                    Array.Sort(appDirs, StringComparer.OrdinalIgnoreCase);
                    Array.Reverse(appDirs);
                    foreach (string d in appDirs)
                    {
                        standardCandidates.Add(d);
                    }
                }
                catch
                {
                    // Ignore
                }
            }

            foreach (string candidate in standardCandidates)
            {
                if (Directory.Exists(candidate))
                {
                    CodexInstallInfo info = TryResolveFromPath(candidate);
                    if (info != null && seen.Add(info.AppDir))
                    {
                        results.Add(info);
                    }
                }
            }

            // 4. Check already-generated CodexFast copy
            string copyAppDir = Path.Combine(GetDefaultCopyOutputRoot(), "app");
            if (Directory.Exists(copyAppDir))
            {
                CodexInstallInfo copyInfo = TryResolveFromPath(copyAppDir);
                if (copyInfo != null && seen.Add(copyInfo.AppDir))
                {
                    copyInfo.Kind = InstallKind.PatchedCopy;
                    copyInfo.DisplayName = "已生成的 Codex Fast 独立副本";
                    results.Add(copyInfo);
                }
            }

            return results;
        }

        public static CodexInstallInfo TryResolveFromPath(string inputPath)
        {
            if (string.IsNullOrWhiteSpace(inputPath))
            {
                return null;
            }

            string cleanPath = inputPath.Trim().Trim('"');
            if (!File.Exists(cleanPath) && !Directory.Exists(cleanPath))
            {
                return null;
            }

            string startDir = File.Exists(cleanPath) ? Path.GetDirectoryName(cleanPath) : cleanPath;
            if (string.IsNullOrEmpty(startDir))
            {
                return null;
            }

            // Build candidate app root directories from the user's selected file/folder
            List<string> candidates = new List<string>();
            candidates.Add(startDir);
            candidates.Add(Path.Combine(startDir, "app"));

            string parent = Path.GetDirectoryName(startDir);
            if (!string.IsNullOrEmpty(parent))
            {
                candidates.Add(parent);
                string grandParent = Path.GetDirectoryName(parent);
                if (!string.IsNullOrEmpty(grandParent))
                {
                    candidates.Add(grandParent);
                }
            }

            foreach (string appDir in candidates)
            {
                CodexInstallInfo info = TryBuildInstallInfo(appDir);
                if (info != null)
                {
                    return info;
                }
            }

            return null;
        }

        private static CodexInstallInfo TryBuildInstallInfo(string appDir)
        {
            if (string.IsNullOrWhiteSpace(appDir) || !Directory.Exists(appDir))
            {
                return null;
            }

            string resourcesDir = Path.Combine(appDir, "resources");
            if (!Directory.Exists(resourcesDir))
            {
                return null;
            }

            string exePath = FindElectronExecutable(appDir);
            if (string.IsNullOrEmpty(exePath))
            {
                return null;
            }

            bool hasAsar = File.Exists(Path.Combine(resourcesDir, "app.asar"));
            bool hasWebviewAsar = File.Exists(Path.Combine(resourcesDir, "webview.asar"));
            bool hasUnpackedApp = Directory.Exists(Path.Combine(resourcesDir, "app"));
            bool hasAsarBak = File.Exists(Path.Combine(resourcesDir, "app.asar.fastbak")) ||
                              File.Exists(Path.Combine(resourcesDir, "app.asar1"));

            if (!hasAsar && !hasWebviewAsar && !hasUnpackedApp && !hasAsarBak)
            {
                return null;
            }

            string fullAppDir = Path.GetFullPath(appDir);
            bool isMsix = fullAppDir.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0;
            bool hasMarker = File.Exists(Path.Combine(fullAppDir, ".codex-fast-patch.json"));
            bool isWritable = !isMsix && CheckDirectoryWritable(fullAppDir) && CheckDirectoryWritable(resourcesDir);

            InstallKind kind;
            string displayName;
            if (isMsix)
            {
                kind = InstallKind.MsixStore;
                displayName = "Microsoft Store 商店版 (MSIX)";
            }
            else if (hasMarker && fullAppDir.IndexOf("CodexFast", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                kind = InstallKind.PatchedCopy;
                displayName = "Codex Fast 独立副本";
            }
            else if (isWritable)
            {
                kind = InstallKind.WritableDir;
                displayName = "本地可写目录安装版";
            }
            else
            {
                kind = InstallKind.ReadOnlyDir;
                displayName = "受保护/只读目录安装版";
            }

            string version = string.Empty;
            try
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(fvi.ProductVersion))
                {
                    version = fvi.ProductVersion.Trim();
                }
                else if (!string.IsNullOrWhiteSpace(fvi.FileVersion))
                {
                    version = fvi.FileVersion.Trim();
                }
            }
            catch
            {
                // Ignore
            }

            string pkgRoot = string.Empty;
            if (isMsix)
            {
                string parentDir = Path.GetDirectoryName(fullAppDir);
                pkgRoot = !string.IsNullOrEmpty(parentDir) &&
                          string.Equals(Path.GetFileName(fullAppDir), "app", StringComparison.OrdinalIgnoreCase)
                    ? parentDir
                    : fullAppDir;
            }

            return new CodexInstallInfo
            {
                AppDir = fullAppDir,
                ExecutablePath = exePath,
                ResourcesDir = resourcesDir,
                PackageRoot = pkgRoot,
                DisplayName = displayName,
                Version = version,
                Kind = kind,
                IsWritable = isWritable,
                HasAppAsar = hasAsar,
                HasWebviewAsar = hasWebviewAsar,
                HasUnpackedAppDir = hasUnpackedApp,
                HasAsarBackup = hasAsarBak,
                HasExeBackup = File.Exists(exePath + ".fastbak"),
                HasPatchMarker = hasMarker
            };
        }

        private static string FindElectronExecutable(string appDir)
        {
            string codexExe = Path.Combine(appDir, "Codex.exe");
            string chatgptExe = Path.Combine(appDir, "ChatGPT.exe");

            // In modern Owl builds (26.1215+), Codex.exe is a ~19KB MSIX stub that fails outside WindowsApps,
            // while ChatGPT.exe (~5MB) is the real Owl/Chromium host executable reading owl-app.ini.
            if (File.Exists(chatgptExe))
            {
                long chatgptSize = new FileInfo(chatgptExe).Length;
                long codexSize = File.Exists(codexExe) ? new FileInfo(codexExe).Length : 0;
                if (chatgptSize >= 1024 * 1024 && (codexSize == 0 || codexSize < 512 * 1024))
                {
                    return chatgptExe;
                }
            }

            if (File.Exists(codexExe))
            {
                return codexExe;
            }

            if (File.Exists(chatgptExe))
            {
                return chatgptExe;
            }

            try
            {
                string[] exes = Directory.GetFiles(appDir, "*.exe");
                foreach (string exe in exes)
                {
                    string name = Path.GetFileName(exe);
                    if (name.IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("sandbox", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("chrome_proxy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("elevation", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    if (name.IndexOf("Codex", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return exe;
                    }
                }
            }
            catch
            {
                // Ignore
            }

            return null;
        }

        private static bool CheckDirectoryWritable(string dirPath)
        {
            string probe = Path.Combine(dirPath, ".codex_fast_write_probe_" + Guid.NewGuid().ToString("N"));
            try
            {
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                try
                {
                    if (File.Exists(probe))
                    {
                        File.Delete(probe);
                    }
                }
                catch
                {
                    // Ignore
                }
                return false;
            }
        }

        private static List<string> FindMsixPackageRootsFromRegistry()
        {
            List<string> roots = new List<string>();
            const string regPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(regPath))
                {
                    if (key == null)
                    {
                        return roots;
                    }

                    string[] subNames = key.GetSubKeyNames();
                    Array.Sort(subNames, StringComparer.OrdinalIgnoreCase);
                    Array.Reverse(subNames); // Prefer newer version first

                    foreach (string subName in subNames)
                    {
                        if (subName.IndexOf("OpenAI.Codex", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        using (RegistryKey pkgKey = key.OpenSubKey(subName))
                        {
                            if (pkgKey == null)
                            {
                                continue;
                            }

                            string folder = pkgKey.GetValue("PackageRootFolder") as string;
                            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                            {
                                roots.Add(folder);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore registry errors
            }

            return roots;
        }

        private static List<string> FindMsixPackageRootsFromPowerShell()
        {
            List<string> roots = new List<string>();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Get-AppxPackage -Name '*OpenAI.Codex*' | Sort-Object Version -Descending | Select-Object -ExpandProperty InstallLocation\"";
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;

                using (Process proc = Process.Start(psi))
                {
                    if (proc != null)
                    {
                        string output = proc.StandardOutput.ReadToEnd();
                        proc.WaitForExit(5000);
                        string[] lines = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (string line in lines)
                        {
                            string trimmed = line.Trim();
                            if (!string.IsNullOrEmpty(trimmed) && Directory.Exists(trimmed))
                            {
                                roots.Add(trimmed);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore
            }
            return roots;
        }
    }
}
