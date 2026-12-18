// Presentation only: every action is a message to C#, which calls Bridge or serial.
const $ = id => document.getElementById(id);
const post = (type, extra = {}) => chrome.webview.postMessage({ type, ...extra });
let SIM_PORT = 'tcp://127.0.0.1:5180';
let API_BASE = 'http://127.0.0.1:5179';
const RESULT_TEXT = { 204: 'OK', 400: 'Bad request', 409: 'Busy', 503: 'Device not ready' };
const STATE_TEXT = { idle: 'Idle', running: 'Running', ok: 'OK', fail: 'Fail' };
const ACTION_TEXT = {
  status: 'Status', release: 'Release port', attach: 'Attach port', setBridgePort: 'Bridge port',
  serialOpen: 'Connect', serialClose: 'Disconnect', serialSend: 'Serial',
  getPins: 'Pins', setPin: 'Set pin', savePins: 'Save NVS', loadPins: 'Load NVS',
  exportPins: 'Export pins', importPins: 'Import pins',
  resetPins: 'Reset pins', getLight: 'Lights', setLight: 'Set light', saveLight: 'Save lights',
  loadLight: 'Load lights', resetLight: 'Reset lights', testRole: 'Lamp test', readLog: 'Log', flash: 'Flash',
  bridgeHost: 'Bridge',
};
const SERIAL_OUT = {
  getPins: 'pins-out', setPin: 'pins-out', savePins: 'pins-out',
  loadPins: 'pins-out', resetPins: 'pins-out',
  exportPins: 'pins-out', importPins: 'pins-out',
  getLight: 'light-out', setLight: 'light-out', saveLight: 'light-out',
  loadLight: 'light-out', resetLight: 'light-out', testRole: 'test-out',
};
const LIGHT_KEY = 'runstate.light';
const MODE_KEY = 'runstate.deskMode'; // 'hw' | 'sim'
const LOCKED_RGB = '#0000ff';
const DEFAULT_RUN_MS = 800;
const DEFAULT_FAIL_MS = 700;
/** Defaults = full PWM until the user dials down. */
const DEFAULT_RGB_BRIGHTNESS = 100;
const DEFAULT_STATUS_BRIGHTNESS = 100;
let lightMode = 'SEQ';
let middleKind = 'RGB'; // RGB = discrete (blue lock) · STRIP = free colors
let runMs = DEFAULT_RUN_MS;
let failMs = DEFAULT_FAIL_MS;
let rgbBrightness = DEFAULT_RGB_BRIGHTNESS;
let redBrightness = DEFAULT_STATUS_BRIGHTNESS;
let greenBrightness = DEFAULT_STATUS_BRIGHTNESS;
let activeTest = null;
let pinMap = {}; // role → gpio from last GETPINS
// Must match firmware pins.h kAllowedOutputs (+ 0 = unused).
const ALLOWED_GPIOS = [0, 4, 13, 14, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33];
let serialOpen = false;
let serialPort = ''; // last successfully opened port

let mode = null;
let bridgePort = '';
/** Latest bridgeHost status — used so offline is only an error when the service should be up. */
let bridgeMeta = { serviceInstalled: false, serviceRunning: false, processRunning: false, httpUp: false };
/** COM → { description, likelyEsp } from last listPorts (WMI, non-blocking). */
let portCatalog = {};
/** Button currently waiting for a host reply (status / Idle / …). */
let pendingStatusBtn = null;
/** Fast status polls while Start/Stop settle (cleared when idle). */
let bridgeSettleTimer = 0;

/** Immediate click feedback — disable + label until the matching reply arrives. */
function beginBusy(btnOrId, waitingLabel) {
  const btn = typeof btnOrId === 'string' ? $(btnOrId) : btnOrId;
  if (!btn) return false;
  // Already waiting — still block a second click.
  if (btn.classList.contains('is-busy')) return false;
  btn.classList.add('is-busy');
  btn.disabled = true;
  btn.setAttribute('aria-busy', 'true');
  if (waitingLabel) {
    if (!btn.dataset.label) btn.dataset.label = btn.textContent;
    btn.textContent = waitingLabel;
  }
  return true;
}

function endBusy(btnOrId) {
  const btn = typeof btnOrId === 'string' ? $(btnOrId) : btnOrId;
  if (!btn) return;
  btn.classList.remove('is-busy');
  btn.removeAttribute('aria-busy');
  if (btn.dataset.label) {
    btn.textContent = btn.dataset.label;
    delete btn.dataset.label;
  }
  // beginBusy disables — unlock here; health/status handlers re-disable if needed.
  btn.disabled = false;
}

function isBusy(btnOrId) {
  const btn = typeof btnOrId === 'string' ? $(btnOrId) : btnOrId;
  return Boolean(btn?.classList.contains('is-busy'));
}

function bridgeUp(r) {
  return Boolean(r?.httpUp);
}

function bridgeDown(r) {
  return !(r?.httpUp || r?.processRunning || r?.serviceRunning);
}

/** Poll status quickly until Start/Stop leave busy (or timeout). */
function watchBridgeSettle(maxMs = 12000) {
  clearInterval(bridgeSettleTimer);
  const started = Date.now();
  bridgeSettleTimer = setInterval(() => {
    const starting = isBusy('bridge-start');
    const stopping = isBusy('bridge-stop');
    if (!starting && !stopping) {
      clearInterval(bridgeSettleTimer);
      bridgeSettleTimer = 0;
      return;
    }
    if (Date.now() - started > maxMs) {
      clearInterval(bridgeSettleTimer);
      bridgeSettleTimer = 0;
      if (starting) endBusy('bridge-start');
      if (stopping) endBusy('bridge-stop');
      post('bridgeHost', { action: 'status' });
      return;
    }
    post('bridgeHost', { action: 'status' });
  }, 250);
}

function envFromDpr(dpr) {
  const pct = Math.round(((dpr || 1) * 100) / 25) * 25;
  return 'dpi-' + Math.min(300, Math.max(100, pct));
}

function applyDisplayEnv(env) {
  const key = env || 'dpi-100';
  document.documentElement.dataset.dpi = key;
  document.body.classList.toggle('layout-compact', key !== 'dpi-100');
}

applyDisplayEnv(envFromDpr(window.devicePixelRatio));

chrome.webview.addEventListener('message', e => {
  const m = e.data;
  if (m.type === 'display.env') return applyDisplayEnv(m.env);
  if (m.type === 'window.fullscreen.state') return;
  if (m.type === 'health') return showHealth(m);
  if (m.type === 'serialOpen' || m.type === 'serialClose' || m.type === 'serialSend'
      || m.type === 'getPins' || m.type === 'setPin' || m.type === 'savePins'
      || m.type === 'loadPins' || m.type === 'resetPins'
      || m.type === 'exportPins' || m.type === 'importPins'
      || m.type === 'getLight' || m.type === 'setLight' || m.type === 'saveLight'
      || m.type === 'loadLight' || m.type === 'resetLight' || m.type === 'testRole')
    return showSerial(m);
  if (m.type === 'readLog') return showLog(m);
  if (m.type === 'flash') return showFlash(m);
  if (m.type === 'bridgeHost') return showBridgeHost(m);
  if (m.type === 'listPorts') return showPorts(m);
  if (m.type === 'deskPorts') return showDeskPorts(m);
  showResult(m);
});

