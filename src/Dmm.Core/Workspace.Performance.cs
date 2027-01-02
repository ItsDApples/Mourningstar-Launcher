using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Dmm.Core;

public sealed partial class Workspace
{
    public string? DbgHelpSourceOverride { get; set; }
    private const string FrameGenSourceUrl = "https://www.nexusmods.com/site/mods/757";
    private string FrameGenBackupDir => Path.Combine(Paths.BackupsDir, "performance", "frame_generation");
    private string OptimizationBackupDir => Path.Combine(Paths.BackupsDir, "performance", "optimization");

    private string? ResolveDbgHelpSource()
    {
        if (!string.IsNullOrWhiteSpace(DbgHelpSourceOverride) && File.Exists(DbgHelpSourceOverride)) return DbgHelpSourceOverride;
        var candidates = new List<string>();
        var envRes = Environment.GetEnvironmentVariable("DMM_RESOURCE_DIR");
        if (!string.IsNullOrWhiteSpace(envRes))
        {
            candidates.Add(Path.Combine(envRes, "resources", "dbghelp.dll"));
            candidates.Add(Path.Combine(envRes, "dbghelp.dll"));
        }
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "resources", "dbghelp.dll"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "dbghelp.dll"));
        candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "src-tauri", "resources", "dbghelp.dll"));
        candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src-tauri", "resources", "dbghelp.dll")));
        return candidates.FirstOrDefault(File.Exists);
    }

    private static (string Rel, string Full)[] OptimizationFiles(string gameDir) => new[]
    {
        ("Launcher.exe.config", Path.Combine(gameDir, "launcher", "Launcher.exe.config")),
        ("settings_common.ini", Path.Combine(gameDir, "bundle", "application_settings", "settings_common.ini")),
        ("win32_settings.ini", Path.Combine(gameDir, "bundle", "application_settings", "win32_settings.ini")),
    };

    private static bool FrameBackupAvailable(string backupDir)
    {
        return File.Exists(Path.Combine(backupDir, "dbghelp.dll.original")) || File.Exists(Path.Combine(backupDir, "original_absent.txt"));
    }

    private object GetPerformanceToolsStateCore()
    {
        lock (_gate)
        {
            var valid = GameDirValid;
            var game = valid ? GameDir! : "";
            var source = ResolveDbgHelpSource();
            var frameBackup = FrameBackupAvailable(FrameGenBackupDir);
            var frameOriginal = File.Exists(Path.Combine(FrameGenBackupDir, "dbghelp.dll.original"));
            var frameInstalled = false;
            if (valid && source != null)
            {
                var dest = Path.Combine(game, "binaries", "dbghelp.dll");
                if (File.Exists(dest))
                {
                    try
                    {
                        frameInstalled = new FileInfo(dest).Length == new FileInfo(source).Length
                            && ComputeFileSha256(dest).Equals(ComputeFileSha256(source), StringComparison.OrdinalIgnoreCase);
                    }
                    catch { /* 读取中文件时保持未安装状态 */ }
                }
            }

            var files = valid ? OptimizationFiles(game) : Array.Empty<(string Rel, string Full)>();
            var exists = files.ToDictionary(f => f.Rel, f => File.Exists(f.Full), StringComparer.OrdinalIgnoreCase);
            var optimized = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                var ok = false;
                var optimizedNow = false;
                if (exists[f.Rel])
                {
                    try
                    {
                        var data = ReadTextPreserveEncoding(f.Full);
                        var next = ApplyOptimizationText(f.Rel, data.Text, out ok);
                        optimizedNow = ok && next == data.Text;
                    }
                    catch { optimizedNow = false; }
                }
                optimized[f.Rel] = optimizedNow;
            }
            var optimizationBackup = File.Exists(Path.Combine(OptimizationBackupDir, "Launcher.exe.config"))
                && File.Exists(Path.Combine(OptimizationBackupDir, "settings_common.ini"))
                && File.Exists(Path.Combine(OptimizationBackupDir, "win32_settings.ini"));
            return new
            {
                ok = true, gameDirValid = valid, gameRunning = IsGameRunning(),
                frameGeneration = new
                {
                    sourceAvailable = source != null,
                    installed = frameInstalled,
                    backupAvailable = frameBackup,
                    backupOriginalExisted = frameOriginal,
                },
                optimization = new
                {
                    configExists = exists.GetValueOrDefault("Launcher.exe.config"),
                    settingsExists = exists.GetValueOrDefault("settings_common.ini"),
                    win32Exists = exists.GetValueOrDefault("win32_settings.ini"),
                    configOptimized = optimized.GetValueOrDefault("Launcher.exe.config"),
                    settingsOptimized = optimized.GetValueOrDefault("settings_common.ini"),
                    win32Optimized = optimized.GetValueOrDefault("win32_settings.ini"),
                    applied = exists.Count == 3 && exists.Values.All(v => v) && optimized.Values.All(v => v),
                    backupAvailable = optimizationBackup,
                },
                frameGenSourceUrl = FrameGenSourceUrl,
                backupDir = Path.Combine(Paths.BackupsDir, "performance"),
            };
        }
    }

    public object GetPerformanceToolsState() => GetPerformanceToolsStateCore();

    public object ApplyFrameGenerationUnlock()
    {
        lock (_gate)
        {
            if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
            if (IsGameRunning()) return new { ok = false, error = "游戏运行中，请先关闭游戏再修改游戏文件" };
            var source = ResolveDbgHelpSource();
            if (source == null) return new { ok = false, error = "未找到启动器内置的性能优化 dbghelp.dll，请重新安装启动器" };
            var dest = Path.Combine(GameDir!, "binaries", "dbghelp.dll");
            var backupDll = Path.Combine(FrameGenBackupDir, "dbghelp.dll.original");
            var absentMarker = Path.Combine(FrameGenBackupDir, "original_absent.txt");
            var hadBackup = FrameBackupAvailable(FrameGenBackupDir);
            var already = File.Exists(dest) && new FileInfo(dest).Length == new FileInfo(source).Length
                && ComputeFileSha256(dest).Equals(ComputeFileSha256(source), StringComparison.OrdinalIgnoreCase);
            if (already)
            {
                return new
                {
                    ok = true, installed = true, changed = false, backupAvailable = hadBackup,
                    message = hadBackup ? "帧生成解锁已经安装，原始备份仍然保留" : "帧生成解锁已经是目标文件；当前没有可还原的原始备份",
                };
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (!hadBackup)
                {
                    Directory.CreateDirectory(FrameGenBackupDir);
                    if (File.Exists(dest)) File.Copy(dest, backupDll, true);
                    else File.WriteAllText(absentMarker, "original binaries/dbghelp.dll did not exist before applying frame generation unlock", new UTF8Encoding(false));
                }
                File.Copy(source, dest, true);
                return new
                {
                    ok = true, installed = true, changed = true, backupAvailable = true,
                    message = "帧生成解锁已安装：已备份原始 dbghelp.dll 并写入新文件；进游戏视频设置中调整帧生成",
                };
            }
            catch (Exception ex)
            {
                if (!hadBackup)
                {
                    try { if (Directory.Exists(FrameGenBackupDir)) Directory.Delete(FrameGenBackupDir, true); } catch { }
                }
                return new { ok = false, error = "安装帧生成解锁失败: " + ex.Message };
            }
        }
    }

    public object RestoreFrameGenerationUnlock()
    {
        lock (_gate)
        {
            if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
            if (IsGameRunning()) return new { ok = false, error = "游戏运行中，请先关闭游戏再还原游戏文件" };
            var backupDll = Path.Combine(FrameGenBackupDir, "dbghelp.dll.original");
            var absentMarker = Path.Combine(FrameGenBackupDir, "original_absent.txt");
            if (!File.Exists(backupDll) && !File.Exists(absentMarker))
                return new { ok = false, error = "没有可还原的帧生成原始备份，请先安装帧生成解锁" };
            var dest = Path.Combine(GameDir!, "binaries", "dbghelp.dll");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                var removed = false;
                if (File.Exists(backupDll)) File.Copy(backupDll, dest, true);
                else
                {
                    if (File.Exists(dest)) File.Delete(dest);
                    removed = true;
                }
                try { Directory.Delete(FrameGenBackupDir, true); } catch { }
                return new
                {
                    ok = true, restored = true, removed,
                    message = removed ? "已还原：移除了帧生成解锁文件（应用前原位置本来没有 dbghelp.dll）" : "已还原原始 binaries\\dbghelp.dll",
                };
            }
            catch (Exception ex) { return new { ok = false, error = "还原帧生成失败: " + ex.Message }; }
        }
    }

    public object ApplyOptimizationTweaks()
    {
        lock (_gate)
        {
            if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
            if (IsGameRunning()) return new { ok = false, error = "游戏运行中，请先关闭游戏再修改游戏文件" };
            var files = OptimizationFiles(GameDir!);
            var originals = new Dictionary<string, FileSnapshot>(StringComparer.OrdinalIgnoreCase);
            var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                if (!File.Exists(f.Full)) return new { ok = false, error = $"未找到游戏文件：{f.Rel}，请先验证游戏完整性" };
                try
                {
                    var data = ReadTextPreserveEncoding(f.Full);
                    originals[f.Rel] = data;
                    var next = ApplyOptimizationText(f.Rel, data.Text, out var matched);
                    if (!matched) return new { ok = false, error = $"文件格式未匹配，无法自动修改：{f.Rel}（原文件未改动）" };
                    updates[f.Rel] = next;
                }
                catch (Exception ex) { return new { ok = false, error = $"读取 {f.Rel} 失败: {ex.Message}" }; }
            }
            var changed = files.Where(f => updates[f.Rel] != originals[f.Rel].Text).ToList();
            var hadBackup = File.Exists(Path.Combine(OptimizationBackupDir, "Launcher.exe.config"))
                && File.Exists(Path.Combine(OptimizationBackupDir, "settings_common.ini"))
                && File.Exists(Path.Combine(OptimizationBackupDir, "win32_settings.ini"));
            if (changed.Count == 0)
            {
                return new
                {
                    ok = true, changed = false, backupAvailable = hadBackup,
                    message = hadBackup ? "游戏配置已经是性能优化目标状态，原始备份仍然保留" : "游戏配置已经是性能优化目标状态；当前没有可还原的原始备份",
                };
            }
            var createdBackup = false;
            try
            {
                if (!hadBackup)
                {
                    Directory.CreateDirectory(OptimizationBackupDir);
                    foreach (var f in files) File.Copy(f.Full, Path.Combine(OptimizationBackupDir, f.Rel), true);
                    createdBackup = true;
                }
                foreach (var f in changed)
                {
                    var snapshot = originals[f.Rel];
                    WriteTextPreserveEncoding(f.Full, updates[f.Rel], snapshot.Encoding, snapshot.Preamble);
                }
                return new
                {
                    ok = true, changed = true, backupAvailable = true, filesChanged = changed.Select(f => f.Rel).ToArray(),
                    message = $"性能优化已应用（修改 {changed.Count} 个文件）；原始配置文件已备份，可随时还原",
                };
            }
            catch (Exception ex)
            {
                // 任一文件写入失败时，尽量把已写入的文件恢复为修改前内容。
                foreach (var f in files)
                {
                    try
                    {
                        if (!originals.TryGetValue(f.Rel, out var original)) continue;
                        WriteTextPreserveEncoding(f.Full, original.Text, original.Encoding, original.Preamble);
                    }
                    catch { }
                }
                if (createdBackup)
                {
                    try { Directory.Delete(OptimizationBackupDir, true); } catch { }
                }
                return new { ok = false, error = "应用性能优化失败，已尝试恢复原文件: " + ex.Message };
            }
        }
    }

    public object RestoreOptimizationTweaks()
    {
        lock (_gate)
        {
            if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
            if (IsGameRunning()) return new { ok = false, error = "游戏运行中，请先关闭游戏再还原游戏文件" };
            var files = OptimizationFiles(GameDir!);
            foreach (var f in files)
                if (!File.Exists(Path.Combine(OptimizationBackupDir, f.Rel)))
                    return new { ok = false, error = "没有可还原的性能优化原始备份，请先应用性能优化" };
            try
            {
                foreach (var f in files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(f.Full)!);
                    File.Copy(Path.Combine(OptimizationBackupDir, f.Rel), f.Full, true);
                }
                try { Directory.Delete(OptimizationBackupDir, true); } catch { }
                return new { ok = true, restored = true, filesRestored = files.Select(f => f.Rel).ToArray(), message = "已还原性能优化修改的 3 个原始配置文件" };
            }
            catch (Exception ex) { return new { ok = false, error = "还原性能优化配置失败: " + ex.Message }; }
        }
    }

    private sealed class FileSnapshot
    {
        public string Text { get; init; } = "";
        public Encoding Encoding { get; init; } = new UTF8Encoding(false);
        public byte[] Preamble { get; init; } = Array.Empty<byte>();
    }

    private static FileSnapshot ReadTextPreserveEncoding(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Encoding encoding; byte[] preamble;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = new UTF8Encoding(false); preamble = new byte[] { 0xEF, 0xBB, 0xBF };
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = Encoding.Unicode; preamble = new byte[] { 0xFF, 0xFE };
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = Encoding.BigEndianUnicode; preamble = new byte[] { 0xFE, 0xFF };
        }
        else
        {
            encoding = new UTF8Encoding(false); preamble = Array.Empty<byte>();
        }
        return new FileSnapshot { Text = encoding.GetString(bytes, preamble.Length, bytes.Length - preamble.Length), Encoding = encoding, Preamble = preamble };
    }

    private static void WriteTextPreserveEncoding(string path, string text, Encoding encoding, byte[] preamble)
    {
        var payload = encoding.GetBytes(text);
        var bytes = new byte[preamble.Length + payload.Length];
        Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
        Buffer.BlockCopy(payload, 0, bytes, preamble.Length, payload.Length);
        var tmp = path + ".mourningstar.tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, true);
    }

    private static string ApplyOptimizationText(string rel, string text, out bool matched)
    {
        if (rel.Equals("Launcher.exe.config", StringComparison.OrdinalIgnoreCase)) return ApplyLauncherConfigText(text, out matched);
        if (rel.Equals("settings_common.ini", StringComparison.OrdinalIgnoreCase)) return ApplySettingsCommonText(text, out matched);
        if (rel.Equals("win32_settings.ini", StringComparison.OrdinalIgnoreCase)) return ApplyWin32SettingsText(text, out matched);
        matched = false;
        return text;
    }

    private static string ApplyLauncherConfigText(string text, out bool matched)
    {
        matched = false;
        var pattern = new Regex("(?is)(<setting\\s+name=\"ExeArgs\"[^>]*>\\s*<value>)(?<val>[^<]*)(</value>)");
        var m = pattern.Match(text);
        if (!m.Success) return text;
        matched = true;
        var val = m.Groups["val"].Value;
        string newVal;
        if (Regex.IsMatch(val, @"--lua-heap-mb-size\s+\d+", RegexOptions.IgnoreCase))
            newVal = Regex.Replace(val, @"--lua-heap-mb-size\s+\d+", "--lua-heap-mb-size 2048", RegexOptions.IgnoreCase);
        else
        {
            var trimmed = val.TrimEnd();
            newVal = trimmed + " --lua-heap-mb-size 2048" + val.Substring(trimmed.Length);
        }
        if (newVal == val) return text;
        var g = m.Groups["val"];
        return text[..g.Index] + newVal + text[(g.Index + g.Length)..];
    }

    private static string ApplySettingsCommonText(string text, out bool matched)
    {
        var feedback = TransformIniBlock(text, "feedback_streamer_settings", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["max_age_out_tiles_per_frame"] = "16",
            ["max_streaming_tiles_per_frame"] = "16",
            ["tile_staging_buffer_size"] = "128",
        }, out var feedbackOk);
        var texture = TransformIniBlock(feedback, "texture_streamer_settings", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["streaming_texture_pool_size"] = "1024",
        }, out var textureOk);
        var top = TransformTopLevelIni(texture, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["streaming_max_open_streams"] = "32",
            ["streaming_texture_pool_size"] = "1024",
        }, out var topOk);
        matched = feedbackOk && textureOk && topOk;
        return matched ? top : text;
    }

    private static string ApplyWin32SettingsText(string text, out bool matched)
    {
        var step1 = ReplaceFirstIniAssignment(text, "fullscreen", "true", out var fullscreenOk);
        var step2 = ReplaceFirstIniAssignment(step1, "streaming_texture_pool_size", "1024", out var poolingOk);
        matched = fullscreenOk && poolingOk;
        return matched ? step2 : text;
    }

    private static string TransformIniBlock(string text, string blockName, Dictionary<string, string> replacements, out bool ok)
    {
        var lines = Regex.Split(text, "(?<=\\n)");
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        var inBlock = false; var depth = 0;
        foreach (var line in lines)
        {
            var body = line.TrimEnd('\r', '\n');
            var eol = line[body.Length..];
            if (inBlock)
            {
                if (TryReplaceIniAssignment(body, replacements, out var updated, out var key) && key != null)
                {
                    body = updated; found.Add(key);
                }
                depth += body.Count(c => c == '{') - body.Count(c => c == '}');
                if (depth <= 0) { inBlock = false; depth = 0; }
            }
            else
            {
                var start = Regex.Match(body, @"^\s*(?<key>[A-Za-z0-9_]+)\s*=\s*\{");
                if (start.Success && start.Groups["key"].Value.Equals(blockName, StringComparison.OrdinalIgnoreCase)) inBlock = true;
                depth += body.Count(c => c == '{') - body.Count(c => c == '}');
                if (depth < 0) depth = 0;
            }
            sb.Append(body).Append(eol);
        }
        ok = found.Count == replacements.Count;
        return sb.ToString();
    }

    private static string TransformTopLevelIni(string text, Dictionary<string, string> replacements, out bool ok)
    {
        var lines = Regex.Split(text, "(?<=\\n)");
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        var depth = 0;
        foreach (var line in lines)
        {
            var body = line.TrimEnd('\r', '\n');
            var eol = line[body.Length..];
            if (depth == 0 && TryReplaceIniAssignment(body, replacements, out var updated, out var key) && key != null)
            {
                body = updated; found.Add(key);
            }
            depth += body.Count(c => c == '{') - body.Count(c => c == '}');
            if (depth < 0) depth = 0;
            sb.Append(body).Append(eol);
        }
        ok = found.Count == replacements.Count;
        return sb.ToString();
    }

    private static string ReplaceFirstIniAssignment(string text, string key, string newValue, out bool ok)
    {
        var lines = Regex.Split(text, "(?<=\\n)");
        var sb = new StringBuilder();
        ok = false;
        foreach (var line in lines)
        {
            var body = line.TrimEnd('\r', '\n');
            var eol = line[body.Length..];
            if (!ok)
            {
                var m = Regex.Match(body, @"^(?<lead>[ \t]*)(?<key>[A-Za-z0-9_]+)(?<sep>\s*=\s*)(?<val>.*?)(?<trail>[ \t]*)$");
                if (m.Success && m.Groups["key"].Value.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    body = m.Groups["lead"].Value + m.Groups["key"].Value + m.Groups["sep"].Value + newValue + m.Groups["trail"].Value;
                    ok = true;
                }
            }
            sb.Append(body).Append(eol);
        }
        return sb.ToString();
    }

    private static bool TryReplaceIniAssignment(string body, Dictionary<string, string> replacements, out string updated, out string? matchedKey)
    {
        updated = body; matchedKey = null;
        var m = Regex.Match(body, @"^(?<lead>[ \t]*)(?<key>[A-Za-z0-9_]+)(?<sep>\s*=\s*)(?<val>.*?)(?<trail>[ \t]*)$");
        if (!m.Success) return false;
        var key = m.Groups["key"].Value;
        if (!replacements.TryGetValue(key, out var newValue)) return false;
        matchedKey = key;
        updated = m.Groups["lead"].Value + key + m.Groups["sep"].Value + newValue + m.Groups["trail"].Value;
        return true;
    }
}
