import { applyTheme, button, call, check, confirmBox, duration, guard, h, icon, iconButton, labelled, loadLanguage, on, say, select, state, t, toast, when } from './core.js';
import { guide } from './main.js';

const badge = (status, label) => h('span', { class: `badge ${status}` }, label);
const page = (title, actions, ...body) => h('div', { class: 'page' }, h('header', {}, h('h1', {}, title), h('div', { class: 'actions' }, actions)), ...body);

export async function flowsView(_, go) {
  const list = h('div', { class: 'flow-list' });
  const create = guard(async () => go('edit', (await call('flows.create', { name: t('ui.newName') })).id));
  const bring = guard(async () => { const flow = await call('file.import'); if (flow) { toast(t('ui.imported')); go('edit', flow.id); } });

  const draw = guard(async () => {
    const flows = await call('flows.list');
    const focused = document.activeElement?.dataset?.key;
    list.replaceChildren(...flows.map(f => row(f)));
    if (!flows.length) list.append(h('div', { class: 'empty' }, h('h2', {}, t('ui.empty.title')), h('p', {}, t('ui.empty.text'))));
    if (focused) list.querySelector(`[data-key="${CSS.escape(focused)}"]`)?.focus();
  });

  const row = f => h('article', { class: 'flow-row' },
    h('div', { class: 'flow-main' },
      h('button', { class: 'flow-name', type: 'button', 'data-key': f.id, onclick: () => go('edit', f.id) }, f.name),
      h('p', {}, [t('ui.steps', { n: f.steps }), f.nextRun ? t('ui.nextRun', { when: when(f.nextRun) }) : f.trigger.enabled ? t(`ui.trigger.${f.trigger.kind}`) : null, f.lastRun ? t('ui.lastRun', { when: when(f.lastRun.startedAt) }) : t('ui.never')].filter(Boolean).join('  ·  '))),
    f.running ? badge('running', t('ui.status.running')) : f.problems ? badge('failed', t('ui.problems', { n: f.problems })) : f.lastRun ? badge(f.lastRun.status, t(`ui.status.${f.lastRun.status}`)) : null,
    f.trigger.kind !== 'none' && check(t(f.trigger.enabled ? 'ui.triggerOn' : 'ui.triggerOff'), f.trigger.enabled, guard(async enabled => {
      try { if (await call('flows.trigger', { id: f.id, enabled }) && enabled) go('edit', f.id); } finally { draw(); }
    })),
    h('div', { class: 'actions' },
      iconButton('copy', t('ui.duplicate'), guard(async () => { await call('flows.duplicate', { id: f.id, name: t('ui.copyOf', { name: f.name }).slice(0, 100) }); draw(); })),
      iconButton('trash', t('ui.delete'), guard(async () => { if (await confirmBox(t('ui.deleteAsk', { name: f.name }), t('ui.delete'))) { await call('flows.delete', { id: f.id }); draw(); } }), { disabled: f.running })));

  const templates = h('section', { class: 'templates' }, h('h2', {}, t('ui.templates')), h('div', { class: 'template-list' }, state.app.templates.map(n =>
    h('button', { type: 'button', onclick: guard(async () => go('edit', (await call('flows.template', { name: n, language: state.language })).id)) }, icon('plus'), h('span', {}, t(`template.${n}`))))));

  await draw();
  const off = [on('run.started', draw), on('run.ended', draw)];
  return { el: page(t('ui.flows'), [button(t('ui.import'), bring), button(t('ui.new'), create, { kind: 'primary', symbol: 'plus' })], list, templates), leave: () => off.forEach(f => f()) };
}

/** One line of a run, used by the console and by the history. */
export function stepLine(step, flowName) {
  const text = say(step.summary, flowName);
  const detail = step.error ? say(step.error, flowName) : step.output;
  return h('li', { class: `step ${step.status}` },
    h('span', { class: 'step-no' }, step.index), h('span', { class: 'step-state' }, t(`ui.step.${step.status}`)),
    h('div', {}, h('span', {}, text), step.attempt > 1 && h('small', {}, ` ${t('ui.attempt', { n: step.attempt })}`),
      detail && (detail.length > 160 || detail.includes('\n') ? h('details', {}, h('summary', {}, t('ui.output')), h('pre', {}, detail)) : h('div', { class: 'step-detail' }, detail))),
    h('span', { class: 'step-time' }, duration(step.durationMs)));
}