window.addEventListener('keydown', e => {
  if (e.key !== 'F11') return;
  e.preventDefault();
  post('window.fullscreen.toggle');
});

function showHealth(m) {
  const offline = Boolean(m.error);
  const h = m.health ?? {};
  refreshBridgeChrome(offline);
  document.querySelectorAll('#health dd').forEach(dd => dd.textContent = formatHealth(dd.id.slice(2), h));
  document.querySelectorAll('[data-state]').forEach(b => {
    if (!isBusy(b)) b.disabled = offline;
    b.classList.toggle('is-current', b.dataset.state === h.state);
  });
  if (!isBusy('release')) $('release').disabled = offline || !h.attached;
  if (!isBusy('attach')) $('attach').disabled = offline || h.attached;
  setBoardState(h.state ?? 'idle');
  showConnection(offline, h);
  bridgePort = h.port ?? '';
  // Prefer saved preference; only infer from Bridge when never chosen.
  if (!offline && mode == null)
    mode = loadSavedMode() ?? (bridgePort.startsWith('tcp://') ? 'sim' : 'hw');
  // Never inject Bridge's COM into the Simulator dropdown (mismatch stays in the hint).
  if (bridgePort && portMatchesMode(bridgePort)) ensurePortOption(bridgePort);
  if (bridgePort && portMatchesMode(bridgePort) && !$('port').dataset.touched)
    $('port').value = bridgePort;
  showMode();
}

/** Status bar + pill: error only when the Windows service is installed but not healthy. */
function refreshBridgeChrome(offline) {
  const el = $('bridge-status');
  if (!el) return;

  if (!offline) {
    el.textContent = '';
    el.classList.remove('is-bad', 'is-soft');
    return;
  }

  if (bridgeMeta.serviceInstalled) {
    el.textContent = bridgeMeta.serviceRunning
      ? `Bridge service not responding on ${API_BASE}`
      : 'Bridge service installed but not running';
    el.classList.add('is-bad');
    el.classList.remove('is-soft');
    return;
  }

  // Process mode — not started yet is expected until the user clicks Start.
  el.textContent = 'Bridge not started';
  el.classList.add('is-soft');
  el.classList.remove('is-bad');
}

function portMatchesMode(value) {
  const v = String(value || '');
  if (!v) return false;
  const sim = isSimulatorMode();
  return sim ? v.startsWith('tcp://') : !v.startsWith('tcp://');
}

function ensurePortOption(value) {
  if (!value) return;
  // Simulator: only tcp://. Do not re-inject Bridge's old COM into the list.
  if (!portMatchesMode(value)) return;
  const sel = $('port');
  if ([...sel.options].some(o => o.value === value)) return;
  const opt = document.createElement('option');
  opt.value = value;
  opt.textContent = value.startsWith('tcp://') ? `Simulator (${value})` : value;
  sel.appendChild(opt);
}

/** Mode owns the list: Simulator = only tcp, Hardware = only COM. */
function prunePortsForMode() {
  const sel = $('port');
  if (!sel) return;
  const wantSim = isSimulatorMode();
  [...sel.options].forEach(o => {
    const isTcp = o.value.startsWith('tcp://');
    if (wantSim && !isTcp) o.remove();
    if (!wantSim && isTcp) o.remove();
  });
  if (wantSim) {
    ensurePortOption(SIM_PORT);
    const simOpt = [...sel.options].find(o => o.value === SIM_PORT);
    if (simOpt) simOpt.textContent = `Simulator (${SIM_PORT})`;
    if (!String(sel.value || '').startsWith('tcp://')) sel.value = SIM_PORT;
  } else if (String(sel.value || '').startsWith('tcp://')) {
    const firstEsp = Object.keys(portCatalog).find(p => portCatalog[p]?.likelyEsp);
    const firstCom = Object.keys(portCatalog)[0];
    sel.value = firstEsp || firstCom || '';
  }
}

function showPorts(m) {
  endBusy('refresh-ports');
  if (m.error) return setResult(m.error, true);
  const sel = $('port');
  const keep = sel.value;
  const ports = m.ports ?? [];
  const wantSim = isSimulatorMode();
  portCatalog = {};
  sel.innerHTML = '';
  if (wantSim) {
    const sim = document.createElement('option');
    sim.value = SIM_PORT;
    sim.textContent = `Simulator (${SIM_PORT})`;
    sel.appendChild(sim);
    sel.value = SIM_PORT;
  } else {
    ports.forEach(entry => {
      const info = normalizePortEntry(entry);
      if (!info.port) return;
      portCatalog[info.port] = { description: info.description, likelyEsp: info.likelyEsp };
      const opt = document.createElement('option');
      opt.value = info.port;
      opt.textContent = formatPortLabel(info);
      opt.title = info.description || info.port;
      sel.appendChild(opt);
    });
    if (bridgePort) ensurePortOption(bridgePort);
    if (keep && !String(keep).startsWith('tcp://')) ensurePortOption(keep);
    const prefer = (keep && !String(keep).startsWith('tcp://') ? keep : '')
      || (bridgePort && !bridgePort.startsWith('tcp://') ? bridgePort : '')
      || (Object.keys(portCatalog).find(p => portCatalog[p]?.likelyEsp) ?? Object.keys(portCatalog)[0] ?? '');
    if (prefer && [...sel.options].some(o => o.value === prefer)) sel.value = prefer;
  }
  updateFlashEnabled();
  updateConnectButtons();
}

function normalizePortEntry(entry) {
  if (typeof entry === 'string') return { port: entry, description: '', likelyEsp: false };
  return {
    port: String(entry?.port ?? ''),
    description: String(entry?.description ?? ''),
    likelyEsp: Boolean(entry?.likelyEsp),
  };
}

function formatPortLabel(info) {
  if (!info.likelyEsp) return info.port;
  const short = shortPortHint(info.description);
  return short ? `${info.port} · ${short}` : `${info.port} · ESP-like`;
}

function shortPortHint(description) {
  const u = (description || '').toUpperCase();
  if (u.includes('CP210')) return 'CP210x';
  if (u.includes('CH340') || u.includes('CH910')) return 'CH340';
  if (u.includes('FTDI') || u.includes('FT232')) return 'FTDI';
  if (u.includes('303A') || u.includes('ESPRESSIF') || u.includes('ESP32')) return 'Espressif';
  if (u.includes('USB JTAG')) return 'USB-JTAG';
  return '';
}

