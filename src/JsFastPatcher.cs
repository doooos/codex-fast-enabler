using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexFastEnabler
{
    public static class JsFastPatcher
    {
        private const string FeatureKey = "statsig_default_enable_features";
        private const string FastModeKey = "fast_mode";

        private static readonly Regex RegexAlreadyPatched = new Regex(
            @"(?:,\s*(?:true|!0)|return\s+(?:true|!0)(?:\s*\|\|\s*\([^;{}]+\))?)\s*;?\s*\}$",
            RegexOptions.Compiled);

        // Exact React Compiler memoized tail: ...):r=e[2],r} -> ...):r=e[2],true}
        private static readonly Regex RegexMemoTail = new Regex(
            @"(\):[A-Za-z_$][\w$]*=[A-Za-z_$][\w$]*\[\d+\],)([A-Za-z_$][\w$]*)(\s*;?\s*\})$",
            RegexOptions.Compiled);

        // General comma-operator return tail: return ...,r} -> return ...,true}
        private static readonly Regex RegexCommaReturnTail = new Regex(
            @"(return\s+[^;{}]+,)([A-Za-z_$][\w$]*)(\s*;?\s*\})$",
            RegexOptions.Compiled);

        // Direct return expression referencing fast_mode: return n?.fast_mode===!0&&Ot(t)} -> return true||(...)
        private static readonly Regex RegexDirectReturnFastMode = new Regex(
            @"(return\s+)([^;{}]*fast_mode[^;{}]*)(\s*;?\s*\})$",
            RegexOptions.Compiled);

        // Simple variable return tail: ...;return r} -> ...;return true}
        private static readonly Regex RegexSimpleReturnIdent = new Regex(
            @"(return\s+)([A-Za-z_$][\w$]*)(\s*;?\s*\})$",
            RegexOptions.Compiled);

        private static readonly Regex RegexFuncHeaderBeforeBrace = new Regex(
            @"function\s+([A-Za-z_$][\w$]*)?\s*\([^()]*\)\s*$",
            RegexOptions.Compiled);

        private static readonly Regex RegexArrowHeaderBeforeBrace = new Regex(
            @"(?:(?:const|let|var)\s+([A-Za-z_$][\w$]*)\s*=\s*)?\([^()]*\)\s*=>\s*$",
            RegexOptions.Compiled);

        public static JsPatchResult InspectAppDir(string unpackedAppDir)
        {
            return ProcessAppDir(unpackedAppDir, true, null);
        }

        public static JsPatchResult PatchAppDir(string unpackedAppDir, Action<string> logCallback)
        {
            return ProcessAppDir(unpackedAppDir, false, logCallback);
        }

        private static JsPatchResult ProcessAppDir(string unpackedAppDir, bool dryRun, Action<string> logCallback)
        {
            JsPatchResult result = new JsPatchResult();
            if (string.IsNullOrWhiteSpace(unpackedAppDir) || !Directory.Exists(unpackedAppDir))
            {
                result.ErrorMessage = "找不到解压后的 app 目录：" + unpackedAppDir;
                return result;
            }

            List<string> candidateFiles = FindCandidateJsFiles(unpackedAppDir);
            if (candidateFiles.Count == 0)
            {
                string diag = BuildDirectoryDiagnostic(unpackedAppDir);
                if (!dryRun && logCallback != null)
                {
                    logCallback(diag);
                }
                result.ErrorMessage = "未在解压后的 app 目录中找到任何前端 JS 文件。\r\n" + diag;
                return result;
            }

            if (!dryRun && logCallback != null)
            {
                logCallback(string.Format("已扫描到 {0} 个 JS 文件，正在定位 Fast 模式开关判断函数...", candidateFiles.Count));
            }

            // Pass 1: Strict match (statsig_default_enable_features + fast_mode)
            foreach (string filePath in candidateFiles)
            {
                JsPatchResult fileResult = ProcessSingleFile(filePath, dryRun, true, logCallback);
                if (fileResult.Success)
                {
                    return fileResult;
                }
            }

            // Pass 2: Broader match (fast_mode + authMethod without requiring exact statsig key name)
            foreach (string filePath in candidateFiles)
            {
                JsPatchResult fileResult = ProcessSingleFile(filePath, dryRun, false, logCallback);
                if (fileResult.Success)
                {
                    return fileResult;
                }
            }

            // Neither pass matched: collect detailed diagnostics so any new Codex version can be diagnosed quickly
            string keywordDiag = BuildKeywordDiagnostic(unpackedAppDir, candidateFiles);
            if (!dryRun)
            {
                try
                {
                    string diagFile = Path.Combine(Path.GetDirectoryName(unpackedAppDir) ?? unpackedAppDir, "fast-diag.txt");
                    File.WriteAllText(diagFile, keywordDiag, new UTF8Encoding(false));
                    if (logCallback != null)
                    {
                        logCallback("诊断信息已保存到：" + diagFile);
                        logCallback(keywordDiag);
                    }
                }
                catch
                {
                    if (logCallback != null)
                    {
                        logCallback(keywordDiag);
                    }
                }
            }

            result.ErrorMessage = string.Format(
                "已扫描 {0} 个 JS 文件，但未匹配到可安全修改的 fast_mode 判断函数（新版 Codex App 可能已调整代码结构）。日志区已输出诊断摘要。",
                candidateFiles.Count);
            return result;
        }

        public static JsPatchResult ProcessSingleFile(string filePath, bool dryRun, bool requireStatsigKey, Action<string> logCallback)
        {
            JsPatchResult result = new JsPatchResult();
            result.MatchedFile = filePath;

            if (!File.Exists(filePath))
            {
                result.ErrorMessage = "文件不存在：" + filePath;
                return result;
            }

            // Skip huge source maps or non-text
            FileInfo fi = new FileInfo(filePath);
            if (fi.Length == 0 || fi.Length > 40 * 1024 * 1024)
            {
                result.ErrorMessage = "文件为空或过大。";
                return result;
            }

            string content = File.ReadAllText(filePath, new UTF8Encoding(false));
            if (content.IndexOf(FastModeKey, StringComparison.Ordinal) < 0)
            {
                result.ErrorMessage = "文件中不包含 fast_mode。";
                return result;
            }

            if (requireStatsigKey && content.IndexOf(FeatureKey, StringComparison.Ordinal) < 0)
            {
                result.ErrorMessage = "文件中不包含 statsig_default_enable_features。";
                return result;
            }

            if (!requireStatsigKey && content.IndexOf("authMethod", StringComparison.Ordinal) < 0)
            {
                result.ErrorMessage = "文件中不包含 authMethod。";
                return result;
            }

            string anchorToken = requireStatsigKey ? FeatureKey : FastModeKey;
            int searchStart = 0;

            while (searchStart < content.Length)
            {
                int keyIndex = content.IndexOf(anchorToken, searchStart, StringComparison.Ordinal);
                if (keyIndex < 0)
                {
                    break;
                }

                int fnHeaderStart;
                int fnOpenBrace;
                int fnCloseBrace;
                string fnName;

                if (TryFindEnclosingFunction(content, keyIndex, out fnHeaderStart, out fnOpenBrace, out fnCloseBrace, out fnName))
                {
                    int fnLen = fnCloseBrace - fnHeaderStart + 1;
                    if (fnLen > 0 && fnLen <= 2500)
                    {
                        string fnText = content.Substring(fnHeaderStart, fnLen);
                        if (IsFastModeGateFunction(fnText, requireStatsigKey))
                        {
                            result.FunctionName = string.IsNullOrEmpty(fnName) ? "(anonymous)" : fnName;
                            result.BeforeSnippet = fnText;

                            if (RegexAlreadyPatched.IsMatch(fnText))
                            {
                                result.Success = true;
                                result.AlreadyPatched = true;
                                result.PatternMatched = "already-patched";
                                result.AfterSnippet = fnText;
                                if (logCallback != null)
                                {
                                    logCallback(string.Format("检测到 {0} 中的函数 {1}() 已开启 Fast 补丁。", Path.GetFileName(filePath), result.FunctionName));
                                }
                                return result;
                            }

                            string patchedFn;
                            string patternName;
                            if (TryPatchFunctionText(fnText, out patchedFn, out patternName))
                            {
                                result.AfterSnippet = patchedFn;
                                result.PatternMatched = patternName;
                                result.Success = true;

                                if (!dryRun)
                                {
                                    string updatedContent = content.Substring(0, fnHeaderStart) +
                                        patchedFn +
                                        content.Substring(fnCloseBrace + 1);

                                    FileAttributes attrs = File.GetAttributes(filePath);
                                    if ((attrs & FileAttributes.ReadOnly) != 0)
                                    {
                                        File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
                                    }

                                    File.WriteAllText(filePath, updatedContent, new UTF8Encoding(false));

                                    if (logCallback != null)
                                    {
                                        logCallback(string.Format(
                                            "已修改 {0} -> 函数 {1}()（匹配模式：{2}）。",
                                            filePath, result.FunctionName, patternName));
                                    }
                                }

                                return result;
                            }
                        }
                    }
                }

                searchStart = keyIndex + anchorToken.Length;
            }

            result.ErrorMessage = "在文件中未找到可安全修改的 fast_mode 判断函数。";
            return result;
        }

        private static List<string> FindCandidateJsFiles(string unpackedAppDir)
        {
            List<string> tier1GeneralSettings = new List<string>();
            List<string> tier2Settings = new List<string>();
            List<string> tier3FrontendDirs = new List<string>();
            List<string> tier4AllOther = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string file in EnumerateAllJsFilesSafe(unpackedAppDir))
            {
                if (!seen.Add(file))
                {
                    continue;
                }

                string fileName = Path.GetFileName(file);
                string rel = file.Substring(unpackedAppDir.Length).Replace('/', '\\');

                if (fileName.IndexOf("general-settings", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    tier1GeneralSettings.Add(file);
                }
                else if (fileName.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    tier2Settings.Add(file);
                }
                else if (rel.IndexOf("\\webview\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rel.IndexOf("\\renderer\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rel.IndexOf("\\assets\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rel.IndexOf("\\dist\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rel.IndexOf("\\out\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         rel.IndexOf("\\.vite\\", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    tier3FrontendDirs.Add(file);
                }
                else
                {
                    tier4AllOther.Add(file);
                }
            }

            List<string> ordered = new List<string>(seen.Count);
            ordered.AddRange(tier1GeneralSettings);
            ordered.AddRange(tier2Settings);
            ordered.AddRange(tier3FrontendDirs);
            ordered.AddRange(tier4AllOther);
            return ordered;
        }

        private static IEnumerable<string> EnumerateAllJsFilesSafe(string rootDir)
        {
            Stack<string> dirs = new Stack<string>();
            dirs.Push(rootDir);

            while (dirs.Count > 0)
            {
                string current = dirs.Pop();
                string[] files = null;
                try
                {
                    files = Directory.GetFiles(current);
                }
                catch
                {
                    continue;
                }

                foreach (string file in files)
                {
                    string ext = Path.GetExtension(file);
                    if (string.Equals(ext, ".js", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".mjs", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(ext, ".cjs", StringComparison.OrdinalIgnoreCase))
                    {
                        yield return file;
                    }
                }

                string[] subDirs = null;
                try
                {
                    subDirs = Directory.GetDirectories(current);
                }
                catch
                {
                    continue;
                }

                foreach (string sub in subDirs)
                {
                    string name = Path.GetFileName(sub);
                    if (string.Equals(name, "node_modules", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    dirs.Push(sub);
                }
            }
        }

        private static string BuildDirectoryDiagnostic(string unpackedAppDir)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("--- 解压目录结构诊断 ---");
            sb.AppendLine("目录：" + unpackedAppDir);
            try
            {
                foreach (string d in Directory.GetDirectories(unpackedAppDir))
                {
                    sb.AppendLine("  [DIR]  " + Path.GetFileName(d));
                }
                int shown = 0;
                foreach (string f in Directory.GetFiles(unpackedAppDir))
                {
                    sb.AppendLine("  [FILE] " + Path.GetFileName(f));
                    if (++shown >= 20) break;
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("  读取目录失败：" + ex.Message);
            }
            return sb.ToString();
        }

        private static string BuildKeywordDiagnostic(string unpackedAppDir, List<string> candidateFiles)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(BuildDirectoryDiagnostic(unpackedAppDir));
            sb.AppendLine(string.Format("已扫描 JS 文件数：{0}", candidateFiles.Count));

            int hitFiles = 0;
            foreach (string file in candidateFiles)
            {
                try
                {
                    FileInfo fi = new FileInfo(file);
                    if (fi.Length == 0 || fi.Length > 40 * 1024 * 1024) continue;
                    string content = File.ReadAllText(file, new UTF8Encoding(false));

                    int idxStatsig = content.IndexOf(FeatureKey, StringComparison.Ordinal);
                    int idxFast = content.IndexOf(FastModeKey, StringComparison.Ordinal);
                    if (idxStatsig < 0 && idxFast < 0) continue;

                    hitFiles++;
                    string rel = file.Substring(unpackedAppDir.Length).TrimStart('\\', '/');
                    sb.AppendLine(string.Format("命中文件 #{0}: {1} (statsig={2}, fast_mode={3})",
                        hitFiles, rel, idxStatsig >= 0, idxFast >= 0));

                    int anchor = idxFast >= 0 ? idxFast : idxStatsig;
                    int s = Math.Max(0, anchor - 140);
                    int len = Math.Min(320, content.Length - s);
                    string snippet = content.Substring(s, len).Replace("\r", " ").Replace("\n", " ");
                    sb.AppendLine("  片段: " + snippet);

                    if (hitFiles >= 8) break;
                }
                catch
                {
                    // Ignore
                }
            }

            if (hitFiles == 0)
            {
                sb.AppendLine("未在任何 JS 文件中找到 statsig_default_enable_features 或 fast_mode 关键字。");
            }

            return sb.ToString();
        }

        private static bool IsFastModeGateFunction(string fnText, bool requireStatsigKey)
        {
            if (requireStatsigKey && fnText.IndexOf(FeatureKey, StringComparison.Ordinal) < 0)
            {
                return false;
            }
            if (fnText.IndexOf(FastModeKey, StringComparison.Ordinal) < 0)
            {
                return false;
            }
            if (fnText.IndexOf("return", StringComparison.Ordinal) < 0)
            {
                return false;
            }
            // Reject large UI components / JSX render functions
            if (fnText.IndexOf("jsx(", StringComparison.Ordinal) >= 0 ||
                fnText.IndexOf("jsxs(", StringComparison.Ordinal) >= 0 ||
                fnText.IndexOf("createElement(", StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            bool hasAuth = fnText.IndexOf("authMethod", StringComparison.Ordinal) >= 0;
            bool hasFastCompare = fnText.IndexOf("fast_mode===", StringComparison.Ordinal) >= 0 ||
                                  fnText.IndexOf("fast_mode ===", StringComparison.Ordinal) >= 0 ||
                                  fnText.IndexOf("fast_mode&&", StringComparison.Ordinal) >= 0;

            if (requireStatsigKey)
            {
                return hasAuth || hasFastCompare;
            }

            // Broader pass requires explicit authMethod + fast_mode together
            return hasAuth && (hasFastCompare || fnText.IndexOf("fast_mode", StringComparison.Ordinal) >= 0);
        }

        private static bool TryPatchFunctionText(string fnText, out string patched, out string patternName)
        {
            if (RegexMemoTail.IsMatch(fnText))
            {
                patched = RegexMemoTail.Replace(fnText, "${1}true${3}");
                patternName = "react-compiler-memo-tail";
                return true;
            }

            if (RegexCommaReturnTail.IsMatch(fnText))
            {
                patched = RegexCommaReturnTail.Replace(fnText, "${1}true${3}");
                patternName = "comma-return-tail";
                return true;
            }

            if (RegexDirectReturnFastMode.IsMatch(fnText))
            {
                patched = RegexDirectReturnFastMode.Replace(fnText, "${1}true||(${2})${3}");
                patternName = "direct-return-fast-mode";
                return true;
            }

            if (RegexSimpleReturnIdent.IsMatch(fnText))
            {
                patched = RegexSimpleReturnIdent.Replace(fnText, "${1}true${3}");
                patternName = "simple-return-ident";
                return true;
            }

            patched = null;
            patternName = null;
            return false;
        }

        private static bool TryFindEnclosingFunction(
            string content,
            int anchorIndex,
            out int headerStart,
            out int openBraceIndex,
            out int closeBraceIndex,
            out string funcName)
        {
            headerStart = -1;
            openBraceIndex = -1;
            closeBraceIndex = -1;
            funcName = string.Empty;

            int minScan = Math.Max(0, anchorIndex - 1500);
            int depth = 0;

            for (int i = anchorIndex - 1; i >= minScan; i--)
            {
                char ch = content[i];
                if (ch == '}')
                {
                    depth++;
                }
                else if (ch == '{')
                {
                    if (depth > 0)
                    {
                        depth--;
                        continue;
                    }

                    int lookbackStart = Math.Max(0, i - 160);
                    string prefix = content.Substring(lookbackStart, i - lookbackStart);

                    Match fnMatch = RegexFuncHeaderBeforeBrace.Match(prefix);
                    if (fnMatch.Success)
                    {
                        int candidateClose = FindMatchingCloseBrace(content, i, 2500);
                        if (candidateClose > anchorIndex)
                        {
                            headerStart = lookbackStart + fnMatch.Index;
                            openBraceIndex = i;
                            closeBraceIndex = candidateClose;
                            funcName = fnMatch.Groups[1].Value;
                            return true;
                        }
                    }

                    Match arrowMatch = RegexArrowHeaderBeforeBrace.Match(prefix);
                    if (arrowMatch.Success)
                    {
                        int candidateClose = FindMatchingCloseBrace(content, i, 2500);
                        if (candidateClose > anchorIndex)
                        {
                            headerStart = lookbackStart + arrowMatch.Index;
                            openBraceIndex = i;
                            closeBraceIndex = candidateClose;
                            funcName = arrowMatch.Groups[1].Value;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static int FindMatchingCloseBrace(string content, int openBraceIndex, int maxLength)
        {
            int limit = Math.Min(content.Length, openBraceIndex + maxLength);
            int depth = 0;
            bool inSingle = false;
            bool inDouble = false;
            bool inTemplate = false;
            bool escaped = false;

            for (int i = openBraceIndex; i < limit; i++)
            {
                char ch = content[i];

                if (inSingle)
                {
                    if (escaped) { escaped = false; }
                    else if (ch == '\\') { escaped = true; }
                    else if (ch == '\'') { inSingle = false; }
                    continue;
                }

                if (inDouble)
                {
                    if (escaped) { escaped = false; }
                    else if (ch == '\\') { escaped = true; }
                    else if (ch == '"') { inDouble = false; }
                    continue;
                }

                if (inTemplate)
                {
                    if (escaped) { escaped = false; }
                    else if (ch == '\\') { escaped = true; }
                    else if (ch == '`') { inTemplate = false; }
                    continue;
                }

                if (ch == '\'') { inSingle = true; continue; }
                if (ch == '"') { inDouble = true; continue; }
                if (ch == '`') { inTemplate = true; continue; }

                if (ch == '{')
                {
                    depth++;
                }
                else if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }
    }
}