export async function historyView() {
  const detail = h('div', { class: 'run-detail' }, h('p', { class: 'muted' }, t('ui.history.select')));
  const list = h('div', { class: 'run-list' });
  const names = Object.fromEntries((await call('flows.list')).map(f => [f.id, f.name]));
  const show = guard(async (run, el) => {
    list.querySelectorAll('[aria-pressed=true]').forEach(b => b.setAttribute('aria-pressed', 'false'));
    el.setAttribute('aria-pressed', 'true');
    const steps = await call('history.steps', { run: run.id });
    // Unlike h(), replaceChildren writes null and false as words.
    detail.replaceChildren(...[h('h2', {}, run.workflowName), h('p', { class: 'muted' }, `${when(run.startedAt)}  ·  ${duration(run.durationMs)}  ·  ${t('ui.steps', { n: run.steps })}`),
      run.error && h('p', { class: 'error-text' }, say(run.error)), h('ol', { class: 'steps' }, steps.map(x => stepLine(x, id => names[id] ?? id))),
      run.steps > steps.length && h('p', { class: 'muted' }, t('ui.skipped', { n: run.steps - steps.length }))].filter(Boolean));
  });
  const draw = guard(async () => {
    const runs = await call('history.runs');
    list.replaceChildren(...runs.map(r => h('button', { type: 'button', class: 'run-row', 'aria-pressed': 'false', onclick: e => show(r, e.currentTarget) },
      h('strong', {}, r.workflowName), badge(r.status, t(`ui.status.${r.status}`)), h('small', {}, `${when(r.startedAt)}  ·  ${t(`ui.mode.${r.mode}`)}  ·  ${t(`ui.by.${r.trigger}`)}`))));
    if (!runs.length) list.append(h('p', { class: 'muted' }, t('ui.history.empty')));
  });
  await draw();
  const clear = guard(async () => { if (await confirmBox(t('ui.history.clearAsk'), t('ui.history.clear'))) { await call('history.clear'); detail.replaceChildren(); draw(); } });
  const off = on('run.ended', draw);
  return { el: page(t('ui.history'), [button(t('ui.history.clear'), clear)], h('div', { class: 'history-split' }, list, detail)), leave: off };
}

export async function settingsView(_, go) {
  const cfg = state.app.settings;
  const set = (key, after) => guard(async value => {
    cfg[key] = String(value);
    const r = await call('settings.set', { key, value: cfg[key] });
    state.app.pythonFound = r.pythonFound;
    await after?.();
  });
  const python = h('input', { type: 'text', value: cfg.python, spellcheck: 'false', onchange: e => set('python', () => go('settings'))(e.target.value.trim()) });
  return { el: page(t('ui.settings'), [], h('div', { class: 'settings' },
    labelled(t('ui.language'), select(cfg.language, [['auto', t('ui.auto')], ['tr', 'Türkçe'], ['en', 'English']], set('language', async () => { await loadLanguage(cfg.language); go('settings'); }))),
    labelled(t('ui.theme'), select(cfg.theme, [['auto', t('ui.auto')], ['light', t('ui.light')], ['dark', t('ui.dark')]], set('theme', () => applyTheme(cfg.theme)))),
    check(t('ui.closeToTray'), cfg.closeToTray === 'true', set('closeToTray')),
    labelled(t('ui.python'), h('div', { class: 'with-button' }, python, button(t('ui.browse'), guard(async () => { const p = await call('pick.file'); if (p) await set('python', () => go('settings'))(p); }))),
      h('p', { class: 'muted' }, state.app.pythonFound ? t('ui.pythonFound', { path: state.app.pythonFound }) : t('ui.pythonNone'))),
    h('div', { class: 'field' }, h('strong', {}, t('ui.dataFolder')), h('code', {}, state.app.dataFolder)),
    h('p', {}, t('ui.stopKey')), h('p', {}, t('ui.about')), h('p', { class: 'muted' }, t('ui.version', { v: state.app.version })),
    button(t('ui.showGuide'), guide))) };
}