function selectedPortIsEspLike() {
  const p = port();
  if (!p || p.startsWith('tcp://')) return false;
  const info = portCatalog[p];
  return Boolean(info?.likelyEsp);
}

function updateFlashEnabled() {
  const btn = $('flash');
  if (!btn) return;
  const wantSim = (mode ?? loadSavedMode() ?? 'hw') === 'sim';
  const p = port();
  const isCom = Boolean(p) && !String(p).startsWith('tcp://');
  const espOk = selectedPortIsEspLike();
  const busy = btn.classList.contains('is-busy');
  const allow = !wantSim && isCom && espOk && !busy;
  btn.disabled = !allow;
  if (wantSim) btn.title = 'Not available in Simulator';
  else if (!isCom) btn.title = 'Pick a COM port with an ESP board';
  else if (!espOk) btn.title = 'No ESP-like USB device on this port — plug in the board and Refresh';
  else btn.title = 'PlatformIO upload';
}

function formatHealth(key, h) {
  const value = h[key];
  if (key === 'state') return STATE_TEXT[value] ?? value ?? '–';
  if (typeof value === 'boolean') return value ? 'Yes' : 'No';
  if (value == null || value === '') return '–';
  if (key === 'firmware') {
    // "RunState/1.0 HW=MVP ID=…" → readable lines in the wide chip
    return String(value)
      .replace(/\s+HW=/g, '\nHW=')
      .replace(/\s+ID=/g, '\nID=');
  }
  return String(value);
}

function connectionState(offline, h) {
  if (offline) {
    if (bridgeMeta.serviceInstalled)
      return ['err', bridgeMeta.serviceRunning ? 'Bridge offline' : 'Service stopped'];
    return ['warn', 'Bridge not started'];
  }
  if (!h.attached) return ['warn', 'Port released'];

  const portIsSim = String(h.port || '').startsWith('tcp://');
  const wantSim = isSimulatorMode();
  // Mode switch before Apply — do not blame a missing ESP.
  if (wantSim !== portIsSim)
    return ['warn', wantSim ? 'Apply Simulator to Bridge' : 'Apply COM to Bridge'];

  if (!h.espConnected) {
    if (wantSim || portIsSim) return ['warn', 'Simulator not ready'];
    return ['warn', 'ESP not connected'];
  }
  return ['ok', wantSim || portIsSim ? 'Simulator connected' : 'Connected'];
}

function showConnection(offline, h) {
  const [level, text] = connectionState(offline, h);
  $('conn').className = 'conn ' + level;
  $('conn').textContent = text;
}

function label(type) { return ACTION_TEXT[type] ?? type; }

function showResult(m) {
  if (m.type === 'attach') endBusy('attach');
  if (m.type === 'release') endBusy('release');
  if (m.type === 'setBridgePort') {
    applyPortPending = false;
    if ($('apply-port')) endBusy('apply-port');
  }
  if (m.type === 'status' && pendingStatusBtn) {
    endBusy(pendingStatusBtn);
    pendingStatusBtn = null;
  }
  if (m.error) return setResult(m.error, true);
  const body = m.body ? JSON.parse(m.body) : {};
  let text = RESULT_TEXT[m.code] ?? `HTTP ${m.code}`;
  if (body.owner) text += ` by ${body.owner}`;
  if (body.reason) text += ` (${body.reason})`;
  setResult(`${label(m.type)}: ${text}`, m.code !== 204);
  post('health');
}

function showSerial(m) {
  const out = $(SERIAL_OUT[m.type] ?? 'serial-out');
  if (m.type === 'serialOpen') endBusy('serial-open');
  if (m.type === 'serialClose') endBusy('serial-close');
  if (m.error) {
    out.textContent = m.error;
    if (m.type === 'serialOpen' || m.type === 'serialClose') updateConnectButtons();
    return setResult(m.error, true);
  }
  if (m.type === 'serialOpen') {
    const ready = m.ready || (m.firmware ? `READY ${m.firmware}` : 'READY');
    const banner = $('ready-banner');
    if (banner) {
      banner.hidden = false;
      banner.textContent = ready;
    }
    out.textContent = `Open ${m.port} OK\n← ${ready}`;
    serialOpen = true;
    serialPort = m.port || port();
    updatePinsEnabled();
    updateConnectButtons();
    setResult(`${label(m.type)}: ${ready}`, false);
    post('getPins'); // fill Role→GPIO map
    return;
  }
  if (m.type === 'serialClose') {
    const banner = $('ready-banner');
    if (banner) {
      banner.hidden = true;
      banner.textContent = 'READY';
    }
    out.textContent = 'Disconnected';
    serialOpen = false;
    serialPort = '';
    applySimLampTest(null);
    updatePinsEnabled();
    updateConnectButtons();
    return setResult(`${label(m.type)}: OK`, false);
  }
  if (m.type === 'exportPins' || m.type === 'importPins') {
    if (m.cancelled) {
      out.textContent = 'Cancelled';
      return setResult(`${label(m.type)}: cancelled`, false);
    }
    out.textContent = m.summary ?? m.path ?? 'OK';
    if (m.type === 'importPins' && m.ok !== false) post('getPins');
    return setResult(`${label(m.type)}: ${m.summary ?? 'OK'}`, m.ok === false);
  }
  const text = m.reply ?? '';
  out.textContent = (m.line ? `→ ${m.line}\n← ${text}` : text);
  if (m.type === 'getLight' && text.startsWith('LIGHT ')) applyLightReply(text);
  if (m.type === 'testRole') {
    syncTestButtonsFromReply(m.line, text);
    if (isSimulatorMode()) applySimLampTest(activeTest);
  }
  if (m.type === 'getPins' && text.startsWith('PINS ')) {
    pinMap = parsePinsReply(text);
    syncGpioFromRole();
  }
  if (m.type === 'setPin' && text.startsWith('ACK')) {
    pinMap[$('pin-role').value] = Number($('pin-gpio').value);
  }
  if ((m.type === 'loadPins' || m.type === 'resetPins') && text.startsWith('ACK')) {
    post('getPins');
  }
  setResult(`${label(m.type)}: ${text}`, text.startsWith('ERR'));
}

function parsePinsReply(text) {
  const map = {};
  for (const part of String(text).trim().split(/\s+/)) {
    const eq = part.indexOf('=');
    if (eq <= 0) continue;
    const key = part.slice(0, eq);
    const val = part.slice(eq + 1);
    if (key === 'FROM' || key === 'PINS') continue;
    const n = Number(val);
    if (Number.isFinite(n)) map[key] = n;
  }
  return map;
}

function gpioOptionLabel(gpio) {
  return gpio === 0 ? 'Not used' : String(gpio);
}

function ensureGpioOption(gpio) {
  const sel = $('pin-gpio');
  if (!sel) return;
  const value = String(gpio);
  if ([...sel.options].some(o => o.value === value)) return;
  const opt = document.createElement('option');
  opt.value = value;
  opt.textContent = ALLOWED_GPIOS.includes(gpio) ? gpioOptionLabel(gpio) : `${gpio} (invalid)`;
  sel.appendChild(opt);
}

