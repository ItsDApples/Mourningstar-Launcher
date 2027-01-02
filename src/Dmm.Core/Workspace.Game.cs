using System.Diagnostics;
using System.Text;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private Process? _launchedGame;
    private int? _lastExitCode;
    private bool _likelyCrash;

    public bool IsGameRunningReal()
    {
        try { return Process.GetProcessesByName("Darktide").Length > 0; }
        catch { return false; }
    }

    public bool IsGameRunning() => IsGameRunningReal() || SimulatedGameRunning;

    public T WithWriteGuard<T>(Func<T> action)
    {
        if (IsGameRunning()) throw new InvalidOperationException("游戏运行中，mod 与 DMF 写操作已锁定；请先关闭游戏");
        return action();
    }

    public void SetSimulatedGameRunning(bool running)
    {
        if (running && IsGameRunningReal()) throw new InvalidOperationException("检测到真实游戏正在运行，无法模拟为已退出");
        SimulatedGameRunning = running;
    }

    public GameProcessInfo GetGameProcessInfo()
    {
        try
        {
            if (_launchedGame != null && _launchedGame.HasExited)
            {
                _lastExitCode = _launchedGame.ExitCode;
                _likelyCrash = _lastExitCode < 0 || (uint)_lastExitCode >= 0xC0000000;
                _launchedGame.Dispose();
                _launchedGame = null;
            }
        }
        catch { }
        int? count = null;
        try { count = Process.GetProcessesByName("Darktide").Length; } catch { }
        return new GameProcessInfo { Running = IsGameRunning(), LaunchedPid = SafePid(), LastExitCode = _lastExitCode, LikelyCrash = _likelyCrash, ProcessCount = count };
    }

    private int? SafePid()
    {
        try { return _launchedGame is { HasExited: false } ? _launchedGame.Id : null; } catch { return null; }
    }

    public object LaunchGame()
    {
        if (!GameDirValid) return new { ok = false, error = "未设置正确的游戏目录" };
        if (IsGameRunning()) return new { ok = false, error = "游戏已在运行" };
        var dir = GameDir!;
        var exe = Path.Combine(dir, "binaries", "Darktide.exe");
        if (!File.Exists(exe)) exe = Path.Combine(dir, "content", "binaries", "Darktide.exe");
        if (!File.Exists(exe)) return new { ok = false, error = "未找到 Darktide.exe，请检查游戏文件完整性" };
        if (Environment.GetEnvironmentVariable("DMM_SKIP_STEAM_CHECK") != "1")
        {
            try
            {
                if (Process.GetProcessesByName("steam").Length == 0)
                    return new { ok = false, error = "未检测到 Steam 客户端，请先启动 Steam 并登录" };
            }
            catch { }
        }
        try
        {
            // 用户主动停用（自动装载插件为 .off）或不加载 DMF 时不强行补丁；启用 Mod 时必须确保补丁真实完整，避免游戏因缺失 patch_999 触发 Fatal Error。
            var plugin = Path.Combine(dir, "binaries", "plugins", "_dt_mod_autopatch.dll");
            var off = plugin + ".off";
            if (File.Exists(plugin) && !File.Exists(off))
            {
                var patchRun = RunPatchInternalCore("--patch");
                if (!patchRun.Ok)
                    return new { ok = false, error = "已阻止启动，避免游戏出现 Fatal Error：" + (patchRun.Error ?? "DMF 补丁未完整应用") };
            }
            else
            {
                var pst = GetPatchStateInternal();
                if (pst.DatabaseHasPatchMarker && pst.MissingPatches.Count > 0)
                    return new { ok = false, error = $"检测到不完整的 DMF 补丁：bundle 缺少 {pst.MissingPatches.Count} 个 patch_999 文件。请先在设置中停用 Mod 系统，或使用 Steam 验证游戏文件完整性后再启动" };
            }
            // 复刻官方启动器：校验/重建着色器缓存；任何失败都不阻止启动
            var shaderInfo = PrepareShaderForLaunch();
            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true,
            };
            foreach (var a in Constants.LaunchArgs) psi.ArgumentList.Add(a);
            psi.Environment["SteamAppId"] = Constants.AppId;
            psi.Environment["SteamGameId"] = Constants.AppId;
            _launchedGame = Process.Start(psi);
            _lastExitCode = null; _likelyCrash = false;
            return new { ok = true, message = "游戏启动中，请稍候…", pid = _launchedGame?.Id, shader = shaderInfo };
        }
        catch (Exception ex) { return new { ok = false, error = "启动失败: " + ex.Message }; }
    }

    /// <summary>通过游戏自带的 launcher\Launcher.exe 启动（用于修复部分游戏更新后界面变英文的问题）。</summary>
    public object LaunchOfficialLauncher()
    {
        if (!GameDirValid) return new { ok = false, error = "未设置正确的游戏目录" };
        if (IsGameRunning()) return new { ok = false, error = "游戏已在运行" };
        var exe = Path.Combine(GameDir!, "launcher", "Launcher.exe");
        if (!File.Exists(exe)) return new { ok = false, error = "未找到游戏原版启动器 launcher\\Launcher.exe，请检查游戏文件完整性" };
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = true,
            };
            var proc = Process.Start(psi);
            return new { ok = true, message = "已通过游戏原版启动器启动，请在启动器中确认语言设置…", pid = proc?.Id };
        }
        catch (Exception ex) { return new { ok = false, error = "启动原版启动器失败: " + ex.Message }; }
    }

    public object TerminateGame()
    {
        var killed = 0;
        try
        {
            foreach (var p in Process.GetProcessesByName("Darktide"))
            {
                try { p.Kill(true); killed++; } catch { }
            }
        }
        catch { }
        _launchedGame = null; _lastExitCode = null; _likelyCrash = false;
        return new { ok = true, message = killed > 0 ? $"已结束 {killed} 个 Darktide 进程" : "没有正在运行的 Darktide 进程", killed };
    }

    private static string ClassifyLogLine(string line)
    {
        var lower = line.ToLowerInvariant();
        if (lower.Contains("error") || lower.Contains("exception") || lower.Contains("fatal") || lower.Contains("crash")) return "error";
        if (lower.Contains("warning") || lower.Contains("warn")) return "warn";
        return "info";
    }

    public object ReadLatestLogs(int tail = 500)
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
        if (best == null) return new { found = false, distro = "", path = "", lines = Array.Empty<LogLine>(), errors = 0, warnings = 0, total = 0 };
        var lines = new List<LogLine>();
        try
        {
            using var fs = new FileStream(best, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8, true);
            var all = new List<string>();
            string? ln;
            while ((ln = sr.ReadLine()) != null) { all.Add(ln); if (all.Count > tail * 3) all.RemoveRange(0, all.Count - tail * 2); }
            var slice = all.Count > tail ? all.Skip(all.Count - tail).ToList() : all;
            var start = all.Count - slice.Count;
            for (var i = 0; i < slice.Count; i++) lines.Add(new LogLine { N = start + i + 1, Level = ClassifyLogLine(slice[i]), Text = slice[i] });
        }
        catch (Exception ex) { return new { found = false, distro, path = best, error = ex.Message, lines = Array.Empty<LogLine>(), errors = 0, warnings = 0, total = 0 }; }
        return new { found = true, distro, path = best, lines, errors = lines.Count(l => l.Level == "error"), warnings = lines.Count(l => l.Level == "warn"), total = lines.Count };
    }

    public void OpenFolder(string which, string? modName = null)
    {
        string? target;
        if (which == "mod")
        {
            var safe = Path.GetFileName(modName ?? "");
            if (string.IsNullOrWhiteSpace(safe) || safe != modName) return;
            target = Path.Combine(ModsDir, safe);
            if (!Directory.Exists(target)) return;
        }
        else target = which switch
        {
            "game" => GameDir,
            "mods" => ModsDir,
            "backups" => Paths.BackupsDir,
            "exports" => Paths.ExportsDir,
            "profiles" => Paths.ProfilesDir,
            _ => Paths.DataDir,
        };
        if (string.IsNullOrWhiteSpace(target)) return;
        if (which != "game" && which != "mods") Directory.CreateDirectory(target);
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + target + "\"") { UseShellExecute = true }); } catch { }
    }

    /// <summary>在资源管理器中打开导出目录并选中指定文件（仅允许诊断/导出目录下的真实文件）。</summary>
    public object RevealFile(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return new { ok = false, error = "文件路径为空" };
            var full = Path.GetFullPath(path);
            var exports = Path.GetFullPath(Paths.ExportsDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(exports, StringComparison.OrdinalIgnoreCase)) return new { ok = false, error = "只允许打开导出目录中的文件" };
            if (!File.Exists(full)) return new { ok = false, error = "文件不存在或已被移动" };
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{full}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetDirectoryName(full)}\"") { UseShellExecute = true });
            return new { ok = true, path = full };
        }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }
}
