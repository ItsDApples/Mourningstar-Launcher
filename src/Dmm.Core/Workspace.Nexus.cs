using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dmm.Core;

public sealed partial class Workspace
{
    private const string NexusDomain = "warhammer40kdarktide";
    private const string NexusApiBase = "https://api.nexusmods.com";
    private const string NexusWebBase = "https://www.nexusmods.com";
    private string? _nexusGameIdCache;

    /// <summary>测试时可注入假 HttpMessageHandler；生产环境为 null，使用系统默认网络。</summary>
    public HttpMessageHandler? NexusHandler { get; set; }

    public string NexusKeyFile => Path.Combine(Paths.DataDir, "nexus_key.dat");
    public string NexusCookieFile => Path.Combine(Paths.DataDir, "nexus_cookie.dat");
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
            if (!CryptProtectData(ref input, "DMM-Nexus-API-Key", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var output))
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

    private (string? Key, string Source) GetNexusKeyInfo()
    {
        var env = Environment.GetEnvironmentVariable("NEXUS_API_KEY");
        if (!string.IsNullOrWhiteSpace(env)) return (env.Trim(), "env");
        try
        {
            if (File.Exists(NexusKeyFile))
            {
                var blob = Convert.FromBase64String(File.ReadAllText(NexusKeyFile, Encoding.ASCII).Trim());
                var key = UnprotectForCurrentUser(blob).Trim();
                if (key.Length > 0) return (key, "dpapi");
            }
        }
        catch { /* 损坏或换用户后无法解密，按未配置处理 */ }
        return (null, "none");
    }

    public object SaveNexusKey(string key)
    {
        try
        {
            var clean = (key ?? "").Trim();
            if (clean.Length == 0)
            {
                if (File.Exists(NexusKeyFile)) File.Delete(NexusKeyFile);
                return new { ok = true, cleared = true };
            }
            Directory.CreateDirectory(Paths.DataDir);
            var blob = ProtectForCurrentUser(clean);
            File.WriteAllText(NexusKeyFile, Convert.ToBase64String(blob), Encoding.ASCII);
            return new { ok = true, keySource = "dpapi" };
        }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
    }

    public object ClearNexusKey()
    {
        try { if (File.Exists(NexusKeyFile)) File.Delete(NexusKeyFile); return new { ok = true }; }
        catch (Exception ex) { return new { ok = false, error = ex.Message }; }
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
        var (key, source) = GetNexusKeyInfo();
        var (cookie, cookieSource) = GetNexusCookieInfo();
        var settings = LoadNexusSettings();
        var tracking = LoadNexusTracking();
        return new
        {
            ok = true, hasKey = key != null, keySource = source, gameDomain = NexusDomain,
            hasSessionCookie = cookie != null, cookieSource,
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
        var client = NexusHandler != null ? new HttpClient(NexusHandler, disposeHandler: false) : new HttpClient();
        client.Timeout = timeout ?? TimeSpan.FromSeconds(35);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"DarktideModManagerTauri/{Constants.Version}");
        return client;
    }

    private static void AddNexusHeaders(HttpRequestMessage req, string key)
    {
        req.Headers.TryAddWithoutValidation("apikey", key);
        req.Headers.TryAddWithoutValidation("Application-Name", "DarktideModManagerTauri");
        req.Headers.TryAddWithoutValidation("Application-Version", Constants.Version);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private static string ShortBody(string body) => (body ?? "").Length > 300 ? body![..300] : (body ?? "");

    public object ValidateNexusKey()
    {
        var (key, _) = GetNexusKeyInfo();
        if (key == null) return new { ok = false, needKey = true, error = "尚未配置 Nexus Mods API Key" };
        try
        {
            using var client = CreateNexusClient();
            using var req = new HttpRequestMessage(HttpMethod.Get, NexusApiBase + "/v1/users/validate.json");
            AddNexusHeaders(req, key);
            using var resp = client.SendAsync(req).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode)
            {
                var msg = resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? "API Key 无效或已过期" : $"Nexus 返回 HTTP {(int)resp.StatusCode}：{ShortBody(body)}";
                return new { ok = false, status = (int)resp.StatusCode, error = msg };
            }
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
            bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            return new
            {
                ok = true, name = S("name"), userId = r.TryGetProperty("user_id", out var uid) ? uid.GetRawText() : "",
                isPremium = B("is_premium"), isSupporter = B("is_supporter"), profileUrl = S("profile_url"), email = S("email"),
            };
        }
        catch (Exception ex) { return new { ok = false, error = "连接 Nexus 失败：" + ex.Message }; }
    }