function syncGpioFromRole() {
  const role = $('pin-role')?.value;
  if (!role || !(role in pinMap)) return;
  const gpio = Number(pinMap[role]);
  ensureGpioOption(Number.isFinite(gpio) ? gpio : 0);
  $('pin-gpio').value = String(Number.isFinite(gpio) ? gpio : 0);
}

function syncTestButtonsFromReply(line, reply) {
  if (!reply || reply.startsWith('ERR')) return;
  if (!line) return;
  if (line === 'TEST OFF') activeTest = null;
  else if (line.startsWith('TEST ')) activeTest = line.slice(5).trim();
  updateTestButtons();
}

function updateTestButtons() {
  document.querySelectorAll('[data-test]').forEach(b => {
    const role = b.dataset.test;
    b.classList.toggle('is-current', role !== 'OFF' && role === activeTest);
  });
}

function onLampTestClick(role) {
  // Same path as hardware: TEST… over the Desk link (Connect → READY).
  // Simulator uses VirtualFirmware on tcp:// — still needs Connect after Bridge Release.
  if (role === 'OFF') {
    activeTest = null;
    updateTestButtons();
    post('testRole', { role: 'OFF' });
    return;
  }
  if (activeTest === role) {
    activeTest = null;
    updateTestButtons();
    post('testRole', { role: 'OFF' });
    return;
  }
  activeTest = role;
  updateTestButtons();
  post('testRole', { role });
}

/** Mirror lamp-test on the SVG board after a successful TEST (simulator visual only). */
function applySimLampTest(role) {
  const board = $('board');
  if (!board) return;
  syncBoardBrightnessVars();
  ['test-red', 'test-green', 'test-rgb1', 'test-rgb2'].forEach(c => board.classList.remove(c));
  if (!role || role === 'OFF') return;
  board.classList.add('test-' + String(role).toLowerCase());
}

function setBoardState(state) {
  const b = $('board');
  const name = state || 'idle';
  ['state-idle', 'state-ok', 'state-fail', 'state-running'].forEach(c => b.classList.remove(c));
  b.classList.add('state-' + name);
  b.classList.toggle('light-sync', lightMode === 'SYNC');
}

function restartRgbAnim() {
  const b = $('board');
  if (!b.classList.contains('state-running')) return;
  const nodes = b.querySelectorAll('.led-unit.rgb .led-core, .led-unit.rgb .led-glow');
  nodes.forEach(el => { el.style.animation = 'none'; });
  void b.getBoundingClientRect();
  nodes.forEach(el => { el.style.animation = ''; });
}

function isStrip() { return middleKind === 'STRIP'; }

function clampPeriod(ms) {
  const n = Number(ms);
  if (!Number.isFinite(n)) return DEFAULT_RUN_MS;
  return Math.min(5000, Math.max(100, Math.round(n)));
}

function clampBrightness(pct, fallback = DEFAULT_RGB_BRIGHTNESS) {
  const n = Number(pct);
  if (!Number.isFinite(n)) return fallback;
  return Math.min(100, Math.max(5, Math.round(n)));
}

function pctToPwm(pct) {
  return Math.round(255 * (clampBrightness(pct) / 100));
}

function pwmToPct(duty) {
  const n = Number(duty);
  if (!Number.isFinite(n)) return DEFAULT_STATUS_BRIGHTNESS;
  return clampBrightness(Math.round((n / 255) * 100), DEFAULT_STATUS_BRIGHTNESS);
}

function readBrightnessInput() {
  if ($('rgb-brightness')) {
    rgbBrightness = clampBrightness($('rgb-brightness').value);
    $('rgb-brightness').value = String(rgbBrightness);
  }
  if ($('red-brightness')) {
    redBrightness = clampBrightness($('red-brightness').value, DEFAULT_STATUS_BRIGHTNESS);
    $('red-brightness').value = String(redBrightness);
  }
  if ($('green-brightness')) {
    greenBrightness = clampBrightness($('green-brightness').value, DEFAULT_STATUS_BRIGHTNESS);
    $('green-brightness').value = String(greenBrightness);
  }
}

/** Scaled locked blue for discrete RGB (PWM 0–255 on blue channel). */
function lockedBlueByte() {
  return pctToPwm(rgbBrightness);
}

function syncBoardBrightnessVars() {
  const b = $('board');
  if (!b) return;
  b.style.setProperty('--red-bright', String(redBrightness / 100));
  b.style.setProperty('--green-bright', String(greenBrightness / 100));
}

function lockedBlueHex() {
  return '0000' + lockedBlueByte().toString(16).padStart(2, '0').toUpperCase();
}

function lockedBlueCss() {
  return `rgb(0, 0, ${lockedBlueByte()})`;
}

function readTimingInputs() {
  if ($('run-ms')) runMs = clampPeriod($('run-ms').value);
  if ($('fail-ms')) failMs = clampPeriod($('fail-ms').value);
  if ($('run-ms')) $('run-ms').value = String(runMs);
  if ($('fail-ms')) $('fail-ms').value = String(failMs);
}

function setTimingFlashNote(firmwareHasTiming) {
  const note = $('timing-flash-note');
  if (!note) return;
  note.hidden = Boolean(firmwareHasTiming);
}

function applyBoardLight() {
  const b = $('board');
  readTimingInputs();
  readBrightnessInput();
  const discreteBlue = lockedBlueCss();
  const c1 = isStrip() ? ($('rgb1')?.value || LOCKED_RGB) : discreteBlue;
  const c2 = isStrip() ? ($('rgb2')?.value || LOCKED_RGB) : discreteBlue;
  if (!isStrip()) {
    if ($('rgb1')) $('rgb1').value = LOCKED_RGB;
    if ($('rgb2')) $('rgb2').value = LOCKED_RGB;
  }
  b.style.setProperty('--rgb1', c1);
  b.style.setProperty('--rgb2', c2);
  syncBoardBrightnessVars();
  const swatch = $('rgb-lock-swatch');
  if (swatch) swatch.style.setProperty('--c', discreteBlue);
  // Full blink cycle = 2 × half-period (on+off or RGB1+RGB2).
  b.style.setProperty('--run-ms', `${runMs * 2}ms`);
  b.style.setProperty('--fail-ms', `${failMs * 2}ms`);
  b.classList.toggle('light-sync', lightMode === 'SYNC');
  document.querySelectorAll('[data-mode-light]').forEach(btn => {
    btn.classList.toggle('is-current', btn.dataset.modeLight === lightMode);
  });
  document.querySelectorAll('[data-middle]').forEach(btn => {
    btn.classList.toggle('is-current', btn.dataset.middle === middleKind);
  });
  const lockRow = $('rgb-lock-row');
  const colorRow = $('rgb-color-row');
  if (lockRow) lockRow.hidden = isStrip();
  if (colorRow) colorRow.hidden = !isStrip();
  const hint = $('middle-hint');
  if (hint) {
    hint.textContent = isStrip()
      ? `LED strip · free colors · R ${redBrightness}% / G ${greenBrightness}%`
      : `Discrete RGB @ ${rgbBrightness}% · R ${redBrightness}% / G ${greenBrightness}%`;
  }
  restartRgbAnim();
  try {
    localStorage.setItem(LIGHT_KEY, JSON.stringify({
      mode: lightMode,
      middle: middleKind,
      runMs,
      failMs,
      rgbBrightness,
      redBrightness,
      greenBrightness,
      rgb1: $('rgb1')?.value || LOCKED_RGB,
      rgb2: $('rgb2')?.value || LOCKED_RGB,
    }));
  } catch { /* ignore */ }
}

