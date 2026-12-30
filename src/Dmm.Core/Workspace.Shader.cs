using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private string ResolveFatsharkDataDir(out string distro)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var steam = Path.Combine(appData, "Fatshark", "Darktide");
        var store = Path.Combine(appData, "MicrosoftStore", "Darktide");
        var found = FindLatestConsoleLog();
        if (found != null)
        {
            distro = found.Value.Distro;
            return Path.GetDirectoryName(Path.GetDirectoryName(found.Value.Path)!) ?? steam;
        }
        if (Directory.Exists(Path.Combine(store, "console_logs")) && !Directory.Exists(Path.Combine(steam, "console_logs"))) { distro = "Xbox / Game Pass"; return store; }
        distro = "Steam";
        return steam;
    }

    private (string Builder, string Input, string Output, string Distro) ShaderPaths()
    {
        var dir = GameDir ?? "";
        var builder = Path.Combine(dir, "shader_cache", "darktide_shader_cache_builder.exe");
        var input = Path.Combine(dir, "shader_cache", "bundled_shader_cache.hans");
        var dataDir = ResolveFatsharkDataDir(out var distro);
        return (builder, input, Path.Combine(dataDir, "shader_cache.hans"), distro);
    }

    public object GetShaderStatus()
    {
        var p = ShaderPaths();
        static object Stat(string path)
        {
            var fi = new FileInfo(path);
            return new { path, exists = fi.Exists, size = fi.Exists ? fi.Length : 0, mtime = fi.Exists ? new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeSeconds() : 0 };
        }
        return new { ready = File.Exists(p.Builder) && File.Exists(p.Input), distro = p.Distro, builder = Stat(p.Builder), input = Stat(p.Input), output = Stat(p.Output) };
    }

    /// <summary>预览/测试用：不真正执行构建器，只报告是否具备运行条件。</summary>
    public object BuildShaderCache(int timeoutSeconds = 180, int deviceIndex = 0, bool dryRun = false)
    {
        var p = ShaderPaths();
        var sw = Stopwatch.StartNew();
        if (!File.Exists(p.Builder)) return new { ok = false, kind = "no_builder", error = "找不到 darktide_shader_cache_builder.exe", seconds = 0.0, outputPath = p.Output };
        if (!File.Exists(p.Input)) return new { ok = false, kind = "no_input", error = "找不到 bundled_shader_cache.hans", seconds = 0.0, outputPath = p.Output };
        if (dryRun) return new { ok = true, kind = "dry_run", error = "", seconds = 0.0, adapter = "", cacheValid = false, compressed = (object?)null, outputPath = p.Output, outputSize = File.Exists(p.Output) ? new FileInfo(p.Output).Length : 0 };
        var before = File.Exists(p.Output) ? new FileInfo(p.Output).Length : 0;
        try
        {
            var psi = new ProcessStartInfo(p.Builder)
            {
                WorkingDirectory = Path.GetDirectoryName(p.Builder)!, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add("-i"); psi.ArgumentList.Add(p.Input);
            psi.ArgumentList.Add("-o"); psi.ArgumentList.Add(p.Output);
            psi.ArgumentList.Add("-device-index"); psi.ArgumentList.Add(deviceIndex.ToString());
            Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
            using var proc = Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(timeoutSeconds * 1000))
            {
                try { proc.Kill(true); } catch { }
                return new { ok = false, kind = "timeout", error = $"着色器缓存构建超时（{timeoutSeconds}s）", seconds = Math.Round(sw.Elapsed.TotalSeconds, 1), outputPath = p.Output };
            }
            var text = (stdout.Result + "\n" + stderr.Result).Replace("\0", "");
            var rawLines = text.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var adapter = "";
            var cacheValid = false;
            object? compressed = null;
            foreach (var l in rawLines)
            {
                var ma = Regex.Match(l, @"Choosing adapter:\s*(.+?)\s*$");
                if (ma.Success) adapter = ma.Groups[1].Value.Trim();
                if (Regex.IsMatch(l, @"Cache is valid", RegexOptions.IgnoreCase)) cacheValid = true;
                var mc = Regex.Match(l, @"original size\s+(\d+)\s+new size\s+(\d+)", RegexOptions.IgnoreCase);
                if (mc.Success) compressed = new { original = long.Parse(mc.Groups[1].Value), @new = long.Parse(mc.Groups[2].Value) };
            }
            var outStat = new FileInfo(p.Output);
            var seconds = Math.Round(sw.Elapsed.TotalSeconds, 1);
            if (proc.ExitCode != 0) return new { ok = false, kind = "failed", error = $"构建器退出码 {proc.ExitCode}", seconds, adapter, cacheValid, compressed, outputPath = p.Output, outputSize = outStat.Exists ? outStat.Length : 0, lines = rawLines.Take(40).ToList() };
            if (!outStat.Exists) return new { ok = false, kind = "failed", error = "构建器没有产出缓存文件", seconds, adapter, cacheValid, compressed, outputPath = p.Output, outputSize = 0, lines = rawLines.Take(40).ToList() };
            var kind = cacheValid ? "valid" : (compressed != null || outStat.Length != before) ? "rebuilt" : "valid";
            return new { ok = true, kind, error = "", seconds, adapter, cacheValid, compressed, outputPath = p.Output, outputSize = outStat.Length, lines = rawLines.Take(40).ToList() };
        }
        catch (Exception ex) { return new { ok = false, kind = "failed", error = ex.Message, seconds = Math.Round(sw.Elapsed.TotalSeconds, 1), outputPath = p.Output }; }
    }

    private object PrepareShaderForLaunch()
    {
        try { return BuildShaderCache(); }
        catch (Exception ex) { return new { ok = false, kind = "failed", error = ex.Message }; }
    }
}
