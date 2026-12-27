using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CodexFastEnabler
{
    public static class AsarExtractor
    {
        private sealed class ExtractionItem
        {
            public string RelativePath;
            public bool IsDirectory;
            public bool IsUnpacked;
            public bool IsSymlink;
            public string LinkTarget;
            public long Offset;
            public long Size;
        }

        public static int Extract(
            string asarPath,
            string destinationDir,
            Action<int, int, string> progressCallback,
            Action<string> logCallback)
        {
            if (string.IsNullOrWhiteSpace(asarPath) || !File.Exists(asarPath))
            {
                throw new FileNotFoundException("找不到 app.asar 文件。", asarPath);
            }

            string unpackedSourceDir = asarPath + ".unpacked";
            bool hasUnpackedDir = Directory.Exists(unpackedSourceDir);

            long dataOffset;
            Dictionary<string, object> headerRoot;

            using (FileStream fs = new FileStream(asarPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length < 16)
                {
                    throw new InvalidDataException("app.asar 文件损坏或过小（小于 16 字节）。");
                }

                byte[] prefix = new byte[16];
                ReadExact(fs, prefix, 0, 16);

                uint sizePicklePayload = BitConverter.ToUInt32(prefix, 0);
                uint headerPickleSize = BitConverter.ToUInt32(prefix, 4);
                uint headerPayloadSize = BitConverter.ToUInt32(prefix, 8);
                uint jsonByteLength = BitConverter.ToUInt32(prefix, 12);

                if (sizePicklePayload != 4 || headerPickleSize < 8 || headerPayloadSize < 4 || jsonByteLength == 0)
                {
                    throw new InvalidDataException(string.Format(
                        "无效的 ASAR 文件头（p1={0}, headerSize={1}, p2={2}, jsonLen={3}）。",
                        sizePicklePayload, headerPickleSize, headerPayloadSize, jsonByteLength));
                }

                dataOffset = 8L + headerPickleSize;
                if (dataOffset > fs.Length || 16L + jsonByteLength > fs.Length)
                {
                    throw new InvalidDataException("ASAR 头长度超出文件总大小，文件可能已损坏。");
                }

                byte[] jsonBytes = new byte[jsonByteLength];
                ReadExact(fs, jsonBytes, 0, (int)jsonByteLength);
                string headerJson = Encoding.UTF8.GetString(jsonBytes);

                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = int.MaxValue;
                serializer.RecursionLimit = 256;
                headerRoot = serializer.DeserializeObject(headerJson) as Dictionary<string, object>;
                if (headerRoot == null || !headerRoot.ContainsKey("files"))
                {
                    throw new InvalidDataException("ASAR 头 JSON 缺少 files 根节点。");
                }

                List<ExtractionItem> items = new List<ExtractionItem>();
                CollectItems(headerRoot, string.Empty, items);

                if (logCallback != null)
                {
                    logCallback(string.Format("已解析 app.asar 清单，共 {0} 个条目（数据偏移 {1} 字节）。", items.Count, dataOffset));
                }

                string fullDestRoot = Path.GetFullPath(destinationDir);
                Directory.CreateDirectory(fullDestRoot);

                byte[] copyBuffer = new byte[81920];
                int total = items.Count;
                int processed = 0;
                int extractedFiles = 0;
                int skippedSymlinks = 0;

                foreach (ExtractionItem item in items)
                {
                    processed++;
                    if (progressCallback != null && (processed == 1 || processed == total || processed % 100 == 0))
                    {
                        progressCallback(processed, total, item.RelativePath);
                    }

                    string targetPath = ResolveSafePath(fullDestRoot, item.RelativePath);
                    if (item.IsDirectory)
                    {
                        Directory.CreateDirectory(targetPath);
                        if (item.IsUnpacked && hasUnpackedDir)
                        {
                            string srcUnpackedSub = ResolveSafePath(Path.GetFullPath(unpackedSourceDir), item.RelativePath);
                            if (Directory.Exists(srcUnpackedSub))
                            {
                                CopyDirectoryContents(srcUnpackedSub, targetPath);
                            }
                        }
                        continue;
                    }

                    if (item.IsSymlink)
                    {
                        skippedSymlinks++;
                        continue;
                    }

                    string parentDir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                    }

                    if (item.IsUnpacked)
                    {
                        if (hasUnpackedDir)
                        {
                            string srcUnpackedFile = ResolveSafePath(Path.GetFullPath(unpackedSourceDir), item.RelativePath);
                            if (File.Exists(srcUnpackedFile))
                            {
                                File.Copy(srcUnpackedFile, targetPath, true);
                                NormalizeAttributes(targetPath);
                                extractedFiles++;
                                continue;
                            }
                        }

                        if (logCallback != null)
                        {
                            logCallback("提示：未找到 unpacked 外部文件，跳过：" + item.RelativePath);
                        }
                        continue;
                    }

                    long absOffset = dataOffset + item.Offset;
                    if (absOffset < dataOffset || absOffset + item.Size > fs.Length)
                    {
                        throw new InvalidDataException("ASAR 条目偏移越界：" + item.RelativePath);
                    }

                    fs.Seek(absOffset, SeekOrigin.Begin);
                    using (FileStream outStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        long remaining = item.Size;
                        while (remaining > 0)
                        {
                            int toRead = (int)Math.Min(copyBuffer.Length, remaining);
                            int read = fs.Read(copyBuffer, 0, toRead);
                            if (read <= 0)
                            {
                                throw new EndOfStreamException("读取 ASAR 文件数据时意外到达末尾：" + item.RelativePath);
                            }
                            outStream.Write(copyBuffer, 0, read);
                            remaining -= read;
                        }
                    }
                    extractedFiles++;
                }

                if (skippedSymlinks > 0 && logCallback != null)
                {
                    logCallback(string.Format("提示：跳过了 {0} 个符号链接条目。", skippedSymlinks));
                }

                return extractedFiles;
            }
        }

        private static void CollectItems(Dictionary<string, object> node, string currentRel, List<ExtractionItem> items)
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

                string relPath = string.IsNullOrEmpty(currentRel) ? name : Path.Combine(currentRel, name);
                bool isUnpacked = GetBool(child, "unpacked");

                if (child.ContainsKey("files"))
                {
                    items.Add(new ExtractionItem
                    {
                        RelativePath = relPath,
                        IsDirectory = true,
                        IsUnpacked = isUnpacked
                    });
                    CollectItems(child, relPath, items);
                }
                else if (child.ContainsKey("link"))
                {
                    items.Add(new ExtractionItem
                    {
                        RelativePath = relPath,
                        IsSymlink = true,
                        LinkTarget = Convert.ToString(child["link"])
                    });
                }
                else
                {
                    long offset = 0;
                    object offsetObj;
                    if (child.TryGetValue("offset", out offsetObj) && offsetObj != null)
                    {
                        offset = Convert.ToInt64(offsetObj);
                    }

                    long size = 0;
                    object sizeObj;
                    if (child.TryGetValue("size", out sizeObj) && sizeObj != null)
                    {
                        size = Convert.ToInt64(sizeObj);
                    }

                    items.Add(new ExtractionItem
                    {
                        RelativePath = relPath,
                        IsDirectory = false,
                        IsUnpacked = isUnpacked,
                        Offset = offset,
                        Size = size
                    });
                }
            }
        }

        private static bool GetBool(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val is bool)
            {
                return (bool)val;
            }
            return false;
        }

        private static string ResolveSafePath(string rootFullPath, string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
            {
                return rootFullPath;
            }

            string normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalized))
            {
                throw new InvalidDataException("检测到不安全的绝对路径条目：" + relativePath);
            }

            string combined = Path.GetFullPath(Path.Combine(rootFullPath, normalized));
            string rootWithSep = rootFullPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? rootFullPath
                : rootFullPath + Path.DirectorySeparatorChar;

            if (!combined.Equals(rootFullPath, StringComparison.OrdinalIgnoreCase) &&
                !combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("检测到路径穿越条目：" + relativePath);
            }

            return combined;
        }

        private static void CopyDirectoryContents(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string destFile = Path.Combine(destDir, Path.GetFileName(file));
                if (!File.Exists(destFile))
                {
                    File.Copy(file, destFile, true);
                    NormalizeAttributes(destFile);
                }
            }

            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                string destSub = Path.Combine(destDir, Path.GetFileName(subDir));
                CopyDirectoryContents(subDir, destSub);
            }
        }

        private static void NormalizeAttributes(string filePath)
        {
            try
            {
                FileAttributes attrs = File.GetAttributes(filePath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
                }
            }
            catch
            {
                // Best effort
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
                    throw new EndOfStreamException("读取 ASAR 头部时意外到达文件末尾。");
                }
                totalRead += read;
            }
        }
    }
}
