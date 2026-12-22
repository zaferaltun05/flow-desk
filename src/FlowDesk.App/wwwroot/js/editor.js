import { button, call, check, dialog, fieldLabel, guard, h, icon, iconButton, labelled, on, s, say, select, state, t, toast } from './core.js';
import { stepLine } from './views.js';

const W = 196, H = 62, GRID = 10;
const def = type => state.app.catalog.find(d => d.type === type);
const nid = () => crypto.randomUUID().replaceAll('-', '').slice(0, 12);

/** Where a connection leaves a node, relative to its corner. */
function portAt(type, port) {
  if (port === 'error') return [W - 24, H];
  if (port === 'body') return [30, H];
  if (port === 'true') return [W, 20];
  if (port === 'false') return [W, H - 18];
  return [W, H / 2];
}

export async function editorView(id, go) {
  let flow = await call('flows.get', { id });
  let others = (await call('flows.list')).map(f => [f.id, f.name]);
  let selected = new Set();
  let problems = [];
  let run = null; // { state: running | paused, mode }
  const undo = [], redo = [];
  let settled = JSON.stringify(flow);
  let view = { x: 0, y: 0, k: 1 };
  let saveTimer = 0, saving = Promise.resolve();
  const flowName = x => others.find(o => o[0] === x)?.[1] ?? x;
  const node = x => flow.nodes.find(n => n.id === x);

  // ---- saving and undo ---------------------------------------------------------------------------

  const saveNow = () => {
    clearTimeout(saveTimer);
    saveTimer = 0;
    if (run) return saving;
    // One save after the other, so that an older state never wins.
    saving = saving.then(guard(async () => {
      const r = await call('flows.save', { workflow: flow });
      problems = r.problems;
      if (r.triggerOff) { flow.trigger.enabled = false; toast(t('ui.triggerSwitchedOff'), true); drawInspector(); }
      saveState.textContent = t('ui.saved');
      drawProblems();
      markProblems();
    }));
    return saving;
  };
  /** Call after every change. */
  function changed({ redraw = true, inspector = false } = {}) {
    const now = JSON.stringify(flow);
    if (now === settled) return;
    undo.push(settled);
    if (undo.length > 200) undo.shift();
    redo.length = 0;
    settled = now;
    if (redraw) drawSheet();
    if (inspector) drawInspector();
    drawBar();
    saveState.textContent = t('ui.saving');
    clearTimeout(saveTimer);
    saveTimer = setTimeout(saveNow, 400);
  }
  function travel(from, to) {
    if (!from.length || run) return;
    to.push(settled);
    settled = from.pop();
    flow = JSON.parse(settled);
    selected = new Set([...selected].filter(node));
    drawAll();
    saveNow();
  }

  // ---- sheet ---------------------------------------------------------------------------------------

  const edges = s('svg', { class: 'edges', 'aria-hidden': 'true' });
  const nodes = h('div', { class: 'nodes' });
  const world = h('div', { class: 'world' }, edges, nodes);
  const block = h('dl', { class: 'title-block' });
  const sheet = h('section', { class: 'sheet', 'aria-label': t('ui.sheet') }, world, block,
    h('div', { class: 'zoom' }, iconButton('minus', t('ui.zoomOut'), () => zoom(1 / 1.2)), iconButton('plus', t('ui.zoomIn'), () => zoom(1.2)), iconButton('fit', t('ui.fit'), fit)));

  const place = () => {
    world.style.transform = `translate(${view.x}px,${view.y}px) scale(${view.k})`;
    sheet.style.backgroundPosition = `${view.x}px ${view.y}px`;
    sheet.style.backgroundSize = `${100 * view.k}px ${100 * view.k}px, ${100 * view.k}px ${100 * view.k}px, ${20 * view.k}px ${20 * view.k}px, ${20 * view.k}px ${20 * view.k}px`;
  };
  function zoom(factor, cx = sheet.clientWidth / 2, cy = sheet.clientHeight / 2) {
    const k = Math.min(2, Math.max(0.25, view.k * factor));
    view = { k, x: cx - (cx - view.x) * k / view.k, y: cy - (cy - view.y) * k / view.k };
    place();
  }
  function fit() {
    const xs = flow.nodes.map(n => n.x), ys = flow.nodes.map(n => n.y);
    const x = Math.min(...xs), y = Math.min(...ys), w = Math.max(...xs) + W - x, hh = Math.max(...ys) + H - y;
    const k = Math.min(1, Math.max(0.25, Math.min((sheet.clientWidth - 80) / w, (sheet.clientHeight - 150) / hh)));
    view = { k, x: Math.max(40, (sheet.clientWidth - w * k) / 2) - x * k, y: Math.max(40, (sheet.clientHeight - 70 - hh * k) / 2) - y * k };
    place();
  }
  const toWorld = e => { const r = sheet.getBoundingClientRect(); return [(e.clientX - r.left - view.x) / view.k, (e.clientY - r.top - view.y) / view.k]; };

  function curve([x1, y1], [x2, y2], down) {
    const d = Math.max(40, Math.abs(x2 - x1) / 2);
    return down ? `M${x1} ${y1}C${x1} ${y1 + 60} ${x2 - d} ${y2} ${x2} ${y2}` : `M${x1} ${y1}C${x1 + d} ${y1} ${x2 - d} ${y2} ${x2} ${y2}`;
  }
  function edgePath(e) {
    const a = node(e.from), b = node(e.to);
    if (!a || !b) return null;
    const [px, py] = portAt(a.type, e.port);
    return curve([a.x + px, a.y + py], [b.x, b.y + H / 2], e.port === 'body' || e.port === 'error');
  }
  function drawEdges() {
    edges.replaceChildren(...flow.edges.map(e => {
      const d = edgePath(e);
      return d ? s('path', { d, class: `edge ${e.port}`, 'data-from': e.from, 'data-to': e.to }) : '';
    }));
  }

  function summary(n) {
    if (n.type === 'start') return flow.trigger.kind === 'none' ? t('ui.by.manual') : t(`ui.trigger.${flow.trigger.kind}`);
    if (n.type.startsWith('script.')) return n.props.code?.split('\n').find(x => x.trim()) ?? '';
    return say({ key: `do.${n.type}`, args: n.props }, flowName);
  }

  function drawSheet() {
    const focused = document.activeElement?.closest?.('.node')?.dataset.id;
    nodes.replaceChildren(...flow.nodes.map(n => {
      const d = def(n.type);
      const el = h('div', { class: `node ${d.family}${selected.has(n.id) ? ' selected' : ''}${n.breakpoint ? ' breakpoint' : ''}`, 'data-id': n.id, tabIndex: 0, role: 'button', 'aria-pressed': String(selected.has(n.id)), 'aria-label': `${t(`node.${n.type}`)}. ${summary(n)}`, onfocus: () => { if (!selected.has(n.id)) pick(n.id, false); } },
        h('span', { class: 'symbol' }, icon(n.type === 'start' ? 'run' : d.family)),
        h('span', { class: 'node-text' }, h('strong', {}, t(`node.${n.type}`)), h('span', { title: summary(n) }, summary(n))),
        ...d.ports.map(p => { const [x, y] = portAt(n.type, p); const dot = h('span', { class: `port ${p}`, 'data-port': p, title: t(`port.${p}`) }); dot.style.left = `${x}px`; dot.style.top = `${y}px`; return dot; }));
      el.style.transform = `translate(${n.x}px,${n.y}px)`;
      return el;
    }));
    drawEdges();
    markProblems();
    drawBlock();
    if (focused) nodeEl(focused)?.focus({ preventScroll: true });
  }
  const nodeEl = x => nodes.querySelector(`[data-id="${CSS.escape(x)}"]`);
  function markProblems() {
    for (const el of nodes.children) {
      const own = problems.filter(p => p.nodeId === el.dataset.id);
      el.classList.toggle('has-problem', own.some(p => !p.warning));
      el.classList.toggle('has-warning', own.length > 0 && own.every(p => p.warning));
    }
  }
  function drawBlock() {
    const label = run ? t(`ui.status.${run.state}`) : lastStatus ? t(`ui.status.${lastStatus}`) : t('ui.block.ready');
    block.replaceChildren(...[['flow', flow.name], ['steps', flow.nodes.length - 1], ['state', label]].map(([k, v]) => h('div', {}, h('dt', {}, t(`ui.block.${k}`)), h('dd', {}, v))));
  }
  let lastStatus = null;

  function pick(x, add) {
    if (!add) selected.clear();
    if (x) { if (add && selected.has(x)) selected.delete(x); else selected.add(x); }
    for (const el of nodes.children) { const on = selected.has(el.dataset.id); el.classList.toggle('selected', on); el.setAttribute('aria-pressed', String(on)); }
    drawInspector();
  }

  // Focusing a step outside the view makes the browser scroll the sheet; turn that into a normal pan.
  sheet.addEventListener('scroll', () => { if (!sheet.scrollLeft && !sheet.scrollTop) return; view.x -= sheet.scrollLeft; view.y -= sheet.scrollTop; sheet.scrollTo(0, 0); place(); });
  sheet.addEventListener('wheel', e => { e.preventDefault(); const r = sheet.getBoundingClientRect(); zoom(Math.exp(-e.deltaY / 500), e.clientX - r.left, e.clientY - r.top); }, { passive: false });
  sheet.addEventListener('pointerdown', e => {
    if (e.target.closest('.zoom')) return;
    const el = e.target.closest('.node');
    const port = e.target.dataset?.port;
    if (e.button > 1) return;
    const [sx, sy] = toWorld(e);
    if (port && !run) {
      e.preventDefault();
      const from = node(el.dataset.id), [px, py] = portAt(from.type, port), start = [from.x + px, from.y + py];
      const ghost = s('path', { class: 'edge ghost' });
      edges.append(ghost);
      const hit = ev => document.elementsFromPoint(ev.clientX, ev.clientY).map(x => x.closest?.('.node')).find(x => x && x !== el && x.dataset.id !== start.id);
      drag(e, ev => { ghost.setAttribute('d', curve(start, toWorld(ev), port === 'body' || port === 'error')); nodes.querySelectorAll('.drop').forEach(x => x.classList.remove('drop')); hit(ev)?.classList.add('drop'); }, ev => {
        ghost.remove();
        nodes.querySelectorAll('.drop').forEach(x => x.classList.remove('drop'));
        connect(from.id, port, hit(ev)?.dataset.id ?? '');
        changed({ inspector: true });
      });
      return;
    }
    if (el && e.button === 0) {
      const own = el.dataset.id;
      const add = e.ctrlKey || e.shiftKey;
      if (add || !selected.has(own)) pick(own, add);
      if (run) return;
      const start = new Map([...selected].map(x => [x, [node(x).x, node(x).y]]));
      drag(e, ev => {
        const [x, y] = toWorld(ev);
        for (const [k, [ox, oy]] of start) {
          const n = node(k);
          n.x = Math.round((ox + x - sx) / GRID) * GRID;
          n.y = Math.round((oy + y - sy) / GRID) * GRID;
          nodeEl(k).style.transform = `translate(${n.x}px,${n.y}px)`;
        }
        moveEdges(start);
      }, () => changed({ redraw: false }));
      return;
    }
    const from = { ...view }, cx = e.clientX, cy = e.clientY;
    let moved = false;
    drag(e, ev => { moved ||= Math.hypot(ev.clientX - cx, ev.clientY - cy) > 3; view.x = from.x + ev.clientX - cx; view.y = from.y + ev.clientY - cy; place(); }, () => { if (!moved) pick(null, false); });
  });
  /** Updates only the lines that touch moved nodes. */
  function moveEdges(ids) {
    flow.edges.forEach((e, i) => { if (ids.has(e.from) || ids.has(e.to)) edges.children[i]?.setAttribute('d', edgePath(e)); });
  }
  function drag(e, move, end) {
    sheet.setPointerCapture(e.pointerId);
    const finish = ev => { sheet.removeEventListener('pointermove', move); sheet.removeEventListener('pointerup', finish); sheet.removeEventListener('pointercancel', finish); end(ev); };
    sheet.addEventListener('pointermove', move);
    sheet.addEventListener('pointerup', finish);
    sheet.addEventListener('pointercancel', finish);
  }

  // ---- editing ---------------------------------------------------------------------------------------

  function connect(from, port, to) {
    flow.edges = flow.edges.filter(e => !(e.from === from && e.port === port));
    if (to && node(to).type !== 'start') flow.edges.push({ from, port, to });
  }
  function add(type, at) {
    if (run) return;
    const d = def(type);
    // Without a selection the new step continues the last one, so a new workflow grows from its start.
    const after = at || selected.size > 1 ? null : node([...selected][0]) ?? flow.nodes[flow.nodes.length - 1];
    const base = after ?? flow.nodes[flow.nodes.length - 1];
    const free = after && def(after.type).ports.find(p => p !== 'error' && !flow.edges.some(e => e.from === after.id && e.port === p));
    const n = { id: nid(), type, x: at?.[0] ?? base.x + (free === 'body' ? 60 : W + 60), y: at?.[1] ?? base.y + (free === 'body' ? 120 : 0), props: Object.fromEntries(d.fields.map(f => [f.key, f.default])), retries: 0, retryDelaySeconds: 2, timeoutSeconds: 60, breakpoint: false };
    n.x = Math.round(n.x / GRID) * GRID;
    n.y = Math.round(n.y / GRID) * GRID;
    while (flow.nodes.some(o => Math.abs(o.x - n.x) < W && Math.abs(o.y - n.y) < H)) n.y += H + 30;
    flow.nodes.push(n);
    if (free) connect(after.id, free, n.id);
    selected = new Set([n.id]);
    changed({ inspector: true });
    const el = nodeEl(n.id), r = el.getBoundingClientRect(), b = sheet.getBoundingClientRect();
    if (r.right > b.right || r.bottom > b.bottom - 60 || r.left < b.left || r.top < b.top) { view.x += b.left + b.width / 2 - (r.left + r.width / 2); view.y += b.top + b.height / 2 - (r.top + r.height / 2); place(); }
    el.focus({ preventScroll: true });
  }
  function remove() {
    const gone = new Set([...selected].filter(x => node(x).type !== 'start'));
    if (!gone.size || run) return;
    flow.nodes = flow.nodes.filter(n => !gone.has(n.id));
    flow.edges = flow.edges.filter(e => !gone.has(e.from) && !gone.has(e.to));
    selected.clear();
    changed({ inspector: true });
  }
  function duplicate() {
    if (run) return;
    const ids = new Map();
    for (const x of selected) {
      const n = node(x);
      if (n.type === 'start') continue;
      const c = structuredClone(n);
      c.id = nid(); c.x += 30; c.y += H + 30;
      ids.set(x, c.id);
      flow.nodes.push(c);
    }
    for (const e of [...flow.edges]) if (ids.has(e.from) && ids.has(e.to)) flow.edges.push({ from: ids.get(e.from), port: e.port, to: ids.get(e.to) });
    if (ids.size) { selected = new Set(ids.values()); changed({ inspector: true }); }
  }

  const onKey = e => {
    if (document.querySelector('dialog[open]')) return;
    const typing = e.target.matches?.('input,textarea,select');
    const ctrl = e.ctrlKey && !e.altKey;
    const k = e.key.toLowerCase();
    if (e.key === 'F5') start('run'); else if (e.key === 'F6') start('dry'); else if (e.key === 'F10') step();
    else if (ctrl && k === 's') saveNow();
    else if (typing) return;
    else if (ctrl && k === 'z') travel(undo, redo); else if (ctrl && k === 'y') travel(redo, undo); else if (ctrl && k === 'd') duplicate();
    else if (e.key === 'Delete') remove();
    else if (e.key === 'Enter' && e.target.closest?.('.node')) inspector.querySelector('input,select,textarea,button')?.focus();
    else if (k === 'c' && !ctrl && e.target.closest?.('.node')) inspector.querySelector('.connections select')?.focus();
    else if (e.key.startsWith('Arrow') && e.target.closest?.('.node') && !run) {
      const [dx, dy] = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[e.key];
      for (const x of selected) { node(x).x += dx * GRID; node(x).y += dy * GRID; }
      changed();
    } else return;
    e.preventDefault();
  };
  document.addEventListener('keydown', onKey);

  // ---- palette -------------------------------------------------------------------------------------------

  const paletteList = h('div', { class: 'palette-list' });
  function drawPalette(filter = '') {
    const q = filter.toLocaleLowerCase(state.language);
    const groups = Object.groupBy(state.app.catalog.filter(d => d.type !== 'start' && t(`node.${d.type}`).toLocaleLowerCase(state.language).includes(q)), d => d.family);
    paletteList.replaceChildren(...Object.entries(groups).map(([family, list]) => h('section', { class: family }, h('h3', {}, t(`family.${family}`)), list.map(d =>
      h('button', { type: 'button', draggable: true, onclick: () => add(d.type), ondragstart: e => e.dataTransfer.setData('text/plain', d.type) }, icon(d.family), h('span', {}, t(`node.${d.type}`)))))));
    if (!paletteList.children.length) paletteList.append(h('p', { class: 'muted' }, t('ui.noMatch')));
  }
  sheet.addEventListener('dragover', e => e.preventDefault());
  sheet.addEventListener('drop', e => { e.preventDefault(); const type = e.dataTransfer.getData('text/plain'); if (def(type) && type !== 'start') { const [x, y] = toWorld(e); add(type, [x - W / 2, y - H / 2]); } });
  const palette = h('aside', { class: 'palette', 'aria-label': t('ui.palette') }, h('input', { type: 'search', placeholder: t('ui.search'), 'aria-label': t('ui.search'), oninput: e => drawPalette(e.target.value) }), paletteList);

  // ---- inspector -------------------------------------------------------------------------------------------

  const inspector = h('aside', { class: 'inspector', 'aria-label': t('ui.inspector') });
  const names = () => {
    const list = new Set(flow.variables.map(v => v.name));
    for (const n of flow.nodes) for (const f of def(n.type).fields) if (f.kind === 'variable' && n.props[f.key]) list.add(n.props[f.key]);
    for (const n of flow.nodes) if (n.type === 'file.list' && n.props.into) list.add(`${n.props.into}_count`);
    for (const n of flow.nodes) if (n.type === 'http.request' && n.props.into) list.add(`${n.props.into}_status`);
    if (flow.nodes.some(n => def(n.type).family === 'file' || n.type === 'http.download')) list.add('lastPath');
    if (flow.trigger.kind === 'file') list.add('triggerFile');
    return [...list, ...state.app.builtIns].filter(Boolean);
  };

  function inserter(input, apply) {
    const options = [['', t('ui.insertVar')]];
    for (const n of names()) options.push([`{{${n}}}`, n]);
    const file = names().find(n => ['file', 'triggerFile'].includes(n));
    if (file) for (const f of ['name', 'stem', 'ext', 'folder']) options.push([`{{${file}|${f}}}`, `${file}: ${t(`filter.${f}`)}`]);
    const box = select('', options, v => {
      if (!v) return;
      input.setRangeText(v, input.selectionStart ?? input.value.length, input.selectionEnd ?? input.value.length, 'end');
      apply(input.value);
      box.value = '';
      input.focus();
    }, { class: 'inserter', 'aria-label': t('ui.insertVar') });
    return box;
  }

  function fieldEditor(n, f) {
    const label = fieldLabel(n.type, f.key);
    const set = value => { n.props[f.key] = value; changed(); };
    const value = n.props[f.key] ?? '';
    if (f.kind === 'bool') return check(label, value === 'true', v => set(String(v)));
    if (f.kind === 'choice') return labelled(label, select(value, f.options.map(o => [o, t(`option.${o}`)]), set));
    if (f.kind === 'workflow') return labelled(label, select(value, [['', t('ui.none')], ...others.map(([x, name]) => [x, x === flow.id ? `${name} (${t('ui.selfRefers')})` : name])], set));
    const area = f.kind === 'code' || f.kind === 'multiline';
    const input = h(area ? 'textarea' : 'input', { value, spellcheck: 'false', class: f.kind === 'code' ? 'code' : null, rows: area ? (f.kind === 'code' ? '10' : '3') : null, type: area ? null : 'text', onchange: e => set(e.target.value) });
    if (f.kind === 'variable') return labelled(label, input);
    if (f.kind === 'code') return labelled(label, input, h('p', { class: 'muted' }, t(`hint.${n.type}`)));
    const row = h('div', { class: 'with-button' }, input);
    if (f.kind === 'file' || f.kind === 'folder') row.append(button(t('ui.browse'), guard(async () => { const p = await call(f.kind === 'folder' ? 'pick.folder' : 'pick.file'); if (p) { input.value = p; set(p); } })));
    return labelled(label, row, inserter(input, set));
  }

  function number(value, min, max, apply) {
    return h('input', { type: 'number', value: String(value), min: String(min), max: String(max), step: 'any', onchange: e => { const v = Number(e.target.value); if (Number.isFinite(v) && v >= min && v <= max) { apply(v); changed(); } else e.target.value = String(value); } });
  }

  function drawInspector() {
    const scroll = inspector.scrollTop;
    const one = selected.size === 1 ? node([...selected][0]) : null;
    const locked = h('fieldset', { disabled: !!run }, one && one.type !== 'start' ? nodeForm(one) : flowForm());
    inspector.replaceChildren(h('h2', {}, one && one.type !== 'start' ? t(`node.${one.type}`) : t('ui.flowSettings')), locked);
    inspector.scrollTop = scroll;
  }

  function nodeForm(n) {
    const d = def(n.type);
    const targets = flow.nodes.filter(o => o.type !== 'start' && (o.id !== n.id));
    return [
      ...d.fields.map(f => fieldEditor(n, f)),
      n.type === 'http.request' ? h('p', { class: 'muted' }, t('hint.http.request')) : null,
      n.type === 'input.click' || n.type === 'input.move' ? button(t('ui.pickPoint'), guard(async () => { toast(t('ui.pickPointWait')); const p = await call('pick.point'); n.props.x = String(p.x); n.props.y = String(p.y); changed({ inspector: true }); }), { symbol: 'target' }) : null,
      connections(n, d, targets),
      h('details', { open: n.retries > 0 || n.breakpoint }, h('summary', {}, t('ui.reliability')),
        n.type.startsWith('logic.') ? null : [labelled(t('ui.retries'), number(n.retries, 0, 20, v => { n.retries = Math.round(v); })), labelled(t('ui.retryDelay'), number(n.retryDelaySeconds, 0, 3600, v => { n.retryDelaySeconds = v; })), labelled(t('ui.timeout'), number(n.timeoutSeconds, 1, 86400, v => { n.timeoutSeconds = Math.round(v); }))],
        check(t('ui.breakpoint'), n.breakpoint, v => { n.breakpoint = v; changed(); })),
      h('div', { class: 'actions' }, button(t('ui.duplicateStep'), duplicate, { symbol: 'copy' }), button(t('ui.delete'), remove, { symbol: 'trash', kind: 'danger' })),
    ].filter(Boolean);
  }
  const connections = (n, d, targets) => h('section', { class: 'connections' }, h('h3', {}, t('ui.connections')), d.ports.map(p =>
    labelled(t(`port.${p}`), select(flow.edges.find(e => e.from === n.id && e.port === p)?.to ?? '', [['', t('ui.notConnected')], ...targets.map(o => [o.id, `${flow.nodes.indexOf(o)}. ${t(`node.${o.type}`)}`])], v => { connect(n.id, p, v); changed(); }))));

  function flowForm() {
    const g = flow.trigger;
    const first = flow.nodes.find(n => n.type === 'start');
    const text = (value, apply) => h('input', { type: 'text', value, onchange: e => { apply(e.target.value.trim()); changed({ inspector: true }); } });
    const trigger = {
      none: () => [], interval: () => [labelled(t('ui.trigger.minutes'), number(g.minutes, 1, 10080, v => { g.minutes = Math.round(v); }))],
      daily: () => [time()], weekly: () => [time(), h('div', { class: 'days', role: 'group', 'aria-label': t('ui.trigger.days') }, [1, 2, 3, 4, 5, 6, 0].map(i => {
        const key = ['sunday', 'monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday'][i];
        return check(new Date(2024, 0, 7 + i).toLocaleDateString(state.language, { weekday: 'short' }), g.days.includes(key), v => { g.days = v ? [...g.days, key] : g.days.filter(x => x !== key); changed(); });
      }))],
      file: () => [labelled(t('ui.trigger.folder'), h('div', { class: 'with-button' }, text(g.folder, v => { g.folder = v; }), button(t('ui.browse'), guard(async () => { const p = await call('pick.folder'); if (p) { g.folder = p; changed({ inspector: true }); } })))),
        labelled(t('ui.trigger.pattern'), text(g.pattern, v => { g.pattern = v; })), labelled(t('ui.trigger.settle'), number(g.settleSeconds, 1, 3600, v => { g.settleSeconds = Math.round(v); })), h('p', { class: 'muted' }, t('ui.trigger.fileHint'))],
    };
    const time = () => labelled(t('ui.trigger.time'), h('input', { type: 'time', value: g.time, onchange: e => { if (e.target.value) { g.time = e.target.value; changed(); } } }));
    return [
      labelled(t('ui.name'), h('input', { type: 'text', value: flow.name, maxLength: 100, onchange: e => { flow.name = e.target.value.trim() || flow.name; e.target.value = flow.name; changed(); } })),
      labelled(t('ui.description'), h('textarea', { rows: '2', value: flow.description, maxLength: 2000, onchange: e => { flow.description = e.target.value; changed(); } })),
      h('section', {}, h('h3', {}, t('ui.variables')), flow.variables.map((v, i) => h('div', { class: 'variable' },
        h('input', { type: 'text', value: v.name, 'aria-label': t('ui.variableName'), spellcheck: 'false', onchange: e => { flow.variables[i] = { ...v, name: e.target.value.trim() }; changed({ inspector: true }); } }),
        h('input', { type: 'text', value: v.value, 'aria-label': t('ui.variableValue'), spellcheck: 'false', onchange: e => { flow.variables[i] = { ...v, value: e.target.value }; changed({ inspector: true }); } }),
        iconButton('close', t('ui.remove'), () => { flow.variables.splice(i, 1); changed({ inspector: true }); }))),
        button(t('ui.addVariable'), () => { let i = 1; while (flow.variables.some(v => v.name === `v${i}`)) i++; flow.variables.push({ name: `v${i}`, value: '' }); changed({ inspector: true }); }, { symbol: 'plus' })),
      h('section', {}, h('h3', {}, t('ui.trigger')), labelled(t('ui.trigger'), select(g.kind, ['none', 'interval', 'daily', 'weekly', 'file'].map(k => [k, t(`ui.trigger.${k}`)]), v => { g.kind = v; if (v === 'none') g.enabled = false; if (v === 'file' && !flow.variables.some(x => x.name === 'triggerFile')) flow.variables.push({ name: 'triggerFile', value: '' }); changed({ inspector: true }); })),
        trigger[g.kind](), g.kind !== 'none' && [check(t('ui.trigger.enabled'), g.enabled, async v => { g.enabled = v; changed(); await saveNow(); if (v && g.enabled) await approveOnly(); }), h('p', { class: 'muted' }, t('ui.trigger.appHint'))]),
      connections(first, def('start'), flow.nodes.filter(n => n.type !== 'start')),
      h('details', {}, h('summary', {}, t('ui.limits')), labelled(t('ui.maxSteps'), number(flow.limits.maxSteps, 1, 1000000, v => { flow.limits.maxSteps = Math.round(v); })), labelled(t('ui.maxMinutes'), number(flow.limits.maxMinutes, 1, 1440, v => { flow.limits.maxMinutes = Math.round(v); })), check(t('ui.keepOutput'), flow.keepOutput, v => { flow.keepOutput = v; changed(); })),
      button(t('ui.export'), guard(async () => { await saveNow(); const p = await call('file.export', { id }); if (p) toast(t('ui.exported', { path: p })); })),
    ];
  }

  // ---- running ---------------------------------------------------------------------------------------------

  const preview = x => x.props.code || (x.type === 'file.write' && x.props.text) || (x.type === 'http.request' && [x.props.headers, x.props.body].filter(Boolean).join('\n\n'));
  const approvalList = a => h('div', {}, h('p', {}, t('ui.approve.text')), h('ol', { class: 'approve-list' }, a.steps.map(x => h('li', {},
    h('span', {}, x.workflow !== flow.name && h('small', {}, `${x.workflow}: `), say({ key: `do.${x.type}`, args: x.props }, flowName)),
    preview(x) && h('pre', {}, preview(x))))));

  async function approveOnly() {
    const a = (await call('flows.save', { workflow: flow })).approval;
    if (!a) return;
    if (await dialog(t('ui.approve.title'), approvalList(a), [[t('ui.cancel'), null], [t('ui.approve.only'), true, 'primary']])) await call('run.approve', { id, hash: a.hash });
  }

  const start = guard(async (mode, single = false) => {
    if (run) return;
    document.activeElement?.blur?.(); // commits a field that is still being edited
    await saveNow();
    let r = await call('run.start', { id, mode, step: single });
    if (r.approval) {
      const answer = await dialog(t('ui.approve.title'), approvalList(r.approval), [[t('ui.cancel'), null], [t('ui.approve.dry'), 'dry'], [t('ui.approve.yes'), 'yes', 'primary']]);
      if (!answer) return;
      if (answer === 'dry') { mode = 'dry'; r = await call('run.start', { id, mode, step: single }); }
      else { await call('run.approve', { id, hash: r.approval.hash }); r = await call('run.start', { id, mode, step: single }); }
    }
    if (r.problems) { problems = r.problems; showTab('problems'); markProblems(); }
  });
  const control = action => guard(() => call('run.control', { id, action }))();
  const step = () => run?.state === 'paused' ? control('step') : run ? null : start('run', true);

  const saveState = h('span', { class: 'save-state', role: 'status' }, t('ui.saved'));
  const bar = h('div', { class: 'toolbar', role: 'toolbar', 'aria-label': t('ui.block.state') });
  function drawBar() {
    const paused = run?.state === 'paused';
    bar.replaceChildren(iconButton('back', t('ui.back'), () => go('flows')), h('h1', {}, flow.name), saveState,
      iconButton('undo', `${t('ui.undo')} (Ctrl+Z)`, () => travel(undo, redo), { disabled: !undo.length || !!run }), iconButton('redo', `${t('ui.redo')} (Ctrl+Y)`, () => travel(redo, undo), { disabled: !redo.length || !!run }), h('span', { class: 'gap' }),
      ...(run ? [paused ? button(t('ui.resume'), () => control('resume'), { symbol: 'run', kind: 'primary' }) : button(t('ui.pause'), () => control('pause'), { symbol: 'pause' }),
        button(t('ui.step'), step, { symbol: 'step', disabled: !paused, title: 'F10' }), button(t('ui.stop'), () => control('stop'), { symbol: 'stop', kind: 'danger', title: 'Ctrl+Alt+F12' })]
        : [button(t('ui.step'), step, { symbol: 'step', title: `${t('ui.stepHint')} (F10)` }), button(t('ui.dry'), () => start('dry'), { symbol: 'dry', title: `${t('ui.dryHint')} (F6)` }), button(t('ui.run'), () => start('run'), { symbol: 'run', kind: 'primary', title: 'F5' })]));
  }

  const log = h('ol', { class: 'steps' });
  const values = h('div', {});
  const problemList = h('ul', { class: 'problem-list' });
  const panels = { steps: log, variables: values, problems: problemList };
  const tabs = h('div', { class: 'tabs', role: 'tablist' });
  const consoleBody = h('div', { class: 'console-body', role: 'tabpanel', tabIndex: 0 });
  let tab = 'steps';
  function showTab(name) {
    tab = name;
    tabs.replaceChildren(...Object.keys(panels).map(k => h('button', { type: 'button', role: 'tab', 'aria-selected': String(k === tab), onclick: () => showTab(k) }, t(`ui.tab.${k}`), k === 'problems' && problems.length ? h('span', { class: 'count' }, problems.length) : null)));
    consoleBody.replaceChildren(panels[name]);
    if (name === 'steps') consoleBody.scrollTop = consoleBody.scrollHeight;
  }
  function drawProblems() {
    problemList.replaceChildren(...problems.map(p => h('li', {}, h('button', { type: 'button', class: p.warning ? 'warning' : 'failed', onclick: () => { if (p.nodeId && node(p.nodeId)) { pick(p.nodeId, false); nodeEl(p.nodeId).focus(); } else pick(null, false); } }, p.nodeId && node(p.nodeId) ? `${t(`node.${node(p.nodeId).type}`)}: ` : '', say(p.message)))));
    if (!problems.length) problemList.append(h('li', { class: 'muted' }, t('ui.problems.empty')));
    showTab(tab);
  }
  const emptyLog = () => log.replaceChildren(h('li', { class: 'muted' }, t('ui.console.empty')));
  const drawValues = vars => values.replaceChildren(vars && Object.keys(vars).length ? h('table', {}, h('tbody', {}, Object.entries(vars).map(([k, v]) => h('tr', {}, h('th', { scope: 'row' }, k), h('td', {}, v))))) : h('p', { class: 'muted' }, t('ui.variables.empty')));

  const mark = x => { nodes.querySelectorAll('.active').forEach(e => e.classList.remove('active')); if (x) nodeEl(x)?.classList.add('active'); };
  function setRun(next) { run = next; drawBar(); drawBlock(); drawInspector(); sheet.classList.toggle('locked', !!run); }
  const mine = f => e => { if (e.workflow === id) f(e); };
  const off = [
    on('run.started', mine(e => { lastStatus = null; log.replaceChildren(); drawValues(null); nodes.querySelectorAll('.done,.failed').forEach(x => x.classList.remove('done', 'failed')); setRun({ state: 'running', mode: e.mode }); showTab('steps'); })),
    on('run.progress', mine(e => {
      const bottom = consoleBody.scrollHeight - consoleBody.scrollTop - consoleBody.clientHeight < 40;
      log.append(...e.steps.map(x => stepLine(x, flowName)));
      if (e.skipped) log.append(h('li', { class: 'muted' }, t('ui.skipped', { n: e.skipped })));
      while (log.children.length > 1000) log.firstChild.remove();
      for (const x of e.steps) { const el = nodeEl(x.nodeId); el?.classList.toggle('failed', x.status === 'failed'); el?.classList.toggle('done', x.status !== 'failed'); }
      if (e.variables) drawValues(e.variables);
      mark(e.node);
      if (bottom && tab === 'steps') consoleBody.scrollTop = consoleBody.scrollHeight;
    })),
    on('run.paused', mine(e => { setRun({ ...run, state: 'paused' }); mark(e.node); showTab('variables'); })),
    on('run.resumed', mine(() => setRun({ ...run, state: 'running' }))),
    on('run.ended', mine(e => {
      mark(null);
      lastStatus = e.status;
      setRun(null);
      log.append(h('li', { class: `run-end ${e.status}` }, `${t(`ui.mode.${e.mode}`)}: ${t(`ui.status.${e.status}`)}${e.error ? `. ${say(e.error)}` : ''}`));
      showTab('steps');
    })),
  ];

  const drawAll = () => { drawSheet(); drawInspector(); drawBar(); };
  drawPalette();
  emptyLog();
  drawValues(null);
  if ((await call('flows.list')).find(f => f.id === id)?.running) run = { state: 'running' };
  drawAll();
  showTab('steps');
  const el = h('div', { class: 'editor' }, bar, palette, sheet, inspector, h('section', { class: 'console' }, tabs, consoleBody));
  return { el, ready: () => { fit(); saveNow(); }, leave: async () => { document.activeElement?.blur?.(); document.removeEventListener('keydown', onKey); off.forEach(f => f()); if (saveTimer) await saveNow(); } };
}
