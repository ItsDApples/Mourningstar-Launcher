/* DMM Next · Tauri 2 + C# 前端（原生 JS，无构建步骤） */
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
  const VIEW_META = {
    mods: ['模组', '管理启停与加载顺序'],
    profiles: ['预设', '整套启停 + 顺序快照，一键切换'],
    backups: ['备份', '导入、替换、恢复前自动留档，可随时找回'],
    logs: ['日志', '读取最新控制台日志并标记错误 / 警告'],
    settings: ['设置', '游戏目录、DMF 组件与数据位置'],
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
  };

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
      ]);
      state.status = status;
      state.mods = payload.mods || [];
      state.deps = deps;
      state.enabledOrder = state.mods.filter((m) => m.enabled).sort((a, b) => (a.order || 0) - (b.order || 0)).map((m) => m.name);
      state.savedOrder = [...state.enabledOrder];
      if (state.selected && !state.mods.some((m) => m.name === state.selected)) state.selected = null;
      state.busy = false;
      renderStatus();
      renderMods();
      renderDetail();
      renderDepsBar();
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
    $('btnKill').disabled = !s.gameRunning;
    $('btnKill').title = s.gameRunning ? '强制终止 Darktide.exe 进程树（未保存进度会丢失）' : '游戏未在运行';
    $('aboutVersion').textContent = `v${s.version} · ${s.app || 'DMM Next'}`;
    $('aboutEngine').textContent = s.engine || 'Tauri 2 + C#/.NET 8';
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
      el.innerHTML = `<span class="b-text">未检测到完整的 DMF 组件（缺 ${dmf.missing ? dmf.missing.length : 0} 个文件）——没有它所有 mod 都无法加载。</span>
        <button class="btn accent" id="btnBannerInstall">安装 DMF${dmf.payloadVersion ? ' · ' + esc(dmf.payloadVersion) : ''}</button>`;
      $('btnBannerInstall').onclick = () => installDmf(false);
    } else {
      el.className = 'dmf-banner warn';
      el.innerHTML = `<span class="b-text">DMF 组件已安装但尚未启用 —— 游戏目前不会加载任何 mod。</span>
        <button class="btn accent" id="btnBannerEnable">启用 DMF</button>`;
      $('btnBannerEnable').onclick = () => patchToggle(true);
    }
  }

  function depIssuesFor(name) {
    return ((state.deps && state.deps.issues) || []).filter((i) => i.mod === name);
  }
  function showDepsModal() {
    const d = state.deps;
    if (!d || !d.total) { modal({ title: '依赖与顺序检查', text: '全部启用的模组都通过了依赖与加载顺序检查。', okText: '知道了', cancelText: '关闭' }); return; }
    const lines = [`检查了 ${d.checkedMods || 0} 个已启用模组：${d.errors || 0} 个错误 · ${d.warnings || 0} 个警告`, ''];
    for (const i of d.issues || []) lines.push(`${i.severity === 'error' ? '✖' : '▲'} ${i.message}`);
    modal({ title: '依赖与加载顺序检查', text: lines.join('\n'), okText: '知道了', cancelText: '关闭' });
  }
  function renderDepsBar() {
    const el = $('depsBar'); if (!el) return;
    const d = state.deps;
    if (!d || !d.total || !state.status || !state.status.gameDirValid) { el.className = 'deps-bar hidden'; el.innerHTML = ''; return; }
    el.className = 'deps-bar ' + (d.errors > 0 ? 'err' : '');
    el.innerHTML = `<span class="b-text">${d.errors > 0 ? `✖ 依赖检查发现 ${d.errors} 个错误` : '▲ 依赖检查提示'} · ${d.warnings || 0} 个警告${isDirty() ? '（基于已保存状态，保存后重新检查）' : ''}</span><button class="btn" id="btnShowDeps">查看详情</button>`;
    $('btnShowDeps').onclick = showDepsModal;
  }

  /* ---------------- 模组列表 ---------------- */
  function modByName(name) { return state.mods.find((m) => m.name === name); }

  function rowHtml(m, side, order) {
    const shown = m.displayName || m.name;
    const sub = m.displayName && m.displayName !== m.name ? m.name : '';
    return `<div class="mod-row ${m.missing ? 'missing' : ''} ${state.selected === m.name ? 'selected' : ''}" draggable="true" data-name="${esc(m.name)}" data-side="${side}" title="${esc(shown)}">
      ${side === 'on' ? `<span class="ord">#${order}</span>` : '<span class="drag-dots">⋮⋮</span>'}
      <div class="mod-text">
        <span class="nm">${esc(shown)}</span>
        ${sub ? `<span class="sub">${esc(sub)}</span>` : (m.author && !m.packNote ? `<span class="sub">${esc(m.author)}${m.version ? ' · v' + esc(m.version) : ''}</span>` : '')}
        ${m.packNote ? `<span class="pack-note">${esc(m.packNote)}</span>` : ''}
      </div>
      ${depIssuesFor(m.name).some((i) => i.severity === 'error') ? '<span class="badge">依赖</span>' : depIssuesFor(m.name).length ? '<span class="badge warn">依赖</span>' : ''}
      ${m.missing ? '<span class="badge">缺文件</span>' : ''}
    </div>`;
  }

  function renderMods() {
    const kw = state.search.trim().toLowerCase();
    const match = (m) => !kw || [m.name, m.displayName, m.author, m.note, m.packNote].some((x) => String(x || '').toLowerCase().includes(kw));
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
    if (wasOn || target === 'on') nextQuote();
  }

  function toggleLocal(name) {
    const i = state.enabledOrder.indexOf(name);
    if (i >= 0) state.enabledOrder.splice(i, 1);
    else state.enabledOrder.push(name);
    state.selected = name;
    renderMods(); renderDetail();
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
    pane.innerHTML = `
      <div class="detail-head">
        <h3>${esc(m.displayName || m.name)}</h3>
        ${m.displayName && m.displayName !== m.name ? `<div class="dn">${esc(m.name)}</div>` : ''}
        <div class="detail-tags">
          <span class="tag ${on ? 'on' : 'off'}">${on ? '已启用 · 加载 #' + (idx + 1) : '未启用'}</span>
          ${m.missing ? '<span class="tag err">文件夹缺失</span>' : ''}
          ${m.note ? `<span class="tag">备注：${esc(m.note)}</span>` : ''}
          ${depIssues.map((i) => `<span class="tag ${i.severity === 'error' ? 'err' : ''}" title="${esc(i.message)}">${esc(i.kind === 'missing' ? '缺依赖' : i.kind === 'inactive' ? '依赖未启用' : i.kind === 'cycle' ? '循环依赖' : '加载顺序')}</span>`).join('')}
        </div>
      </div>
      <div class="kv"><span class="k">版本</span><span class="v">${m.version ? 'v' + esc(m.version) : '未标注'}</span></div>
      <div class="kv"><span class="k">作者</span><span class="v">${m.author ? esc(m.author) : '未知'}</span></div>
      <div class="kv"><span class="k">目录</span><span class="v mono">mods\\${esc(m.name)}</span></div>
      ${deps.length ? `<div class="kv"><span class="k">依赖</span><span class="v">${esc(deps.join('、'))}</span></div>` : ''}
      ${m.packNote ? `<div class="kv"><span class="k">整合包注释</span><span class="v">${esc(m.packNote)}</span></div>` : ''}
      <div class="detail-sec">
        <label for="noteInput">我的备注（回车保存）</label>
        <input id="noteInput" class="detail-note" type="text" maxlength="80" placeholder="点击写一条备注…" value="${esc(m.note || '')}">
      </div>
      <div class="detail-sec">
        <label>原始描述</label>
        <div class="detail-desc">${esc(m.description || '（无描述）')}</div>
      </div>
      <div class="detail-actions">
        <button class="btn small" id="btnToggleDetail">${on ? '停用此模组' : '启用此模组'}</button>
        <button class="btn small" id="btnOpenModsFolder">打开 mods 目录</button>
      </div>`;
    $('btnToggleDetail').onclick = () => toggleLocal(m.name);
    $('btnOpenModsFolder').onclick = () => rpc('open_folder', { which: 'mods' }).catch(showErr);
    const noteInput = $('noteInput');
    noteInput.addEventListener('keydown', (e) => { if (e.key === 'Enter') noteInput.blur(); });
    noteInput.addEventListener('change', async () => {
      const val = noteInput.value.trim();
      if (val === (m.note || '')) return;
      try {
        const r = await rpc('set_note', { name: m.name, note: val });
        if (r && r.ok) { m.note = val; toast(val ? '备注已保存' : '备注已清空', 'ok'); renderMods(); }
      } catch (e) { showErr(e); noteInput.value = m.note || ''; }
    });
  }

  function showErr(e) { toast('操作失败：' + (e && e.message ? e.message : e), 'err'); }

  async function saveOrder() {
    if (!isDirty() || state.busy) return;
    state.busy = true; updateDirtyUi();
    try {
      const r = await rpc('set_order', { mods: state.enabledOrder });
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
          const r = await rpc('apply_profile', { name: p.name });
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
        try { const r = await rpc('restore_backup', { id }); if (!r.ok) throw new Error(r.error || '恢复失败'); toast('备份已恢复', 'ok'); await refreshAll(false); await loadBackups(); }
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
    if (topMods.length) chips.push(`<span class="analysis-chip err">MOD 错误排行：${topMods.map((m) => `${esc(m.mod)} ×${m.count}`).join(' · ')}</span>`);
    else chips.push('<span class="analysis-chip">未发现指向具体 MOD 的报错</span>');
    if ((a.crashBlocks || []).length) chips.push(`<span class="analysis-chip err" title="${esc((a.crashBlocks[0].text || '').slice(0, 600))}">异常 / 崩溃块 ${a.crashBlocks.length}</span>`);
    if (a.engineSwallowed) chips.push(`<span class="analysis-chip warn" title="疑似被 mod 主动吞掉的引擎错误行">疑似被吞错误 ${a.engineSwallowed}</span>`);
    host.innerHTML = chips.join('');
  }

  /* ---------------- 设置 / DMF ---------------- */
  function renderSettings() {
    const s = state.status; if (!s) return;
    const input = $('gameDirInput');
    if (document.activeElement !== input) input.value = s.gameDir || '';
    renderDmfSettingsOnly();
    loadShaderStatus();
    $('simState').textContent = s.simulatedGameRunning ? '当前：模拟运行中' : '';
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
      const r = await rpc('shader_build', { timeoutSeconds: 180 });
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
      ['mod 加载', patch.patched ? '<span class="ok-text">✓ 已启用（数据库已打补丁）</span>' : '<span class="warn-text">— 未启用</span>', true],
      ['内置组件版本', esc(dmf.payloadVersion || (dmf.payloadAvailable ? '已内置' : '未找到 dmf_payload')), true],
      ['数据目录', esc(s.dataDir), true],
    ];
    host.innerHTML = rows.map(([k, v]) => `<div><span class="k">${esc(k)}</span><span class="v">${v}</span></div>`).join('');
    const sim = $('simState'); if (sim) sim.textContent = s.simulatedGameRunning ? '当前：模拟运行中' : '';
  }

  async function installDmf(force) {
    const ok = await modal({ title: force ? '覆盖安装 DMF' : '安装 DMF 组件', text: force ? '用内置组件覆盖游戏目录里的 DMF，旧文件会先备份到备份目录。继续？' : '把内置 DMF 组件释放到游戏目录并启用 mod 加载；被替换的同名文件先备份。继续？', okText: force ? '覆盖安装' : '安装' });
    if (!ok) return;
    try { const r = await rpc('install_dmf', { force }); toast(r.message || (r.ok ? '完成' : r.error || '失败'), r.ok ? 'ok' : 'err'); await refreshAll(false); }
    catch (e) { showErr(e); }
  }
  async function patchToggle(enable) {
    if (!enable) {
      const ok = await modal({ title: '停用 mod 系统', text: '将还原 bundle 数据库并重命名自动装载插件，游戏回到未装 mod 的原版状态。组件文件保留，可随时点「安装 / 启用 DMF」重新启用。继续？', okText: '停用', danger: true });
      if (!ok) return;
    }
    try { const r = await rpc('patch_toggle', { enable }); toast(r.ok ? (r.output || (enable ? 'DMF 已启用' : 'DMF 已停用')) : (r.error || '操作失败'), r.ok ? 'ok' : 'err'); await refreshAll(false); }
    catch (e) { showErr(e); }
  }
  async function chooseGameDir() {
    try {
      const r = await rpc('pick_folder');
      if (!r.ok) return;
      const set = await rpc('set_game_dir', { path: r.path });
      if (!set.ok) { toast('该目录不包含 bundle 或 mods，无法作为游戏目录', 'err'); return; }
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
    const mode = await chooseDialog('导入模组 / 整合包', '选择整合包的处理方式（单 mod 压缩包会直接导入，不受此项影响）：', [
      { value: 'mods_only', label: '仅更新 / 新增（保留现有配置）' },
      { value: 'merge', label: '合并叠加' },
      { value: 'replace', label: '替换导入（旧模组先备份）' },
    ]);
    if (!mode) return;
    let okCount = 0;
    for (const file of files) {
      try {
        toast(`正在导入 ${file.name}…`);
        const buf = await file.arrayBuffer();
        const r = await rpc('import_archive', { fileName: file.name, base64: toBase64(buf), mode });
        if (!r.ok) { toast(`${file.name}：${r.error || '导入失败'}`, 'err'); continue; }
        okCount++; toast(r.message || `${file.name} 已导入`, 'ok');
      } catch (e) { showErr(e); }
    }
    $('importFile').value = '';
    if (okCount) { nextQuote(); await refreshAll(false); }
  }
  async function exportPack(mode) {
    $('exportMenu').classList.add('hidden');
    try { const r = await rpc('export_pack', { mode }); if (!r.ok) throw new Error(r.error || '导出失败'); toast(r.message || '导出完成', 'ok'); }
    catch (e) { showErr(e); }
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
    else if (view === 'backups') loadBackups();
    else if (view === 'logs') loadLogs();
    else if (view === 'settings') renderSettings();
  }

  function bindEvents() {
    document.querySelectorAll('.nav-btn').forEach((b) => b.addEventListener('click', () => switchView(b.dataset.view)));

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
      const ok = await modal({ title: '重建加载清单', text: '按磁盘现状重建 mod_load_order.txt：\n· 保留仍然存在的模组的启停状态与整合包注释\n· 移除已不存在的幽灵条目与独立说明/空行\n· 不自动启用磁盘上新出现的 mod\n\n原清单会自动备份。继续？', okText: '重建' });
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

    $('btnCreateBackup').onclick = async () => {
      try { const r = await rpc('create_backup'); toast(`已创建备份：${r.backup.id}`, 'ok'); await loadBackups(); }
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
      try { const r = await rpc('export_diagnostics'); if (!r.ok) throw new Error(r.error || '导出失败'); toast(r.message || '诊断包已导出', 'ok'); }
      catch (e) { showErr(e); }
      finally { btn.disabled = false; }
    };

    $('btnDetectDir').onclick = detectGameDir;
    $('btnPickDir').onclick = chooseGameDir;
    $('gameDirInput').addEventListener('keydown', async (e) => {
      if (e.key !== 'Enter') return;
      try { const r = await rpc('set_game_dir', { path: e.target.value.trim() }); if (!r.ok) { toast('目录无效：需包含 bundle 或 mods', 'err'); return; } toast('游戏目录已更新', 'ok'); await refreshAll(false); }
      catch (err) { showErr(err); }
    });
    $('btnInstallDmf').onclick = () => installDmf(false);
    $('btnOverwriteDmf').onclick = () => installDmf(true);
    $('btnDisableDmf').onclick = () => patchToggle(false);
    $('btnSimOn').onclick = async () => { try { const r = await rpc('simulate_game', { running: true }); toast(r.ok ? '已开启模拟游戏运行' : (r.error || '失败'), r.ok ? 'ok' : 'err'); await refreshStatusOnly(); } catch (e) { showErr(e); } };
    $('btnSimOff').onclick = async () => { try { const r = await rpc('simulate_game', { running: false }); toast(r.ok ? '已停止模拟' : (r.error || '失败'), r.ok ? 'ok' : 'err'); await refreshStatusOnly(); } catch (e) { showErr(e); } };
    $('btnShaderBuild').onclick = buildShaderCache;
    $('btnOpenData').onclick = () => rpc('open_folder', { which: 'data' }).catch(showErr);
    $('btnOpenBackups').onclick = () => rpc('open_folder', { which: 'backups' }).catch(showErr);
    $('btnOpenExports').onclick = () => rpc('open_folder', { which: 'exports' }).catch(showErr);
    $('btnOpenRepo').onclick = () => rpc('open_url', { url: 'https://github.com/ItsDApples/DarktideModManager-Tauri' }).catch(showErr);
    $('btnOpenUpstream').onclick = () => rpc('open_url', { url: 'https://github.com/CiJhuiDi/DarktideModManager' }).catch(showErr);
  }

  async function init() {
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
    setInterval(refreshStatusOnly, 5000);
  }

  init();
})();
