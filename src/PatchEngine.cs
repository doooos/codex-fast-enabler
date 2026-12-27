using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexFastEnabler
{
    public static class PatchEngine
    {
        public const string MarkerFileName = ".codex-fast-patch.json";
        public const string AsarBackupFileName = "app.asar.fastbak";
        public const string WebviewAsarBackupFileName = "webview.asar.fastbak";

        public static StatusReport Inspect(string path)
        {
            return InspectInternal(path, false);
        }

        private static StatusReport InspectInternal(string path, bool deepVerifyWebviewAsar)
        {
            StatusReport report = new StatusReport();
            CodexInstallInfo info = CodexLocator.TryResolveFromPath(path);
            report.Install = info;
            if (info == null)
            {
                report.Summary = "未识别为有效的 Codex App 目录。";
                return report;
            }

            string fuseTarget = ElectronFusesPatcher.ResolveFuseBinary(info.ExecutablePath);
            report.Fuses = ElectronFusesPatcher.Inspect(fuseTarget);

            if (info.HasWebviewAsar)
            {
                string webviewAsar = Path.Combine(info.ResourcesDir, "webview.asar");
                PatchMarker marker = TryReadMarker(info.AppDir);
                bool shouldScan = deepVerifyWebviewAsar || marker != null || info.Kind != InstallKind.MsixStore;

                if (shouldScan)
                {
                    AsarInPlacePatchResult wvCheck = AsarInPlacePatcher.InspectWebviewAsar(webviewAsar);
                    if (wvCheck.Success && wvCheck.AlreadyPatched)
                    {
                        report.FastPatchDetected = true;
                        report.FastPatchFile = string.Format("webview.asar ({0} 个模块)", wvCheck.MatchedChunkCount);
                    }
                }

                if (report.FastPatchDetected && report.Fuses != null && report.Fuses.AllTargetFusesDisabled)
                {
                    report.Summary = "已开启 Fast 模式（新版 webview.asar 补丁与 " + Path.GetFileName(fuseTarget) + " Fuses 均已生效）";
                }
                else if (info.Kind == InstallKind.MsixStore)
                {
                    report.Summary = "原版微软商店安装（新版 Owl 分包架构，建议使用“独立副本模式”一键开启）";
                }
                else if (report.FastPatchDetected)
                {
                    report.Summary = "部分生效（webview.asar 已修补，但 Fuses 尚未关闭，可重新一键开启）";
                }
                else
                {
                    report.Summary = "尚未开启 Fast 模式（检测到新版 webview.asar 分包架构）";
                }

                return report;
            }

            // Legacy single-asar architecture (app.asar unpacked to resources\app)
            string unpackedApp = Path.Combine(info.ResourcesDir, "app");
            if (Directory.Exists(unpackedApp))
            {
                JsPatchResult jsCheck = JsFastPatcher.InspectAppDir(unpackedApp);
                if (jsCheck.Success && jsCheck.AlreadyPatched)
                {
                    report.FastPatchDetected = true;
                    report.FastPatchFile = jsCheck.MatchedFile;
                }
            }

            if (report.FastPatchDetected && !info.HasAppAsar && report.Fuses != null && report.Fuses.AllTargetFusesDisabled)
            {
                report.Summary = "已开启 Fast 模式（JS 补丁与 Electron Fuses 均已生效）";
            }
            else if (info.Kind == InstallKind.MsixStore)
            {
                report.Summary = "原版微软商店安装（只读受保护，建议使用“独立副本模式”一键开启）";
            }
            else if (report.FastPatchDetected)
            {
                report.Summary = "部分生效（检测到 JS 补丁，但 app.asar 或 Fuses 尚未完全就绪，可重新一键开启）";
            }
            else
            {
                report.Summary = "尚未开启 Fast 模式";
            }

            return report;
        }

        public static PatchResult Apply(
            PatchOptions options,
            Action<int, string> progressCallback,
            Action<string> logCallback)
        {
            PatchResult result = new PatchResult();
            Action<string> log = delegate(string msg)
            {
                result.Logs.Add(msg);
                if (logCallback != null)
                {
                    logCallback(msg);
                }
            };
            Action<int, string> reportProgress = delegate(int pct, string text)
            {
                if (progressCallback != null)
                {
                    progressCallback(Math.Max(0, Math.Min(100, pct)), text);
                }
            };

            try
            {
                reportProgress(2, "校验 Codex 安装目录...");
                CodexInstallInfo sourceInfo = CodexLocator.TryResolveFromPath(options.SourcePath);
                if (sourceInfo == null)
                {
                    result.ErrorMessage = "无法识别 Codex App 安装目录：" + options.SourcePath + "（目录内须包含 Codex.exe 和 resources 文件夹）。";
                    return result;
                }

                log(string.Format("检测到源目录：{0}（{1}）", sourceInfo.AppDir, sourceInfo.DisplayName));

                PatchMode effectiveMode = options.Mode;
                if (sourceInfo.Kind == InstallKind.MsixStore || !sourceInfo.IsWritable)
                {
                    if (effectiveMode == PatchMode.InPlaceMode)
                    {
                        log("提示：该目录为受保护的只读目录（WindowsApps 或无写入权限），自动切换为“独立副本模式”。");
                        effectiveMode = PatchMode.CopyMode;
                    }
                }
                result.ModeUsed = effectiveMode;

                string targetAppDir;
                string targetExePath;
                string targetResourcesDir;

                if (effectiveMode == PatchMode.CopyMode)
                {
                    string copyRoot = string.IsNullOrWhiteSpace(options.CopyOutputRoot)
                        ? CodexLocator.GetDefaultCopyOutputRoot()
                        : Path.GetFullPath(options.CopyOutputRoot.Trim());

                    targetAppDir = Path.Combine(copyRoot, "app");
                    if (PathsEqual(sourceInfo.AppDir, targetAppDir))
                    {
                        log("目标副本目录与源目录相同，直接对当前副本目录执行更新。");
                        if (options.CloseRunningCodex)
                        {
                            CloseCodexProcessesUnder(targetAppDir, log);
                        }
                    }
                    else
                    {
                        if (options.CloseRunningCodex)
                        {
                            CloseCodexProcessesUnder(targetAppDir, log);
                        }

                        reportProgress(8, "正在复制 Codex 运行目录到可写位置...");
                        log("正在复制原版 Codex 到独立副本目录：" + targetAppDir);
                        CopyAppDirectoryClean(sourceInfo.AppDir, targetAppDir, delegate(int copied, int total)
                        {
                            int pct = 8 + (int)((copied * 30.0) / Math.Max(1, total));
                            reportProgress(pct, string.Format("正在复制运行文件 ({0}/{1})...", copied, total));
                        });
                        log("独立副本复制完成。");
                    }

                    targetExePath = Path.Combine(targetAppDir, Path.GetFileName(sourceInfo.ExecutablePath));
                    targetResourcesDir = Path.Combine(targetAppDir, "resources");
                }
                else
                {
                    targetAppDir = sourceInfo.AppDir;
                    targetExePath = sourceInfo.ExecutablePath;
                    targetResourcesDir = sourceInfo.ResourcesDir;

                    if (options.CloseRunningCodex)
                    {
                        CloseCodexProcessesUnder(targetAppDir, log);
                    }
                }

                result.TargetAppDir = targetAppDir;
                result.TargetExecutable = targetExePath;

                // Resolve which binary holds Electron Fuses (Codex.exe for legacy, chrome.dll for Owl 26.12+)
                string fuseBinaryPath = ElectronFusesPatcher.ResolveFuseBinary(targetExePath);
                if (effectiveMode == PatchMode.InPlaceMode)
                {
                    string fuseBackup = fuseBinaryPath + ".fastbak";
                    if (!File.Exists(fuseBackup))
                    {
                        reportProgress(14, "正在备份原始 " + Path.GetFileName(fuseBinaryPath) + "...");
                        File.Copy(fuseBinaryPath, fuseBackup, false);
                        log("已备份原始二进制：" + Path.GetFileName(fuseBackup));
                    }
                    else
                    {
                        log("保留已有原始备份：" + Path.GetFileName(fuseBackup));
                    }
                }

                string webviewAsarPath = Path.Combine(targetResourcesDir, "webview.asar");
                bool isOwlSplitArch = File.Exists(webviewAsarPath);

                string recordedArch;
                string recordedJsRel;
                string recordedFnName;
                string recordedWebviewBak = string.Empty;
                string recordedAsarBak = string.Empty;

                if (isOwlSplitArch)
                {
                    // ================================================================
                    // Architecture A: Modern OpenAI Owl Split-ASAR (webview.asar + chrome.dll)
                    // ================================================================
                    recordedArch = "owl-webview-asar";
                    log("检测到新版 OpenAI Owl 分包架构（resources\\webview.asar），启用高速原地等长修补模式。");

                    // Ensure app.asar is intact if a previous v1.1 run had renamed it
                    string appAsarPath = Path.Combine(targetResourcesDir, "app.asar");
                    string appAsarBak = Path.Combine(targetResourcesDir, AsarBackupFileName);
                    string oldUnpackedApp = Path.Combine(targetResourcesDir, "app");
                    if (!File.Exists(appAsarPath) && File.Exists(appAsarBak))
                    {
                        File.Move(appAsarBak, appAsarPath);
                        if (Directory.Exists(oldUnpackedApp))
                        {
                            SafeDeleteDirectory(oldUnpackedApp);
                        }
                        log("已自动恢复 resources\\app.asar（新版分包架构无需解压 app.asar）。");
                    }

                    if (effectiveMode == PatchMode.InPlaceMode)
                    {
                        string wvBakPath = Path.Combine(targetResourcesDir, WebviewAsarBackupFileName);
                        if (!File.Exists(wvBakPath))
                        {
                            reportProgress(36, "正在备份原始 webview.asar...");
                            File.Copy(webviewAsarPath, wvBakPath, false);
                            log("已备份原始：" + WebviewAsarBackupFileName);
                        }
                        recordedWebviewBak = WebviewAsarBackupFileName;
                    }

                    reportProgress(42, "正在扫描并原地修补 webview.asar（Fast 开关 + 思考等级 + 默认简体中文）...");
                    AsarInPlacePatchResult wvResult = AsarInPlacePatcher.PatchWebviewAsar(
                        webviewAsarPath,
                        options.UnlockReasoningLevels,
                        options.DefaultSimplifiedChinese,
                        delegate(int current, int total)
                        {
                            int pct = 42 + (int)((current * 40.0) / Math.Max(1, total));
                            reportProgress(pct, string.Format("正在扫描 webview.asar ({0}/{1})...", current, total));
                        },
                        log);

                    if (!wvResult.Success)
                    {
                        result.ErrorMessage = "修补 webview.asar 失败：" + wvResult.ErrorMessage;
                        return result;
                    }

                    result.JsResult = new JsPatchResult
                    {
                        Success = true,
                        AlreadyPatched = wvResult.AlreadyPatched,
                        MatchedFile = webviewAsarPath,
                        FunctionName = "serviceTierAccess/ipV4",
                        PatternMatched = "owl-webview-asar-equal-length"
                    };

                    if (wvResult.AlreadyPatched)
                    {
                        log(string.Format("webview.asar 中 Fast({0}) / 思考等级设置({1}) / max&ultra放行({2}) / 全等级默认({3}) / 默认简中({4}) 均已生效。",
                            wvResult.MatchedChunkCount, wvResult.ReasoningSettingsMatchedCount,
                            wvResult.UltraFilterMatchedCount, wvResult.EnabledEffortsMatchedCount, wvResult.LocaleMatchedCount));
                    }
                    else
                    {
                        log(string.Format("webview.asar 修补完成：Fast {0}/{1}，思考等级设置 {2}/{3}，max&ultra放行 {4}/{5}，全等级默认 {6}/{7}，默认简中 {8}/{9}。",
                            wvResult.PatchedChunkCount, wvResult.MatchedChunkCount,
                            wvResult.ReasoningSettingsPatchedCount, wvResult.ReasoningSettingsMatchedCount,
                            wvResult.UltraFilterPatchedCount, wvResult.UltraFilterMatchedCount,
                            wvResult.EnabledEffortsPatchedCount, wvResult.EnabledEffortsMatchedCount,
                            wvResult.LocalePatchedCount, wvResult.LocaleMatchedCount));
                    }

                    recordedJsRel = "webview.asar";
                    recordedFnName = "serviceTierAccess/ipV4 (" + wvResult.MatchedChunkCount + " chunks)";
                }
                else
                {
                    // ================================================================
                    // Architecture B: Legacy Single-ASAR (app.asar -> resources\app)
                    // ================================================================
                    recordedArch = "legacy-app-asar";
                    string asarPath = Path.Combine(targetResourcesDir, "app.asar");
                    string asarBackupPath = Path.Combine(targetResourcesDir, AsarBackupFileName);
                    string unpackedAppDir = Path.Combine(targetResourcesDir, "app");

                    if (File.Exists(asarPath))
                    {
                        reportProgress(38, "正在解压 app.asar（离线内置解包，无需 Node.js）...");
                        string tempExtractDir = Path.Combine(targetResourcesDir, "app.fasttmp");
                        SafeDeleteDirectory(tempExtractDir);

                        int fileCount = AsarExtractor.Extract(
                            asarPath,
                            tempExtractDir,
                            delegate(int current, int total, string rel)
                            {
                                int pct = 38 + (int)((current * 36.0) / Math.Max(1, total));
                                reportProgress(pct, string.Format("正在解压 app.asar ({0}/{1})...", current, total));
                            },
                            log);

                        log(string.Format("app.asar 解压完成，共解出 {0} 个文件。", fileCount));

                        if (Directory.Exists(unpackedAppDir))
                        {
                            SafeDeleteDirectory(unpackedAppDir);
                        }
                        Directory.Move(tempExtractDir, unpackedAppDir);

                        if (File.Exists(asarBackupPath))
                        {
                            NormalizeFileAttributes(asarBackupPath);
                            File.Delete(asarBackupPath);
                        }
                        NormalizeFileAttributes(asarPath);
                        File.Move(asarPath, asarBackupPath);
                        log("已将 app.asar 重命名为 " + AsarBackupFileName + "，Electron 将优先加载解压后的 app 目录。");
                    }
                    else if (Directory.Exists(unpackedAppDir))
                    {
                        log("检测到已存在的解压目录 resources\\app（app.asar 已备份），直接进行补丁检查与更新。");
                    }
                    else
                    {
                        result.ErrorMessage = "目标 resources 目录中既没有 app.asar 也没有解压后的 app 目录。";
                        return result;
                    }

                    reportProgress(78, "正在定位并修改 Fast 模式判断函数...");
                    JsPatchResult jsResult = JsFastPatcher.PatchAppDir(unpackedAppDir, log);
                    result.JsResult = jsResult;
                    if (!jsResult.Success)
                    {
                        result.ErrorMessage = "修改前端 JS 失败：" + jsResult.ErrorMessage;
                        return result;
                    }

                    recordedAsarBak = AsarBackupFileName;
                    recordedJsRel = MakeRelativePath(unpackedAppDir, jsResult.MatchedFile);
                    recordedFnName = jsResult.FunctionName;
                }

                // Step 4: Disable Electron protection fuses on resolved binary (chrome.dll or Codex.exe)
                reportProgress(86, "正在关闭 Electron Fuses 保护位（" + Path.GetFileName(fuseBinaryPath) + "）...");
                FusePatchResult fuseResult = ElectronFusesPatcher.DisableProtectionFuses(fuseBinaryPath, log);
                result.FuseResult = fuseResult;
                if (!fuseResult.Success)
                {
                    result.ErrorMessage = "修改 Electron Fuses 失败：" + fuseResult.ErrorMessage;
                    return result;
                }
                log(string.Format("Electron Fuses 修改并通过校验（目标：{0}，共定位 {1} 处，修改 {2} 个保护位）。",
                    Path.GetFileName(fuseBinaryPath), fuseResult.OccurrenceCount, fuseResult.ModifiedCount));

                // Step 5: Optional desktop shortcut
                string shortcutPath = string.Empty;
                if (options.CreateDesktopShortcut)
                {
                    reportProgress(93, "正在创建桌面快捷方式...");
                    shortcutPath = string.IsNullOrWhiteSpace(options.ShortcutPathOverride)
                        ? ShortcutHelper.GetDefaultDesktopShortcutPath()
                        : options.ShortcutPathOverride;
                    try
                    {
                        ShortcutHelper.CreateShortcut(
                            shortcutPath,
                            targetExePath,
                            targetAppDir,
                            "Codex App（已开启 Fast 模式）");
                        result.ShortcutPath = shortcutPath;
                        log("已创建快捷方式：" + shortcutPath);
                    }
                    catch (Exception scEx)
                    {
                        log("警告：创建桌面快捷方式失败（不影响主程序使用）：" + scEx.Message);
                    }
                }

                // Step 6: Write marker & final self-verification
                reportProgress(96, "正在执行最终自检...");
                PatchMarker existingMarker = TryReadMarker(targetAppDir);
                string recordedShortcut = !string.IsNullOrEmpty(result.ShortcutPath)
                    ? result.ShortcutPath
                    : (existingMarker != null ? existingMarker.ShortcutPath : string.Empty);
                string recordedSource = (existingMarker != null && PathsEqual(sourceInfo.AppDir, targetAppDir) && !string.IsNullOrEmpty(existingMarker.SourceAppDir))
                    ? existingMarker.SourceAppDir
                    : sourceInfo.AppDir;

                PatchMarker marker = new PatchMarker
                {
                    SchemaVersion = 2,
                    PatchedAtUtc = DateTime.UtcNow.ToString("o"),
                    Mode = effectiveMode.ToString(),
                    Architecture = recordedArch,
                    SourceAppDir = recordedSource,
                    TargetAppDir = targetAppDir,
                    ExecutablePath = targetExePath,
                    FuseBinaryName = Path.GetFileName(fuseBinaryPath),
                    PatchedJsRelativePath = recordedJsRel,
                    FunctionName = recordedFnName,
                    ShortcutPath = recordedShortcut,
                    AsarBackupName = recordedAsarBak,
                    WebviewAsarBackupName = recordedWebviewBak,
                    ExeBackupName = effectiveMode == PatchMode.InPlaceMode ? (Path.GetFileName(fuseBinaryPath) + ".fastbak") : string.Empty
                };

                JavaScriptSerializer serializer = new JavaScriptSerializer();
                File.WriteAllText(
                    Path.Combine(targetAppDir, MarkerFileName),
                    serializer.Serialize(marker),
                    new UTF8Encoding(false));

                StatusReport finalCheck = InspectInternal(targetAppDir, true);
                bool archCheckOk = isOwlSplitArch
                    ? (finalCheck.FastPatchDetected && finalCheck.Fuses != null && finalCheck.Fuses.AllTargetFusesDisabled)
                    : (finalCheck.FastPatchDetected && finalCheck.Install != null && !finalCheck.Install.HasAppAsar && finalCheck.Fuses != null && finalCheck.Fuses.AllTargetFusesDisabled);

                if (!archCheckOk)
                {
                    result.ErrorMessage = "最终自检未通过：" + finalCheck.Summary;
                    return result;
                }

                reportProgress(100, "开启完成！");
                log("全部步骤已完成并通过校验！现在可以启动 Codex App，在“设置 -> General”及对话框工具栏中即可看到 Fast 开关。");
                result.Success = true;
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
                log("发生错误：" + ex.Message);
                return result;
            }
        }

        public static RestoreResult Restore(string targetPath, bool closeRunningCodex, Action<string> logCallback)
        {
            RestoreResult result = new RestoreResult();
            Action<string> log = delegate(string msg)
            {
                result.Logs.Add(msg);
                if (logCallback != null)
                {
                    logCallback(msg);
                }
            };

            try
            {
                CodexInstallInfo info = CodexLocator.TryResolveFromPath(targetPath);
                if (info == null)
                {
                    string subApp = Path.Combine(targetPath ?? string.Empty, "app");
                    info = CodexLocator.TryResolveFromPath(subApp);
                }

                if (info == null)
                {
                    result.ErrorMessage = "未找到可还原的 Codex 目录：" + targetPath;
                    return result;
                }

                result.TargetAppDir = info.AppDir;

                if (info.Kind == InstallKind.MsixStore)
                {
                    string defaultCopyApp = Path.Combine(CodexLocator.GetDefaultCopyOutputRoot(), "app");
                    if (Directory.Exists(defaultCopyApp))
                    {
                        info = CodexLocator.TryResolveFromPath(defaultCopyApp);
                        result.TargetAppDir = defaultCopyApp;
                    }
                    else
                    {
                        result.ErrorMessage = "原版微软商店安装未被修改，且未检测到默认独立副本目录。";
                        return result;
                    }
                }

                PatchMarker marker = TryReadMarker(info.AppDir);
                if (closeRunningCodex)
                {
                    CloseCodexProcessesUnder(info.AppDir, log);
                }

                bool isCopyMode = (marker != null && string.Equals(marker.Mode, PatchMode.CopyMode.ToString(), StringComparison.OrdinalIgnoreCase))
                                  || info.Kind == InstallKind.PatchedCopy;

                if (isCopyMode)
                {
                    log("正在清理独立副本目录：" + info.AppDir);
                    SafeDeleteDirectory(info.AppDir);

                    if (marker != null && !string.IsNullOrWhiteSpace(marker.ShortcutPath) && File.Exists(marker.ShortcutPath))
                    {
                        try
                        {
                            File.Delete(marker.ShortcutPath);
                            log("已移除桌面快捷方式：" + marker.ShortcutPath);
                        }
                        catch (Exception scEx)
                        {
                            log("警告：移除快捷方式失败：" + scEx.Message);
                        }
                    }

                    result.Success = true;
                    result.Message = "已清理独立副本及快捷方式（原版 Codex 未受任何影响）。";
                    log(result.Message);
                    return result;
                }

                // In-place restore (supports both Owl chrome.dll/webview.asar and Legacy Codex.exe/app.asar)
                string fuseBinaryName = (marker != null && !string.IsNullOrEmpty(marker.FuseBinaryName))
                    ? marker.FuseBinaryName
                    : Path.GetFileName(ElectronFusesPatcher.ResolveFuseBinary(info.ExecutablePath));
                string fuseBinaryPath = Path.Combine(info.AppDir, fuseBinaryName);
                string fuseBackup = fuseBinaryPath + ".fastbak";
                string exeBackupLegacy = info.ExecutablePath + ".fastbak";

                string wvAsarPath = Path.Combine(info.ResourcesDir, "webview.asar");
                string wvAsarBak = Path.Combine(info.ResourcesDir, WebviewAsarBackupFileName);

                string asarPath = Path.Combine(info.ResourcesDir, "app.asar");
                string asarBak1 = Path.Combine(info.ResourcesDir, AsarBackupFileName);
                string asarBakLegacy = Path.Combine(info.ResourcesDir, "app.asar1");
                string chosenAsarBak = File.Exists(asarBak1) ? asarBak1 : (File.Exists(asarBakLegacy) ? asarBakLegacy : null);
                string unpackedAppDir = Path.Combine(info.ResourcesDir, "app");

                if (!File.Exists(fuseBackup) && !File.Exists(exeBackupLegacy) && !File.Exists(wvAsarBak) && chosenAsarBak == null)
                {
                    result.ErrorMessage = "该目录没有找到备份文件（.fastbak），无法执行原地还原。";
                    return result;
                }

                if (File.Exists(fuseBackup))
                {
                    NormalizeFileAttributes(fuseBinaryPath);
                    File.Copy(fuseBackup, fuseBinaryPath, true);
                    File.Delete(fuseBackup);
                    log("已从备份恢复原始 " + fuseBinaryName + "。");
                }
                else if (File.Exists(exeBackupLegacy))
                {
                    NormalizeFileAttributes(info.ExecutablePath);
                    File.Copy(exeBackupLegacy, info.ExecutablePath, true);
                    File.Delete(exeBackupLegacy);
                    log("已从备份恢复原始 " + Path.GetFileName(info.ExecutablePath) + "。");
                }

                if (File.Exists(wvAsarBak))
                {
                    if (File.Exists(wvAsarPath))
                    {
                        NormalizeFileAttributes(wvAsarPath);
                        File.Delete(wvAsarPath);
                    }
                    File.Move(wvAsarBak, wvAsarPath);
                    log("已恢复原始 webview.asar。");
                }

                if (chosenAsarBak != null)
                {
                    if (File.Exists(asarPath))
                    {
                        NormalizeFileAttributes(asarPath);
                        File.Delete(asarPath);
                    }
                    File.Move(chosenAsarBak, asarPath);
                    log("已恢复原始 app.asar。");

                    if (Directory.Exists(unpackedAppDir))
                    {
                        SafeDeleteDirectory(unpackedAppDir);
                        log("已清理临时解压目录 resources\\app。");
                    }
                }

                string markerFile = Path.Combine(info.AppDir, MarkerFileName);
                if (File.Exists(markerFile))
                {
                    File.Delete(markerFile);
                }

                if (marker != null && !string.IsNullOrWhiteSpace(marker.ShortcutPath) && File.Exists(marker.ShortcutPath))
                {
                    try
                    {
                        File.Delete(marker.ShortcutPath);
                        log("已移除快捷方式：" + marker.ShortcutPath);
                    }
                    catch
                    {
                        // Ignore
                    }
                }

                result.Success = true;
                result.Message = "已成功还原到修改前的原版 Codex App。";
                log(result.Message);
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = "还原失败：" + ex.Message;
                log(result.ErrorMessage);
                return result;
            }
        }

        public static PatchMarker TryReadMarker(string appDir)
        {
            try
            {
                string markerPath = Path.Combine(appDir, MarkerFileName);
                if (!File.Exists(markerPath))
                {
                    return null;
                }
                string json = File.ReadAllText(markerPath, Encoding.UTF8);
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                return serializer.Deserialize<PatchMarker>(json);
            }
            catch
            {
                return null;
            }
        }

        private static void CloseCodexProcessesUnder(string dirPath, Action<string> log)
        {
            string fullRoot = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            List<Process> matching = new List<Process>();
            string[] names = new string[] { "Codex", "ChatGPT" };

            foreach (string procName in names)
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(procName);
                    foreach (Process p in procs)
                    {
                        try
                        {
                            string procPath = p.MainModule != null ? p.MainModule.FileName : null;
                            if (!string.IsNullOrEmpty(procPath) &&
                                procPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                            {
                                matching.Add(p);
                            }
                            else
                            {
                                p.Dispose();
                            }
                        }
                        catch
                        {
                            p.Dispose();
                        }
                    }
                }
                catch
                {
                    // Ignore
                }
            }

            if (matching.Count == 0)
            {
                return;
            }

            log(string.Format("检测到目标目录有 {0} 个正在运行的 Codex/ChatGPT 进程，正在关闭以解除文件占用...", matching.Count));
            foreach (Process p in matching)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                }
                catch
                {
                    // Best effort
                }
                finally
                {
                    p.Dispose();
                }
            }

            Thread.Sleep(400);
        }

        private static void CopyAppDirectoryClean(string sourceDir, string destDir, Action<int, int> progress)
        {
            string tempDest = destDir + ".copytmp";
            SafeDeleteDirectory(tempDest);

            List<string> allFiles = new List<string>();
            CollectFilesRecursive(sourceDir, allFiles);
            int total = allFiles.Count;
            int copied = 0;

            Directory.CreateDirectory(tempDest);

            string sourceRootWithSep = Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            foreach (string srcFile in allFiles)
            {
                string rel = srcFile.Substring(sourceRootWithSep.Length);
                string dstFile = Path.Combine(tempDest, rel);
                string dstParent = Path.GetDirectoryName(dstFile);
                if (!string.IsNullOrEmpty(dstParent))
                {
                    Directory.CreateDirectory(dstParent);
                }

                File.Copy(srcFile, dstFile, true);
                NormalizeFileAttributes(dstFile);

                copied++;
                if (progress != null && (copied == 1 || copied == total || copied % 25 == 0))
                {
                    progress(copied, total);
                }
            }

            if (Directory.Exists(destDir))
            {
                SafeDeleteDirectory(destDir);
            }

            string destParent = Path.GetDirectoryName(destDir);
            if (!string.IsNullOrEmpty(destParent))
            {
                Directory.CreateDirectory(destParent);
            }
            Directory.Move(tempDest, destDir);
        }

        private static void CollectFilesRecursive(string rootDir, List<string> files)
        {
            foreach (string file in Directory.GetFiles(rootDir))
            {
                files.Add(file);
            }
            foreach (string sub in Directory.GetDirectories(rootDir))
            {
                CollectFilesRecursive(sub, files);
            }
        }

        private static void SafeDeleteDirectory(string dirPath)
        {
            if (!Directory.Exists(dirPath))
            {
                return;
            }

            NormalizeDirectoryAttributes(dirPath);
            Directory.Delete(dirPath, true);
        }

        private static void NormalizeDirectoryAttributes(string dirPath)
        {
            try
            {
                foreach (string file in Directory.GetFiles(dirPath))
                {
                    NormalizeFileAttributes(file);
                }
                foreach (string sub in Directory.GetDirectories(dirPath))
                {
                    NormalizeDirectoryAttributes(sub);
                }
                FileAttributes dirAttrs = File.GetAttributes(dirPath);
                if ((dirAttrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(dirPath, dirAttrs & ~FileAttributes.ReadOnly);
                }
            }
            catch
            {
                // Best effort
            }
        }

        private static void NormalizeFileAttributes(string filePath)
        {
            try
            {
                FileAttributes attrs = File.GetAttributes(filePath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(filePath, FileAttributes.Normal);
                }
            }
            catch
            {
                // Best effort
            }
        }

        private static bool PathsEqual(string a, string b)
        {
            string fa = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar);
            string fb = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar);
            return string.Equals(fa, fb, StringComparison.OrdinalIgnoreCase);
        }

        private static string MakeRelativePath(string rootDir, string fullFile)
        {
            string rootWithSep = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(fullFile);
            if (full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                return full.Substring(rootWithSep.Length);
            }
            return full;
        }
    }
}
