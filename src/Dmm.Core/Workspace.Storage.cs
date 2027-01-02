using System.Globalization;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private static string BackupCategory(string name)
    {
        if (name.StartsWith("mod_load_order.", StringComparison.OrdinalIgnoreCase)) return "load_order";
        if (name.StartsWith("dmf_backup_", StringComparison.OrdinalIgnoreCase)) return "dmf";
        if (name.StartsWith("pack_backup_", StringComparison.OrdinalIgnoreCase)) return "pack";
        if (name.StartsWith("snapshot_", StringComparison.OrdinalIgnoreCase)) return "snapshot";
        if (name.StartsWith("removed_", StringComparison.OrdinalIgnoreCase)) return "removed";
        if (name.StartsWith("replaced_mods_", StringComparison.OrdinalIgnoreCase)) return "replaced";
        return "other";
    }

    private static DateTime EntryWriteTimeUtc(string path)
    {
        try
        {
            if (Directory.Exists(path)) return Directory.GetLastWriteTimeUtc(path);
            if (File.Exists(path)) return File.GetLastWriteTimeUtc(path);
        }
        catch { }
        return DateTime.MinValue;
    }

    /// <summary>把散落在旧目录（dmf_backups）的备份收口到启动器数据目录下的 backups/。</summary>
    private void MigrateLegacyBackupFolders()
    {
        try
        {
            var legacy = Paths.DmfBackupDir;
            if (!Directory.Exists(legacy)) return;
            Directory.CreateDirectory(Paths.BackupsDir);
            foreach (var entry in Directory.EnumerateFileSystemEntries(legacy).ToList())
            {
                var name = Path.GetFileName(entry);
                var target = Path.Combine(Paths.BackupsDir, name);
                if (File.Exists(target) || Directory.Exists(target))
                    target = Path.Combine(Paths.BackupsDir, "legacy_" + NowStamp() + "_" + name);
                if (Directory.Exists(entry)) Directory.Move(entry, target);
                else File.Move(entry, target, true);
            }
            if (!Directory.EnumerateFileSystemEntries(legacy).Any()) Directory.Delete(legacy, true);
        }
        catch { /* 迁移失败时保留旧目录，不阻止启动 */ }
    }

    private (int Deleted, long Freed) CleanupBackupsCore()
    {
        if (!Directory.Exists(Paths.BackupsDir)) return (0, 0);
        // 性能工具与 DMF 补丁的原始文件是回滚/还原的唯一来源，不参与旧备份清理。
        var entries = Directory.EnumerateFileSystemEntries(Paths.BackupsDir)
            .Where(p =>
            {
                var name = Path.GetFileName(p);
                return !name.Equals("performance", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("dmf_patch_original", StringComparison.OrdinalIgnoreCase);
            }).ToList();
        var times = entries.ToDictionary(p => p, EntryWriteTimeUtc, StringComparer.OrdinalIgnoreCase);
        var toDelete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var retentionDays = Math.Clamp(Config.BackupRetentionDays, 1, 3650);
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        foreach (var path in entries)
            if (times[path] < cutoff) toDelete.Add(path);

        var remaining = entries.Where(p => !toDelete.Contains(p)).ToList();
        var maxPerType = Math.Clamp(Config.BackupMaxPerType, 1, 1000);
        foreach (var group in remaining.GroupBy(p => BackupCategory(Path.GetFileName(p))))
            foreach (var old in group.OrderByDescending(p => times[p]).Skip(maxPerType)) toDelete.Add(old);

        remaining = entries.Where(p => !toDelete.Contains(p)).ToList();
        var maxTotalMb = Math.Clamp(Config.BackupMaxTotalMb, 32, 102400);
        if (maxTotalMb > 0)
        {
            var sizes = remaining.ToDictionary(p => p, DirSizeBytes, StringComparer.OrdinalIgnoreCase);
            var total = sizes.Values.Sum();
            foreach (var oldest in remaining.OrderBy(p => times[p]))
            {
                if (total <= maxTotalMb * 1024L * 1024L || remaining.Count(p => !toDelete.Contains(p)) <= 1) break;
                toDelete.Add(oldest);
                total -= sizes[oldest];
            }
        }

        var deleted = 0; long freed = 0;
        foreach (var path in toDelete)
        {
            try
            {
                var size = DirSizeBytes(path);
                if (Directory.Exists(path)) DeleteDirectorySafe(path);
                else if (File.Exists(path)) File.Delete(path);
                if (!Directory.Exists(path) && !File.Exists(path)) { deleted++; freed += size; }
            }
            catch { /* 被占用的备份跳过 */ }
        }
        return (deleted, freed);
    }

    private (int Deleted, long Freed) CleanupCacheCore(bool clearAll, bool includeShaderCache)
    {
        var deleted = 0; long freed = 0;
        var retentionDays = Math.Clamp(Config.CacheRetentionDays, 1, 3650);
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        var activeThreshold = DateTime.UtcNow.AddMinutes(-10);
        try
        {
            if (Directory.Exists(NexusDownloadsDir))
            {
                foreach (var file in Directory.EnumerateFiles(NexusDownloadsDir, "*", SearchOption.AllDirectories).ToList())
                {
                    if (file.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) continue;
                    var info = new FileInfo(file);
                    if (info.LastWriteTimeUtc > activeThreshold) continue;
                    if (!clearAll && info.LastWriteTimeUtc >= cutoff) continue;
                    try { var size = info.Length; info.Delete(); deleted++; freed += size; } catch { }
                }
                try
                {
                    foreach (var dir in Directory.EnumerateDirectories(NexusDownloadsDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).ToList())
                        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir, true);
                }
                catch { }
            }
        }
        catch { }
        if (includeShaderCache)
        try
        {
            var shader = ShaderPaths().Output;
            if (!IsGameRunning() && File.Exists(shader))
            {
                var info = new FileInfo(shader);
                if (clearAll || info.LastWriteTimeUtc < cutoff)
                {
                    var size = info.Length;
                    info.Delete();
                    deleted++; freed += size;
                }
            }
        }
        catch { }
        return (deleted, freed);
    }

    public object GetStorageInfo()
    {
        var backupCount = Directory.Exists(Paths.BackupsDir) ? Directory.EnumerateFileSystemEntries(Paths.BackupsDir).Count() : 0;
        var downloadsBytes = DirSizeBytes(NexusDownloadsDir);
        var shaderPath = "";
        long shaderBytes = 0;
        try
        {
            shaderPath = ShaderPaths().Output;
            if (File.Exists(shaderPath)) shaderBytes = new FileInfo(shaderPath).Length;
        }
        catch { }
        return new
        {
            ok = true, dataDir = Paths.DataDir, backupDir = Paths.BackupsDir, downloadsDir = NexusDownloadsDir,
            exportsDir = Paths.ExportsDir, backupCount, backupBytes = DirSizeBytes(Paths.BackupsDir),
            downloadsBytes, shaderCachePath = shaderPath, shaderCacheBytes = shaderBytes, cacheBytes = downloadsBytes + shaderBytes,
            exportsBytes = DirSizeBytes(Paths.ExportsDir), lastCleanupAt = Config.LastCleanupAt ?? "",
            settings = new
            {
                enabled = Config.CleanupEnabled, intervalDays = Config.CleanupIntervalDays,
                backupRetentionDays = Config.BackupRetentionDays, cacheRetentionDays = Config.CacheRetentionDays,
                backupMaxPerType = Config.BackupMaxPerType, backupMaxTotalMb = Config.BackupMaxTotalMb,
            },
        };
    }

    public object SetCleanupSettings(bool? enabled, int? intervalDays, int? backupRetentionDays, int? cacheRetentionDays, int? backupMaxPerType, int? backupMaxTotalMb)
    {
        lock (_gate)
        {
            if (enabled.HasValue) Config.CleanupEnabled = enabled.Value;
            if (intervalDays.HasValue) Config.CleanupIntervalDays = Math.Clamp(intervalDays.Value, 1, 365);
            if (backupRetentionDays.HasValue) Config.BackupRetentionDays = Math.Clamp(backupRetentionDays.Value, 1, 3650);
            if (cacheRetentionDays.HasValue) Config.CacheRetentionDays = Math.Clamp(cacheRetentionDays.Value, 1, 3650);
            if (backupMaxPerType.HasValue) Config.BackupMaxPerType = Math.Clamp(backupMaxPerType.Value, 1, 1000);
            if (backupMaxTotalMb.HasValue) Config.BackupMaxTotalMb = Math.Clamp(backupMaxTotalMb.Value, 32, 102400);
            SaveConfig();
        }
        return GetStorageInfo();
    }

    public object RunStorageCleanup(bool backup, bool cache, bool aggressiveCache = false, bool includeShaderCache = true)
    {
        lock (_gate)
        {
            var b = backup ? CleanupBackupsCore() : (Deleted: 0, Freed: 0L);
            var c = cache ? CleanupCacheCore(aggressiveCache, includeShaderCache) : (Deleted: 0, Freed: 0L);
            Config.LastCleanupAt = IsoNow();
            SaveConfig();
            return new
            {
                ok = true, ran = true, backupsDeleted = b.Deleted, backupFreedBytes = b.Freed,
                cacheDeleted = c.Deleted, cacheFreedBytes = c.Freed, storage = GetStorageInfo(),
            };
        }
    }

    public object MaybeAutoCleanup()
    {
        lock (_gate)
        {
            if (!Config.CleanupEnabled) return new { ok = true, ran = false, reason = "disabled" };
            var due = true;
            if (DateTime.TryParse(Config.LastCleanupAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var last))
                due = (DateTime.Now - last).TotalDays >= Math.Max(1, Config.CleanupIntervalDays);
            if (!due) return new { ok = true, ran = false, reason = "not_due", lastCleanupAt = Config.LastCleanupAt };
            return RunStorageCleanup(true, true, false);
        }
    }
}
