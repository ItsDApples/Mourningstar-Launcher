using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Dmm.Core;

namespace Dmm.Host;

/// <summary>
/// Tauri sidecar 入口：按行读取 JSON-RPC（stdin），执行 C# 核心逻辑，再按行写回 JSON（stdout）。
/// 任何日志/异常都不会写到 stdout；stdout 只输出一行一个响应，保证 Rust 侧解析稳定。
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions Compact = new(JsonDefaults.Options) { WriteIndented = false };
    private static readonly object NexusJobGate = new();
    private static long _nexusJobCounter;
    private static NexusCheckJob _nexusJob = new();

    private sealed class NexusCheckJob
    {
        public long JobId { get; set; }
        public bool Running { get; set; }
        public object? Result { get; set; }
        public string? Error { get; set; }
    }

    /// <summary>启动后台更新检查并立即返回 jobId，避免阻塞 sidecar 主循环与其它页面请求。</summary>
    private static object StartNexusCheck(Workspace ws)
    {
        long jobId;
        lock (NexusJobGate)
        {
            if (_nexusJob.Running)
                return new { ok = true, started = false, running = true, jobId = _nexusJob.JobId };
            jobId = ++_nexusJobCounter;
            _nexusJob = new NexusCheckJob { JobId = jobId, Running = true };
        }
        _ = Task.Run(() =>
        {
            object? result = null;
            string? error = null;
            try { result = ws.NexusCheckInstalledMods(); }
            catch (Exception ex) { error = ex.Message; }
            lock (NexusJobGate)
            {
                _nexusJob.Running = false;
                _nexusJob.Result = result;
                _nexusJob.Error = error;
            }
        });
        return new { ok = true, started = true, running = true, jobId };
    }

    private static object NexusCheckStatus()
    {
        lock (NexusJobGate)
        {
            return new { ok = true, jobId = _nexusJob.JobId, running = _nexusJob.Running, result = _nexusJob.Result, error = _nexusJob.Error };
        }
    }

    private static readonly object NexusDownloadJobGate = new();
    private static long _nexusDownloadJobCounter;
    private static NexusDownloadJob _nexusDownloadJob = new();

    private sealed class NexusDownloadJob
    {
        public long JobId { get; set; }
        public bool Running { get; set; }
        public bool Cancelled { get; set; }
        public long Downloaded { get; set; }
        public long Total { get; set; }
        public string Stage { get; set; } = "正在准备下载…";
        public object? Result { get; set; }
        public string? Error { get; set; }
        public CancellationTokenSource? CancelSource { get; set; }
    }

    private static object StartNexusDownloadJob(Workspace ws, string token, string? nxmUrl)
    {
        NexusDownloadJob job;
        lock (NexusDownloadJobGate)
        {
            if (_nexusDownloadJob.Running)
                return new { ok = true, started = false, running = true, jobId = _nexusDownloadJob.JobId };
            job = new NexusDownloadJob { JobId = ++_nexusDownloadJobCounter, Running = true, Stage = "正在请求 Nexus 下载授权…" };
            job.CancelSource = new CancellationTokenSource();
            _nexusDownloadJob = job;
        }
        var tokenSource = job.CancelSource!;
        var downloadToken = tokenSource.Token;
        _ = Task.Run(() =>
        {
            try
            {
                var result = ws.NexusBeginOfficialDownload(token, nxmUrl, downloadToken, (done, total) =>
                {
                    lock (NexusDownloadJobGate)
                    {
                        if (job.Cancelled || !job.Running) return;
                        job.Downloaded = done;
                        job.Total = total;
                        if (total > 0 && done >= total) job.Stage = "正在校验并安装 Mod…";
                        else if (done > 0) job.Stage = "正在下载 Mod 安装包…";
                    }
                });
                lock (NexusDownloadJobGate)
                {
                    job.Running = false;
                    job.Result = result;
                    if (downloadToken.IsCancellationRequested) job.Cancelled = true;
                }
            }
            catch (OperationCanceledException)
            {
                lock (NexusDownloadJobGate) { job.Running = false; job.Cancelled = true; job.Error = "已取消下载"; }
            }
            catch (Exception ex)
            {
                lock (NexusDownloadJobGate) { job.Running = false; job.Error = ex.Message; }
            }
        });
        return new { ok = true, started = true, running = true, jobId = job.JobId };
    }

    private static object NexusDownloadStatus(int jobId = 0)
    {
        lock (NexusDownloadJobGate)
        {
            var job = _nexusDownloadJob;
            if (jobId > 0 && job.JobId != jobId) return new { ok = false, error = "下载任务编号不匹配" };
            var percent = job.Total > 0 ? (int)Math.Clamp(job.Downloaded * 100 / job.Total, 0, 100) : 0;
            return new
            {
                ok = true, jobId = job.JobId, running = job.Running, cancelled = job.Cancelled,
                downloaded = job.Downloaded, total = job.Total, percent, stage = job.Stage,
                result = job.Result, error = job.Error ?? "",
            };
        }
    }

    private static object CancelNexusDownloadJob(int jobId)
    {
        CancellationTokenSource? cts;
        lock (NexusDownloadJobGate)
        {
            var job = _nexusDownloadJob;
            if (jobId > 0 && job.JobId != jobId) return new { ok = false, error = "下载任务编号不匹配" };
            if (!job.Running) return new { ok = false, error = "下载任务已经结束" };
            cts = job.CancelSource;
            if (cts == null) return new { ok = false, error = "下载任务不支持取消" };
            job.Cancelled = true;
            job.Running = false;
        }
        try { cts.Cancel(); } catch (Exception ex) { return new { ok = false, error = "取消下载失败：" + ex.Message }; }
        return new { ok = true, cancelled = true, message = "已取消 Mod 下载" };
    }

    private static readonly object LauncherUpdateJobGate = new();
    private static long _launcherUpdateJobCounter;
    private static NexusCheckJob _launcherUpdateJob = new();

    private static object StartLauncherUpdateCheck(Workspace ws, string channel)
    {
        long jobId;
        lock (LauncherUpdateJobGate)
        {
            if (_launcherUpdateJob.Running)
                return new { ok = true, started = false, running = true, jobId = _launcherUpdateJob.JobId };
            jobId = ++_launcherUpdateJobCounter;
            _launcherUpdateJob = new NexusCheckJob { JobId = jobId, Running = true };
        }
        _ = Task.Run(() =>
        {
            object? result = null;
            string? error = null;
            try { result = ws.CheckLauncherUpdate(channel); }
            catch (Exception ex) { error = ex.Message; }
            lock (LauncherUpdateJobGate)
            {
                _launcherUpdateJob.Running = false;
                _launcherUpdateJob.Result = result;
                _launcherUpdateJob.Error = error;
            }
        });
        return new { ok = true, started = true, running = true, jobId };
    }

    private static object LauncherUpdateCheckStatus()
    {
        lock (LauncherUpdateJobGate)
        {
            return new { ok = true, jobId = _launcherUpdateJob.JobId, running = _launcherUpdateJob.Running, result = _launcherUpdateJob.Result, error = _launcherUpdateJob.Error };
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try { Console.InputEncoding = new UTF8Encoding(false); Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        foreach (var i in Enumerable.Range(0, Math.Max(0, args.Length - 1)))
            if (args[i] == "--resource-dir") Environment.SetEnvironmentVariable("DMM_RESOURCE_DIR", args[i + 1]);
        var dataDir = ResolveDataDir(args);
        var ws = new Workspace(dataDir, ResolvePayloadDir());
        string? line;
        while ((line = Console.In.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            long id = 0;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number) id = idEl.GetInt64();
                var method = root.TryGetProperty("method", out var mEl) ? (mEl.GetString() ?? "") : "";
                var prms = root.TryGetProperty("params", out var pEl) ? pEl : default;
                if (method == "exit") break;
                var result = Dispatch(ws, method, prms);
                Write(new { id, ok = true, result });
            }
            catch (Exception ex)
            {
                Write(new { id, ok = false, error = ex.Message });
            }
        }
        return 0;
    }

    private static void Write(object payload)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(payload, Compact));
        Console.Out.Flush();
    }

    private static string ResolveDataDir(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++) if (args[i] == "--data-dir") return args[i + 1];
        var env = Environment.GetEnvironmentVariable("DMM_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DarktideModManagerTauri");
    }

    private static string? ResolvePayloadDir()
    {
        var env = Environment.GetEnvironmentVariable("DMM_DMF_PAYLOAD");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return env;
        var res = Environment.GetEnvironmentVariable("DMM_RESOURCE_DIR");
        if (!string.IsNullOrWhiteSpace(res))
        {
            foreach (var candidate in new[] { Path.Combine(res, "dmf_payload"), Path.Combine(res, "resources", "dmf_payload") })
                if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string Str(JsonElement p, string name, string fallback = "") =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? fallback) : fallback;

    private static bool Bool(JsonElement p, string name, bool fallback = false) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    private static int Int(JsonElement p, string name, int fallback = 0) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : fallback;

    private static bool? BoolOpt(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    private static int? IntOpt(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static List<string> StrList(JsonElement p, string name)
    {
        var list = new List<string>();
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s) list.Add(s);
        return list;
    }

    private static object Dispatch(Workspace ws, string method, JsonElement p) => method switch
    {
        "ping" => new { ok = true, name = Constants.AppName, version = Constants.Version, engine = Constants.Engine },
        "status" => ws.Status(),
        "get_mods" => new { mods = ws.ScanMods() },
        "get_mod_detail" => ws.GetModDetail(Str(p, "name")),
        "set_order" => ws.WithWriteGuard<object>(() =>
        {
            var list = StrList(p, "mods");
            ws.SetLoadOrder(list);
            return new { ok = true, enabled = Workspace.EnabledNames(ws.ReadLoadOrder()) };
        }),
        "toggle_mod" => new { ok = ws.ToggleModPersistent(Str(p, "name")) },
        "set_note" => ws.SetModNote(Str(p, "name"), Str(p, "note")),
        "rebuild_order" => ws.RebuildLoadOrder(Bool(p, "addNew", false), Bool(p, "stripComments", true)),
        "check_deps" => ws.CheckDependencies(),
        "detect_game_dir" => new { ok = true, dir = ws.DetectGameDir() ?? "", candidates = ws.DiagnoseGameDirCandidates().Select(c => new { source = c.Label, path = c.Path, exists = c.Exists, valid = c.Valid }) },
        "set_game_dir" => new { ok = ws.SetGameDir(Str(p, "path")) },
        "pick_folder" => new { ok = false, error = "文件夹选择由 Tauri 原生对话框处理" },
        "get_profiles" => new { profiles = ws.GetProfiles() },
        "save_profile" => SaveProfile(ws, Str(p, "name")),
        "profile_preview" => ws.PreviewProfile(Str(p, "name")),
        "apply_profile" => ApplyProfile(ws, Str(p, "name")),
        "delete_profile" => new { ok = ws.DeleteProfile(Str(p, "name")) },
        "get_backups" => new { backups = ws.GetBackups() },
        "create_backup" => new { ok = true, backup = ws.CreateBackup("manual", "snapshot") },
        "restore_backup" => ws.RestoreBackup(Str(p, "id")),
        "delete_backup" => new { ok = ws.DeleteBackup(Str(p, "id")) },
        "backup_contents" => ws.GetBackupContents(Str(p, "id")),
        "get_dmf" => ws.GetDmfState(),
        "install_dmf" => ws.InstallDmf(Bool(p, "force", false)),
        "patch_toggle" => ws.ToggleDmfPatch(Bool(p, "enable", true)),
        "uninstall_dmf" => ws.UninstallDmf(),
        "launch_game" => ws.LaunchGame(),
        "launch_official_launcher" => ws.LaunchOfficialLauncher(),
        "performance_tools_state" => ws.GetPerformanceToolsState(),
        "frame_generation_install" => ws.ApplyFrameGenerationUnlock(),
        "frame_generation_restore" => ws.RestoreFrameGenerationUnlock(),
        "performance_optimization_apply" => ws.ApplyOptimizationTweaks(),
        "performance_optimization_restore" => ws.RestoreOptimizationTweaks(),
        "terminate_game" => ws.TerminateGame(),
        "simulate_game" => Simulate(ws, Bool(p, "running", false)),
        "get_process_info" => ws.GetGameProcessInfo(),
        "read_logs" => ws.ReadLatestLogs(Int(p, "tail", 500)),
        "analyze_logs" => ws.AnalyzeLogs(Int(p, "maxBlocks", 12)),
        "export_diagnostics" => ws.ExportDiagnostics(),
        "reveal_file" => ws.RevealFile(Str(p, "path")),
        "storage_info" => ws.GetStorageInfo(),
        "storage_set_cleanup" => ws.SetCleanupSettings(BoolOpt(p, "enabled"), IntOpt(p, "intervalDays"), IntOpt(p, "backupRetentionDays"), IntOpt(p, "cacheRetentionDays"), IntOpt(p, "backupMaxPerType"), IntOpt(p, "backupMaxTotalMb")),
        "storage_cleanup" => ws.RunStorageCleanup(Bool(p, "backup", true), Bool(p, "cache", true), Bool(p, "aggressiveCache", false)),
        "storage_auto_cleanup" => ws.MaybeAutoCleanup(),
        "shader_status" => ws.GetShaderStatus(),
        "shader_build" => ws.BuildShaderCache(Int(p, "timeoutSeconds", 180), Int(p, "deviceIndex", 0), Bool(p, "dryRun", false)),
        "open_folder" => OpenFolder(ws, Str(p, "which", "data"), Str(p, "name")),
        "open_url" => OpenUrl(Str(p, "url")),
        "import_archive" => Import(ws, Str(p, "fileName"), Str(p, "base64"), Str(p, "mode", "auto"), Str(p, "listMode"), Str(p, "folderMode")),
        "export_pack" => ws.ExportPack(Str(p, "mode", "enabled")),
        "delete_mod" => ws.DeleteMod(Str(p, "name")),
        "my_mods_list" => ws.GetMyModsState(),
        "my_mod_add" => ws.AddMyMod(Str(p, "name")),
        "my_mod_store" => ws.StoreMyMod(Str(p, "name")),
        "my_mod_deploy" => ws.DeployMyMod(Str(p, "name")),
        "my_mod_remove" => ws.RemoveMyMod(Str(p, "name")),
        "my_mods_sync" => ws.SyncMyMods(),
        "nexus_state" => ws.GetNexusState(),
        "nexus_set_cookie" => ws.SaveNexusCookie(Str(p, "cookie")),
        "nexus_clear_cookie" => ws.ClearNexusCookie(),
        "nexus_set_key" => ws.SaveNexusApiKey(Str(p, "key")),
        "nexus_clear_key" => ws.ClearNexusApiKey(),
        "nexus_validate_key" => ws.ValidateNexusApiKey(),
        "nexus_prepare_download" => ws.NexusPrepareOfficialDownload(Int(p, "modId", 0), IntOpt(p, "fileId"), Str(p, "targetName")),
        "nexus_download_official" => ws.NexusBeginOfficialDownload(Str(p, "token"), Str(p, "nxmUrl")),
        "nexus_download_official_start" => StartNexusDownloadJob(ws, Str(p, "token"), Str(p, "nxmUrl")),
        "nexus_download_official_status" => NexusDownloadStatus(Int(p, "jobId", 0)),
        "nexus_download_official_cancel" => CancelNexusDownloadJob(Int(p, "jobId", 0)),
        "nexus_search" => ws.NexusSearch(Str(p, "term"), Str(p, "sort", "downloads"), Str(p, "direction", "DESC"), Int(p, "offset", 0), Int(p, "count", 24), BoolOpt(p, "excludeAdult")),
        "nexus_get_mod" => ws.NexusGetMod(Int(p, "modId", 0)),
        "nexus_install_mod" => ws.NexusInstallMod(Int(p, "modId", 0), IntOpt(p, "fileId"), Str(p, "targetName")),
        "nexus_prepare_browser_download" => ws.NexusPrepareBrowserDownload(Int(p, "modId", 0), IntOpt(p, "fileId"), Str(p, "targetName")),
        "nexus_install_browser_download" => ws.NexusInstallBrowserDownload(Str(p, "token"), Str(p, "url")),
        "nexus_check_installed" => ws.NexusCheckInstalledMods(),
        "nexus_check_installed_start" => StartNexusCheck(ws),
        "nexus_check_installed_status" => NexusCheckStatus(),
        "launcher_update_check" => ws.CheckLauncherUpdate(Str(p, "channel")),
        "launcher_update_check_start" => StartLauncherUpdateCheck(ws, Str(p, "channel")),
        "launcher_update_check_status" => LauncherUpdateCheckStatus(),
        "launcher_update_download_start" => ws.StartLauncherUpdateDownload(Bool(p, "accelerated", false)),
        "launcher_update_download_status" => ws.GetLauncherUpdateDownloadStatus(),
        "launcher_update_download_cancel" => ws.CancelLauncherUpdateDownload(IntOpt(p, "jobId")),
        "launcher_update_install" => ws.InstallLauncherUpdate(),
        "launcher_update_set_channel" => ws.SetLauncherUpdateChannel(Str(p, "channel")),
        "nexus_check_updates" => ws.NexusCheckUpdates(),
        "nexus_auto_update" => ws.NexusAutoUpdate(),
        "nexus_untrack" => ws.NexusUntrack(Int(p, "modId", 0)),
        "nexus_set_settings" => ws.SetNexusSettings(BoolOpt(p, "autoCheckOnStart"), BoolOpt(p, "autoInstallUpdates"), BoolOpt(p, "excludeAdult")),
        _ => throw new NotSupportedException("未知方法: " + method),
    };

    private static object SaveProfile(Workspace ws, string name)
    {
        try
        {
            var profile = ws.SaveProfile(name);
            return new { ok = true, profile };
        }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    private static object ApplyProfile(Workspace ws, string name)
    {
        var profile = ws.GetProfiles().FirstOrDefault(x => x.Name == name) ?? ws.GetProfiles().FirstOrDefault(x => Path.GetFileNameWithoutExtension(x.Name) == name);
        if (profile == null) return new { ok = false, error = "预设不存在" };
        return ws.WithWriteGuard<object>(() =>
        {
            ws.SetLoadOrder(profile.Mods);
            return new { ok = true, enabled = Workspace.EnabledNames(ws.ReadLoadOrder()) };
        });
    }

    private static object Simulate(Workspace ws, bool running)
    {
        try { ws.SetSimulatedGameRunning(running); return new { ok = true, running }; }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    private static object OpenFolder(Workspace ws, string which, string name)
    {
        ws.OpenFolder(which, name);
        return new { ok = true };
    }

    private static object OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return new { ok = false, error = "仅支持 http/https 链接" };
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return new { ok = true }; }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    private static object Import(Workspace ws, string fileName, string base64, string mode, string listMode, string folderMode)
    {
        try
        {
            var bytes = Convert.FromBase64String(base64);
            return ws.ImportArchive(Path.GetFileName(fileName), bytes, mode,
                listMode: string.IsNullOrWhiteSpace(listMode) ? null : listMode,
                folderMode: string.IsNullOrWhiteSpace(folderMode) ? null : folderMode);
        }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }
}
