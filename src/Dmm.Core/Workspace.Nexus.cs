using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private const string NexusDomain = "warhammer40kdarktide";
    private const string NexusWebBase = "https://www.nexusmods.com";
    private string? _nexusGameIdCache;
    private readonly object _sharedNexusClientLock = new();
    private HttpClient? _sharedNexusClient;
    private readonly object _pendingNexusDownloadsLock = new();
    private readonly Dictionary<string, NexusDownloadPlan> _pendingNexusDownloads = new();

    private const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0";

    private sealed class NexusDownloadPlan
    {
        public int ModId { get; set; }
        public int FileId { get; set; }
        public string FileName { get; set; } = "";
        public string FileVersion { get; set; } = "";
        public string ModName { get; set; } = "";
        public string Version { get; set; } = "";
        public string Author { get; set; } = "";
        public string Summary { get; set; } = "";
        public string Picture { get; set; } = "";
        public string PageUrl { get; set; } = "";
        public string? TargetName { get; set; }
    }

    /// <summary>测试时可注入假 HttpMessageHandler；生产环境为 null，使用系统默认网络。</summary>
    public HttpMessageHandler? NexusHandler { get; set; }

    public string NexusCookieFile => Path.Combine(Paths.DataDir, "nexus_cookie.dat");
    public string NexusApiKeyFile => Path.Combine(Paths.DataDir, "nexus_api_key.dat");
    private string NexusSettingsFile => Path.Combine(Paths.DataDir, "nexus_settings.json");
    private string NexusTrackingFile => Path.Combine(Paths.DataDir, "nexus_tracking.json");
    public string NexusDownloadsDir => Path.Combine(Paths.DataDir, "downloads");

    // ------------------------------------------------------------------ DPAPI（仅当前 Windows 用户可解密）
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, out IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[] ProtectForCurrentUser(string text)
    {
        if (!OperatingSystem.IsWindows()) return Encoding.UTF8.GetBytes("PLAIN:" + text);
        var bytes = Encoding.UTF8.GetBytes(text);
        var input = new DataBlob { cbData = bytes.Length, pbData = Marshal.AllocHGlobal(bytes.Length) };
        try
        {
            Marshal.Copy(bytes, 0, input.pbData, bytes.Length);
            if (!CryptProtectData(ref input, "Mourningstar-Nexus-API-Key", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var output))
                throw new InvalidOperationException("DPAPI 加密失败: " + Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally { LocalFree(output.pbData); }
        }
        finally { Marshal.FreeHGlobal(input.pbData); }
    }

    private static string UnprotectForCurrentUser(byte[] blob)
    {
        if (!OperatingSystem.IsWindows())
        {
            var raw = Encoding.UTF8.GetString(blob);
            return raw.StartsWith("PLAIN:", StringComparison.Ordinal) ? raw[6..] : throw new InvalidOperationException("无法解密凭据");
        }
        var input = new DataBlob { cbData = blob.Length, pbData = Marshal.AllocHGlobal(blob.Length) };
        try
        {
            Marshal.Copy(blob, 0, input.pbData, blob.Length);
            if (!CryptUnprotectData(ref input, out _, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var output))
                throw new InvalidOperationException("DPAPI 解密失败: " + Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return Encoding.UTF8.GetString(result);
            }
            finally { LocalFree(output.pbData); }
        }
        finally { Marshal.FreeHGlobal(input.pbData); }
    }

    private (string? Key, string Source) GetNexusApiKeyInfo()
    {
        var env = Environment.GetEnvironmentVariable("NEXUS_API_KEY");
        if (!string.IsNullOrWhiteSpace(env)) return (env.Trim(), "env");
        try
        {
            if (File.Exists(NexusApiKeyFile))
            {
                var blob = Convert.FromBase64String(File.ReadAllText(NexusApiKeyFile, Encoding.ASCII).Trim());
                var key = UnprotectForCurrentUser(blob).Trim();
                if (key.Length > 0) return (key, "dpapi");
            }
        }
        catch { /* 损坏/换用户后按未配置处理 */ }
        return (null, "none");
    }

    public object SaveNexusApiKey(string key)
    {
        try
        {
            var clean = (key ?? "").Trim();
            if (clean.Length == 0)
            {
                if (File.Exists(NexusApiKeyFile)) File.Delete(NexusApiKeyFile);
                return new { ok = true, cleared = true };
            }
            Directory.CreateDirectory(Paths.DataDir);
            var blob = ProtectForCurrentUser(clean);
            File.WriteAllText(NexusApiKeyFile, Convert.ToBase64String(blob), Encoding.ASCII);
            return new { ok = true, keySource = "dpapi" };
        }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    public object ClearNexusApiKey()
    {
        try { if (File.Exists(NexusApiKeyFile)) File.Delete(NexusApiKeyFile); return new { ok = true }; }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    public object ValidateNexusApiKey()
    {
        var (key, _) = GetNexusApiKeyInfo();
        if (key == null) return new { ok = false, needKey = true, error = "尚未配置 Nexus API Key" };
        try
        {
            using var client = CreateNexusClient();
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.nexusmods.com/v1/users/validate.json");
            req.Headers.TryAddWithoutValidation("apikey", key);
            req.Headers.TryAddWithoutValidation("Application-Name", "Mourningstar");
            req.Headers.TryAddWithoutValidation("Application-Version", Constants.Version);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var resp = client.SendAsync(req).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode)
            {
                var msg = resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? "Nexus API Key 无效或已过期"
                    : $"Nexus 验证返回 HTTP {(int)resp.StatusCode}：{ShortBody(body)}";
                return new { ok = false, status = (int)resp.StatusCode, error = msg };
            }
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
            bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            return new
            {
                ok = true, name = S("name"), userId = r.TryGetProperty("user_id", out var uid) ? uid.GetRawText() : "",
                isPremium = B("is_premium"), isSupporter = B("is_supporter"), profileUrl = S("profile_url"),
            };
        }
        catch (Exception ex) { return new { ok = false, error = "连接 Nexus 失败：" + ex.Message }; }
    }

    /// <summary>旧版官方 API Key 已废弃；启动时删除遗留的 nexus_key.dat。</summary>
    private void RemoveLegacyNexusKey()
    {
        try
        {
            var legacy = Path.Combine(Paths.DataDir, "nexus_key.dat");
            if (File.Exists(legacy)) File.Delete(legacy);
        }
        catch { /* 忽略清理失败 */ }
    }

    private static string NormalizeNexusCookie(string raw)
    {
        var s = (raw ?? "").Trim();
        if (s.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase)) s = s[7..].Trim();
        s = Regex.Replace(s, @"[\r\n]+", " ").Trim();
        if (s.Length == 0) return "";
        if (s.StartsWith("nexusmods_session=", StringComparison.Ordinal)) return s;
        // 允许粘贴完整 Cookie 头（多个 name=value）或只粘贴 nexusmods_session 的值
        if (s.Contains(';') && s.Contains('=')) return s;
        return "nexusmods_session=" + s;
    }

    private (string? Cookie, string Source) GetNexusCookieInfo()
    {
        var env = Environment.GetEnvironmentVariable("NEXUS_SESSION_COOKIE");
        if (!string.IsNullOrWhiteSpace(env)) return (NormalizeNexusCookie(env), "env");
        try
        {
            if (File.Exists(NexusCookieFile))
            {
                var blob = Convert.FromBase64String(File.ReadAllText(NexusCookieFile, Encoding.ASCII).Trim());
                var cookie = NormalizeNexusCookie(UnprotectForCurrentUser(blob));
                if (cookie.Length > 0) return (cookie, "dpapi");
            }
        }
        catch { /* 无法解密按未配置处理 */ }
        return (null, "none");
    }

    /// <summary>保存用户自己从已登录 Nexus 网页会话中取得的 Cookie 串（DPAPI 当前用户加密；不读取浏览器 Cookie 库）。</summary>
    public object SaveNexusCookie(string cookie)
    {
        try
        {
            var clean = NormalizeNexusCookie(cookie);
            if (clean.Length == 0)
            {
                if (File.Exists(NexusCookieFile)) File.Delete(NexusCookieFile);
                return new { ok = true, cleared = true };
            }
            Directory.CreateDirectory(Paths.DataDir);
            var blob = ProtectForCurrentUser(clean);
            File.WriteAllText(NexusCookieFile, Convert.ToBase64String(blob), Encoding.ASCII);
            return new { ok = true, cookieSource = "dpapi" };
        }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    public object ClearNexusCookie()
    {
        try { if (File.Exists(NexusCookieFile)) File.Delete(NexusCookieFile); return new { ok = true }; }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    public NexusSettings LoadNexusSettings()
    {
        try
        {
            if (File.Exists(NexusSettingsFile))
                return JsonDefaults.FromJson<NexusSettings>(StripBom(File.ReadAllText(NexusSettingsFile, Encoding.UTF8))) ?? new NexusSettings();
        }
        catch { }
        return new NexusSettings();
    }

    private void SaveNexusSettings(NexusSettings settings)
    {
        Directory.CreateDirectory(Paths.DataDir);
        var tmp = NexusSettingsFile + ".tmp";
        File.WriteAllText(tmp, JsonDefaults.ToJson(settings), new UTF8Encoding(false));
        File.Move(tmp, NexusSettingsFile, true);
    }

    private List<NexusTrackedMod> LoadNexusTracking()
    {
        try
        {
            if (File.Exists(NexusTrackingFile))
                return JsonDefaults.FromJson<List<NexusTrackedMod>>(StripBom(File.ReadAllText(NexusTrackingFile, Encoding.UTF8))) ?? new List<NexusTrackedMod>();
        }
        catch { }
        return new List<NexusTrackedMod>();
    }

    private void SaveNexusTracking(List<NexusTrackedMod> tracking)
    {
        Directory.CreateDirectory(Paths.DataDir);
        var tmp = NexusTrackingFile + ".tmp";
        File.WriteAllText(tmp, JsonDefaults.ToJson(tracking.OrderByDescending(m => m.InstalledAt, StringComparer.Ordinal).ToList()), new UTF8Encoding(false));
        File.Move(tmp, NexusTrackingFile, true);
    }

    public object GetNexusState()
    {
        var (cookie, cookieSource) = GetNexusCookieInfo();
        var (key, keySource) = GetNexusApiKeyInfo();
        var settings = LoadNexusSettings();
        var tracking = LoadNexusTracking();
            return new
            {
                ok = true, gameDomain = NexusDomain, hasApiKey = key != null, keySource, hasSessionCookie = cookie != null, cookieSource,
                hostsRelay = DetectNexusHostsRelay() ?? "",
            autoCheckOnStart = settings.AutoCheckOnStart, autoInstallUpdates = settings.AutoInstallUpdates,
            excludeAdult = settings.ExcludeAdult, lastCheck = settings.LastCheck, lastResult = settings.LastResult,
            trackedCount = tracking.Count, updateCount = tracking.Count(t => t.UpdateAvailable), tracking,
        };
    }

    public object SetNexusSettings(bool? autoCheckOnStart, bool? autoInstallUpdates, bool? excludeAdult)
    {
        var s = LoadNexusSettings();
        if (autoCheckOnStart.HasValue) s.AutoCheckOnStart = autoCheckOnStart.Value;
        if (autoInstallUpdates.HasValue) s.AutoInstallUpdates = autoInstallUpdates.Value;
        if (excludeAdult.HasValue) s.ExcludeAdult = excludeAdult.Value;
        SaveNexusSettings(s);
        return new { ok = true, autoCheckOnStart = s.AutoCheckOnStart, autoInstallUpdates = s.AutoInstallUpdates, excludeAdult = s.ExcludeAdult };
    }

    private HttpClient CreateNexusClient(TimeSpan? timeout = null)
    {
        HttpClient client;
        if (NexusHandler != null)
        {
            client = new HttpClient(NexusHandler, disposeHandler: false);
        }
        else
        {
            // 默认直连，忽略系统里已失效的 HTTP 代理（常见于 127.0.0.1:7890 等本地代理未启动时）。
            // 需要代理时可显式设置 DMM_NEXUS_PROXY=http://host:port，或 DMM_NEXUS_USE_SYSTEM_PROXY=1 使用系统代理。
            var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                AutomaticDecompression = DecompressionMethods.All,
                ConnectTimeout = TimeSpan.FromSeconds(15),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            };
            var explicitProxy = Environment.GetEnvironmentVariable("DMM_NEXUS_PROXY");
            if (!string.IsNullOrWhiteSpace(explicitProxy) && Uri.TryCreate(explicitProxy.Trim(), UriKind.Absolute, out var proxyUri))
            {
                handler.UseProxy = true;
                handler.Proxy = new WebProxy(proxyUri);
            }
            else if (Environment.GetEnvironmentVariable("DMM_NEXUS_USE_SYSTEM_PROXY") == "1")
            {
                handler.UseProxy = true;
            }
            if (!handler.UseProxy)
            {
                // S302 / SteamCommunity 302 等加速器会把 Nexus 域名写入 hosts 指向本机中转并安装受信任根证书。
                // 显式读取这份 hosts 中转并作为 TCP 目标（仍保留原域名 Host/SNI），避免 DNS/HttpClient 行为差异导致绕过失败。
                var relay = DetectNexusHostsRelay();
                if (relay != null && IPAddress.TryParse(relay, out var relayIp))
                {
                    handler.ConnectCallback = async (context, cancellationToken) =>
                    {
                        var socket = new Socket(relayIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            await socket.ConnectAsync(relayIp, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
                            return new NetworkStream(socket, ownsSocket: true);
                        }
                        catch
                        {
                            socket.Dispose();
                            throw;
                        }
                    };
                }
            }
            client = new HttpClient(handler, disposeHandler: true);
        }
        client.Timeout = timeout ?? TimeSpan.FromSeconds(35);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"DarktideModManagerTauri/{Constants.Version}");
        return client;
    }

    /// <summary>GraphQL 查询复用同一个 HttpClient，保留 TCP/TLS 连接池，配合批量并发检查显著减少握手开销。</summary>
    private HttpClient GetSharedNexusClient()
    {
        lock (_sharedNexusClientLock)
        {
            _sharedNexusClient ??= CreateNexusClient();
            return _sharedNexusClient;
        }
    }

    /// <summary>从 hosts 文本解析 Nexus 域名的本机中转地址（如 S302/SteamCommunity 302 写入的 127.0.0.1 … #S302）。</summary>
    public static string? ParseNexusHostsRelay(string hostsText)
    {
        foreach (var raw in (hostsText ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (!IPAddress.TryParse(parts[0], out var address) || !IPAddress.IsLoopback(address)) continue;
            var names = parts.Skip(1).TakeWhile(p => !p.StartsWith('#')).ToList();
            if (names.Any(n => n.Equals("nexusmods.com", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".nexusmods.com", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".nexus-cdn.com", StringComparison.OrdinalIgnoreCase)))
                return address.ToString();
        }
        return null;
    }

    public static string? DetectNexusHostsRelay()
    {
        try
        {
            var windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrWhiteSpace(windir)) return null;
            var hosts = Path.Combine(windir, "System32", "drivers", "etc", "hosts");
            return File.Exists(hosts) ? ParseNexusHostsRelay(File.ReadAllText(hosts)) : null;
        }
        catch { return null; }
    }

    private static string ShortBody(string body) => (body ?? "").Length > 300 ? body![..300] : (body ?? "");

    private bool TryNexusGraphQl(string query, object variables, out JsonElement data, out string error, out bool needKey)
    {
        data = default; error = ""; needKey = false;
        try
        {
            var client = GetSharedNexusClient();
            // Nexus 站点的公开 GraphQL 路由：搜索/详情无需 API Key；有网页会话 Cookie 时一并携带，便于账号相关字段与地区内容。
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api-router.nexusmods.com/graphql");
            req.Headers.TryAddWithoutValidation("Origin", NexusWebBase);
            req.Headers.TryAddWithoutValidation("Referer", $"{NexusWebBase}/{NexusDomain}");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            var (cookie, _) = GetNexusCookieInfo();
            if (cookie != null) req.Headers.TryAddWithoutValidation("Cookie", cookie);
            var payload = JsonSerializer.Serialize(new { query, variables });
            req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = client.SendAsync(req).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode)
            {
                error = $"Nexus GraphQL 返回 HTTP {(int)resp.StatusCode}：{ShortBody(body)}";
                return false;
            }
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Array && errs.GetArrayLength() > 0)
            {
                var messages = errs.EnumerateArray().Select(e => e.TryGetProperty("message", out var m) ? m.GetString() : e.GetRawText()).Where(m => !string.IsNullOrEmpty(m));
                error = "Nexus GraphQL 错误：" + string.Join("；", messages);
                return false;
            }
            if (!root.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object) { error = "Nexus GraphQL 没有返回数据"; return false; }
            data = d.Clone();
            return true;
        }
        catch (TaskCanceledException) { error = "Nexus 请求超时，请检查网络或稍后重试"; return false; }
        catch (Exception ex)
        {
            var relay = DetectNexusHostsRelay();
            error = "连接 Nexus 失败：" + ex.Message + (relay != null ? $"（已检测到 hosts 中转 {relay}:443；请确认 SteamCommunity 302 / 加速器正在运行，或启动应用前设置可用的 DMM_NEXUS_PROXY）" : "");
            return false;
        }
    }

    private const string NexusSearchQuery = @"
