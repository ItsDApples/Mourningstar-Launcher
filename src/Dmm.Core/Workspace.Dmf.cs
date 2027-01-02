using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private string? ResolvePayloadDir()
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(PayloadDir)) candidates.Add(PayloadDir);
        var envPayload = Environment.GetEnvironmentVariable("DMM_DMF_PAYLOAD");
        if (!string.IsNullOrWhiteSpace(envPayload)) candidates.Add(envPayload);
        var envRes = Environment.GetEnvironmentVariable("DMM_RESOURCE_DIR");
        if (!string.IsNullOrWhiteSpace(envRes)) candidates.Add(Path.Combine(envRes, "dmf_payload"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "dmf_payload"));
        candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "dmf_payload"));
        candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "dmf_payload")));
        candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "dmf_payload")));
        return candidates.FirstOrDefault(Directory.Exists);
    }

    public DmfState GetDmfState()
    {
        var valid = GameDirValid;
        var dir = GameDir ?? "";
        var missing = new List<string>();
        var off = Path.Combine(dir, "binaries", "plugins", "_dt_mod_autopatch.dll.off");
        if (valid)
        {
            foreach (var rel in Constants.DmfRequiredFiles)
            {
                if (rel == "binaries/plugins/_dt_mod_autopatch.dll" && File.Exists(off)) continue;
                if (!File.Exists(Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar)))) missing.Add(rel);
            }
        }
        var payload = ResolvePayloadDir();
        var version = "";
        if (payload != null)
        {
            try
            {
                var vt = Path.Combine(payload, "VERSION.txt");
                if (File.Exists(vt))
                {
                    var text = File.ReadAllText(vt, Encoding.UTF8);
                    var m = Regex.Match(text, @"master\s*(\d{4}-\d{2}-\d{2})");
                    version = m.Success ? "master " + m.Groups[1].Value : (text.Trim().Split('\n').FirstOrDefault() ?? "").Trim();
                    if (version.Length > 24) version = version[..24];
                }
            }
            catch { }
        }
        return new DmfState
        {
            GameDirValid = valid, Installed = valid && missing.Count == 0, Missing = missing,
            AutopatchOff = valid && File.Exists(off), PayloadVersion = version, PayloadAvailable = payload != null,
        };
    }

    public object InstallDmf(bool force = false) => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            if (!GameDirValid) return (object)new { ok = false, error = "未设置正确的游戏目录，请先到「设置」页指定" };
            var payload = ResolvePayloadDir();
            if (payload == null) return new { ok = false, error = "未找到内置 DMF 组件资源（dmf_payload）" };
            var stamp = NowStamp();
            var bakRoot = Path.Combine(Paths.BackupsDir, "dmf_backup_" + stamp);
            var installed = new List<string>();
            var backed = new List<string>();
            foreach (var src in Directory.EnumerateFiles(payload, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(payload, src);
                // VERSION.txt 只用于启动器显示版本；根目录 README 不写进游戏目录，避免覆盖用户文件。
                if (rel.Equals("VERSION.txt", StringComparison.OrdinalIgnoreCase) || rel.Equals("README.md", StringComparison.OrdinalIgnoreCase)) continue;
                var dst = Path.Combine(GameDir!, rel);
                // 旧版 Darktide Mod Loader 安装包自带示例清单；已有清单必须保留，缺失时才释放默认清单。
                if (rel.Replace('\\', '/').Equals("mods/mod_load_order.txt", StringComparison.OrdinalIgnoreCase) && File.Exists(dst)) continue;
                try
                {
                    if (File.Exists(dst))
                    {
                        var b = Path.Combine(bakRoot, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(b)!);
                        File.Copy(dst, b, true);
                        backed.Add(rel.Replace('\\', '/'));
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(src, dst, true);
                    installed.Add(rel.Replace('\\', '/'));
                }
                catch (Exception ex)
                {
                    return new { ok = false, error = $"释放 {rel} 失败: {ex.Message}" };
                }
            }
            if (installed.Count == 0) return new { ok = false, error = "内置 DMF 组件为空或缺失" };
            if (backed.Count > 0)
            {
                File.WriteAllText(Path.Combine(bakRoot, "meta.json"), JsonDefaults.ToJson(new BackupMeta { Type = "dmf", Created = IsoNow(), Mods = backed }), new UTF8Encoding(false));
            }
            else if (Directory.Exists(bakRoot)) Directory.Delete(bakRoot, true);
            // 切换到旧版 Darktide Mod Loader 安装包时，清理旧版 DMF 专用组件，避免两套加载方式混用。
            var legacyDmfDir = Path.Combine(GameDir!, "mods", "dmf");
            if (Directory.Exists(legacyDmfDir)) DeleteDirectorySafe(legacyDmfDir);
            foreach (var legacyPlugin in new[]
            {
                Path.Combine(GameDir!, "binaries", "plugins", "_dt_mod_autopatch.dll"),
                Path.Combine(GameDir!, "binaries", "plugins", "_dt_mod_autopatch.dll.off"),
            })
            {
                try { if (File.Exists(legacyPlugin)) File.Delete(legacyPlugin); } catch { }
            }
            var patch = RunPatchInternal("--patch");
            var message = $"DMF（Darktide Mod Loader 19）{(force ? "覆盖更新" : "安装")}完成（{installed.Count} 个组件）";
            var st = GetDmfState();
            message += st.Installed ? "，DMF 组件已就绪" : "，但组件仍不完整";
            return (object)new { ok = true, message, componentsInstalled = installed, backedUp = backed, state = st, patch };
        }
    });

    public object GetPatchState()
    {
        var dir = GameDir ?? "";
        var tool = Path.Combine(dir, "tools", "dtkit-patch.exe");
        var db = Path.Combine(dir, "bundle", "bundle_database.data");
        var patched = false;
        try
        {
            if (File.Exists(db))
            {
                using var fs = File.OpenRead(db);
                var len = (int)Math.Min(fs.Length, 64L * 1024 * 1024);
                var buf = new byte[len];
                var read = 0;
                while (read < len) { var n = fs.Read(buf, read, len - read); if (n <= 0) break; read += n; }
                patched = Encoding.ASCII.GetString(buf, 0, read).Contains("patch_999", StringComparison.Ordinal);
            }
        }
        catch { }
        return new { patched, toolExists = File.Exists(tool), toolPath = tool, databaseExists = File.Exists(db) };
    }

    private bool BundleDatabaseContainsPatchMarker(string db)
    {
        try
        {
            if (!File.Exists(db)) return false;
            using var fs = File.OpenRead(db);
            var len = (int)Math.Min(fs.Length, 64L * 1024 * 1024);
            var buf = new byte[len];
            var read = 0;
            while (read < len) { var n = fs.Read(buf, read, len - read); if (n <= 0) break; read += n; }
            return Encoding.ASCII.GetString(buf, 0, read).Contains("patch_999", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    public object RunPatchInternal(string action) => RunPatchCommand(action).Payload;

    private (bool Ok, string Error, object Payload) RunPatchCommand(string action)
    {
        var dir = GameDir ?? "";
        var tool = Path.Combine(dir, "tools", "dtkit-patch.exe");
        if (!File.Exists(tool))
        {
            var err = "未找到 tools\\dtkit-patch.exe，无法操作 DMF 组件";
            return (false, err, new { ok = false, error = err });
        }
        try
        {
            var psi = new ProcessStartInfo(tool)
            {
                WorkingDirectory = dir, UseShellExecute = false, RedirectStandardOutput = true,
                RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add(action);
            psi.ArgumentList.Add(Path.Combine(dir, "bundle"));
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(120000))
            {
                try { p.Kill(true); } catch { }
                var err = "dtkit-patch 执行超时";
                return (false, err, new { ok = false, error = err });
            }
            var output = (stdout.Length > 0 ? stdout : stderr);
            if (output.Length > 600) output = output[^600..];
            return (p.ExitCode == 0, p.ExitCode == 0 ? "" : $"dtkit-patch 返回错误码 {p.ExitCode}",
                new { ok = p.ExitCode == 0, returncode = p.ExitCode, output, patched = GetPatchState() });
        }
        catch (Exception ex) { return (false, ex.Message, new { ok = false, error = ex.Message }); }
    }

    public object ToggleDmfPatch(bool enable) => WithWriteGuard<object>(() => enable ? RunPatchInternal("--patch") : RunPatchInternal("--unpatch"));

    /// <summary>
    /// 完全卸载 DMF：先还原游戏 Mod 补丁，再删除 DMF 组件、加载器、补丁工具、自动装载插件和残留 patch_999 文件。
    /// 用户自己的其他 Mod 与加载清单保留。
    /// </summary>
    public object UninstallDmf() => WithWriteGuard<object>(() =>
    {
        lock (_gate)
        {
            if (!GameDirValid) return (object)new { ok = false, error = "未设置正确的游戏目录，请先到「设置」页指定" };
            var dir = GameDir!;
            var db = Path.Combine(dir, "bundle", "bundle_database.data");
            var tool = Path.Combine(dir, "tools", "dtkit-patch.exe");
            if (BundleDatabaseContainsPatchMarker(db))
            {
                if (!File.Exists(tool))
                    return new { ok = false, error = "检测到 Mod 补丁仍在生效，但 tools\\dtkit-patch.exe 已缺失，无法还原数据库；请先用 Steam 验证游戏完整性后重试" };
                var unpatch = RunPatchCommand("--unpatch");
                if (!unpatch.Ok)
                    return new { ok = false, error = "还原 Mod 系统补丁失败，已保留 DMF 文件以便重试：" + unpatch.Error };
                if (BundleDatabaseContainsPatchMarker(db))
                    return new { ok = false, error = "还原后 bundle 数据库仍含 patch_999 标记，已停止卸载；请用 Steam 验证游戏完整性后重试" };
            }

            var removed = new List<string>();
            var errors = new List<string>();
            void RemoveTarget(string rel)
            {
                var full = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    if (Directory.Exists(full))
                    {
                        Directory.Delete(full, true);
                        removed.Add(rel + "/");
                    }
                    else if (File.Exists(full))
                    {
                        File.Delete(full);
                        removed.Add(rel);
                    }
                }
                catch (Exception ex) { errors.Add($"{rel}: {ex.Message}"); }
            }
            RemoveTarget("mods/base");
            RemoveTarget("mods/dmf");
            RemoveTarget("tools/dtkit-patch.exe");
            RemoveTarget("tools/README.md");
            RemoveTarget("binaries/mod_loader");
            RemoveTarget("toggle_darktide_mods.bat");
            RemoveTarget("binaries/plugins/_dt_mod_autopatch.dll");
            RemoveTarget("binaries/plugins/_dt_mod_autopatch.dll.off");

            var bundleDir = Path.Combine(dir, "bundle");
            if (Directory.Exists(bundleDir))
            {
                foreach (var patchFile in Directory.EnumerateFiles(bundleDir, "*.patch_999"))
                {
                    try { File.Delete(patchFile); removed.Add("bundle/" + Path.GetFileName(patchFile)); }
                    catch (Exception ex) { errors.Add($"bundle/{Path.GetFileName(patchFile)}: {ex.Message}"); }
                }
            }
            var toolsDir = Path.Combine(dir, "tools");
            try
            {
                if (Directory.Exists(toolsDir) && !Directory.EnumerateFileSystemEntries(toolsDir).Any())
                    Directory.Delete(toolsDir, false);
            }
            catch { }

            var st = GetDmfState();
            var patch = GetPatchState();
            return errors.Count == 0
                ? (object)new
                {
                    ok = true, message = $"DMF 已完全卸载（移除 {removed.Count} 个文件 / 目录，已还原 Mod 系统补丁）",
                    removed, state = st, patch,
                }
                : new
                {
                    ok = false, error = "DMF 卸载未完成：" + string.Join("；", errors),
                    removed, errors, state = st, patch,
                };
        }
    });
}
