using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dmm.Core;
using Xunit;

namespace Dmm.Core.Tests;

public sealed class WorkspaceTests : IDisposable
{
    private readonly string _root;
    private readonly string _data;
    private readonly string _game;
    private readonly Workspace _ws;

    public WorkspaceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "dmm_tests_" + Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_root, "data");
        _game = Path.Combine(_root, "game");
        Directory.CreateDirectory(Path.Combine(_game, "mods"));
        Directory.CreateDirectory(Path.Combine(_game, "bundle"));
        Directory.CreateDirectory(Path.Combine(_game, "binaries", "plugins"));
        Directory.CreateDirectory(Path.Combine(_game, "tools"));
        File.WriteAllText(Path.Combine(_game, "bundle", "bundle_database.data"), "patch_999");
        Directory.CreateDirectory(Path.Combine(_game, "mods", "Alpha", "localization"));
        File.WriteAllText(Path.Combine(_game, "mods", "Alpha", "Alpha.mod"), "return { version = \"1.2.3\", author = \"Tester\", packages = { \"lib_x\", \"content/units/foo\" } }");
        File.WriteAllText(Path.Combine(_game, "mods", "Alpha", "localization", "Alpha_localization.lua"), "return { mod_name = { [\"zh-cn\"] = \"阿尔法\" }, mod_description = { en = \"Alpha description\" } }");
        Directory.CreateDirectory(Path.Combine(_game, "mods", "A La Mode"));
        File.WriteAllText(Path.Combine(_game, "mods", "A La Mode", "A La Mode.mod"), "return { version = \"0.1\", packages = {} }");
        Directory.CreateDirectory(Path.Combine(_game, "mods", "Beta"));
        File.WriteAllText(Path.Combine(_game, "mods", "Beta", "Beta.mod"), "return { version = \"2.0\", packages = {} }");
        Directory.CreateDirectory(Path.Combine(_game, "mods", "base"));
        Directory.CreateDirectory(Path.Combine(_game, "mods", "dmf"));
        File.WriteAllText(Path.Combine(_game, "mods", "mod_load_order.txt"),
            "-- 测试说明\nAlpha    团队包注释\n--A La Mode\n-- 独立注释\n");
        _ws = new Workspace(_data);
        Assert.True(_ws.SetGameDir(_game));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void Scan_ReadsMetadataNotesAndLongestNames()
    {
        _ws.SetNote("Alpha", "我的备注");
        var mods = _ws.ScanMods();
        var alpha = Assert.Single(mods, m => m.Name == "Alpha");
        Assert.True(alpha.Enabled);
        Assert.Equal(1, alpha.Order);
        Assert.Equal("阿尔法", alpha.DisplayName);
        Assert.Equal("Alpha description", alpha.Description);
        Assert.Equal("1.2.3", alpha.Version);
        Assert.Equal("Tester", alpha.Author);
        Assert.Equal("我的备注", alpha.Note);
        Assert.Equal("团队包注释", alpha.PackNote);
        Assert.Contains("lib_x", alpha.Dependencies);
        Assert.DoesNotContain(alpha.Dependencies, d => d.Contains('/'));
        var spaced = Assert.Single(mods, m => m.Name == "A La Mode");
        Assert.False(spaced.Enabled);
        Assert.DoesNotContain(mods, m => m.Name is "base" or "dmf");
    }

    [Fact]
    public void SetLoadOrder_PreservesCommentsDisabledAndAnnotations()
    {
        _ws.SetLoadOrder(new List<string> { "Beta", "Alpha" });
        var raw = _ws.RawLoadOrder();
        Assert.Contains("-- 测试说明", raw);
        Assert.Contains("-- 独立注释", raw);
        Assert.Contains("--A La Mode", raw);
        Assert.Contains("Alpha    团队包注释", raw);
        var enabled = Workspace.EnabledNames(_ws.ReadLoadOrder());
        Assert.Equal(new[] { "Beta", "Alpha" }, enabled);
    }

    [Fact]
    public void SetLoadOrder_CanonicalizesEnabledOrder()
    {
        _ws.SetLoadOrder(new List<string> { "Alpha", "A La Mode" });
        var enabled = Workspace.EnabledNames(_ws.ReadLoadOrder());
        Assert.Equal(new[] { "Alpha", "A La Mode" }, enabled);
        Assert.DoesNotContain("--Alpha", _ws.RawLoadOrder());
    }

    [Fact]
    public void Profiles_RoundTrip()
    {
        _ws.SetLoadOrder(new List<string> { "Beta" });
        var p = _ws.SaveProfile("打宝流");
        Assert.Equal(1, p.Count);
        _ws.SetLoadOrder(new List<string> { "Alpha" });
        var loaded = Assert.Single(_ws.GetProfiles());
        _ws.SetLoadOrder(loaded.Mods);
        Assert.Equal(new[] { "Beta" }, Workspace.EnabledNames(_ws.ReadLoadOrder()));
        Assert.True(_ws.DeleteProfile("打宝流"));
        Assert.Empty(_ws.GetProfiles());
    }

    [Fact]
    public void Backup_RestoreBringsBackRemovedMods()
    {
        _ws.SetLoadOrder(new List<string> { "Alpha" });
        var backup = _ws.CreateBackup("manual", "test");
        Assert.Equal(3, backup.ModCount);
        Directory.Delete(Path.Combine(_game, "mods", "Alpha"), true);
        Assert.DoesNotContain(_ws.ScanMods(), m => m.Name == "Alpha" && !m.Missing);
        var result = _ws.RestoreBackup(backup.Id);
        var json = JsonDefaults.ToJson(result);
        Assert.Contains("\"ok\": true", json);
        Assert.True(Directory.Exists(Path.Combine(_game, "mods", "Alpha")));
        Assert.Equal(new[] { "Alpha" }, Workspace.EnabledNames(_ws.ReadLoadOrder()));
    }

    [Fact]
    public void Dmf_DetectsAndInstallsFromPayload()
    {
        var payload = Path.Combine(_root, "payload");
        foreach (var rel in Constants.DmfRequiredFiles)
        {
            var path = Path.Combine(payload, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, rel.EndsWith(".exe") || rel.EndsWith(".dll") ? "placeholder" : "-- placeholder");
        }
        File.WriteAllText(Path.Combine(payload, "VERSION.txt"), "master 2026-08-19");
        _ws.PayloadDir = payload;
        Assert.False(_ws.GetDmfState().Installed);
        var res = _ws.InstallDmf();
        Assert.Contains("\"ok\": true", JsonDefaults.ToJson(res));
        var state = _ws.GetDmfState();
        Assert.True(state.Installed);
        Assert.Equal("master 2026-08-19", state.PayloadVersion);
        Assert.True(File.Exists(Path.Combine(_game, "mods", "dmf", "dmf.mod")));
    }

    [Fact]
    public void Import_ModsOnlyKeepsExistingOrderAndAddsNewModDisabled()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var e = zip.CreateEntry("mods/Gamma/Gamma.mod");
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write("return { version = \"3.0\", packages = {} }");
            var l = zip.CreateEntry("mods/mod_load_order.txt");
            using (var w = new StreamWriter(l.Open(), new UTF8Encoding(false))) w.Write("Gamma\n");
        }
        var res = _ws.ImportArchive("pack.zip", ms.ToArray(), "mods_only");
        Assert.Contains("\"ok\": true", JsonDefaults.ToJson(res));
        Assert.True(Directory.Exists(Path.Combine(_game, "mods", "Gamma")));
        var raw = _ws.RawLoadOrder();
        Assert.Contains("--Gamma", raw);
        Assert.Equal(new[] { "Alpha" }, Workspace.EnabledNames(_ws.ReadLoadOrder()));
    }

    [Fact]
    public void Export_CreatesReimportableZip()
    {
        _ws.SetLoadOrder(new List<string> { "Alpha" });
        var res = _ws.ExportPack("enabled");
        var json = JsonDefaults.ToJson(res);
        Assert.Contains("\"ok\": true", json);
        var file = Directory.EnumerateFiles(_ws.Paths.ExportsDir, "DMM_enabled_*.zip").Single();
        using var zip = ZipFile.OpenRead(file);
        Assert.Contains(zip.Entries, e => e.FullName.Contains("Alpha/Alpha.mod"));
        Assert.Contains(zip.Entries, e => e.FullName == "mod_load_order.txt");
    }

    private void WriteTestMod(string name, string infoJson)
    {
        var dir = Path.Combine(_game, "mods", name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".mod"), "return { version = \"1.0\", packages = {} }");
        File.WriteAllText(Path.Combine(dir, "info.json"), infoJson);
    }

    [Fact]
    public void CheckDependencies_ReportsMissingInactiveOrderAndCycle()
    {
        WriteTestMod("NeedMissing", "{\"dependencies\":{\"required\":[\"NotInstalled\"]}}");
        WriteTestMod("NeedInactive", "{\"dependencies\":{\"required\":[\"Beta\"]}}");
        WriteTestMod("BeforeAlpha", "{\"dependencies\":{\"self_after\":[\"Alpha\"]}}");
        WriteTestMod("CycleA", "{\"dependencies\":{\"self_after\":[\"CycleB\"]}}");
        WriteTestMod("CycleB", "{\"dependencies\":{\"self_after\":[\"CycleA\"]}}");
        _ws.SetLoadOrder(new List<string> { "NeedMissing", "NeedInactive", "BeforeAlpha", "Alpha", "CycleA", "CycleB" });
        var json = JsonDefaults.ToJson(_ws.CheckDependencies());
        Assert.Contains("\"ok\": false", json);
        Assert.Contains("missing", json);
        Assert.Contains("NotInstalled", json);
        Assert.Contains("inactive", json);
        Assert.Contains("order", json);
        Assert.Contains("cycle", json);
        Assert.Contains("循环依赖", json);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("errors").GetInt32() >= 2);
        Assert.True(doc.RootElement.GetProperty("warnings").GetInt32() >= 2);
    }

    [Fact]
    public void PreviewProfile_ComputesEnableDisableAndReorderDiff()
    {
        _ws.SetLoadOrder(new List<string> { "Alpha", "Beta" });
        _ws.SaveProfile("目标预设");
        _ws.SetLoadOrder(new List<string> { "Beta" });
        var json = JsonDefaults.ToJson(_ws.PreviewProfile("目标预设"));
        Assert.Contains("\"ok\": true", json);
        Assert.Contains("\"hasChanges\": true", json);
        Assert.Contains("Alpha", json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("目标预设", root.GetProperty("profile").GetString());
        Assert.Equal(new[] { "Alpha" }, root.GetProperty("added").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Empty(root.GetProperty("removed").EnumerateArray());
        Assert.Equal(2, root.GetProperty("targetCount").GetInt32());
    }

    [Fact]
    public void ExportDiagnostics_CreatesZipWithReports()
    {
        var res = _ws.ExportDiagnostics();
        var json = JsonDefaults.ToJson(res);
        Assert.Contains("\"ok\": true", json);
        var file = Directory.EnumerateFiles(_ws.Paths.ExportsDir, "DMM_diagnostics_*.zip").Single();
        using var zip = ZipFile.OpenRead(file);
        Assert.Contains(zip.Entries, e => e.FullName == "status.json");
        Assert.Contains(zip.Entries, e => e.FullName == "mods.json");
        Assert.Contains(zip.Entries, e => e.FullName == "diagnostics.json");
        Assert.Contains(zip.Entries, e => e.FullName == "system.txt");
    }

    [Fact]
    public void ShaderStatus_DetectsBuilderAndSupportsDryRun()
    {
        var shaderDir = Path.Combine(_game, "shader_cache");
        Directory.CreateDirectory(shaderDir);
        var status0 = JsonDefaults.ToJson(_ws.GetShaderStatus());
        Assert.Contains("\"ready\": false", status0);
        File.WriteAllText(Path.Combine(shaderDir, "darktide_shader_cache_builder.exe"), "placeholder");
        File.WriteAllText(Path.Combine(shaderDir, "bundled_shader_cache.hans"), "placeholder");
        var status1 = JsonDefaults.ToJson(_ws.GetShaderStatus());
        Assert.Contains("\"ready\": true", status1);
        var res = JsonDefaults.ToJson(_ws.BuildShaderCache(dryRun: true));
        Assert.Contains("\"ok\": true", res);
        Assert.Contains("dry_run", res);
    }

    [Fact]
    public void MergePackNote_AppendsToPersonalNoteAndClearsLineAnnotation()
    {
        _ws.SetNote("Alpha", "我的备注");
        var json = JsonDefaults.ToJson(_ws.MergePackNote("Alpha"));
        Assert.Contains("\"ok\": true", json);
        Assert.Contains("团队包注释；我的备注", json);
        var alpha = _ws.ScanMods().Single(m => m.Name == "Alpha");
        Assert.Equal("团队包注释；我的备注", alpha.Note);
        Assert.Equal("", alpha.PackNote);
        var raw = _ws.RawLoadOrder();
        Assert.DoesNotContain("团队包注释", raw);
        Assert.Contains("-- 独立注释", raw);
        Assert.Contains("--A La Mode", raw);
        Assert.Contains("Alpha", raw);
        // 合并后再次保存顺序/启停不会丢失个人备注
        _ws.SetLoadOrder(new List<string> { "Beta" });
        Assert.Equal("团队包注释；我的备注", _ws.ScanMods().Single(m => m.Name == "Alpha").Note);
        var again = JsonDefaults.ToJson(_ws.MergePackNote("Alpha"));
        Assert.Contains("\"ok\": false", again);
        Assert.Contains("没有整合包注释", again);
    }

    [Fact]
    public void MergePackNote_DeduplicatesWhenNotesAlreadyContainPackNote()
    {
        _ws.SetNote("Alpha", "前缀 · 团队包注释");
        var json = JsonDefaults.ToJson(_ws.MergePackNote("Alpha"));
        Assert.Contains("\"ok\": true", json);
        var alpha = _ws.ScanMods().Single(m => m.Name == "Alpha");
        Assert.Equal("前缀 · 团队包注释", alpha.Note);
        Assert.Equal("", alpha.PackNote);
    }
}
