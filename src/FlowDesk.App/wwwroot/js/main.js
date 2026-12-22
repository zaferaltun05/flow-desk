import { applyTheme, call, dialog, guard, h, icon, loadLanguage, on, say, state, t, toast } from './core.js';
import { flowsView, historyView, settingsView } from './views.js';
import { editorView } from './editor.js';

const view = document.getElementById('view');
let leave = null;
let current = ['flows'];

const VIEWS = { flows: flowsView, history: historyView, settings: settingsView, edit: editorView };

/** Shows a screen. A screen returns { el, leave }; leave saves and unsubscribes. */
export const go = guard(async (name, arg) => {
  await leave?.();
  leave = null;
  current = [name, arg];
  drawRail(name);
  const shown = await VIEWS[name](arg, go);
  view.className = name;
  view.replaceChildren(shown.el);
  leave = shown.leave;
  shown.ready?.();
});

function drawRail(active) {
  document.getElementById('rail').replaceChildren(
    h('img', { src: 'logo.svg', alt: 'FlowDesk', width: '34', height: '34' }),
    ...['flows', 'history', 'settings'].map(n => h('button', { type: 'button', onclick: () => go(n), 'aria-current': active === n || (n === 'flows' && active === 'edit') ? 'page' : null }, icon(n), h('span', {}, t(`ui.${n}`)))));
}

export async function guide() {
  for (let i = 1; i <= 3; i++) {
    const last = i === 3;
    const answer = await dialog(t(`ui.guide.${i}.title`), h('div', {}, h('p', {}, t(`ui.guide.${i}.text`)), h('p', { class: 'dots', 'aria-label': `${i} / 3` }, `${i} / 3`)), last ? [[t('ui.start'), true, 'primary']] : [[t('ui.close'), null], [t('ui.next'), true, 'primary']]);
    if (!answer) break;
  }
  await call('settings.set', { key: 'guideDone', value: 'true' });
  state.app.settings.guideDone = 'true';
}

async function start() {
  state.app = await call('app.state');
  applyTheme(state.app.settings.theme);
  await loadLanguage(state.app.settings.language);
  matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => applyTheme(state.app.settings.theme));
  on('run.refused', e => toast(`${e.name}: ${say(e.error)}`, true));
  on('run.ended', e => { if (current[0] !== 'edit' || current[1] !== e.workflow) toast(`${e.name}: ${e.error ? say(e.error) : t(`ui.status.${e.status}`)}`, e.status === 'failed'); });
  await go('flows');
  if (state.app.settings.guideDone !== 'true') await guide();
}
start();
