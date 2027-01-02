using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dmm.Core;

public sealed partial class Workspace
{
    public List<string> KnownModNames()
    {
        var names = new List<string>();
        try
        {
            if (!Directory.Exists(ModsDir)) return names;
            foreach (var d in Directory.EnumerateDirectories(ModsDir))
            {
                var n = Path.GetFileName(d);
                if (!string.IsNullOrWhiteSpace(n) && !n.Contains(".bak_")) names.Add(n);
            }
        }
        catch { /* 扫描失败按空表处理 */ }
        return names;
    }

    public static (string Name, string Note) SplitModAndNote(string content, IEnumerable<string> knownNames)
    {
        foreach (var name in knownNames.Where(n => !string.IsNullOrEmpty(n) && n == n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length).ThenBy(n => n, StringComparer.Ordinal))
        {
            if (content.Equals(name, StringComparison.OrdinalIgnoreCase) || (content.StartsWith(name, StringComparison.OrdinalIgnoreCase) && content.Length > name.Length && char.IsWhiteSpace(content[name.Length])))
                return (name, content[name.Length..].Trim());
        }
        var idx = 0;
        while (idx < content.Length && !char.IsWhiteSpace(content[idx])) idx++;
        var first = content[..idx];
        var rest = idx < content.Length ? content[idx..].Trim() : "";
        return (first, rest);
    }

    public static string StripBom(string text) => text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

    public static List<LoadOrderEntry> ParseLoadOrder(string text, IEnumerable<string>? knownNames = null)
    {
        var known = (knownNames ?? Array.Empty<string>()).ToList();
        var entries = new List<LoadOrderEntry>();
        var normalized = StripBom(text).Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        foreach (var raw in lines)
        {
            var left = raw.TrimStart();
            if (left.Trim().Length == 0) { entries.Add(new LoadOrderEntry { Kind = "blank", Raw = raw }); continue; }
            var stripped = left.TrimEnd();
            if (stripped.StartsWith("--", StringComparison.Ordinal))
            {
                var body = stripped[2..];
                if (body.Length == 0 || char.IsWhiteSpace(body[0])) { entries.Add(new LoadOrderEntry { Kind = "comment", Raw = raw }); continue; }
                var (disabledName, disabledNote) = SplitModAndNote(body, known);
                if (!HasAlnumOrUnderscore(disabledName)) { entries.Add(new LoadOrderEntry { Kind = "comment", Raw = raw }); continue; }
                entries.Add(new LoadOrderEntry { Kind = "disabled", Raw = raw, Name = disabledName, Annotation = disabledNote });
            }
            else
            {
                var (name, note) = SplitModAndNote(stripped, known);
                entries.Add(new LoadOrderEntry { Kind = "mod", Raw = raw, Name = name, Annotation = note });
            }
        }
        return entries;
    }

    public string RawLoadOrder()
    {
        try { return File.Exists(LoadOrderFile) ? StripBom(File.ReadAllText(LoadOrderFile, Encoding.UTF8)) : ""; }
        catch { return ""; }
    }

    public List<LoadOrderEntry> ReadLoadOrder(IEnumerable<string>? knownNames = null) =>
        ParseLoadOrder(RawLoadOrder(), knownNames ?? KnownModNames());

