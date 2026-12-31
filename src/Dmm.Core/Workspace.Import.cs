using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private static void ExtractZipSafe(string zipPath, string outDir)
    {
        var rootFull = Path.GetFullPath(outDir) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/')) continue;
            var destination = Path.GetFullPath(Path.Combine(outDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("压缩包包含越界路径: " + entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, true);
        }
    }

    private static void ExtractTarSafe(Stream tarStream, string outDir)
    {
        var rootFull = Path.GetFullPath(outDir) + Path.DirectorySeparatorChar;
        using var reader = new TarReader(tarStream, leaveOpen: true);
        TarEntry? entry;
        while ((entry = reader.GetNextEntry()) != null)
        {
            if (entry.EntryType is TarEntryType.Directory or TarEntryType.GlobalExtendedAttributes) continue;
            var rel = (entry.Name ?? "").Replace('\\', '/').TrimStart('/');
            if (rel.Length == 0) continue;
            var destination = Path.GetFullPath(Path.Combine(outDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("压缩包包含越界路径: " + entry.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (entry.DataStream != null)
            {
                using var fs = File.Create(destination);
                entry.DataStream.CopyTo(fs);
            }
        }
    }

    private static string? FindArchiveTool(params string[] names)
    {
        foreach (var n in names)
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try
                {
                    var p = Path.Combine(dir.Trim(), n);
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
        }
        return null;
    }

    private static string ExtractArchiveToDir(string fileName, byte[] data, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var tempArchive = Path.Combine(outDir, "__archive" + ext);
        File.WriteAllBytes(tempArchive, data);
        try
        {
            if (ext == ".zip") ExtractZipSafe(tempArchive, outDir);
            else if (ext == ".tar")
            {
                using var fs = File.OpenRead(tempArchive);
                ExtractTarSafe(fs, outDir);
            }
            else if (ext is ".tar.gz" or ".tgz" or ".gz")
            {
                // Path.GetExtension(".tar.gz") returns ".gz"
                using var fs = File.OpenRead(tempArchive);
                using var gz = new GZipStream(fs, CompressionMode.Decompress);
                ExtractTarSafe(gz, outDir);
            }
            else if (ext is ".7z" or ".rar")
            {
                var tool = FindArchiveTool("7z.exe", "7za.exe") ?? FindArchiveTool("WinRAR.exe");
                if (tool == null) throw new NotSupportedException("解压 7z/rar 需要系统安装 7-Zip 或 WinRAR");
                var psi = new ProcessStartInfo(tool) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                if (Path.GetFileName(tool).StartsWith("WinRAR", StringComparison.OrdinalIgnoreCase)) { psi.ArgumentList.Add("x"); psi.ArgumentList.Add("-ibck"); psi.ArgumentList.Add("-y"); psi.ArgumentList.Add(tempArchive); psi.ArgumentList.Add(outDir + Path.DirectorySeparatorChar); }
                else { psi.ArgumentList.Add("x"); psi.ArgumentList.Add("-y"); psi.ArgumentList.Add("-o" + outDir); psi.ArgumentList.Add(tempArchive); }
                using var p = Process.Start(psi)!;
                p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
                if (!p.WaitForExit(120000) || p.ExitCode != 0) throw new InvalidOperationException("外部解压工具执行失败");
            }
            else throw new NotSupportedException("暂不支持该压缩格式: " + ext);
        }
        finally
        {
            try { File.Delete(tempArchive); } catch { }
        }
        var nested = Directory.EnumerateFiles(outDir, "*.tar", SearchOption.TopDirectoryOnly).FirstOrDefault();
        if (ext == ".gz" && nested != null)
        {
            using var fs = File.OpenRead(nested);
            ExtractTarSafe(fs, outDir);
            File.Delete(nested);
        }
        return outDir;
    }

    private static string? FindPackRoot(string extracted)
    {
        if (Directory.Exists(Path.Combine(extracted, "mods"))) return extracted;
        foreach (var d in Directory.EnumerateDirectories(extracted))
            if (Directory.Exists(Path.Combine(d, "mods"))) return d;
        return null;
    }

    public object ImportArchive(string fileName, byte[] data, string mode = "auto", string? targetModName = null) => WithWriteGuard<object>(() =>
    {
        if (!GameDirValid) return (object)new { ok = false, error = "请先设置正确的游戏目录" };
        var tempRoot = Path.Combine(Path.GetTempPath(), "dmm_tauri_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            ExtractArchiveToDir(fileName, data, tempRoot);
            var files = Directory.EnumerateFiles(tempRoot, "*", SearchOption.AllDirectories).ToList();
            if (files.Count == 0) return new { ok = false, error = "压缩包为空" };
            var packRoot = FindPackRoot(tempRoot);
            if (packRoot != null)
            {
                var result = ImportPackFromDir(packRoot, Path.GetFileNameWithoutExtension(fileName), mode);
                return result;
            }
            // 单 mod：根目录直接含 .mod 或唯一顶层目录
            var topDirs = Directory.EnumerateDirectories(tempRoot).ToList();
            var topFiles = Directory.EnumerateFiles(tempRoot).ToList();
            string modRoot;
            string modName;
            if (topDirs.Count == 1 && topFiles.Count == 0) { modRoot = topDirs[0]; modName = Path.GetFileName(modRoot); }
            else if (topDirs.Count == 1 && topFiles.All(f => Path.GetFileName(f).Equals("readme.txt", StringComparison.OrdinalIgnoreCase))) { modRoot = topDirs[0]; modName = Path.GetFileName(modRoot); }
            else { modRoot = tempRoot; modName = Path.GetFileNameWithoutExtension(fileName); }
            if (!string.IsNullOrWhiteSpace(targetModName)) modName = targetModName.Trim();
            modName = modName.Trim();
            if (string.IsNullOrWhiteSpace(modName) || modName.Length > 120) return new { ok = false, error = "无法识别 mod 名称" };
            var dest = Path.Combine(ModsDir, modName);
            var existed = Directory.Exists(dest);
            if (existed)
            {
                var bak = Path.Combine(Paths.BackupsDir, $"replaced_mods_{NowStamp()}", modName);
                CopyDirectory(dest, bak);
                DeleteDirectorySafe(dest);
            }
            CopyDirectory(modRoot, dest);
            var state = GetDmfState();
            return new { ok = true, type = "mod", mod = modName, updated = existed, message = $"✓ {modName} 已导入" + (state.Installed ? "" : "（请先安装 DMF 组件）") };
        }
        catch (Exception ex) { return new { ok = false, error = "导入失败: " + ex.Message }; }
        finally { try { DeleteDirectorySafe(tempRoot); } catch { } }
    });

    private object ImportPackFromDir(string packRoot, string fallbackName, string requestedMode)
    {
        lock (_gate)
        {
            var packModsDir = Path.Combine(packRoot, "mods");
            var packModDirs = Directory.EnumerateDirectories(packModsDir).Where(d => !Constants.SystemMods.Contains(Path.GetFileName(d)) && File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint) == false).ToList();
            var packNames = packModDirs.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Cast<string>().ToList();
            var mode = requestedMode is "replace" or "merge" or "mods_only" ? requestedMode : "replace";
            var backup = CreateBackup("pack", "before_import");
            var packOrderFile = Path.Combine(packModsDir, "mod_load_order.txt");
            if (!File.Exists(packOrderFile)) packOrderFile = Path.Combine(packRoot, "mod_load_order.txt");
            var packEntries = File.Exists(packOrderFile) ? ParseLoadOrder(File.ReadAllText(packOrderFile, Encoding.UTF8), packNames) : new List<LoadOrderEntry>();
            var packEnabled = EnabledNames(packEntries).Where(n => packNames.Contains(n, StringComparer.Ordinal)).ToList();
            var currentEntries = ReadLoadOrder();
            var currentEnabled = EnabledNames(currentEntries);
            var currentKnown = currentEntries.Where(e => e.IsModLike).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
            int added = 0, updated = 0, removed = 0;
            if (mode == "replace")
            {
                // 自管 mod 常直接在游戏目录里调试；换包删除旧 mods 前先同步到管理器库，避免丢失最新改动
                SyncMyModsBeforeDestructiveChange();
                if (Directory.Exists(ModsDir))
                {
                    foreach (var d in Directory.EnumerateDirectories(ModsDir).ToList())
                    {
                        var n = Path.GetFileName(d);
                        if (Constants.SystemMods.Contains(n) || n.Contains(".bak_")) continue;
                        try { DeleteDirectorySafe(d); removed++; } catch { }
                    }
                }
                foreach (var d in packModDirs)
                {
                    var n = Path.GetFileName(d);
                    CopyDirectory(d, Path.Combine(ModsDir, n));
                    added++;
                }
                if (File.Exists(packOrderFile))
                {
                    // 仅保留包内存在的 mod 条目和独立注释，保留原注释空格
                    var outEntries = NormalizeEntries(packEntries).Where(e => !e.IsModLike || e.Name == "dmf" || e.Name == "base" || packNames.Contains(e.Name, StringComparer.Ordinal)).ToList();
                    WriteLoadOrder(outEntries);
                }
                else
                {
                    var entries = new List<LoadOrderEntry> { new() { Kind = "comment", Raw = "-- 由整合包导入生成（原清单已备份）" } };
                    entries.AddRange(packNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => new LoadOrderEntry { Kind = "mod", Raw = n, Name = n }));
                    WriteLoadOrder(entries);
                }
            }
            else
            {
                foreach (var d in packModDirs)
                {
                    var n = Path.GetFileName(d);
                    var dest = Path.Combine(ModsDir, n);
                    var existed = Directory.Exists(dest);
                    CopyDirectory(d, dest);
                    if (existed) updated++; else added++;
                }
                if (mode == "merge")
                {
                    var target = currentEnabled.Concat(packEnabled).Where(n => Directory.Exists(Path.Combine(ModsDir, n))).Distinct(StringComparer.Ordinal).ToList();
                    SetLoadOrder(target);
                }
                else // mods_only：不改已有清单、启停、额外 mod 与顺序；新 mod 只写 --name 停用
                {
                    var entries = NormalizeEntries(currentEntries);
                    var newNames = packNames.Where(n => !currentKnown.Contains(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                    foreach (var n in newNames)
                    {
                        // 包内清单若标注了说明，一并保留为行尾注释
                        var note = packEntries.FirstOrDefault(e => e.IsModLike && e.Name == n)?.Annotation ?? "";
                        var raw = "--" + n + (note.Length > 0 ? "    " + note : "");
                        entries.Add(new LoadOrderEntry { Kind = "disabled", Raw = raw, Name = n, Annotation = note });
                    }
                    if (newNames.Count > 0) WriteLoadOrder(entries);
                }
            }
            return (object)new
            {
                ok = true, type = "pack", mode, pack = fallbackName, added, updated, removed,
                backupId = backup.Id, enabled = ReadLoadOrder().Count(e => e.IsEnabled),
                message = $"整合包导入完成（{ModeLabel(mode)}：新增 {added}，更新 {updated}，移除 {removed}）",
            };
        }
    }

    private static string ModeLabel(string mode) => mode switch { "replace" => "替换", "merge" => "合并", "mods_only" => "仅更新/新增", _ => mode };

    public object ExportPack(string mode = "enabled")
    {
        lock (_gate)
        {
            if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
            mode = mode is "enabled" or "all" or "list" ? mode : "enabled";
            Directory.CreateDirectory(Paths.ExportsDir);
            var stamp = NowTsForFile();
            var zipName = $"DMM_{mode}_{stamp}.zip";
            var zipPath = Path.Combine(Paths.ExportsDir, zipName);
            var entries = NormalizeEntries(ReadLoadOrder());
            var enabled = EnabledNames(entries).Where(n => Directory.Exists(Path.Combine(ModsDir, n))).ToList();
            var exportedMods = new List<string>();
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                if (mode != "list")
                {
                    var names = mode == "enabled" ? enabled : KnownModNames().Where(n => !Constants.SystemMods.Contains(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                    foreach (var n in names)
                    {
                        var dir = Path.Combine(ModsDir, n);
                        if (!Directory.Exists(dir)) continue;
                        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                        {
                            var rel = Path.GetRelativePath(ModsDir, file).Replace('\\', '/');
                            zip.CreateEntryFromFile(file, "mods/" + rel, CompressionLevel.Optimal);
                        }
                        exportedMods.Add(n);
                    }
                }
                // 导出的清单包含启用的 mod，并保留唯一备注模型里的行尾备注；停用行与独立说明不进入导出清单
                var list = mode == "list" ? enabled : exportedMods.Where(enabled.Contains).ToList();
                var noteByName = entries.Where(e => e.IsEnabled).GroupBy(e => e.Name, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => (g.First().Annotation ?? "").Trim(), StringComparer.Ordinal);
                var sb = new StringBuilder("-- DMM Tauri 导出清单\n");
                foreach (var n in list)
                {
                    var nt = noteByName.TryGetValue(n, out var v) ? v : "";
                    sb.AppendLine(nt.Length > 0 ? n + "    " + nt : n);
                }
                var entry = zip.CreateEntry("mod_load_order.txt", CompressionLevel.Optimal);
                using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                sw.Write(sb.ToString());
            }
            return new { ok = true, path = zipPath, name = zipName, mods = exportedMods.Count, mode, sizeBytes = new FileInfo(zipPath).Length, message = $"已导出到 {zipPath}" };
        }
    }

    private static string NowTsForFile() => DateTime.Now.ToString("yyyyMMdd_HHmmss");

    public object DeleteMod(string name) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var safe = Path.GetFileName(name);
            if (safe.Length == 0 || safe != name || Constants.SystemMods.Contains(safe)) return (object)new { ok = false, error = "无效的 mod 名称" };
            var dir = Path.Combine(ModsDir, safe);
            if (!Directory.Exists(dir)) return new { ok = false, error = "mod 目录不存在" };
            // 可恢复删除：移入 backups/removed_<时间戳>/<mod名>
            var destRoot = Path.Combine(Paths.BackupsDir, "removed_" + NowStamp());
            Directory.CreateDirectory(destRoot);
            var dest = Path.Combine(destRoot, safe);
            Directory.Move(dir, dest);
            var entries = NormalizeEntries(ReadLoadOrder()).Where(e => !(e.IsModLike && e.Name == safe)).ToList();
            WriteLoadOrder(entries);
            return new { ok = true, message = $"已移到备份目录（可找回）: {safe}", backup = dest };
        }
    });
}
