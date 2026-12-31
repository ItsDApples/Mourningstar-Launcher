using System.Text;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private string MyModsDir => Path.Combine(Paths.DataDir, "my_mods");
    private string MyModsManifest => Path.Combine(Paths.DataDir, "my_mods.json");

    public List<string> LoadMyMods()
    {
        try
        {
            if (File.Exists(MyModsManifest))
            {
                var list = JsonDefaults.FromJson<List<string>>(StripBom(File.ReadAllText(MyModsManifest, Encoding.UTF8))) ?? new List<string>();
                return list.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            }
            if (Directory.Exists(MyModsDir))
                return Directory.EnumerateDirectories(MyModsDir).Select(Path.GetFileName).Where(n => !string.IsNullOrWhiteSpace(n)).Cast<string>().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch { }
        return new List<string>();
    }

    private void SaveMyMods(List<string> names)
    {
        Directory.CreateDirectory(Paths.DataDir);
        var tmp = MyModsManifest + ".tmp";
        File.WriteAllText(tmp, JsonDefaults.ToJson(names.Distinct(StringComparer.Ordinal).ToList()), new UTF8Encoding(false));
        File.Move(tmp, MyModsManifest, true);
    }

    public object GetMyModsState()
    {
        var names = LoadMyMods();
        var enabled = new HashSet<string>(EnabledNames(ReadLoadOrder()), StringComparer.Ordinal);
        var mods = names.Select(n =>
        {
            var lib = Path.Combine(MyModsDir, n);
            var game = Path.Combine(ModsDir, n);
            var libExists = Directory.Exists(lib);
            var gameExists = Directory.Exists(game);
            var updated = libExists ? Directory.GetLastWriteTime(lib).ToString("yyyy-MM-ddTHH:mm:ss") : "";
            return new { name = n, inLib = libExists, deployed = gameExists, enabled = enabled.Contains(n), sizeBytes = libExists ? DirSizeBytes(lib) : 0, updated };
        }).ToList();
        return new { ok = true, names, mods };
    }

    private static string? ValidateModName(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0 || n.Length > 120 || Path.GetFileName(n) != n || Constants.SystemMods.Contains(n)) return null;
        return n;
    }

    private bool StoreMyModCore(string name, out string error)
    {
        error = "";
        var src = Path.Combine(ModsDir, name);
        if (!Directory.Exists(src)) { error = $"游戏目录里没有 {name}"; return false; }
        try
        {
            Directory.CreateDirectory(MyModsDir);
            var tmp = Path.Combine(MyModsDir, ".tmp_" + SafeFileName(name) + "_" + Guid.NewGuid().ToString("N"));
            CopyDirectory(src, tmp);
            var dst = Path.Combine(MyModsDir, name);
            if (Directory.Exists(dst)) DeleteDirectorySafe(dst);
            Directory.Move(tmp, dst);
            return true;
        }
        catch (Exception ex) { error = "写入管理器库失败：" + ex.Message; return false; }
    }

    public object AddMyMod(string name) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var safe = ValidateModName(name);
            if (safe == null) return new { ok = false, error = "无效的模组名" };
            if (!Directory.Exists(Path.Combine(ModsDir, safe))) return new { ok = false, error = $"游戏目录里没有 {safe}" };
            if (!StoreMyModCore(safe, out var error)) return new { ok = false, error };
            var names = LoadMyMods();
            if (!names.Contains(safe, StringComparer.Ordinal)) names.Add(safe);
            SaveMyMods(names);
            return new { ok = true, name = safe, names, message = $"已将 {safe} 收入管理器库" };
        }
    });

    public object StoreMyMod(string name) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var safe = ValidateModName(name);
            if (safe == null) return new { ok = false, error = "无效的模组名" };
            var names = LoadMyMods();
            if (!names.Contains(safe, StringComparer.Ordinal)) return new { ok = false, error = "该模组尚未加入管理器库" };
            if (!StoreMyModCore(safe, out var error)) return new { ok = false, error };
            return new { ok = true, name = safe, message = $"已用游戏目录当前版本更新库副本：{safe}" };
        }
    });

    public object DeployMyMod(string name) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var safe = ValidateModName(name);
            if (safe == null) return new { ok = false, error = "无效的模组名" };
            var src = Path.Combine(MyModsDir, safe);
            if (!Directory.Exists(src)) return new { ok = false, error = "管理器库里没有该 mod 的副本" };
            var dst = Path.Combine(ModsDir, safe);
            var wasJunction = false;
            try
            {
                if (Directory.Exists(dst) || File.Exists(dst))
                {
                    var attr = File.GetAttributes(dst);
                    wasJunction = (attr & FileAttributes.ReparsePoint) != 0;
                    var backup = Path.Combine(Paths.BackupsDir, "replaced_mods_" + NowStamp(), safe);
                    if (Directory.Exists(dst)) CopyDirectory(dst, backup);
                    DeleteDirectorySafe(dst);
                }
                CopyDirectory(src, dst);
                return new { ok = true, name = safe, junctionReplaced = wasJunction, message = junctionReplaced ? $"已从管理器库部署 {safe}（原源码联接已替换为副本，旧内容已备份）" : $"已从管理器库部署 {safe}（原版本已备份）" };
            }
            catch (Exception ex) { return new { ok = false, error = "部署失败：" + ex.Message }; }
        }
    });

    public object RemoveMyMod(string name) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var safe = ValidateModName(name);
            if (safe == null) return new { ok = false, error = "无效的模组名" };
            var names = LoadMyMods();
            var removed = names.RemoveAll(n => n == safe);
            if (removed > 0) SaveMyMods(names);
            var lib = Path.Combine(MyModsDir, safe);
            var hadCopy = Directory.Exists(lib);
            if (hadCopy) DeleteDirectorySafe(lib);
            return removed > 0 || hadCopy
                ? (object)new { ok = true, name = safe, message = $"已从管理器库移除 {safe}（游戏 mods 目录不受影响）" }
                : new { ok = false, error = "管理器库里没有这个 mod" };
        }
    });

    public object SyncMyMods() => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            var stored = new List<string>(); var skipped = new List<object>();
            foreach (var n in LoadMyMods())
            {
                if (StoreMyModCore(n, out var error)) stored.Add(n);
                else skipped.Add(new { name = n, error });
            }
            return new { ok = true, stored, skipped, message = skipped.Count == 0 ? $"已同步 {stored.Count} 个自管 mod 到管理器库" : $"已同步 {stored.Count} 个，{skipped.Count} 个失败" };
        }
    });

    /// <summary>替换整合包会移除游戏目录里的模组；移除前先把已标记的自管 mod 当前版本同步进库。</summary>
    private void SyncMyModsBeforeDestructiveChange()
    {
        foreach (var n in LoadMyMods())
        {
            try { StoreMyModCore(n, out _); } catch { /* 同步失败不阻止导入，原整合包备份仍在 */ }
        }
    }
}