    public static List<LoadOrderEntry> NormalizeEntries(IEnumerable<LoadOrderEntry> entries)
    {
        var output = new List<LoadOrderEntry>();
        var positions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in entries)
        {
            var e = source.Clone();
            if (!e.IsModLike) { output.Add(e); continue; }
            if (string.IsNullOrEmpty(e.Name)) continue;
            if (!positions.TryGetValue(e.Name, out var pos)) { positions[e.Name] = output.Count; output.Add(e); }
            else if (e.Kind == "mod" && output[pos].Kind != "mod")
            {
                e.Raw = e.Raw.TrimStart();
                output[pos] = e;
            }
        }
        return output;
    }

    public static string RenderLoadOrder(IEnumerable<LoadOrderEntry> entries)
    {
        var normalized = NormalizeEntries(entries);
        // 暗潮 Mod Loader 会解析启用行行尾内容：启用行必须只有 Mod 名，不能带备注/中文；
        // 只有被注释掉的停用行（--ModName）才允许在行尾携带说明。
        var text = string.Join("\n", normalized.Select(e =>
        {
            if (e.Kind == "mod") return e.Name;
            if (e.Kind == "disabled")
            {
                var note = CleanNoteText(e.Annotation);
                return "--" + e.Name + (note.Length > 0 ? "    " + note : "");
            }
            return e.Raw.TrimEnd('\r', '\n');
        })).TrimEnd('\n');
        return text + "\n";
    }

    private readonly object _notesGate = new();

    /// <summary>备注独立持久化的位置：数据目录/mod_notes.json（不写入游戏 Mod Loader 的启用行）。</summary>
    private Dictionary<string, string> LoadNotes()
    {
        lock (_notesGate)
        {
            try
            {
                if (!File.Exists(Paths.NotesFile)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var raw = StripBom(File.ReadAllText(Paths.NotesFile, Encoding.UTF8));
                var parsed = JsonDefaults.FromJson<Dictionary<string, string>>(raw) ?? new Dictionary<string, string>();
                var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in parsed)
                {
                    var name = (kv.Key ?? "").Trim();
                    var note = CleanNoteText(kv.Value);
                    if (name.Length > 0 && note.Length > 0) result[name] = note;
                }
                return result;
            }
            catch { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
        }
    }

    private void SaveNotes(Dictionary<string, string> notes)
    {
        lock (_notesGate)
        {
            Directory.CreateDirectory(Paths.DataDir);
            var clean = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in notes)
            {
                var name = (kv.Key ?? "").Trim();
                var note = CleanNoteText(kv.Value);
                if (name.Length > 0 && note.Length > 0) clean[name] = note;
            }
            var ordered = clean.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            var tmp = Paths.NotesFile + ".tmp";
            File.WriteAllText(tmp, JsonDefaults.ToJson(ordered), new UTF8Encoding(false));
            File.Move(tmp, Paths.NotesFile, true);
        }
    }

    private Dictionary<string, string> EffectiveNotes(IEnumerable<LoadOrderEntry> entries)
    {
        var result = new Dictionary<string, string>(AnnotationByName(entries), StringComparer.OrdinalIgnoreCase);
        foreach (var kv in LoadNotes()) result[kv.Key] = kv.Value;
        return result;
    }

    public static List<string> EnabledNames(IEnumerable<LoadOrderEntry> entries) =>
        NormalizeEntries(entries).Where(e => e.IsEnabled).Select(e => e.Name).ToList();

    public static Dictionary<string, string> AnnotationByName(IEnumerable<LoadOrderEntry> entries)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in NormalizeEntries(entries))
            if (e.IsModLike && !string.IsNullOrEmpty(e.Annotation) && !result.ContainsKey(e.Name))
                result[e.Name] = e.Annotation;
        return result;
    }

    private void BackupLoadOrderFile()
    {
        if (!File.Exists(LoadOrderFile)) return;
        try
        {
            Directory.CreateDirectory(Paths.BackupsDir);
            var dest = Path.Combine(Paths.BackupsDir, $"mod_load_order.{DateTime.Now:yyyyMMdd_HHmmss_fff}.bak");
            File.Copy(LoadOrderFile, dest, true);
            foreach (var old in Directory.EnumerateFiles(Paths.BackupsDir, "mod_load_order.*.bak").OrderBy(f => f, StringComparer.Ordinal).SkipLast(20).ToList())
                try { File.Delete(old); } catch { }
        }
        catch { /* 备份失败不阻断保存 */ }
    }

    public void WriteLoadOrder(IEnumerable<LoadOrderEntry> entries)
    {
        if (!Directory.Exists(ModsDir)) throw new DirectoryNotFoundException("游戏 mods 目录不存在，请先设置正确的游戏目录");
        BackupLoadOrderFile();
        var normalized = NormalizeEntries(entries);
        var notes = LoadNotes();
        var notesChanged = false;
        foreach (var e in normalized)
        {
            if (!e.IsModLike) continue;
            var inline = CleanNoteText(e.Annotation);
            if (inline.Length > 0)
            {
                // 旧清单/导入包的行尾备注只在新备注库没有该 Mod 备注时接收；不覆盖独立备注库里的现有备注。
                if (!notes.TryGetValue(e.Name, out var current) || string.IsNullOrWhiteSpace(current))
                {
                    notes[e.Name] = inline;
                    notesChanged = true;
                }
            }
            if (e.Kind == "mod")
            {
                e.Annotation = "";
                e.Raw = e.Name;
            }
            else if (e.Kind == "disabled")
            {
                e.Annotation = notes.TryGetValue(e.Name, out var saved) ? CleanNoteText(saved) : "";
                e.Raw = "--" + e.Name + (e.Annotation.Length > 0 ? "    " + e.Annotation : "");
            }
        }
        if (notesChanged || !File.Exists(Paths.NotesFile)) SaveNotes(notes);
        var tmp = LoadOrderFile + ".tmp";
        File.WriteAllText(tmp, RenderLoadOrder(normalized), new UTF8Encoding(false));
        File.Move(tmp, LoadOrderFile, true);
    }

    private static LoadOrderEntry DisableEntry(LoadOrderEntry e)
    {
        if (e.Kind == "disabled") return e.Clone();
        if (e.Kind != "mod") throw new InvalidOperationException("只有启用的 mod 行才能停用");
        return new LoadOrderEntry { Kind = "disabled", Raw = "--" + e.Raw.TrimStart(), Name = e.Name, Annotation = e.Annotation };
    }

    private static LoadOrderEntry EnableEntry(LoadOrderEntry e)
    {
        if (e.Kind == "mod") return e.Clone();
        if (e.Kind != "disabled") throw new InvalidOperationException("只有停用的 mod 行才能启用");
        var raw = e.Raw.TrimStart();
        return new LoadOrderEntry { Kind = "mod", Raw = raw.Length >= 2 ? raw[2..] : e.Name, Name = e.Name, Annotation = e.Annotation };
    }

    private static bool SetModEnabled(List<LoadOrderEntry> entries, string name, bool enabled)
    {
        var hits = new List<int>();
        for (var i = 0; i < entries.Count; i++)
            if (entries[i].IsModLike && entries[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) hits.Add(i);
        if (hits.Count == 0)
        {
            if (!enabled) return false;
            entries.Add(new LoadOrderEntry { Kind = "mod", Raw = name, Name = name });
            return true;
        }
        var active = hits.Where(i => entries[i].Kind == "mod").ToList();
        var keep = enabled ? (active.Count > 0 ? active[0] : hits[0]) : hits[0];
        var chosen = entries[keep];
        if (enabled && chosen.Kind != "mod") chosen = EnableEntry(chosen);
        else if (!enabled && chosen.Kind != "disabled") chosen = DisableEntry(chosen);
        entries[keep] = chosen;
        for (var i = hits.Count - 1; i >= 0; i--)
            if (hits[i] != keep) entries.RemoveAt(hits[i]);
        return true;
    }

    public void SetLoadOrder(List<string> mods)
    {
        lock (_gate)
        {
            var known = KnownModNames();
            var entries = NormalizeEntries(ReadLoadOrder(known));
            var canonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in known) canonical.TryAdd(k, k);
            var target = new List<string>();
            foreach (var raw in mods)
            {
                var name = (raw ?? "").Trim();
                if (name.Length == 0) continue;
                if (canonical.TryGetValue(name, out var diskName)) name = diskName;
                else canonical[name] = name;
                if (!target.Contains(name, StringComparer.OrdinalIgnoreCase)) target.Add(name);
            }
            var existing = entries.Where(e => e.IsModLike).GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var work = new List<(LoadOrderEntry Entry, string? Slot)>();
            foreach (var e in entries) work.Add(e.IsModLike ? (e.Clone(), e.Name) : (e.Clone(), null));
            foreach (var name in target)
            {
                if (existing.ContainsKey(name)) continue;
                var ti = target.IndexOf(name);
                var next = target.Skip(ti + 1).FirstOrDefault(x => existing.ContainsKey(x));
                int idx;
                if (next != null) idx = work.FindIndex(w => string.Equals(w.Slot, next, StringComparison.OrdinalIgnoreCase));
                else
                {
                    var prev = target.Take(ti).Reverse().FirstOrDefault(x => existing.ContainsKey(x));
                    idx = prev != null ? work.FindIndex(w => string.Equals(w.Slot, prev, StringComparison.OrdinalIgnoreCase)) + 1 : work.Count;
                }
                work.Insert(idx, (new LoadOrderEntry { Kind = "mod", Raw = name, Name = name }, name));
            }
            var targetSet = new HashSet<string>(target, StringComparer.OrdinalIgnoreCase);
            var activeSlots = new List<int>();
            for (var i = 0; i < work.Count; i++)
                if (work[i].Slot != null && targetSet.Contains(work[i].Slot!)) activeSlots.Add(i);
            var activeBySlot = new Dictionary<int, string>();
            for (var i = 0; i < activeSlots.Count && i < target.Count; i++) activeBySlot[activeSlots[i]] = target[i];
            var output = new List<LoadOrderEntry>();
            for (var i = 0; i < work.Count; i++)
            {
                var slot = work[i].Slot;
                if (slot == null) { output.Add(work[i].Entry); continue; }
                if (activeBySlot.TryGetValue(i, out var name))
                    output.Add(existing.TryGetValue(name, out var old) ? EnableEntry(old) : new LoadOrderEntry { Kind = "mod", Raw = name, Name = name });
                else
                    output.Add(DisableEntry(existing[slot]));
            }
            WriteLoadOrder(output);
        }
    }

    public bool ToggleModPersistent(string name) => WithWriteGuard(() =>
    {
        lock (_gate)
        {
            var entries = NormalizeEntries(ReadLoadOrder());
            var wasEnabled = entries.Any(e => e.IsEnabled && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (!SetModEnabled(entries, name, !wasEnabled)) return false;
            WriteLoadOrder(entries);
            return true;
        }
    });

    public object RebuildLoadOrder(bool addNew = false, bool stripComments = true) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var entries = NormalizeEntries(ReadLoadOrder());
            var present = new HashSet<string>(KnownModNames().Where(n => !Constants.SystemMods.Contains(n, StringComparer.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
            var output = new List<LoadOrderEntry>();
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                if (e.IsModLike) { if (present.Contains(e.Name)) { output.Add(e); known.Add(e.Name); } }
                else if (!stripComments) output.Add(e);
            }
            var newNames = addNew ? present.Where(n => !known.Contains(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
            foreach (var n in newNames) output.Add(new LoadOrderEntry { Kind = "mod", Raw = n, Name = n });
            if (stripComments) output.Insert(0, new LoadOrderEntry { Kind = "comment", Raw = "-- 本清单由 DMM (Tauri) 重建（原清单已备份到 backups/）" });
            WriteLoadOrder(output);
            return (object)new { ok = true, enabled = EnabledNames(output), added = newNames, removed = entries.Where(e => e.IsModLike && !present.Contains(e.Name)).Select(e => e.Name).Distinct().ToList() };
        }
    });

    private static string CleanNoteText(string? note) =>
        Regex.Replace((note ?? "").Trim(), @"[\r\n\t]+", " ").Trim();

    private static LoadOrderEntry WithAnnotation(LoadOrderEntry e, string note)
    {
        var clean = CleanNoteText(note);
        e.Annotation = clean;
        e.Raw = (e.Kind == "mod" ? e.Name : "--" + e.Name) + (clean.Length > 0 ? "    " + clean : "");
        return e;
    }

    /// <summary>
    /// 备注唯一持久化位置：数据目录 mod_notes.json。
    /// 加载清单的启用行只写 Mod 名（暗潮 Mod Loader 不能容忍行尾备注）；停用行允许在 --ModName 后附带备注。
    /// </summary>
    public object SetModNote(string name, string? note) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var key = (name ?? "").Trim();
            if (key.Length == 0) return new { ok = false, error = "缺少模组名" };
            var clean = CleanNoteText(note);
            var entries = NormalizeEntries(ReadLoadOrder());
            var inOrder = entries.Any(e => e.IsModLike && e.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (!inOrder && clean.Length > 0 && !KnownModNames().Contains(key, StringComparer.OrdinalIgnoreCase))
                return new { ok = false, error = "找不到该模组" };
            var notes = LoadNotes();
            if (clean.Length == 0) notes.Remove(key); else notes[key] = clean;
            SaveNotes(notes);
            foreach (var e in entries.Where(e => e.IsModLike && e.Name.Equals(key, StringComparison.OrdinalIgnoreCase)))
            {
                if (e.Kind == "disabled") WithAnnotation(e, clean);
                else { e.Annotation = ""; e.Raw = e.Name; }
            }
            WriteLoadOrder(entries);
            return new { ok = true, name = key, note = clean, message = clean.Length > 0 ? "备注已保存" : "备注已清空" };
        }
    });

    /// <summary>
    /// 启动/设置游戏目录时迁移旧备注：
    /// 1) 更早期 notes.json 的个人备注并入 mod_notes.json；
    /// 2) 当前加载清单里启用行/停用行带的行尾备注并入 mod_notes.json；
    /// 3) 重写加载清单，清掉启用行行尾备注（避免 Mod Loader 报错），停用行可继续带备注。
    /// </summary>
    private void MigrateLegacyPersonalNotes()
    {
        try
        {
            var notes = LoadNotes();
            var changed = false;
            var legacyFile = Paths.LegacyNotesFile;
            if (File.Exists(legacyFile))
            {
                var raw = StripBom(File.ReadAllText(legacyFile, Encoding.UTF8));
                var legacy = JsonDefaults.FromJson<Dictionary<string, string>>(raw) ?? new Dictionary<string, string>();
                foreach (var kv in legacy)
                {
                    var name = (kv.Key ?? "").Trim();
                    var note = CleanNoteText(kv.Value);
                    if (name.Length == 0 || note.Length == 0) continue;
                    if (!notes.TryGetValue(name, out var current) || string.IsNullOrWhiteSpace(current)) { notes[name] = note; changed = true; }
                }
                File.Move(legacyFile, legacyFile + ".migrated.bak", true);
            }
            if (Directory.Exists(ModsDir) && File.Exists(LoadOrderFile))
            {
                var entries = NormalizeEntries(ReadLoadOrder());
                var needsRewrite = false;
                foreach (var e in entries)
                {
                    if (!e.IsModLike) continue;
                    var inline = CleanNoteText(e.Annotation);
                    if (inline.Length > 0)
                    {
                        if (!notes.TryGetValue(e.Name, out var current) || string.IsNullOrWhiteSpace(current)) { notes[e.Name] = inline; changed = true; }
                        if (e.Kind == "mod") needsRewrite = true; // 启用行不能携带备注
                    }
                    else if (e.Kind == "disabled" && notes.TryGetValue(e.Name, out var saved) && !string.IsNullOrWhiteSpace(saved) && e.Raw != "--" + e.Name + "    " + CleanNoteText(saved))
                    {
                        needsRewrite = true; // 把已迁移的备注补到停用行
                    }
                }
                if (changed) SaveNotes(notes);
                if (needsRewrite) WriteLoadOrder(entries);
            }
            else if (changed)
            {
                SaveNotes(notes);
            }
        }
        catch { /* 迁移失败不阻止启动；旧文件保留 */ }
    }

    private static string CleanDisplayName(string s)
    {
        s = Regex.Replace(s, @"\{#[^}]*\}", "");
        s = Regex.Replace(s, @"[\uE000-\uF8FF]", "");
        s = Regex.Replace(s, @"\\x[0-9a-fA-F]{2}", "");
        return s.Trim();
    }

    private static (string Name, string Description) ReadLocale(string dir)
    {
        string name = "", desc = "";
        try
        {
            var baseLen = dir.Length;
            foreach (var file in Directory.EnumerateFiles(dir, "*.lua", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(dir, file);
                if (rel.Count(c => c is '\\' or '/') >= 4) continue;
                var fn = Path.GetFileName(file);
                if (!fn.Contains("localization", StringComparison.OrdinalIgnoreCase)) continue;
                var info = new FileInfo(file);
                if (info.Length > 512 * 1024) continue;
                string text;
                try { text = File.ReadAllText(file, Encoding.UTF8); } catch { continue; }
                foreach (var key in new[] { "mod_name", "display_name", "mod_description" })
                {
                    var isDesc = key == "mod_description";
                    if (isDesc ? desc.Length > 0 : name.Length > 0) continue;
                    var m = Regex.Match(text, key + @"\s*=\s*\{");
                    if (!m.Success) continue;
                    var seg = text.Substring(m.Index + m.Length, Math.Min(3000, text.Length - m.Index - m.Length));
                    var mz = Regex.Match(seg, "\\[\"zh-cn\"\\]\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (!mz.Success) mz = Regex.Match(seg, "\\[\"zh-tw\"\\]\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (!mz.Success) mz = Regex.Match(seg, @"\ben\s*=\s*""([^""]+)""");
                    if (!mz.Success) continue;
                    if (isDesc) desc = mz.Groups[1].Value.Trim(); else name = mz.Groups[1].Value.Trim();
                }
                if (name.Length > 0 && desc.Length > 0) break;
            }
        }
        catch { /* 本地化读取失败不影响扫描 */ }
        return (CleanDisplayName(name), CleanDisplayName(desc));
    }

    private static List<string> ParseModDependencies(string modContent)
    {
        var result = new List<string>();
        var m = Regex.Match(modContent, @"packages\s*=\s*\{([^}]*)\}", RegexOptions.Singleline);
        if (!m.Success) return result;
        var body = m.Groups[1].Value;
        foreach (Match q in Regex.Matches(body, "\"([^\"]+)\"|'([^']+)'"))
        {
            var s = (q.Groups[1].Success ? q.Groups[1].Value : q.Groups[2].Value).Trim();
            if (s.Length > 0) result.Add(s);
        }
        foreach (Match t in Regex.Matches(body, @"([a-zA-Z_][\w-]*)\s*=\s*(?:true|false|\d)"))
            if (t.Groups[1].Value.Length > 0) result.Add(t.Groups[1].Value);
        return result.Where(d => !d.Contains('/') && !d.Contains('\\') && !d.StartsWith("content", StringComparison.OrdinalIgnoreCase) && !d.StartsWith("wwise", StringComparison.OrdinalIgnoreCase) && !d.StartsWith("units", StringComparison.OrdinalIgnoreCase))
            .Select(d => d.ToLowerInvariant()).Distinct().ToList();
    }

    public List<ModInfo> ScanMods()
    {
        var entries = ReadLoadOrder();
        var enabled = EnabledNames(entries);
        var enabledSet = new HashSet<string>(enabled, StringComparer.OrdinalIgnoreCase);
        var annotations = EffectiveNotes(entries);
        var result = new List<ModInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orderIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var oi = 0; oi < enabled.Count; oi++)
            if (!orderIndex.ContainsKey(enabled[oi])) orderIndex[enabled[oi]] = oi;
        if (Directory.Exists(ModsDir))
        {
            foreach (var d in Directory.EnumerateDirectories(ModsDir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(d);
                if (Constants.SystemMods.Contains(name, StringComparer.OrdinalIgnoreCase) || name.Contains(".bak_")) continue;
                seen.Add(name);
                var modContent = "";
                try
                {
                    var modFile = Directory.EnumerateFiles(d, "*.mod", SearchOption.TopDirectoryOnly).FirstOrDefault();
                    if (modFile != null) modContent = File.ReadAllText(modFile, Encoding.UTF8);
                }
                catch { }
                var vm = Regex.Match(modContent, "version\\s*=\\s*\"([^\"]+)\"");
                var version = vm.Success ? vm.Groups[1].Value : "";
                var author = "";
                var infoDesc = "";
                var required = new List<string>();
                var selfAfter = new List<string>();
                var selfBefore = new List<string>();
                try
                {
                    var infoPath = Path.Combine(d, "info.json");
                    if (File.Exists(infoPath))
                    {
                        using var doc = JsonDocument.Parse(StripBom(File.ReadAllText(infoPath, Encoding.UTF8)));
                        var root = doc.RootElement;
                        if (root.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.String) author = (a.GetString() ?? "").Trim();
                        if (root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())) version = v.GetString()!.Trim();
                        if (root.TryGetProperty("description", out var ds) && ds.ValueKind == JsonValueKind.String) infoDesc = (ds.GetString() ?? "").Trim();
                        if (root.TryGetProperty("dependencies", out var dep) && dep.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var key in new[] { "required", "self_after", "self_before" })
                                if (dep.TryGetProperty(key, out var arr) && arr.ValueKind == JsonValueKind.Array)
                                    foreach (var item in arr.EnumerateArray())
                                        if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                                        {
                                            var val = item.GetString()!.Trim();
                                            if (key == "required") required.Add(val);
                                            else if (key == "self_after") selfAfter.Add(val);
                                            else selfBefore.Add(val);
                                        }
                        }
                    }
                }
                catch { }
                if (string.IsNullOrWhiteSpace(author))
                {
                    var am = Regex.Match(modContent, "\\bauthor\\s*=\\s*\"([^\"]+)\"");
                    if (am.Success) author = am.Groups[1].Value.Trim();
                }
                var (locName, locDesc) = ReadLocale(d);
                var deps = ParseModDependencies(modContent).Concat(required).Distinct().ToList();
                var hasOrder = orderIndex.TryGetValue(name, out var orderIdx);
                result.Add(new ModInfo
                {
                    Name = name, DisplayName = locName, Version = version, Author = author,
                    Note = annotations.TryGetValue(name, out var pn) ? pn : "",
                    Description = locDesc.Length > 0 ? locDesc : infoDesc,
                    Enabled = enabledSet.Contains(name), Order = hasOrder ? orderIdx + 1 : null,
                    Missing = false, Dependencies = deps, RequiredDependencies = required, SelfAfter = selfAfter, SelfBefore = selfBefore,
                });
            }
        }
        for (var i = 0; i < enabled.Count; i++)
        {
            var name = enabled[i];
            if (seen.Contains(name)) continue;
            result.Add(new ModInfo { Name = name, Enabled = true, Order = i + 1, Missing = true, Note = annotations.TryGetValue(name, out var pn) ? pn : "" });
        }
        return result.OrderBy(m => m.Enabled ? 0 : 1).ThenBy(m => m.Enabled ? m.Order ?? int.MaxValue : 0).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public object GetModDetail(string name)
    {
        var safe = Path.GetFileName(name);
        var dir = Path.Combine(ModsDir, safe);
        if (!Directory.Exists(dir)) return new { ok = false, error = "mod 不存在" };
        var (_, desc) = ReadLocale(dir);
        var note = EffectiveNotes(ReadLoadOrder()).TryGetValue(safe, out var pn) ? pn : "";
        return new { ok = true, name = safe, description = desc, note };
    }

    public List<ProfileInfo> GetProfiles()
    {
        var list = new List<ProfileInfo>();
        if (!Directory.Exists(Paths.ProfilesDir)) return list;
        foreach (var f in Directory.EnumerateFiles(Paths.ProfilesDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var p = JsonDefaults.FromJson<ProfileInfo>(StripBom(File.ReadAllText(f, Encoding.UTF8)));
                if (p != null) { if (string.IsNullOrWhiteSpace(p.Name)) p.Name = Path.GetFileNameWithoutExtension(f); list.Add(p); }
            }
            catch { }
        }
        return list;
    }

    public ProfileInfo SaveProfile(string name)
    {
        var clean = (name ?? "").Trim();
        if (clean.Length == 0) throw new ArgumentException("预设名不能为空");
        var safe = SafeFileName(clean);
        if (safe.Length == 0) throw new ArgumentException("预设名无效");
        var profile = new ProfileInfo { Name = clean, Mods = EnabledNames(ReadLoadOrder()), Created = IsoNow() };
        Directory.CreateDirectory(Paths.ProfilesDir);
        File.WriteAllText(Path.Combine(Paths.ProfilesDir, safe + ".json"), JsonDefaults.ToJson(profile), new UTF8Encoding(false));
        return profile;
    }

    public bool DeleteProfile(string name)
    {
        var safe = SafeFileName(name);
        var path = Path.Combine(Paths.ProfilesDir, safe + ".json");
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }
}