query SearchMods($filter: ModsFilter, $sort: [ModsSort!], $offset: Int, $count: Int) {
  mods(filter: $filter, sort: $sort, offset: $offset, count: $count) {
    totalCount
    nodes {
      modId uid name summary author version downloads endorsements fileSize
      adultContent status supportsVortex pictureUrl thumbnailUrl
      createdAt updatedAt
      game { domainName name }
      modCategory { name }
      uploader { memberId name }
    }
  }
}";

    private static readonly Dictionary<string, string> NexusSortKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["relevance"] = "relevance", ["downloads"] = "downloads", ["endorsements"] = "endorsements",
        ["updated_at"] = "updatedAt", ["created_at"] = "createdAt", ["name"] = "name",
    };

    public object NexusSearch(string? term, string? sort = "downloads", string? direction = "DESC", int offset = 0, int count = 24, bool? excludeAdult = null)
    {
        var sortKey = NexusSortKeys.TryGetValue((sort ?? "downloads").Trim(), out var sk) ? sk : "downloads";
        var dir = string.Equals(direction, "ASC", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";
        offset = Math.Max(0, offset); count = Math.Clamp(count, 1, 50);
        var adultExcluded = excludeAdult ?? LoadNexusSettings().ExcludeAdult;
        var filter = new Dictionary<string, object?>
        {
            ["gameDomainName"] = new object[] { new { value = NexusDomain, op = "EQUALS" } },
        };
        var clean = (term ?? "").Trim();
        if (clean.Length > 0) filter["name"] = new object[] { new { value = clean, op = "WILDCARD" } };
        if (adultExcluded) filter["adultContent"] = new object[] { new { value = false, op = "EQUALS" } };
        var vars = new { filter, sort = new object[] { new Dictionary<string, object> { [sortKey] = new { direction = dir } } }, offset, count };
        if (!TryNexusGraphQl(NexusSearchQuery, vars, out var data, out var error, out var needKey))
            return new { ok = false, error, needKey };
        try
        {
            var mods = data.GetProperty("mods");
            var total = mods.TryGetProperty("totalCount", out var tc) && tc.ValueKind == JsonValueKind.Number && tc.TryGetInt32(out var n) ? n : 0;
            object nodes = mods.TryGetProperty("nodes", out var nd) && nd.ValueKind == JsonValueKind.Array ? (object)nd.Clone() : Array.Empty<object>();
            var nodeCount = nodes is JsonElement je ? je.GetArrayLength() : 0;
            return new { ok = true, totalCount = total, count = nodeCount, offset, nodes, sort = sortKey, direction = dir, gameDomain = NexusDomain };
        }
        catch (Exception ex) { return new { ok = false, error = "解析搜索结果失败：" + ex.Message }; }
    }

    private bool TryGetNexusGameId(out string gameId, out string error, out bool needKey)
    {
        gameId = ""; error = ""; needKey = false;
        if (!string.IsNullOrEmpty(_nexusGameIdCache)) { gameId = _nexusGameIdCache; return true; }
        const string q = "query GameId($domain: String!) { game(domainName: $domain) { id domainName name } }";
        if (!TryNexusGraphQl(q, new { domain = NexusDomain }, out var data, out error, out needKey)) return false;
        if (!data.TryGetProperty("game", out var g) || g.ValueKind != JsonValueKind.Object || !g.TryGetProperty("id", out var id) || id.ValueKind == JsonValueKind.Null)
        { error = "Nexus 找不到游戏 warhammer40kdarktide"; return false; }
        gameId = id.ValueKind == JsonValueKind.String ? (id.GetString() ?? "") : id.GetRawText();
        _nexusGameIdCache = gameId;
        return !string.IsNullOrEmpty(gameId);
    }

    private const string NexusDetailQuery = @"
query ModDetail($modId: ID!, $gameId: ID!) {
  mod(modId: $modId, gameId: $gameId) {
    modId uid name summary description author version downloads endorsements
    fileSize adultContent status supportsVortex directDownloadEnabled
    pictureUrl thumbnailUrl thumbnailLargeUrl
    createdAt updatedAt
    tags { name }
    modCategory { name }
    game { domainName name }
    uploader { memberId name avatar }
    modRequirements { nexusRequirements { nodes { modName url notes } } }
  }
  modFiles(modId: $modId, gameId: $gameId) {
    fileId name version category sizeInBytes totalDownloads date description
  }
}";

    private bool TryFetchNexusDetail(int modId, out JsonElement mod, out JsonElement files, out string error, out bool needKey)
    {
        mod = default; files = default; error = ""; needKey = false;
        if (!TryGetNexusGameId(out var gameId, out error, out needKey)) return false;
        if (!TryNexusGraphQl(NexusDetailQuery, new { modId = modId.ToString(), gameId }, out var data, out error, out needKey)) return false;
        if (!data.TryGetProperty("mod", out var m) || m.ValueKind != JsonValueKind.Object) { error = "Nexus 未找到该模组"; return false; }
        mod = m.Clone();
        files = data.TryGetProperty("modFiles", out var f) && f.ValueKind == JsonValueKind.Array ? f.Clone() : default;
        return true;
    }

    private static string NexusStr(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    private static long NexusLong(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var s)) return s;
        return 0;
    }

    private static string StripBbCode(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[[^\]]*\]", "");
        s = Regex.Replace(s, @"<[^>]+>", "");
        s = WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();
    }

    public object NexusGetMod(int modId)
    {
        if (!TryFetchNexusDetail(modId, out var mod, out var files, out var error, out var needKey))
            return new { ok = false, error, needKey };
        try
        {
            var raw = NexusStr(mod, "description");
            object fileList = files.ValueKind == JsonValueKind.Array ? (object)files.Clone() : Array.Empty<object>();
            return new { ok = true, mod = mod.Clone(), files = fileList, descriptionText = StripBbCode(raw), pageUrl = $"{NexusWebBase}/{NexusDomain}/mods/{modId}" };
        }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    private static int CompareVersions(string? a, string? b)
    {
        static int[] Parts(string? s) => Regex.Matches(s ?? "", @"\d+").Select(m => int.TryParse(m.Value, out var n) ? n : 0).ToArray();
        var pa = Parts(a); var pb = Parts(b);
        var len = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < len; i++)
        {
            var x = i < pa.Length ? pa[i] : 0; var y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }

    private static bool IsAllowedNexusDownloadUri(string? uri, out Uri parsed)
    {
        parsed = null!;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Scheme != "https") return false;
        var host = u.Host.ToLowerInvariant();
        var allowed = host == "nexusmods.com" || host.EndsWith(".nexusmods.com", StringComparison.Ordinal)
            || host == "nexus-cdn.com" || host.EndsWith(".nexus-cdn.com", StringComparison.Ordinal);
        if (!allowed) return false;
        parsed = u;
        return true;
    }

    /// <summary>
    /// 复刻 Edge「Nexus Mods 直链工具」扩展的网页流程（需要用户自己的已登录网页会话 Cookie，不读取浏览器扩展/ Cookie 数据库）：
    /// GET 模组文件页解析 game_id → POST GenerateDownloadUrl（fid, game_id，X-Requested-With: XMLHttpRequest）→ 取 JSON.url。
    /// </summary>
    private bool TryGetWebSessionDownloadUrl(HttpClient client, int modId, int fileId, string cookie, out string uri, out string error, out bool unauthorized)
    {
        uri = ""; error = ""; unauthorized = false;
        try
        {
            var pageUrl = $"{NexusWebBase}/{NexusDomain}/mods/{modId}?tab=files";
            using var pageReq = new HttpRequestMessage(HttpMethod.Get, pageUrl);
            pageReq.Headers.TryAddWithoutValidation("Cookie", cookie);
            pageReq.Headers.TryAddWithoutValidation("User-Agent", $"DarktideModManagerTauri/{Constants.Version} (Windows)");
            pageReq.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8");
            using var pageResp = client.SendAsync(pageReq).GetAwaiter().GetResult();
            var html = pageResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!pageResp.IsSuccessStatusCode)
            {
                unauthorized = pageResp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Redirect;
                error = $"Nexus 网页会话请求失败（HTTP {(int)pageResp.StatusCode}）";
                return false;
            }
            var gm = Regex.Match(html, @"game_id=(\d+)");
            if (!gm.Success)
            {
                unauthorized = Regex.IsMatch(html, @"(?i)(sign\s*in|log\s*in|login|cf-challenge|just a moment)");
                error = "未能从 Nexus 文件页解析 game_id（网页会话 Cookie 可能已过期或未登录）";
                return false;
            }
            var gameId = gm.Groups[1].Value;
            var apiUrl = $"{NexusWebBase}/Core/Libs/Common/Managers/Downloads?GenerateDownloadUrl";
            using var post = new HttpRequestMessage(HttpMethod.Post, apiUrl);
            post.Headers.TryAddWithoutValidation("Cookie", cookie);
            post.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
            post.Headers.TryAddWithoutValidation("Referer", pageUrl);
            post.Headers.TryAddWithoutValidation("Origin", NexusWebBase);
            post.Headers.TryAddWithoutValidation("User-Agent", $"DarktideModManagerTauri/{Constants.Version} (Windows)");
            post.Headers.TryAddWithoutValidation("Accept", "application/json, text/javascript, */*; q=0.01");
            post.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["fid"] = fileId.ToString(), ["game_id"] = gameId,
            });
            using var resp = client.SendAsync(post).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode)
            {
                unauthorized = resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
                error = $"Nexus 网页直链接口返回 HTTP {(int)resp.StatusCode}";
                return false;
            }
            try
            {
                using var doc = JsonDocument.Parse(body);
                var url = doc.RootElement.TryGetProperty("url", out var u) ? (u.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(url)) { error = "Nexus 网页直链接口未返回 url"; return false; }
                if (!IsAllowedNexusDownloadUri(url, out _)) { error = "Nexus 网页直链接口返回了不在 Nexus 域名下的下载地址"; return false; }
                uri = url;
                return true;
            }
            catch (JsonException)
            {
                unauthorized = Regex.IsMatch(body, @"(?i)(login|sign\s*in|unauthorized|forbidden|cloudflare)");
                error = "Nexus 网页直链接口返回的不是 JSON（可能未登录或触发验证）";
                return false;
            }
        }
        catch (Exception ex) { error = "网页会话直链失败：" + ex.Message; return false; }
    }

    private bool TryBuildNexusDownloadPlan(int modId, int? fileId, string? targetName, out NexusDownloadPlan plan, out string error)
    {
        plan = new NexusDownloadPlan();
        if (!TryFetchNexusDetail(modId, out var mod, out var files, out error, out _)) return false;
        plan.ModId = modId;
        plan.ModName = NexusStr(mod, "name");
        plan.Version = NexusStr(mod, "version");
        plan.Author = NexusStr(mod, "author");
        plan.Summary = NexusStr(mod, "summary");
        plan.Picture = NexusStr(mod, "pictureUrl");
        plan.PageUrl = $"{NexusWebBase}/{NexusDomain}/mods/{modId}";
        plan.TargetName = string.IsNullOrWhiteSpace(targetName) ? null : targetName.Trim();
        if (files.ValueKind != JsonValueKind.Array) { error = "该模组没有可下载的文件"; return false; }
        var candidates = new List<(int FileId, string Name, string Version, string Category, long Size)>();
        foreach (var f in files.EnumerateArray())
        {
            if (!f.TryGetProperty("fileId", out var fidEl)) continue;
            var fid = fidEl.ValueKind == JsonValueKind.Number && fidEl.TryGetInt32(out var fidNum)
                ? fidNum
                : fidEl.ValueKind == JsonValueKind.String && int.TryParse(fidEl.GetString(), out var tmp) ? tmp : 0;
            var category = NexusStr(f, "category").ToUpperInvariant();
            var name = NexusStr(f, "name");
            if (category == "DELETED" || category == "ARCHIVED" || Regex.IsMatch(name, @"(?i)\b(old|outdated)\b")) continue;
            if (fileId.HasValue && fid != fileId.Value) continue;
            candidates.Add((fid, name, NexusStr(f, "version"), category, NexusLong(f, "sizeInBytes")));
        }
        if (candidates.Count == 0) { error = fileId.HasValue ? "找不到指定的文件，或该文件已归档" : "该模组没有可下载的主文件"; return false; }
        var chosen = candidates.Where(c => c.Category == "MAIN").OrderByDescending(c => c.FileId).FirstOrDefault();
        if (chosen.FileId == 0) chosen = candidates.OrderByDescending(c => c.FileId).First();
        plan.FileId = chosen.FileId;
        plan.FileName = chosen.Name;
        plan.FileVersion = chosen.Version;
        error = "";
        return true;
    }

    /// <summary>通过后端 HTTP 会话直链下载（旧路径，保留给单元测试/高级调用；界面使用应用内 WebView 获取直链）。</summary>
    public object NexusInstallMod(int modId, int? fileId = null, string? targetName = null)
    {
        if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
        if (IsGameRunning()) return new { ok = false, error = "游戏运行中，Mod 写操作已锁定；请先关闭游戏" };
        if (!TryBuildNexusDownloadPlan(modId, fileId, targetName, out var plan, out var error))
            return new { ok = false, error };
        var (sessionCookie, _) = GetNexusCookieInfo();
        if (sessionCookie == null) return new
        {
            ok = false, needLogin = true, requiresManual = true, pageUrl = plan.PageUrl + "?tab=files", modId, fileId = plan.FileId,
            error = "请先点击「登录 Nexus Mods」在应用内完成网页登录；也可以直接在浏览器下载。",
        };
        try
        {
            using var client = CreateNexusClient(TimeSpan.FromMinutes(15));
            if (!TryGetWebSessionDownloadUrl(client, plan.ModId, plan.FileId, sessionCookie, out var uri, out var webError, out _))
                return new
                {
                    ok = false, requiresManual = true, webSessionConfigured = true, pageUrl = plan.PageUrl + "?tab=files", modId, fileId = plan.FileId,
                    error = "网页会话直链失败：" + webError + "。会话可能已过期，请重新点击「重新登录」；也可以打开网页手动下载。",
                };
            return CompleteNexusDownload(plan, uri, "webview-session");
        }
        catch (Exception ex) { return new { ok = false, error = "Nexus 下载/安装失败：" + ex.Message }; }
    }

    private static bool TryParseNxmDownload(string? raw, out int modId, out int fileId, out string key, out string expires)
    {
        modId = fileId = 0; key = expires = "";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || !uri.Scheme.Equals("nxm", StringComparison.OrdinalIgnoreCase)
            || !uri.Host.Equals(NexusDomain, StringComparison.OrdinalIgnoreCase)) return false;
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        if (parts.Length != 4 || parts[0] != "mods" || parts[2] != "files"
            || !int.TryParse(parts[1], out modId) || !int.TryParse(parts[3], out fileId)) return false;
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var val = kv.Length > 1 ? WebUtility.UrlDecode(kv[1]) : "";
            if (kv[0].Equals("key", StringComparison.OrdinalIgnoreCase)) key = val;
            else if (kv[0].Equals("expires", StringComparison.OrdinalIgnoreCase)) expires = val;
        }
        return key.Length > 0 && expires.Length > 0;
    }

    private string StorePendingNexusDownload(NexusDownloadPlan plan)
    {
        var token = Guid.NewGuid().ToString("N");
        lock (_pendingNexusDownloadsLock)
        {
            if (_pendingNexusDownloads.Count > 32)
                foreach (var oldKey in _pendingNexusDownloads.Keys.Take(_pendingNexusDownloads.Count - 16).ToList()) _pendingNexusDownloads.Remove(oldKey);
            _pendingNexusDownloads[token] = plan;
        }
        return token;
    }

    /// <summary>新的官方下载第一步：解析文件、要求 API Key、生成一次性 token。</summary>
    public object NexusPrepareOfficialDownload(int modId, int? fileId, string? targetName)
    {
        if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
        if (IsGameRunning()) return new { ok = false, error = "游戏运行中，Mod 写操作已锁定；请先关闭游戏" };
        var (key, _) = GetNexusApiKeyInfo();
        if (key == null) return new { ok = false, needKey = true, error = "请先在 Nexus 页面配置并验证 API Key" };
        if (!TryBuildNexusDownloadPlan(modId, fileId, targetName, out var plan, out var error))
            return new { ok = false, error };
        var token = StorePendingNexusDownload(plan);
        return new
        {
            ok = true, token, modId = plan.ModId, fileId = plan.FileId, modName = plan.ModName, version = plan.Version,
            fileName = plan.FileName, pageUrl = plan.PageUrl,
            pageUrlNmm = $"{plan.PageUrl}?tab=files&file_id={plan.FileId}&nmm=1",
        };
    }

    /// <summary>
    /// 官方 REST 下载：GET /v1/games/{game}/mods/{modId}/files/{fileId}/download_link.json（apikey 请求头）。
    /// Premium 直接返回直链；免费账号返回 403 → 前端让用户在浏览器 Mod 页面点击 Mod Manager Download，
    /// 收到 nxm://...?key=&amp;expires= 后带 key/expires 再请求同一个 REST 接口。
    /// </summary>
    public object NexusBeginOfficialDownload(string token, string? nxmUrl, CancellationToken cancellationToken = default, Action<long, long>? progress = null)
    {
        NexusDownloadPlan? plan;
        lock (_pendingNexusDownloadsLock)
        {
            if (!_pendingNexusDownloads.TryGetValue(token ?? "", out plan)) plan = null;
        }
        if (plan == null) return new { ok = false, error = "Nexus 下载会话已失效，请重新点击下载" };
        if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
        if (IsGameRunning()) return new { ok = false, error = "游戏运行中，Mod 写操作已锁定；请先关闭游戏" };
        var (key, _) = GetNexusApiKeyInfo();
        if (key == null) return new { ok = false, needKey = true, error = "请先在 Nexus 页面配置并验证 API Key" };
        var nxmKey = "";
        var nxmExpires = "";
        if (!string.IsNullOrWhiteSpace(nxmUrl))
        {
            if (!TryParseNxmDownload(nxmUrl, out var nm, out var nf, out nxmKey, out nxmExpires) || nm != plan.ModId || nf != plan.FileId)
                return new { ok = false, nxmMismatch = true, error = "收到的 nxm 回调链接与当前下载的 Mod/文件不匹配" };
        }
        try
        {
            using var client = CreateNexusClient(TimeSpan.FromMinutes(2));
            var url = $"https://api.nexusmods.com/v1/games/{NexusDomain}/mods/{plan.ModId}/files/{plan.FileId}/download_link.json";
            if (nxmKey.Length > 0) url += $"?key={Uri.EscapeDataString(nxmKey)}&expires={Uri.EscapeDataString(nxmExpires)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("apikey", key);
            req.Headers.TryAddWithoutValidation("Application-Name", "Mourningstar");
            req.Headers.TryAddWithoutValidation("Application-Version", Constants.Version);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var resp = client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            var status = (int)resp.StatusCode;
            if (resp.StatusCode == HttpStatusCode.Unauthorized)
                return new { ok = false, invalidKey = true, status, error = "Nexus API Key 无效或已过期" };
            if (resp.StatusCode == HttpStatusCode.Forbidden && nxmKey.Length == 0)
                return new
                {
                    ok = false, premiumRequired = true, token, modId = plan.ModId, fileId = plan.FileId, modName = plan.ModName,
                    pageUrlNmm = $"{plan.PageUrl}?tab=files&file_id={plan.FileId}&nmm=1",
                    message = "Nexus 官方 REST 接口对免费账号返回 403：请在浏览器 Mod 页面点击 Mod Manager Download。",
                };
            if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone or HttpStatusCode.NotFound)
                return new { ok = false, nxmExpired = true, status, error = "Nexus 拒绝下载授权，授权可能已过期；请在浏览器 Mod 页面重新点击 Mod Manager Download" };
            if (!resp.IsSuccessStatusCode)
                return new { ok = false, status, error = $"Nexus 官方下载接口返回 HTTP {status}：{ShortBody(body)}" };
            string? uri = null;
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var arr = root.ValueKind == JsonValueKind.Array ? root
                : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("result", out var rr) && rr.ValueKind == JsonValueKind.Array ? rr : default;
            if (arr.ValueKind == JsonValueKind.Array)
                foreach (var link in arr.EnumerateArray())
                {
                    if (link.ValueKind != JsonValueKind.Object) continue;
                    string? candidate = null;
                    if (link.TryGetProperty("URI", out var up) && up.ValueKind == JsonValueKind.String) candidate = up.GetString();
                    else if (link.TryGetProperty("uri", out var lp) && lp.ValueKind == JsonValueKind.String) candidate = lp.GetString();
                    if (!string.IsNullOrWhiteSpace(candidate) && IsAllowedNexusDownloadUri(candidate, out _)) { uri = candidate; break; }
                }
            if (uri == null) return new { ok = false, error = "Nexus 官方接口没有返回可用的下载地址" };
            lock (_pendingNexusDownloadsLock) { _pendingNexusDownloads.Remove(token!); }
            return CompleteNexusDownload(plan, uri, "official-rest", cancellationToken, progress);
        }
        catch (OperationCanceledException) { return new { ok = false, cancelled = true, error = "已取消下载" }; }
        catch (Exception ex) { return new { ok = false, error = "Nexus 官方下载请求失败：" + ex.Message }; }
    }

    /// <summary>
    /// 第一步（旧版 WebView 下载，保留兼容）：解析目标文件并生成一次性 token。
    /// 随后由前端调用 Tauri 的 nexus_browser_download_url，在应用自己的 WebView2 页面上下文（真实浏览器 UA/Cookie/Cloudflare 校验）中调用 GenerateDownloadUrl。
    /// </summary>
    public object NexusPrepareBrowserDownload(int modId, int? fileId, string? targetName)
    {
        if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
        if (IsGameRunning()) return new { ok = false, error = "游戏运行中，Mod 写操作已锁定；请先关闭游戏" };
        if (!TryBuildNexusDownloadPlan(modId, fileId, targetName, out var plan, out var error))
            return new { ok = false, error };
        var (sessionCookie, _) = GetNexusCookieInfo();
        if (sessionCookie == null) return new
        {
            ok = false, needLogin = true, requiresManual = true, pageUrl = plan.PageUrl + "?tab=files", modId, fileId = plan.FileId,
            error = "请先点击「登录 Nexus Mods」在应用内完成网页登录。",
        };
        if (!TryGetNexusGameId(out var gameId, out var gerr, out _))
            return new { ok = false, error = gerr };
        var token = Guid.NewGuid().ToString("N");
        lock (_pendingNexusDownloadsLock)
        {
            if (_pendingNexusDownloads.Count > 32)
                foreach (var oldKey in _pendingNexusDownloads.Keys.Take(_pendingNexusDownloads.Count - 16).ToList()) _pendingNexusDownloads.Remove(oldKey);
            _pendingNexusDownloads[token] = plan;
        }
        return new
        {
            ok = true, token, modId = plan.ModId, fileId = plan.FileId, gameId, pageUrl = plan.PageUrl + "?tab=files",
            modName = plan.ModName, version = plan.Version, fileName = plan.FileName,
        };
    }

    /// <summary>第二步：接收 WebView2 浏览器上下文取得的直链，流式下载到 downloads 并导入/更新跟踪。</summary>
    public object NexusInstallBrowserDownload(string token, string downloadUrl)
    {
        NexusDownloadPlan? plan;
        lock (_pendingNexusDownloadsLock)
        {
            if (!_pendingNexusDownloads.TryGetValue(token ?? "", out plan)) plan = null;
            else _pendingNexusDownloads.Remove(token);
        }
        if (plan == null) return new { ok = false, error = "Nexus 下载会话已失效，请重新点击下载" };
        if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
        if (IsGameRunning()) return new { ok = false, error = "游戏运行中，Mod 写操作已锁定；请先关闭游戏" };
        if (!IsAllowedNexusDownloadUri(downloadUrl, out _))
            return new { ok = false, error = "Nexus 返回的下载地址不在允许的 Nexus 域名下" };
        return CompleteNexusDownload(plan, downloadUrl, "webview-session");
    }

    private object CompleteNexusDownload(NexusDownloadPlan plan, string uri, string downloadSource = "official-rest", CancellationToken cancellationToken = default, Action<long, long>? progress = null)
    {
        var tmpPath = "";
        try
        {
            Directory.CreateDirectory(NexusDownloadsDir);
            var ext = Path.GetExtension(Uri.UnescapeDataString(new Uri(uri).AbsolutePath));
            if (string.IsNullOrWhiteSpace(ext) || ext.Length > 8) ext = Path.GetExtension(plan.FileName);
            if (ext is not (".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz")) ext = ".zip";
            var diskName = $"{SafeFileName(plan.ModName)}-{plan.FileId}{ext}";
            var diskPath = Path.Combine(NexusDownloadsDir, diskName);
            tmpPath = diskPath + ".part";
            using (var client = CreateNexusClient(TimeSpan.FromMinutes(15)))
            using (var dlReq = new HttpRequestMessage(HttpMethod.Get, uri))
            {
                dlReq.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
                dlReq.Headers.TryAddWithoutValidation("Referer", plan.PageUrl + "?tab=files");
                if (downloadSource == "webview-session")
                {
                    var (sessionCookie, _) = GetNexusCookieInfo();
                    if (sessionCookie != null) dlReq.Headers.TryAddWithoutValidation("Cookie", sessionCookie);
                }
                using var dlResp = client.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead, cancellationToken).GetAwaiter().GetResult();
                if (!dlResp.IsSuccessStatusCode)
                    return new { ok = false, error = $"下载 CDN 返回 HTTP {(int)dlResp.StatusCode}，请稍后重试或到网页手动下载", pageUrl = plan.PageUrl + "?tab=files" };
                var total = dlResp.Content.Headers.ContentLength ?? 0;
                progress?.Invoke(0, total);
                using var src = dlResp.Content.ReadAsStream(cancellationToken);
                using var dst = File.Create(tmpPath);
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = src.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).AsTask().GetAwaiter().GetResult()) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    dst.Write(buffer, 0, read);
                    done += read;
                    progress?.Invoke(done, total);
                }
                dst.Flush();
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(tmpPath, diskPath, true);
            progress?.Invoke(new FileInfo(diskPath).Length, new FileInfo(diskPath).Length);
            var bytes = File.ReadAllBytes(diskPath);
            cancellationToken.ThrowIfCancellationRequested();
            var tracking = LoadNexusTracking();
            var existing = tracking.FirstOrDefault(t => t.ModId == plan.ModId)
                ?? (plan.TargetName != null ? tracking.FirstOrDefault(t => t.InstalledName.Equals(plan.TargetName, StringComparison.OrdinalIgnoreCase)) : null);
            var effectiveTarget = plan.TargetName ?? existing?.InstalledName;
            object importResult;
            try { importResult = ImportArchive(diskName, bytes, "merge", string.IsNullOrWhiteSpace(effectiveTarget) ? null : effectiveTarget); }
            catch (Exception ex) { return new { ok = false, error = "导入失败：" + ex.Message, downloadedFile = diskPath }; }
            var importJson = JsonDefaults.ToJson(importResult);
            bool importOk; string importError = ""; string? importedMod = null;
            using (var idoc = JsonDocument.Parse(importJson))
            {
                var ir = idoc.RootElement;
                importOk = ir.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                if (!importOk) importError = ir.TryGetProperty("error", out var er) ? (er.GetString() ?? "导入失败") : "导入失败";
                if (ir.TryGetProperty("mod", out var mm) && mm.ValueKind == JsonValueKind.String) importedMod = mm.GetString();
            }
            if (!importOk) return new { ok = false, error = importError, downloadedFile = diskPath, modId = plan.ModId };
            var installedName = !string.IsNullOrWhiteSpace(effectiveTarget) ? effectiveTarget! : !string.IsNullOrWhiteSpace(importedMod) ? importedMod! : SafeFileName(plan.ModName);
            var now = IsoNow();
            var wasUpdate = existing != null;
            if (existing == null) { existing = new NexusTrackedMod { ModId = plan.ModId }; tracking.Add(existing); }
            existing.ModId = plan.ModId;
            existing.Name = plan.ModName; existing.Author = plan.Author; existing.Summary = plan.Summary; existing.PictureUrl = plan.Picture; existing.PageUrl = plan.PageUrl;
            existing.Version = plan.Version.Length > 0 ? plan.Version : plan.FileVersion;
            existing.LatestVersion = existing.Version; existing.FileId = plan.FileId; existing.FileName = plan.FileName;
            existing.InstalledName = installedName; existing.InstalledAt = now; existing.LastChecked = now; existing.UpdateAvailable = false;
            SaveNexusTracking(tracking);
            return new
            {
                ok = true, modId = plan.ModId, name = plan.ModName, version = existing.Version, latestVersion = existing.Version,
                fileId = plan.FileId, fileName = plan.FileName, installedName, updated = wasUpdate, downloadedFile = diskPath,
                sizeBytes = bytes.LongLength, downloadSource,
                message = $"{(wasUpdate ? "已更新" : "已安装")} {plan.ModName} {existing.Version}（{(downloadSource == "official-rest" ? "Nexus 官方直链" : "通过 Nexus · 应用内网页直链")}）",
            };
        }
        catch (OperationCanceledException)
        {
            if (tmpPath.Length > 0) { try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { } }
            return new { ok = false, cancelled = true, error = "已取消下载" };
        }
        catch (Exception ex) { return new { ok = false, error = "Nexus 下载/安装失败：" + ex.Message }; }
    }

    private static int NexusInt(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s)) return s;
        return 0;
    }

    private static string NormalizeNexusName(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder();
        foreach (var c in s.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>
    /// 检查模组管理器里的每一个已安装 Mod（不只看通过本应用安装的追踪列表）：
    /// 优先用已知 Nexus ModId；未知的按本地目录名 / 显示名在 Nexus 搜索同名条目，再比较本地版本与 Nexus 最新版本。
    /// </summary>
    private sealed class InstalledModCheckOutcome
    {
        public ModInfo Mod { get; set; } = null!;
        public NexusTrackedMod? Tracked { get; set; }
        public bool Matched { get; set; }
        public bool IsUpdate { get; set; }
        public object? Item { get; set; }
        public object? UnmatchedItem { get; set; }
        public object? FailedItem { get; set; }
        public string RemoteVersion { get; set; } = "";
        public string RemoteName { get; set; } = "";
    }

    /// <summary>在单个工作线程中检查一个 Mod（不修改共享集合，可安全并发调用）。</summary>
    private InstalledModCheckOutcome CheckInstalledMod(ModInfo m, NexusTrackedMod? tr)
    {
        var outcome = new InstalledModCheckOutcome { Mod = m, Tracked = tr };
        var nexusModId = 0; var remoteName = ""; var remoteVersion = ""; var remoteAuthor = ""; var summary = ""; var picture = ""; var updatedAt = "";
        var found = false;
        if (tr != null && TryFetchNexusDetail(tr.ModId, out var knownMod, out _, out _, out _))
        {
            nexusModId = NexusInt(knownMod, "modId"); if (nexusModId == 0) nexusModId = tr.ModId;
            remoteName = NexusStr(knownMod, "name"); remoteVersion = NexusStr(knownMod, "version"); remoteAuthor = NexusStr(knownMod, "author");
            summary = NexusStr(knownMod, "summary"); picture = NexusStr(knownMod, "pictureUrl"); updatedAt = NexusStr(knownMod, "updatedAt");
            found = true;
        }
        else
        {
            var targetNames = new HashSet<string>(StringComparer.Ordinal);
            var n1 = NormalizeNexusName(m.Name); var n2 = NormalizeNexusName(m.DisplayName);
            if (n1.Length > 0) targetNames.Add(n1);
            if (n2.Length > 0) targetNames.Add(n2);
            var terms = new List<string> { m.Name };
            if (!string.IsNullOrWhiteSpace(m.DisplayName) && !m.DisplayName.Equals(m.Name, StringComparison.OrdinalIgnoreCase)) terms.Add(m.DisplayName);
            string lastError = "";
            foreach (var term in terms)
            {
                try
                {
                    using var sdoc = JsonDocument.Parse(JsonDefaults.ToJson(NexusSearch(term, "relevance", "DESC", 0, 10, false)));
                    var sr = sdoc.RootElement;
                    if (!sr.TryGetProperty("ok", out var sok) || sok.ValueKind != JsonValueKind.True)
                    {
                        lastError = sr.TryGetProperty("error", out var se) ? (se.GetString() ?? "Nexus 搜索失败") : "Nexus 搜索失败";
                        continue;
                    }
                    if (!sr.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array) continue;
                    foreach (var candidate in nodes.EnumerateArray())
                    {
                        var candName = NexusStr(candidate, "name");
                        if (!targetNames.Contains(NormalizeNexusName(candName))) continue;
                        nexusModId = NexusInt(candidate, "modId"); remoteName = candName; remoteVersion = NexusStr(candidate, "version");
                        remoteAuthor = NexusStr(candidate, "author"); summary = NexusStr(candidate, "summary"); picture = NexusStr(candidate, "pictureUrl"); updatedAt = NexusStr(candidate, "updatedAt");
                        found = true; break;
                    }
                    if (found) break;
                }
                catch (Exception ex) { lastError = ex.Message; }
            }
            if (!found && !string.IsNullOrWhiteSpace(lastError))
            {
                outcome.FailedItem = new { modName = m.Name, error = lastError };
                return outcome;
            }
        }
        if (!found || nexusModId <= 0)
        {
            outcome.UnmatchedItem = new { modName = m.Name, displayName = m.DisplayName, localVersion = m.Version, reason = "Nexus 上未找到同名 Mod" };
            return outcome;
        }
        var cmp = string.IsNullOrWhiteSpace(m.Version) || string.IsNullOrWhiteSpace(remoteVersion) ? -999 : CompareVersions(remoteVersion, m.Version);
        var status = string.IsNullOrWhiteSpace(remoteVersion) ? "unknown" : string.IsNullOrWhiteSpace(m.Version) ? "unknown" : cmp > 0 ? "update" : cmp == 0 ? "latest" : "local_newer";
        var isUpdate = status == "update";
        outcome.Matched = true;
        outcome.IsUpdate = isUpdate;
        outcome.RemoteVersion = remoteVersion;
        outcome.RemoteName = remoteName;
        outcome.Item = new
        {
            modName = m.Name, displayName = m.DisplayName, localVersion = m.Version, modId = nexusModId, nexusName = remoteName,
            latestVersion = remoteVersion, author = remoteAuthor, summary, updatedAt, pictureUrl = picture,
            pageUrl = $"{NexusWebBase}/{NexusDomain}/mods/{nexusModId}", status, updateAvailable = isUpdate,
        };
        return outcome;
    }

    /// <summary>
    /// 检查模组管理器里的每一个已安装 Mod（不只看通过本应用安装的追踪列表）：
    /// 优先用已知 Nexus ModId；未知的按本地目录名 / 显示名在 Nexus 搜索同名条目，再比较本地版本与 Nexus 最新版本。
    /// 多个 Mod 以受控并发请求（默认 8 个线程，可用 DMM_NEXUS_CHECK_CONCURRENCY 调整 1–16），并复用共享 HttpClient 连接池。
    /// </summary>
    public object NexusCheckInstalledMods()
    {
        var mods = ScanMods().Where(m => !m.Missing).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var tracking = LoadNexusTracking();
        var maxDegree = 8;
        if (int.TryParse(Environment.GetEnvironmentVariable("DMM_NEXUS_CHECK_CONCURRENCY"), out var configured))
            maxDegree = Math.Clamp(configured, 1, 16);
        // 先解析并缓存游戏 ID，避免首批并发查询各自重复请求 GameId。
        if (mods.Count > 0) TryGetNexusGameId(out _, out _, out _);
        var outcomes = new InstalledModCheckOutcome[mods.Count];
        Parallel.For(0, mods.Count, new ParallelOptions { MaxDegreeOfParallelism = maxDegree }, i =>
        {
            var m = mods[i];
            var tr = tracking.FirstOrDefault(t => t.InstalledName.Equals(m.Name, StringComparison.OrdinalIgnoreCase));
            outcomes[i] = CheckInstalledMod(m, tr);
        });
        var updates = new List<object>();
        var matched = new List<object>();
        var unmatched = new List<object>();
        var failed = new List<object>();
        var now = IsoNow();
        var trackingDirty = false;
        foreach (var outcome in outcomes)
        {
            if (outcome == null) continue;
            if (outcome.FailedItem != null) { failed.Add(outcome.FailedItem); continue; }
            if (outcome.UnmatchedItem != null) { unmatched.Add(outcome.UnmatchedItem); continue; }
            if (!outcome.Matched || outcome.Item == null) continue;
            matched.Add(outcome.Item);
            if (outcome.IsUpdate) updates.Add(outcome.Item);
            var tr = outcome.Tracked;
            if (tr != null)
            {
                tr.LatestVersion = outcome.RemoteVersion; tr.UpdateAvailable = outcome.IsUpdate; tr.LastChecked = now;
                if (!string.IsNullOrWhiteSpace(outcome.RemoteName)) tr.Name = outcome.RemoteName;
                trackingDirty = true;
            }
        }
        if (trackingDirty) SaveNexusTracking(tracking);
        var (key, _) = GetNexusApiKeyInfo();
        return new
        {
            ok = true, checkedAt = now, totalMods = mods.Count, matchedCount = matched.Count, updateCount = updates.Count,
            updates, matched, unmatched, failed, needKey = key == null, concurrency = maxDegree,
        };
    }

    public object NexusCheckUpdates()
    {
        var (cookie, _) = GetNexusCookieInfo();
        if (cookie == null) return new { ok = false, needLogin = true, error = "请先点击「登录 Nexus Mods」在应用内完成网页登录" };
        var tracking = LoadNexusTracking();
        var failed = new List<object>();
        var anySuccess = false;
        var now = IsoNow();
        foreach (var t in tracking)
        {
            if (!TryFetchNexusDetail(t.ModId, out var mod, out _, out var error, out _))
            {
                failed.Add(new { modId = t.ModId, name = t.Name, error });
                continue;
            }
            anySuccess = true;
            var remote = NexusStr(mod, "version");
            if (remote.Length == 0) remote = t.Version;
            t.LatestVersion = remote;
            t.UpdateAvailable = CompareVersions(remote, t.Version) > 0;
            t.LastChecked = now;
            if (NexusStr(mod, "name").Length > 0) t.Name = NexusStr(mod, "name");
        }
        if (tracking.Count > 0 && anySuccess) SaveNexusTracking(tracking);
        var ups = tracking.Where(t => t.UpdateAvailable).ToList();
        var settings = LoadNexusSettings();
        settings.LastCheck = now;
        settings.LastResult = failed.Count == 0 ? (ups.Count > 0 ? $"{ups.Count} 个更新可用" : "全部已是最新") : $"{ups.Count} 个更新可用，{failed.Count} 项检查失败";
        SaveNexusSettings(settings);
        return new { ok = true, checkedCount = tracking.Count, trackCount = tracking.Count, updateCount = ups.Count, updates = ups, tracking, failed, lastCheck = now, message = settings.LastResult };
    }

    public object NexusAutoUpdate()
    {
        var check = NexusCheckUpdates();
        var json = JsonDefaults.ToJson(check);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("ok", out var okEl) || okEl.ValueKind != JsonValueKind.True)
        {
            var err = doc.RootElement.TryGetProperty("error", out var errEl) ? (errEl.GetString() ?? "检查更新失败") : "检查更新失败";
            return new { ok = false, error = err, check };
        }
        var pending = LoadNexusTracking().Where(t => t.UpdateAvailable).ToList();
        if (pending.Count == 0)
            return new { ok = true, updateCount = 0, updated = Array.Empty<object>(), failed = Array.Empty<object>(), message = "没有可用更新" };
        var updated = new List<object>(); var failed = new List<object>();
        foreach (var t in pending)
        {
            var r = NexusInstallMod(t.ModId, null);
            using var rdoc = JsonDocument.Parse(JsonDefaults.ToJson(r));
            var rr = rdoc.RootElement;
            if (rr.TryGetProperty("ok", out var rOk) && rOk.ValueKind == JsonValueKind.True)
                updated.Add(new { modId = t.ModId, name = t.Name, version = rr.TryGetProperty("version", out var vv) ? vv.GetString() : t.LatestVersion });
            else
                failed.Add(new { modId = t.ModId, name = t.Name, error = rr.TryGetProperty("error", out var er) ? er.GetString() ?? "更新失败" : "更新失败" });
        }
        var final = LoadNexusTracking();
        return new { ok = true, updateCount = pending.Count, updated, failed, updateRemaining = final.Count(t => t.UpdateAvailable), message = $"自动更新完成：成功 {updated.Count}，失败 {failed.Count}" };
    }

    public object NexusUntrack(int modId)
    {
        var tracking = LoadNexusTracking();
        var removed = tracking.RemoveAll(t => t.ModId == modId);
        if (removed > 0) SaveNexusTracking(tracking);
        return new { ok = true, removed, trackedCount = tracking.Count };
    }
}
