// Preview-only mock for the Tauri bridge. Never shipped in the app.
(function () {
  const calls = [];
  window.__PREVIEW_CALLS__ = calls;
  const M = (name, displayName, version, author, enabled, order, extra) => Object.assign({
    name, displayName, version, author, note: '', packNote: '', description: '',
    enabled, order, missing: false, dependencies: [],
  }, extra || {});
  const mods = [
    M('NumericUI', '数值界面增强', '3.8.2', 'Krauz', true, 1, { note: '已按习惯调整血条显示', packNote: '战术界面 · 夜战专用', description: '把最需要的信息放在眼前：弹药、生命、冷却与状态一目了然。' }),
    M('Enhanced Weapon Info', '增强武器信息', '2.4.1', 'Ash', true, 2, { description: '为特提恩的行动提供更完整的武器数据面板。\n\n本条目为预览演示数据。' }),
    M('Scoreboard', '战绩面板', '4.1.0', 'kenton', true, 3, {}),
    M('Buff HUD Improvements', '增益栏优化', '1.9.6', 'Vek', true, 4, {}),
    M('Healthbars', '敌人血条', '1.7.2', 'Fightkana', true, 5, { packNote: '战术界面 · 夜战专用' }),
    M('Spidey Sense', '蜘蛛感应', '1.6.3', 'Lukas', true, 6, {}),
    M('Crosshair HUD', '准星界面', '1.4.8', 'Vex', true, 7, {}),
    M('Hub Hotkeys', '枢纽热键', '1.11.0', 'Mol', true, 8, {}),
    M('Tertium Explorer', '探索特提恩', '0.9.4', 'Nyx', false, null, {}),
    M('Stimms Pickup Icon', '药剂拾取图标', '1.2.0', 'Krauz', false, null, {}),
    M('ChatBlock', '聊天时格挡', '1.5.1', 'Wobin', false, null, {}),
    M('Ration Pack Pickups', '口粮包拾取提示', '1.0.7', 'Reg', false, null, { packNote: '夜战整合包 v4 · 让队友快速找到补给' }),
    M('BetterBots', '更聪明的队友', '2.1.4', 'Grimal', false, null, {}),
    M('AutoLoot', '自动拾取', '1.3.0', 'Krauz', false, null, {}),
    M('KeepSwinging', '连续轻击', '1.2.1', 'Wobin', false, null, {}),
    M('NoCorpses', '清除尸体', '1.4.0', 'Vek', false, null, { note: '帧数低的时候再开' }),
    M('Titanfall Blades', '泰坦陨落刀锋', '0.3.0', 'Local Author', false, null, { missing: true }),
    M('Dark Cache Collector', '暗色缓存收集', '1.0.0', 'Local Author', false, null, {}),
  ];
  const status = {
    app: 'Darktide Mod Manager', version: '0.1.0', engine: 'Tauri 2 + C#/.NET 8',
    gameDir: 'D:\\SteamLibrary\\steamapps\\common\\Warhammer 40,000 Darkside', gameDirValid: true,
    modsDir: 'D:\\SteamLibrary\\steamapps\\common\\Warhammer 40,000 Darkside\\mods', total: 18, enabled: 8,
    gameRunning: false, simulatedGameRunning: false,
    dmf: { gameDirValid: true, installed: true, missing: [], autopatchOff: false, payloadVersion: 'master 2026-08-19', payloadAvailable: true },
    patch: { patched: true, toolExists: true, databaseExists: true },
    dataDir: 'C:\\Users\\Player\\AppData\\Roaming\\com.itsdapples.darktide-mod-manager', backups: 3, profiles: 2,
  };
  const profiles = [
    { name: '夜战 · 战术界面', mods: ['NumericUI', 'Enhanced Weapon Info', 'Scoreboard', 'Healthbars'], count: 4, created: '2026-12-28T21:10:00' },
    { name: '轻量 · 只留界面', mods: ['NumericUI', 'Crosshair HUD'], count: 2, created: '2026-12-27T19:32:00' },
  ];
  const backups = [
    { id: 'snapshot_20261229_210455_120', type: 'manual', created: '2026-12-29T21:04:55', sizeBytes: 42134567, modCount: 15 },
    { id: 'pack_backup_20261229_203112_004', type: 'pack', created: '2026-12-29T20:31:12', sizeBytes: 188743680, modCount: 14 },
    { id: 'dmf_backup_20261229_194020_310', type: 'dmf', created: '2026-12-29T19:40:20', sizeBytes: 923140, modCount: 0 },
  ];
  const logLines = [
    'info: Application started, build 1.7.2',
    'info: Loading mod framework from mods/base',
    'warning: Mod BetterBots version is older than game version',
    'info: Loaded NumericUI (3.8.2)',
    'error: [MOD][Scoreboard] attempt to index a nil value (field session)',
    'info: Loaded Enhanced Weapon Info (2.4.1)',
    'error: [MOD][Scoreboard] hook failed: trying to hook non-existent function',
    'warning: Texture stream budget exceeded, switching to fallback',
    'info: Mission started: Hab Dreyko',
  ];
  window.__DMM_INVOKE__ = async (method, params = {}) => {
    calls.push(method);
    if (method === 'ping') return { ok: true, name: status.app, version: status.version, engine: status.engine };
    if (method === 'status') return JSON.parse(JSON.stringify(status));
    if (method === 'get_mods') return { mods: JSON.parse(JSON.stringify(mods)) };
    if (method === 'get_profiles') return { profiles };
    if (method === 'get_backups') return { backups };
    if (method === 'check_deps') return { ok: true, errors: 0, warnings: 0, total: 0, checkedMods: 8, issues: [] };
    if (method === 'analyze_logs') return {
      found: true, distro: 'Steam', total: logLines.length, errors: 2, warnings: 2, engineSwallowed: 0,
      modErrors: [{ mod: 'Scoreboard', count: 2, lastLine: 'error: [MOD][Scoreboard] hook failed' }],
      crashBlocks: [],
    };
    if (method === 'shader_status') return {
      ready: true, distro: 'Steam',
      builder: { path: 'D:\\SteamLibrary\\steamapps\\common\\Warhammer 40,000 Darkside\\shader_cache\\darktide_shader_cache_builder.exe', exists: true, size: 1843200, mtime: 1798000000 },
      input: { path: 'D:\\SteamLibrary\\steamapps\\common\\Warhammer 40,000 Darkside\\shader_cache\\bundled_shader_cache.hans', exists: true, size: 9321456, mtime: 1798000000 },
      output: { path: 'C:\\Users\\Player\\AppData\\Roaming\\Fatshark\\Darktide\\shader_cache.hans', exists: true, size: 34083112, mtime: 1798500000 },
    };
    if (method === 'profile_preview') return {
      ok: true, profile: params.name || '夜战 · 战术界面', currentCount: 8, targetCount: 4, hasChanges: true,
      added: ['Crosshair HUD'], removed: ['Scoreboard', 'Hub Hotkeys', 'Spidey Sense', 'Tertium Explorer', 'Buff HUD Improvements'],
      kept: ['NumericUI', 'Enhanced Weapon Info', 'Healthbars'], reordered: true, moved: ['Healthbars', 'NumericUI', 'Enhanced Weapon Info'], missingOnDisk: [],
    };
    if (method === 'read_logs') return {
      found: true, distro: 'Steam', path: 'C:\\Users\\Player\\AppData\\Roaming\\Fatshark\\Darktide\\console_logs\\console-2026-12-29-21.04.55.log',
      lines: logLines.map((text, i) => ({ n: i + 1, level: /error/i.test(text) ? 'error' : /warning/i.test(text) ? 'warn' : 'info', text })),
      errors: 2, warnings: 2, total: logLines.length,
    };
    if (method === 'set_note') return { ok: true };
    if (method === 'simulate_game') return { ok: true, running: !!params.running };
    if (method === 'detect_game_dir') return { ok: true, dir: status.gameDir, candidates: [{ source: 'Steam', path: status.gameDir, exists: true, valid: true }, { source: 'Steam', path: 'C:\\Program Files (x86)\\Steam\\steamapps\\common\\Warhammer 40,000 Darkside', exists: false, valid: false }] };
    return { ok: true };
  };
})();
