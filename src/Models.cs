using System;
using System.Collections.Generic;

namespace CodexFastEnabler
{
    public enum InstallKind
    {
        Unknown = 0,
        MsixStore = 1,
        WritableDir = 2,
        ReadOnlyDir = 3,
        PatchedCopy = 4
    }

    public enum PatchMode
    {
        CopyMode = 0,
        InPlaceMode = 1
    }

    public sealed class CodexInstallInfo
    {
        public string AppDir { get; set; }
        public string ExecutablePath { get; set; }
        public string ResourcesDir { get; set; }
        public string PackageRoot { get; set; }
        public string DisplayName { get; set; }
        public string Version { get; set; }
        public InstallKind Kind { get; set; }
        public bool IsWritable { get; set; }
        public bool HasAppAsar { get; set; }
        public bool HasWebviewAsar { get; set; }
        public bool HasUnpackedAppDir { get; set; }
        public bool HasAsarBackup { get; set; }
        public bool HasExeBackup { get; set; }
        public bool HasPatchMarker { get; set; }

        public CodexInstallInfo()
        {
            AppDir = string.Empty;
            ExecutablePath = string.Empty;
            ResourcesDir = string.Empty;
            PackageRoot = string.Empty;
            DisplayName = string.Empty;
            Version = string.Empty;
        }
    }

    public sealed class FuseEntry
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public char State { get; set; }
    }

    public sealed class FuseInspectResult
    {
        public bool Found { get; set; }
        public int OccurrenceCount { get; set; }
        public int FuseVersion { get; set; }
        public int WireLength { get; set; }
        public List<FuseEntry> Fuses { get; set; }
        public bool AllTargetFusesDisabled { get; set; }
        public string ErrorMessage { get; set; }

        public FuseInspectResult()
        {
            Fuses = new List<FuseEntry>();
            ErrorMessage = string.Empty;
        }
    }

    public sealed class FusePatchResult
    {
        public bool Success { get; set; }
        public int OccurrenceCount { get; set; }
        public int ModifiedCount { get; set; }
        public List<string> Changes { get; set; }
        public string ErrorMessage { get; set; }

        public FusePatchResult()
        {
            Changes = new List<string>();
            ErrorMessage = string.Empty;
        }
    }

    public sealed class JsPatchResult
    {
        public bool Success { get; set; }
        public bool AlreadyPatched { get; set; }
        public string MatchedFile { get; set; }
        public string FunctionName { get; set; }
        public string PatternMatched { get; set; }
        public string BeforeSnippet { get; set; }
        public string AfterSnippet { get; set; }
        public string ErrorMessage { get; set; }

        public JsPatchResult()
        {
            MatchedFile = string.Empty;
            FunctionName = string.Empty;
            PatternMatched = string.Empty;
            BeforeSnippet = string.Empty;
            AfterSnippet = string.Empty;
            ErrorMessage = string.Empty;
        }
    }

    public sealed class StatusReport
    {
        public CodexInstallInfo Install { get; set; }
        public FuseInspectResult Fuses { get; set; }
        public bool FastPatchDetected { get; set; }
        public string FastPatchFile { get; set; }
        public string Summary { get; set; }

        public StatusReport()
        {
            FastPatchFile = string.Empty;
            Summary = string.Empty;
        }
    }

    public sealed class PatchOptions
    {
        public string SourcePath { get; set; }
        public PatchMode Mode { get; set; }
        public string CopyOutputRoot { get; set; }
        public bool CloseRunningCodex { get; set; }
        public bool CreateDesktopShortcut { get; set; }
        public bool UnlockReasoningLevels { get; set; }
        public bool DefaultSimplifiedChinese { get; set; }
        public string ShortcutPathOverride { get; set; }

        public PatchOptions()
        {
            SourcePath = string.Empty;
            CopyOutputRoot = string.Empty;
            CloseRunningCodex = true;
            CreateDesktopShortcut = true;
            UnlockReasoningLevels = true;
            DefaultSimplifiedChinese = true;
            ShortcutPathOverride = string.Empty;
        }
    }

    public sealed class PatchMarker
    {
        public int SchemaVersion { get; set; }
        public string PatchedAtUtc { get; set; }
        public string Mode { get; set; }
        public string SourceAppDir { get; set; }
        public string TargetAppDir { get; set; }
        public string ExecutablePath { get; set; }
        public string PatchedJsRelativePath { get; set; }
        public string FunctionName { get; set; }
        public string ShortcutPath { get; set; }
        public string AsarBackupName { get; set; }
        public string WebviewAsarBackupName { get; set; }
        public string ExeBackupName { get; set; }
        public string FuseBinaryName { get; set; }
        public string Architecture { get; set; }
    }

    public sealed class PatchResult
    {
        public bool Success { get; set; }
        public PatchMode ModeUsed { get; set; }
        public string TargetAppDir { get; set; }
        public string TargetExecutable { get; set; }
        public string ShortcutPath { get; set; }
        public JsPatchResult JsResult { get; set; }
        public FusePatchResult FuseResult { get; set; }
        public string ErrorMessage { get; set; }
        public List<string> Logs { get; set; }

        public PatchResult()
        {
            TargetAppDir = string.Empty;
            TargetExecutable = string.Empty;
            ShortcutPath = string.Empty;
            ErrorMessage = string.Empty;
            Logs = new List<string>();
        }
    }

    public sealed class RestoreResult
    {
        public bool Success { get; set; }
        public string TargetAppDir { get; set; }
        public string Message { get; set; }
        public string ErrorMessage { get; set; }
        public List<string> Logs { get; set; }

        public RestoreResult()
        {
            TargetAppDir = string.Empty;
            Message = string.Empty;
            ErrorMessage = string.Empty;
            Logs = new List<string>();
        }
    }
}