    private bool TryNexusGraphQl(string query, object variables, out JsonElement data, out string error, out bool needKey)
    {
        data = default; error = ""; needKey = false;
        var (key, _) = GetNexusKeyInfo();
        if (key == null) { needKey = true; error = "尚未配置 Nexus Mods API Key，请先在 Nexus 页面填写并验证"; return false; }
        try
        {
            using var client = CreateNexusClient();
            using var req = new HttpRequestMessage(HttpMethod.Post, NexusApiBase + "/v2/graphql");
            AddNexusHeaders(req, key);
            var payload = JsonSerializer.Serialize(new { query, variables });
            req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = client.SendAsync(req).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode)
            {
                error = resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? "Nexus API Key 无效或没有权限访问 GraphQL v2"
                    : $"Nexus GraphQL 返回 HTTP {(int)resp.StatusCode}：{ShortBody(body)}";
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
        catch (Exception ex) { error = "连接 Nexus 失败：" + ex.Message; return false; }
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
            var total = mods.TryGetProperty("totalCount", out var tc) && tc.TryGetInt32(out var n) ? n : 0;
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

    public object NexusInstallMod(int modId, int? fileId = null)
    {
        if (!GameDirValid) return new { ok = false, error = "请先设置正确的游戏目录" };
        if (IsGameRunning()) return new { ok = false, error = "游戏运行中，mod 写操作已锁定；请先关闭游戏" };
        if (!TryFetchNexusDetail(modId, out var mod, out var files, out var error, out var needKey))
            return new { ok = false, error, needKey };
        var modName = NexusStr(mod, "name");
        var version = NexusStr(mod, "version");
        var author = NexusStr(mod, "author");
        var summary = NexusStr(mod, "summary");
        var picture = NexusStr(mod, "pictureUrl");
        var pageUrl = $"{NexusWebBase}/{NexusDomain}/mods/{modId}";
        if (files.ValueKind != JsonValueKind.Array) return new { ok = false, error = "该模组没有可下载的文件" };
        var candidates = new List<(int FileId, string Name, string Version, string Category, long Size)>();
        foreach (var f in files.EnumerateArray())
        {
            if (!f.TryGetProperty("fileId", out var fidEl)) continue;
            var fid = fidEl.ValueKind == JsonValueKind.Number ? fidEl.GetInt32() : int.TryParse(fidEl.GetRawText(), out var tmp) ? tmp : 0;
            var category = NexusStr(f, "category").ToUpperInvariant();
            var name = NexusStr(f, "name");
            if (category == "DELETED" || category == "ARCHIVED" || Regex.IsMatch(name, @"(?i)\b(old|outdated)\b")) continue;
            if (fileId.HasValue && fid != fileId.Value) continue;
            candidates.Add((fid, name, NexusStr(f, "version"), category, f.TryGetProperty("sizeInBytes", out var sz) && sz.TryGetInt64(out var s) ? s : 0));
        }
        if (candidates.Count == 0) return new { ok = false, error = fileId.HasValue ? "找不到指定的文件，或该文件已归档" : "该模组没有可下载的主文件" };
        var chosen = candidates.Where(c => c.Category == "MAIN").OrderByDescending(c => c.FileId).FirstOrDefault();
        if (chosen.FileId == 0) chosen = candidates.OrderByDescending(c => c.FileId).First();
        var (chosenId, chosenName, chosenVersion, _, _) = chosen;

        var (key, _) = GetNexusKeyInfo();
        var (sessionCookie, _) = GetNexusCookieInfo();
        if (key == null && sessionCookie == null) return new { ok = false, needKey = true, error = "尚未配置 Nexus Mods API Key" };
        try
        {
            using var client = CreateNexusClient(TimeSpan.FromMinutes(15));
            string? uri = null;
            var via = "";
            var webError = "";
            var apiError = "";
            var manual = false;
            // 优先尝试网页登录会话直链（与 Edge「Nexus Mods 直链工具」扩展相同的公开网页流程；使用用户自己的登录会话）
            if (sessionCookie != null && TryGetWebSessionDownloadUrl(client, modId, chosenId, sessionCookie, out var webUri, out webError, out _))
            {
                uri = webUri;
                via = "web-session";
            }
            // 回退到官方 API v1 直链（Premium / 作者开启直链的模组可直接返回）
            if (uri == null && key != null)
            {
                var linkUrl = $"{NexusApiBase}/v1/games/{NexusDomain}/mods/{modId}/files/{chosenId}/download_link.json";
                using var linkReq = new HttpRequestMessage(HttpMethod.Get, linkUrl);
                AddNexusHeaders(linkReq, key);
                using var linkResp = client.SendAsync(linkReq).GetAwaiter().GetResult();
                var linkBody = linkResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (!linkResp.IsSuccessStatusCode)
                {
                    manual = linkResp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized;
                    apiError = linkResp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized
                        ? "官方 API 仅对 Premium / 已开启直链的模组返回直链"
                        : $"官方 API 返回 HTTP {(int)linkResp.StatusCode}：{ShortBody(linkBody)}";
                }
                else
                {
                    using var linkDoc = JsonDocument.Parse(linkBody);
                    var root = linkDoc.RootElement;
                    var mirrors = root.ValueKind == JsonValueKind.Array ? root : root.TryGetProperty("result", out var rr) && rr.ValueKind == JsonValueKind.Array ? rr : default;
                    if (mirrors.ValueKind == JsonValueKind.Array)
                        foreach (var m in mirrors.EnumerateArray())
                        {
                            var u = NexusStr(m, "URI");
                            if (IsAllowedNexusDownloadUri(u, out _)) { uri = u; via = "api-v1"; break; }
                        }
                    if (uri == null) apiError = "官方 API 未返回有效的 Nexus 下载链接";
                }
            }
            if (uri == null)
            {
                var detail = sessionCookie != null && webError.Length > 0 ? $"网页会话直链失败：{webError}" : "";
                if (apiError.Length > 0) detail += (detail.Length > 0 ? "；" : "") + apiError;
                return new
                {
                    ok = false, requiresManual = manual || sessionCookie != null, pageUrl = pageUrl + "?tab=files", modId, fileId = chosenId,
                    error = (manual || sessionCookie != null)
                        ? "未取得直链。普通 Nexus 账号需要在 Nexus 网页登录后，在本应用「网页直链」中粘贴自己的 nexusmods_session Cookie 再试；或直接在网页手动下载。" + (detail.Length > 0 ? "（" + detail + "）" : "")
                        : "获取下载链接失败：" + detail,
                    webSessionConfigured = sessionCookie != null,
                };
            }
            Directory.CreateDirectory(NexusDownloadsDir);
            var ext = Path.GetExtension(Uri.UnescapeDataString(new Uri(uri).AbsolutePath));
            if (string.IsNullOrWhiteSpace(ext) || ext.Length > 8) ext = Path.GetExtension(chosenName);
            if (ext is not (".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz")) ext = ".zip";
            var diskName = $"{SafeFileName(modName)}-{chosenId}{ext}";
            var diskPath = Path.Combine(NexusDownloadsDir, diskName);
            var tmpPath = diskPath + ".part";
            using var dlReq = new HttpRequestMessage(HttpMethod.Get, uri);
            dlReq.Headers.TryAddWithoutValidation("User-Agent", $"DarktideModManagerTauri/{Constants.Version} (Windows)");
            if (via == "web-session" && sessionCookie != null)
            {
                dlReq.Headers.TryAddWithoutValidation("Cookie", sessionCookie);
                dlReq.Headers.TryAddWithoutValidation("Referer", pageUrl + "?tab=files");
            }
            using var dlResp = client.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
            {
                if (!dlResp.IsSuccessStatusCode)
                    return new { ok = false, error = $"下载 CDN 返回 HTTP {(int)dlResp.StatusCode}，请稍后重试或到网页手动下载", pageUrl = pageUrl + "?tab=files" };
                using var src = dlResp.Content.ReadAsStream();
                using var dst = File.Create(tmpPath);
                src.CopyTo(dst);
            }
            File.Move(tmpPath, diskPath, true);
            var bytes = File.ReadAllBytes(diskPath);
            var tracking = LoadNexusTracking();
            var existing = tracking.FirstOrDefault(t => t.ModId == modId);
            var targetName = existing?.InstalledName;
            object importResult;
            try { importResult = ImportArchive(diskName, bytes, "merge", string.IsNullOrWhiteSpace(targetName) ? null : targetName); }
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
            if (!importOk) return new { ok = false, error = importError, downloadedFile = diskPath, modId };
            var installedName = !string.IsNullOrWhiteSpace(importedMod) ? importedMod! : !string.IsNullOrWhiteSpace(targetName) ? targetName! : SafeFileName(modName);
            var now = IsoNow();
            var wasUpdate = existing != null;
            if (existing == null) { existing = new NexusTrackedMod { ModId = modId }; tracking.Add(existing); }
            existing.Name = modName; existing.Author = author; existing.Summary = summary; existing.PictureUrl = picture; existing.PageUrl = pageUrl;
            existing.Version = version.Length > 0 ? version : chosenVersion;
            existing.LatestVersion = existing.Version; existing.FileId = chosenId; existing.FileName = chosenName;
            existing.InstalledName = installedName; existing.InstalledAt = now; existing.LastChecked = now; existing.UpdateAvailable = false;
            SaveNexusTracking(tracking);
            return new
            {
                ok = true, modId, name = modName, version = existing.Version, latestVersion = existing.Version,
                fileId = chosenId, fileName = chosenName, installedName, updated = wasUpdate, downloadedFile = diskPath,
                sizeBytes = bytes.LongLength, downloadSource = via,
                message = $"{(wasUpdate ? "已更新" : "已安装")} {modName} {existing.Version}（通过 Nexus{(via == "web-session" ? " · 网页会话直链" : "")}）",
            };
        }
        catch (Exception ex) { return new { ok = false, error = "Nexus 下载/安装失败：" + ex.Message }; }
    }

    public object NexusCheckUpdates()
    {
        var (key, _) = GetNexusKeyInfo();
        if (key == null) return new { ok = false, needKey = true, error = "尚未配置 Nexus Mods API Key" };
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