function applyLightReply(text) {
  // LIGHT RRGGBB RRGGBB SEQ MIDDLE=RGB RUNMS=800 FAILMS=700 FROM=…
  const parts = text.trim().split(/\s+/);
  if (parts.length < 4) return;
  lightMode = parts[3] === 'SYNC' ? 'SYNC' : 'SEQ';
  const middlePart = parts.find(p => p.startsWith('MIDDLE='));
  if (middlePart) {
    const v = middlePart.slice('MIDDLE='.length);
    if (v === 'STRIP' || v === 'RGB') middleKind = v;
  }
  const runPart = parts.find(p => p.startsWith('RUNMS='));
  const failPart = parts.find(p => p.startsWith('FAILMS='));
  setTimingFlashNote(Boolean(runPart && failPart));
  if (runPart) {
    runMs = clampPeriod(runPart.slice('RUNMS='.length));
    if ($('run-ms')) $('run-ms').value = String(runMs);
  }
  if (failPart) {
    failMs = clampPeriod(failPart.slice('FAILMS='.length));
    if ($('fail-ms')) $('fail-ms').value = String(failMs);
  }
  if (isStrip() && parts[1] && parts[2]) {
    if ($('rgb1')) $('rgb1').value = '#' + parts[1].toLowerCase();
    if ($('rgb2')) $('rgb2').value = '#' + parts[2].toLowerCase();
  } else if (!isStrip() && parts[1] && /^[0-9A-Fa-f]{6}$/.test(parts[1])) {
    // Infer RGB brightness from blue channel of locked discrete color.
    const blue = parseInt(parts[1].slice(4, 6), 16);
    if (Number.isFinite(blue)) {
      rgbBrightness = pwmToPct(blue);
      if ($('rgb-brightness')) $('rgb-brightness').value = String(rgbBrightness);
    }
  }
  const redPart = parts.find(p => p.startsWith('REDPWM='));
  const greenPart = parts.find(p => p.startsWith('GREENPWM='));
  if (redPart) {
    redBrightness = pwmToPct(redPart.slice('REDPWM='.length));
    if ($('red-brightness')) $('red-brightness').value = String(redBrightness);
  }
  if (greenPart) {
    greenBrightness = pwmToPct(greenPart.slice('GREENPWM='.length));
    if ($('green-brightness')) $('green-brightness').value = String(greenBrightness);
  }
  applyBoardLight();
}

function showDeskPorts(m) {
  if (m.action === 'apply') endBusy('apply-ports');
  if (m.error) return setResult(m.error, true);
  if (m.apiPort != null && $('api-port')) $('api-port').value = String(m.apiPort);
  if (m.simPort != null && $('sim-port')) $('sim-port').value = String(m.simPort);
  if (m.apiUrl) API_BASE = m.apiUrl;
  if (m.simUrl) {
    const prev = SIM_PORT;
    SIM_PORT = m.simUrl;
    refreshSimulatorPortOption(prev);
  }
  if (m.action === 'apply' || m.message) {
    setResult(m.message ?? (m.ok === false ? 'Ports failed' : 'Ports saved'), m.ok === false);
    if (m.ok !== false && isSimulatorMode()) {
      ensurePortOption(SIM_PORT);
      $('port').value = SIM_PORT;
      $('port').dataset.touched = '1';
    }
    updateConnectButtons();
    updateFlashEnabled();
  }
}

function refreshSimulatorPortOption(previousUrl) {
  const sel = $('port');
  if (!sel) return;
  [...sel.options].forEach(o => {
    if (o.value === previousUrl || o.value.startsWith('tcp://')) o.remove();
  });
  ensurePortOption(SIM_PORT);
  const opt = [...sel.options].find(o => o.value === SIM_PORT);
  if (opt) opt.textContent = `Simulator (${SIM_PORT})`;
}

function applyBridgeButtonState(r) {
  const start = $('bridge-start');
  const stop = $('bridge-stop');
  const install = $('bridge-install');
  const uninstall = $('bridge-uninstall');

  // Start stays "Starting…" until HTTP is actually up (not just process spawn).
  if (isBusy(start)) {
    if (bridgeUp(r)) {
      endBusy(start);
      start.disabled = true;
    } else {
      start.disabled = true;
    }
  } else {
    start.disabled = bridgeUp(r);
  }

  if (isBusy(stop)) {
    if (bridgeDown(r)) {
      endBusy(stop);
      stop.disabled = true;
    } else {
      stop.disabled = true;
    }
  } else {
    stop.disabled = bridgeDown(r);
  }

  if (!isBusy(install)) install.disabled = Boolean(r.serviceInstalled);
  if (!isBusy(uninstall)) uninstall.disabled = !r.serviceInstalled;
}

