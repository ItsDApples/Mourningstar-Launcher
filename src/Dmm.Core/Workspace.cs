using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dmm.Core;

/// <summary>
/// C# 后端核心。按功能拆成 partial 文件：Mods / Backups / Dmf / Game / Import。
/// 所有路径都来自 WorkspacePaths（由 Tauri 传入的 DMM_DATA_DIR 决定）。
/// </summary>
public sealed partial class Workspace
{
    private readonly object _gate = new();
    public WorkspacePaths Paths { get; }
    public AppConfig Config { get; private set; }
    public bool SimulatedGameRunning { get; private set; }
    public string? PayloadDir { get; set; }

    public Workspace(string dataDir, string? payloadDir = null)
    {
        Paths = new WorkspacePaths(dataDir);
        Directory.CreateDirectory(Paths.DataDir);
        Directory.CreateDirectory(Paths.ProfilesDir);
        Directory.CreateDirectory(Paths.BackupsDir);
        Directory.CreateDirectory(Paths.ExportsDir);
        PayloadDir = payloadDir ?? Environment.GetEnvironmentVariable("DMM_DMF_PAYLOAD");
        Config = ReadConfig();
        MigrateLegacyPersonalNotes();
        RemoveLegacyNexusKey();
        MigrateLegacyBackupFolders();
    }

    private AppConfig ReadConfig()
    {
        try
        {
            if (File.Exists(Paths.ConfigFile))
            {
                var json = File.ReadAllText(Paths.ConfigFile, Encoding.UTF8).TrimStart('\uFEFF');
                return JsonDefaults.FromJson<AppConfig>(json) ?? new AppConfig();
            }
        }
        catch { /* 损坏配置回退默认值 */ }
        return new AppConfig();
    }

    public void ReloadConfig()
    {
        lock (_gate) Config = ReadConfig();
    }

    private void SaveConfig()
    {
        lock (_gate)
        {
            var tmp = Paths.ConfigFile + ".tmp";
            File.WriteAllText(tmp, JsonDefaults.ToJson(Config), new UTF8Encoding(false));
            File.Move(tmp, Paths.ConfigFile, true);
        }
    }

    public static bool IsValidGameDir(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
        return Directory.Exists(Path.Combine(dir, "mods")) || Directory.Exists(Path.Combine(dir, "bundle"));
    }

