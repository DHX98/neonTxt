using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NeonTxt
{
    public class NoteItem
    {
        public string FullPath { get; set; }
        public string RelPath { get; set; }
        public string DateLinkFullPath { get; set; }
        public string FileName { get; set; }
        public string DisplayTitle { get; set; }
        public string Category { get; set; }
        public string NoteDate { get; set; }
        public string Bucket { get; set; } // "inbox", "archive", "digests"
        public string Summary { get; set; }
        public List<string> Tags { get; set; }
        public DateTime ModifiedAt { get; set; }
        public int CharCount { get; set; }
        public string PreviewLine { get; set; }
        public string BodyText { get; set; }
        public string PinyinTitle { get; set; }
        public string PinyinCategory { get; set; }

        // Precomputed lowercase fields for zero-allocation fuzzy search
        public string TitleLower { get; set; }
        public string FileNameLower { get; set; }
        public string CategoryLower { get; set; }
        public string DateLower { get; set; }
        public string SummaryLower { get; set; }
        public string TagsLower { get; set; }
        public string HeaderCombinedLower { get; set; }
        public string PinyinCombined { get; set; }

        public NoteItem()
        {
            Tags = new List<string>();
        }

        public void RebuildSearchFields()
        {
            TitleLower = (DisplayTitle ?? string.Empty).ToLowerInvariant();
            FileNameLower = (FileName ?? string.Empty).ToLowerInvariant();
            CategoryLower = (Category ?? string.Empty).ToLowerInvariant();
            DateLower = (NoteDate ?? string.Empty).ToLowerInvariant();
            SummaryLower = (Summary ?? string.Empty).ToLowerInvariant();
            TagsLower = (Tags != null && Tags.Count > 0)
                ? string.Join(" ", Tags.ToArray()).ToLowerInvariant()
                : string.Empty;
            HeaderCombinedLower = TitleLower + " " + CategoryLower + " " + DateLower + " " + TagsLower;
            PinyinCombined = (PinyinTitle ?? string.Empty) + (PinyinCategory ?? string.Empty);
        }
    }

    public class IndexMetaEntry
    {
        public string relPath;
        public string dateIndexRelPath;
        public string category;
        public string title;
        public string summary;
        public List<string> tags;
        public string noteDate;
    }

    public class NoteStore
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private readonly Dictionary<string, CachedNoteRecord> _itemCache =
            new Dictionary<string, CachedNoteRecord>(StringComparer.OrdinalIgnoreCase);
        private readonly object _cacheLock = new object();

        private string _notesRootPrefix;
        private DateTime _cachedIndexMtimeUtc = DateTime.MinValue;
        private long _cachedIndexLen = -1;
        private Dictionary<string, IndexMetaEntry> _cachedMetaMap =
            new Dictionary<string, IndexMetaEntry>(StringComparer.OrdinalIgnoreCase);

        private class CachedNoteRecord
        {
            public DateTime LastWriteUtc;
            public long Length;
            public string MetaSig;
            public NoteItem Item;
        }

        private struct ScanCandidate
        {
            public FileInfo Info;
            public string Bucket;
            public string Category;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperationW(ref SHFILEOPSTRUCT FileOp);

        private static bool SendFileToRecycleBin(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
            {
                wFunc = 0x0003, // FO_DELETE
                pFrom = path + "\0\0",
                fFlags = 0x0040 | 0x0010 | 0x0004 | 0x0400 // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
            };
            return SHFileOperationW(ref op) == 0;
        }

        public string NotesRoot { get; private set; }
        public string InboxDir { get { return Path.Combine(NotesRoot, "inbox"); } }
        public string ArchiveDir { get { return Path.Combine(NotesRoot, "archive"); } }
        public string ByCategoryDir { get { return Path.Combine(ArchiveDir, "by_category"); } }
        public string ByDateDir { get { return Path.Combine(ArchiveDir, "by_date"); } }
        public string DigestsDir { get { return Path.Combine(NotesRoot, "digests"); } }
        public string MetaDir { get { return Path.Combine(NotesRoot, ".meta"); } }
        public string IndexPath { get { return Path.Combine(MetaDir, "index.json"); } }

        public NoteStore(string notesRoot)
        {
            NotesRoot = notesRoot;
            _notesRootPrefix = Path.GetFullPath(notesRoot).TrimEnd('\\') + "\\";
            EnsureFolders();
        }

        public void SetNotesRoot(string notesRoot)
        {
            NotesRoot = notesRoot;
            _notesRootPrefix = Path.GetFullPath(notesRoot).TrimEnd('\\') + "\\";
            lock (_cacheLock) { _itemCache.Clear(); }
            _cachedIndexMtimeUtc = DateTime.MinValue;
            _cachedIndexLen = -1;
            _cachedMetaMap = new Dictionary<string, IndexMetaEntry>(StringComparer.OrdinalIgnoreCase);
            EnsureFolders();
        }

        public void EnsureFolders()
        {
            Directory.CreateDirectory(InboxDir);
            Directory.CreateDirectory(ByCategoryDir);
            Directory.CreateDirectory(ByDateDir);
            Directory.CreateDirectory(DigestsDir);
            Directory.CreateDirectory(MetaDir);
        }

        public bool IsManagedPath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            try
            {
                string full = Path.GetFullPath(filePath).TrimEnd('\\') + "\\";
                string root = Path.GetFullPath(NotesRoot).TrimEnd('\\') + "\\";
                return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public string ResolveCanonicalIfDateLink(string fullPath)
        {
            try
            {
                string full = Path.GetFullPath(fullPath);
                string byDatePrefix = Path.GetFullPath(ByDateDir).TrimEnd('\\') + "\\";
                if (!full.StartsWith(byDatePrefix, StringComparison.OrdinalIgnoreCase)) return full;

                string rel = MakeRelativePath(NotesRoot, full);
                var metaMap = LoadIndexEntriesCached();
                foreach (var kv in metaMap)
                {
                    IndexMetaEntry m = kv.Value;
                    if (m != null && !string.IsNullOrEmpty(m.dateIndexRelPath))
                    {
                        string normLink = m.dateIndexRelPath.Replace('\\', '/');
                        if (string.Equals(normLink, rel, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(m.relPath))
                        {
                            string canonical = Path.Combine(NotesRoot, m.relPath.Replace('/', '\\'));
                            if (File.Exists(canonical)) return canonical;
                        }
                    }
                }
            }
            catch { }
            return fullPath;
        }

        public static bool IsDesktopPath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
                if (string.IsNullOrEmpty(dir)) return false;
                string desktop1 = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string desktop2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop");
                string desktop3 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Desktop");
                return string.Equals(dir, desktop1, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dir, desktop2, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dir, desktop3, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static bool LooksLikeNewDesktopTempTxt(string filePath)
        {
            if (!IsDesktopPath(filePath)) return false;
            string name = Path.GetFileNameWithoutExtension(filePath) ?? "";
            string lower = name.Trim().ToLowerInvariant();
            if (lower.StartsWith("新建") && lower.Contains("文本文档")) return true;
            if (lower.StartsWith("new text document")) return true;
            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (fi.Exists && fi.Length == 0) return true;
            }
            catch { }
            return false;
        }

        public string CreateNewInboxPath(string optionalSuffix)
        {
            EnsureFolders();
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
            string cleanSuffix = SanitizeFilenamePart(optionalSuffix, 16);
            string baseName = string.IsNullOrEmpty(cleanSuffix) ? stamp : (stamp + "_" + cleanSuffix);
            string candidate = Path.Combine(InboxDir, baseName + ".txt");
            int seq = 2;
            while (File.Exists(candidate))
            {
                candidate = Path.Combine(InboxDir, baseName + "_" + seq + ".txt");
                seq++;
            }
            return candidate;
        }

        public string AdoptExternalFile(string sourcePath, bool moveInsteadOfCopy)
        {
            EnsureFolders();
            string rawBase = Path.GetFileNameWithoutExtension(sourcePath) ?? "";
            string lower = rawBase.Trim().ToLowerInvariant();
            bool isGenericName = (lower.StartsWith("新建") && lower.Contains("文本文档"))
                              || lower.StartsWith("new text document");
            string suffix = isGenericName ? "" : rawBase;
            string destPath = CreateNewInboxPath(suffix);

            string content = ReadTextSmart(sourcePath);
            WriteUtf8NoBom(destPath, content);

            if (moveInsteadOfCopy && File.Exists(destPath))
            {
                try { SendFileToRecycleBin(sourcePath); }
                catch { }
            }
            return destPath;
        }

        public static string ReadTextSmart(string path)
        {
            if (!File.Exists(path)) return string.Empty;
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) return string.Empty;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            }
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch
            {
                try { return Encoding.GetEncoding(936).GetString(bytes); }
                catch { return Encoding.Default.GetString(bytes); }
            }
        }

        public static void WriteUtf8NoBom(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, content ?? string.Empty, Utf8NoBom);
        }

        public void DeleteNoteToRecycleBin(NoteItem item)
        {
            if (item == null) return;
            if (!string.IsNullOrEmpty(item.DateLinkFullPath) && File.Exists(item.DateLinkFullPath))
            {
                try
                {
                    File.Delete(item.DateLinkFullPath);
                    CleanupEmptyParentDirs(Path.GetDirectoryName(item.DateLinkFullPath), ByDateDir);
                }
                catch { }
            }
            if (File.Exists(item.FullPath))
            {
                SendFileToRecycleBin(item.FullPath);
                lock (_cacheLock) { _itemCache.Remove(item.FullPath); }
            }
        }

        private static void CleanupEmptyParentDirs(string dir, string stopAt)
        {
            try
            {
                string stopFull = Path.GetFullPath(stopAt).TrimEnd('\\');
                while (!string.IsNullOrEmpty(dir))
                {
                    string cur = Path.GetFullPath(dir).TrimEnd('\\');
                    if (string.Equals(cur, stopFull, StringComparison.OrdinalIgnoreCase)) break;
                    if (!Directory.Exists(cur)) break;
                    if (Directory.GetFileSystemEntries(cur).Length > 0) break;
                    Directory.Delete(cur);
                    dir = Path.GetDirectoryName(cur);
                }
            }
            catch { }
        }

        public string RenameNote(NoteItem item, string newBaseName)
        {
            string clean = SanitizeFilenamePart(newBaseName, 48);
            if (string.IsNullOrEmpty(clean)) throw new ArgumentException("文件名不能为空或仅包含非法字符。");
            string dir = Path.GetDirectoryName(item.FullPath);
            string ext = Path.GetExtension(item.FullPath);
            if (string.IsNullOrEmpty(ext)) ext = ".txt";
            string dest = Path.Combine(dir, clean + ext);
            if (string.Equals(dest, item.FullPath, StringComparison.OrdinalIgnoreCase)) return dest;
            if (File.Exists(dest)) throw new IOException("目标文件名已存在。");

            File.Move(item.FullPath, dest);
            lock (_cacheLock) { _itemCache.Remove(item.FullPath); }

            if (!string.IsNullOrEmpty(item.DateLinkFullPath) && File.Exists(item.DateLinkFullPath))
            {
                try
                {
                    string linkDir = Path.GetDirectoryName(item.DateLinkFullPath);
                    string shortTitle = StripLeadingDate(clean);
                    string newLinkName = SanitizeFilenamePart(item.Category + "_" + shortTitle, 56) + ext;
                    string newLinkPath = Path.Combine(linkDir, newLinkName);
                    if (!string.Equals(newLinkPath, item.DateLinkFullPath, StringComparison.OrdinalIgnoreCase) && !File.Exists(newLinkPath))
                    {
                        if (CreateHardLinkW(newLinkPath, dest, IntPtr.Zero))
                        {
                            File.Delete(item.DateLinkFullPath);
                        }
                    }
                }
                catch { }
            }

            return dest;
        }

        /// <summary>
        /// Ultra-fast O(1) incremental upsert after saving a single managed note (avoids full 500-file disk rescan).
        /// </summary>
        public NoteItem UpsertSingleManagedNote(string fullPath, string bodyText)
        {
            string relPath = MakeRelativePath(NotesRoot, fullPath);
            string bucket = "inbox";
            string category = "待归档";

            string normRel = relPath.Replace('\\', '/');
            if (normRel.StartsWith("archive/by_category/", StringComparison.OrdinalIgnoreCase))
            {
                bucket = "archive";
                string rest = normRel.Substring("archive/by_category/".Length);
                int slash = rest.IndexOf('/');
                category = slash > 0 ? rest.Substring(0, slash) : "已归档";
            }
            else if (normRel.StartsWith("archive/", StringComparison.OrdinalIgnoreCase))
            {
                bucket = "archive";
                string rest = normRel.Substring("archive/".Length);
                int slash = rest.IndexOf('/');
                category = slash > 0 ? rest.Substring(0, slash) : "已归档";
            }
            else if (normRel.StartsWith("digests/", StringComparison.OrdinalIgnoreCase))
            {
                bucket = "digests";
                category = "每日总结";
            }

            var metaMap = LoadIndexEntriesCached();
            IndexMetaEntry meta;
            metaMap.TryGetValue(normRel, out meta);

            DateTime now = DateTime.Now;
            DateTime nowUtc = DateTime.UtcNow;
            long byteLen = Utf8NoBom.GetByteCount(bodyText ?? string.Empty);

            NoteItem item = BuildNoteItemFromText(fullPath, normRel, bucket, category, bodyText ?? string.Empty, now, meta);
            lock (_cacheLock)
            {
                _itemCache[fullPath] = new CachedNoteRecord
                {
                    LastWriteUtc = nowUtc,
                    Length = byteLen,
                    MetaSig = ComputeMetaSig(meta),
                    Item = item
                };
            }
            return item;
        }

        private Dictionary<string, IndexMetaEntry> LoadIndexEntriesCached()
        {
            if (!File.Exists(IndexPath))
            {
                if (_cachedMetaMap.Count > 0)
                {
                    _cachedMetaMap = new Dictionary<string, IndexMetaEntry>(StringComparer.OrdinalIgnoreCase);
                    _cachedIndexMtimeUtc = DateTime.MinValue;
                    _cachedIndexLen = -1;
                }
                return _cachedMetaMap;
            }

            try
            {
                FileInfo fi = new FileInfo(IndexPath);
                if (fi.LastWriteTimeUtc == _cachedIndexMtimeUtc && fi.Length == _cachedIndexLen)
                {
                    return _cachedMetaMap;
                }

                string json = File.ReadAllText(IndexPath, Encoding.UTF8);
                Dictionary<string, object> root = MiniJson.ParseObject(json);
                var dict = new Dictionary<string, IndexMetaEntry>(StringComparer.OrdinalIgnoreCase);
                object entriesObj;
                if (root != null && root.TryGetValue("entries", out entriesObj))
                {
                    var entries = entriesObj as Dictionary<string, object>;
                    if (entries != null)
                    {
                        foreach (var kv in entries)
                        {
                            var em = kv.Value as Dictionary<string, object>;
                            if (em == null) continue;
                            IndexMetaEntry entry = new IndexMetaEntry
                            {
                                relPath = MiniJson.GetString(em, "relPath", kv.Key),
                                dateIndexRelPath = MiniJson.GetString(em, "dateIndexRelPath", ""),
                                category = MiniJson.GetString(em, "category", ""),
                                title = MiniJson.GetString(em, "title", ""),
                                summary = MiniJson.GetString(em, "summary", ""),
                                tags = MiniJson.GetStringList(em, "tags"),
                                noteDate = MiniJson.GetString(em, "noteDate", "")
                            };
                            dict[kv.Key.Replace('\\', '/')] = entry;
                        }
                    }
                }
                _cachedMetaMap = dict;
                _cachedIndexMtimeUtc = fi.LastWriteTimeUtc;
                _cachedIndexLen = fi.Length;
            }
            catch { }
            return _cachedMetaMap;
        }

        public List<NoteItem> ScanAll()
        {
            EnsureFolders();
            var metaMap = LoadIndexEntriesCached();
            var candidates = new List<ScanCandidate>(128);

            CollectCandidates(InboxDir, "inbox", "待归档", "*.txt", candidates);

            if (Directory.Exists(ByCategoryDir))
            {
                string[] catDirs = Directory.GetDirectories(ByCategoryDir);
                for (int i = 0; i < catDirs.Length; i++)
                {
                    CollectCandidates(catDirs[i], "archive", Path.GetFileName(catDirs[i]), "*.txt", candidates);
                }
            }

            if (Directory.Exists(ArchiveDir))
            {
                string[] topDirs = Directory.GetDirectories(ArchiveDir);
                for (int i = 0; i < topDirs.Length; i++)
                {
                    string name = Path.GetFileName(topDirs[i]);
                    if (string.Equals(name, "by_category", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "by_date", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    CollectCandidates(topDirs[i], "archive", name, "*.txt", candidates);
                }
            }

            CollectCandidates(DigestsDir, "digests", "每日总结", "*.md", candidates);
            CollectCandidates(DigestsDir, "digests", "每日总结", "*.txt", candidates);

            int count = candidates.Count;
            var list = new List<NoteItem>(count);

            lock (_cacheLock)
            {
                for (int i = 0; i < count; i++)
                {
                    NoteItem item = LoadOrReuseCandidate(candidates[i], metaMap);
                    if (item != null) list.Add(item);
                }
            }

            list.Sort(delegate(NoteItem a, NoteItem b)
            {
                return b.ModifiedAt.CompareTo(a.ModifiedAt);
            });
            return list;
        }

        private static void CollectCandidates(string dir, string bucket, string category, string pattern, List<ScanCandidate> target)
        {
            if (!Directory.Exists(dir)) return;
            try
            {
                DirectoryInfo di = new DirectoryInfo(dir);
                FileInfo[] files = di.GetFiles(pattern, SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    target.Add(new ScanCandidate { Info = files[i], Bucket = bucket, Category = category });
                }
            }
            catch { }
        }

        private NoteItem LoadOrReuseCandidate(ScanCandidate cand, Dictionary<string, IndexMetaEntry> metaMap)
        {
            try
            {
                FileInfo fi = cand.Info;
                string fullPath = fi.FullName;
                string relPath = MakeRelativePath(NotesRoot, fullPath);

                IndexMetaEntry meta;
                metaMap.TryGetValue(relPath, out meta);
                string metaSig = ComputeMetaSig(meta);

                CachedNoteRecord rec;
                if (_itemCache.TryGetValue(fullPath, out rec))
                {
                    if (rec.LastWriteUtc == fi.LastWriteTimeUtc
                        && rec.Length == fi.Length
                        && string.Equals(rec.MetaSig, metaSig, StringComparison.Ordinal))
                    {
                        return rec.Item;
                    }
                }

                string text = ReadTextSmart(fullPath);
                NoteItem item = BuildNoteItemFromText(fullPath, relPath, cand.Bucket, cand.Category, text, fi.LastWriteTime, meta);
                _itemCache[fullPath] = new CachedNoteRecord
                {
                    LastWriteUtc = fi.LastWriteTimeUtc,
                    Length = fi.Length,
                    MetaSig = metaSig,
                    Item = item
                };
                return item;
            }
            catch
            {
                return null;
            }
        }

        private NoteItem BuildNoteItemFromText(
            string fullPath,
            string relPath,
            string bucket,
            string category,
            string text,
            DateTime modifiedAt,
            IndexMetaEntry meta)
        {
            string fileName = Path.GetFileName(fullPath);
            string baseName = Path.GetFileNameWithoutExtension(fullPath);
            string preview = ExtractPreviewLine(text);

            string displayTitle = (meta != null && !string.IsNullOrWhiteSpace(meta.title))
                ? meta.title
                : StripLeadingDate(baseName);

            string noteDate = (meta != null && !string.IsNullOrWhiteSpace(meta.noteDate))
                ? meta.noteDate
                : ExtractDateFromNameOrMtime(baseName, modifiedAt);

            string dateLinkFull = null;
            if (meta != null && !string.IsNullOrWhiteSpace(meta.dateIndexRelPath))
            {
                dateLinkFull = Path.Combine(NotesRoot, meta.dateIndexRelPath.Replace('/', '\\'));
            }

            string summary = (meta != null && !string.IsNullOrWhiteSpace(meta.summary))
                ? meta.summary
                : preview;

            List<string> tags = (meta != null && meta.tags != null)
                ? new List<string>(meta.tags)
                : new List<string>();

            NoteItem item = new NoteItem
            {
                FullPath = fullPath,
                RelPath = relPath,
                DateLinkFullPath = dateLinkFull,
                FileName = fileName,
                DisplayTitle = displayTitle,
                Category = category,
                NoteDate = noteDate,
                Bucket = bucket,
                Summary = summary,
                Tags = tags,
                ModifiedAt = modifiedAt,
                CharCount = text.Length,
                PreviewLine = preview,
                BodyText = text,
                PinyinTitle = PinyinHelper.GetInitials(displayTitle + " " + baseName),
                PinyinCategory = PinyinHelper.GetInitials(category)
            };
            item.RebuildSearchFields();
            return item;
        }

        private static string ComputeMetaSig(IndexMetaEntry m)
        {
            if (m == null) return string.Empty;
            return (m.title ?? "") + "|" + (m.summary ?? "") + "|" + (m.noteDate ?? "") + "|" + (m.dateIndexRelPath ?? "");
        }

        public static string ExtractPreviewLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "(空文档)";
            int len = text.Length;
            int i = 0;
            while (i < len)
            {
                while (i < len && (text[i] == ' ' || text[i] == '\t' || text[i] == '\r' || text[i] == '\n')) i++;
                if (i >= len) break;
                int start = i;
                while (i < len && text[i] != '\r' && text[i] != '\n') i++;
                int end = i;
                while (end > start && (text[end - 1] == ' ' || text[end - 1] == '\t')) end--;
                if (end > start)
                {
                    int lineLen = end - start;
                    return lineLen > 68 ? text.Substring(start, 68) + "…" : text.Substring(start, lineLen);
                }
            }
            return "(空文档)";
        }

        private static string ExtractDateFromNameOrMtime(string baseName, DateTime fallback)
        {
            if (!string.IsNullOrEmpty(baseName) && baseName.Length >= 10)
            {
                int limit = baseName.Length - 10;
                for (int i = 0; i <= limit; i++)
                {
                    if (IsDigit(baseName[i]) && IsDigit(baseName[i + 1]) && IsDigit(baseName[i + 2]) && IsDigit(baseName[i + 3])
                        && baseName[i + 4] == '-'
                        && IsDigit(baseName[i + 5]) && IsDigit(baseName[i + 6])
                        && baseName[i + 7] == '-'
                        && IsDigit(baseName[i + 8]) && IsDigit(baseName[i + 9]))
                    {
                        return baseName.Substring(i, 10);
                    }
                }
            }
            return fallback.ToString("yyyy-MM-dd");
        }

        private static bool IsDigit(char c)
        {
            return c >= '0' && c <= '9';
        }

        private static string StripLeadingDate(string baseName)
        {
            if (!string.IsNullOrEmpty(baseName) && baseName.Length > 11 && baseName[4] == '-' && baseName[7] == '-' && baseName[10] == '_')
            {
                return baseName.Substring(11);
            }
            return baseName;
        }

        private string MakeRelativePath(string root, string full)
        {
            string prefix = _notesRootPrefix;
            if (!string.IsNullOrEmpty(prefix) && full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return full.Substring(prefix.Length).Replace('\\', '/');
            }
            string r = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            string f = Path.GetFullPath(full);
            if (f.StartsWith(r, StringComparison.OrdinalIgnoreCase))
            {
                return f.Substring(r.Length).Replace('\\', '/');
            }
            return f.Replace('\\', '/');
        }

        public static string SanitizeFilenamePart(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsControl(c) || Array.IndexOf(invalid, c) >= 0) continue;
                sb.Append(c);
            }
            string res = sb.ToString().Trim().Trim('.');
            if (res.Length > maxLen) res = res.Substring(0, maxLen).Trim();
            return res;
        }
    }
}
