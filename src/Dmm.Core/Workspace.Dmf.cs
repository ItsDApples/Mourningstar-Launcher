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
            foreach (var sub in new[] { "mods", "tools", "binaries" })
            {
                var srcRoot = Path.Combine(payload, sub);
                if (!Directory.Exists(srcRoot)) continue;
                foreach (var src in Directory.EnumerateFiles(srcRoot, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(payload, src);
                    var dst = Path.Combine(GameDir!, rel);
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
            }
            if (installed.Count == 0) return new { ok = false, error = "内置 DMF 组件为空或缺失" };
            if (backed.Count > 0)
            {
                File.WriteAllText(Path.Combine(bakRoot, "meta.json"), JsonDefaults.ToJson(new BackupMeta { Type = "dmf", Created = IsoNow(), Mods = backed }), new UTF8Encoding(false));
            }
            else if (Directory.Exists(bakRoot)) Directory.Delete(bakRoot, true);
            var off = Path.Combine(GameDir!, "binaries", "plugins", "_dt_mod_autopatch.dll.off");
            if (File.Exists(off))
            {
                var on = Path.Combine(GameDir!, "binaries", "plugins", "_dt_mod_autopatch.dll");
                try { File.Move(off, on, true); } catch { }
            }
            var patch = RunPatchInternal("--patch");
            var message = $"DMF {(force ? "覆盖更新" : "安装")}完成（{installed.Count} 个组件）";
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

    public object RunPatchInternal(string action)
    {
        var dir = GameDir ?? "";
        var tool = Path.Combine(dir, "tools", "dtkit-patch.exe");
        if (!File.Exists(tool)) return new { ok = false, error = "未找到 tools\\dtkit-patch.exe，无法操作 DMF 组件" };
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
            if (!p.WaitForExit(120000)) { try { p.Kill(true); } catch { } return new { ok = false, error = "dtkit-patch 执行超时" }; }
            var output = (stdout.Length > 0 ? stdout : stderr);
            if (output.Length > 600) output = output[^600..];
            return new { ok = p.ExitCode == 0, returncode = p.ExitCode, output, patched = GetPatchState() };
        }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    public object ToggleDmfPatch(bool enable) => WithWriteGuard<object>(() => enable ? RunPatchInternal("--patch") : RunPatchInternal("--unpatch"));
}
