using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.VisualBasic.FileIO;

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
        public string NoteDate { get; set; } // YYYY-MM-DD
        public string Bucket { get; set; } // "inbox", "archive", "digests"
        public string Summary { get; set; }
        public List<string> Tags { get; set; }
        public DateTime ModifiedAt { get; set; }
        public int CharCount { get; set; }
        public string PreviewLine { get; set; }
        public string BodyText { get; set; }
        public string PinyinTitle { get; set; }
        public string PinyinCategory { get; set; }

        public NoteItem()
        {
            Tags = new List<string>();
        }
    }

    public class IndexMetaEntry
    {
        public string relPath { get; set; }
        public string dateIndexRelPath { get; set; }
        public bool hardLinked { get; set; }
        public string category { get; set; }
        public string title { get; set; }
        public string summary { get; set; }
        public List<string> tags { get; set; }
        public string originalFile { get; set; }
        public string noteDate { get; set; }
        public string archivedAt { get; set; }
    }

    public class IndexFileModel
    {
        public int version { get; set; }
        public string updatedAt { get; set; }
        public Dictionary<string, IndexMetaEntry> entries { get; set; }
    }

    public class NoteStore
    {
        private static readonly Regex DatePattern = new Regex(@"(\d{4}-\d{2}-\d{2})", RegexOptions.Compiled);
        private readonly Dictionary<string, CachedBody> _bodyCache = new Dictionary<string, CachedBody>(StringComparer.OrdinalIgnoreCase);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

        private class CachedBody
        {
            public DateTime LastWriteUtc;
            public long Length;
            public string Text;
            public string PreviewLine;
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
            EnsureFolders();
        }

        public void SetNotesRoot(string notesRoot)
        {
            NotesRoot = notesRoot;
            _bodyCache.Clear();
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
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// If user double-clicked a hard-linked file under archive/by_date/...,
        /// resolve it to its single canonical path under archive/by_category/...
        /// so the sidebar selects the single unified entry cleanly.
        /// </summary>
        public string ResolveCanonicalIfDateLink(string fullPath)
        {
            try
            {
                string full = Path.GetFullPath(fullPath);
                string byDatePrefix = Path.GetFullPath(ByDateDir).TrimEnd('\\') + "\\";
                if (!full.StartsWith(byDatePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return full;
                }
                string rel = MakeRelativePath(NotesRoot, full);
                var metaMap = LoadIndexEntries();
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
            catch
            {
                return false;
            }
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
                try
                {
                    FileSystem.DeleteFile(sourcePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                }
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
                UTF8Encoding strictUtf8 = new UTF8Encoding(false, true);
                return strictUtf8.GetString(bytes);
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
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, content ?? string.Empty, new UTF8Encoding(false));
        }

        public void DeleteNoteToRecycleBin(NoteItem item)
        {
            if (item == null) return;
            // Remove date hard link first so Recycle Bin cleanly receives the single file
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
                FileSystem.DeleteFile(item.FullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                _bodyCache.Remove(item.FullPath);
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
            _bodyCache.Remove(item.FullPath);

            // Sync date hard link if it existed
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

        private Dictionary<string, IndexMetaEntry> LoadIndexEntries()
        {
            var dict = new Dictionary<string, IndexMetaEntry>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(IndexPath)) return dict;
            try
            {
                string json = File.ReadAllText(IndexPath, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 32 * 1024 * 1024;
                IndexFileModel model = ser.Deserialize<IndexFileModel>(json);
                if (model != null && model.entries != null)
                {
                    foreach (var kv in model.entries)
                    {
                        dict[kv.Key.Replace('\\', '/')] = kv.Value;
                    }
                }
            }
            catch { }
            return dict;
        }

        public List<NoteItem> ScanAll()
        {
            EnsureFolders();
            var metaMap = LoadIndexEntries();
            var list = new List<NoteItem>();

            // 1. Inbox
            ScanDirectory(InboxDir, "inbox", "待归档", "*.txt", metaMap, list);

            // 2. Canonical archived files under archive/by_category/<cat>/*.txt
            if (Directory.Exists(ByCategoryDir))
            {
                string[] catDirs = Directory.GetDirectories(ByCategoryDir);
                for (int i = 0; i < catDirs.Length; i++)
                {
                    string catName = Path.GetFileName(catDirs[i]);
                    ScanDirectory(catDirs[i], "archive", catName, "*.txt", metaMap, list);
                }
            }

            // 2b. Backward compatibility for any legacy archive/<cat>/*.txt (strictly skip by_category and by_date!)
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
                    ScanDirectory(topDirs[i], "archive", name, "*.txt", metaMap, list);
                }
            }

            // 3. Digests
            ScanDirectory(DigestsDir, "digests", "每日总结", "*.md", metaMap, list);
            ScanDirectory(DigestsDir, "digests", "每日总结", "*.txt", metaMap, list);

            list.Sort(delegate(NoteItem a, NoteItem b)
            {
                return b.ModifiedAt.CompareTo(a.ModifiedAt);
            });
            return list;
        }

        private void ScanDirectory(
            string dir,
            string bucket,
            string category,
            string pattern,
            Dictionary<string, IndexMetaEntry> metaMap,
            List<NoteItem> target)
        {
            if (!Directory.Exists(dir)) return;
            string[] files;
            try
            {
                files = Directory.GetFiles(dir, pattern, System.IO.SearchOption.TopDirectoryOnly);
            }
            catch { return; }

            for (int i = 0; i < files.Length; i++)
            {
                string filePath = files[i];
                try
                {
                    FileInfo fi = new FileInfo(filePath);
                    if (!fi.Exists) continue;

                    string relPath = MakeRelativePath(NotesRoot, filePath);
                    CachedBody cached = LoadBodyCached(fi);

                    IndexMetaEntry meta;
                    metaMap.TryGetValue(relPath, out meta);

                    string baseName = Path.GetFileNameWithoutExtension(filePath);
                    string displayTitle = (meta != null && !string.IsNullOrWhiteSpace(meta.title))
                        ? meta.title
                        : StripLeadingDate(baseName);

                    string noteDate = (meta != null && !string.IsNullOrWhiteSpace(meta.noteDate))
                        ? meta.noteDate
                        : ExtractDateFromNameOrMtime(baseName, fi.LastWriteTime);

                    string dateLinkFull = null;
                    if (meta != null && !string.IsNullOrWhiteSpace(meta.dateIndexRelPath))
                    {
                        dateLinkFull = Path.Combine(NotesRoot, meta.dateIndexRelPath.Replace('/', '\\'));
                    }

                    string summary = (meta != null && !string.IsNullOrWhiteSpace(meta.summary))
                        ? meta.summary
                        : cached.PreviewLine;

                    List<string> tags = (meta != null && meta.tags != null)
                        ? new List<string>(meta.tags)
                        : new List<string>();

                    NoteItem item = new NoteItem
                    {
                        FullPath = filePath,
                        RelPath = relPath,
                        DateLinkFullPath = dateLinkFull,
                        FileName = fi.Name,
                        DisplayTitle = displayTitle,
                        Category = category,
                        NoteDate = noteDate,
                        Bucket = bucket,
                        Summary = summary,
                        Tags = tags,
                        ModifiedAt = fi.LastWriteTime,
                        CharCount = cached.Text.Length,
                        PreviewLine = cached.PreviewLine,
                        BodyText = cached.Text,
                        PinyinTitle = PinyinHelper.GetInitials(displayTitle + " " + baseName),
                        PinyinCategory = PinyinHelper.GetInitials(category)
                    };
                    target.Add(item);
                }
                catch { }
            }
        }

        private CachedBody LoadBodyCached(FileInfo fi)
        {
            CachedBody entry;
            if (_bodyCache.TryGetValue(fi.FullName, out entry))
            {
                if (entry.LastWriteUtc == fi.LastWriteTimeUtc && entry.Length == fi.Length)
                {
                    return entry;
                }
            }
            string text = ReadTextSmart(fi.FullName);
            string preview = ExtractPreviewLine(text);
            entry = new CachedBody
            {
                LastWriteUtc = fi.LastWriteTimeUtc,
                Length = fi.Length,
                Text = text,
                PreviewLine = preview
            };
            _bodyCache[fi.FullName] = entry;
            return entry;
        }

        public static string ExtractPreviewLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "(空文档)";
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length > 0)
                {
                    return line.Length > 68 ? line.Substring(0, 68) + "…" : line;
                }
            }
            return "(空文档)";
        }

        private static string ExtractDateFromNameOrMtime(string baseName, DateTime fallback)
        {
            Match m = DatePattern.Match(baseName ?? "");
            if (m.Success) return m.Groups[1].Value;
            return fallback.ToString("yyyy-MM-dd");
        }

        private static string StripLeadingDate(string baseName)
        {
            if (!string.IsNullOrEmpty(baseName) && baseName.Length > 11 && baseName[4] == '-' && baseName[7] == '-' && baseName[10] == '_')
            {
                return baseName.Substring(11);
            }
            return baseName;
        }

        private static string MakeRelativePath(string root, string full)
        {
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
            StringBuilder sb = new StringBuilder();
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
