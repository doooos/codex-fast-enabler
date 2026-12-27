using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CodexFastEnabler
{
    public static class ElectronFusesPatcher
    {
        public const string SentinelString = "dL7pKGdnNz796PbbjQWNKmHXBZaB9tsX";
        private static readonly byte[] SentinelBytes = Encoding.ASCII.GetBytes(SentinelString);

        private static readonly string[] FuseV1Names = new string[]
        {
            "RunAsNode",
            "EnableCookieEncryption",
            "EnableNodeOptionsEnvironmentVariable",
            "EnableNodeCliInspectArguments",
            "EnableEmbeddedAsarIntegrityValidation",
            "OnlyLoadAppFromAsar",
            "LoadBrowserProcessSpecificV8Snapshot",
            "GrantFileProtocolExtraPrivileges",
            "WasmTrapHandlers"
        };

        // The 4 fuses disabled in the Codex Fast guide:
        // EnableCookieEncryption=off (1)
        // EnableEmbeddedAsarIntegrityValidation=off (4)
        // OnlyLoadAppFromAsar=off (5)
        // GrantFileProtocolExtraPrivileges=off (7)
        public static readonly int[] TargetDisableIndices = new int[] { 1, 4, 5, 7 };

        public static string ResolveFuseBinary(string executablePath)
        {
            if (!string.IsNullOrWhiteSpace(executablePath) && File.Exists(executablePath))
            {
                FuseInspectResult primary = Inspect(executablePath);
                if (primary.Found)
                {
                    return executablePath;
                }

                // Fallback: scan companion .exe / .dll (> 5MB) in same folder in case Codex.exe is a launcher stub
                string appDir = Path.GetDirectoryName(executablePath);
                if (!string.IsNullOrEmpty(appDir) && Directory.Exists(appDir))
                {
                    List<FileInfo> candidates = new List<FileInfo>();
                    try
                    {
                        foreach (string f in Directory.GetFiles(appDir, "*.exe"))
                        {
                            if (!string.Equals(f, executablePath, StringComparison.OrdinalIgnoreCase))
                            {
                                candidates.Add(new FileInfo(f));
                            }
                        }
                        foreach (string f in Directory.GetFiles(appDir, "*.dll"))
                        {
                            FileInfo fi = new FileInfo(f);
                            if (fi.Length > 5 * 1024 * 1024)
                            {
                                candidates.Add(fi);
                            }
                        }
                    }
                    catch
                    {
                        // Ignore
                    }

                    candidates.Sort(delegate(FileInfo a, FileInfo b) { return b.Length.CompareTo(a.Length); });
                    foreach (FileInfo fi in candidates)
                    {
                        FuseInspectResult sub = Inspect(fi.FullName);
                        if (sub.Found)
                        {
                            return fi.FullName;
                        }
                    }
                }
            }

            return executablePath;
        }

        private static FileStream OpenReadShared(string filePath)
        {
            try
            {
                return new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (UnauthorizedAccessException)
            {
                return new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
        }

        public static FuseInspectResult Inspect(string executablePath)
        {
            FuseInspectResult result = new FuseInspectResult();
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                result.ErrorMessage = "找不到目标可执行文件：" + executablePath;
                return result;
            }

            try
            {
                List<long> offsets = FindSentinelOffsets(executablePath);
                if (offsets.Count == 0)
                {
                    result.ErrorMessage = "在 " + Path.GetFileName(executablePath) + " 中未找到 Electron Fuses 标记。";
                    return result;
                }

                result.Found = true;
                result.OccurrenceCount = offsets.Count;

                using (FileStream fs = OpenReadShared(executablePath))
                {
                    bool allDisabled = true;
                    for (int occIdx = 0; occIdx < offsets.Count; occIdx++)
                    {
                        long wireHeaderPos = offsets[occIdx] + SentinelBytes.Length;
                        fs.Seek(wireHeaderPos, SeekOrigin.Begin);
                        int version = fs.ReadByte();
                        int wireLength = fs.ReadByte();
                        if (version != 1 || wireLength < 8 || wireLength > 128)
                        {
                            result.Found = false;
                            result.ErrorMessage = string.Format(
                                "不支持的 Electron Fuses 格式（version={0}, length={1}）。", version, wireLength);
                            return result;
                        }

                        byte[] wire = new byte[wireLength];
                        int read = fs.Read(wire, 0, wireLength);
                        if (read != wireLength || !IsValidFuseWire(wire))
                        {
                            result.Found = false;
                            result.ErrorMessage = "Electron Fuses 数据区校验失败。";
                            return result;
                        }

                        if (occIdx == 0)
                        {
                            result.FuseVersion = version;
                            result.WireLength = wireLength;
                            for (int i = 0; i < wireLength; i++)
                            {
                                string name = i < FuseV1Names.Length ? FuseV1Names[i] : ("Fuse_" + i);
                                result.Fuses.Add(new FuseEntry
                                {
                                    Index = i,
                                    Name = name,
                                    State = (char)wire[i]
                                });
                            }
                        }

                        foreach (int targetIdx in TargetDisableIndices)
                        {
                            if (targetIdx < wireLength)
                            {
                                byte state = wire[targetIdx];
                                if (state != (byte)'0' && state != (byte)'r')
                                {
                                    allDisabled = false;
                                }
                            }
                        }
                    }

                    result.AllTargetFusesDisabled = allDisabled;
                }

                return result;
            }
            catch (Exception ex)
            {
                result.Found = false;
                result.ErrorMessage = "读取 Electron Fuses 失败：" + ex.Message;
                return result;
            }
        }

        public static FusePatchResult DisableProtectionFuses(string executablePath, Action<string> logCallback)
        {
            FusePatchResult result = new FusePatchResult();
            executablePath = ResolveFuseBinary(executablePath);
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                result.ErrorMessage = "找不到目标可执行文件：" + executablePath;
                return result;
            }

            try
            {
                List<long> offsets = FindSentinelOffsets(executablePath);
                if (offsets.Count == 0)
                {
                    result.ErrorMessage = "未在 " + Path.GetFileName(executablePath) + "（及同目录大体积 DLL/EXE）中找到 Electron Fuses 标记。";
                    return result;
                }

                if (logCallback != null)
                {
                    logCallback("Fuses 目标文件：" + Path.GetFileName(executablePath));
                }

                result.OccurrenceCount = offsets.Count;

                // Strip ReadOnly if set
                FileAttributes attrs = File.GetAttributes(executablePath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(executablePath, attrs & ~FileAttributes.ReadOnly);
                }

                using (FileStream fs = new FileStream(executablePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    foreach (long offset in offsets)
                    {
                        long headerPos = offset + SentinelBytes.Length;
                        fs.Seek(headerPos, SeekOrigin.Begin);
                        int version = fs.ReadByte();
                        int wireLength = fs.ReadByte();
                        if (version != 1 || wireLength < 8 || wireLength > 128)
                        {
                            result.ErrorMessage = string.Format(
                                "偏移 {0} 处的 Electron Fuses 格式不受支持（version={1}, length={2}）。",
                                offset, version, wireLength);
                            return result;
                        }

                        byte[] wire = new byte[wireLength];
                        int read = fs.Read(wire, 0, wireLength);
                        if (read != wireLength || !IsValidFuseWire(wire))
                        {
                            result.ErrorMessage = string.Format("偏移 {0} 处的 Electron Fuses 字节非法。", offset);
                            return result;
                        }

                        bool changed = false;
                        foreach (int idx in TargetDisableIndices)
                        {
                            if (idx >= wireLength)
                            {
                                continue;
                            }

                            string name = idx < FuseV1Names.Length ? FuseV1Names[idx] : ("Fuse_" + idx);
                            byte current = wire[idx];
                            if (current == (byte)'r')
                            {
                                result.Changes.Add(name + ": 已在构建期移除(r)，保持不变");
                            }
                            else if (current == (byte)'0')
                            {
                                result.Changes.Add(name + ": 已关闭(0)");
                            }
                            else
                            {
                                wire[idx] = (byte)'0';
                                changed = true;
                                result.ModifiedCount++;
                                result.Changes.Add(string.Format("{0}: {1} -> 0 (off)", name, (char)current));
                            }
                        }

                        if (changed)
                        {
                            fs.Seek(headerPos + 2, SeekOrigin.Begin);
                            fs.Write(wire, 0, wireLength);
                        }
                    }

                    fs.Flush(true);
                }

                // Re-read to verify
                FuseInspectResult verify = Inspect(executablePath);
                if (!verify.Found || !verify.AllTargetFusesDisabled)
                {
                    result.ErrorMessage = "写入 Electron Fuses 后回读校验未通过：" + verify.ErrorMessage;
                    return result;
                }

                if (logCallback != null)
                {
                    foreach (string line in result.Changes)
                    {
                        logCallback("  [Fuse] " + line);
                    }
                }

                result.Success = true;
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = "写入 Electron Fuses 失败：" + ex.Message;
                return result;
            }
        }

        private static bool IsValidFuseWire(byte[] wire)
        {
            for (int i = 0; i < wire.Length; i++)
            {
                byte b = wire[i];
                if (b != (byte)'0' && b != (byte)'1' && b != (byte)'r')
                {
                    return false;
                }
            }
            return true;
        }

        private static List<long> FindSentinelOffsets(string filePath)
        {
            List<long> offsets = new List<long>();
            const int chunkSize = 4 * 1024 * 1024; // 4 MB chunks
            int overlap = SentinelBytes.Length + 64;
            byte[] buffer = new byte[chunkSize + overlap];

            using (FileStream fs = OpenReadShared(filePath))
            {
                long filePosition = 0;
                int carry = 0;

                while (true)
                {
                    int read = fs.Read(buffer, carry, chunkSize);
                    if (read <= 0)
                    {
                        break;
                    }

                    int validLen = carry + read;
                    int searchEnd = validLen - SentinelBytes.Length - 10;
                    if (searchEnd < 0)
                    {
                        searchEnd = validLen - SentinelBytes.Length;
                    }

                    long bufferStartOffset = filePosition - carry;

                    for (int i = 0; i <= searchEnd; i++)
                    {
                        if (buffer[i] != SentinelBytes[0])
                        {
                            continue;
                        }

                        bool match = true;
                        for (int j = 1; j < SentinelBytes.Length; j++)
                        {
                            if (buffer[i + j] != SentinelBytes[j])
                            {
                                match = false;
                                break;
                            }
                        }

                        if (match)
                        {
                            long absOffset = bufferStartOffset + i;
                            if (offsets.Count == 0 || offsets[offsets.Count - 1] != absOffset)
                            {
                                // Validate header bytes look like a real fuse block (avoid false positives if sentinel appears as plain string)
                                int hdrIdx = i + SentinelBytes.Length;
                                if (hdrIdx + 2 < validLen)
                                {
                                    byte ver = buffer[hdrIdx];
                                    byte len = buffer[hdrIdx + 1];
                                    if (ver == 1 && len >= 8 && len <= 128 && hdrIdx + 2 + len <= validLen)
                                    {
                                        bool wireOk = true;
                                        for (int k = 0; k < len; k++)
                                        {
                                            byte wb = buffer[hdrIdx + 2 + k];
                                            if (wb != (byte)'0' && wb != (byte)'1' && wb != (byte)'r')
                                            {
                                                wireOk = false;
                                                break;
                                            }
                                        }
                                        if (wireOk)
                                        {
                                            offsets.Add(absOffset);
                                        }
                                    }
                                }
                            }
                        }
                    }

                    filePosition += read;
                    if (validLen >= overlap)
                    {
                        Buffer.BlockCopy(buffer, validLen - overlap, buffer, 0, overlap);
                        carry = overlap;
                    }
                    else
                    {
                        carry = validLen;
                    }
                }
            }

            return offsets;
        }
    }
}