function showBridgeHost(m) {
  const out = $('bridge-host-out');
  const busyId = {
    start: 'bridge-start',
    stop: 'bridge-stop',
    install: 'bridge-install',
    uninstall: 'bridge-uninstall',
  }[m.action];

  if (m.error) {
    if (busyId) endBusy(busyId);
    out.textContent = m.error;
    return setResult(m.error, true);
  }
  const r = m.result ?? {};
  if (m.action === 'status') {
    const cameOnline = !bridgeMeta.httpUp && Boolean(r.httpUp);
    bridgeMeta = {
      httpUp: Boolean(r.httpUp),
      processRunning: Boolean(r.processRunning),
      serviceInstalled: Boolean(r.serviceInstalled),
      serviceRunning: Boolean(r.serviceRunning),
    };
    const parts = [];
    parts.push(r.httpUp ? 'HTTP up' : 'HTTP down');
    if (r.serviceInstalled) parts.push(r.serviceRunning ? 'service running' : 'service stopped');
    else if (r.processRunning) parts.push('process running');
    $('bridge-host-label').textContent = parts.join(' · ');
    if (r.exePath) out.textContent = r.exePath;
    else if (!out.textContent) out.textContent = '(Bridge.exe not found yet)';
    applyBridgeButtonState(r);
    refreshBridgeChrome(!r.httpUp);
    if (!r.httpUp) showConnection(true, {});
    // After Start Bridge: push current Port if UI already differs.
    if (cameOnline) applyPortToBridge();
    return;
  }

  // start/stop: keep busy until status proves up/down. install/uninstall: unlock on reply.
  if (m.action === 'install' || m.action === 'uninstall') {
    if (busyId) endBusy(busyId);
  }
  if (r.error) {
    if (busyId) endBusy(busyId);
    out.textContent = r.error;
    return setResult(r.error, true);
  }
  if (r.ok === false) {
    if (busyId) endBusy(busyId);
  }

  out.textContent = r.message ?? JSON.stringify(r);
  setResult(`${label('bridgeHost')}: ${r.message ?? 'OK'}`, r.ok === false);

  if (m.action === 'start' || m.action === 'stop') {
    // Keep Starting… / Stopping… — poll until settled.
    watchBridgeSettle();
    post('bridgeHost', { action: 'status' });
    setTimeout(() => post('health'), 400);
    return;
  }

  const delay = (m.action === 'install' || m.action === 'uninstall') ? 600 : 400;
  setTimeout(() => post('bridgeHost', { action: 'status' }), delay);
  setTimeout(() => post('health'), delay + 400);
  if (m.action === 'install' || m.action === 'uninstall') {
    setTimeout(() => post('bridgeHost', { action: 'status' }), delay + 1200);
    setTimeout(() => post('health'), delay + 1600);
  }
}

function pinsBoardReady() {
  // Pins talk over Connect to a real COM — not Simulator tcp://.
  const p = serialPort || port();
  return serialOpen && p && !String(p).startsWith('tcp://');
}

function isSimulatorMode() {
  return (mode ?? loadSavedMode() ?? 'hw') === 'sim';
}

/**
 * Lamp test uses the same Desk link as pins (Connect → READY).
 * Simulator: Connect to tcp://127.0.0.1:5180 (VirtualFirmware) — Bridge must Release first.
 * Hardware: Connect to a physical COM.
 */
function lampTestReady() {
  if (!serialOpen) return false;
  const p = serialPort || port();
  if (!p) return false;
  if (isSimulatorMode()) return String(p).startsWith('tcp://');
  return !String(p).startsWith('tcp://');
}

function updatePinsEnabled() {
  const card = $('pins-card');
  if (!card) return;
  const ok = pinsBoardReady();
  card.classList.toggle('is-disabled', !ok);
  card.querySelectorAll('button, select, input').forEach(el => {
    el.disabled = !ok;
  });
  const hint = $('pins-hint');
  if (hint) {
    hint.hidden = ok;
    hint.textContent = serialOpen && String(serialPort || port()).startsWith('tcp://')
      ? 'Pins need a physical COM board — switch to Hardware and Connect.'
      : 'Connect the ESP over USB, pick COM, then Connect to edit pins.';
  }
  updateLampEnabled();
}

function updateLampEnabled() {
  const card = $('lamp-card');
  if (!card) return;
  const ok = lampTestReady();
  card.classList.toggle('is-disabled', !ok);
  card.querySelectorAll('[data-test]').forEach(el => {
    el.disabled = !ok;
  });
  const hint = $('lamp-hint');
  if (hint) {
    if (ok) {
      hint.textContent = isSimulatorMode()
        ? 'Toggle on/off · simulator ready'
        : 'Toggle on/off · board ready';
    } else if (isSimulatorMode()) {
      hint.textContent = 'Connect to Simulator (READY) first — Release Bridge if it owns the port';
    } else {
      hint.textContent = 'Connect to a board (READY) first';
    }
  }
}

/** Connect/Disconnect are mutually exclusive — only one action makes sense at a time. */
function updateConnectButtons() {
  const openBtn = $('serial-open');
  const closeBtn = $('serial-close');
  if (!openBtn || !closeBtn) return;

  const p = port();
  const sim = isSimulatorMode();
  const portOk = sim
    ? String(p).startsWith('tcp://')
    : Boolean(p) && !String(p).startsWith('tcp://');

  if (!isBusy(openBtn)) openBtn.disabled = serialOpen || !portOk;
  if (!isBusy(closeBtn)) closeBtn.disabled = !serialOpen;

  openBtn.title = serialOpen
    ? 'Already connected — Disconnect first'
    : sim
      ? 'Desk link to VirtualFirmware (no Bridge Start needed). Release Bridge first if Attached.'
      : 'Desk link to the COM board. Release Bridge first if it owns the port.';
  closeBtn.title = serialOpen
    ? 'Close the Desk link so Bridge can Attach again'
    : 'Not connected';
}

function loadSavedLight() {
  try {
    const raw = localStorage.getItem(LIGHT_KEY);
    if (raw) {
      const s = JSON.parse(raw);
      if (s.mode === 'SYNC' || s.mode === 'SEQ') lightMode = s.mode;
      if (s.middle === 'STRIP' || s.middle === 'RGB') middleKind = s.middle;
      if (s.runMs != null) runMs = clampPeriod(s.runMs);
      if (s.failMs != null) failMs = clampPeriod(s.failMs);
      if (s.rgbBrightness != null) rgbBrightness = clampBrightness(s.rgbBrightness);
      if (s.redBrightness != null) redBrightness = clampBrightness(s.redBrightness, DEFAULT_STATUS_BRIGHTNESS);
      if (s.greenBrightness != null) greenBrightness = clampBrightness(s.greenBrightness, DEFAULT_STATUS_BRIGHTNESS);
      if ($('run-ms')) $('run-ms').value = String(runMs);
      if ($('fail-ms')) $('fail-ms').value = String(failMs);
      if ($('rgb-brightness')) $('rgb-brightness').value = String(rgbBrightness);
      if ($('red-brightness')) $('red-brightness').value = String(redBrightness);
      if ($('green-brightness')) $('green-brightness').value = String(greenBrightness);
      if (s.rgb1 && $('rgb1')) $('rgb1').value = s.rgb1;
      if (s.rgb2 && $('rgb2')) $('rgb2').value = s.rgb2;
    }
  } catch { /* ignore */ }
  if ($('rgb-brightness')) $('rgb-brightness').value = String(rgbBrightness);
  if ($('red-brightness')) $('red-brightness').value = String(redBrightness);
  if ($('green-brightness')) $('green-brightness').value = String(greenBrightness);
  applyBoardLight();
}

function colorHex(id) {
  return (($(id)?.value) || LOCKED_RGB).replace('#', '').toUpperCase();
}

