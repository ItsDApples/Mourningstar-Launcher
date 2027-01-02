namespace Dmm.Core;

public sealed partial class Workspace
{
    /// <summary>
    /// 依赖与加载顺序检查：
    /// · required 缺安装 → error；已安装但未启用 → warn(inactive)
    /// · self_after：本 mod 应在依赖之后；self_before：本 mod 应在依赖之前 → warn(order)
    /// · required / self_after / self_before 形成的有向图出现环 → error(cycle)
    /// </summary>
    public object CheckDependencies()
    {
        var mods = ScanMods();
        var installed = new Dictionary<string, ModInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods.Where(m => !m.Missing))
            if (!installed.ContainsKey(m.Name)) installed[m.Name] = m;
        var enabled = mods.Where(m => m.Enabled && !m.Missing).OrderBy(m => m.Order ?? int.MaxValue).ToList();
        var byName = enabled.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < enabled.Count; i++) order[enabled[i].Name] = i;
        var issues = new List<DependencyIssue>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string severity, string kind, string mod, string dep, string message)
        {
            var key = $"{kind}|{mod}|{dep}";
            if (!seen.Add(key)) return;
            issues.Add(new DependencyIssue { Severity = severity, Kind = kind, Mod = mod, Dependency = dep, Message = message });
        }

        foreach (var m in enabled)
        {
            foreach (var raw in m.RequiredDependencies)
            {
                var dep = (raw ?? "").Trim().Trim('"');
                if (dep.Length == 0 || dep.Equals(m.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (!installed.TryGetValue(dep, out var target))
                    Add("error", "missing", m.Name, dep, $"{m.Name} 需要「{dep}」，但磁盘上没有安装它");
                else if (!target.Enabled)
                    Add("warn", "inactive", m.Name, target.Name, $"{m.Name} 需要「{target.Name}」，但它当前未启用");
            }
            foreach (var raw in m.SelfAfter)
            {
                var dep = (raw ?? "").Trim();
                if (dep.Length == 0 || dep.Equals(m.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (byName.TryGetValue(dep, out var target) && order[m.Name] < order[target.Name])
                    Add("warn", "order", m.Name, target.Name, $"{m.Name} 应在「{target.Name}」之后加载（当前排在它前面）");
            }
            foreach (var raw in m.SelfBefore)
            {
                var dep = (raw ?? "").Trim();
                if (dep.Length == 0 || dep.Equals(m.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (byName.TryGetValue(dep, out var target) && order[m.Name] > order[target.Name])
                    Add("warn", "order", m.Name, target.Name, $"{m.Name} 应在「{target.Name}」之前加载（当前排在它后面）");
            }
        }

        // 有向图：A → B 表示 A 必须先于 B 加载
        var edges = enabled.ToDictionary(m => m.Name, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        void Edge(string from, string to)
        {
            if (from.Equals(to, StringComparison.OrdinalIgnoreCase)) return;
            if (!byName.ContainsKey(from) || !byName.ContainsKey(to)) return;
            edges[byName[from].Name].Add(byName[to].Name);
        }
        foreach (var m in enabled)
        {
            foreach (var dep in m.RequiredDependencies)
                if (byName.TryGetValue(dep.Trim(), out var t)) Edge(t.Name, m.Name);
            foreach (var dep in m.SelfAfter)
                if (byName.TryGetValue(dep.Trim(), out var t)) Edge(t.Name, m.Name);
            foreach (var dep in m.SelfBefore)
                if (byName.TryGetValue(dep.Trim(), out var t)) Edge(m.Name, t.Name);
        }
        var color = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 0 unvisited, 1 stack, 2 done
        var stack = new List<string>();
        var reportedCycles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(string node)
        {
            color[node] = 1; stack.Add(node);
            foreach (var next in edges[node])
            {
                if (!color.TryGetValue(next, out var c) || c == 0) Visit(next);
                else if (c == 1)
                {
                    var start = stack.FindIndex(x => x.Equals(next, StringComparison.OrdinalIgnoreCase));
                    if (start >= 0)
                    {
                        var cycle = stack.Skip(start).ToList();
                        var key = string.Join("→", cycle.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                        if (reportedCycles.Add(key))
                            Add("error", "cycle", cycle[0], cycle.Count > 1 ? cycle[1] : cycle[0], "循环依赖：" + string.Join(" → ", cycle) + " → " + next);
                    }
                }
            }
            stack.RemoveAt(stack.Count - 1);
            color[node] = 2;
        }
        foreach (var m in enabled)
            if (!color.TryGetValue(m.Name, out var c) || c == 0) Visit(m.Name);

        var sorted = issues.OrderBy(i => i.Severity == "error" ? 0 : 1).ThenBy(i => i.Kind).ThenBy(i => i.Mod, StringComparer.OrdinalIgnoreCase).ToList();
        var errors = sorted.Count(i => i.Severity == "error");
        var warnings = sorted.Count - errors;
        return new { ok = errors == 0, errors, warnings, total = sorted.Count, checkedMods = enabled.Count, issues = sorted };
    }

    public ProfileInfo? FindProfile(string name)
    {
        var profiles = GetProfiles();
        return profiles.FirstOrDefault(p => p.Name == name) ?? profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? profiles.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p.Name) == name);
    }

    /// <summary>应用预设前的差异预览：将启用 / 将停用 / 顺序变化，不写盘。</summary>
    public object PreviewProfile(string name)
    {
        var profile = FindProfile(name);
        if (profile == null) return new { ok = false, error = "预设不存在" };
        var current = EnabledNames(ReadLoadOrder());
        var target = profile.Mods.Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var curSet = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
        var tarSet = new HashSet<string>(target, StringComparer.OrdinalIgnoreCase);
        var add = target.Where(n => !curSet.Contains(n)).ToList();
        var remove = current.Where(n => !tarSet.Contains(n)).ToList();
        var kept = target.Where(n => curSet.Contains(n)).ToList();
        var currentKeptOrder = current.Where(n => tarSet.Contains(n)).ToList();
        var reordered = !currentKeptOrder.SequenceEqual(kept, StringComparer.OrdinalIgnoreCase);
        var installed = KnownModNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missingOnDisk = target.Where(n => !installed.Contains(n)).ToList();
        return new
        {
            ok = true, profile = profile.Name, currentCount = current.Count, targetCount = target.Count,
            added = add, removed = remove, kept, reordered, moved = reordered ? kept : new List<string>(),
            missingOnDisk, hasChanges = add.Count > 0 || remove.Count > 0 || reordered,
            // 兼容旧字段名，方便前端或外部调用直接读取
            willEnable = add, willDisable = remove,
        };
    }
}
