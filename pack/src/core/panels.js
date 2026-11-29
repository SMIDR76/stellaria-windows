import * as zebar from '../../vendor/zebar.mjs';
import { currentMonitorName, cursorPosition, hideOnFullscreen, layout, primaryMonitorName, tauriInvoke } from './monitor.js';
import { keys, store } from './store.js';
import { actions } from './helper.js';

const lazyPanels = new Set(['dashboard', 'utilities', 'popout']);
const pendingWindow = 5000;
const spawnedAt = new Map();
let packManifest = null;

const panelKey = (name, monitor, kind) => `stellaria:panel:${name}:${monitor}:${kind}`;

export function answerPanelPings(name, monitor) {
  store.watch(panelKey(name, monitor, 'ping'), ping => {
    if (ping?.id) store.set(panelKey(name, monitor, 'pong'), ping.id);
  }, 100);
}

export function pendingRequest(key) {
  const request = store.get(key);
  return request?.open && Date.now() - request.at < pendingWindow ? request : null;
}

async function presetFor(name) {
  packManifest ??= fetch(new URL('../../zpack.json', import.meta.url)).then(response => response.json());
  const widget = (await packManifest).widgets.find(candidate => candidate.name === name);
  const placement = { ...widget.presets[0] };
  delete placement.name;
  return placement;
}

