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

    public object ImportArchive(string fileName, byte[] data, string mode = "auto", string? targetModName = null, string? listMode = null, string? folderMode = null) => WithWriteGuard<object>(() =>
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
                return ImportPackFromDir(packRoot, Path.GetFileNameWithoutExtension(fileName), mode, listMode, folderMode);

            // 单 mod：根目录直接含 .mod 或唯一顶层目录。
            // 显式 listMode/folderMode 时完全按用户选择执行；旧调用（未传两参数）保持原行为：单 mod 只覆盖自身目录、不改清单。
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
            var explicitList = listMode is "replace" or "merge" or "keep";
            var effectiveList = explicitList ? listMode! : "keep";
            var effectiveFolder = folderMode is "replace" or "merge" or "keep" ? folderMode! : (mode == "replace" ? "replace" : "merge");
            var dest = Path.Combine(ModsDir, modName);
            var existed = Directory.Exists(dest);
            var folderChanged = false;
            if (effectiveFolder == "replace")
            {
                CreateBackup("pack", "before_single_import_replace");
                SyncMyModsBeforeDestructiveChange();
                if (Directory.Exists(ModsDir))
                {
                    foreach (var d in Directory.EnumerateDirectories(ModsDir).ToList())
                    {
                        var n = Path.GetFileName(d);
                        if (Constants.SystemMods.Contains(n) || n.Contains(".bak_")) continue;
                        try { DeleteDirectorySafe(d); } catch { }
                    }
                }
                CopyDirectory(modRoot, dest);
                folderChanged = true;
            }
            else if (effectiveFolder == "merge")
            {
                if (existed)
                {
                    var bak = Path.Combine(Paths.BackupsDir, $"replaced_mods_{NowStamp()}", modName);
                    CopyDirectory(dest, bak);
                    DeleteDirectorySafe(dest);
                }
                CopyDirectory(modRoot, dest);
                folderChanged = true;
            }
            // folderMode == keep：模组文件夹原样保留，不写入任何文件
            var listChanged = false;
            if (effectiveList == "replace")
            {
                var entries = new List<LoadOrderEntry>
                {
                    new() { Kind = "comment", Raw = "-- 由单模组导入生成（原清单已备份）" },
                    new() { Kind = "mod", Raw = modName, Name = modName },
                };
                WriteLoadOrder(entries);
                listChanged = true;
            }
            else if (effectiveList == "merge")
            {
                var entries = NormalizeEntries(ReadLoadOrder());
                var idx = entries.FindIndex(e => e.IsModLike && e.Name == modName);
                if (idx >= 0) entries[idx] = EnableEntry(entries[idx]);
                else entries.Add(new LoadOrderEntry { Kind = "mod", Raw = modName, Name = modName });
                WriteLoadOrder(entries);
                listChanged = true;
            }
            var warnings = MissingEnabledWarnings();
            var dmf = GetDmfState();
            var message = effectiveFolder switch
            {
                "replace" => $"✓ {modName} 已导入（模组文件夹：替换原有；清单：{ListModeLabel(effectiveList)}）",
                "merge" => $"✓ {modName} 已导入（模组文件夹：合并覆盖；清单：{ListModeLabel(effectiveList)}）",
                _ => $"已保留原有模组文件夹，未写入 {modName}（清单：{ListModeLabel(effectiveList)}）",
            };
            if (!dmf.Installed) message += "（请先安装 DMF 组件）";
            return new
            {
                ok = true, type = "mod", mod = modName, updated = existed && folderChanged, listMode = effectiveList, folderMode = effectiveFolder,
                folderChanged, listChanged, warnings, message,
            };
        }
        catch (Exception ex) { return new { ok = false, error = "导入失败: " + ex.Message }; }
        finally { try { DeleteDirectorySafe(tempRoot); } catch { } }
    });

    private List<string> MissingEnabledWarnings()
    {
        var warnings = new List<string>();
        foreach (var n in EnabledNames(ReadLoadOrder()))
            if (!Constants.SystemMods.Contains(n) && !Directory.Exists(Path.Combine(ModsDir, n)))
                warnings.Add($"清单中启用的 {n} 在 mods 目录中不存在");
        return warnings;
    }

    private static readonly string[] ListModes = { "replace", "merge", "keep", "keep_append_disabled" };
    private static readonly string[] FolderModes = { "replace", "merge", "keep" };

    /// <summary>把整合包内的备注（行尾注释与 mod_notes.json）导入独立备注库；替换清单时覆盖，其余模式只补全本地没有的备注。</summary>
    private void ImportPackNotes(string packRoot, List<LoadOrderEntry> packEntries, string listMode)
    {
        var incoming = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in packEntries)
        {
            if (!e.IsModLike) continue;
            var name = (e.Name ?? "").Trim();
            var note = CleanNoteText(e.Annotation);
            if (name.Length > 0 && note.Length > 0) incoming[name] = note;
        }
        foreach (var candidate in new[] { Path.Combine(packRoot, "mod_notes.json"), Path.Combine(packRoot, "mods", "mod_notes.json") })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var loaded = JsonDefaults.FromJson<Dictionary<string, string>>(StripBom(File.ReadAllText(candidate, Encoding.UTF8)));
                if (loaded == null) continue;
                foreach (var kv in loaded)
                {
                    var name = (kv.Key ?? "").Trim();
                    var note = CleanNoteText(kv.Value);
                    if (name.Length > 0 && note.Length > 0) incoming[name] = note;
                }
            }
            catch { /* 单个人为损坏的备注文件不阻止导入 */ }
        }
        if (incoming.Count == 0) return;
        var notes = LoadNotes();
        var changed = false;
        foreach (var kv in incoming)
        {
            if (listMode == "replace" || !notes.TryGetValue(kv.Key, out var current) || string.IsNullOrWhiteSpace(current))
            {
                notes[kv.Key] = kv.Value;
                changed = true;
            }
        }
        if (changed) SaveNotes(notes);
    }

    private object ImportPackFromDir(string packRoot, string fallbackName, string requestedMode, string? requestedListMode = null, string? requestedFolderMode = null)
    {
        lock (_gate)
        {
            var packModsDir = Path.Combine(packRoot, "mods");
            var packModDirs = Directory.EnumerateDirectories(packModsDir).Where(d => !Constants.SystemMods.Contains(Path.GetFileName(d)) && File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint) == false).ToList();
            var packNames = packModDirs.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Cast<string>().ToList();
            if (packNames.Count == 0) return new { ok = false, error = "整合包 mods 目录里没有可导入的模组" };
            // 旧 mode 的兼容映射：mods_only = 清单只追加新 mod 的停用行 + 文件夹合并；显式 listMode/folderMode 优先。
            var legacyList = requestedMode == "merge" ? "merge" : requestedMode == "mods_only" ? "keep_append_disabled" : "replace";
            var legacyFolder = requestedMode is "merge" or "mods_only" ? "merge" : "replace";
            var listMode = ListModes.Contains(requestedListMode) ? requestedListMode! : legacyList;
            var folderMode = FolderModes.Contains(requestedFolderMode) ? requestedFolderMode! : legacyFolder;
            var packOrderFile = Path.Combine(packModsDir, "mod_load_order.txt");
            if (!File.Exists(packOrderFile)) packOrderFile = Path.Combine(packRoot, "mod_load_order.txt");
            var packHasOrder = File.Exists(packOrderFile);
            var packEntries = packHasOrder ? ParseLoadOrder(File.ReadAllText(packOrderFile, Encoding.UTF8), packNames) : new List<LoadOrderEntry>();
            var currentEntries = NormalizeEntries(ReadLoadOrder());
            var currentKnown = currentEntries.Where(e => e.IsModLike).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
            // 合并时需把“已安装但未写入清单（表现为停用）”的本地 Mod 也视为已存在，不能用包内启用状态把它重新启用。
            var installedBeforeImport = KnownModNames().ToHashSet(StringComparer.Ordinal);
            ImportPackNotes(packRoot, packEntries, listMode);
            if (listMode == "keep" && folderMode == "keep")
                return new
                {
                    ok = true, type = "pack", mode = requestedMode, pack = fallbackName, listMode, folderMode,
                    added = 0, updated = 0, removed = 0, folderChanged = false, listChanged = false, warnings = Array.Empty<string>(),
                    backupId = "", enabled = EnabledNames(currentEntries).Count,
                    message = "已保留原有加载清单和模组文件夹，未做任何修改",
                };

            var backup = CreateBackup("pack", "before_import");
            int added = 0, updated = 0, removed = 0;
            var folderChanged = false;
            if (folderMode == "replace")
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
                    CopyDirectory(d, Path.Combine(ModsDir, Path.GetFileName(d)));
                    added++;
                }
                folderChanged = true;
            }
            else if (folderMode == "merge")
            {
                foreach (var d in packModDirs)
                {
                    var n = Path.GetFileName(d);
                    var dest = Path.Combine(ModsDir, n);
                    var existed = Directory.Exists(dest);
                    CopyDirectory(d, dest);
                    if (existed) updated++; else added++;
                }
                folderChanged = true;
            }
            // folderMode == keep：不改动游戏 mods 里的任何文件。

            var listChanged = false;
            if (listMode == "replace")
            {
                if (File.Exists(packOrderFile))
                {
                    // 清单「替换」严格采用包内清单本身：保留其中的所有模组条目、启停状态、行尾备注与独立注释（即使某条目未随包附带目录，也会由警告提示）。
                    WriteLoadOrder(NormalizeEntries(packEntries));
                }
                else
                {
                    var entries = new List<LoadOrderEntry> { new() { Kind = "comment", Raw = "-- 由整合包导入生成（原清单已备份）" } };
                    entries.AddRange(packNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => new LoadOrderEntry { Kind = "mod", Raw = n, Name = n }));
                    WriteLoadOrder(entries);
                }
                listChanged = true;
            }
            else if (listMode == "merge")
            {
                var entries = NormalizeEntries(currentEntries);
                var imported = packHasOrder
                    ? packEntries.Where(e => e.IsModLike && (e.Name == "dmf" || e.Name == "base" || packNames.Contains(e.Name, StringComparer.Ordinal))).ToList()
                    : packNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => new LoadOrderEntry { Kind = "mod", Raw = n, Name = n }).ToList();
                foreach (var ie in imported)
                {
                    var idx = entries.FindIndex(e => e.IsModLike && e.Name == ie.Name);
                    if (idx >= 0)
                    {
                        var existing = entries[idx];
                        // 合并规则：重叠的 Mod 启用/停用与备注优先保留本地状态，仅当本地没有备注时补上包内备注；
                        // 相对加载顺序在下方按包内清单统一同步。
                        if (string.IsNullOrWhiteSpace(existing.Annotation) && !string.IsNullOrWhiteSpace(ie.Annotation))
                            WithAnnotation(existing, ie.Annotation);
                        entries[idx] = existing;
                    }
                    else if (ie.Name != "base" && ie.Name != "dmf" && installedBeforeImport.Contains(ie.Name))
                    {
                        // 本地已安装但不在当前清单（即停用）：包内启用条目不能把它重新启用；
                        // 包内本身也是停用的条目可以补入停用行（仅补充包内备注，状态仍为停用）。
                        if (!ie.IsEnabled) entries.Add(ie.Clone());
                    }
                    else entries.Add(ie.Clone());
                }
                if (packHasOrder) entries = ReorderByPackWithLocalExtras(entries, imported);
                WriteLoadOrder(entries);
                listChanged = true;
            }
            else if (listMode == "keep_append_disabled")
            {
                // 旧版 mods_only 兼容：不改已有行、启停与顺序，只为新 mod 追加停用行并带包内备注。
                var entries = NormalizeEntries(currentEntries);
                var newNames = packNames.Where(n => !currentKnown.Contains(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var n in newNames)
                {
                    var note = packEntries.FirstOrDefault(e => e.IsModLike && e.Name == n)?.Annotation ?? "";
                    entries.Add(WithAnnotation(new LoadOrderEntry { Kind = "disabled", Name = n }, note));
                }
                if (newNames.Count > 0) { WriteLoadOrder(entries); listChanged = true; }
            }
            // listMode == keep：不写加载清单，原有启停/顺序/备注完全不动。

            var warnings = MissingEnabledWarnings();
            var message = $"整合包导入完成（清单：{ListModeLabel(listMode)}；文件夹：{FolderModeLabel(folderMode)}；新增 {added}，更新 {updated}，移除 {removed}）";
            if (listMode == "keep") message += " · 原清单未改动";
            if (folderMode == "keep") message += " · 原模组文件夹未改动";
            return (object)new
            {
                ok = true, type = "pack", mode = requestedMode, pack = fallbackName, listMode, folderMode, added, updated, removed,
                folderChanged, listChanged, warnings, backupId = backup.Id, enabled = EnabledNames(ReadLoadOrder()).Count, message,
            };
        }
    }

    private static string ModeLabel(string mode) => mode switch { "replace" => "替换", "merge" => "合并", "mods_only" => "仅更新/新增", _ => mode };
    private static string ListModeLabel(string mode) => mode switch { "replace" => "替换", "merge" => "合并", "keep" => "保留原有", "keep_append_disabled" => "保留原有并追加新模组停用行", _ => mode };
    private static string FolderModeLabel(string mode) => mode switch { "replace" => "替换", "merge" => "合并", "keep" => "保留原有", _ => mode };

    /// <summary>
    /// 合并清单时按包内顺序重排包内涉及的 Mod；未出现在包内的本地 Mod 保持原位置与相对顺序，避免系统项（dmf/base）被挤走。
    /// </summary>
    private static List<LoadOrderEntry> ReorderByPackWithLocalExtras(List<LoadOrderEntry> entries, List<LoadOrderEntry> imported)
    {
        var packNames = imported.Where(e => e.IsModLike && !string.IsNullOrEmpty(e.Name)).Select(e => e.Name).Distinct(StringComparer.Ordinal).ToList();
        if (packNames.Count == 0) return entries;
        var packSet = packNames.ToHashSet(StringComparer.Ordinal);
        var byName = entries.Where(e => e.IsModLike && !string.IsNullOrEmpty(e.Name))
            .GroupBy(e => e.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var slots = new List<int>();
        for (var i = 0; i < entries.Count; i++)
            if (entries[i].IsModLike && !string.IsNullOrEmpty(entries[i].Name) && packSet.Contains(entries[i].Name)) slots.Add(i);
        var orderedPack = packNames.Where(byName.ContainsKey).Select(n => byName[n]).ToList();
        var result = new List<LoadOrderEntry>(entries);
        for (var i = 0; i < Math.Min(slots.Count, orderedPack.Count); i++) result[slots[i]] = orderedPack[i];
        for (var i = slots.Count; i < orderedPack.Count; i++) result.Add(orderedPack[i]);
        return NormalizeEntries(result);
    }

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
            var modEntries = entries.Where(e => e.IsModLike && !string.IsNullOrEmpty(e.Name)).ToList();
            var installed = KnownModNames().Where(n => !Constants.SystemMods.Contains(n)).ToList();
            var installedSet = installed.ToHashSet(StringComparer.Ordinal);
            var exportedMods = new List<string>();
            if (mode == "enabled")
            {
                exportedMods = modEntries.Where(e => e.IsEnabled && Directory.Exists(Path.Combine(ModsDir, e.Name))).Select(e => e.Name).Distinct(StringComparer.Ordinal).ToList();
            }
            else if (mode == "all")
            {
                // 严格按当前加载顺序收集，未写入清单但已安装的 Mod 以停用行追加到末尾。
                foreach (var e in modEntries)
                    if (installedSet.Contains(e.Name) && !exportedMods.Contains(e.Name)) exportedMods.Add(e.Name);
                foreach (var n in installed.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                    if (!exportedMods.Contains(n)) exportedMods.Add(n);
            }
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var n in exportedMods)
                {
                    var dir = Path.Combine(ModsDir, n);
                    if (!Directory.Exists(dir)) continue;
                    foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(ModsDir, file).Replace('\\', '/');
                        zip.CreateEntryFromFile(file, "mods/" + rel, CompressionLevel.Optimal);
                    }
                }
                // 导出包保留完整加载顺序与启停状态；启用行只写 Mod 名，停用行允许带备注，备注另存 mod_notes.json。
                var packOrder = new List<LoadOrderEntry>
                {
                    new() { Kind = "comment", Raw = "-- Mourningstar 导出清单" },
                };
                if (mode == "list")
                {
                    foreach (var e in modEntries.Where(e => e.IsEnabled))
                        packOrder.Add(new LoadOrderEntry { Kind = "mod", Raw = e.Name, Name = e.Name });
                }
                else
                {
                    var exportedSet = exportedMods.ToHashSet(StringComparer.Ordinal);
                    foreach (var e in modEntries)
                    {
                        if (!exportedSet.Contains(e.Name)) continue;
                        if (mode == "enabled" && !e.IsEnabled) continue;
                        packOrder.Add(e.Clone());
                    }
                    if (mode == "all")
                    {
                        var listed = packOrder.Where(e => e.IsModLike).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
                        foreach (var n in exportedMods.Where(n => !listed.Contains(n)))
                            packOrder.Add(new LoadOrderEntry { Kind = "disabled", Raw = "--" + n, Name = n });
                    }
                }
                var orderText = RenderLoadOrder(packOrder);
                var entry = zip.CreateEntry("mod_load_order.txt", CompressionLevel.Optimal);
                using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false))) sw.Write(orderText);
                var store = LoadNotes();
                var noteScope = mode == "list" ? EnabledNames(entries) : exportedMods;
                var exportNotes = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var n in noteScope) if (store.TryGetValue(n, out var nt) && !string.IsNullOrWhiteSpace(nt)) exportNotes[n] = nt;
                var noteEntry = zip.CreateEntry("mod_notes.json", CompressionLevel.Optimal);
                using var nw = new StreamWriter(noteEntry.Open(), new UTF8Encoding(false));
                nw.Write(JsonDefaults.ToJson(exportNotes));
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
