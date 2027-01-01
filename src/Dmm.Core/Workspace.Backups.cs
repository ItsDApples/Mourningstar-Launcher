using System.Text;

namespace Dmm.Core;

public sealed class BackupMeta
{
    public string Type { get; set; } = "manual";
    public string Created { get; set; } = "";
    public List<string> Mods { get; set; } = new();
    public bool HasLoadOrder { get; set; }
}

public sealed partial class Workspace
{
    private BackupInfo? ReadBackupEntry(string path)
    {
        var name = Path.GetFileName(path);
        if (File.Exists(path) && name.StartsWith("mod_load_order.", StringComparison.Ordinal) && name.EndsWith(".bak", StringComparison.Ordinal))
        {
            return new BackupInfo { Id = name, Type = "load_order", Created = File.GetCreationTime(path).ToString("yyyy-MM-ddTHH:mm:ss"), SizeBytes = new FileInfo(path).Length };
        }
        if (!Directory.Exists(path)) return null;
        string type = name.StartsWith("dmf_backup_", StringComparison.Ordinal) ? "dmf" : name.StartsWith("snapshot_", StringComparison.Ordinal) ? "manual" : "pack";
        BackupMeta? meta = null;
        try
        {
            var metaFile = Path.Combine(path, "meta.json");
            if (File.Exists(metaFile)) meta = JsonDefaults.FromJson<BackupMeta>(StripBom(File.ReadAllText(metaFile, Encoding.UTF8)));
        }
        catch { }
        return new BackupInfo
        {
            Id = name,
            Type = meta?.Type ?? type,
            Created = meta?.Created ?? Directory.GetCreationTime(path).ToString("yyyy-MM-ddTHH:mm:ss"),
            SizeBytes = DirSizeBytes(path),
            Mods = meta?.Mods ?? new List<string>(),
            ModCount = meta?.Mods.Count ?? 0,
        };
    }

    public List<BackupInfo> GetBackups()
    {
        var list = new List<BackupInfo>();
        if (!Directory.Exists(Paths.BackupsDir)) return list;
        foreach (var entry in Directory.EnumerateFileSystemEntries(Paths.BackupsDir))
        {
            var info = ReadBackupEntry(entry);
            if (info != null) list.Add(info);
        }
        return list.OrderByDescending(b => b.Created, StringComparer.Ordinal).ThenByDescending(b => b.Id, StringComparer.Ordinal).ToList();
    }

