using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CodexFastEnabler
{
    public sealed class AsarInPlacePatchResult
    {
        public bool Success { get; set; }
        public bool AlreadyPatched { get; set; }
        public int ScannedJsCount { get; set; }
        public int MatchedChunkCount { get; set; }
        public int PatchedChunkCount { get; set; }
        public int ReasoningSettingsMatchedCount { get; set; }
        public int ReasoningSettingsPatchedCount { get; set; }
        public int UltraFilterMatchedCount { get; set; }
        public int UltraFilterPatchedCount { get; set; }
        public int EnabledEffortsMatchedCount { get; set; }
        public int EnabledEffortsPatchedCount { get; set; }
        public int LocaleMatchedCount { get; set; }
        public int LocalePatchedCount { get; set; }
        public List<string> PatchedEntries { get; set; }
        public string ErrorMessage { get; set; }

        public AsarInPlacePatchResult()
        {
            PatchedEntries = new List<string>();
            ErrorMessage = string.Empty;
        }
    }

    public static class AsarInPlacePatcher
    {
        private sealed class JsEntry
        {
            public string RelativePath;
            public long Offset;
            public int Size;
        }

        // --- Patch Group 1: Fast / Ultrafast mode (ipV4 / serviceTierAccess) ---
        private static readonly Regex RegexAuthWhitelistFn = new Regex(
            @"(function\s+[A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*\)\{return\s*)([^;{}]*[""']chatgpt[""'][^;{}]*[""']personalAccessToken[""'][^;{}]*)(\})",
            RegexOptions.Compiled);

        private static readonly Regex RegexLoadingFlag = new Regex(
            @"([A-Za-z_$][\w$]*=!![A-Za-z_$][\w$]*\?\.isLoading)(\|\|[A-Za-z_$][\w$]*&&[A-Za-z_$][\w$]*)",
            RegexOptions.Compiled);

        private static readonly Regex RegexAccessAssign = new Regex(
            @"([A-Za-z_$][\w$]*=)([A-Za-z_$][\w$]*&&![A-Za-z_$][\w$]*&&null!=[A-Za-z_$][\w$]*\?[A-Za-z_$][\w$]*\.[A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*\):null)",
            RegexOptions.Compiled);

        // --- Patch Group 2A: Custom "Available reasoning levels" settings (SN7i / gate 3693343337) ---
        private static readonly Regex RegexReasoningEarlyReturn = new Regex(
            @"(if\()(!\s*[A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*\.[A-Za-z_$][\w$]*\))(\)return\{availableEfforts:\[\])",
            RegexOptions.Compiled);

        private static readonly Regex RegexReasoningStatsigGate = new Regex(
            @"([A-Za-z_$][\w$]*=)([A-Za-z_$][\w$]*&&[A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*\?[A-Za-z_$][\w$]*\.[A-Za-z_$][\w$]*:[A-Za-z_$][\w$]*\.[A-Za-z_$][\w$]*,[""']3693343337[""']\))",
            RegexOptions.Compiled);

        private static readonly Regex RegexReasoningAlreadyPatched = new Regex(
            @"if\(!1\s*\)return\{availableEfforts:\[\]",
            RegexOptions.Compiled);

        // --- Patch Group 2B: Model reasoning effort filter (ultra + max) ---
        // let e=s?o.supportedReasoningEfforts:o.supportedReasoningEfforts.filter(({reasoningEffort:e})=>"ultra"!==e)
        private static readonly Regex RegexUltraEffortFilter = new Regex(
            @"(let\s+[A-Za-z_$][\w$]*=)([A-Za-z_$][\w$]*\?([A-Za-z_$][\w$]*\.supportedReasoningEfforts):\3\.filter\(\(\{reasoningEffort:[A-Za-z_$][\w$]*\}\)=>[""']ultra[""']!==[A-Za-z_$][\w$]*\))",
            RegexOptions.Compiled);

        // .filter(({reasoningEffort:e})=>r.e(e)&&(i&&"auto"===o.model||a.has(e)))
        private static readonly Regex RegexEnabledEffortHasFilter = new Regex(
            @"(\.filter\(\(\{reasoningEffort:[A-Za-z_$][\w$]*\}\)=>[A-Za-z_$][\w$]*\.[A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*\))(&&\([A-Za-z_$][\w$]*&&[""']auto[""']===[A-Za-z_$][\w$]*\.model\|\|[A-Za-z_$][\w$]*\.has\([A-Za-z_$][\w$]*\)\))(\))",
            RegexOptions.Compiled);

        private static readonly Regex RegexUltraAlreadyPatched = new Regex(
            @"let\s+[A-Za-z_$][\w$]*=/\*cf\*/[A-Za-z_$][\w$]*\.supportedReasoningEfforts\s+,",
            RegexOptions.Compiled);

        // --- Patch Group 2C: Global enabledReasoningEfforts Set (Q3tq) ---
        // new Set(t(v)?t(_)??g:[...f.C(t,a.Kl.enabledReasoningEfforts),"persistent"])
        private static readonly Regex RegexQ3tqEnabledSet = new Regex(
            @"(new Set\()([A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*\)\?[A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*\)\?\?[A-Za-z_$][\w$]*:\[\.\.\.[A-Za-z_$][\w$]*\.[A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*,[A-Za-z_$][\w$]*\.[A-Za-z_$][\w$]*\.enabledReasoningEfforts\),[""']persistent[""']\])(\))",
            RegexOptions.Compiled);

        private const string AllEffortsArrayLiteral = "[\"none\",\"minimal\",\"low\",\"medium\",\"high\",\"xhigh\",\"max\",\"ultra\"]";

        // --- Patch Group 3: Default Simplified Chinese (zh-CN) & enable_i18n ---
        // D?.get("enable_i18n",!1) -> D?.get("enable_i18n",!0)
        private static readonly Regex RegexEnableI18nDefault = new Regex(
            @"(\?\.get\([""']enable_i18n[""'],)(!1)(\))",
            RegexOptions.Compiled);

        // let v="en-US";function y(e){try{return Intl.getCanonicalLocales
        private static readonly Regex RegexDefaultLocaleConst = new Regex(
            @"(let\s+[A-Za-z_$][\w$]*=)([""']en-US[""'])(;function\s+[A-Za-z_$][\w$]*\([A-Za-z_$][\w$]*\)\{try\{return\s+Intl\.getCanonicalLocales)",
            RegexOptions.Compiled);

        // e:{if(N){n=N;break e}if("SYSTEM"===U){n=F;break e}if("FIRST_AVAILABLE"===U){...}n=G}
        private static readonly Regex RegexLocaleResolveBlock = new Regex(
            @"([A-Za-z_$][\w$]*:\{)(if\(([A-Za-z_$][\w$]*)\)\{([A-Za-z_$][\w$]*)=\3;break\s+[A-Za-z_$][\w$]*\}if\([""']SYSTEM[""']===[A-Za-z_$][\w$]*\)\{[^{}]+\}if\([""']FIRST_AVAILABLE[""']===[A-Za-z_$][\w$]*\)\{if\([^{}]+\)\{[^{}]+\}if\([^{}]+\)\{[^{}]+\}[^{}]+\}\4=[A-Za-z_$][\w$]*)(\})",
            RegexOptions.Compiled);

        private const string PatchedAuthMarker = "/*cf*/!0";
        private const string PatchedAccessValue = "{fast:!0,ultrafast:!0}";
        private const string PatchedZhMarker = "/*cf*/";

        public static AsarInPlacePatchResult InspectWebviewAsar(string webviewAsarPath)
        {
            return ProcessWebviewAsar(webviewAsarPath, true, true, true, null, null);
        }

        public static AsarInPlacePatchResult PatchWebviewAsar(
            string webviewAsarPath,
            bool unlockReasoningLevels,
            bool defaultSimplifiedChinese,
            Action<int, int> progressCallback,
            Action<string> logCallback)
        {
            return ProcessWebviewAsar(webviewAsarPath, false, unlockReasoningLevels, defaultSimplifiedChinese, progressCallback, logCallback);
        }

        private static AsarInPlacePatchResult ProcessWebviewAsar(
            string webviewAsarPath,
            bool dryRun,
            bool unlockReasoningLevels,
            bool defaultSimplifiedChinese,
            Action<int, int> progressCallback,
            Action<string> logCallback)
        {
            AsarInPlacePatchResult result = new AsarInPlacePatchResult();
            if (string.IsNullOrWhiteSpace(webviewAsarPath) || !File.Exists(webviewAsarPath))
            {
                result.ErrorMessage = "找不到 webview.asar：" + webviewAsarPath;
                return result;
            }

            try
            {
                if (!dryRun)
                {
                    FileAttributes attrs = File.GetAttributes(webviewAsarPath);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(webviewAsarPath, attrs & ~FileAttributes.ReadOnly);
                    }
                }

                FileAccess access = dryRun ? FileAccess.Read : FileAccess.ReadWrite;
                FileShare share = dryRun ? (FileShare.ReadWrite | FileShare.Delete) : FileShare.None;

                using (FileStream fs = OpenAsarStream(webviewAsarPath, access, share))
                {
                    if (fs.Length < 16)
                    {
                        result.ErrorMessage = "webview.asar 文件过小或已损坏。";
                        return result;
                    }

                    byte[] prefix = new byte[16];
                    ReadExact(fs, prefix, 0, 16);
                    uint p1 = BitConverter.ToUInt32(prefix, 0);
                    uint headerSize = BitConverter.ToUInt32(prefix, 4);
                    uint jsonLen = BitConverter.ToUInt32(prefix, 12);

                    if (p1 != 4 || headerSize < 8 || jsonLen == 0)
                    {
                        result.ErrorMessage = "webview.asar 头部格式无效。";
                        return result;
                    }

                    long dataOffset = 8L + headerSize;
                    byte[] jsonBytes = new byte[jsonLen];
                    ReadExact(fs, jsonBytes, 0, (int)jsonLen);

                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    serializer.MaxJsonLength = int.MaxValue;
                    serializer.RecursionLimit = 256;
                    Dictionary<string, object> root = serializer.DeserializeObject(Encoding.UTF8.GetString(jsonBytes)) as Dictionary<string, object>;
                    if (root == null || !root.ContainsKey("files"))
                    {
                        result.ErrorMessage = "webview.asar 清单缺少 files 节点。";
                        return result;
                    }

                    List<JsEntry> jsEntries = new List<JsEntry>();
                    CollectJsEntries(root, string.Empty, jsEntries);
                    result.ScannedJsCount = jsEntries.Count;

                    if (!dryRun && logCallback != null)
                    {
                        List<string> features = new List<string>();
                        features.Add("Fast开关");
                        if (unlockReasoningLevels) features.Add("max/ultra思考等级");
                        if (defaultSimplifiedChinese) features.Add("默认简体中文");
                        logCallback(string.Format(
                            "已读取 webview.asar 索引（共 {0} 个 JS 模块），正在原地扫描：{1}...",
                            jsEntries.Count, string.Join(" + ", features.ToArray())));
                    }

                    UTF8Encoding utf8NoBom = new UTF8Encoding(false);
                    int alreadyPatchedFastChunks = 0;
                    int total = jsEntries.Count;

                    for (int idx = 0; idx < total; idx++)
                    {
                        JsEntry entry = jsEntries[idx];
                        if (progressCallback != null && (idx == 0 || idx == total - 1 || idx % 400 == 0))
                        {
                            progressCallback(idx + 1, total);
                        }

                        if (entry.Size <= 0 || entry.Size > 20 * 1024 * 1024)
                        {
                            continue;
                        }

                        long absOffset = dataOffset + entry.Offset;
                        if (absOffset < dataOffset || absOffset + entry.Size > fs.Length)
                        {
                            continue;
                        }

                        fs.Seek(absOffset, SeekOrigin.Begin);
                        byte[] rawBytes = new byte[entry.Size];
                        ReadExact(fs, rawBytes, 0, entry.Size);

                        bool maybeFast = ContainsAsciiBytes(rawBytes, "serviceTierAccess");
                        bool maybeReasoningSettings = unlockReasoningLevels && ContainsAsciiBytes(rawBytes, "availableEfforts");
                        bool maybeUltraFilter = unlockReasoningLevels && ContainsAsciiBytes(rawBytes, "includeUltraReasoningEffort");
                        bool maybeQ3tq = unlockReasoningLevels && ContainsAsciiBytes(rawBytes, "reasoningEffortVisibility");
                        bool maybeLocale = defaultSimplifiedChinese && ContainsAsciiBytes(rawBytes, "enable_i18n");

                        if (!maybeFast && !maybeReasoningSettings && !maybeUltraFilter && !maybeQ3tq && !maybeLocale)
                        {
                            continue;
                        }

                        string text = utf8NoBom.GetString(rawBytes);
                        string currentText = text;
                        bool fileModified = false;
                        List<string> fileTags = new List<string>();

                        // 1) Fast / Ultrafast serviceTierAccess (ipV4)
                        if (maybeFast && currentText.IndexOf("{serviceTierAccess:", StringComparison.Ordinal) >= 0)
                        {
                            bool fastAlready;
                            string afterFast;
                            if (TryPatchServiceTierModuleEqualLength(currentText, out afterFast, out fastAlready))
                            {
                                result.MatchedChunkCount++;
                                if (fastAlready)
                                {
                                    alreadyPatchedFastChunks++;
                                    fileTags.Add("Fast(已生效)");
                                }
                                else
                                {
                                    currentText = afterFast;
                                    fileModified = true;
                                    result.PatchedChunkCount++;
                                    fileTags.Add("Fast");
                                }
                            }
                        }

                        // 2A) Custom "Available reasoning levels" setting (SN7i / gate 3693343337)
                        if (maybeReasoningSettings && currentText.IndexOf("dropdownEfforts", StringComparison.Ordinal) >= 0)
                        {
                            bool rAlready;
                            string afterReasoning;
                            if (TryPatchReasoningSettingsEqualLength(currentText, out afterReasoning, out rAlready))
                            {
                                result.ReasoningSettingsMatchedCount++;
                                if (rAlready)
                                {
                                    fileTags.Add("思考等级设置(已生效)");
                                }
                                else
                                {
                                    currentText = afterReasoning;
                                    fileModified = true;
                                    result.ReasoningSettingsPatchedCount++;
                                    fileTags.Add("思考等级设置");
                                }
                            }
                        }

                        // 2B) Model reasoning effort filter (ultra + max)
                        if (maybeUltraFilter && currentText.IndexOf("supportedReasoningEfforts", StringComparison.Ordinal) >= 0)
                        {
                            bool uAlready;
                            string afterUltra;
                            if (TryPatchUltraAndMaxFilterEqualLength(currentText, out afterUltra, out uAlready))
                            {
                                result.UltraFilterMatchedCount++;
                                if (uAlready)
                                {
                                    fileTags.Add("max/ultra过滤放行(已生效)");
                                }
                                else
                                {
                                    currentText = afterUltra;
                                    fileModified = true;
                                    result.UltraFilterPatchedCount++;
                                    fileTags.Add("max/ultra过滤放行");
                                }
                            }
                        }

                        // 2C) Global enabledReasoningEfforts Set (Q3tq) -> include max & ultra
                        if (maybeQ3tq && currentText.IndexOf("enabledReasoningEfforts", StringComparison.Ordinal) >= 0)
                        {
                            bool qAlready;
                            string afterQ;
                            if (TryPatchEnabledEffortsSetEqualLength(currentText, out afterQ, out qAlready))
                            {
                                result.EnabledEffortsMatchedCount++;
                                if (qAlready)
                                {
                                    fileTags.Add("全思考等级默认启用(已生效)");
                                }
                                else
                                {
                                    currentText = afterQ;
                                    fileModified = true;
                                    result.EnabledEffortsPatchedCount++;
                                    fileTags.Add("全思考等级默认启用");
                                }
                            }
                        }

                        // 3) Default Simplified Chinese (zh-CN) & enable_i18n
                        if (maybeLocale && currentText.IndexOf("locale_source", StringComparison.Ordinal) >= 0)
                        {
                            bool lAlready;
                            string afterLocale;
                            if (TryPatchDefaultZhCnEqualLength(currentText, out afterLocale, out lAlready))
                            {
                                result.LocaleMatchedCount++;
                                if (lAlready)
                                {
                                    fileTags.Add("默认简体中文(已生效)");
                                }
                                else
                                {
                                    currentText = afterLocale;
                                    fileModified = true;
                                    result.LocalePatchedCount++;
                                    fileTags.Add("默认简体中文");
                                }
                            }
                        }

                        if (fileTags.Count == 0)
                        {
                            continue;
                        }

                        if (fileModified)
                        {
                            byte[] newBytes = utf8NoBom.GetBytes(currentText);
                            if (newBytes.Length != rawBytes.Length)
                            {
                                result.ErrorMessage = string.Format(
                                    "安全校验拦截：{0} 等长替换字节数不一致（原 {1} vs 新 {2}），已中止写入。",
                                    entry.RelativePath, rawBytes.Length, newBytes.Length);
                                return result;
                            }

                            if (!dryRun)
                            {
                                fs.Seek(absOffset, SeekOrigin.Begin);
                                fs.Write(newBytes, 0, newBytes.Length);
                                string summaryTag = string.Join(" + ", fileTags.ToArray());
                                result.PatchedEntries.Add(entry.RelativePath + " [" + summaryTag + "]");
                                if (logCallback != null)
                                {
                                    logCallback("  [webview.asar] 已原地修补：" + entry.RelativePath + " [" + summaryTag + "]");
                                }
                            }
                            else
                            {
                                result.PatchedEntries.Add(entry.RelativePath + " (待修补)");
                            }
                        }
                        else
                        {
                            result.PatchedEntries.Add(entry.RelativePath + " [" + string.Join(" + ", fileTags.ToArray()) + "]");
                        }
                    }

                    if (!dryRun)
                    {
                        fs.Flush(true);
                    }

                    if (result.MatchedChunkCount == 0)
                    {
                        result.ErrorMessage = string.Format(
                            "在 webview.asar 的 {0} 个 JS 模块中未找到 serviceTierAccess 权限模块（Codex 新版本可能已更改结构）。",
                            result.ScannedJsCount);
                        return result;
                    }

                    result.AlreadyPatched = (alreadyPatchedFastChunks == result.MatchedChunkCount) &&
                                            (result.ReasoningSettingsPatchedCount == 0) &&
                                            (result.UltraFilterPatchedCount == 0) &&
                                            (result.EnabledEffortsPatchedCount == 0) &&
                                            (result.LocalePatchedCount == 0);
                    result.Success = true;
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.ErrorMessage = "处理 webview.asar 失败：" + ex.Message;
                return result;
            }
        }

        public static bool TryPatchServiceTierModuleEqualLength(string content, out string updated, out bool alreadyPatched)
        {
            updated = content;
            alreadyPatched = false;

            int anchor = content.IndexOf("{serviceTierAccess:", StringComparison.Ordinal);
            if (anchor < 0)
            {
                return false;
            }

            int windowStart = Math.Max(0, anchor - 1400);
            int windowEnd = Math.Min(content.Length, anchor + 220);
            string window = content.Substring(windowStart, windowEnd - windowStart);

            if (window.IndexOf(PatchedAuthMarker, StringComparison.Ordinal) >= 0 &&
                window.IndexOf(PatchedAccessValue, StringComparison.Ordinal) >= 0)
            {
                alreadyPatched = true;
                return true;
            }

            Match authMatch = RegexAuthWhitelistFn.Match(window);
            Match accessMatch = RegexAccessAssign.Match(window);
            if (!authMatch.Success || !accessMatch.Success)
            {
                return false;
            }

            string newWindow = window;

            newWindow = ReplaceGroupEqualLength(newWindow, RegexAuthWhitelistFn, 2, PatchedAuthMarker);
            if (newWindow == null)
            {
                return false;
            }

            Match loadMatch = RegexLoadingFlag.Match(newWindow);
            if (loadMatch.Success)
            {
                string afterLoad = ReplaceGroupEqualLength(newWindow, RegexLoadingFlag, 2, string.Empty);
                if (afterLoad != null)
                {
                    newWindow = afterLoad;
                }
            }

            newWindow = ReplaceGroupEqualLength(newWindow, RegexAccessAssign, 2, PatchedAccessValue);
            if (newWindow == null)
            {
                return false;
            }

            if (Encoding.UTF8.GetByteCount(newWindow) != Encoding.UTF8.GetByteCount(window))
            {
                return false;
            }

            updated = content.Substring(0, windowStart) + newWindow + content.Substring(windowEnd);
            return true;
        }

        public static bool TryPatchReasoningSettingsEqualLength(string content, out string updated, out bool alreadyPatched)
        {
            updated = content;
            alreadyPatched = false;

            int anchor = content.IndexOf("dropdownEfforts", StringComparison.Ordinal);
            if (anchor < 0)
            {
                return false;
            }

            int windowStart = Math.Max(0, anchor - 1600);
            int windowEnd = Math.Min(content.Length, anchor + 300);
            string window = content.Substring(windowStart, windowEnd - windowStart);

            if (RegexReasoningAlreadyPatched.IsMatch(window) &&
                window.IndexOf(PatchedAuthMarker, StringComparison.Ordinal) >= 0)
            {
                alreadyPatched = true;
                return true;
            }

            Match earlyMatch = RegexReasoningEarlyReturn.Match(window);
            Match gateMatch = RegexReasoningStatsigGate.Match(window);
            if (!earlyMatch.Success && !gateMatch.Success)
            {
                return false;
            }

            string newWindow = window;
            bool changed = false;

            if (earlyMatch.Success)
            {
                string afterEarly = ReplaceGroupEqualLength(newWindow, RegexReasoningEarlyReturn, 2, "!1");
                if (afterEarly == null)
                {
                    return false;
                }
                newWindow = afterEarly;
                changed = true;
            }

            if (gateMatch.Success)
            {
                string afterGate = ReplaceGroupEqualLength(newWindow, RegexReasoningStatsigGate, 2, PatchedAuthMarker);
                if (afterGate == null)
                {
                    return false;
                }
                newWindow = afterGate;
                changed = true;
            }

            if (!changed || Encoding.UTF8.GetByteCount(newWindow) != Encoding.UTF8.GetByteCount(window))
            {
                return false;
            }

            updated = content.Substring(0, windowStart) + newWindow + content.Substring(windowEnd);
            return true;
        }

        public static bool TryPatchUltraAndMaxFilterEqualLength(string content, out string updated, out bool alreadyPatched)
        {
            updated = content;
            alreadyPatched = false;

            int searchPos = 0;
            bool anyMatched = false;
            bool anyChanged = false;
            string work = content;

            while (searchPos < work.Length)
            {
                int idx = work.IndexOf("includeUltraReasoningEffort", searchPos, StringComparison.Ordinal);
                if (idx < 0)
                {
                    break;
                }

                int wStart = Math.Max(0, idx - 200);
                int wEnd = Math.Min(work.Length, idx + 1400);
                string window = work.Substring(wStart, wEnd - wStart);
                string newWindow = window;
                bool localMatched = false;
                bool localChanged = false;

                // Part 1: ultra filter
                if (RegexUltraAlreadyPatched.IsMatch(newWindow))
                {
                    localMatched = true;
                }
                else
                {
                    Match m = RegexUltraEffortFilter.Match(newWindow);
                    if (m.Success)
                    {
                        string core = "/*cf*/" + m.Groups[3].Value;
                        string replaced = ReplaceGroupEqualLength(newWindow, RegexUltraEffortFilter, 2, core);
                        if (replaced != null)
                        {
                            newWindow = replaced;
                            localMatched = true;
                            localChanged = true;
                        }
                    }
                }

                // Part 2: enabledReasoningEfforts a.has(e) filter (which drops "max" by default)
                Match hasMatch = RegexEnabledEffortHasFilter.Match(newWindow);
                if (hasMatch.Success)
                {
                    string replacedHas = ReplaceGroupEqualLength(newWindow, RegexEnabledEffortHasFilter, 2, string.Empty);
                    if (replacedHas != null)
                    {
                        newWindow = replacedHas;
                        localMatched = true;
                        localChanged = true;
                    }
                }

                if (localMatched)
                {
                    anyMatched = true;
                    if (localChanged && Encoding.UTF8.GetByteCount(newWindow) == Encoding.UTF8.GetByteCount(window))
                    {
                        work = work.Substring(0, wStart) + newWindow + work.Substring(wEnd);
                        anyChanged = true;
                    }
                }

                searchPos = idx + "includeUltraReasoningEffort".Length;
            }

            if (!anyMatched)
            {
                return false;
            }

            updated = work;
            alreadyPatched = !anyChanged;
            return true;
        }

        public static bool TryPatchEnabledEffortsSetEqualLength(string content, out string updated, out bool alreadyPatched)
        {
            updated = content;
            alreadyPatched = false;

            int anchor = content.IndexOf("reasoningEffortVisibility", StringComparison.Ordinal);
            if (anchor < 0)
            {
                return false;
            }

            // Scan around every occurrence of reasoningEffortVisibility (there can be 2 in the same bundle)
            int searchPos = 0;
            bool anyMatched = false;
            bool anyChanged = false;
            string work = content;

            while (searchPos < work.Length)
            {
                int idx = work.IndexOf("reasoningEffortVisibility", searchPos, StringComparison.Ordinal);
                if (idx < 0)
                {
                    break;
                }

                int wStart = Math.Max(0, idx - 100);
                int wEnd = Math.Min(work.Length, idx + 700);
                string window = work.Substring(wStart, wEnd - wStart);

                if (window.IndexOf("new Set(" + AllEffortsArrayLiteral, StringComparison.Ordinal) >= 0)
                {
                    anyMatched = true;
                }
                else
                {
                    Match m = RegexQ3tqEnabledSet.Match(window);
                    if (m.Success)
                    {
                        string newWindow = ReplaceGroupEqualLength(window, RegexQ3tqEnabledSet, 2, AllEffortsArrayLiteral);
                        if (newWindow != null && Encoding.UTF8.GetByteCount(newWindow) == Encoding.UTF8.GetByteCount(window))
                        {
                            work = work.Substring(0, wStart) + newWindow + work.Substring(wEnd);
                            anyMatched = true;
                            anyChanged = true;
                        }
                    }
                }

                searchPos = idx + "reasoningEffortVisibility".Length;
            }

            if (!anyMatched)
            {
                return false;
            }

            updated = work;
            alreadyPatched = !anyChanged;
            return true;
        }

        public static bool TryPatchDefaultZhCnEqualLength(string content, out string updated, out bool alreadyPatched)
        {
            updated = content;
            alreadyPatched = false;

            int anchor = content.IndexOf("locale_source", StringComparison.Ordinal);
            if (anchor < 0)
            {
                return false;
            }

            int wStart = Math.Max(0, anchor - 900);
            int wEnd = Math.Min(content.Length, anchor + 900);
            string window = content.Substring(wStart, wEnd - wStart);
            string newWindow = window;

            bool hasI18nOn = window.IndexOf("enable_i18n\",!0", StringComparison.Ordinal) >= 0 ||
                             window.IndexOf("enable_i18n',!0", StringComparison.Ordinal) >= 0;
            bool hasZhDefault = window.IndexOf(PatchedZhMarker, StringComparison.Ordinal) >= 0 &&
                                window.IndexOf("||\"zh-CN\"", StringComparison.Ordinal) >= 0;

            if (hasI18nOn && hasZhDefault)
            {
                alreadyPatched = true;
                return true;
            }

            bool matched = false;
            bool changed = false;

            // 1) enable_i18n default: !1 -> !0
            if (RegexEnableI18nDefault.IsMatch(newWindow))
            {
                string r1 = ReplaceGroupEqualLength(newWindow, RegexEnableI18nDefault, 2, "!0");
                if (r1 != null)
                {
                    newWindow = r1;
                    matched = true;
                    changed = true;
                }
            }
            else if (hasI18nOn)
            {
                matched = true;
            }

            // 2) fallback const: let v="en-US" -> let v="zh-CN"
            if (RegexDefaultLocaleConst.IsMatch(newWindow))
            {
                string r2 = ReplaceGroupEqualLength(newWindow, RegexDefaultLocaleConst, 2, "\"zh-CN\"");
                if (r2 != null)
                {
                    newWindow = r2;
                    matched = true;
                    changed = true;
                }
            }

            // 3) locale resolution block: default to "zh-CN" unless user explicitly picked another localeOverride N
            Match blockMatch = RegexLocaleResolveBlock.Match(newWindow);
            if (blockMatch.Success)
            {
                string overrideVar = blockMatch.Groups[3].Value;
                string outVar = blockMatch.Groups[4].Value;
                string core = PatchedZhMarker + outVar + "=" + overrideVar + "||\"zh-CN\"";
                string r3 = ReplaceGroupEqualLength(newWindow, RegexLocaleResolveBlock, 2, core);
                if (r3 != null)
                {
                    newWindow = r3;
                    matched = true;
                    changed = true;
                }
            }

            if (!matched)
            {
                return false;
            }

            if (changed)
            {
                if (Encoding.UTF8.GetByteCount(newWindow) != Encoding.UTF8.GetByteCount(window))
                {
                    return false;
                }
                updated = content.Substring(0, wStart) + newWindow + content.Substring(wEnd);
                return true;
            }

            alreadyPatched = true;
            return true;
        }

        private static string ReplaceGroupEqualLength(string input, Regex regex, int groupIndex, string replacementCore)
        {
            Match m = regex.Match(input);
            if (!m.Success)
            {
                return null;
            }

            Group g = m.Groups[groupIndex];
            int origByteLen = Encoding.UTF8.GetByteCount(g.Value);
            int coreByteLen = Encoding.UTF8.GetByteCount(replacementCore);
            if (coreByteLen > origByteLen)
            {
                return null;
            }

            string padded = replacementCore + new string(' ', origByteLen - coreByteLen);
            return input.Substring(0, g.Index) + padded + input.Substring(g.Index + g.Length);
        }

        private static bool ContainsAsciiBytes(byte[] haystack, string asciiNeedle)
        {
            byte[] needle = Encoding.ASCII.GetBytes(asciiNeedle);
            int limit = haystack.Length - needle.Length;
            if (limit < 0)
            {
                return false;
            }

            byte first = needle[0];
            int i = 0;
            while (i <= limit)
            {
                i = Array.IndexOf(haystack, first, i, limit - i + 1);
                if (i < 0)
                {
                    return false;
                }

                bool match = true;
                for (int j = 1; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return true;
                }
                i++;
            }

            return false;
        }

        private static void CollectJsEntries(Dictionary<string, object> node, string currentRel, List<JsEntry> entries)
        {
            object filesObj;
            if (!node.TryGetValue("files", out filesObj))
            {
                return;
            }

            Dictionary<string, object> filesDict = filesObj as Dictionary<string, object>;
            if (filesDict == null)
            {
                return;
            }

            foreach (KeyValuePair<string, object> kvp in filesDict)
            {
                string name = kvp.Key;
                Dictionary<string, object> child = kvp.Value as Dictionary<string, object>;
                if (child == null)
                {
                    continue;
                }

                string relPath = string.IsNullOrEmpty(currentRel) ? name : (currentRel + "/" + name);
                if (child.ContainsKey("files"))
                {
                    CollectJsEntries(child, relPath, entries);
                }
                else if (name.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
                {
                    object unpackedObj;
                    if (child.TryGetValue("unpacked", out unpackedObj) && unpackedObj is bool && (bool)unpackedObj)
                    {
                        continue;
                    }

                    object offsetObj;
                    object sizeObj;
                    if (child.TryGetValue("offset", out offsetObj) && child.TryGetValue("size", out sizeObj) &&
                        offsetObj != null && sizeObj != null)
                    {
                        entries.Add(new JsEntry
                        {
                            RelativePath = relPath,
                            Offset = Convert.ToInt64(offsetObj),
                            Size = Convert.ToInt32(sizeObj)
                        });
                    }
                }
            }
        }

        private static FileStream OpenAsarStream(string path, FileAccess access, FileShare share)
        {
            try
            {
                return new FileStream(path, FileMode.Open, access, share);
            }
            catch (UnauthorizedAccessException)
            {
                if (access == FileAccess.Read)
                {
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                }
                throw;
            }
        }

        private static void ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int totalRead = 0;
            while (totalRead < count)
            {
                int read = stream.Read(buffer, offset + totalRead, count - totalRead);
                if (read <= 0)
                {
                    throw new EndOfStreamException("读取 webview.asar 时意外到达文件末尾。");
                }
                totalRead += read;
            }
        }
    }
}