async function ensurePanel(name, monitor) {
  if (!lazyPanels.has(name) || !monitor || monitor === await primaryMonitorName()) return;
  const id = `${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
  store.set(panelKey(name, monitor, 'ping'), { id, at: Date.now() });
  for (let waited = 0; waited < 300; waited += 25) {
    await new Promise(resolve => setTimeout(resolve, 25));
    if (store.get(panelKey(name, monitor, 'pong')) === id) return;
  }
  const key = `${name}:${monitor}`;
  if (Date.now() - (spawnedAt.get(key) ?? 0) < 10000) return;
  spawnedAt.set(key, Date.now());
  await zebar.startWidget(name, { ...(await presetFor(name)), monitorSelection: { type: 'name', match: monitor } });
}

function ensureInBackground(name, monitor) {
  ensurePanel(name, monitor).catch(error => console.error(`[stellaria] Loading ${name}`, error));
}

export function letClicksThrough() {
  return zebar.currentWidget().tauriWindow.setIgnoreCursorEvents(true).catch(error => console.error('[stellaria] Click-through', error));
}

export function drawerKey(name, monitor) {
  return `stellaria:${name}:${monitor}`;
}

export function requestDrawer(name, monitor, open, trigger = 'hover') {
  store.set(drawerKey(name, monitor), { open, trigger, at: Date.now() });
  if (open) ensureInBackground(name, monitor);
}

export function requestPopout(monitor, request) {
  store.set(keys.popout(monitor), request);
  if (request.open) ensureInBackground('popout', monitor);
}

export async function edgeDrawer(name, { panel, side, autoCloseMs = 1600, onOpen, onClose }) {
  const monitorName = await currentMonitorName();
  const widgetWindow = zebar.currentWidget().tauriWindow;
  const key = drawerKey(name, monitorName);
  const state = { open: false, trigger: null, lastInside: 0, entered: false, openedAt: 0, closeTimer: null, suppressed: false };

  const inside = cursor => {
    const rect = panel.getBoundingClientRect();
    const x = window.screenX;
    const y = window.screenY;
    const r = layout.rounding;
    if (side === 'right') {
      return cursor.x >= x + rect.left - r && cursor.x <= x + window.innerWidth + 1 &&
        cursor.y >= y + rect.top - r && cursor.y <= y + rect.bottom + r;
    }
    if (side === 'bottom') {
      return cursor.y >= y + rect.top - r && cursor.y <= y + window.innerHeight + 1 &&
        cursor.x >= x + rect.left - r && cursor.x <= x + rect.right + r;
    }
    return cursor.x >= x + rect.left - r && cursor.x <= x + rect.right + r &&
      cursor.y >= y + rect.top - r && cursor.y <= y + rect.bottom + r;
  };

  const hide = () => {
    if (!state.open) return;
    state.open = false;
    if (state.holdsEscape) {
      state.holdsEscape = false;
      actions.holdEscape(`${name}:${monitorName}`, false);
    }
    document.body.classList.remove('open');
    document.body.classList.add('closing');
    onClose?.();
    store.set(key, { open: false, trigger: state.trigger, at: Date.now() });
    state.closeTimer = setTimeout(() => {
      document.body.classList.remove('closing');
      widgetWindow.setIgnoreCursorEvents(true).catch(() => {});
    }, 380);
  };

  const watch = async () => {
    while (state.open) {
      try {
        const cursor = await cursorPosition();
        if (!state.open) break;
        const now = Date.now();
        if (inside(cursor)) {
          state.lastInside = now;
          state.entered = true;
        } else if (state.trigger === 'hover' || (state.entered && state.trigger !== 'pinned')) {
          if (now - state.lastInside > 150) hide();
        } else if (state.trigger !== 'pinned' && now - state.openedAt > autoCloseMs) {
          hide();
        }
      } catch (error) {
        console.error(`[stellaria] ${name}: cursor unavailable`, error);
      }
      await new Promise(resolve => setTimeout(resolve, 50));
    }
  };

  const show = async (trigger, refresh = false) => {
    clearTimeout(state.closeTimer);
    state.trigger = state.open && state.trigger === 'hover' && trigger !== 'hover' ? 'hover' : trigger;
    state.openedAt = Date.now();
    state.lastInside = Date.now();
    if (state.open) {
      if (refresh) onOpen?.(trigger);
      return;
    }
    state.open = true;
    state.entered = false;
    if (state.trigger === 'pinned') {
      state.holdsEscape = true;
      actions.holdEscape(`${name}:${monitorName}`, true);
    }
    onOpen?.(trigger);
    document.body.classList.remove('closing');
    requestAnimationFrame(() => document.body.classList.add('open'));
    await widgetWindow.setIgnoreCursorEvents(false);
    if (!state.open) {
      await letClicksThrough();
      return;
    }
    watch();
  };

  hideOnFullscreen(value => {
    state.suppressed = value;
    if (value) hide();
  });

  await widgetWindow.setIgnoreCursorEvents(true);
  answerPanelPings(name, monitorName);
  const pending = pendingRequest(key);
  if (!pending) store.set(key, { open: false, at: Date.now() });
  store.watch(key, request => {
    if (request?.open && !state.suppressed) show(request.trigger ?? 'hover');
    else if (request && !request.open && request.trigger === 'pinned') hide();
  }, 60);
  if (pending && !state.suppressed) show(pending.trigger ?? 'hover');

  return {
    monitor: monitorName,
    isOpen: () => state.open,
    isSuppressed: () => state.suppressed,
    show: trigger => (state.suppressed ? null : show(trigger, true)),
    hide,
  };
}

export function closeKeyboardPanels() {
  for (const key of Object.keys(localStorage)) {
    if (!key.startsWith('stellaria:dashboard:') && !key.startsWith('stellaria:utilities:')) continue;
    const value = store.get(key);
    if (!value?.open || value.trigger === 'hover') continue;
    store.set(key, { open: false, trigger: value.trigger, at: Date.now() });
  }
}

export function toggleDrawer(name, monitor) {
  const current = store.get(drawerKey(name, monitor));
  requestDrawer(name, monitor, !current?.open, 'pinned');
}

export function requestDashboard(monitor, open, trigger = 'click') {
  store.set(keys.dashboard(monitor), { open, trigger, at: Date.now() });
  if (open) ensureInBackground('dashboard', monitor);
}

export function dashboardState(monitor) {
  return store.get(keys.dashboard(monitor), { open: false, trigger: 'click', at: 0 });
}

export function toggleDashboard(monitor) {
  const state = dashboardState(monitor);
  requestDashboard(monitor, !(state.open && state.trigger === 'click'), 'click');
}

const popupPlacements = {
  launcher: { anchor: 'bottom_center', offsetX: '19px', offsetY: '0px', width: '740px', height: '640px' },
  session: { anchor: 'center_right', offsetX: '0px', offsetY: '0px', width: '170px', height: '590px' },
  settings: { anchor: 'center', offsetX: '19px', offsetY: '0px', width: '1060px', height: '780px' },
};

const residentTimeout = 1500;
const requestLifetime = 5000;
const spawnShowWindow = 8000;
const spawnGuard = 20000;
const focusGrace = 1000;
const focusTimeout = 2500;
const popupStarts = new Map();
const onDemandPopups = new Set(['session', 'settings']);

async function askResident(name, monitor) {
  const id = `${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
  store.set(keys.popupRequest(name), { id, monitor: monitor ?? 'primary', at: Date.now() });
  const deadline = Date.now() + residentTimeout;
  while (Date.now() < deadline) {
    await new Promise(resolve => setTimeout(resolve, 25));
    if (store.get(keys.popupAck(name)) === id) return true;
  }
  return store.get(keys.popupAck(name)) === id;
}

async function placePopup(name, monitorName) {
  const placement = popupPlacements[name];
  const monitors = await tauriInvoke('plugin:window|available_monitors');
  const monitor = monitors.find(candidate => candidate.name === monitorName);
  if (!placement || !monitor) return;
  const scale = monitor.scaleFactor || 1;
  const width = parseFloat(placement.width) * scale;
  const height = parseFloat(placement.height) * scale;
  const offsetX = parseFloat(placement.offsetX) * scale;
  const { x, y } = monitor.position;
  const { width: screenWidth, height: screenHeight } = monitor.size;
  const positions = {
    bottom_center: [x + (screenWidth - width) / 2 + offsetX, y + screenHeight - height],
    center_right: [x + screenWidth - width, y + (screenHeight - height) / 2],
    center: [x + (screenWidth - width) / 2 + offsetX, y + (screenHeight - height) / 2],
  };
  const [left, top] = positions[placement.anchor] ?? positions.center;
  await tauriInvoke('plugin:window|set_position', { value: { Physical: { x: Math.round(left), y: Math.round(top) } } });
}

function startPopup(name, monitor) {
  if (!popupStarts.has(name)) {
    popupStarts.set(name, launchPopup(name, monitor).finally(() => popupStarts.delete(name)));
  }
  return popupStarts.get(name);
}

async function launchPopup(name, monitor) {
  if (!onDemandPopups.has(name) && await askResident(name, monitor)) return;
  if (Date.now() - (store.get(keys.popupSpawn(name), null)?.at ?? 0) < spawnGuard) return;
  store.set(keys.popupSpawn(name), { monitor: monitor ?? 'primary', at: Date.now() });
  if (!monitor) {
    await zebar.startWidgetPreset(name, 'default');
    return;
  }
  await zebar.startWidget(name, {
    ...popupPlacements[name],
    monitorSelection: { type: 'name', match: monitor },
    dockToEdge: { enabled: false, edge: null, windowMargin: '0px' },
  });
}

export async function openLauncher(query = '', monitor) {
  store.set(keys.launcherQuery, { query, at: Date.now() });
  if (isPopupOpen('launcher')) return;
  await startPopup('launcher', monitor);
}

export function isPopupOpen(name) {
  return store.get(keys.popupState(name), false) === true;
}

export function dismissPopup(name) {
  store.set(keys.popupDismiss(name), Date.now());
  store.set(keys.popupState(name), false);
}

export async function toggleLauncher(monitor) {
  if (popupStarts.has('launcher')) return;
  if (isPopupOpen('launcher')) {
    dismissPopup('launcher');
    return;
  }
  if (Date.now() - store.get(keys.popupClosed('launcher'), 0) < 400) return;
  await openLauncher('', monitor);
}

export async function togglePopup(name, monitor) {
  if (popupStarts.has(name)) return;
  if (isPopupOpen(name)) {
    dismissPopup(name);
    return;
  }
  if (Date.now() - store.get(keys.popupClosed(name), 0) < 400) return;
  await startPopup(name, monitor);
}

export function setupPopup(name, { panel, onOpen } = {}) {
  const widget = zebar.currentWidget();
  const window_ = widget.tauriWindow;
  const loadedAt = Date.now();
  const instance = `${loadedAt}-${Math.random().toString(36).slice(2, 10)}`;
  const spawn = store.get(keys.popupSpawn(name), null);
  const spawned = Boolean(spawn && loadedAt - spawn.at < spawnShowWindow);
  const onDemand = onDemandPopups.has(name);
  if (spawn) store.set(keys.popupSpawn(name), null);
  let monitorName = null;
  let open = false;
  let retired = false;
  let openedAt = 0;
  let hideTimer = 0;
  let focusTimer = 0;
  let unfocused = 0;

  const located = currentMonitorName().then(monitor => {
    monitorName = monitor;
  });

  const conceal = async () => {
    for (let attempt = 0; attempt < 5 && !open; attempt += 1) {
      await window_.hide().catch(() => {});
      const visible = await window_.isVisible().catch(() => false);
      if (!visible) return;
      await new Promise(resolve => setTimeout(resolve, 300));
    }
  };

  const ownsPopup = () => (store.get(keys.popupOwner(name), null)?.id ?? instance) === instance;

  const retire = () => {
    if (retired) return;
    retired = true;
    open = false;
    clearTimeout(hideTimer);
    clearInterval(focusTimer);
    conceal();
    Promise.resolve(widget.close()).catch(error => console.error(`[stellaria] ${name}`, error));
  };

  const checkOwner = () => {
    if (ownsPopup()) return;
    setTimeout(() => {
      if (!ownsPopup()) retire();
    }, 250);
  };

  const close = (until = null) => {
    if (!open || retired) return;
    open = false;
    clearInterval(focusTimer);
    store.set(keys.popupState(name), false);
    store.set(keys.popupClosed(name), Date.now());
    document.body.classList.remove('open');
    document.body.classList.add('closing');
    clearTimeout(hideTimer);
    hideTimer = setTimeout(async () => {
      if (open) return;
      await Promise.resolve(until).catch(() => {});
      if (open) return;
      document.body.classList.remove('closing');
      if (onDemand) retire();
      else conceal();
    }, 380);
  };

  const watchFocus = () => {
    clearInterval(focusTimer);
    unfocused = 0;
    focusTimer = setInterval(async () => {
      const focused = (await window_.isFocused().catch(() => true)) && document.hasFocus();
      if (!open) return;
      unfocused = focused ? 0 : unfocused + 1;
      if (unfocused < 2) return;
      if (Date.now() - openedAt < focusTimeout) window_.setFocus().catch(() => {});
      else close();
    }, 500);
  };

  const show = async () => {
    if (retired) return;
    clearTimeout(hideTimer);
    openedAt = Date.now();
    if (open) {
      window_.setFocus().catch(() => {});
      onOpen?.();
      return;
    }
    open = true;
    store.set(keys.popupState(name), true);
    document.body.classList.remove('closing');
    watchFocus();
    await window_.show().catch(() => {});
    if (!open) {
      conceal();
      return;
    }
    await window_.setFocus().catch(() => {});
    requestAnimationFrame(() => requestAnimationFrame(() => {
      if (!open) return;
      document.body.classList.add('open');
      onOpen?.();
    }));
  };

  store.set(keys.popupOwner(name), { id: instance, at: loadedAt });
  store.watch(keys.popupOwner(name), checkOwner, 150);
  setTimeout(checkOwner, 1000);

  let placedOn = null;
  store.watch(keys.popupRequest(name), async request => {
    if (retired || !request || request.at <= loadedAt || Date.now() - request.at > requestLifetime) return;
    if (!ownsPopup()) {
      checkOwner();
      return;
    }
    store.set(keys.popupAck(name), request.id);
    await located;
    const target = request.monitor === 'primary' ? (await primaryMonitorName().catch(() => '')) || monitorName : request.monitor;
    if (target !== placedOn) {
      await placePopup(name, target).catch(error => console.error(`[stellaria] Placing ${name}`, error));
      placedOn = target;
    }
    if (store.get(keys.popupDismiss(name), 0) > request.at) return;
    show();
  }, 150);
  located.then(() => { placedOn = monitorName; });

  store.watch(keys.popupDismiss(name), value => {
    if (value < openedAt) return;
    if (open) close();
    else conceal();
  }, 150);

  window_.onFocusChanged(({ payload: focused }) => {
    if (focused || !open) return;
    if (Date.now() - openedAt < focusGrace) {
      window_.setFocus().catch(() => {});
      return;
    }
    close();
  });

  const dismissHere = () => {
    if (open) close();
    else if (!document.body.classList.contains('closing')) conceal();
  };

  window.addEventListener('keydown', event => {
    if (event.key !== 'Escape') return;
    event.preventDefault();
    dismissHere();
  });

  document.addEventListener('mousedown', event => {
    if (panel && !panel.contains(event.target)) dismissHere();
  });

  if (spawned) document.fonts.ready.then(show);
  else if (onDemand) retire();
  else {
    store.set(keys.popupState(name), false);
    conceal();
  }

  return { close, show };
}