function sendLightToDevice() {
  readTimingInputs();
  readBrightnessInput();
  const c1 = isStrip() ? colorHex('rgb1') : lockedBlueHex();
  const c2 = isStrip() ? colorHex('rgb2') : lockedBlueHex();
  const redPwm = String(pctToPwm(redBrightness));
  const greenPwm = String(pctToPwm(greenBrightness));
  post('setLight', { slot: 'MIDDLE', value: middleKind });
  setTimeout(() => post('setLight', { slot: 'RGB1', value: c1 }), 80);
  setTimeout(() => post('setLight', { slot: 'RGB2', value: c2 }), 160);
  setTimeout(() => post('setLight', { slot: 'MODE', value: lightMode }), 240);
  setTimeout(() => post('setLight', { slot: 'RUNMS', value: String(runMs) }), 320);
  setTimeout(() => post('setLight', { slot: 'FAILMS', value: String(failMs) }), 400);
  setTimeout(() => post('setLight', { slot: 'REDPWM', value: redPwm }), 480);
  setTimeout(() => post('setLight', { slot: 'GREENPWM', value: greenPwm }), 560);
}

function setMiddleKind(kind) {
  if (kind !== 'RGB' && kind !== 'STRIP') return;
  middleKind = kind;
  applyBoardLight();
  post('setLight', { slot: 'MIDDLE', value: middleKind });
  if (!isStrip()) {
    const hex = lockedBlueHex();
    setTimeout(() => post('setLight', { slot: 'RGB1', value: hex }), 80);
    setTimeout(() => post('setLight', { slot: 'RGB2', value: hex }), 160);
  }
}

function showLog(m) {
  endBusy('read-log');
  if (m.error) return setResult(m.error, true);
  const lines = (m.rows ?? []).map(r => `${r.ts} ${r.dir} ${r.line}`);
  $('log-out').textContent = lines.length ? lines.join('\n') : '(empty log)';
  setResult(`${label(m.type)}: ${lines.length} lines`, false);
}

function setFlashBusy(busy, portName) {
  const btn = $('flash');
  if (!btn) return;
  btn.classList.toggle('is-busy', busy);
  if (busy) {
    btn.disabled = true;
    btn.dataset.label = btn.textContent;
    btn.textContent = 'Flashing…';
    const msg = `Flashing ${portName || 'device'}…\nThis can take 30–90 s. Do not unplug.`;
    $('serial-out').textContent = msg;
    $('log-out').textContent = msg;
    setResult(`Flash: in progress on ${portName || 'COM'}…`, false);
  } else {
    btn.textContent = btn.dataset.label || 'Flash';
    delete btn.dataset.label;
    updateFlashEnabled();
  }
}

function showFlash(m) {
  setFlashBusy(false);
  if (m.error) {
    $('serial-out').textContent = m.error;
    $('log-out').textContent = m.error;
    return setResult(m.error, true);
  }
  const r = m.result ?? m;
  if (r.log) $('log-out').textContent = r.log;
  if (r.error || r.ok === false) {
    $('serial-out').textContent = r.error ?? 'Flash failed';
    return setResult(r.error ?? 'Flash failed', true);
  }
  $('serial-out').textContent = 'Flash OK — see Log for upload output';
  setResult(`${label('flash')}: OK`, false);
}

async function copyLog() {
  const text = ($('log-out').textContent || '').trim();
  if (!text || text === '–' || text === '(empty log)') {
    return setResult('Copy log: nothing to copy', true);
  }
  try {
    await navigator.clipboard.writeText(text);
    setResult('Copy log: copied to clipboard', false);
  } catch {
    // WebView2 fallback
    const ta = document.createElement('textarea');
    ta.value = text;
    ta.style.position = 'fixed';
    ta.style.left = '-9999px';
    document.body.appendChild(ta);
    ta.select();
    const ok = document.execCommand('copy');
    ta.remove();
    setResult(ok ? 'Copy log: copied to clipboard' : 'Copy log: failed', !ok);
  }
}

function setResult(text, bad) {
  $('result').textContent = text;
  $('result').className = bad ? 'bad' : '';
}

function loadSavedMode() {
  try {
    const v = localStorage.getItem(MODE_KEY);
    if (v === 'sim' || v === 'hw') return v;
  } catch { /* ignore */ }
  return null;
}

function saveMode(value) {
  try { localStorage.setItem(MODE_KEY, value); } catch { /* ignore */ }
}

function showMode() {
  const current = mode ?? loadSavedMode() ?? 'hw';
  mode = current;
  const wantSim = current === 'sim';
  const bridgeIsSim = bridgePort.startsWith('tcp://');
  const modes = [...document.querySelectorAll('[data-mode]')];
  modes.forEach(b => b.classList.toggle('active', b.dataset.mode === current));
  const thumb = $('modeTabsThumb');
  if (thumb) {
    const idx = Math.max(0, modes.findIndex(b => b.dataset.mode === current));
    thumb.style.transform = `translateX(${idx * 100}%)`;
  }
  const board = $('board-card');
  if (board) board.hidden = !wantSim;
  document.body.classList.toggle('has-sim-board', wantSim);
  if (!wantSim) applySimLampTest(null);
  else applySimLampTest(activeTest);
  updateFlashEnabled();
  const mismatch = Boolean(bridgePort) && wantSim !== bridgeIsSim;
  const hint = modeHint(wantSim, mismatch);
  $('mode-hint').textContent = hint;
  $('mode-hint').title = hint;
  $('mode-hint').classList.toggle('warn', mismatch);
  prunePortsForMode();
  updatePinsEnabled();
  updateLampEnabled();
  updateConnectButtons();
  if (!wantSim) post('listPorts');
}

function modeHint(wantSim, mismatch) {
  if (!bridgePort) return '';
  if (mismatch) {
    return wantSim
      ? `Mismatch — applying Simulator… (Bridge still ${bridgePort})`
      : `Mismatch — applying COM… (Bridge still ${bridgePort})`;
  }
  return `Bridge using ${bridgePort}`;
}

/** Port / mode changes push Bridge automatically — no separate Apply button. */
let applyPortPending = false;
function applyPortToBridge(explicitPort) {
  const p = (explicitPort ?? port()).trim();
  if (!p) return;
  if (!bridgeMeta.httpUp) return;
  if (p === bridgePort) return;
  if (applyPortPending) return;
  applyPortPending = true;
  setResult(`Bridge port: applying ${p}…`, false);
  post('setBridgePort', { port: p });
}

function port() { return $('port').value.trim() || 'COM3'; }

