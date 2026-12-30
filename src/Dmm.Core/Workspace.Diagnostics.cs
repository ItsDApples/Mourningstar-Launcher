using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private (string Path, string Distro)? FindLatestConsoleLog()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var candidates = new[]
        {
            (Distro: "Steam", Dir: Path.Combine(appData, "Fatshark", "Darktide", "console_logs")),
            (Distro: "Xbox / Game Pass", Dir: Path.Combine(appData, "Fatshark", "MicrosoftStore", "Darktide", "console_logs")),
        };
        string? best = null; string distro = "";
        foreach (var c in candidates)
        {
            if (!Directory.Exists(c.Dir)) continue;
            try
            {
                var latest = new DirectoryInfo(c.Dir).EnumerateFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (latest != null && (best == null || latest.LastWriteTimeUtc > File.GetLastWriteTimeUtc(best))) { best = latest.FullName; distro = c.Distro; }
            }
            catch { }
        }
        return best == null ? null : (best, distro);
    }

    private static List<string> ReadLogText(string path)
    {
        var list = new List<string>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8, true);
        string? line;
        while ((line = sr.ReadLine()) != null) list.Add(line);
        return list;
    }

    private static readonly Regex ModNameInError = new(@"\[MOD\]\[([^\]]+)\]|\[Mod\]\s*\[?([^\]\s]+)\]?|Error[^\r\n]*?\bmod\s+['""]?([A-Za-z0-9_\- ]+?)['""]?\s*(?:[:.(]|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public object AnalyzeLogs(int maxBlocks = 12)
    {
        var found = FindLatestConsoleLog();
        if (found == null) return new { found = false, distro = "", path = "", total = 0, errors = 0, warnings = 0, modErrors = Array.Empty<object>(), crashBlocks = Array.Empty<object>(), engineSwallowed = 0 };
        string content;
        try
        {
            using var fs = new FileStream(found.Value.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8, true);
            content = sr.ReadToEnd();
        }
        catch (Exception ex) { return new { found = false, distro = found.Value.Distro, path = found.Value.Path, error = ex.Message, total = 0, errors = 0, warnings = 0, modErrors = Array.Empty<object>(), crashBlocks = Array.Empty<object>(), engineSwallowed = 0 }; }
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var errors = 0; var warnings = 0; var swallowed = 0;
        var modStats = new Dictionary<string, (int Count, string Last)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            var lv = ClassifyLogLine(l);
            if (lv == "error") errors++; else if (lv == "warn") warnings++;
            if (Regex.IsMatch(l, @"(?i)(error[^\r\n]{0,80}(suppressed|swallowed|ignored))|crash.?fix", RegexOptions.IgnoreCase)) swallowed++;
            if (!Regex.IsMatch(l, @"(?i)error|exception|traceback|attempt to|stack trace|hook failed|\[MOD\]")) continue;
            var m = ModNameInError.Match(l);
            if (!m.Success) continue;
            var name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
            name = name.Trim().TrimEnd('.', ':', ',');
            if (name.Length == 0 || name.Length > 80) continue;
            modStats.TryGetValue(name, out var st);
            modStats[name] = (st.Count + 1, l.Trim());
        }
        var modErrors = modStats.Select(kv => new { mod = kv.Key, count = kv.Value.Count, lastLine = kv.Value.Last }).OrderByDescending(x => x.count).ThenBy(x => x.mod).Cast<object>().ToList();

        var blocks = new List<object>();
        // Crashify 软异常块：<<crashify-exception>> ... <</crashify-exception>>
        foreach (Match m in Regex.Matches(content, @"<<crashify-exception>>(.*?)<</crashify-exception>>", RegexOptions.Singleline))
        {
            if (blocks.Count >= maxBlocks) break;
            var text = m.Groups[1].Value.Trim();
            var lineNo = content.Take(m.Index).Count(ch => ch == '\n') + 1;
            var first = text.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "crashify-exception";
            blocks.Add(new { line = lineNo, kind = "crashify", summary = first.Length > 180 ? first[..180] : first, text = text.Length > 4000 ? text[..4000] : text });
        }
        // 原生致命崩溃/未处理异常：从触发行向后收 12 行上下文
        var nativePattern = new Regex(@"(?i)(fatal exception|====\s*crash|unhandled exception|application crashed|fatal error)", RegexOptions.IgnoreCase);
        for (var i = 0; i < lines.Length; i++)
        {
            if (blocks.Count >= maxBlocks) break;
            if (!nativePattern.IsMatch(lines[i])) continue;
            if (i > 0 && nativePattern.IsMatch(lines[i - 1])) continue;
            var start = Math.Max(0, i - 2);
            var end = Math.Min(lines.Length, i + 13);
            var text = string.Join("\n", lines[start..end]).Trim();
            blocks.Add(new { line = i + 1, kind = "native", summary = lines[i].Trim().Length > 180 ? lines[i].Trim()[..180] : lines[i].Trim(), text });
            i = end - 1;
        }
        return new
        {
            found = true, distro = found.Value.Distro, path = found.Value.Path, total = lines.Length, errors, warnings,
            modErrors, crashBlocks = blocks, engineSwallowed = swallowed,
        };
    }

    public object ExportDiagnostics()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Paths.ExportsDir);
            var name = $"DMM_diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.zip";
            var path = Path.Combine(Paths.ExportsDir, name);
            var analysis = AnalyzeLogs();
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                void AddText(string entryName, string text)
                {
                    var e = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                    using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                    w.Write(text);
                }
                AddText("diagnostics.json", JsonDefaults.ToJson(analysis));
                AddText("status.json", JsonDefaults.ToJson(Status()));
                AddText("mods.json", JsonDefaults.ToJson(ScanMods()));
                AddText("load_order.txt", RawLoadOrder());
                AddText("system.txt", $"App: {Constants.AppName} v{Constants.Version}\nEngine: {Constants.Engine}\nOS: {Environment.OSVersion}\nRuntime: {Environment.Version}\nArch: {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}\nTime: {IsoNow()}\nGameDir: {GameDir}\nDataDir: {Paths.DataDir}\n");
                AddText("backups.txt", string.Join("\n", GetBackups().Select(b => $"{b.Id}\t{b.Type}\t{b.Created}\t{b.SizeBytes}\t{b.ModCount}")));
                var found = FindLatestConsoleLog();
                if (found != null && File.Exists(found.Value.Path))
                {
                    try { zip.CreateEntryFromFile(found.Value.Path, "console_log.txt", CompressionLevel.Optimal); } catch { }
                }
            }
            return new { ok = true, path, name, sizeBytes = new FileInfo(path).Length, message = $"诊断包已导出：{path}" };
        }
    }
}