    public string? GameDir
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("DMM_GAME_DIR");
            if (!string.IsNullOrWhiteSpace(env)) return env;
            if (!string.IsNullOrWhiteSpace(Config.GameDir) && Directory.Exists(Config.GameDir)) return Config.GameDir;
            return DetectGameDir();
        }
    }

    public bool GameDirValid => IsValidGameDir(GameDir);
    public string ModsDir => Path.Combine(GameDir ?? Paths.DataDir, "mods");
    public string LoadOrderFile => Path.Combine(ModsDir, "mod_load_order.txt");

    public bool SetGameDir(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        path = path.Trim().Trim('"');
        if (!IsValidGameDir(path)) return false;
        Config.GameDir = Path.GetFullPath(path);
        SaveConfig();
        MigrateLegacyPersonalNotes();
        return true;
    }

    public List<(string Label, string Path, bool Exists, bool Valid)> DiagnoseGameDirCandidates()
    {
        var result = new List<(string, string, bool, bool)>();
        foreach (var c in SteamGameCandidates()) result.Add(("Steam", c, Directory.Exists(c), IsValidGameDir(c)));
        foreach (var c in XboxGameCandidates()) result.Add(("Xbox/GamePass", c, Directory.Exists(c), IsValidGameDir(c)));
        return result;
    }

    public string? DetectGameDir()
    {
        foreach (var c in SteamGameCandidates().Concat(XboxGameCandidates()))
            if (IsValidGameDir(c)) return c;
        return null;
    }

    private static IEnumerable<string> SteamGameCandidates()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roots = new List<string>();
        var pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
        if (!string.IsNullOrWhiteSpace(pf86)) roots.Add(Path.Combine(pf86, "Steam"));
        roots.Add(@"C:\Program Files (x86)\Steam");
        roots.Add(@"D:\Steam");
        roots.Add(@"D:\SteamLibrary");
        foreach (var drive in "CDEFGHIJ".Select(c => $"{c}:\\"))
        {
            roots.Add(Path.Combine(drive, "SteamLibrary"));
            roots.Add(Path.Combine(drive, "Steam"));
            roots.Add(Path.Combine(drive, "Games", "SteamLibrary"));
        }
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            foreach (var lib in SteamLibraryRoots(root))
            {
                var candidate = Path.Combine(lib, "steamapps", "common", Constants.GameFolderName);
                if (seen.Add(candidate)) yield return candidate;
                var candidate2 = Path.Combine(lib, "steamapps", "common", "Warhammer 40,000 DARKTIDE");
                if (seen.Add(candidate2)) yield return candidate2;
            }
        }
    }

    private static IEnumerable<string> SteamLibraryRoots(string steamRoot)
    {
        yield return steamRoot;
        var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        string text;
        try { text = File.ReadAllText(vdf); } catch { yield break; }
        foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
        {
            var p = m.Groups[1].Value.Replace("\\\\", "\\");
            if (!string.IsNullOrWhiteSpace(p)) yield return p;
        }
    }

    private static IEnumerable<string> XboxGameCandidates()
    {
        foreach (var letter in "CDEFGHIJ")
        {
            var root = $@"{letter}:\XboxGames";
            if (!Directory.Exists(root)) continue;
            IEnumerable<string> children;
            try { children = Directory.EnumerateDirectories(root); } catch { continue; }
            foreach (var child in children)
            {
                var name = Path.GetFileName(child).ToLowerInvariant();
                if (!name.Contains("darktide") && !name.Contains("warhammer")) continue;
                yield return Path.Combine(child, "Content");
                yield return child;
            }
        }
    }

    public object Status()
    {
        var dir = GameDir;
        var valid = IsValidGameDir(dir);
        var running = IsGameRunning();
        var proc = GetGameProcessInfo();
        return new
        {
            app = Constants.AppName,
            version = Constants.Version,
            launcherUpdateChannel = LauncherUpdateChannel,
            engine = Constants.Engine,
            gameDir = dir ?? "",
            gameDirValid = valid,
            modsDir = valid ? ModsDir : "",
            total = CountInstalledMods(),
            enabled = ReadLoadOrder().Count(e => e.IsEnabled),
            gameRunning = running,
            simulatedGameRunning = SimulatedGameRunning,
            lastExitCode = proc.LastExitCode,
            likelyCrash = proc.LikelyCrash,
            dmf = GetDmfState(),
            patch = GetPatchState(),
            dataDir = Paths.DataDir,
            backups = GetBackups().Count,
            profiles = GetProfiles().Count,
        };
    }

    public int CountInstalledMods()
    {
        if (!Directory.Exists(ModsDir)) return 0;
        try
        {
            return Directory.EnumerateDirectories(ModsDir)
                .Count(d => !Constants.SystemMods.Contains(Path.GetFileName(d)) && !Path.GetFileName(d).Contains(".bak_"));
        }
        catch { return 0; }
    }

    public static bool HasAlnumOrUnderscore(string s) => s.Any(ch => char.IsLetterOrDigit(ch) || ch == '_');
    public static string NowStamp() => DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
    public static string IsoNow() => DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(name.Trim().Select(ch => invalid.Contains(ch) || ch is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : ch).ToArray());
        return safe.Trim().TrimEnd('.');
    }

    public static long DirSizeBytes(string path)
    {
        try
        {
            if (File.Exists(path)) return new FileInfo(path).Length;
            if (!Directory.Exists(path)) return 0;
            return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch { return 0; }
    }

    public static void CopyDirectory(string source, string destination, bool overwrite = true)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, dir);
            Directory.CreateDirectory(Path.Combine(destination, rel));
        }
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite);
        }
    }

    public static void DeleteDirectorySafe(string path)
    {
        if (!Directory.Exists(path)) return;
        // 不跟随目录联接/符号链接，避免误删游戏目录外文件
        var attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReparsePoint) != 0) { Directory.Delete(path); return; }
        Directory.Delete(path, true);
    }
}