    public BackupInfo CreateBackup(string type = "manual", string? suffix = null)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Paths.BackupsDir);
            var stamp = NowStamp() + (string.IsNullOrWhiteSpace(suffix) ? "" : "_" + SafeFileName(suffix));
            var prefix = type switch { "pack" => "pack_backup_", "dmf" => "dmf_backup_", _ => "snapshot_" };
            var dir = Path.Combine(Paths.BackupsDir, prefix + stamp);
            Directory.CreateDirectory(dir);
            var mods = new List<string>();
            if (Directory.Exists(ModsDir))
            {
                var destMods = Path.Combine(dir, "mods");
                Directory.CreateDirectory(destMods);
                foreach (var d in Directory.EnumerateDirectories(ModsDir))
                {
                    var n = Path.GetFileName(d);
                    if (Constants.SystemMods.Contains(n) || n.Contains(".bak_")) continue;
                    var attrs = File.GetAttributes(d);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                    CopyDirectory(d, Path.Combine(destMods, n));
                    mods.Add(n);
                }
            }
            var hasLoadOrder = false;
            if (File.Exists(LoadOrderFile))
            {
                File.Copy(LoadOrderFile, Path.Combine(dir, "mod_load_order.txt"), true);
                hasLoadOrder = true;
            }
            if (File.Exists(Paths.NotesFile)) File.Copy(Paths.NotesFile, Path.Combine(dir, "mod_notes.json"), true);
            var meta = new BackupMeta { Type = type, Created = IsoNow(), Mods = mods, HasLoadOrder = hasLoadOrder };
            File.WriteAllText(Path.Combine(dir, "meta.json"), JsonDefaults.ToJson(meta), new UTF8Encoding(false));
            return ReadBackupEntry(dir)!;
        }
    }

    public bool DeleteBackup(string id)
    {
        var safe = Path.GetFileName(id);
        if (safe.Length == 0 || safe != id) return false;
        var path = Path.Combine(Paths.BackupsDir, safe);
        if (Directory.Exists(path)) { DeleteDirectorySafe(path); return true; }
        if (File.Exists(path)) { File.Delete(path); return true; }
        return false;
    }

    public object? GetBackupContents(string id)
    {
        var safe = Path.GetFileName(id);
        var path = Path.Combine(Paths.BackupsDir, safe);
        var info = ReadBackupEntry(path);
        if (info == null) return null;
        var mods = new List<object>();
        if (Directory.Exists(path))
        {
            var modsDir = info.Type == "dmf" ? path : Path.Combine(path, "mods");
            if (Directory.Exists(modsDir))
            {
                foreach (var d in Directory.EnumerateDirectories(modsDir))
                {
                    var n = Path.GetFileName(d);
                    var inGame = info.Type != "dmf" && Directory.Exists(Path.Combine(ModsDir, n));
                    mods.Add(new { name = n, sizeKb = Math.Max(1, DirSizeBytes(d) / 1024), inGame });
                }
            }
        }
        return new { ok = true, info, mods };
    }

    public object RestoreBackup(string id) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var safe = Path.GetFileName(id);
            if (safe.Length == 0 || safe != id) return (object)new { ok = false, error = "无效的备份 ID" };
            var path = Path.Combine(Paths.BackupsDir, safe);
            if (!File.Exists(path) && !Directory.Exists(path)) return new { ok = false, error = "备份不存在" };
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                WriteLoadOrder(ParseLoadOrder(text));
                return (object)new { ok = true, restored = "load_order", id = safe };
            }
            var info = ReadBackupEntry(path);
            if (info?.Type == "dmf")
            {
                // DMF 备份按相对游戏目录还原文件
                var restoredFiles = 0;
                foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(path, f);
                    if (rel is "meta.json" or "manifest.json") continue;
                    var dst = Path.Combine(GameDir ?? "", rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(f, dst, true);
                    restoredFiles++;
                }
                return (object)new { ok = true, restored = "dmf", files = restoredFiles };
            }
            if (!Directory.Exists(ModsDir)) return new { ok = false, error = "游戏 mods 目录不存在" };
            // 恢复前自动给当前状态留一份快照
            try { CreateBackup("manual", "before_restore"); } catch { }
            foreach (var d in Directory.EnumerateDirectories(ModsDir).ToList())
            {
                var n = Path.GetFileName(d);
                if (Constants.SystemMods.Contains(n) || n.Contains(".bak_")) continue;
                DeleteDirectorySafe(d);
            }
            var backupMods = Path.Combine(path, "mods");
            var count = 0;
            if (Directory.Exists(backupMods))
            {
                foreach (var d in Directory.EnumerateDirectories(backupMods))
                {
                    var n = Path.GetFileName(d);
                    if (Constants.SystemMods.Contains(n)) continue;
                    CopyDirectory(d, Path.Combine(ModsDir, n));
                    count++;
                }
            }
            var backupOrder = Path.Combine(path, "mod_load_order.txt");
            if (File.Exists(backupOrder)) WriteLoadOrder(ParseLoadOrder(File.ReadAllText(backupOrder, Encoding.UTF8)));
            var backupNotes = Path.Combine(path, "mod_notes.json");
            if (File.Exists(backupNotes))
            {
                try
                {
                    var loaded = JsonDefaults.FromJson<Dictionary<string, string>>(StripBom(File.ReadAllText(backupNotes, Encoding.UTF8)));
                    if (loaded != null)
                    {
                        var notes = LoadNotes();
                        foreach (var kv in loaded)
                        {
                            var name = (kv.Key ?? "").Trim();
                            var note = CleanNoteText(kv.Value);
                            if (name.Length > 0 && note.Length > 0) notes[name] = note;
                        }
                        SaveNotes(notes);
                    }
                }
                catch { /* 备注恢复失败不影响 Mod 恢复 */ }
            }
            return (object)new { ok = true, restored = "mods", mods = count };
        }
    });
}