$('port').addEventListener('change', () => {
  $('port').dataset.touched = '1';
  updateFlashEnabled();
  updateConnectButtons();
  applyPortToBridge();
});
document.querySelectorAll('[data-state]').forEach(b => b.onclick = () => {
  if (isBusy(b) || b.disabled) return;
  if (pendingStatusBtn && pendingStatusBtn !== b) endBusy(pendingStatusBtn);
  pendingStatusBtn = b;
  beginBusy(b, '…');
  post('status', { state: b.dataset.state });
});
document.querySelectorAll('[data-mode]').forEach(b => b.onclick = () => {
  mode = b.dataset.mode;
  saveMode(mode);
  if (mode === 'sim') {
    ensurePortOption(SIM_PORT);
    $('port').value = SIM_PORT;
    $('port').dataset.touched = '1';
  } else {
    post('listPorts');
    const firstEsp = Object.keys(portCatalog).find(p => portCatalog[p]?.likelyEsp);
    const firstCom = Object.keys(portCatalog)[0];
    const next = firstEsp || firstCom || '';
    if (next) {
      ensurePortOption(next);
      $('port').value = next;
    } else if (String($('port').value || '').startsWith('tcp://')) {
      $('port').value = '';
    }
    $('port').dataset.touched = '1';
  }
  showMode();
  applyPortToBridge();
});
document.querySelectorAll('[data-test]').forEach(b => {
  b.onclick = () => {
    if (!lampTestReady() || b.disabled) return;
    onLampTestClick(b.dataset.test);
  };
});
$('release').onclick = () => {
  if (isBusy('release') || $('release').disabled) return;
  beginBusy('release', 'Releasing…');
  post('release');
};
$('attach').onclick = () => {
  if (isBusy('attach') || $('attach').disabled) return;
  beginBusy('attach', 'Attaching…');
  post('attach');
};
$('refresh-ports').onclick = () => {
  if (isBusy('refresh-ports')) return;
  beginBusy('refresh-ports', '…');
  post('listPorts');
};
$('serial-open').onclick = () => {
  if (isBusy('serial-open') || $('serial-open').disabled) return;
  beginBusy('serial-open', 'Connecting…');
  post('serialOpen', { port: port() });
};
$('serial-close').onclick = () => {
  if (isBusy('serial-close') || $('serial-close').disabled) return;
  beginBusy('serial-close', '…');
  post('serialClose');
};
$('get-pins').onclick = () => post('getPins');
$('pin-role').addEventListener('change', syncGpioFromRole);
$('set-pin').onclick = () => post('setPin', {
  role: $('pin-role').value,
  gpio: Number($('pin-gpio').value),
});
$('save-pins').onclick = () => post('savePins');
$('load-pins').onclick = () => post('loadPins');
$('export-pins').onclick = () => post('exportPins');
$('import-pins').onclick = () => post('importPins');
$('reset-pins').onclick = () => post('resetPins');
document.querySelectorAll('[data-middle]').forEach(b => {
  b.onclick = () => setMiddleKind(b.dataset.middle);
});
document.querySelectorAll('[data-mode-light]').forEach(b => {
  b.onclick = () => { lightMode = b.dataset.modeLight; applyBoardLight(); };
});
if ($('rgb1')) $('rgb1').oninput = applyBoardLight;
if ($('rgb2')) $('rgb2').oninput = applyBoardLight;
if ($('run-ms')) $('run-ms').onchange = applyBoardLight;
if ($('fail-ms')) $('fail-ms').onchange = applyBoardLight;
['rgb-brightness', 'red-brightness', 'green-brightness'].forEach(id => {
  if (!$(id)) return;
  $(id).oninput = applyBoardLight;
  $(id).onchange = applyBoardLight;
});
$('apply-light').onclick = () => {
  applyBoardLight();
  const pattern = lightMode === 'SYNC'
    ? 'Simultaneous — both blink together'
    : 'Sequence — LEDs alternate';
  setResult(
    isStrip()
      ? `Strip: ${pattern} · R ${redBrightness}% / G ${greenBrightness}% · run ${runMs}ms / fail ${failMs}ms`
      : `RGB @ ${rgbBrightness}% · R ${redBrightness}% / G ${greenBrightness}% · ${pattern}`,
    false,
  );
};
$('send-light').onclick = () => sendLightToDevice();
$('save-light').onclick = () => { sendLightToDevice(); setTimeout(() => post('saveLight'), 480); };
$('get-light').onclick = () => post('getLight');
$('read-log').onclick = () => {
  if (isBusy('read-log')) return;
  beginBusy('read-log', 'Reading…');
  post('readLog', { limit: 50 });
};
$('copy-log').onclick = () => copyLog();
$('flash').onclick = () => {
  if ($('flash').classList.contains('is-busy')) return;
  const p = port();
  setFlashBusy(true, p);
  post('flash', { port: p });
};
function onBridgeStartClick(e) {
  e?.preventDefault?.();
  const btn = $('bridge-start');
  if (!btn || isBusy(btn) || (btn.disabled && !isBusy(btn))) return;
  // Lock the UI in the same tick as the press — before any host round-trip.
  beginBusy(btn, 'Starting…');
  btn.disabled = true;
  setResult('Bridge: starting…', false);
  post('bridgeHost', { action: 'start' });
  watchBridgeSettle();
}
function onBridgeStopClick(e) {
  e?.preventDefault?.();
  const btn = $('bridge-stop');
  if (!btn || isBusy(btn) || (btn.disabled && !isBusy(btn))) return;
  beginBusy(btn, 'Stopping…');
  btn.disabled = true;
  setResult('Bridge: stopping…', false);
  post('bridgeHost', { action: 'stop' });
  watchBridgeSettle();
}
// pointerdown = visual lock before mouseup/click (no double Start).
$('bridge-start').addEventListener('pointerdown', onBridgeStartClick);
$('bridge-stop').addEventListener('pointerdown', onBridgeStopClick);
$('bridge-start').onclick = onBridgeStartClick;
$('bridge-stop').onclick = onBridgeStopClick;
$('bridge-install').onclick = () => {
  if (isBusy('bridge-install') || $('bridge-install').disabled) return;
  beginBusy('bridge-install', 'Installing…');
  setResult('Bridge: installing service…', false);
  post('bridgeHost', { action: 'install' });
};
$('bridge-uninstall').onclick = () => {
  if (isBusy('bridge-uninstall') || $('bridge-uninstall').disabled) return;
  beginBusy('bridge-uninstall', 'Removing…');
  setResult('Bridge: removing service…', false);
  post('bridgeHost', { action: 'uninstall' });
};
$('apply-ports').onclick = () => {
  if (isBusy('apply-ports')) return;
  beginBusy('apply-ports', 'Saving…');
  post('deskPorts', {
    action: 'apply',
    apiPort: Number($('api-port')?.value || 5179),
    simPort: Number($('sim-port')?.value || 5180),
  });
};

loadSavedLight();
mode = loadSavedMode();
if (mode === 'sim') {
  ensurePortOption(SIM_PORT);
  $('port').value = SIM_PORT;
  $('port').dataset.touched = '1';
}
showMode();
updatePinsEnabled();
updateLampEnabled();
updateConnectButtons();
post('deskPorts', { action: 'get' });
post('listPorts');
post('health');
post('bridgeHost', { action: 'status' });
setInterval(() => post('health'), 2000);
setInterval(() => post('bridgeHost', { action: 'status' }), 5000);
// Non-blocking COM / ESP-like USB scan — keeps Flash enablement fresh when a board is plugged in.
setInterval(() => {
  if ((mode ?? loadSavedMode() ?? 'hw') === 'hw') post('listPorts');
}, 4000);
