using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace NeonTxt
{
    public class ArchivedItemInfo
    {
        public string file { get; set; }
        public string category { get; set; }
        public string title { get; set; }
        public string summary { get; set; }
        public string noteDate { get; set; }
        public string relDest { get; set; }
        public string destPath { get; set; }
        public string dateIndexRelPath { get; set; }
        public bool hardLinked { get; set; }
    }

    public class ArchiveRunResult
    {
        public bool ok { get; set; }
        public string status { get; set; }
        public string message { get; set; }
        public string error { get; set; }
        public string model { get; set; }
        public int movedCount { get; set; }
        public int skippedCount { get; set; }
        public string digestPath { get; set; }
        public double durationSeconds { get; set; }
        public int totalTokens { get; set; }
        public List<ArchivedItemInfo> moved { get; set; }

        public ArchiveRunResult()
        {
            moved = new List<ArchivedItemInfo>();
        }
    }

    public static class ArchiveRunner
    {
        public static string FindScriptPath()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(exeDir, "scripts", "classify_inbox.mjs");
        }

        public static string ResolveNodeExe()
        {
            string fromPath = SearchPathForExecutable("node.exe");
            if (!string.IsNullOrEmpty(fromPath)) return fromPath;

            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pfNode = Path.Combine(pf, "nodejs", "node.exe");
            if (File.Exists(pfNode)) return pfNode;

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            try
            {
                string progDir = Path.Combine(localAppData, "Programs");
                if (Directory.Exists(progDir))
                {
                    string[] dirs = Directory.GetDirectories(progDir, "node*");
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string cand = Path.Combine(dirs[i], "node.exe");
                        if (File.Exists(cand)) return cand;
                    }
                }
            }
            catch { }

            return "node";
        }

        public static string ResolveAgyExe()
        {
            string fromPath = SearchPathForExecutable("agy.exe");
            if (!string.IsNullOrEmpty(fromPath)) return fromPath;

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string cand = Path.Combine(localAppData, "agy", "bin", "agy.exe");
            if (File.Exists(cand)) return cand;
            return "agy";
        }

        private static string SearchPathForExecutable(string exeName)
        {
            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] parts = envPath.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string dir = parts[i].Trim().Trim('"');
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    string cand = Path.Combine(dir, exeName);
                    if (File.Exists(cand)) return cand;
                }
                catch { }
            }
            return null;
        }

        private static ArchiveRunResult ParseResultJson(string json)
        {
            Dictionary<string, object> map = MiniJson.ParseObject(json);
            if (map == null) return null;

            ArchiveRunResult res = new ArchiveRunResult
            {
                ok = MiniJson.GetBool(map, "ok", false),
                status = MiniJson.GetString(map, "status", ""),
                message = MiniJson.GetString(map, "message", ""),
                error = MiniJson.GetString(map, "error", ""),
                model = MiniJson.GetString(map, "model", ""),
                movedCount = MiniJson.GetInt(map, "movedCount", 0),
                skippedCount = MiniJson.GetInt(map, "skippedCount", 0),
                digestPath = MiniJson.GetString(map, "digestPath", ""),
                durationSeconds = MiniJson.GetDouble(map, "durationSeconds", 0),
                totalTokens = MiniJson.GetInt(map, "totalTokens", 0)
            };

            object movedObj;
            if (map.TryGetValue("moved", out movedObj))
            {
                List<object> list = movedObj as List<object>;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var itemMap = list[i] as Dictionary<string, object>;
                        if (itemMap == null) continue;
                        res.moved.Add(new ArchivedItemInfo
                        {
                            file = MiniJson.GetString(itemMap, "file", ""),
                            category = MiniJson.GetString(itemMap, "category", ""),
                            title = MiniJson.GetString(itemMap, "title", ""),
                            summary = MiniJson.GetString(itemMap, "summary", ""),
                            noteDate = MiniJson.GetString(itemMap, "noteDate", ""),
                            relDest = MiniJson.GetString(itemMap, "relDest", ""),
                            destPath = MiniJson.GetString(itemMap, "destPath", ""),
                            dateIndexRelPath = MiniJson.GetString(itemMap, "dateIndexRelPath", ""),
                            hardLinked = MiniJson.GetBool(itemMap, "hardLinked", false)
                        });
                    }
                }
            }
            return res;
        }

        public static Task<ArchiveRunResult> RunAsync(string notesRoot, string model, List<string> selectedFiles)
        {
            return Task.Run(delegate
            {
                string scriptPath = FindScriptPath();
                if (!File.Exists(scriptPath))
                {
                    return new ArchiveRunResult
                    {
                        ok = false,
                        status = "error",
                        error = "未找到归档脚本：" + scriptPath
                    };
                }

                string nodeExe = ResolveNodeExe();
                string agyExe = ResolveAgyExe();

                StringBuilder args = new StringBuilder();
                args.Append("\"").Append(scriptPath).Append("\"");
                args.Append(" --notes-root \"").Append(notesRoot.TrimEnd('\\')).Append("\"");
                args.Append(" --model \"").Append(model).Append("\"");
                args.Append(" --source manual");
                args.Append(" --agy \"").Append(agyExe).Append("\"");
                if (selectedFiles != null && selectedFiles.Count > 0)
                {
                    args.Append(" --files \"").Append(string.Join(",", selectedFiles.ToArray())).Append("\"");
                }

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = nodeExe,
                    Arguments = args.ToString(),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                try
                {
                    using (Process proc = new Process())
                    {
                        proc.StartInfo = psi;
                        proc.Start();

                        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
                        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

                        if (!proc.WaitForExit(210000))
                        {
                            try { proc.Kill(); } catch { }
                            return new ArchiveRunResult
                            {
                                ok = false,
                                status = "timeout",
                                error = "调用 Antigravity 超时（超过 210 秒），请稍后重试。"
                            };
                        }

                        string stdout = stdoutTask.Result ?? "";
                        string stderr = stderrTask.Result ?? "";

                        if (!string.IsNullOrWhiteSpace(stdout))
                        {
                            try
                            {
                                ArchiveRunResult parsed = ParseResultJson(stdout.Trim());
                                if (parsed != null) return parsed;
                            }
                            catch { }
                        }

                        return new ArchiveRunResult
                        {
                            ok = false,
                            status = "error",
                            error = string.Format("脚本退出码 {0}。{1}", proc.ExitCode, (stderr + " " + stdout).Trim())
                        };
                    }
                }
                catch (Exception ex)
                {
                    return new ArchiveRunResult
                    {
                        ok = false,
                        status = "error",
                        error = "启动归档进程失败（请确认已安装 Node.js 与 agy CLI）：" + ex.Message
                    };
                }
            });
        }
    }
}
