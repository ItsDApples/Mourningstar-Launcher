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
            var patchRun = RunPatchInternalCore("--patch");
            var patch = patchRun.Payload;
            var message = $"DMF {(force ? "覆盖更新" : "安装")}完成（{installed.Count} 个组件）";
            var st = GetDmfState();
            message += st.Installed ? "，DMF 组件已就绪" : "，但组件仍不完整";
            if (!patchRun.Ok) message += "；但游戏补丁未完整应用：" + (patchRun.Error ?? "未知错误");
            return (object)new
            {
                ok = st.Installed && patchRun.Ok, message,
                error = patchRun.Ok ? null : (patchRun.Error ?? "DMF 补丁未完整应用"),
                componentsInstalled = installed, backedUp = backed, state = st, patch,
            };
        }
    });

    private sealed class PatchStateInfo
    {
        public bool Patched { get; init; }
        public bool ToolExists { get; init; }
        public string ToolPath { get; init; } = "";
        public bool DatabaseExists { get; init; }
        public bool DatabaseHasPatchMarker { get; init; }
        public List<string> References { get; init; } = new();
        public List<string> MissingPatches { get; init; } = new();
        public int PatchFileCount { get; init; }
    }

    private string DmfPatchBackupFile => Path.Combine(Paths.BackupsDir, "dmf_patch_original", "bundle_database.data");

    private PatchStateInfo GetPatchStateInternal()
    {
        var dir = GameDir ?? "";
        var tool = Path.Combine(dir, "tools", "dtkit-patch.exe");
        var db = Path.Combine(dir, "bundle", "bundle_database.data");
        var bundleDir = Path.Combine(dir, "bundle");
        var hasMarker = false;
        var references = new List<string>();
        try
        {
            if (File.Exists(db))
            {
                using var fs = File.OpenRead(db);
                var len = (int)Math.Min(fs.Length, 64L * 1024 * 1024);
                var buf = new byte[len];
                var read = 0;
                while (read < len) { var n = fs.Read(buf, read, len - read); if (n <= 0) break; read += n; }
                var ascii = Encoding.ASCII.GetString(buf, 0, read);
                hasMarker = ascii.Contains("patch_999", StringComparison.OrdinalIgnoreCase);
                if (hasMarker)
                {
                    references = Regex.Matches(ascii, @"[0-9a-fA-F]{16}\.patch_999")
                        .Select(m => m.Value.ToLowerInvariant()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                }
            }
        }
        catch { }
        var patchFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (Directory.Exists(bundleDir))
                foreach (var f in Directory.EnumerateFiles(bundleDir, "*.patch_999"))
                    patchFiles.Add(Path.GetFileName(f));
        }
        catch { }
        var missing = references.Where(r => !patchFiles.Contains(r)).ToList();
        var patched = hasMarker && missing.Count == 0 && (references.Count > 0 || patchFiles.Count > 0);
        return new PatchStateInfo
        {
            Patched = patched, ToolExists = File.Exists(tool), ToolPath = tool, DatabaseExists = File.Exists(db),
            DatabaseHasPatchMarker = hasMarker, References = references, MissingPatches = missing, PatchFileCount = patchFiles.Count,
        };
    }

    public object GetPatchState()
    {
        var st = GetPatchStateInternal();
        return new
        {
            patched = st.Patched, toolExists = st.ToolExists, toolPath = st.ToolPath, databaseExists = st.DatabaseExists,
            missingPatches = st.MissingPatches, referenceCount = st.References.Count, patchFileCount = st.PatchFileCount,
            databaseHasPatchMarker = st.DatabaseHasPatchMarker,
        };
    }

    private bool BackupBundleDatabaseBeforePatch(string dir)
    {
        var db = Path.Combine(dir, "bundle", "bundle_database.data");
        if (!File.Exists(db) || File.Exists(DmfPatchBackupFile)) return File.Exists(DmfPatchBackupFile);
        try
        {
            // 只备份未打补丁的原始数据库；已经带 patch_999 的数据库不是干净原件。
            var bytes = File.ReadAllBytes(db);
            var ascii = Encoding.ASCII.GetString(bytes);
            if (ascii.Contains("patch_999", StringComparison.OrdinalIgnoreCase)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(DmfPatchBackupFile)!);
            File.Copy(db, DmfPatchBackupFile, true);
            return true;
        }
        catch { return false; }
    }

    private bool RestoreBundleDatabaseBackup(string dir, bool removePatchFiles)
    {
        try
        {
            var db = Path.Combine(dir, "bundle", "bundle_database.data");
            if (!File.Exists(DmfPatchBackupFile)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(db)!);
            var tmp = db + ".mourningstar.restore.tmp";
            File.Copy(DmfPatchBackupFile, tmp, true);
            File.Move(tmp, db, true);
            if (removePatchFiles)
            {
                var bundleDir = Path.Combine(dir, "bundle");
                if (Directory.Exists(bundleDir))
                    foreach (var f in Directory.EnumerateFiles(bundleDir, "*.patch_999"))
                        try { File.Delete(f); } catch { }
            }
            return true;
        }
        catch { return false; }
    }

    private (bool Ok, string? Error, object Payload) RunPatchInternalCore(string action)
    {
        var dir = GameDir ?? "";
        var tool = Path.Combine(dir, "tools", "dtkit-patch.exe");
        if (!File.Exists(tool))
        {
            var err = "未找到 tools\\dtkit-patch.exe，无法操作 DMF 组件";
            return (false, err, new { ok = false, error = err });
        }
        if (action == "--patch") BackupBundleDatabaseBeforePatch(dir);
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
                var timeoutErr = "dtkit-patch 执行超时";
                var rolled = false;
                if (action == "--patch") rolled = RestoreBundleDatabaseBackup(dir, true);
                return (false, timeoutErr, new { ok = false, error = timeoutErr + (rolled ? "；已恢复原始 bundle 数据库" : ""), patched = GetPatchState() });
            }
            var output = (stdout.Length > 0 ? stdout : stderr);
            if (output.Length > 600) output = output[^600..];
            var st = GetPatchStateInternal();
            if (action == "--patch")
            {
                if (p.ExitCode != 0 || !st.Patched)
                {
                    var missing = st.MissingPatches.Count;
                    var reason = missing > 0
                        ? $"DMF 补丁不完整：bundle 数据库引用的 {missing} 个 patch_999 文件缺失"
                        : "DMF 补丁应用后未通过完整性校验";
                    var restored = RestoreBundleDatabaseBackup(dir, true);
                    var err = reason + (restored ? "；已恢复原始 bundle 数据库并清理不完整补丁，请验证游戏完整性后重试" : "；未能恢复原始 bundle 数据库，请使用 Steam 验证游戏文件完整性");
                    return (false, err, new { ok = false, returncode = p.ExitCode, output, error = err, rollback = restored, patched = GetPatchState() });
                }
                return (true, null, new { ok = true, returncode = p.ExitCode, output, patched = GetPatchState() });
            }
            if (action == "--unpatch")
            {
                if (p.ExitCode != 0 || st.DatabaseHasPatchMarker)
                {
                    var restored = RestoreBundleDatabaseBackup(dir, true);
                    var err = restored
                        ? "dtkit-patch 停用未完全成功，已使用备份恢复原始 bundle 数据库并清理 patch_999 文件"
                        : "dtkit-patch 停用失败，且没有可用的原始数据库备份；请使用 Steam 验证游戏文件完整性";
                    return (restored, restored ? null : err, new { ok = restored, returncode = p.ExitCode, output, error = err, rollback = restored, patched = GetPatchState() });
                }
                return (true, null, new { ok = true, returncode = p.ExitCode, output, patched = GetPatchState() });
            }
            return (p.ExitCode == 0, p.ExitCode == 0 ? null : "dtkit-patch 执行失败", new { ok = p.ExitCode == 0, returncode = p.ExitCode, output, patched = GetPatchState() });
        }
        catch (Exception ex)
        {
            var rolled = action == "--patch" && RestoreBundleDatabaseBackup(dir, true);
            return (false, ex.Message, new { ok = false, error = ex.Message + (rolled ? "；已恢复原始 bundle 数据库" : ""), rollback = rolled, patched = GetPatchState() });
        }
    }

    public object RunPatchInternal(string action) => RunPatchInternalCore(action).Payload;

    public object ToggleDmfPatch(bool enable) => WithWriteGuard<object>(() => enable ? RunPatchInternal("--patch") : RunPatchInternal("--unpatch"));
}
