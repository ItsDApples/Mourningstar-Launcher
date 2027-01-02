/* 哀星启动器 · Mourningstar · Tauri 2 + C# 前端（原生 JS，无构建步骤） */
(() => {
  'use strict';

  const $ = (id) => document.getElementById(id);
  const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const fmtBytes = (n) => {
    n = Number(n) || 0;
    if (n < 1024) return `${n} B`;
    if (n < 1048576) return `${(n / 1024).toFixed(1)} KB`;
    if (n < 1073741824) return `${(n / 1048576).toFixed(1)} MB`;
    return `${(n / 1073741824).toFixed(2)} GB`;
  };
  const fmtTime = (s) => {
    if (!s) return '—';
    const d = new Date(s);
    if (Number.isNaN(d.getTime())) return s;
    const p = (n) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`;
  };

  async function rpc(method, params = {}) {
    if (method === 'pick_folder' && window.__TAURI__ && window.__TAURI__.core && window.__TAURI__.core.invoke && typeof window.__DMM_INVOKE__ !== 'function') {
      try {
        const path = await window.__TAURI__.core.invoke('pick_folder');
        return path ? { ok: true, path } : { ok: false, cancelled: true };
      } catch (e) { throw new Error(e && e.message ? e.message : String(e)); }
    }
    if (['nexus_login', 'nexus_read_cookie', 'nexus_close_login', 'nexus_take_nxm_links'].includes(method) && window.__TAURI__ && window.__TAURI__.core && window.__TAURI__.core.invoke && typeof window.__DMM_INVOKE__ !== 'function') {
      try { return await window.__TAURI__.core.invoke(method); }
      catch (e) { throw new Error(e && e.message ? e.message : String(e)); }
    }
    if (typeof window.__DMM_INVOKE__ === 'function') return window.__DMM_INVOKE__(method, params);
    if (window.__TAURI__ && window.__TAURI__.core && window.__TAURI__.core.invoke) {
      return window.__TAURI__.core.invoke('dmm_call', { method, params });
    }
    throw new Error('未检测到 Tauri 运行时：请通过桌面应用启动');
  }

  const QUOTES = [
    '帝皇庇佑。', '在黑暗的第四十一千年，唯有战争。', '勇气不是没有恐惧，而是继续前进。',
    '为了帝皇，为了人类。', '特提恩不会陷落。', '信念是最坚固的壁垒。',
    '黑暗之中，仍需有人点燃火炬。', '职责与荣耀，至死方休。',
  ];
  const UI_THEMES = ['abyss', 'pleasure', 'plague', 'rage', 'mystic', 'emperor'];
  const UI_THEME_KEY = 'dmm_ui_theme_v2';
  const DEV_MODE_KEY = 'dmm_dev_mode_v1';
  const ICON_COLOR_KEY = 'dmm_brand_icon_color_v1';
  function resolveAccentColor() {
    const value = getComputedStyle(document.documentElement).getPropertyValue('--accent-strong').trim();
    return /^#[0-9a-f]{6}$/i.test(value) ? value : '#0a84ff';
  }
  function applyIconColor(value, notify = false) {
    const custom = typeof value === 'string' && /^#[0-9a-f]{6}$/i.test(value) ? value.toLowerCase() : 'theme';
    state.iconColor = custom;
    const root = document.documentElement;
    if (custom === 'theme') root.style.removeProperty('--brand-icon-color');
    else root.style.setProperty('--brand-icon-color', custom);
    try { localStorage.setItem(ICON_COLOR_KEY, custom); } catch { /* 忽略 */ }
    const follow = $('btnIconColorTheme');
    if (follow) { follow.classList.toggle('accent', custom === 'theme'); follow.setAttribute('aria-pressed', custom === 'theme' ? 'true' : 'false'); }
    const resolved = custom === 'theme' ? resolveAccentColor() : custom;
    const picker = $('iconColorPicker');
    if (picker) picker.value = resolved;
    if (notify) toast(custom === 'theme' ? '图标颜色已跟随主题' : '图标颜色已更新', 'ok');
  }
  function applyUiTheme(name, animate = true) {
    if (!UI_THEMES.includes(name)) name = 'mystic';
    document.documentElement.dataset.theme = name;
    try { localStorage.setItem(UI_THEME_KEY, name); } catch { /* 忽略存储失败 */ }
    document.querySelectorAll('.theme-swatch').forEach((b) => {
      const on = b.dataset.theme === name;
      b.classList.toggle('active', on);
      b.setAttribute('aria-pressed', on ? 'true' : 'false');
    });
    if (animate) {
      const flash = $('themeFlash');
      if (flash) { flash.classList.remove('run'); void flash.offsetWidth; flash.classList.add('run'); }
    }
    if (state.iconColor === 'theme') {
      const picker = $('iconColorPicker');
      if (picker) picker.value = resolveAccentColor();
    }
  }
  function pulseRow(name) {
    requestAnimationFrame(() => {
      const rows = Array.from(document.querySelectorAll('.mod-row')).filter((r) => r.dataset.name === name);
      rows.forEach((el) => {
        el.classList.remove('row-pop'); void el.offsetWidth; el.classList.add('row-pop');
        el.addEventListener('animationend', () => el.classList.remove('row-pop'), { once: true });
      });
    });
  }
  function applyDeveloperMode(on, notify = true) {
    state.devMode = !!on;
    try { localStorage.setItem(DEV_MODE_KEY, state.devMode ? '1' : '0'); } catch { /* 忽略存储失败 */ }
    const toggle = $('devModeToggle');
    if (toggle) toggle.checked = state.devMode;
    const options = $('developerOptions');
    if (options) options.classList.toggle('hidden', !state.devMode);
    const devTab = $('settingsTabDeveloper');
    if (devTab) devTab.classList.toggle('hidden', !state.devMode);
    if (!state.devMode && state.settingsTab === 'developer') setSettingsTab('general');
    if (notify) toast(state.devMode ? '开发者模式已开启' : '开发者模式已关闭');
  }
  const VIEW_META = {
    mods: ['模组', '管理启停与加载顺序'],
    profiles: ['预设', '整套启停 + 顺序快照，一键切换'],
    // library: ['管理器库', '自己的 Mod 收进库、更新副本、随时部署回游戏'], // 模组库功能暂时停用
    backups: ['备份', '导入、替换、恢复前自动留档，可随时找回'],
    logs: ['日志', '读取最新控制台日志并标记错误 / 警告'],
    nexus: ['Nexus 发现', '搜索、下载并自动更新 Nexus Mods 上的暗潮模组'],
    settings: ['设置', '通用、外观主题、备份与缓存清理、关于'],
    treasure: ['百宝箱', '常用文档及网址、妙妙工具'],
    tasks: ['任务中心', '查看下载与处理进度，可随时取消'],
  };
  const BACKUP_TYPE = { pack: '整合包备份', dmf: 'DMF 备份', manual: '手动快照', load_order: '清单备份' };

  const state = {
    status: null,
    mods: [],
    enabledOrder: [],
    savedOrder: [],
    selected: null,
    detail: null,
    search: '',
    view: 'mods',
    profiles: [],
    backups: [],
    logs: null,
    logLevel: 'all',
    logQuery: '',
    busy: false,
    quoteIdx: 0,
    deps: null,
    analysis: null,
    shader: null,
    nexusState: null,
    nexusAccount: null,
    nexusEditKey: false,
    nexusNxmWaiting: false,
    nexusResults: [],
    nexusTotal: 0,
    nexusOffset: 0,
    nexusQuery: '',
    nexusSort: 'downloads',
    nexusBusy: false,
    nexusLoaded: false,
    modUpdates: [],
    modUpdateAll: [],
    modUpdatesCheckedAt: '',
    modUpdatesChecking: false,
    modUpdateUnmatched: [],
    modUpdateFailed: [],
    launcherUpdate: null,
    launcherUpdateChannel: 'stable',
    launcherUpdateDownload: null,
    launcherUpdateChecking: false,
    autoCheckStarted: false,
    storageInfo: null,
    devMode: false,
    iconColor: 'theme',
    settingsTab: 'general',
    treasurePage: 'docs',
    performanceTools: null,
    performanceToolsLoading: false,
    // myMods: [],      // 模组库功能暂时停用
    // myModsData: null, // 模组库功能暂时停用
  };
  /* ---------------- 任务中心（替代顶部全局进度条） ---------------- */
  const TASK_TITLES = {
    'save-order': '保存加载顺序',
    'apply-profile': '应用预设',
    'backup-restore': '恢复备份',
    'launcher-update': '下载启动器更新',
    'storage-cleanup': '清理备份与缓存',
    'shader-build': '校验 / 重建着色器缓存',
    'dmf-install': '安装 / 更新 DMF',
    'dmf-toggle': '开启 / 关闭 DMF',
    'dmf-uninstall': '完全卸载 DMF',
    'pack-import': '导入整合包',
    'pack-export': '导出整合包',
    'nexus-download': '下载 Nexus Mod',
    'nexus-check': '检查 Mod 更新',
    'nexus-batch-update': '批量更新 Nexus Mod',
    'official-launch': '通过原版启动器启动',
    'perf-frame-install': '安装帧生成解锁',
    'perf-frame-restore': '还原原版 dbghelp.dll',
    'perf-opt-apply': '应用性能优化',
    'perf-opt-restore': '还原性能优化配置',
    'backup-create': '创建备份',
    'diag-export': '导出诊断包',
  };
  const TASK_ICON_PATHS = {
    download: '<path d="M12 3.5v10.5M7.8 10.2 12 14.4l4.2-4.2M4.5 19.5h15"/>',
    import: '<path d="M12 4v11M7.5 10.5 12 15l4.5-4.5M4.5 19.5h15"/>',
    export: '<path d="M12 15V4M7.5 8.5 12 4l4.5 4.5M4.5 19.5h15"/>',
    check: '<path d="M4.5 12a7.5 7.5 0 1 0 2.2-5.3M4.5 5.5v3.6h3.6M8.5 12l2.3 2.3 4.7-4.7"/>',
    backup: '<path d="M3.5 12a8.5 8.5 0 1 0 2.6-6.1L3.5 8.4M3.5 3.8v4.6h4.6M12 7.6V12l3 1.8"/>',
    launch: '<path d="M8 5.5v13l11-6.5z"/>',
    tool: '<path d="M4 7h16M4 12h16M4 17h16"/><circle cx="8.5" cy="7" r="1.7"/><circle cx="15.5" cy="12" r="1.7"/><circle cx="10.5" cy="17" r="1.7"/>',
  };
  const activeActivities = new Map();
  const taskState = { seq: 1, tasks: [] };
  const clampTaskPercent = (v) => Math.max(0, Math.min(100, Math.round(Number(v) || 0)));
  function taskIconKey(key) {
    if (/nexus-(download|batch)/.test(key) || key === 'launcher-update') return 'download';
    if (key === 'pack-import') return 'import';
    if (key === 'pack-export') return 'export';
    if (/nexus-check|deps|order|rebuild|update/.test(key)) return 'check';
    if (/backup|restore|restore/.test(key)) return 'backup';
    if (/launch/.test(key)) return 'launch';
    return 'tool';
  }
  function taskClock(ts) {
    const d = new Date(ts); const p = (n) => String(n).padStart(2, '0');
    return `${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
  }
  function taskDuration(task) {
    const end = task.finishedAt || Date.now();
    const sec = Math.max(0, Math.round((end - task.createdAt) / 1000));
    if (sec < 60) return `${sec} 秒`;
    const m = Math.floor(sec / 60); const s = sec % 60;
    return s ? `${m} 分 ${s} 秒` : `${m} 分`;
  }
  function taskTileHtml(task) {
    const pct = clampTaskPercent(task.percent);
    const statusText = { running: '进行中', success: '已完成', error: '失败', cancelled: '已取消' }[task.status] || task.status;
    const statusLabel = task.status === 'error' ? (task.error || task.label || '执行失败') : (task.label || statusText);
    const stage = task.stage || (task.status === 'running' && task.autoProgress ? '处理中（估算进度）' : '');
    const icon = TASK_ICON_PATHS[taskIconKey(task.key)] || TASK_ICON_PATHS.tool;
    const action = task.status === 'running'
      ? `<button class="btn small task-cancel-btn" data-task-action="cancel" data-task-id="${task.id}" title="取消这个任务">取消任务</button>`
      : `<button class="btn small task-dismiss-btn" data-task-action="dismiss" data-task-id="${task.id}" title="从任务中心移除">移除</button>`;
    return `<article class="task-tile task-${task.status}" data-task-id="${task.id}">
      <div class="task-tile-top">
        <span class="task-kind" aria-hidden="true"><svg viewBox="0 0 24 24">${icon}</svg></span>
        <span class="task-state"><i></i>${esc(statusText)}</span>
      </div>
      <h3 title="${esc(task.title)}">${esc(task.title)}</h3>
      <p class="task-detail" title="${esc(statusLabel)}">${esc(statusLabel)}</p>
      <div class="task-progress-row">
        <span class="task-percent">${pct}<small>%</small></span>
        <span class="task-stage" title="${esc(stage)}">${esc(stage)}</span>
      </div>
      <div class="task-bar" role="progressbar" aria-label="${esc(task.title)} 进度" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${pct}"><i style="width:${pct}%"></i></div>
      <div class="task-tile-foot">
        <span class="task-time">${esc(taskClock(task.createdAt))} · ${esc(taskDuration(task))}</span>
        ${action}
      </div>
    </article>`;
  }
  function renderTaskFab() {
    const btn = $('taskFab'); if (!btn) return;
    const active = taskState.tasks.filter((t) => t.status === 'running');
    const badge = $('taskFabBadge');
    const avg = active.length ? Math.round(active.reduce((sum, t) => sum + clampTaskPercent(t.percent), 0) / active.length) : 0;
    btn.classList.toggle('has-active', active.length > 0);
    btn.classList.toggle('active-view', state.view === 'tasks');
    btn.style.setProperty('--task-progress', `${avg * 3.6}deg`);
    btn.title = active.length ? `任务中心：${active.length} 个任务进行中（平均 ${avg}%）` : '任务中心';
    btn.setAttribute('aria-label', btn.title);
    if (badge) { badge.textContent = String(active.length); badge.classList.toggle('hidden', active.length === 0); }
  }
  function renderTasks() {
    renderTaskFab();
    const grid = $('taskGrid'); if (!grid) return;
    const ordered = taskState.tasks.slice().sort((a, b) => {
      const ar = a.status === 'running' ? 0 : 1; const br = b.status === 'running' ? 0 : 1;
      return ar - br || b.createdAt - a.createdAt;
    });
    const active = taskState.tasks.filter((t) => t.status === 'running').length;
    const finished = taskState.tasks.length - active;
    const summary = $('taskSummary');
    if (summary) summary.textContent = taskState.tasks.length ? `${active} 个进行中 · ${finished} 个已结束 · 共 ${taskState.tasks.length} 个任务` : '暂无任务';
    grid.innerHTML = ordered.map(taskTileHtml).join('');
    const empty = $('taskEmpty');
    if (empty) empty.classList.toggle('hidden', ordered.length > 0);
    $('btnClearFinishedTasks').disabled = !taskState.tasks.some((t) => t.status !== 'running');
  }
  function createTask(key, label, opts = {}) {
    const now = Date.now();
    const title = opts.title || TASK_TITLES[key] || String(label || '任务').replace(/[…\.]+$/, '');
    const task = {
      id: taskState.seq++, key, title, label: label || '',
      percent: clampTaskPercent(opts.percent !== undefined ? opts.percent : 5),
      autoProgress: opts.autoProgress !== false && opts.percent === undefined,
      status: 'running', cancellable: opts.cancellable !== false,
      onCancel: typeof opts.onCancel === 'function' ? opts.onCancel : null,
      stage: opts.stage || '', error: '', cancelRequested: false,
      createdAt: now, updatedAt: now, finishedAt: 0, jobId: null, detail: '',
    };
    taskState.tasks.push(task);
    if (taskState.tasks.length > 120) taskState.tasks.splice(0, taskState.tasks.length - 120);
    return task;
  }
  function beginActivity(key, label, opts = {}) {
    let task = activeActivities.get(key);
    if (task && task.status === 'running') {
      updateActivity(key, label, opts.percent, opts.stage);
      return task;
    }
    task = createTask(key, label, opts);
    activeActivities.set(key, task);
    renderTasks();
    return task;
  }
  function updateActivity(key, label, percent, stage) {
    const task = activeActivities.get(key); if (!task || task.status !== 'running') return task;
    if (label) task.label = String(label);
    if (typeof percent === 'number' && Number.isFinite(percent)) {
      task.percent = clampTaskPercent(percent); task.autoProgress = false;
    } else if (label) {
      const m = /(\d{1,3})\s*%/.exec(task.label);
      if (m) { task.percent = clampTaskPercent(Number(m[1])); task.autoProgress = false; }
    }
    if (stage !== undefined) task.stage = String(stage || '');
    task.updatedAt = Date.now();
    renderTasks();
    return task;
  }
  function endActivity(key, result = 'success', detail = '') {
    const task = activeActivities.get(key); if (!task) return;
    activeActivities.delete(key);
    task.updatedAt = Date.now();
    if (task.status === 'cancelled') { task.finishedAt = task.finishedAt || Date.now(); renderTasks(); return; }
    task.status = result === 'error' ? 'error' : 'success';
    task.finishedAt = Date.now();
    if (task.status === 'success') {
      task.percent = 100; task.autoProgress = false; task.stage = '';
      task.label = detail || '任务已完成';
    } else {
      task.error = detail || task.error || task.label || '执行失败';
      task.label = '执行失败'; task.stage = '';
    }
    renderTasks();
  }
  async function cancelTask(taskId) {
    const task = taskState.tasks.find((t) => t.id === Number(taskId));
    if (!task || task.status !== 'running') return;
    task.cancelRequested = true;
    task.status = 'cancelled';
    task.updatedAt = Date.now();
    task.finishedAt = Date.now();
    task.label = task.onCancel ? '正在取消…' : '已取消（当前步骤收尾中）';
    task.stage = '';
    task.percent = Math.min(task.percent, 99);
    renderTasks();
    if (task.onCancel) {
      try {
        await task.onCancel(task);
        if (task.status === 'cancelled') { task.label = '已取消'; task.stage = ''; }
      } catch (e) {
        task.error = (e && e.message) ? e.message : String(e);
        task.label = '取消失败：' + task.error;
      }
      renderTasks();
    }
  }
  function clearFinishedTasks() {
    taskState.tasks = taskState.tasks.filter((t) => t.status === 'running');
    renderTasks();
  }
  async function withActivity(key, label, work, opts = {}) {
    const task = beginActivity(key, label, opts);
    try {
      const result = await work(task);
      endActivity(key, 'success');
      return result;
    } catch (e) {
      if (task.status !== 'cancelled') endActivity(key, 'error', (e && e.message) ? e.message : String(e));
      throw e;
    }
  }
  function taskTicker() {
    const now = Date.now();
    let changed = false;
    for (const task of taskState.tasks) {
      if (task.status !== 'running' || !task.autoProgress) continue;
      const elapsed = Math.max(0, now - task.createdAt);
      const estimate = 6 + 89 * (1 - Math.exp(-elapsed / 14000));
      const next = Math.max(task.percent, Math.min(95, Math.floor(estimate)));
      if (next > task.percent) { task.percent = next; task.updatedAt = now; changed = true; }
    }
    if (changed) renderTasks(); else renderTaskFab();
  }
  setInterval(taskTicker, 500);
  const TREASURE_DOCS = [
    {
      title: '暗潮错误代码合集与解决方案',
      source: 'Bilibili · 图文',
      description: '汇总《Warhammer 40,000: Darktide》常见错误代码、可能原因与对应解决方案；遇到游戏或 Mod 报错时可以先去原文查找对应条目。',
      url: 'https://www.bilibili.com/opus/956608909234143235?from=search&spm_id_from=333.337.0.0',
    },
  ];
  function setTreasurePage(page) {
    if (!['docs', 'tools'].includes(page)) page = 'docs';
    state.treasurePage = page;
    document.querySelectorAll('.treasure-nav-btn').forEach((b) => {
      const active = b.dataset.treasurePage === page;
      b.classList.toggle('active', active);
      b.setAttribute('aria-selected', active ? 'true' : 'false');
    });
    document.querySelectorAll('.treasure-page').forEach((p) => p.classList.toggle('active', p.dataset.treasurePagePanel === page));
    if (page === 'tools') refreshPerformanceTools();
  }
  function renderPerformanceToolsState() {
    const frameStatus = $('frameGenStatus'); const optStatus = $('optimizationStatus');
    if (!frameStatus || !optStatus) return;
    const btnFrame = $('btnApplyFrameGen'); const btnRestoreFrame = $('btnRestoreFrameGen');
    const btnOpt = $('btnApplyOptimization'); const btnRestoreOpt = $('btnRestoreOptimization');
    const t = state.performanceTools;
    const busy = state.performanceToolsLoading;
    if (!t || !t.ok) {
      frameStatus.textContent = '读取状态失败：' + ((t && t.error) || '请稍后重试');
      optStatus.textContent = '读取状态失败：' + ((t && t.error) || '请稍后重试');
      if (btnFrame) btnFrame.disabled = true;
      if (btnRestoreFrame) btnRestoreFrame.classList.add('hidden');
      if (btnOpt) btnOpt.disabled = true;
      if (btnRestoreOpt) btnRestoreOpt.classList.add('hidden');
      return;
    }
    const f = t.frameGeneration || {}; const o = t.optimization || {};
    let frameText;
    if (!t.gameDirValid) frameText = '请先在「设置 → 通用」配置正确的游戏目录。';
    else if (!f.sourceAvailable) frameText = '未找到启动器内置的性能优化 dbghelp.dll，请重新安装启动器。';
    else if (f.installed) frameText = `已安装帧生成解锁${f.backupAvailable ? '，原始 dbghelp.dll 已备份' : '（当前没有可还原的原始备份）'}。进入游戏后在视频设置里调整帧生成；按 ~ 打开英文详细设置。`;
    else if (f.backupAvailable) frameText = '尚未安装（已有原始 dbghelp.dll 备份，可随时还原）。应用前会备份原始文件。';
    else frameText = '尚未安装。应用前会自动备份游戏的 binaries\\dbghelp.dll。';
    frameStatus.textContent = frameText;
    btnFrame.disabled = busy || !t.gameDirValid || !f.sourceAvailable || !!t.gameRunning;
    btnFrame.classList.toggle('hidden', !!f.installed);
    btnRestoreFrame.disabled = busy || !t.gameDirValid || !!t.gameRunning;
    btnRestoreFrame.classList.toggle('hidden', !f.backupAvailable);

    const missing = [];
    if (!o.configExists) missing.push('Launcher.exe.config');
    if (!o.settingsExists) missing.push('settings_common.ini');
    if (!o.win32Exists) missing.push('win32_settings.ini');
    let optText;
    if (!t.gameDirValid) optText = '请先在「设置 → 通用」配置正确的游戏目录。';
    else if (missing.length) optText = '缺少游戏配置文件：' + missing.join('、') + '，请先验证游戏完整性。';
    else if (o.applied) optText = `已应用性能优化${o.backupAvailable ? '，3 个原始配置文件已备份' : '（当前没有可还原的原始备份）'}。游戏更新或验证完整性后需要重新应用。`;
    else {
      const partial = o.configOptimized || o.settingsOptimized || o.win32Optimized;
      optText = (partial ? '当前为部分应用状态。' : '尚未应用。') + '应用前会自动备份 Launcher.exe.config、settings_common.ini、win32_settings.ini。';
    }
    optStatus.textContent = optText;
    btnOpt.disabled = busy || !t.gameDirValid || !!t.gameRunning || missing.length > 0;
    btnOpt.classList.toggle('hidden', !!o.applied);
    btnRestoreOpt.disabled = busy || !t.gameDirValid || !!t.gameRunning;
    btnRestoreOpt.classList.toggle('hidden', !o.backupAvailable);
  }
  async function refreshPerformanceTools() {
    if (state.performanceToolsLoading) return;
    state.performanceToolsLoading = true;
    renderPerformanceToolsState();
    try {
      state.performanceTools = await rpc('performance_tools_state');
    } catch (e) {
      state.performanceTools = { ok: false, error: (e && e.message) ? e.message : String(e) };
    } finally {
      state.performanceToolsLoading = false;
      renderPerformanceToolsState();
    }
  }
  function renderTreasureDocs() {
    const host = $('treasureDocList'); if (!host) return;
    host.innerHTML = TREASURE_DOCS.map((d, i) => `<article class="doc-link-card" style="--i:${i}">
      <div class="doc-link-top"><span class="doc-link-source">${esc(d.source)}</span><span class="doc-link-arrow">↗</span></div>
      <h3>${esc(d.title)}</h3>
      <p>${esc(d.description)}</p>
      <div class="doc-link-foot">
        <span class="muted small">仅跳转到原作者发布的原文，本应用不转载正文</span>
        <button class="btn accent" data-doc-url="${esc(d.url)}">前往原文 ↗</button>
      </div>
    </article>`).join('');
    host.querySelectorAll('[data-doc-url]').forEach((b) => {
      b.onclick = () => rpc('open_url', { url: b.dataset.docUrl }).catch(showErr);
    });
  }

  let dragName = null;
  let dropTarget = null;

  /* ---------------- 通用 UI ---------------- */
  function toast(msg, type = '') {
    if (!msg) return;
    const el = document.createElement('div');
    el.className = 'toast ' + type;
    el.textContent = msg;
    $('toastHost').appendChild(el);
    setTimeout(() => { el.style.opacity = '0'; el.style.transform = 'translateY(6px)'; el.style.transition = 'all .18s ease'; }, 3200);
    setTimeout(() => el.remove(), 3450);
  }
  function toastAction(msg, actionText, onAction, type = 'ok', ttl = 12000) {
    if (!msg) return;
    const el = document.createElement('div');
    el.className = 'toast toast-action ' + type;
    const text = document.createElement('span');
    text.textContent = msg;
    const link = document.createElement('button');
    link.type = 'button';
    link.className = 'toast-link';
    link.textContent = actionText;
    link.onclick = async (e) => {
      e.stopPropagation();
      try { await onAction(); } catch (err) { showErr(err); }
    };
    el.append(text, link);
    $('toastHost').appendChild(el);
    setTimeout(() => { el.style.opacity = '0'; el.style.transform = 'translateY(6px)'; el.style.transition = 'all .18s ease'; }, ttl);
    setTimeout(() => el.remove(), ttl + 250);
  }
  function nextQuote() {
    if (!state.status) return;
    state.quoteIdx = (state.quoteIdx + 1) % QUOTES.length;
    $('quote').textContent = QUOTES[state.quoteIdx];
  }
  function modal({ title, text, okText = '确定', cancelText = '取消', danger = false }) {
    return new Promise((resolve) => {
      const root = $('modalRoot');
      root.innerHTML = `<div class="modal-box"><h3>${esc(title)}</h3><p>${esc(text)}</p>
        <div class="modal-actions"><button class="btn" id="mCancel">${esc(cancelText)}</button>
        <button class="btn ${danger ? 'danger-ghost' : 'primary'}" id="mOk">${esc(okText)}</button></div></div>`;
      root.classList.remove('hidden');
      const done = (v) => { root.classList.add('hidden'); root.innerHTML = ''; document.removeEventListener('keydown', onKey); resolve(v); };
      const onKey = (e) => { if (e.key === 'Escape') done(false); if (e.key === 'Enter') done(true); };
      document.addEventListener('keydown', onKey);
      $('mCancel').onclick = () => done(false);
      $('mOk').onclick = () => done(true);
      root.onclick = (e) => { if (e.target === root) done(false); };
      $('mOk').focus();
    });
  }
  function chooseDialog(title, text, choices) {
    return new Promise((resolve) => {
      const root = $('modalRoot');
      root.innerHTML = `<div class="modal-box"><h3>${esc(title)}</h3><p>${esc(text)}</p>
        <div class="modal-actions" style="flex-wrap:wrap">
          <button class="btn" id="cCancel">取消</button>
          ${choices.map((c, i) => `<button class="btn ${i === 0 ? 'primary' : 'accent'}" data-choice="${esc(c.value)}">${esc(c.label)}</button>`).join('')}
        </div></div>`;
      root.classList.remove('hidden');
      const done = (v) => { root.classList.add('hidden'); root.innerHTML = ''; document.removeEventListener('keydown', onKey); resolve(v); };
      const onKey = (e) => { if (e.key === 'Escape') done(null); };
      document.addEventListener('keydown', onKey);
      $('cCancel').onclick = () => done(null);
      root.querySelectorAll('[data-choice]').forEach((b) => { b.onclick = () => done(b.dataset.choice); });
      root.onclick = (e) => { if (e.target === root) done(null); };
    });
  }

  function importDialog(count = 1) {
    return new Promise((resolve) => {
      const root = $('modalRoot');
      const mode = { listMode: 'merge', folderMode: 'merge' };
      const listOpts = [
        { value: 'replace', label: '替换', desc: '用包内 mod_load_order.txt 替换当前清单；包内没有清单时启用包内全部模组' },
    { value: 'merge', label: '合并', desc: '两边都有的 Mod 保留本地启停/顺序/备注（本地停用不会被包内启用覆盖），只追加本地没有的包内条目；顺序问题由依赖检查提示后手动调整' },
        { value: 'keep', label: '保留原有', desc: '完全不写加载清单，原有启停、顺序、备注都保持不变' },
      ];
      const folderOpts = [
        { value: 'replace', label: '替换', desc: '先备份并同步自管 Mod，再清空现有用户模组，只释放包内模组' },
        { value: 'merge', label: '合并', desc: '保留现有未涉及的模组，同名模组的文件用包内版本覆盖' },
        { value: 'keep', label: '保留原有', desc: '不改游戏 Mods 里的任何文件夹，不写入也不覆盖模组文件' },
      ];
      root.innerHTML = `<div class="modal-box import-modal">
        <h3>导入 ${count > 1 ? count + ' 个压缩包' : '模组 / 整合包'}</h3>
        <p class="import-intro">模组清单与模组文件夹分别选择处理方式，两项互不影响。单模组压缩包也按你的选择执行；原状态自动备份。</p>
        <div class="import-group">
          <div class="import-group-head"><h4>模组清单</h4><span>mod_load_order.txt</span></div>
          <div class="import-option-row">${listOpts.map((o) => `<button class="import-opt" data-group="list" data-value="${o.value}" aria-pressed="false"><strong>${o.label}</strong><span>${esc(o.desc)}</span></button>`).join('')}</div>
        </div>
        <div class="import-group">
          <div class="import-group-head"><h4>模组文件夹里的模组</h4><span>Mods/</span></div>
          <div class="import-option-row">${folderOpts.map((o) => `<button class="import-opt" data-group="folder" data-value="${o.value}" aria-pressed="false"><strong>${o.label}</strong><span>${esc(o.desc)}</span></button>`).join('')}</div>
        </div>
        <div id="importWarning" class="import-warning hidden"></div>
        <div class="modal-actions"><button class="btn" id="impCancel">取消</button><button class="btn primary" id="impConfirm">开始导入</button></div>
      </div>`;
      root.classList.remove('hidden');
      const update = () => {
        root.querySelectorAll('.import-opt').forEach((b) => {
          const on = mode[b.dataset.group === 'list' ? 'listMode' : 'folderMode'] === b.dataset.value;
          b.classList.toggle('active', on);
          b.setAttribute('aria-pressed', on ? 'true' : 'false');
        });
        const warning = $('importWarning');
        const msgs = [];
        if (mode.listMode === 'replace') msgs.push('清单：替换会用包内清单覆盖当前清单。');
        if (mode.folderMode === 'replace') msgs.push('文件夹：替换会在自动备份并同步自管 Mod 后，移除现有用户模组，只保留整合包里的模组。');
        if (mode.listMode === 'keep' && mode.folderMode === 'keep') msgs.push('两项都保留原有：不会做任何修改。');
        if (msgs.length) { warning.textContent = '⚠ ' + msgs.join(' '); warning.classList.toggle('danger', mode.listMode === 'replace' || mode.folderMode === 'replace'); warning.classList.remove('hidden'); }
        else warning.classList.add('hidden');
      };
      root.querySelectorAll('.import-opt').forEach((b) => { b.onclick = () => { mode[b.dataset.group === 'list' ? 'listMode' : 'folderMode'] = b.dataset.value; update(); }; });
      update();
      const done = (v) => { root.classList.add('hidden'); root.innerHTML = ''; document.removeEventListener('keydown', onKey); resolve(v); };
      const onKey = (e) => { if (e.key === 'Escape') done(null); };
      document.addEventListener('keydown', onKey);
      $('impCancel').onclick = () => done(null);
      $('impConfirm').onclick = () => done({ ...mode });
      root.onclick = (e) => { if (e.target === root) done(null); };
      $('impConfirm').focus({ preventScroll: true });
    });
  }

  /* ---------------- 状态与加载 ---------------- */
  const isDirty = () => state.enabledOrder.join('\n') !== state.savedOrder.join('\n');

  function updateDirtyUi() {
    const dirty = isDirty();
    $('btnSave').disabled = !dirty || state.busy;
    $('btnDiscard').disabled = !dirty || state.busy;
    const s = state.status;
    if (s) {
      const on = state.enabledOrder.length;
      const total = state.mods.length;
      $('stats').innerHTML = `共 <b>${total}</b> 个模组 · 启用 <b>${on}</b> 个` + (dirty ? ' · <span class="dirty-mark">有未保存的修改</span>' : '');
    }
  }

  async function refreshAll(showToast = false) {
    try {
      state.busy = true;
      const [status, payload, deps] = await Promise.all([
        rpc('status'), rpc('get_mods'),
        rpc('check_deps').catch(() => ({ ok: true, errors: 0, warnings: 0, total: 0, issues: [] })),
        // rpc('my_mods_list').catch(() => null), // 模组库功能暂时停用
      ]);
      state.status = status;
      state.launcherUpdateChannel = status.launcherUpdateChannel === 'beta' ? 'beta' : 'stable';
      state.mods = payload.mods || [];
      state.deps = deps;
      // state.myModsData = myState && myState.ok ? myState : { ok: true, names: [], mods: [] }; // 模组库功能暂时停用
      // state.myMods = (state.myModsData.names || []).slice(); // 模组库功能暂时停用
      state.enabledOrder = state.mods.filter((m) => m.enabled).sort((a, b) => (a.order || 0) - (b.order || 0)).map((m) => m.name);
      state.savedOrder = [...state.enabledOrder];
      if (state.selected && !state.mods.some((m) => m.name === state.selected)) state.selected = null;
      state.busy = false;
      renderStatus();
      renderModUpdateBanner();
      renderMods();
      renderDetail();
      renderDepsBar();
      // if (state.view === 'library') renderLibrary(); // 模组库功能暂时停用
      if (state.view === 'settings') renderSettings();
      if (showToast) toast('已刷新', 'ok');
    } catch (e) {
      state.busy = false;
      toast('读取失败：' + (e && e.message ? e.message : e), 'err');
      $('stats').textContent = '连接后端失败';
    }
  }

  async function refreshStatusOnly() {
    try {
      const s = await rpc('status');
      state.status = s;
      renderStatus();
      if (state.view === 'settings') renderDmfSettingsOnly();
    } catch { /* 轮询失败静默 */ }
  }

  function renderStatus() {
    const s = state.status;
    if (!s) return;
    const pill = $('gamePill');
    let cls = 'ok', txt = '已连接';
    if (!s.gameDirValid) { cls = 'err'; txt = '未找到游戏目录'; }
    else if (s.gameRunning) { cls = 'warn'; txt = s.simulatedGameRunning ? '模拟运行中' : '游戏运行中'; }
    else if (s.likelyCrash) { cls = 'err'; txt = `上次启动疑似崩溃 · 退出码 0x${(Number(s.lastExitCode) >>> 0).toString(16).toUpperCase()}`; }
    else { const parts = String(s.gameDir).split(/[\\/]/).filter(Boolean); txt = '已连接 · ' + (parts[parts.length - 1] || s.gameDir); }
    pill.className = 'status-pill ' + cls;
    pill.querySelector('span').textContent = txt;
    pill.title = s.gameDir || '未找到游戏目录';
    $('btnLaunch').disabled = !!s.gameRunning;
    $('btnLaunch').title = s.gameRunning ? '游戏正在运行' : '启动 Darktide.exe';
    const officialLaunchBtn = $('btnLaunchOfficialLauncher');
    if (officialLaunchBtn) {
      officialLaunchBtn.disabled = !!s.gameRunning || !s.gameDirValid;
      officialLaunchBtn.title = !s.gameDirValid ? '请先设置正确的游戏目录' : (s.gameRunning ? '游戏正在运行' : '通过游戏自带的 launcher\\Launcher.exe 启动');
    }
    $('btnKill').disabled = !s.gameRunning;
    $('btnKill').title = s.gameRunning ? '强制终止 Darktide.exe 进程树（未保存进度会丢失）' : '游戏未在运行';
    $('aboutVersion').textContent = `v${s.version} · ${s.app || '哀星启动器'}`;
    $('aboutEngine').textContent = s.engine || 'Tauri 2 + C#/.NET 8';
    renderLauncherUpdateUi();
    $('dataDirText').textContent = s.dataDir || '—';
    $('dataDirText').title = s.dataDir || '';
    renderDmfBanner();
    renderDepsBar();
    renderDmfSettingsOnly();
    updateDirtyUi();
  }

  function renderDmfBanner() {
    const s = state.status;
    const el = $('dmfBanner');
    if (!s || !s.gameDirValid) { el.className = 'dmf-banner hidden'; el.innerHTML = ''; return; }
    const dmf = s.dmf || {}, patch = s.patch || {};
    if (dmf.installed && patch.patched) { el.className = 'dmf-banner hidden'; el.innerHTML = ''; return; }
    if (!dmf.installed) {
      el.className = 'dmf-banner err';
      el.innerHTML = `<span class="b-text">未检测到完整的 DMF 组件（缺 ${dmf.missing ? dmf.missing.length : 0} 个文件）——没有它所有 Mod 都无法加载。</span>
        <button class="btn accent" id="btnBannerInstall">安装 DMF${dmf.payloadVersion ? ' · ' + esc(dmf.payloadVersion) : ''}</button>`;
      $('btnBannerInstall').onclick = () => installDmf(false);
    } else {
      el.className = 'dmf-banner warn';
      el.innerHTML = `<span class="b-text">DMF 组件已安装但尚未开启 —— 游戏目前不会加载任何 Mod。</span>
        <button class="btn accent" id="btnBannerEnable">开启 DMF</button>`;
      $('btnBannerEnable').onclick = () => patchToggle(true);
    }
  }

  function depIssuesFor(name) {
    return ((state.deps && state.deps.issues) || []).filter((i) => i.mod === name);
  }
  function showDepsModal() {
    const d = state.deps;
    if (!d || !d.total) { modal({ title: '依赖与顺序检查', text: '全部启用的模组都通过了依赖与加载顺序检查。', okText: '知道了', cancelText: '关闭' }); return; }
    const lines = [`检查了 ${d.checkedMods || 0} 个已启用模组：${d.errors || 0} 个错误 · ${d.warnings || 0} 个警告`, '请手动拖动调整模组顺序或启用状态，然后点击「保存修改」；启动器不会自动改动顺序。', ''];
    for (const i of d.issues || []) lines.push(`${i.severity === 'error' ? '✖' : '▲'} ${i.message}`);
    modal({ title: '依赖与加载顺序检查', text: lines.join('\n'), okText: '知道了', cancelText: '关闭' });
  }
  function showDependencyReminderModal(prefix) {
    const d = state.deps;
    if (!d || !d.total) return;
    const lines = [`${prefix}：发现 ${d.errors || 0} 个错误 · ${d.warnings || 0} 个警告。`, '请手动拖动调整模组顺序或启用状态，然后点击「保存修改」；启动器不会自动改动顺序。', ''];
    for (const i of d.issues || []) lines.push(`${i.severity === 'error' ? '✖' : '▲'} ${i.message}`);
    modal({ title: '请手动调整加载顺序', text: lines.join('\n'), okText: '知道了', cancelText: '关闭' });
  }
  function renderDepsBar() {
    const el = $('depsBar'); if (!el) return;
    const d = state.deps;
    if (!d || !d.total || !state.status || !state.status.gameDirValid) { el.className = 'deps-bar hidden'; el.innerHTML = ''; return; }
    el.className = 'deps-bar ' + (d.errors > 0 ? 'err' : '');
    el.innerHTML = `<span class="b-text">${d.errors > 0 ? `✖ 依赖检查发现 ${d.errors} 个错误` : '▲ 依赖检查提示'} · ${d.warnings || 0} 个警告（请手动调整顺序后保存）${isDirty() ? '（基于已保存状态，保存后重新检查）' : ''}</span><button class="btn" id="btnShowDeps">查看详情</button>`;
    $('btnShowDeps').onclick = showDepsModal;
  }

  /* ---------------- 模组列表 ---------------- */
  function modByName(name) { return state.mods.find((m) => m.name === name); }

  function rowHtml(m, side, order) {
    const shown = m.displayName || m.name;
    const sub = m.displayName && m.displayName !== m.name ? m.name : '';
    const noteText = m.note || '';
    const upd = (state.modUpdates || []).find((u) => u.modName === m.name);
    return `<div class="mod-row ${m.missing ? 'missing' : ''} ${state.selected === m.name ? 'selected' : ''}" draggable="true" data-name="${esc(m.name)}" data-side="${side}" title="${esc(shown)}">
      ${side === 'on' ? `<span class="ord">#${order}</span>` : '<span class="drag-dots">⋮⋮</span>'}
      <div class="mod-text">
        <span class="nm">${esc(shown)}</span>
        ${sub ? `<span class="sub">${esc(sub)}</span>` : (m.author && !noteText ? `<span class="sub">${esc(m.author)}${m.version ? ' · v' + esc(m.version) : ''}</span>` : '')}
        ${noteText ? `<span class="pack-note" title="${esc(noteText)}">${esc(noteText)}</span>` : ''}
      </div>
      ${upd ? `<span class="mod-update-chip" data-update-for="${esc(m.name)}" title="有可用更新：v${esc(upd.localVersion || '未知')} → v${esc(upd.latestVersion || '未知')}，点击查看版本细节">↑ 更新</span>` : ''}
      ${depIssuesFor(m.name).some((i) => i.severity === 'error') ? '<span class="badge">依赖</span>' : depIssuesFor(m.name).length ? '<span class="badge warn">依赖</span>' : ''}
      ${m.missing ? '<span class="badge">缺文件</span>' : ''}
    </div>`;
  }

  function renderMods() {
    closeModContextMenu();
    const kw = state.search.trim().toLowerCase();
    const match = (m) => !kw || [m.name, m.displayName, m.author, m.note].some((x) => String(x || '').toLowerCase().includes(kw));
    const onMods = state.enabledOrder.map((n) => modByName(n)).filter(Boolean).filter(match);
    const onSet = new Set(state.enabledOrder);
    const offMods = state.mods.filter((m) => !onSet.has(m.name)).filter(match);
    $('countOn').textContent = state.enabledOrder.length;
    $('countOff').textContent = state.mods.filter((m) => !onSet.has(m.name)).length;
    $('listOn').innerHTML = onMods.length
      ? onMods.map((m) => rowHtml(m, 'on', state.enabledOrder.indexOf(m.name) + 1)).join('')
      : `<div class="empty"><strong>${kw ? '没有匹配的已启用模组' : '还没有启用任何模组'}</strong>${kw ? '换个关键词试试' : '双击左侧模组，或把它拖到这里'}</div>`;
    $('listOff').innerHTML = offMods.length
      ? offMods.map((m) => rowHtml(m, 'off', 0)).join('')
      : `<div class="empty"><strong>${kw ? '没有匹配的未启用模组' : '全部启用了'}</strong>${kw ? '换个关键词试试' : '这里空空如也'}</div>`;
    bindRows();
    updateDirtyUi();
    renderDepsBar();
  }

  function clearDropMarks() {
    document.querySelectorAll('.drop-before,.drop-after').forEach((r) => r.classList.remove('drop-before', 'drop-after'));
    document.querySelectorAll('.mod-list.drag-over').forEach((l) => l.classList.remove('drag-over'));
  }

  function bindRows() {
    document.querySelectorAll('.mod-row').forEach((row) => {
      const name = row.dataset.name;
      row.addEventListener('click', () => { state.selected = name; renderMods(); renderDetail(); });
      row.addEventListener('dblclick', () => toggleLocal(name));
      const updChip = row.querySelector('.mod-update-chip');
      if (updChip) updChip.addEventListener('click', (e) => { e.preventDefault(); e.stopPropagation(); openModUpdatesDialog(); });
      row.addEventListener('contextmenu', (e) => {
        e.preventDefault();
        e.stopPropagation();
        if (state.selected !== name) { state.selected = name; renderMods(); renderDetail(); }
        openModContextMenu(name, e.clientX, e.clientY);
      });
      row.addEventListener('dragstart', (e) => {
        dragName = name;
        e.dataTransfer.effectAllowed = 'move';
        e.dataTransfer.setData('text/plain', name);
        row.classList.add('dragging');
      });
      row.addEventListener('dragend', () => { row.classList.remove('dragging'); dragName = null; dropTarget = null; clearDropMarks(); });
      row.addEventListener('dragover', (e) => {
        if (!dragName) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = 'move';
        const rect = row.getBoundingClientRect();
        const after = e.clientY > rect.top + rect.height / 2;
        clearDropMarks();
        row.classList.add(after ? 'drop-after' : 'drop-before');
        dropTarget = { side: row.dataset.side, targetName: row.dataset.name, after };
      });
    });
    ['listOn', 'listOff'].forEach((id) => {
      const list = $(id);
      list.ondragover = (e) => {
        if (!dragName) return;
        e.preventDefault();
        list.classList.add('drag-over');
        if (!e.target.closest('.mod-row')) {
          clearDropMarks();
          list.classList.add('drag-over');
          dropTarget = { side: list.dataset.side, targetName: null, after: true };
        }
      };
      list.ondragleave = (e) => { if (!list.contains(e.relatedTarget)) list.classList.remove('drag-over'); };
      list.ondrop = (e) => {
        e.preventDefault();
        const info = dropTarget || { side: list.dataset.side, targetName: null, after: true };
        clearDropMarks();
        applyDrop(info);
      };
    });
  }

  function applyDrop(info) {
    const name = dragName;
    if (!name) return;
    const wasOn = state.enabledOrder.includes(name);
    const before = [...state.enabledOrder];
    let target = info.side;
    let order = state.enabledOrder.filter((n) => n !== name);
    if (target === 'on') {
      if (info.targetName && info.targetName !== name) {
        let idx = order.indexOf(info.targetName);
        if (idx >= 0) { if (info.after) idx++; order.splice(idx, 0, name); }
        else order.push(name);
      } else if (info.targetName === name) {
        order = [...state.enabledOrder];
      } else order.push(name);
    }
    if (before.join('\n') === order.join('\n')) { dragName = null; dropTarget = null; return; }
    state.enabledOrder = order;
    state.selected = name;
    dragName = null; dropTarget = null;
    renderMods(); renderDetail();
    pulseRow(name);
    if (wasOn || target === 'on') nextQuote();
  }

  function toggleLocal(name) {
    const i = state.enabledOrder.indexOf(name);
    if (i >= 0) state.enabledOrder.splice(i, 1);
    else state.enabledOrder.push(name);
    state.selected = name;
    renderMods(); renderDetail();
    pulseRow(name);
    nextQuote();
  }

  function renderDetail() {
    const pane = $('detailPane');
    const m = state.selected ? modByName(state.selected) : null;
    if (!m) {
      pane.innerHTML = `<div class="detail-empty"><svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="8.5"/><path d="M12 11v5.5M12 7.6v.2"/></svg><p>选择一个模组查看详情</p><span>版本、作者、备注与原始描述会显示在这里</span></div>`;
      return;
    }
    const on = state.enabledOrder.includes(m.name);
    const idx = state.enabledOrder.indexOf(m.name);
    const deps = (m.dependencies || []).filter(Boolean);
    const depIssues = depIssuesFor(m.name);
    // const isMine = state.myMods.includes(m.name); // 模组库功能暂时停用
    pane.innerHTML = `
      <div class="detail-head">
        <h3>${esc(m.displayName || m.name)}</h3>
        ${m.displayName && m.displayName !== m.name ? `<div class="dn">${esc(m.name)}</div>` : ''}
        <div class="detail-tags">
          <span class="tag ${on ? 'on' : 'off'}">${on ? '已启用 · 加载 #' + (idx + 1) : '未启用'}</span>
          ${m.missing ? '<span class="tag err">文件夹缺失</span>' : ''}
          ${depIssues.map((i) => `<span class="tag ${i.severity === 'error' ? 'err' : ''}" title="${esc(i.message)}">${esc(i.kind === 'missing' ? '缺依赖' : i.kind === 'inactive' ? '依赖未启用' : i.kind === 'cycle' ? '循环依赖' : '加载顺序')}</span>`).join('')}
        </div>
      </div>
      <div class="kv"><span class="k">版本</span><span class="v">${m.version ? 'v' + esc(m.version) : '未标注'}</span></div>
      <div class="kv"><span class="k">作者</span><span class="v">${m.author ? esc(m.author) : '未知'}</span></div>
      <div class="kv"><span class="k">目录</span><span class="v mono">mods\\${esc(m.name)}</span></div>
      ${deps.length ? `<div class="kv"><span class="k">依赖</span><span class="v">${esc(deps.join('、'))}</span></div>` : ''}
      <div class="detail-sec">
        <label for="noteInput">备注</label>
        <input id="noteInput" class="detail-note" type="text" maxlength="200" placeholder="点击写一条备注…" value="${esc(m.note || '')}">
      </div>
      <div class="detail-sec">
        <label>原始描述</label>
        <div class="detail-desc">${esc(m.description || '（无描述）')}</div>
      </div>
      <div class="detail-actions">
        <button class="btn small" id="btnToggleDetail">${on ? '停用此模组' : '启用此模组'}</button>
        ${/* 模组库功能暂时停用：
        <button class="btn small ${isMine ? 'danger-ghost' : 'accent'}" id="btnMyMod" title="${isMine ? '只删除管理器库里的副本并取消标记，不影响游戏 Mods 目录' : '把当前版本的 Mod 复制进管理器库，方便以后部署回来'}">${isMine ? '移出管理器库' : '收入管理器库'}</button>
        */ ''}
        <button class="btn small" id="btnOpenModsFolder">打开 Mods 目录</button>
      </div>`;
    $('btnToggleDetail').onclick = () => toggleLocal(m.name);
    $('btnOpenModsFolder').onclick = () => rpc('open_folder', { which: 'mods' }).catch(showErr);
    // $('btnMyMod').onclick = () => toggleMyModStatus(m.name); // 模组库功能暂时停用
    const noteInput = $('noteInput');
    noteInput.addEventListener('keydown', (e) => { if (e.key === 'Enter') noteInput.blur(); });
    noteInput.addEventListener('change', async () => {
      const val = noteInput.value.trim();
      if (val === (m.note || '')) return;
      try {
        const r = await rpc('set_note', { name: m.name, note: val });
        if (!r || !r.ok) throw new Error((r && r.error) || '保存备注失败');
        toast(val ? '备注已保存' : '备注已清空', 'ok');
        await refreshAll(false);
      } catch (e) { showErr(e); noteInput.value = m.note || ''; }
    });
  }

  /* 模组库功能暂时停用：
  async function toggleMyModStatus(name) {
    const m = modByName(name);
    if (!m) return;
    try {
      if (state.myMods.includes(name)) {
        const ok = await modal({ title: '移出管理器库', text: `从管理器库移除「${name}」的库副本并取消自管标记？\n游戏 Mods 目录里的文件不会被删除。`, okText: '移出', danger: true });
        if (!ok) return;
        const r = await rpc('my_mod_remove', { name });
        if (!r.ok) throw new Error(r.error || '移出失败');
        toast(r.message || '已移出管理器库', 'ok');
      } else {
        const r = await rpc('my_mod_add', { name });
        if (!r.ok) throw new Error(r.error || '收入管理器库失败');
        toast(r.message || '已收入管理器库', 'ok');
      }
      await refreshAll(false);
      if (state.view === 'library') await loadLibrary();
    } catch (e) { showErr(e); }
  }
  */

  function closeModContextMenu() {
    const menu = $('modContextMenu');
    if (!menu) return;
    menu.classList.add('hidden');
    menu.innerHTML = '';
  }

  function openModContextMenu(name, x, y) {
    const m = modByName(name);
    if (!m) return;
    closeModContextMenu();
    const menu = $('modContextMenu');
    const on = state.enabledOrder.includes(name);
    // const mine = state.myMods.includes(name); // 模组库功能暂时停用
    const folderLabel = m.missing ? '模组目录缺失' : '打开 Mod 目录';
    menu.innerHTML = `
      <button role="menuitem" data-ctx="toggle"><svg viewBox="0 0 24 24"><path d="M12 3.5v7"/><path d="M7.2 6.6a7.2 7.2 0 1 0 9.6 0"/></svg><span>${on ? '停用此模组' : '启用此模组'}</span></button>
      ${/* 模组库功能暂时停用：<button role="menuitem" data-ctx="mine"><svg viewBox="0 0 24 24"><path d="M4.5 6.5h6v13h-6zM10.5 6.5h4.5v13h-4.5z"/><path d="m15.8 7 3.7 1-2.8 11.4-3-.8"/></svg><span>${mine ? '移出管理器库' : '收入管理器库'}</span></button> */ ''}
      <button role="menuitem" data-ctx="folder" ${m.missing ? 'disabled' : ''}><svg viewBox="0 0 24 24"><path d="M3.5 7.5a2 2 0 0 1 2-2h3.6l1.8 2h7.6a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z"/></svg><span>${folderLabel}</span></button>`;
    menu.classList.remove('hidden');
    menu.style.animation = 'none'; void menu.offsetWidth; menu.style.animation = '';
    const rect = menu.getBoundingClientRect();
    const pad = 8;
    let left = x, top = y, originX = 'left', originY = 'top';
    if (left + rect.width > window.innerWidth - pad) { left = Math.max(pad, x - rect.width); originX = 'right'; }
    if (top + rect.height > window.innerHeight - pad) { top = Math.max(pad, y - rect.height); originY = 'bottom'; }
    left = Math.max(pad, Math.min(left, window.innerWidth - rect.width - pad));
    top = Math.max(pad, Math.min(top, window.innerHeight - rect.height - pad));
    menu.style.left = left + 'px';
    menu.style.top = top + 'px';
    menu.style.transformOrigin = `${originY} ${originX}`;
    menu.querySelector('[data-ctx="toggle"]').onclick = () => { closeModContextMenu(); toggleLocal(name); };
    // menu.querySelector('[data-ctx="mine"]').onclick = () => { closeModContextMenu(); toggleMyModStatus(name); }; // 模组库功能暂时停用
    menu.querySelector('[data-ctx="folder"]').onclick = () => {
      closeModContextMenu();
      rpc('open_folder', { which: 'mod', name }).catch(showErr);
    };
    menu.focus({ preventScroll: true });
  }

  function showErr(e) { toast('操作失败：' + (e && e.message ? e.message : e), 'err'); }

  async function saveOrder() {
    if (!isDirty() || state.busy) return;
    state.busy = true; updateDirtyUi();
    try {
      const r = await withActivity('save-order', '正在保存加载顺序…', () => rpc('set_order', { mods: state.enabledOrder }));
      toast(`已保存：启用 ${r.enabled.length} 个模组`, 'ok');
      nextQuote();
      state.busy = false;
      await refreshAll(false);
    } catch (e) { state.busy = false; updateDirtyUi(); showErr(e); }
  }

  /* ---------------- 预设 ---------------- */
  async function loadProfiles() {
    try {
      const r = await rpc('get_profiles');
      state.profiles = r.profiles || [];
      renderProfiles();
    } catch (e) { showErr(e); }
  }
  function renderProfiles() {
    const host = $('profileList');
    if (!state.profiles.length) {
      host.innerHTML = '<div class="blank-state" style="grid-column:1/-1"><strong>还没有保存任何预设</strong>把当前启停与加载顺序保存下来，之后可以一键切换。</div>';
      return;
    }
    host.innerHTML = state.profiles.map((p) => `<div class="card">
      <h3>${esc(p.name)}</h3><div class="meta">${p.count} 个模组 · ${esc(fmtTime(p.created))}</div>
      <div class="tags">${(p.mods || []).slice(0, 5).map((n) => `<span class="tag">${esc(n)}</span>`).join('')}${(p.mods || []).length > 5 ? `<span class="tag">+${p.mods.length - 5}</span>` : ''}</div>
      <div class="acts"><button class="btn accent" data-apply="${esc(p.name)}">应用</button><button class="btn danger-ghost" data-del="${esc(p.name)}">删除</button></div>
    </div>`).join('');
    host.querySelectorAll('[data-apply]').forEach((b) => {
      b.onclick = async () => {
        const p = state.profiles.find((x) => x.name === b.dataset.apply);
        try {
          const pv = await rpc('profile_preview', { name: p.name });
          if (!pv.ok) throw new Error(pv.error || '无法读取预设差异');
          if (!pv.hasChanges) { toast('当前状态已与预设完全一致，无需应用', 'ok'); return; }
          const lines = [`当前启用 ${pv.currentCount} 个 → 预设「${pv.profile}」启用 ${pv.targetCount} 个`];
          if (pv.added.length) lines.push(`＋ 将启用（${pv.added.length}）：${pv.added.join('、')}`);
          if (pv.removed.length) lines.push(`－ 将停用（${pv.removed.length}）：${pv.removed.join('、')}`);
          if (pv.reordered) lines.push(`↕ 加载顺序将调整（涉及 ${pv.kept.length} 个保留模组）`);
          if (pv.missingOnDisk && pv.missingOnDisk.length) lines.push(`⚠ 磁盘上不存在、但预设引用的目录：${pv.missingOnDisk.join('、')}`);
          lines.push('', '当前未保存的改动会被覆盖；写入前自动备份原清单。');
          const ok = await modal({ title: '应用预设 · 差异预览', text: lines.join('\n'), okText: '应用预设' });
          if (!ok) return;
          const r = await withActivity('apply-profile', `正在应用预设 ${p.name}…`, () => rpc('apply_profile', { name: p.name }));
          if (!r.ok) throw new Error(r.error || '应用失败');
          toast(`已应用预设：${p.name}`, 'ok'); await refreshAll(false); switchView('mods');
        } catch (e) { showErr(e); }
      };
    });
    host.querySelectorAll('[data-del]').forEach((b) => {
      b.onclick = async () => {
        const ok = await modal({ title: '删除预设', text: `确定删除预设「${b.dataset.del}」？`, okText: '删除', danger: true });
        if (!ok) return;
        try { await rpc('delete_profile', { name: b.dataset.del }); toast('预设已删除', 'ok'); await loadProfiles(); } catch (e) { showErr(e); }
      };
    });
  }
  async function saveProfile() {
    const name = $('profileName').value.trim();
    if (!name) { toast('请先输入预设名称', 'err'); $('profileName').focus(); return; }
    try { const r = await rpc('save_profile', { name }); if (!r.ok) throw new Error(r.error); $('profileName').value = ''; toast(`已保存预设：${name}`, 'ok'); await loadProfiles(); }
    catch (e) { showErr(e); }
  }

  /* 模组库功能暂时停用：
  // ---------------- 管理器库（我的 mod） ----------------
  async function loadLibrary() {
    try {
      const r = await rpc('my_mods_list');
      state.myModsData = r && r.ok ? r : { ok: true, names: [], mods: [] };
      state.myMods = (state.myModsData.names || []).slice();
      renderLibrary();
    } catch (e) { showErr(e); }
  }
  function renderLibrary() {
    const host = $('libraryList'); if (!host) return;
    const data = state.myModsData || { mods: [] };
    const list = data.mods || [];
    const inLib = list.filter((m) => m.inLib).length;
    const deployed = list.filter((m) => m.deployed).length;
    $('librarySummary').textContent = `已标记 ${list.length} 个自管 Mod · 库内有副本 ${inLib} 个 · 游戏目录已部署 ${deployed} 个`;
    if (!list.length) {
      host.innerHTML = '<div class="blank-state" style="grid-column:1/-1"><strong>管理器库还是空的</strong>到「模组」页选中你自己的 Mod，在详情里点「收入管理器库」。<br>库里的副本用于保存上次已知良好版本，随时可以部署回游戏；替换整合包前也会自动把当前版本同步进库。</div>';
      return;
    }
    host.innerHTML = list.map((m) => `<div class="card library-card">
      <h3 title="${esc(m.name)}">${esc(m.name)}</h3>
      <div class="meta">${m.inLib ? fmtBytes(m.sizeBytes) + ' · 更新于 ' + esc(fmtTime(m.updated)) : '库内暂无副本'}</div>
      <div class="tags">
        <span class="tag ${m.inLib ? 'on' : 'err'}">${m.inLib ? '库内有副本' : '库内无副本'}</span>
        <span class="tag ${m.deployed ? 'on' : 'off'}">${m.deployed ? '游戏目录已部署' : '游戏目录无此目录'}</span>
        <span class="tag ${m.enabled ? 'on' : 'off'}">${m.enabled ? '已启用' : '未启用'}</span>
      </div>
      <div class="acts">
        <button class="btn accent" data-lib-deploy="${esc(m.name)}" ${m.inLib ? '' : 'disabled'} title="用库内副本覆盖游戏目录里的同名 Mod，当前版本先备份">部署回游戏</button>
        <button class="btn" data-lib-store="${esc(m.name)}" ${m.deployed ? '' : 'disabled'} title="把游戏目录里的当前版本保存进库，覆盖旧库副本">更新库副本</button>
        <button class="btn danger-ghost" data-lib-remove="${esc(m.name)}" title="只删库内副本并取消标记，不影响游戏 Mods 目录">移出库</button>
      </div>
    </div>`).join('');
    host.querySelectorAll('[data-lib-deploy]').forEach((b) => {
      b.onclick = async () => {
        const name = b.dataset.libDeploy;
        const ok = await modal({ title: '部署回游戏', text: `用管理器库里的副本覆盖游戏目录中的「${name}」？\n游戏里当前的版本会先自动备份；若当前是源码 Junction，会替换为普通副本并提示。`, okText: '部署回游戏' });
        if (!ok) return;
        try { const r = await rpc('my_mod_deploy', { name }); if (!r.ok) throw new Error(r.error || '部署失败'); toast(r.message || `已部署 ${name}`, 'ok'); await refreshAll(false); await loadLibrary(); }
        catch (e) { showErr(e); }
      };
    });
    host.querySelectorAll('[data-lib-store]').forEach((b) => {
      b.onclick = async () => {
        const name = b.dataset.libStore;
        try { const r = await rpc('my_mod_store', { name }); if (!r.ok) throw new Error(r.error || '保存失败'); toast(r.message || `已更新库副本：${name}`, 'ok'); await loadLibrary(); }
        catch (e) { showErr(e); }
      };
    });
    host.querySelectorAll('[data-lib-remove]').forEach((b) => {
      b.onclick = async () => {
        const name = b.dataset.libRemove;
        const ok = await modal({ title: '移出管理器库', text: `移除「${name}」的库副本并取消自管标记？\n游戏 Mods 目录里的文件不会被删除。`, okText: '移出', danger: true });
        if (!ok) return;
        try { const r = await rpc('my_mod_remove', { name }); if (!r.ok) throw new Error(r.error || '移出失败'); toast(r.message || '已移出管理器库', 'ok'); await refreshAll(false); await loadLibrary(); }
        catch (e) { showErr(e); }
      };
    });
  }

  */

  /* ---------------- 备份 ---------------- */
  async function loadBackups() {
    try {
      const r = await rpc('get_backups');
      state.backups = r.backups || [];
      renderBackups();
    } catch (e) { showErr(e); }
  }
  function renderBackups() {
    const total = state.backups.reduce((a, b) => a + (Number(b.sizeBytes) || 0), 0);
    $('backupSummary').textContent = `共 ${state.backups.length} 个备份 · 占用 ${fmtBytes(total)}`;
    const host = $('backupList');
    if (!state.backups.length) { host.innerHTML = '<div class="blank-state"><strong>还没有备份</strong>导入整合包、恢复或点「立即备份」时，当前状态会自动归档到这里。</div>'; return; }
    host.innerHTML = state.backups.map((b) => `<div class="data-row">
      <span class="row-icon"><svg viewBox="0 0 24 24"><path d="M3.5 12a8.5 8.5 0 1 0 2.6-6.1L3.5 8.4"/><path d="M3.5 3.8v4.6h4.6"/><path d="M12 7.6V12l3 1.8"/></svg></span>
      <div class="row-main"><div class="row-title">${esc(b.id)}</div><div class="row-sub">${esc(fmtTime(b.created))} · ${fmtBytes(b.sizeBytes)}${b.modCount ? ` · ${b.modCount} 个模组` : ''}</div></div>
      <span class="row-badge">${esc(BACKUP_TYPE[b.type] || b.type)}</span>
      <div class="row-acts"><button class="btn small accent" data-restore="${esc(b.id)}">恢复</button><button class="btn small danger-ghost" data-delbak="${esc(b.id)}">删除</button></div>
    </div>`).join('');
    host.querySelectorAll('[data-restore]').forEach((btn) => {
      btn.onclick = async () => {
        const id = btn.dataset.restore;
        const ok = await modal({ title: '恢复备份', text: `将当前模组与清单恢复为「${id}」的状态？\n恢复前会自动给当前状态再留一份快照。`, okText: '恢复' });
        if (!ok) return;
        try { const r = await withActivity('backup-restore', '正在恢复备份…', () => rpc('restore_backup', { id })); if (!r.ok) throw new Error(r.error || '恢复失败'); toast('备份已恢复', 'ok'); await refreshAll(false); await loadBackups(); }
        catch (e) { showErr(e); }
      };
    });
    host.querySelectorAll('[data-delbak]').forEach((btn) => {
      btn.onclick = async () => {
        const ok = await modal({ title: '删除备份', text: `永久删除备份「${btn.dataset.delbak}」？`, okText: '删除', danger: true });
        if (!ok) return;
        try { await rpc('delete_backup', { id: btn.dataset.delbak }); toast('备份已删除', 'ok'); await loadBackups(); } catch (e) { showErr(e); }
      };
    });
  }

  /* ---------------- 日志 ---------------- */
  async function loadLogs() {
    try {
      $('logView').innerHTML = '<div class="blank-state">正在读取日志…</div>';
      const [logs, analysis] = await Promise.all([
        rpc('read_logs', { tail: 500 }),
        rpc('analyze_logs', { maxBlocks: 12 }).catch(() => null),
      ]);
      state.logs = logs; state.analysis = analysis;
      renderLogs(); renderAnalysis();
    } catch (e) { showErr(e); $('logView').innerHTML = '<div class="blank-state">读取失败</div>'; }
  }
  function renderLogs() {
    const data = state.logs;
    if (!data) return;
    $('logPath').textContent = data.found ? `${data.distro} · ${data.path}` : '未找到控制台日志';
    $('logPath').title = data.path || '';
    if (!data.found) {
      $('logStats').textContent = '未找到';
      $('logView').innerHTML = `<div class="blank-state"><strong>没有找到游戏控制台日志</strong>先启动一次游戏，日志会生成在 %APPDATA%\\Fatshark\\Darktide\\console_logs${data.error ? ' · ' + esc(data.error) : ''}</div>`;
      return;
    }
    const kw = state.logQuery.trim().toLowerCase();
    const lines = (data.lines || []).filter((l) => (state.logLevel === 'all' || l.level === state.logLevel) && (!kw || l.text.toLowerCase().includes(kw)));
    $('logStats').textContent = `${data.distro} · 显示 ${lines.length} / ${data.total} 行 · 错误 ${data.errors} · 警告 ${data.warnings}`;
    $('logView').innerHTML = lines.length
      ? lines.map((l) => `<div class="log-line ${esc(l.level)}"><span class="ln">${l.n}</span><span>${esc(l.text)}</span></div>`).join('')
      : '<div class="blank-state">没有匹配当前筛选条件的日志行</div>';
  }
  function renderAnalysis() {
    const host = $('logAnalysis'); const a = state.analysis;
    if (!host) return;
    if (!a || !a.found) { host.className = 'analysis-strip hidden'; host.innerHTML = ''; return; }
    host.className = 'analysis-strip';
    const chips = [];
    chips.push(`<span class="analysis-chip ${a.errors ? 'err' : ''}">错误日志 ${a.errors}</span>`);
    chips.push(`<span class="analysis-chip ${a.warnings ? 'warn' : ''}">警告 ${a.warnings}</span>`);
    const topMods = (a.modErrors || []).slice(0, 3);
    if (topMods.length) chips.push(`<span class="analysis-chip err">Mod 错误排行：${topMods.map((m) => `${esc(m.mod)} ×${m.count}`).join(' · ')}</span>`);
    else chips.push('<span class="analysis-chip">未发现指向具体 Mod 的报错</span>');
    if ((a.crashBlocks || []).length) chips.push(`<span class="analysis-chip err" title="${esc((a.crashBlocks[0].text || '').slice(0, 600))}">异常 / 崩溃块 ${a.crashBlocks.length}</span>`);
    if (a.engineSwallowed) chips.push(`<span class="analysis-chip warn" title="疑似被 Mod 主动吞掉的引擎错误行">疑似被吞错误 ${a.engineSwallowed}</span>`);
    host.innerHTML = chips.join('');
  }

  /* ---------------- 设置 / DMF ---------------- */
  function setSettingsTab(tab) {
    if (tab === 'developer' && !state.devMode) tab = 'general';
    if (!['general', 'appearance', 'cleanup', 'developer', 'about'].includes(tab)) tab = 'general';
    state.settingsTab = tab;
    document.querySelectorAll('.settings-tab').forEach((b) => {
      const active = b.dataset.settingsTab === tab;
      b.classList.toggle('active', active);
      b.setAttribute('aria-selected', active ? 'true' : 'false');
    });
    document.querySelectorAll('.settings-page').forEach((p) => p.classList.toggle('active', p.dataset.settingsPage === tab));
    if (tab === 'cleanup') loadStorageInfo();
  }
  const promptedLauncherUpdates = new Set();
  function launcherUpdateChannelLabel(channel) { return channel === 'beta' ? '测试版' : '正式版'; }
  function renderLauncherUpdateUi() {
    const statusEl = $('launcherUpdateStatus'); if (!statusEl) return;
    const info = state.launcherUpdate; const dl = state.launcherUpdateDownload;
    const busy = !!(dl && dl.running) || state.launcherUpdateChecking;
    const ready = !!(dl && dl.ready);
    const channel = state.launcherUpdateChannel === 'beta' ? 'beta' : 'stable';
    const label = launcherUpdateChannelLabel(channel);
    const select = $('launcherUpdateChannel');
    if (select) { select.value = channel; select.disabled = busy || ready; }
    let text = `尚未检查更新（${label}）`;
    if (state.launcherUpdateChecking) text = `正在检查${label}更新…`;
    else if (info) {
      if (!info.ok) text = '检查失败：' + (info.error || '请稍后重试');
      else if (info.available) {
        const route = info.useAccelerated ? '加速镜像' : 'GitHub 直链';
        text = `发现新${label}版本 v${info.latestVersion}（当前 v${info.currentVersion}）· 下载线路：${route}${info.countryCode ? `（IP 地区 ${info.countryCode}）` : ''}`;
      }
      else if (info.latestVersion) text = `已是最新${label}版本（v${info.currentVersion || info.latestVersion}）`;
      else text = `${label}渠道暂无可用版本（当前 v${info.currentVersion || ''}）`;
    }
    if (dl) {
      if (dl.running) text = `正在下载启动器更新 v${dl.version || ''}… ${dl.percent || 0}%`;
      else if (dl.cancelled) text = '已取消下载启动器更新';
      else if (dl.error) text = '下载失败：' + dl.error;
      else if (dl.ready) text = `更新 v${dl.version || ''} 已下载并通过 SHA-256 校验，可安装`;
    }
    statusEl.textContent = text;
    const available = !!(info && info.ok && info.available);
    const btnCheck = $('btnCheckLauncherUpdate');
    if (btnCheck) { btnCheck.disabled = busy; btnCheck.classList.toggle('hidden', busy || ready); }
    const btnDownload = $('btnLauncherUpdateDownload');
    if (btnDownload) btnDownload.classList.toggle('hidden', !(available && !ready && !busy));
    const btnInstall = $('btnInstallLauncherUpdate');
    if (btnInstall) btnInstall.classList.toggle('hidden', !(ready && !busy));
  }
  function openLauncherUpdateDialog(info) {
    const root = $('modalRoot');
    const notes = plainText(info.releaseNotes || '').trim();
    const label = launcherUpdateChannelLabel(info.channel || state.launcherUpdateChannel);
    root.innerHTML = `<div class="modal-box launcher-update-modal">
      <h3>发现启动器新${esc(label)}版本 v${esc(info.latestVersion || '')}</h3>
      <div class="lu-versions"><span class="ver-chip">当前 v${esc(info.currentVersion || '')}</span><span class="update-arrow">→</span><span class="ver-chip new">最新 v${esc(info.latestVersion || '')}</span><span class="ver-chip">${esc(label)}</span>${info.publishedAt ? `<span class="lm">发布于 ${esc(fmtTime(info.publishedAt))}</span>` : ''}</div>
      <div class="lu-route">下载线路：${info.useAccelerated ? '加速镜像（中国网络）' : 'GitHub 官方直链'}${info.countryCode ? ` · IP 地区 ${esc(info.countryCode)}` : ' · 未能识别地区，默认直链并在失败时回退加速镜像'}</div>
      <div class="lu-notes">${esc(notes || '该版本没有提供更新说明。')}</div>
      <div class="modal-actions">
        <button class="btn" id="luLater">稍后</button>
        <button class="btn primary" id="luDownload">下载并更新</button>
      </div>
    </div>`;
    root.classList.remove('hidden');
    const close = () => { root.classList.add('hidden'); root.innerHTML = ''; document.removeEventListener('keydown', onKey); };
    const onKey = (e) => { if (e.key === 'Escape') close(); };
    document.addEventListener('keydown', onKey);
    $('luLater').onclick = close;
    $('luDownload').onclick = () => { close(); startLauncherUpdateDownload(); };
    root.onclick = (e) => { if (e.target === root) close(); };
  }
  async function checkLauncherUpdate(manual = false) {
    if (state.launcherUpdateChecking) return;
    const channel = state.launcherUpdateChannel === 'beta' ? 'beta' : 'stable';
    state.launcherUpdateChecking = true;
    state.launcherUpdate = null;
    renderLauncherUpdateUi();
    let r = null;
    try {
      const started = await rpc('launcher_update_check_start', { channel });
      if (!started || !started.ok) throw new Error((started && started.error) || '无法启动更新检查');
      const jobId = Number(started.jobId);
      const deadline = Date.now() + 45000;
      while (Date.now() < deadline) {
        await new Promise((resolve) => setTimeout(resolve, 300));
        const st = await rpc('launcher_update_check_status');
        if (!st || !st.ok) throw new Error((st && st.error) || '读取更新检查进度失败');
        if (Number(st.jobId) !== jobId) continue;
        if (st.running) continue;
        if (st.error) throw new Error(st.error);
        r = st.result; break;
      }
      if (!r) throw new Error('检查启动器更新超时');
      if (r.ok && !r.channel) r.channel = channel;
      state.launcherUpdate = r;
    } catch (e) {
      r = { ok: false, error: (e && e.message) ? e.message : String(e), currentVersion: state.status ? state.status.version : '' };
      state.launcherUpdate = r;
    } finally { state.launcherUpdateChecking = false; renderLauncherUpdateUi(); }
    if (manual) {
      if (r && r.ok) {
        if (r.available) toast(`发现启动器新版本 v${r.latestVersion}`, 'ok');
        else if (r.latestVersion) toast(`启动器已是最新${launcherUpdateChannelLabel(channel)}版本 v${r.currentVersion}`, 'ok');
        else toast(`${launcherUpdateChannelLabel(channel)}渠道暂无可用版本`, 'ok');
      } else toast((r && r.error) || '检查启动器更新失败', 'err');
    }
    const promptKey = r && r.available ? `${r.channel || channel}:${r.latestVersion}` : '';
    if (r && r.ok && r.available && r.latestVersion && !promptedLauncherUpdates.has(promptKey)) {
      promptedLauncherUpdates.add(promptKey);
      openLauncherUpdateDialog(r);
    }
  }
  async function changeLauncherUpdateChannel(channel) {
    channel = channel === 'beta' ? 'beta' : 'stable';
    const busy = !!(state.launcherUpdateDownload && state.launcherUpdateDownload.running) || state.launcherUpdateChecking;
    if (busy) { renderLauncherUpdateUi(); return; }
    try {
      const r = await rpc('launcher_update_set_channel', { channel });
      if (!r || !r.ok) throw new Error((r && r.error) || '切换更新渠道失败');
      state.launcherUpdateChannel = channel;
      state.launcherUpdate = null;
      state.launcherUpdateDownload = null;
      renderLauncherUpdateUi();
      toast(`启动器更新渠道已切换为${launcherUpdateChannelLabel(channel)}`, 'ok');
      await checkLauncherUpdate(false);
    } catch (e) {
      showErr(e);
      renderLauncherUpdateUi();
    }
  }
  async function installLauncherUpdate() {
    try {
      const r = await rpc('launcher_update_install');
      toast(r && r.ok ? (r.message || '更新安装程序已启动') : ((r && r.error) || '启动更新安装程序失败'), r && r.ok ? 'ok' : 'err');
    } catch (e) { showErr(e); }
  }
  async function startLauncherUpdateDownload(accelerated = undefined) {
    const activeTask = activeActivities.get('launcher-update');
    if ((state.launcherUpdateDownload && state.launcherUpdateDownload.running) || (activeTask && activeTask.status === 'running')) { toast('正在下载启动器更新，可在任务中心查看进度'); switchView('tasks'); return; }
    const info = state.launcherUpdate;
    if (!info || !info.ok || !info.available) { toast('请先检查更新', 'err'); return; }
    const useAccelerated = accelerated === undefined ? !!info.useAccelerated : !!accelerated;
    let backendJobId = 0;
    const task = beginActivity('launcher-update', `正在准备下载启动器更新 v${info.latestVersion}…`, {
      title: `下载启动器更新 v${info.latestVersion}`, percent: 0, autoProgress: false,
      onCancel: async () => {
        if (backendJobId) await rpc('launcher_update_download_cancel', { jobId: backendJobId });
      },
    });
    try {
      const started = await rpc('launcher_update_download_start', { accelerated: useAccelerated });
      if (!started || !started.ok) throw new Error((started && started.error) || '无法开始下载更新');
      backendJobId = Number(started.jobId) || 0; task.jobId = backendJobId;
      state.launcherUpdateDownload = { running: true, percent: 0, version: started.version || info.latestVersion, fileName: started.fileName || '', jobId: backendJobId };
      renderLauncherUpdateUi();
      let st = null;
      for (let i = 0; i < 7200; i++) {
        if (task.cancelRequested) break;
        await new Promise((resolve) => setTimeout(resolve, 500));
        if (task.cancelRequested) break;
        st = await rpc('launcher_update_download_status');
        if (!st || !st.ok) throw new Error((st && st.error) || '读取下载进度失败');
        state.launcherUpdateDownload = st;
        renderLauncherUpdateUi();
        if (task.cancelRequested || st.cancelled) {
          if (st.cancelled && !task.cancelRequested) { task.cancelRequested = true; task.status = 'cancelled'; task.finishedAt = Date.now(); task.label = '已取消'; }
          endActivity('launcher-update');
          state.launcherUpdateDownload = { ...st, running: false, cancelled: true };
          renderLauncherUpdateUi();
          return;
        }
        const pct = Number.isFinite(st.percent) ? st.percent : 0;
        const sizeDetail = st.total ? `${fmtBytes(st.downloaded || 0)} / ${fmtBytes(st.total)}` : '';
        updateActivity('launcher-update', `正在下载启动器更新 v${st.version || info.latestVersion}… ${pct}%`, pct, sizeDetail || (st.running ? '正在下载安装包' : '正在校验安装包'));
        if (!st.running) break;
      }
      if (task.cancelRequested) {
        endActivity('launcher-update');
        state.launcherUpdateDownload = { ...(state.launcherUpdateDownload || {}), running: false, cancelled: true };
        renderLauncherUpdateUi();
        return;
      }
      if (!st) throw new Error('读取下载进度失败');
      if (st.cancelled) {
        endActivity('launcher-update');
        state.launcherUpdateDownload = { ...st, running: false, cancelled: true };
        renderLauncherUpdateUi();
        return;
      }
      if (st.error) throw new Error(st.error);
      if (!st.ready) throw new Error('启动器更新下载未完成');
      endActivity('launcher-update', 'success', '下载完成，已通过 SHA-256 校验');
      const install = await modal({
        title: '启动器更新已下载',
        text: `${info.name || ('新版本 v' + info.latestVersion)} 安装包已通过 SHA-256 校验。\n\n是否立即启动安装程序？如安装程序提示启动器正在运行，请先退出启动器，安装完成后重新打开新版。`,
        okText: '立即安装',
      });
      if (install) await installLauncherUpdate();
    } catch (e) {
      if (task.cancelRequested) {
        state.launcherUpdateDownload = { ...(state.launcherUpdateDownload || {}), running: false, cancelled: true };
        renderLauncherUpdateUi(); endActivity('launcher-update'); return;
      }
      const message = (e && e.message) ? e.message : String(e);
      state.launcherUpdateDownload = { ...(state.launcherUpdateDownload || {}), running: false, error: (e && e.message) ? e.message : String(e) };
      renderLauncherUpdateUi();
      endActivity('launcher-update', 'error', message);
      showErr(e);
    } finally { endActivity('launcher-update'); }
  }
  function renderSettings() {
    const s = state.status; if (!s) return;
    const input = $('gameDirInput');
    if (document.activeElement !== input) input.value = s.gameDir || '';
    setSettingsTab(state.settingsTab || 'general');
    renderDmfSettingsOnly();
    loadShaderStatus();
    $('simState').textContent = s.simulatedGameRunning ? '当前：模拟运行中' : '';
  }
  function intField(id, fallback) {
    const n = Number($(id).value);
    return Number.isFinite(n) ? Math.round(n) : fallback;
  }
  async function loadStorageInfo(showError = false) {
    try { state.storageInfo = await rpc('storage_info'); renderStorageInfo(); }
    catch (e) { if (showError) showErr(e); }
  }
  function renderStorageInfo() {
    const info = state.storageInfo; if (!info) return;
    const s = info.settings || {};
    $('storageBackupDir').textContent = info.backupDir || '—';
    $('cleanupStats').innerHTML = `<span>备份 <b>${info.backupCount || 0}</b> 个 · <b>${esc(fmtBytes(info.backupBytes || 0))}</b></span><span>下载缓存 <b>${esc(fmtBytes(info.downloadsBytes || 0))}</b></span><span>着色器缓存 <b>${esc(fmtBytes(info.shaderCacheBytes || 0))}</b></span><span>导出文件 <b>${esc(fmtBytes(info.exportsBytes || 0))}</b></span><span>上次清理 <b>${esc(info.lastCleanupAt ? fmtTime(info.lastCleanupAt) : '从未')}</b></span>`;
    $('cleanupEnabled').checked = !!s.enabled;
    $('cleanupIntervalDays').value = s.intervalDays || 7;
    $('backupRetentionDays').value = s.backupRetentionDays || 30;
    $('cacheRetentionDays').value = s.cacheRetentionDays || 14;
    $('backupMaxPerType').value = s.backupMaxPerType || 10;
    $('backupMaxTotalMb').value = s.backupMaxTotalMb || 2048;
  }
  async function saveCleanupSettings() {
    const btn = $('btnSaveCleanup'); if (btn) btn.disabled = true;
    try {
      state.storageInfo = await rpc('storage_set_cleanup', {
        enabled: $('cleanupEnabled').checked,
        intervalDays: intField('cleanupIntervalDays', 7),
        backupRetentionDays: intField('backupRetentionDays', 30),
        cacheRetentionDays: intField('cacheRetentionDays', 14),
        backupMaxPerType: intField('backupMaxPerType', 10),
        backupMaxTotalMb: intField('backupMaxTotalMb', 2048),
      });
      renderStorageInfo();
      toast('备份与缓存清理设置已保存', 'ok');
    } catch (e) { showErr(e); }
    finally { if (btn) btn.disabled = false; }
  }
  async function runStorageCleanup(kind) {
    const isBackup = kind === 'backup';
    const ok = await modal({
      title: isBackup ? '立即清理备份' : '立即清理缓存',
      text: isBackup
        ? '将按当前设置删除超过保留天数、每类数量上限或总容量上限的旧备份。\n\n备份包括整合包/导入备份、手动快照、DMF 备份、清单备份、删除回收与替换旧版备份，都位于启动器数据目录的 backups 文件夹。\n\n当前游戏 Mods 与导出文件不会被删除。'
        : '将清除下载缓存（Nexus 下载的压缩包）与着色器缓存 shader_cache.hans，下次使用/启动时会重新生成。\n\n不会删除游戏 Mods、备份或导出文件。',
      okText: isBackup ? '清理备份' : '清理缓存',
      danger: true,
    });
    if (!ok) return;
    const status = $('cleanupRunStatus'); if (status) status.textContent = isBackup ? '正在清理旧备份…' : '正在清理缓存…';
    try {
      const r = await withActivity('storage-cleanup', isBackup ? '正在清理旧备份…' : '正在清理缓存…', () => rpc('storage_cleanup', { backup: isBackup, cache: !isBackup, aggressiveCache: !isBackup }));
      state.storageInfo = r.storage || state.storageInfo; renderStorageInfo();
      if (state.view === 'backups') loadBackups();
      const n = isBackup ? (r.backupsDeleted || 0) : (r.cacheDeleted || 0);
      const freed = isBackup ? (r.backupFreedBytes || 0) : (r.cacheFreedBytes || 0);
      toast(n > 0 ? `清理完成：删除 ${n} 项，释放 ${fmtBytes(freed)}` : '没有需要清理的项目', 'ok');
      if (status) status.textContent = n > 0 ? `上次清理删除 ${n} 项，释放 ${fmtBytes(freed)}` : '没有需要清理的项目';
    } catch (e) { showErr(e); if (status) status.textContent = '清理失败'; }
  }
  async function storageAutoCleanupTick() {
    try {
      const r = await rpc('storage_auto_cleanup');
      if (r && r.ran) {
        state.storageInfo = r.storage || state.storageInfo;
        if (state.view === 'settings') renderStorageInfo();
        if (state.view === 'backups') loadBackups();
        const n = (r.backupsDeleted || 0) + (r.cacheDeleted || 0);
        if (n > 0) toast(`自动清理完成：删除 ${n} 项，释放 ${fmtBytes((r.backupFreedBytes || 0) + (r.cacheFreedBytes || 0))}`, 'ok');
      }
    } catch { /* 自动清理失败保持静默 */ }
  }
  async function loadShaderStatus() {
    try { state.shader = await rpc('shader_status'); renderShaderState(); } catch { /* 忽略 */ }
  }
  function renderShaderState() {
    const host = $('shaderState'); const st = state.shader; if (!host || !st) return;
    const okTag = (b) => b && b.exists ? '<span class="ok-text">✓ 可用</span>' : '<span class="warn-text">— 未找到</span>';
    host.innerHTML = `
      <div><span class="k">启动前校验</span><span class="v">${st.ready ? '<span class="ok-text">✓ 就绪，启动游戏时自动执行</span>' : '<span class="warn-text">游戏未提供构建器，启动时会跳过</span>'}</span></div>
      <div><span class="k">缓存构建器</span><span class="v">${okTag(st.builder)} <span class="muted small">${st.builder && st.builder.exists ? fmtBytes(st.builder.size) : ''}</span></span></div>
      <div><span class="k">内置输入缓存</span><span class="v">${okTag(st.input)} <span class="muted small">${st.input && st.input.exists ? fmtBytes(st.input.size) : ''}</span></span></div>
      <div><span class="k">当前输出缓存</span><span class="v">${st.output && st.output.exists ? `<span class="ok-text">✓ ${esc(fmtBytes(st.output.size))}</span>` : '<span class="muted">尚未生成（首次启动时创建）</span>'}</span></div>`;
  }
  async function buildShaderCache() {
    const btn = $('btnShaderBuild');
    btn.disabled = true; const old = btn.textContent; btn.textContent = '正在校验 / 重建…';
    try {
      const r = await withActivity('shader-build', '正在校验 / 重建着色器缓存…', () => rpc('shader_build', { timeoutSeconds: 180 }));
      if (r.ok) {
        const kind = r.kind === 'valid' ? '缓存有效' : '缓存已重建';
        toast(`${kind} · ${r.seconds}s${r.adapter ? ' · ' + r.adapter : ''}`, 'ok');
      } else toast('着色器缓存：' + (r.error || r.kind || '失败'), 'err');
      await loadShaderStatus();
    } catch (e) { showErr(e); }
    finally { btn.disabled = false; btn.textContent = old; }
  }
  function renderDmfSettingsOnly() {
    const s = state.status; if (!s) return;
    const host = $('dmfSettingsState'); if (!host) return;
    const dmf = s.dmf || {}, patch = s.patch || {};
    const rows = [
      ['游戏目录', s.gameDirValid ? '<span class="ok-text">✓ 已识别</span>' : '<span class="err-text">✗ 未找到</span>', true],
      ['DMF 组件', dmf.installed ? '<span class="ok-text">✓ 已就绪</span>' : `<span class="err-text">✗ 不完整${dmf.missing && dmf.missing.length ? '（缺 ' + dmf.missing.length + ' 项）' : ''}</span>`, true],
      ['Mod 加载', patch.patched ? '<span class="ok-text">✓ 已启用（数据库已打补丁）</span>' : '<span class="warn-text">— 未启用</span>', true],
      ['内置组件版本', esc(dmf.payloadVersion || (dmf.payloadAvailable ? '已内置' : '未找到 dmf_payload')), true],
      ['数据目录', esc(s.dataDir), true],
    ];
    host.innerHTML = rows.map(([k, v]) => `<div><span class="k">${esc(k)}</span><span class="v">${v}</span></div>`).join('');
    const mainBtn = $('btnInstallDmf');
    if (mainBtn) {
      mainBtn.textContent = dmf.installed ? (patch.patched ? '关闭' : '开启') : '安装';
      mainBtn.disabled = !s.gameDirValid;
    }
    const uninstallBtn = $('btnOverwriteDmf');
    if (uninstallBtn) {
      uninstallBtn.textContent = '卸载 DMF';
      uninstallBtn.classList.toggle('hidden', !dmf.installed);
    }
    const sim = $('simState'); if (sim) sim.textContent = s.simulatedGameRunning ? '当前：模拟运行中' : '';
  }

  async function installDmf(force) {
    const ok = await modal({ title: force ? '覆盖安装 DMF' : '安装 DMF（Darktide Mod Loader 19）', text: force ? '用内置的 Darktide Mod Loader 19 安装包覆盖游戏目录里的组件，旧文件会先备份到备份目录，已有加载清单会保留。继续？' : '把内置的 Darktide Mod Loader 19 安装包释放到游戏目录并启用 Mod 加载；被替换的同名文件先备份，已有加载清单会保留。继续？', okText: force ? '覆盖安装' : '安装' });
    if (!ok) return;
    try { const r = await withActivity('dmf-install', force ? '正在覆盖安装 DMF…' : '正在安装 DMF…', () => rpc('install_dmf', { force })); toast(r.message || (r.ok ? '完成' : r.error || '失败'), r.ok ? 'ok' : 'err'); await refreshAll(false); }
    catch (e) { showErr(e); }
  }
  async function patchToggle(enable) {
    if (!enable) {
      const ok = await modal({ title: '关闭 DMF', text: '将还原 bundle 数据库并关闭 DMF 自动装载，游戏回到未加载 Mod 的状态。DMF 组件文件仍保留，可随时点「开启」重新启用。此操作不会卸载 DMF。继续？', okText: '关闭', danger: true });
      if (!ok) return;
    }
    try { const r = await withActivity('dmf-toggle', enable ? '正在开启 DMF…' : '正在关闭 DMF…', () => rpc('patch_toggle', { enable })); toast(r.ok ? (r.output || (enable ? 'DMF 已开启' : 'DMF 已关闭')) : (r.error || '操作失败'), r.ok ? 'ok' : 'err'); await refreshAll(false); }
    catch (e) { showErr(e); }
  }
  async function uninstallDmf() {
    const ok = await modal({
      title: '完全卸载 DMF',
      text: '将执行以下操作：\n\n• 还原 bundle 数据库并关闭 Mod 加载\n• 删除 mods\\base（以及旧版遗留的 mods\\dmf）\n• 删除 binaries\\mod_loader 与 toggle_darktide_mods.bat\n• 删除 tools\\dtkit-patch.exe 与 tools\\README.md\n• 删除 binaries\\plugins\\_dt_mod_autopatch.dll（含 .off）\n• 清理残留的 .patch_999 补丁文件\n\n你自己安装的其他 Mod 和加载清单会保留。此操作不可撤销，继续？',
      okText: '完全卸载', danger: true,
    });
    if (!ok) return;
    try {
      const r = await withActivity('dmf-uninstall', '正在完全卸载 DMF…', () => rpc('uninstall_dmf'));
      toast(r.message || (r.ok ? 'DMF 已完全卸载' : (r.error || '卸载失败')), r.ok ? 'ok' : 'err');
      await refreshAll(false);
    } catch (e) { showErr(e); }
  }
  async function chooseGameDir() {
    try {
      const r = await rpc('pick_folder');
      if (!r.ok) return;
      const set = await rpc('set_game_dir', { path: r.path });
      if (!set.ok) { toast('该目录不包含 bundle 或 Mods，无法作为游戏目录', 'err'); return; }
      toast('游戏目录已更新', 'ok'); await refreshAll(false);
    } catch (e) { showErr(e); }
  }
  async function detectGameDir() {
    try {
      const r = await rpc('detect_game_dir');
      $('dirCandidates').innerHTML = (r.candidates || []).map((c) => `<div class="candidate ${c.valid ? 'valid' : ''}"><span class="${c.valid ? 'ok' : ''}">${c.valid ? '✓' : c.exists ? '·' : '×'}</span><span>${esc(c.source)}</span><span class="mono ellipsis" title="${esc(c.path)}">${esc(c.path)}</span></div>`).join('') || '<div class="candidate">没有扫描到候选目录</div>';
      if (r.dir) { const set = await rpc('set_game_dir', { path: r.dir }); if (set.ok) { toast('已识别游戏目录', 'ok'); await refreshAll(false); } }
      else toast('没有自动找到游戏目录，请手动选择', 'err');
    } catch (e) { showErr(e); }
  }

  /* ---------------- 导入 / 导出 ---------------- */
  function toBase64(buffer) {
    const bytes = new Uint8Array(buffer);
    let binary = '';
    const chunk = 0x8000;
    for (let i = 0; i < bytes.length; i += chunk) binary += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
    return btoa(binary);
  }
  async function handleImportFiles(files) {
    if (!files || !files.length) return;
    const selection = await importDialog(files.length);
    if (!selection) { $('importFile').value = ''; return; }
    let okCount = 0;
    for (const file of files) {
      try {
        const r = await withActivity('pack-import', `正在导入 ${file.name}…`, async () => {
          const buf = await file.arrayBuffer();
          return await rpc('import_archive', { fileName: file.name, base64: toBase64(buf), mode: 'auto', listMode: selection.listMode, folderMode: selection.folderMode });
        });
        if (!r.ok) { toast(`${file.name}：${r.error || '导入失败'}`, 'err'); continue; }
        okCount++; toast(r.message || `${file.name} 已导入`, 'ok');
        if (r.warnings && r.warnings.length) toast(`提示：${r.warnings.slice(0, 3).join('；')}${r.warnings.length > 3 ? ` 等 ${r.warnings.length} 项` : ''}`, 'err');
      } catch (e) { showErr(e); }
    }
    $('importFile').value = '';
    if (okCount) {
      nextQuote(); await refreshAll(false);
      if (state.deps && state.deps.total > 0) showDependencyReminderModal('导入完成，但依赖与顺序检查发现问题');
    }
  }
  async function exportPack(mode) {
    $('exportMenu').classList.add('hidden');
    try {
      const r = await withActivity('pack-export', '正在导出整合包…', () => rpc('export_pack', { mode }));
      if (!r.ok) throw new Error(r.error || '导出失败');
      toastAction(`整合包已导出：${r.name || ''}`, '打开所在文件夹', async () => {
        const rr = await rpc('reveal_file', { path: r.path });
        if (!rr || !rr.ok) throw new Error((rr && rr.error) || '打开所在文件夹失败');
      }, 'ok', 12000);
    }
    catch (e) { showErr(e); }
  }

  /* ---------------- Nexus Mods 搜索 / 下载 / 更新 ---------------- */
  function plainText(s) {
    let x = String(s || '').replace(/<br\s*\/?>/gi, '\n').replace(/<[^>]+>/g, '').replace(/\[[^\]]*\]/g, '');
    const ta = document.createElement('textarea'); ta.innerHTML = x; return ta.value;
  }
  function fmtCount(n) {
    n = Number(n) || 0;
    if (n >= 1000000) return (n / 1000000).toFixed(1).replace(/\.0$/, '') + 'M';
    if (n >= 1000) return (n / 1000).toFixed(1).replace(/\.0$/, '') + 'k';
    return String(n);
  }
  function updateModUpdateIndicators() {
    const n = (state.modUpdates || []).length;
    const badge = $('modsNavBadge');
    if (badge) { badge.textContent = String(n); badge.classList.toggle('hidden', n <= 0); }
    const nx = $('nexusNavBadge'); if (nx) nx.classList.add('hidden');
  }
  function renderModUpdateBanner() {
    const el = $('modUpdateBanner'); if (!el) return;
    const updates = state.modUpdates || [];
    if (!updates.length) { el.className = 'mod-update-box hidden'; el.innerHTML = ''; updateModUpdateIndicators(); return; }
    el.className = 'mod-update-box';
    el.innerHTML = `<button id="btnOpenModUpdates" class="mod-update-inner" title="点击查看每个 Mod 的版本细节并选择更新">
      <span class="mod-update-icon">↑</span>
      <span class="mod-update-text"><strong>发现 ${updates.length} 个 Mod 有可用更新</strong><span>点击查看版本详情，勾选后更新（默认全选）</span></span>
      <span class="mod-update-go">查看更新 →</span>
    </button>`;
    $('btnOpenModUpdates').onclick = () => openModUpdatesDialog();
    updateModUpdateIndicators();
  }
  async function refreshNexusState(showError = false) {
    try { state.nexusState = await rpc('nexus_state'); renderNexusHeader(); updateModUpdateIndicators(); return state.nexusState; }
    catch (e) { if (showError) showErr(e); return null; }
  }
  function renderNexusHeader() {
    const st = state.nexusState; if (!st) return;
    const hasKey = !!st.hasApiKey;
    $('nexusMain').classList.remove('hidden');
    $('nexusLoginBox').classList.toggle('hidden', hasKey && !state.nexusEditKey);
    const pill = $('nexusAccount');
    if (hasKey) {
      pill.className = 'status-pill ok';
      const acct = state.nexusAccount;
      pill.querySelector('span').textContent = acct && acct.ok
        ? `Nexus · ${acct.name || '账号'} · ${acct.isPremium ? 'Premium' : '免费账号'}`
        : 'Nexus · API Key 已配置';
    } else {
      pill.className = 'status-pill warn';
      pill.querySelector('span').textContent = 'Nexus · 尚未配置 API Key';
    }
    $('btnNexusLogin').textContent = hasKey ? '配置 API Key' : '设置 API Key';
    const keyStatus = $('nexusKeyStatus');
    if (keyStatus) keyStatus.textContent = hasKey
      ? (state.nexusAccount && state.nexusAccount.ok
        ? `已连接账号：${state.nexusAccount.name || 'Nexus 用户'}（${state.nexusAccount.isPremium ? 'Premium，直接官方直链下载' : '免费账号，下载时需在浏览器点击 Mod Manager Download'}）。`
        : 'API Key 已配置。Premium 账号直接官方直链下载；免费账号会在浏览器 Mod 页面点击 Mod Manager Download 后自动继续。')
      : '请填写 Nexus API Key。免费账号也可使用：官方 REST 返回 403 时，应用会打开浏览器 Mod 页面，点击「Mod Manager Download」后自动继续下载。';
    const auto = st.autoCheckOnStart ? '启动自动检查更新：开' : '启动自动检查更新：关';
    const autoInstall = st.autoInstallUpdates ? ' · 自动安装：开' : ' · 发现更新先询问';
    const last = state.modUpdatesCheckedAt ? ` · 上次检查 ${fmtTime(state.modUpdatesCheckedAt)}` : '';
    $('nexusSyncInfo').textContent = auto + autoInstall + last;
    $('nexusExcludeAdult').checked = !!st.excludeAdult;
  }
  async function loadNexusView() {
    const st = await refreshNexusState(true); if (!st) return;
    if (st.hasApiKey && !state.nexusAccount) {
      try { const v = await rpc('nexus_validate_key'); if (v && v.ok) state.nexusAccount = v; } catch { /* 配置了 Key 但暂时离线时仍可浏览 */ }
      renderNexusHeader();
    }
    if (!state.nexusLoaded) { state.nexusLoaded = true; await runNexusSearch(true); }
    else renderNexusResults();
  }
  async function runNexusSearch(reset = false) {
    if (reset) state.nexusOffset = 0;
    state.nexusSort = $('nexusSort').value;
    state.nexusQuery = $('nexusSearch').value.trim();
    const host = $('nexusResults');
    host.innerHTML = '<div class="nexus-empty">正在搜索 Nexus Mods…</div>';
    $('nexusPrev').disabled = true; $('nexusNext').disabled = true;
    try {
      const r = await rpc('nexus_search', { term: state.nexusQuery, sort: state.nexusSort, offset: state.nexusOffset, count: 24, excludeAdult: $('nexusExcludeAdult').checked });
      if (!r.ok) {
        host.innerHTML = `<div class="nexus-empty"><strong>搜索没有完成</strong>${esc(r.error || 'Nexus 返回错误')}</div>`;
        $('nexusResultInfo').textContent = '搜索失败';
        return;
      }
      state.nexusResults = r.nodes || []; state.nexusTotal = Number(r.totalCount) || 0; state.nexusOffset = Number(r.offset) || 0;
      renderNexusResults();
    } catch (e) {
      host.innerHTML = `<div class="nexus-empty"><strong>搜索失败</strong>${esc(e && e.message ? e.message : e)}</div>`;
      $('nexusResultInfo').textContent = '连接后端失败';
    }
  }
  function renderNexusResults() {
    const host = $('nexusResults'); if (!host) return;
    if (state.view !== 'nexus') return;
    const list = state.nexusResults || [];
    const tracking = (state.nexusState && state.nexusState.tracking) || [];
    const trackMap = new Map(tracking.map((t) => [Number(t.modId), t]));
    const page = Math.floor(state.nexusOffset / 24) + 1;
    const pages = Math.max(1, Math.ceil(state.nexusTotal / 24));
    $('nexusResultInfo').textContent = state.nexusTotal ? `共 ${state.nexusTotal.toLocaleString('zh-CN')} 个结果 · 第 ${page} / ${pages} 页${state.nexusQuery ? ` · 关键词「${state.nexusQuery}」` : ''}` : '没有搜索结果';
    $('nexusPrev').disabled = state.nexusOffset <= 0;
    $('nexusNext').disabled = state.nexusOffset + 24 >= state.nexusTotal;
    if (!list.length) { host.innerHTML = '<div class="nexus-empty"><strong>没有找到匹配的 Mod</strong>换个关键词，或切换排序 / 检查是否启用了「隐藏成人内容」。</div>'; return; }
    host.innerHTML = list.map((m, idx) => {
      const id = Number(m.modId); const t = trackMap.get(id);
      const author = m.author || (m.uploader && m.uploader.name) || '未知作者';
      const category = (m.modCategory && m.modCategory.name) || '';
      const pic = m.pictureUrl || m.thumbnailUrl || '';
      const img = pic ? `<img src="${esc(pic)}" alt="" loading="lazy" onerror="this.remove()">` : '<svg viewBox="0 0 24 24"><path d="M12 3 21 12 12 21 3 12Z"/><circle cx="12" cy="12" r="2.6"/></svg>';
      const installed = t ? (t.updateAvailable ? `<span class="nexus-card-update">可更新 → ${esc(t.latestVersion || '新版本')}</span>` : `<span class="nexus-card-installed">✓ 已安装 ${esc(t.version || '')}</span>`) : '';
      return `<article class="nexus-card" style="--i:${Math.min(idx, 6) * 22}ms">
        <div class="nexus-thumb">${img}</div>
        <div class="nexus-card-body">
          <h3 class="nexus-card-title" title="${esc(m.name || '')}">${esc(m.name || '')}</h3>
          <div class="nexus-card-by"><span>${esc(author)}</span>${m.version ? `<span>· v${esc(m.version)}</span>` : ''}${category ? `<span class="tag">${esc(category)}</span>` : ''}</div>
          <div class="nexus-card-summary">${esc(plainText(m.summary || ''))}</div>
          <div class="nexus-card-stats"><span>下载 <b>${fmtCount(m.downloads)}</b></span><span>点赞 <b>${fmtCount(m.endorsements)}</b></span><span>${esc(fmtBytes(m.fileSize))}</span>${installed}</div>
          <div class="nexus-card-acts">
            <button class="btn" data-nx-detail="${id}">详情 / 文件</button>
            <button class="btn accent" data-nx-install="${id}" data-name="${esc(m.name || '')}">${t ? (t.updateAvailable ? '下载更新' : '重新安装') : '下载主文件'}</button>
          </div>
        </div>
      </article>`;
    }).join('');
    host.querySelectorAll('[data-nx-detail]').forEach((b) => { b.onclick = () => showNexusDetail(Number(b.dataset.nxDetail)); });
    host.querySelectorAll('[data-nx-install]').forEach((b) => { b.onclick = () => installNexusMod(Number(b.dataset.nxInstall), null, b.dataset.name, '下载并安装'); });
  }
  async function showNexusDetail(modId) {
    let r;
    try { r = await rpc('nexus_get_mod', { modId }); } catch (e) { showErr(e); return; }
    if (!r || !r.ok) { toast('读取详情失败：' + ((r && r.error) || '未知错误'), 'err'); return; }
    const mod = r.mod || {}; const files = [...(r.files || [])];
    const rank = (c) => c === 'MAIN' ? 0 : c === 'OPTIONAL' ? 1 : c === 'MISCELLANEOUS' ? 2 : c === 'OLD_VERSION' ? 4 : 3;
    files.sort((a, b) => rank(String(a.category || '').toUpperCase()) - rank(String(b.category || '').toUpperCase()) || Number(b.fileId) - Number(a.fileId));
    const catText = { MAIN: '主文件', OPTIONAL: '可选', MISCELLANEOUS: '杂项', ARCHIVED: '归档', OLD_VERSION: '旧版本', DELETED: '已删除' };
    const root = $('modalRoot');
    root.innerHTML = `<div class="modal-box nexus-modal">
      <h3>${esc(mod.name || '模组详情')}</h3>
      <div class="nm-meta"><span class="tag on">v${esc(mod.version || '—')}</span><span class="tag">${esc(mod.author || '未知作者')}</span>${mod.modCategory && mod.modCategory.name ? `<span class="tag">${esc(mod.modCategory.name)}</span>` : ''}<span class="tag">下载 ${fmtCount(mod.downloads)}</span><span class="tag">点赞 ${fmtCount(mod.endorsements)}</span>${mod.updatedAt ? `<span class="tag">更新于 ${esc(fmtTime(mod.updatedAt))}</span>` : ''}</div>
      <div class="nm-desc">${esc(r.descriptionText || '（该 Mod 没有提供文字描述）')}</div>
      <div class="nexus-files">${files.length ? files.map((f) => {
        const c = String(f.category || '').toUpperCase(); const disabled = ['ARCHIVED', 'DELETED', 'OLD_VERSION'].includes(c);
        return `<div class="nexus-file"><div class="nexus-file-main"><div class="nexus-file-name">${esc(f.name || '')}</div><div class="nexus-file-sub">${esc(catText[c] || c || '文件')} · ${esc(f.version || '—')} · ${esc(fmtBytes(f.sizeInBytes))} · ${fmtCount(f.totalDownloads)} 次下载</div></div><button class="btn small ${c === 'MAIN' ? 'accent' : ''}" data-nx-file="${Number(f.fileId)}" ${disabled ? 'disabled' : ''}>${disabled ? '不可下载' : '下载此文件'}</button></div>`;
      }).join('') : '<div class="muted small">该 Mod 没有公开可下载文件。</div>'}</div>
      <div class="modal-actions"><button class="btn" id="nmOpenBrowser">在浏览器查看页面</button><button class="btn primary" id="nmClose">关闭</button></div>
    </div>`;
    root.classList.remove('hidden');
    const close = () => { root.classList.add('hidden'); root.innerHTML = ''; document.removeEventListener('keydown', onKey); };
    const onKey = (e) => { if (e.key === 'Escape') close(); };
    document.addEventListener('keydown', onKey);
    $('nmClose').onclick = close;
    $('nmOpenBrowser').onclick = () => rpc('open_url', { url: r.pageUrl || `https://www.nexusmods.com/warhammer40kdarktide/mods/${modId}` }).catch(showErr);
    root.querySelectorAll('[data-nx-file]').forEach((b) => { b.onclick = () => { const fid = Number(b.dataset.nxFile); close(); installNexusMod(modId, fid, mod.name || '', '下载并安装'); }; });
    root.onclick = (e) => { if (e.target === root) close(); };
  }
  async function ensureNexusApiKeyForDownload() {
    if (!state.nexusState) await refreshNexusState();
    if (state.nexusState && state.nexusState.hasApiKey) return true;
    const go = await modal({
      title: '需要配置 Nexus API Key',
      text: '下载与更新 Nexus 文件使用官方 REST 接口，需要先配置你个人 Nexus 账号的 API Key。\n\n点击“去配置 API Key”会切换到 Nexus 页面；在「配置 Nexus Mods API Key」处粘贴 Key 并点击「保存并验证」，然后回到下载即可。',
      okText: '去配置 API Key',
    });
    if (!go) return false;
    state.nexusEditKey = true;
    if (state.view !== 'nexus') { switchView('nexus'); await loadNexusView(); }
    renderNexusHeader();
    setTimeout(() => { const input = $('nexusApiKeyInput'); if (input) input.focus(); }, 80);
    return false;
  }

  async function saveNexusApiKey() {
    const input = $('nexusApiKeyInput');
    const key = (input && input.value ? input.value : '').trim();
    if (!key) { toast('请粘贴 Nexus API Key', 'err'); return false; }
    const btn = $('btnNexusSaveKey'); if (btn) btn.disabled = true;
    try {
      const saved = await rpc('nexus_set_key', { key });
      if (!saved || !saved.ok) throw new Error((saved && saved.error) || '保存 API Key 失败');
      const v = await rpc('nexus_validate_key');
      if (!v || !v.ok) {
        await rpc('nexus_clear_key');
        state.nexusAccount = null; state.nexusEditKey = true;
        await refreshNexusState(); renderNexusHeader();
        toast((v && v.error) || 'Nexus API Key 验证失败', 'err');
        return false;
      }
      state.nexusAccount = v; state.nexusEditKey = false; input.value = '';
      await refreshNexusState(); renderNexusHeader();
      toast(`Nexus API Key 已保存：${v.name || 'Nexus 用户'}（${v.isPremium ? 'Premium' : '免费账号'}）`, 'ok');
      state.nexusLoaded = false; await runNexusSearch(true);
      return true;
    } catch (e) { showErr(e); return false; }
    finally { if (btn) btn.disabled = false; }
  }

  async function clearNexusApiKey() {
    const ok = await modal({ title: '清除 Nexus API Key', text: '清除后无法通过官方 REST 下载或更新 Mod；搜索与检查更新仍可使用。', okText: '清除', danger: true });
    if (!ok) return;
    await rpc('nexus_clear_key');
    state.nexusAccount = null; state.nexusEditKey = true;
    await refreshNexusState(); renderNexusHeader();
    toast('已清除 Nexus API Key', 'ok');
  }

  function nxmMatchesPlan(url, plan) {
    const m = /\/mods\/(\d+)\/files\/(\d+)/i.exec(String(url || ''));
    return !!m && Number(m[1]) === Number(plan.modId) && Number(m[2]) === Number(plan.fileId);
  }

  async function waitForNxmLink(plan, timeoutMs = 5 * 60 * 1000, task = null) {
    state.nexusNxmWaiting = true;
    const deadline = Date.now() + timeoutMs;
    try {
      while (Date.now() < deadline) {
        if (task && task.cancelRequested) return '';
        let links = [];
        try { links = await rpc('nexus_take_nxm_links'); } catch { links = []; }
        if (Array.isArray(links) && links.length) {
          const hit = links.find((l) => nxmMatchesPlan(l, plan));
          if (hit) return hit;
        }
        await new Promise((resolve) => setTimeout(resolve, 700));
      }
      return '';
    } finally { state.nexusNxmWaiting = false; }
  }

  async function runNexusDownloadJob(task, token, nxmUrl, modName) {
    const started = await rpc('nexus_download_official_start', { token, nxmUrl });
    if (!started || !started.ok) throw new Error((started && started.error) || '无法开始 Nexus 下载任务');
    task.jobId = Number(started.jobId) || 0;
    for (let i = 0; i < 3600; i++) {
      if (task.cancelRequested) return { ok: false, cancelled: true };
      await new Promise((resolve) => setTimeout(resolve, 300));
      if (task.cancelRequested) return { ok: false, cancelled: true };
      let st;
      try { st = await rpc('nexus_download_official_status', { jobId: task.jobId }); }
      catch (e) { throw new Error('读取 Nexus 下载进度失败：' + ((e && e.message) ? e.message : String(e))); }
      if (!st || !st.ok) throw new Error((st && st.error) || '读取 Nexus 下载进度失败');
      if (st.cancelled || task.cancelRequested) return { ok: false, cancelled: true };
      if (st.error) throw new Error(st.error);
      const pct = Number.isFinite(st.percent) ? st.percent : 0;
      const sizeDetail = st.total ? `${fmtBytes(st.downloaded || 0)} / ${fmtBytes(st.total)}` : '';
      updateActivity('nexus-download', `${st.stage || ('正在下载 ' + modName + '…')} ${pct}%`, pct, sizeDetail || st.stage || '');
      if (!st.running) return st.result || { ok: false, error: 'Nexus 下载任务未返回结果' };
    }
    throw new Error('Nexus 下载超时');
  }

  async function browserInstallNexusMod(modId, fileId = null, targetName = null, label = '', opts = {}) {
    const key = 'nexus-download';
    const task = beginActivity(key, '正在准备 Nexus 下载…', {
      title: `下载 ${label || 'Nexus Mod'}`, percent: 0, autoProgress: false,
      onCancel: async (t) => { if (t.jobId) await rpc('nexus_download_official_cancel', { jobId: t.jobId }); },
    });
    state.currentNexusDownloadTask = task;
    try {
      const r = await browserInstallNexusModCore(modId, fileId, targetName, label, opts, task);
      if (task.cancelRequested || (r && r.cancelled)) {
        if (!task.cancelRequested) { task.cancelRequested = true; task.status = 'cancelled'; task.finishedAt = Date.now(); task.label = '已取消'; }
        endActivity(key); return { ok: false, cancelled: true };
      }
      if (r && r.ok) endActivity(key, 'success', '下载并安装完成');
      else endActivity(key, 'error', (r && r.error) || 'Nexus 下载失败');
      return r;
    } catch (e) {
      if (task.cancelRequested) { endActivity(key); return { ok: false, cancelled: true }; }
      endActivity(key, 'error', (e && e.message) ? e.message : String(e));
      throw e;
    } finally {
      if (state.currentNexusDownloadTask === task) state.currentNexusDownloadTask = null;
      endActivity(key);
    }
  }
  async function browserInstallNexusModCore(modId, fileId = null, targetName = null, label = '', opts = {}, task = null) {
    if (task && task.cancelRequested) return { ok: false, cancelled: true };
    updateActivity('nexus-download', '正在准备 Nexus 下载…', 3, '准备下载');
    if (!(await ensureNexusApiKeyForDownload())) return { ok: false, cancelled: true };
    if (task && task.cancelRequested) return { ok: false, cancelled: true };
    let plan;
    try { plan = await rpc('nexus_prepare_download', { modId, fileId: fileId == null ? null : fileId, targetName: targetName || '' }); }
    catch (e) { return { ok: false, error: (e && e.message) ? e.message : String(e) }; }
    if (!plan || !plan.ok) {
      if (plan && plan.needKey) { await ensureNexusApiKeyForDownload(); return { ok: false, cancelled: true }; }
      return plan || { ok: false, error: '无法准备 Nexus 下载' };
    }
    updateActivity('nexus-download', `正在请求 ${plan.modName || label || 'Mod'} 的官方下载授权…`, 5, '请求 Nexus 官方下载授权');
    let r = await runNexusDownloadJob(task || { cancelRequested: false, jobId: 0 }, plan.token, '', plan.modName || label || 'Mod');
    if (task && task.cancelRequested) return { ok: false, cancelled: true };
    if (r && r.ok) return r;
    if (r && r.needKey) { await ensureNexusApiKeyForDownload(); return { ok: false, cancelled: true }; }
    if (r && r.invalidKey) {
      const go = await modal({ title: 'Nexus API Key 无效', text: 'Nexus 拒绝了当前 API Key。\n\n请重新在 Nexus 页面配置并验证 API Key，再回来点击下载。', okText: '去配置 API Key' });
      if (go) {
        state.nexusEditKey = true;
        if (state.view !== 'nexus') { switchView('nexus'); await loadNexusView(); }
        renderNexusHeader();
        setTimeout(() => { const input = $('nexusApiKeyInput'); if (input) input.focus(); }, 80);
      }
      return { ok: false, error: r.error || 'Nexus API Key 无效' };
    }
    if (r && r.premiumRequired) {
      const go = await modal({
        title: '免费账号下载确认',
        text: 'Nexus 官方 REST 接口对免费账号返回 403，这是 Nexus 的账号限制。\n\n即将在默认浏览器打开 Mod 文件页：\n1. 确认浏览器里登录的是与 API Key 相同的 Nexus 账号；\n2. 在页面点击「Mod Manager Download」（不要选 Slow download）；\n3. 如果浏览器询问是否打开「哀星启动器」/ nxm 协议，请选择允许；\n4. 回到本应用等待，收到授权后会自动继续下载并安装。',
        okText: '打开 Mod 页面',
      });
      if (!go) return { ok: false, cancelled: true };
      try { await rpc('open_url', { url: r.pageUrlNmm }); }
      catch (e) { return { ok: false, error: '打开浏览器失败：' + ((e && e.message) ? e.message : String(e)) }; }
      updateActivity('nexus-download', '等待在浏览器中点击 Mod Manager Download…', 5, '等待浏览器授权');
      const nxm = await waitForNxmLink(plan, 5 * 60 * 1000, task);
      if (task && task.cancelRequested) return { ok: false, cancelled: true };
      if (!nxm) return { ok: false, error: '等待 Mod Manager Download 回调超时；请确认浏览器允许打开 nxm:// 协议后重试' };
      updateActivity('nexus-download', `已收到下载授权，正在下载并安装 ${plan.modName || label || 'Mod'}…`, 5, '开始下载');
      r = await runNexusDownloadJob(task || { cancelRequested: false, jobId: 0 }, plan.token, nxm, plan.modName || label || 'Mod');
      if (task && task.cancelRequested) return { ok: false, cancelled: true };
      if (r && r.ok) return r;
      if (r && r.nxmExpired) return { ok: false, error: r.error || 'Nexus 下载授权已过期，请在浏览器 Mod 页面重新点击 Mod Manager Download' };
      return r || { ok: false, error: 'Nexus 下载失败' };
    }
    return r || { ok: false, error: 'Nexus 下载失败' };
  }

  async function installNexusMod(modId, fileId, name, actionLabel, targetName = null) {
    if (state.nexusBusy) { toast('已有 Nexus 下载任务正在进行，请稍候…'); return false; }
    state.nexusBusy = true;
    try {
      const r = await browserInstallNexusMod(modId, fileId, targetName, name);
      if (r && r.ok) {
        toast(r.message || '安装完成', 'ok'); nextQuote();
        await refreshAll(false); await refreshNexusState();
        if (state.view === 'nexus') renderNexusResults();
        return true;
      }
      if (!(r && r.cancelled)) toast('下载失败：' + ((r && r.error) || '未知错误'), 'err');
      return false;
    } catch (e) { showErr(e); return false; }
    finally { state.nexusBusy = false; }
  }

  function nexusAutoSettingsDialog() {
    return new Promise((resolve) => {
      const root = $('modalRoot'); const st = state.nexusState || {};
      root.innerHTML = `<div class="modal-box auto-modal">
        <h3>自动更新设置</h3>
        <p class="auto-intro">检查覆盖模组管理器里的每个已安装 Mod（不只是通过本应用安装的 Mod）。</p>
        <div class="auto-row">
          <div><strong>启动应用时自动检查更新</strong><span>每次启动后自动检查所有已安装 Mod；有更新时在模组页显示小框。</span></div>
          <label class="switch"><input id="dlgAutoCheck" type="checkbox" ${st.autoCheckOnStart ? 'checked' : ''}><span class="switch-slider"></span></label>
        </div>
        <div class="auto-row">
<div><strong>发现更新后自动下载并安装</strong><span>默认关闭：只显示小框，点击后查看版本细节并确认更新；开启后会跳过询问直接更新全部（需要先在 Nexus 页面配置并验证 API Key，且游戏未运行；免费账号仍可能需要在浏览器点击 Mod Manager Download）。</span></div>
          <label class="switch"><input id="dlgAutoInstall" type="checkbox" ${st.autoInstallUpdates ? 'checked' : ''}><span class="switch-slider"></span></label>
        </div>
        <div class="modal-actions"><button class="btn" id="autoCancel">取消</button><button class="btn primary" id="autoSave">保存设置</button></div>
      </div>`;
      root.classList.remove('hidden');
      const done = (v) => { root.classList.add('hidden'); root.innerHTML = ''; document.removeEventListener('keydown', onKey); resolve(v); };
      const onKey = (e) => { if (e.key === 'Escape') done(false); };
      document.addEventListener('keydown', onKey);
      $('dlgAutoInstall').addEventListener('change', () => { if ($('dlgAutoInstall').checked) $('dlgAutoCheck').checked = true; });
      $('autoCancel').onclick = () => done(false);
      $('autoSave').onclick = async () => {
        const autoCheck = $('dlgAutoCheck').checked || $('dlgAutoInstall').checked;
        const autoInstall = $('dlgAutoInstall').checked;
        try {
          const r = await rpc('nexus_set_settings', { autoCheckOnStart: autoCheck, autoInstallUpdates: autoInstall, excludeAdult: $('nexusExcludeAdult').checked });
          if (!r || !r.ok) throw new Error((r && r.error) || '保存设置失败');
          done(true);
        } catch (e) { showErr(e); }
      };
      root.onclick = (e) => { if (e.target === root) done(false); };
    });
  }
  async function saveNexusExcludeAdult() {
    const st = state.nexusState || {};
    try {
      await rpc('nexus_set_settings', { autoCheckOnStart: !!st.autoCheckOnStart, autoInstallUpdates: !!st.autoInstallUpdates, excludeAdult: $('nexusExcludeAdult').checked });
      await refreshNexusState();
    } catch (e) { showErr(e); }
  }
  async function checkInstalledModUpdates(manual = true, opts = {}) {
    if (state.modUpdatesChecking) { if (manual) toast('正在检查更新，请稍候…'); return; }
    if (!state.status || !state.status.gameDirValid) { if (manual) toast('请先设置正确的游戏目录', 'err'); return; }
    state.modUpdatesChecking = true;
    // 更新检查是静默后台行为，不进入任务中心；这里仅保留一个不会触发取消的占位对象。
    const checkTask = { cancelRequested: false, status: 'running' };
    const btn = $('btnCheckModUpdates');
    if (btn) { btn.disabled = true; btn.textContent = '检查中…'; }
    if (!manual && state.view === 'mods') {
      const el = $('modUpdateBanner');
      if (el) { el.className = 'mod-update-box checking'; el.innerHTML = '<div class="mod-update-checking">正在自动检查 Mod 更新…</div>'; }
    }
    try {
      const started = await rpc('nexus_check_installed_start');
      if (!started || !started.ok) throw new Error((started && started.error) || '启动检查更新失败');
      const jobId = Number(started.jobId);
      let r = null;
      const deadline = Date.now() + 10 * 60 * 1000;
      while (Date.now() < deadline) {
        if (checkTask.cancelRequested) return;
        await new Promise((resolve) => setTimeout(resolve, 350));
        if (checkTask.cancelRequested) return;
        const st = await rpc('nexus_check_installed_status');
        if (!st || !st.ok) throw new Error((st && st.error) || '读取检查进度失败');
        if (Number(st.jobId) !== jobId) continue;
        if (st.running) continue;
        if (st.error) throw new Error(st.error);
        r = st.result;
        break;
      }
      if (checkTask.cancelRequested) return;
      if (!r) throw new Error('检查更新超时，请稍后重试');
      if (!r.ok) throw new Error(r.error || '检查更新失败');
      state.modUpdates = r.updates || [];
      state.modUpdateAll = r.matched || [];
      state.modUpdatesCheckedAt = r.checkedAt || '';
      state.modUpdateUnmatched = r.unmatched || [];
      state.modUpdateFailed = r.failed || [];
      if (state.nexusState) {
        state.nexusState.lastCheck = r.checkedAt || state.nexusState.lastCheck;
        state.nexusState.lastResult = r.updateCount > 0 ? `发现 ${r.updateCount} 个可用更新` : '全部已是最新';
      }
      renderNexusHeader();
      renderModUpdateBanner();
      renderMods();
      if (manual) {
        if (r.updateCount > 0) toast(`检查完成：共 ${r.totalMods} 个 Mod，发现 ${r.updateCount} 个有可用更新`, 'ok');
        else toast(`检查完成：共 ${r.totalMods} 个 Mod，全部已是最新`, 'ok');
        if ((r.failed || []).length) toast(`${r.failed.length} 个 Mod 检查失败：${r.failed[0].error || ''}`, 'err');
      } else if (r.updateCount > 0) {
        toast(`自动检查：发现 ${r.updateCount} 个 Mod 有可用更新，点击模组页的小框查看`, 'ok');
      }
      if (state.nexusState && state.nexusState.autoInstallUpdates && r.updateCount > 0) {
        if (state.nexusState.hasApiKey) await applyModUpdates((r.updates || []).map((u) => u.modName), true);
        else toast('自动更新需要先在 Nexus 页面配置并验证 API Key', 'err');
      }
    } catch (e) {
      if (!checkTask.cancelRequested) {
        if (manual || !opts.silent) showErr(e);
        if (state.view === 'mods') renderModUpdateBanner();
      }
    } finally {
      state.modUpdatesChecking = false;
      if (btn) { btn.disabled = false; btn.textContent = '检查更新'; }
    }
  }
  function openModUpdatesDialog() {
    const updates = state.modUpdates || [];
    if (!updates.length) { toast('当前没有可用更新，点「检查更新」重新检查', 'ok'); return; }
    const root = $('modalRoot');
    root.innerHTML = `<div class="modal-box update-modal">
      <h3>发现 ${updates.length} 个 Mod 有可用更新</h3>
      <p class="update-intro">勾选要更新的 Mod（默认全选）。更新会通过 Nexus 下载最新主文件并覆盖安装到对应文件夹，旧版本写入前自动备份。</p>
      <div class="update-list">
        ${updates.map((u) => `<div class="update-item">
          <input type="checkbox" class="update-cb" value="${esc(u.modName)}" checked aria-label="更新 ${esc(u.modName)}">
          <div class="update-info">
            <div class="update-title"><strong>${esc(u.nexusName || u.modName)}</strong>${u.nexusName && u.nexusName !== u.modName ? `<span class="muted small">本地文件夹：${esc(u.modName)}</span>` : ''}</div>
            <div class="update-versions"><span class="ver-chip">当前 v${esc(u.localVersion || '未知')}</span><span class="update-arrow">→</span><span class="ver-chip new">最新 v${esc(u.latestVersion || '未知')}</span><span class="update-meta">${u.author ? `作者 ${esc(u.author)}` : ''}${u.updatedAt ? `${u.author ? ' · ' : ''}更新于 ${esc(fmtTime(u.updatedAt))}` : ''}</span></div>
            <div class="update-summary">${esc(plainText(u.summary || '') || 'Nexus 未提供版本摘要，可点击“查看页面”打开完整更新说明。')}</div>
          </div>
          <button class="btn small" data-open-page="${Number(u.modId)}" title="在默认浏览器打开 Nexus 查看完整更新说明">查看页面</button>
        </div>`).join('')}
      </div>
      <div class="modal-actions update-actions">
        <span id="updateSelectedCount" class="muted small"></span>
        <span class="spacer"></span>
        <button class="btn" id="updCancel">暂不更新</button>
        <button class="btn primary" id="updConfirm">更新所选</button>
      </div>
    </div>`;
    root.classList.remove('hidden');
    const refreshCount = () => {
      const all = root.querySelectorAll('.update-cb').length;
      const sel = root.querySelectorAll('.update-cb:checked').length;
      $('updateSelectedCount').textContent = `已选择 ${sel} / ${all} 个`;
      $('updConfirm').disabled = sel === 0;
      $('updConfirm').textContent = sel ? `更新所选（${sel}）` : '更新所选';
    };
    const close = () => { root.classList.add('hidden'); root.innerHTML = ''; document.removeEventListener('keydown', onKey); };
    const onKey = (e) => { if (e.key === 'Escape') close(); };
    document.addEventListener('keydown', onKey);
    root.querySelectorAll('.update-cb').forEach((cb) => cb.addEventListener('change', refreshCount));
    root.querySelectorAll('[data-open-page]').forEach((b) => { b.onclick = () => rpc('open_url', { url: `https://www.nexusmods.com/warhammer40kdarktide/mods/${b.dataset.openPage}?tab=description` }).catch(showErr); });
    $('updCancel').onclick = close;
    $('updConfirm').onclick = async () => {
      const selected = Array.from(root.querySelectorAll('.update-cb:checked')).map((cb) => cb.value);
      if (!selected.length) return;
      close();
      await applyModUpdates(selected, false);
    };
    root.onclick = (e) => { if (e.target === root) close(); };
    refreshCount();
    $('updConfirm').focus({ preventScroll: true });
  }
  async function applyModUpdates(names, autoMode = false) {
    if (state.nexusBusy) { toast('已有下载/更新任务正在进行，请稍候…'); return false; }
    if (!names || !names.length) { toast('请至少勾选一个 Mod', 'err'); return false; }
    if (!state.nexusState) await refreshNexusState();
    if (!state.nexusState || !state.nexusState.hasApiKey) {
      if (autoMode) { toast('自动更新需要先在 Nexus 页面配置并验证 API Key', 'err'); return false; }
      if (!(await ensureNexusApiKeyForDownload())) return false;
    }
    state.nexusBusy = true;
    const batchTask = beginActivity('nexus-batch-update', `正在更新 ${names.length} 个 Mod…`, {
      title: `批量更新 ${names.length} 个 Mod`, percent: 0, autoProgress: false,
      onCancel: async () => { const child = state.currentNexusDownloadTask; if (child && child.status === 'running') await cancelTask(child.id); },
    });
    const pending = [...state.modUpdates];
    const succeeded = []; const failed = [];
    let wasCancelled = false;
    try {
      for (let i = 0; i < names.length; i++) {
        if (batchTask.cancelRequested) { wasCancelled = true; break; }
        const u = pending.find((x) => x.modName === names[i]);
        if (!u) continue;
        const basePercent = Math.round((i / names.length) * 100);
        updateActivity('nexus-batch-update', `正在更新 ${u.nexusName || u.modName}（${i + 1}/${names.length}）：v${u.localVersion} → v${u.latestVersion}…`, basePercent, `第 ${i + 1} / ${names.length} 个 Mod`);
        try {
          const r = await browserInstallNexusMod(u.modId, null, u.modName, u.nexusName || u.modName);
          if (r && r.ok) { succeeded.push(u.modName); updateActivity('nexus-batch-update', `已完成 ${u.nexusName || u.modName}（${i + 1}/${names.length}）`, Math.round(((i + 1) / names.length) * 100), `第 ${i + 1} / ${names.length} 个 Mod`); }
          else {
            failed.push({ name: u.modName, error: (r && r.error) || '更新失败' });
            if (r && r.cancelled) { wasCancelled = true; break; }
          }
        } catch (e) { failed.push({ name: u.modName, error: e && e.message ? e.message : String(e) }); }
      }
      if (wasCancelled && batchTask.status === 'running') { batchTask.cancelRequested = true; batchTask.status = 'cancelled'; batchTask.finishedAt = Date.now(); batchTask.label = '已取消'; }
      state.modUpdates = pending.filter((u) => !succeeded.includes(u.modName));
      state.modUpdatesCheckedAt = new Date().toISOString();
      await refreshAll(false);
      await refreshNexusState();
      renderModUpdateBanner();
      renderMods();
      if (state.view === 'nexus') renderNexusResults();
      if (wasCancelled) return false;
      if (succeeded.length) toast(`更新完成：成功 ${succeeded.length} 个${failed.length ? `，失败 ${failed.length} 个` : ''}`, 'ok');
      if (failed.length) toast(`更新失败：${failed.slice(0, 2).map((f) => `${f.name}（${f.error}）`).join('；')}${failed.length > 2 ? ' …' : ''}`, 'err');
      return failed.length === 0;
    } catch (e) {
      endActivity('nexus-batch-update', 'error', (e && e.message) ? e.message : String(e));
      throw e;
    } finally {
      endActivity('nexus-batch-update');
      state.nexusBusy = false;
    }
  }
  async function nexusAutoTick(manualInit = false) {
    if (state.autoCheckStarted) return;
    state.autoCheckStarted = true;
    try {
      const st = await refreshNexusState();
      if (!st || !st.autoCheckOnStart) return;
      if (!state.status || !state.status.gameDirValid) return;
      await checkInstalledModUpdates(false, { silent: true });
    } catch { /* 自动检查失败保持静默 */ }
  }

  /* ---------------- 导航与事件 ---------------- */
  function switchView(view) {
    state.view = view;
    document.querySelectorAll('.nav-btn').forEach((b) => b.classList.toggle('active', b.dataset.view === view));
    document.querySelectorAll('.view').forEach((v) => v.classList.toggle('active', v.id === 'view-' + view));
    const meta = VIEW_META[view] || ['', ''];
    $('viewTitle').textContent = meta[0];
    $('viewSubtitle').textContent = meta[1];
    if (view === 'profiles') loadProfiles();
    // else if (view === 'library') loadLibrary(); // 模组库功能暂时停用
    else if (view === 'backups') loadBackups();
    else if (view === 'logs') loadLogs();
    else if (view === 'nexus') loadNexusView();
    else if (view === 'settings') renderSettings();
    else if (view === 'treasure') { setTreasurePage(state.treasurePage || 'docs'); renderTreasureDocs(); }
    else if (view === 'tasks') renderTasks();
  }

  function bindEvents() {
    document.querySelectorAll('.nav-btn').forEach((b) => b.addEventListener('click', () => switchView(b.dataset.view)));
    $('taskFab').onclick = () => switchView('tasks');
    $('btnClearFinishedTasks').onclick = () => clearFinishedTasks();
    $('taskGrid').addEventListener('click', (e) => {
      const btn = e.target.closest('[data-task-action]'); if (!btn) return;
      const id = Number(btn.dataset.taskId);
      if (btn.dataset.taskAction === 'cancel') cancelTask(id).catch(showErr);
      else if (btn.dataset.taskAction === 'dismiss') {
        taskState.tasks = taskState.tasks.filter((t) => t.id !== id);
        renderTasks();
      }
    });
    document.querySelectorAll('.settings-tab').forEach((b) => b.addEventListener('click', () => setSettingsTab(b.dataset.settingsTab)));
    document.querySelectorAll('.theme-swatch').forEach((b) => b.addEventListener('click', () => applyUiTheme(b.dataset.theme, true)));
    const iconThemeBtn = $('btnIconColorTheme');
    if (iconThemeBtn) iconThemeBtn.onclick = () => applyIconColor('theme', true);
    const iconPicker = $('iconColorPicker');
    if (iconPicker) {
      iconPicker.addEventListener('input', () => applyIconColor(iconPicker.value, false));
      iconPicker.addEventListener('change', () => applyIconColor(iconPicker.value, true));
    }
    const devToggle = $('devModeToggle');
    if (devToggle) devToggle.addEventListener('change', (e) => applyDeveloperMode(e.target.checked));
    // 模组行右键菜单：拦截浏览器原生菜单，只保留三个操作；点击外部/滚动/失焦/Escape 关闭
    document.addEventListener('pointerdown', (e) => {
      const menu = $('modContextMenu');
      if (menu && !menu.classList.contains('hidden') && !e.target.closest('#modContextMenu')) closeModContextMenu();
    }, true);
    document.addEventListener('contextmenu', (e) => { if (!e.target.closest('.mod-row')) closeModContextMenu(); });
    document.addEventListener('scroll', closeModContextMenu, true);
    window.addEventListener('resize', closeModContextMenu);
    window.addEventListener('blur', closeModContextMenu);
    $('modContextMenu').addEventListener('keydown', (e) => {
      const menu = e.currentTarget;
      if (e.key === 'Escape' || e.key === 'Tab') { closeModContextMenu(); return; }
      const items = Array.from(menu.querySelectorAll('button:not(:disabled)'));
      if (!items.length) return;
      const cur = items.indexOf(document.activeElement);
      let next = null;
      if (e.key === 'ArrowDown') next = cur < 0 ? 0 : (cur + 1) % items.length;
      else if (e.key === 'ArrowUp') next = cur <= 0 ? items.length - 1 : cur - 1;
      else if (e.key === 'Home') next = 0;
      else if (e.key === 'End') next = items.length - 1;
      if (next != null) { e.preventDefault(); items[next].focus(); }
    });

    $('modSearch').addEventListener('input', (e) => {
      state.search = e.target.value;
      $('btnClearSearch').classList.toggle('hidden', !state.search);
      renderMods();
    });
    $('btnClearSearch').onclick = () => { state.search = ''; $('modSearch').value = ''; $('btnClearSearch').classList.add('hidden'); renderMods(); $('modSearch').focus(); };
    $('btnSave').onclick = saveOrder;
    $('btnDiscard').onclick = () => { state.enabledOrder = [...state.savedOrder]; renderMods(); renderDetail(); toast('已撤销未保存的更改'); };
    $('btnRefresh').onclick = () => refreshAll(true);
    $('btnDepsCheck').onclick = async () => {
      try {
        state.deps = await rpc('check_deps');
        renderDepsBar(); renderMods(); renderDetail();
        const d = state.deps;
        if (!d.total) toast('依赖与加载顺序检查通过', 'ok');
        else showDepsModal();
      } catch (e) { showErr(e); }
    };
    $('btnRebuild').onclick = async () => {
      const ok = await modal({ title: '重建加载清单', text: '按磁盘现状重建 mod_load_order.txt：\n· 保留仍然存在的模组的启停状态与行尾备注\n· 移除已不存在的幽灵条目与独立说明/空行\n· 不自动启用磁盘上新出现的 Mod\n\n原清单会自动备份。继续？', okText: '重建' });
      if (!ok) return;
      try { const r = await rpc('rebuild_order', { addNew: false, stripComments: true }); if (!r.ok) throw new Error(r.error); toast(`已重建清单：启用 ${r.enabled.length} 个`, 'ok'); await refreshAll(false); }
      catch (e) { showErr(e); }
    };
    $('btnImport').onclick = () => $('importFile').click();
    $('importFile').addEventListener('change', (e) => handleImportFiles(e.target.files));
    $('btnExport').onclick = (e) => { e.stopPropagation(); $('exportMenu').classList.toggle('hidden'); };
    $('exportMenu').querySelectorAll('[data-mode]').forEach((b) => b.addEventListener('click', () => exportPack(b.dataset.mode)));
    document.addEventListener('click', (e) => { if (!e.target.closest('.menu-anchor')) $('exportMenu').classList.add('hidden'); });

    $('btnLaunch').onclick = async () => {
      try { const r = await rpc('launch_game'); toast(r.ok ? r.message : (r.error || '启动失败'), r.ok ? 'ok' : 'err'); await refreshStatusOnly(); setTimeout(refreshStatusOnly, 2500); }
      catch (e) { showErr(e); }
    };
    document.querySelectorAll('.treasure-nav-btn').forEach((b) => b.addEventListener('click', () => setTreasurePage(b.dataset.treasurePage)));
    $('btnLaunchOfficialLauncher').onclick = async () => {
      try {
        const r = await withActivity('official-launch', '正在通过游戏原版启动器启动…', () => rpc('launch_official_launcher'));
        toast(r.ok ? r.message : (r.error || '启动失败'), r.ok ? 'ok' : 'err');
        await refreshStatusOnly(); setTimeout(refreshStatusOnly, 2500);
      } catch (e) { showErr(e); }
    };
    $('btnOpenFrameGenSource').onclick = () => rpc('open_url', { url: 'https://www.nexusmods.com/site/mods/757' }).catch(showErr);
    $('btnApplyFrameGen').onclick = async () => {
      const ok = await modal({
        title: '安装帧生成解锁',
        text: '将用启动器内置的 dbghelp.dll 替换游戏的 binaries\\dbghelp.dll。\n\n请先关闭游戏。启动器会先备份原始文件，可随时点击「还原原版 dbghelp.dll」。游戏更新或验证完整性后修改会恢复默认，需要重新安装。\n\n安装后进入游戏，在「视频设置」中调整帧生成；按 Esc 下方的 ~ 键可打开英文详细设置菜单。',
        okText: '备份并安装',
      });
      if (!ok) return;
      try {
        const r = await withActivity('perf-frame-install', '正在安装帧生成解锁…', () => rpc('frame_generation_install'));
        toast(r.message || (r.ok ? '帧生成解锁已安装' : '安装失败'), r.ok ? 'ok' : 'err');
        await refreshPerformanceTools();
      } catch (e) { showErr(e); }
    };
    $('btnRestoreFrameGen').onclick = async () => {
      const ok = await modal({
        title: '还原原版 dbghelp.dll',
        text: '将使用应用帧生成解锁前自动备份的原始文件还原 binaries\\dbghelp.dll。\n\n请先关闭游戏。',
        okText: '还原原始文件', danger: true,
      });
      if (!ok) return;
      try {
        const r = await withActivity('perf-frame-restore', '正在还原原始 dbghelp.dll…', () => rpc('frame_generation_restore'));
        toast(r.message || (r.ok ? '已还原原始 dbghelp.dll' : '还原失败'), r.ok ? 'ok' : 'err');
        await refreshPerformanceTools();
      } catch (e) { showErr(e); }
    };
    $('btnApplyOptimization').onclick = async () => {
      const ok = await modal({
        title: '应用防爆内存与流式纹理优化',
        text: '将自动修改并备份以下 3 个游戏文件：\n\n• launcher\\Launcher.exe.config\n  追加 --lua-heap-mb-size 2048\n• bundle\\application_settings\\settings_common.ini\n  调整 feedback_streamer_settings 与 texture_streamer_settings 参数\n• bundle\\application_settings\\win32_settings.ini\n  fullscreen = true；streaming_texture_pool_size = 1024\n\n请先关闭游戏。游戏更新或验证完整性后修改会恢复默认，需要重新应用。',
        okText: '备份并应用',
      });
      if (!ok) return;
      try {
        const r = await withActivity('perf-opt-apply', '正在应用性能优化…', () => rpc('performance_optimization_apply'));
        toast(r.message || (r.ok ? '性能优化已应用' : '应用失败'), r.ok ? 'ok' : 'err');
        await refreshPerformanceTools();
      } catch (e) { showErr(e); }
    };
    $('btnRestoreOptimization').onclick = async () => {
      const ok = await modal({
        title: '还原原始配置',
        text: '将使用应用性能优化前自动备份的原始文件还原：\nlauncher\\Launcher.exe.config\nbundle\\application_settings\\settings_common.ini\nbundle\\application_settings\\win32_settings.ini\n\n请先关闭游戏。',
        okText: '还原 3 个原始文件', danger: true,
      });
      if (!ok) return;
      try {
        const r = await withActivity('perf-opt-restore', '正在还原原始配置…', () => rpc('performance_optimization_restore'));
        toast(r.message || (r.ok ? '已还原原始配置' : '还原失败'), r.ok ? 'ok' : 'err');
        await refreshPerformanceTools();
      } catch (e) { showErr(e); }
    };
    $('btnKill').onclick = async () => {
      const ok = await modal({ title: '强制终止游戏', text: '立即结束 Darktide.exe 及其子进程？\n未保存的游戏进度会丢失。', okText: '强制终止', danger: true });
      if (!ok) return;
      try { const r = await rpc('terminate_game'); toast(r.message || '完成', r.ok ? 'ok' : 'err'); await refreshStatusOnly(); }
      catch (e) { showErr(e); }
    };
    $('btnOpenGameFolder').onclick = () => rpc('open_folder', { which: 'game' }).catch(showErr);

    $('btnSaveProfile').onclick = saveProfile;
    $('profileName').addEventListener('keydown', (e) => { if (e.key === 'Enter') saveProfile(); });
    $('btnProfilesRefresh').onclick = loadProfiles;
    /* 模组库功能暂时停用：
    $('btnLibraryRefresh').onclick = loadLibrary;
    $('btnLibrarySync').onclick = async () => {
      const btn = $('btnLibrarySync'); btn.disabled = true;
      try {
        const r = await rpc('my_mods_sync');
        if (!r.ok) throw new Error(r.error || '同步失败');
        toast(r.message || '已同步到管理器库', r.skipped && r.skipped.length ? 'err' : 'ok');
        await refreshAll(false); await loadLibrary();
      } catch (e) { showErr(e); }
      finally { btn.disabled = false; }
    };
    */

    $('btnCreateBackup').onclick = async () => {
      try { const r = await withActivity('backup-create', '正在创建备份…', () => rpc('create_backup')); toast(`已创建备份：${r.backup.id}`, 'ok'); await loadBackups(); }
      catch (e) { showErr(e); }
    };
    $('btnBackupsRefresh').onclick = loadBackups;

    $('logFilters').querySelectorAll('button').forEach((b) => b.addEventListener('click', () => {
      state.logLevel = b.dataset.level;
      $('logFilters').querySelectorAll('button').forEach((x) => x.classList.toggle('active', x === b));
      renderLogs();
    }));
    $('logSearch').addEventListener('input', (e) => { state.logQuery = e.target.value; renderLogs(); });
    $('btnLogsRefresh').onclick = loadLogs;
    $('btnExportDiag').onclick = async () => {
      const btn = $('btnExportDiag'); btn.disabled = true;
      try {
        const r = await withActivity('diag-export', '正在导出诊断包…', () => rpc('export_diagnostics'));
        if (!r.ok) throw new Error(r.error || '导出失败');
        toastAction(`诊断包已导出：${r.name || ''}`, '打开所在文件夹', async () => {
          const rr = await rpc('reveal_file', { path: r.path });
          if (!rr || !rr.ok) throw new Error((rr && rr.error) || '打开所在文件夹失败');
        }, 'ok', 12000);
      }
      catch (e) { showErr(e); }
      finally { btn.disabled = false; }
    };

    $('btnDetectDir').onclick = detectGameDir;
    $('btnPickDir').onclick = chooseGameDir;
    $('gameDirInput').addEventListener('keydown', async (e) => {
      if (e.key !== 'Enter') return;
      try { const r = await rpc('set_game_dir', { path: e.target.value.trim() }); if (!r.ok) { toast('目录无效：需包含 bundle 或 Mods', 'err'); return; } toast('游戏目录已更新', 'ok'); await refreshAll(false); }
      catch (err) { showErr(err); }
    });
    $('btnInstallDmf').onclick = () => {
      const st = state.status || {}; const dmf = st.dmf || {}; const patch = st.patch || {};
      if (!dmf.installed) return installDmf(false);
      return patchToggle(!patch.patched);
    };
    $('btnOverwriteDmf').onclick = () => uninstallDmf();
    $('btnSimOn').onclick = async () => { try { const r = await rpc('simulate_game', { running: true }); toast(r.ok ? '已开启模拟游戏运行' : (r.error || '失败'), r.ok ? 'ok' : 'err'); await refreshStatusOnly(); } catch (e) { showErr(e); } };
    $('btnSimOff').onclick = async () => { try { const r = await rpc('simulate_game', { running: false }); toast(r.ok ? '已停止模拟' : (r.error || '失败'), r.ok ? 'ok' : 'err'); await refreshStatusOnly(); } catch (e) { showErr(e); } };
    $('btnShaderBuild').onclick = buildShaderCache;
    $('btnOpenData').onclick = () => rpc('open_folder', { which: 'data' }).catch(showErr);
    $('btnOpenLauncherData').onclick = () => rpc('open_folder', { which: 'data' }).catch(showErr);
    $('btnSaveCleanup').onclick = saveCleanupSettings;
    $('btnCleanupBackups').onclick = () => runStorageCleanup('backup');
    $('btnCleanupCache').onclick = () => runStorageCleanup('cache');
    $('btnOpenBackups').onclick = () => rpc('open_folder', { which: 'backups' }).catch(showErr);
    $('btnOpenExports').onclick = () => rpc('open_folder', { which: 'exports' }).catch(showErr);
    $('btnOpenRepo').onclick = () => rpc('open_url', { url: 'https://github.com/ItsDApples/Mourningstar-Launcher' }).catch(showErr);
    $('btnOpenUpstream').onclick = () => rpc('open_url', { url: 'https://github.com/CiJhuiDi/DarktideModManager' }).catch(showErr);
    $('btnOpenBilibili').onclick = () => rpc('open_url', { url: 'https://www.bilibili.com/video/BV1Lq2vzZEuK?t=20.4' }).catch(showErr);
    $('btnOpenQqGroup').onclick = () => rpc('open_url', { url: 'https://qm.qq.com/q/P10KXkKI6K' }).catch(showErr);
    $('btnCheckLauncherUpdate').onclick = () => checkLauncherUpdate(true);
    $('btnLauncherUpdateDownload').onclick = () => startLauncherUpdateDownload();
    $('btnInstallLauncherUpdate').onclick = installLauncherUpdate;
    $('launcherUpdateChannel').onchange = (e) => changeLauncherUpdateChannel(e.target.value);

    // Nexus Mods 搜索 / 下载 / 自动更新
    $('btnNexusLogin').onclick = () => { state.nexusEditKey = true; renderNexusHeader(); const input = $('nexusApiKeyInput'); if (input) input.focus(); };
    $('btnNexusSaveKey').onclick = saveNexusApiKey;
    $('nexusApiKeyInput').addEventListener('keydown', (e) => { if (e.key === 'Enter') saveNexusApiKey(); });
    $('btnNexusGetKey').onclick = () => rpc('open_url', { url: 'https://www.nexusmods.com/settings/api-keys' }).catch(showErr);
    $('btnNexusClearKey').onclick = clearNexusApiKey;
    $('btnNexusSearch').onclick = () => runNexusSearch(true);
    $('nexusSearch').addEventListener('keydown', (e) => { if (e.key === 'Enter') runNexusSearch(true); });
    $('nexusSort').addEventListener('change', () => runNexusSearch(true));
    $('nexusPrev').onclick = () => { state.nexusOffset = Math.max(0, state.nexusOffset - 24); runNexusSearch(false); };
    $('nexusNext').onclick = () => { if (state.nexusOffset + 24 < state.nexusTotal) { state.nexusOffset += 24; runNexusSearch(false); } };
    $('btnNexusAutoToggle').onclick = async () => {
      const ok = await nexusAutoSettingsDialog();
      if (ok) toast('自动更新设置已保存', 'ok');
    };
    $('nexusExcludeAdult').addEventListener('change', async () => { await saveNexusExcludeAdult(); if (state.view === 'nexus' && state.nexusLoaded) runNexusSearch(true); });
    $('btnCheckModUpdates').onclick = () => checkInstalledModUpdates(true);
  }

  async function init() {
    let savedTheme = 'mystic';
    try { savedTheme = localStorage.getItem(UI_THEME_KEY) || 'mystic'; } catch { /* 忽略 */ }
    applyUiTheme(savedTheme, false);
    let savedDevMode = false;
    try { savedDevMode = localStorage.getItem(DEV_MODE_KEY) === '1'; } catch { /* 忽略 */ }
    applyDeveloperMode(savedDevMode, false);
    let savedIconColor = 'theme';
    try { savedIconColor = localStorage.getItem(ICON_COLOR_KEY) || 'theme'; } catch { /* 忽略 */ }
    applyIconColor(savedIconColor, false);
    bindEvents();
    let attempts = 0;
    while (attempts < 25) {
      try {
        const p = await rpc('ping');
        $('aboutVersion').textContent = `v${p.version} · ${p.name}`;
        break;
      } catch (e) {
        attempts++;
        if (attempts >= 25) { toast('无法连接 C# 后端：' + (e && e.message ? e.message : e), 'err'); return; }
        await new Promise((r) => setTimeout(r, 400));
      }
    }
    await refreshAll(false);
    if (state.status && state.status.gameDirValid) {
      const d = state.deps;
      if (d && d.total > 0) {
        toast(`启动自动依赖检查：${d.errors || 0} 个错误 · ${d.warnings || 0} 个警告`, d.errors > 0 ? 'err' : 'ok');
        showDependencyReminderModal('启动自动依赖检查');
      } else toast('启动自动依赖检查通过：依赖与加载顺序正常', 'ok');
    }
    setInterval(refreshStatusOnly, 5000);
    nexusAutoTick(true);
    setTimeout(() => checkLauncherUpdate(false), 2200);
    setInterval(() => checkLauncherUpdate(false), 6 * 60 * 60 * 1000);
    storageAutoCleanupTick();
    setInterval(storageAutoCleanupTick, 60 * 60 * 1000);
  }

  init();
})();
