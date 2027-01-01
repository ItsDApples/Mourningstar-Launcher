using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Dmm.Core;
using Xunit;

namespace Dmm.Core.Tests;

public sealed class NexusTests : IDisposable
{
    private sealed class FakeNexusHandler : HttpMessageHandler
    {
        public string RemoteVersion { get; set; } = "2.0.0";
        public bool ForbidLink { get; set; }
        public bool WebSessionFails { get; set; }
        public List<string> Requests { get; } = new();
        public List<string> CookieHeaders { get; } = new();
        public string? LastApiKey { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            lock (Requests) Requests.Add(url);
            if (request.Headers.TryGetValues("Cookie", out var cookies)) CookieHeaders.Add(cookies.FirstOrDefault() ?? "");
            if (request.RequestUri.Host.EndsWith("nexus-cdn.com", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(MakeZip()) });
            if (request.Headers.TryGetValues("apikey", out var keys)) LastApiKey = keys.FirstOrDefault();
            if (url.EndsWith("/v1/users/validate.json"))
                return Json("{\"user_id\":123,\"name\":\"Tester\",\"is_premium\":true,\"is_supporter\":false,\"profile_url\":\"https://www.nexusmods.com/users/123\"}");
            if (url.Contains("/files/777/download_link.json"))
            {
                if (ForbidLink) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{\"message\":\"Not premium\"}") });
                return Json("[{\"name\":\"CDN\",\"short_name\":\"cdn\",\"URI\":\"https://files.nexus-cdn.com/files/TestModX-2.0.0.zip\"}]");
            }
            if (url.StartsWith("https://www.nexusmods.com/warhammer40kdarktide/mods/500?tab=files"))
            {
                if (WebSessionFails) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Please sign in</html>") });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html><script>const x = '?game_id=42';</script></html>") });
            }
            if (url.StartsWith("https://www.nexusmods.com/Core/Libs/Common/Managers/Downloads?GenerateDownloadUrl"))
            {
                if (WebSessionFails || request.Headers.GetValues("Cookie").All(c => !c.Contains("nexusmods_session=")))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("forbidden") });
                return Json("{\"url\":\"https://files.nexus-cdn.com/files/TestModX-2.0.0.zip\"}");
            }
            if (url.EndsWith("/graphql"))
            {
                var body = request.Content!.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
                if (body.Contains("query GameId")) return Json("{\"data\":{\"game\":{\"id\":\"42\",\"domainName\":\"warhammer40kdarktide\",\"name\":\"Darktide\"}}}");
                if (body.Contains("query SearchMods"))
                    return Json("{\"data\":{\"mods\":{\"totalCount\":1,\"nodes\":[{\"modId\":500,\"name\":\"TestModX\",\"summary\":\"demo summary\",\"author\":\"Tester\",\"version\":\"2.0.0\",\"downloads\":1234,\"endorsements\":56,\"fileSize\":1024,\"adultContent\":false,\"modCategory\":{\"name\":\"Gameplay\"}}]}}}");
                if (body.Contains("query ModDetail"))
                    return Json("{\"data\":{\"mod\":{\"modId\":500,\"name\":\"TestModX\",\"summary\":\"demo summary\",\"description\":\"[b]Hello[/b] <br /> world\",\"author\":\"Tester\",\"version\":\"" + RemoteVersion + "\",\"downloads\":1234,\"endorsements\":56,\"pictureUrl\":\"\",\"updatedAt\":\"2026-12-30T00:00:00Z\",\"modCategory\":{\"name\":\"Gameplay\"}},\"modFiles\":[{\"fileId\":777,\"name\":\"TestModX \" ,\"version\":\"" + RemoteVersion + "\",\"category\":\"MAIN\",\"sizeInBytes\":\"1024\",\"totalDownloads\":100,\"date\":1797281120}]}}");
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("not found") });
        }

        public static Task<HttpResponseMessage> Json(string s) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(s, Encoding.UTF8, "application/json") });

        public static byte[] MakeZip()
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                var e = zip.CreateEntry("TestModX/TestModX.mod");
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write("return { version = \"2.0.0\", packages = {} }");
            }
            return ms.ToArray();
        }
    }

    private readonly string _root;
    private readonly string _game;
    private readonly string _data;
    private readonly FakeNexusHandler _handler = new();
    private readonly Workspace _ws;
    private readonly string? _oldCookieEnv;
    private readonly string? _oldApiKeyEnv;

    public NexusTests()
    {
        _oldCookieEnv = Environment.GetEnvironmentVariable("NEXUS_SESSION_COOKIE");
        Environment.SetEnvironmentVariable("NEXUS_SESSION_COOKIE", null);
        _oldApiKeyEnv = Environment.GetEnvironmentVariable("NEXUS_API_KEY");
        Environment.SetEnvironmentVariable("NEXUS_API_KEY", null);
        _root = Path.Combine(Path.GetTempPath(), "dmm_nexus_tests_" + Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_root, "data");
        _game = Path.Combine(_root, "game");
        Directory.CreateDirectory(Path.Combine(_game, "mods"));
        Directory.CreateDirectory(Path.Combine(_game, "bundle"));
        _ws = new Workspace(_data) { NexusHandler = _handler };
        Assert.True(_ws.SetGameDir(_game));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("NEXUS_SESSION_COOKIE", _oldCookieEnv);
        Environment.SetEnvironmentVariable("NEXUS_API_KEY", _oldApiKeyEnv);
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void Search_UsesPublicWebGraphQlWithoutApiKey()
    {
        var s = _ws.NexusSearch("TestMod", "downloads");
        var json = JsonDefaults.ToJson(s);
        Assert.Contains("\"ok\": true", json);
        Assert.Contains("\"totalCount\": 1", json);
        Assert.Contains("TestModX", json);
        Assert.Contains(_handler.Requests, r => r.EndsWith("api-router.nexusmods.com/graphql"));
    }

    [Fact]
    public void Search_WorksWithoutLoginOrApiKey()
    {
        var json = JsonDefaults.ToJson(_ws.NexusSearch("anything"));
        Assert.Contains("\"ok\": true", json);
        Assert.Contains("\"totalCount\": 1", json);
    }

    [Fact]
    public void Install_CheckUpdate_AndAutoUpdate_RoundTrip()
    {
        Environment.SetEnvironmentVariable("NEXUS_SESSION_COOKIE", "nexusmods_session=test-session");
        var install = _ws.NexusInstallMod(500);
        var ijson = JsonDefaults.ToJson(install);
        Assert.Contains("\"ok\": true", ijson);
        Assert.Contains("TestModX", ijson);
        Assert.Contains("已安装", ijson);
        Assert.True(Directory.Exists(Path.Combine(_game, "mods", "TestModX")));
        Assert.True(File.Exists(Path.Combine(_ws.NexusDownloadsDir, "TestModX-777.zip")));
        var state0 = JsonDefaults.ToJson(_ws.GetNexusState());
        Assert.Contains("\"trackedCount\": 1", state0);
        Assert.Contains("\"updateCount\": 0", state0);

        _handler.RemoteVersion = "2.1.0";
        var check = JsonDefaults.ToJson(_ws.NexusCheckUpdates());
        Assert.Contains("\"updateCount\": 1", check);
        Assert.Contains("\"updateAvailable\": true", check);
        Assert.Contains("2.1.0", check);
        var auto = JsonDefaults.ToJson(_ws.NexusAutoUpdate());
        Assert.Contains("\"ok\": true", auto);
        Assert.Contains("自动更新完成：成功 1，失败 0", auto);
        var state1 = JsonDefaults.ToJson(_ws.GetNexusState());
        Assert.Contains("\"updateCount\": 0", state1);
        Assert.Contains("\"version\": \"2.1.0\"", state1);
    }

    [Fact]
    public void Install_WithoutLogin_ReturnsNeedLoginFallback()
    {
        var json = JsonDefaults.ToJson(_ws.NexusInstallMod(500));
        Assert.Contains("\"ok\": false", json);
        Assert.Contains("\"needLogin\": true", json);
        Assert.Contains("\"requiresManual\": true", json);
        Assert.Contains("tab=files", json);
        Assert.False(Directory.Exists(Path.Combine(_game, "mods", "TestModX")));
    }

    [Fact]
    public void Install_WithWebSessionCookie_UsesGenerateDownloadUrlFlow()
    {
        Environment.SetEnvironmentVariable("NEXUS_SESSION_COOKIE", "test-session-value");
        var state = JsonDefaults.ToJson(_ws.GetNexusState());
        Assert.Contains("\"hasSessionCookie\": true", state);
        Assert.Contains("\"cookieSource\": \"env\"", state);
        var json = JsonDefaults.ToJson(_ws.NexusInstallMod(500));
        Assert.Contains("\"ok\": true", json);
        Assert.Contains("\"downloadSource\": \"webview-session\"", json);
        Assert.Contains("应用内网页直链", json);
        Assert.Contains(_handler.Requests, r => r.Contains("GenerateDownloadUrl"));
        Assert.Contains(_handler.Requests, r => r.Contains("/warhammer40kdarktide/mods/500?tab=files"));
        Assert.Contains("nexusmods_session=test-session-value", _handler.CookieHeaders);
        Assert.True(Directory.Exists(Path.Combine(_game, "mods", "TestModX")));
    }

    [Fact]
    public void Install_WithExpiredWebSession_ReturnsManualWithConfiguredFlag()
    {
        _handler.WebSessionFails = true;
        Environment.SetEnvironmentVariable("NEXUS_SESSION_COOKIE", "nexusmods_session=expired");
        var json = JsonDefaults.ToJson(_ws.NexusInstallMod(500));
        Assert.Contains("\"ok\": false", json);
        Assert.Contains("\"requiresManual\": true", json);
        Assert.Contains("\"webSessionConfigured\": true", json);
        Assert.Contains("网页会话直链失败", json);
        Assert.False(Directory.Exists(Path.Combine(_game, "mods", "TestModX")));
    }

    [Fact]
    public void ParseNexusHostsRelay_DetectsS302LoopbackEntries()
    {
        var hosts = "127.0.0.1 localhost\n127.0.0.1 api-router.nexusmods.com #S302\n127.0.0.1 files.nexus-cdn.com #S302\n";
        Assert.Equal("127.0.0.1", Workspace.ParseNexusHostsRelay(hosts));
        Assert.Equal("::1", Workspace.ParseNexusHostsRelay("::1 users.nexusmods.com #S302"));
        Assert.Null(Workspace.ParseNexusHostsRelay("# 127.0.0.1 api.nexusmods.com\n1.2.3.4 api.nexusmods.com\n127.0.0.1 example.com #S302"));
    }

    [Fact]
    public void CheckInstalledMods_ScansEveryLocalModAndFindsUpdateByName()
    {
        var dir = Path.Combine(_game, "mods", "TestModX");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "TestModX.mod"), "return { version = \"1.0.0\", packages = {} }");
        var other = Path.Combine(_game, "mods", "UnmatchedLocal");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "UnmatchedLocal.mod"), "return { version = \"0.1.0\", packages = {} }");
        Environment.SetEnvironmentVariable("DMM_NEXUS_CHECK_CONCURRENCY", "4");
        string json;
        try { json = JsonDefaults.ToJson(_ws.NexusCheckInstalledMods()); }
        finally { Environment.SetEnvironmentVariable("DMM_NEXUS_CHECK_CONCURRENCY", null); }
        Assert.Contains("\"ok\": true", json);
        Assert.Contains("\"totalMods\": 2", json);
        Assert.Contains("\"matchedCount\": 1", json);
        Assert.Contains("\"updateCount\": 1", json);
        Assert.Contains("\"concurrency\": 4", json);
        Assert.Contains("\"modName\": \"TestModX\"", json);
        Assert.Contains("\"modName\": \"UnmatchedLocal\"", json);
        Assert.Contains("\"localVersion\": \"1.0.0\"", json);
        Assert.Contains("\"latestVersion\": \"2.0.0\"", json);
        Assert.Contains("\"modId\": 500", json);
    }

    [Fact]
    public void Install_WithTargetName_OverwritesExistingLocalFolderAndTracksIt()
    {
        Environment.SetEnvironmentVariable("NEXUS_SESSION_COOKIE", "nexusmods_session=test-session");
        var dir = Path.Combine(_game, "mods", "MyLocalMod");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "MyLocalMod.mod"), "old");
        var json = JsonDefaults.ToJson(_ws.NexusInstallMod(500, null, "MyLocalMod"));
        Assert.Contains("\"ok\": true", json);
        Assert.Contains("\"installedName\": \"MyLocalMod\"", json);
        Assert.True(File.Exists(Path.Combine(dir, "TestModX.mod")));
        var state = JsonDefaults.ToJson(_ws.GetNexusState());
        Assert.Contains("\"installedName\": \"MyLocalMod\"", state);
        Assert.Contains("\"trackedCount\": 1", state);
    }

    [Fact]
    public void BrowserPreparedDownload_UsesTokenUrlAndRejectsReplayOrForeignHost()
    {
        Environment.SetEnvironmentVariable("NEXUS_SESSION_COOKIE", "nexusmods_session=test-session");
        var prep = JsonDefaults.ToJson(_ws.NexusPrepareBrowserDownload(500, null, "MyLocalMod"));
        Assert.Contains("\"ok\": true", prep);
        Assert.Contains("\"gameId\": \"42\"", prep);
        using var pdoc = JsonDocument.Parse(prep);
        var token = pdoc.RootElement.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));
        var bad = JsonDefaults.ToJson(_ws.NexusInstallBrowserDownload(token!, "https://evil.example.test/file.zip"));
        Assert.Contains("\"ok\": false", bad);
        // token 一次性：域名校验失败后已消费，需重新准备
        var prep2 = JsonDefaults.ToJson(_ws.NexusPrepareBrowserDownload(500, null, "MyLocalMod"));
        using var pdoc2 = JsonDocument.Parse(prep2);
        var token2 = pdoc2.RootElement.GetProperty("token").GetString();
        var ok = JsonDefaults.ToJson(_ws.NexusInstallBrowserDownload(token2!, "https://files.nexus-cdn.com/files/TestModX-2.0.0.zip"));
        Assert.Contains("\"ok\": true", ok);
        Assert.Contains("\"installedName\": \"MyLocalMod\"", ok);
        var replay = JsonDefaults.ToJson(_ws.NexusInstallBrowserDownload(token2!, "https://files.nexus-cdn.com/files/TestModX-2.0.0.zip"));
        Assert.Contains("\"ok\": false", replay);
        Assert.Contains("下载会话已失效", replay);
    }

    [Fact]
    public void OfficialDownload_WithApiKey_PremiumGetsDirectLink()
    {
        Environment.SetEnvironmentVariable("NEXUS_API_KEY", "test-api-key");
        var prep = JsonDefaults.ToJson(_ws.NexusPrepareOfficialDownload(500, null, null));
        Assert.Contains("\"ok\": true", prep);
        using var pdoc = JsonDocument.Parse(prep);
        var token = pdoc.RootElement.GetProperty("token").GetString();
        var res = JsonDefaults.ToJson(_ws.NexusBeginOfficialDownload(token!, null));
        Assert.Contains("\"ok\": true", res);
        Assert.Contains("\"downloadSource\": \"official-rest\"", res);
        Assert.Contains("Nexus 官方直链", res);
        Assert.Equal("test-api-key", _handler.LastApiKey);
        Assert.Contains(_handler.Requests, r => r.Contains("/files/777/download_link.json"));
    }

    [Fact]
    public void OfficialDownload_FreeAccountRequiresNxmThenRetriesWithKeyAndExpires()
    {
        Environment.SetEnvironmentVariable("NEXUS_API_KEY", "test-api-key");
        _handler.ForbidLink = true;
        var prep = JsonDefaults.ToJson(_ws.NexusPrepareOfficialDownload(500, null, null));
        using var pdoc = JsonDocument.Parse(prep);
        var token = pdoc.RootElement.GetProperty("token").GetString();
        var first = JsonDefaults.ToJson(_ws.NexusBeginOfficialDownload(token!, null));
        Assert.Contains("\"premiumRequired\": true", first);
        Assert.Contains("nmm=1", first);
        _handler.ForbidLink = false;
        var nxm = "nxm://warhammer40kdarktide/mods/500/files/777?key=abc%2B1&expires=1794200000";
        var second = JsonDefaults.ToJson(_ws.NexusBeginOfficialDownload(token!, nxm));
        Assert.Contains("\"ok\": true", second);
        Assert.Contains("\"downloadSource\": \"official-rest\"", second);
        Assert.Contains(_handler.Requests, r => r.Contains("download_link.json?key=abc%2B1&expires=1794200000"));
        Assert.Equal("test-api-key", _handler.LastApiKey);
    }

    [Fact]
    public void ApiKey_SaveValidateAndClear_RoundTrip()
    {
        var saved = JsonDefaults.ToJson(_ws.SaveNexusApiKey("saved-key"));
        Assert.Contains("\"ok\": true", saved);
        Assert.Contains("\"hasApiKey\": true", JsonDefaults.ToJson(_ws.GetNexusState()));
        Assert.Contains("\"keySource\": \"dpapi\"", JsonDefaults.ToJson(_ws.GetNexusState()));
        var validated = JsonDefaults.ToJson(_ws.ValidateNexusApiKey());
        Assert.Contains("\"ok\": true", validated);
        Assert.Contains("\"name\": \"Tester\"", validated);
        Assert.Contains("\"isPremium\": true", validated);
        Assert.Equal("saved-key", _handler.LastApiKey);
        _ws.ClearNexusApiKey();
        Assert.Contains("\"hasApiKey\": false", JsonDefaults.ToJson(_ws.GetNexusState()));
    }
}
