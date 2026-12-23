// Giggio Notch - il notch in alto sullo schermo
// Funzioni: vaschetta file, avvisi di Claude, musica, appunti, stato PC, scorciatoie.
const { app, BrowserWindow, ipcMain, screen, clipboard, shell, nativeImage, Tray, Menu, Notification } = require('electron');
const path = require('path');
const fs = require('fs');
const os = require('os');
const http = require('http');
const { spawn, execFile } = require('child_process');

const PORTA_CLAUDE = 47900;           // gli hook di Claude Code mandano qui
const LARGH = 720, ALT = 440;         // finestra (trasparente) che contiene notch e pannello

if (!app.requestSingleInstanceLock()) { app.quit(); }
const AUMID = 'Giggio.Notch';          // nome con cui Windows riconosce le notifiche
app.setAppUserModelId(AUMID);
// RISPARMIO RAM/CPU: meno processi e memoria per Chromium
app.commandLine.appendSwitch('js-flags', '--max-old-space-size=96 --lite-mode');
app.commandLine.appendSwitch('renderer-process-limit', '1');
app.commandLine.appendSwitch('disable-features', 'CalculateNativeWinOcclusion,SpareRendererForSitePerProcess,MediaSessionService');
app.commandLine.appendSwitch('disable-background-networking');
app.commandLine.appendSwitch('in-process-gpu');

// un errore non deve mai aprire finestre: si scrive nel file errori.log accanto all'app
process.on('uncaughtException', e => {
  try { fs.appendFileSync(path.join(__dirname, 'errori.log'), `${new Date().toLocaleString('it-IT')}  ${e.stack || e}\n`); } catch {}
});

let win, tray, mediaProc;
const DATI = () => app.getPath('userData');
const FILE_CONFIG = path.join(__dirname, 'config.json');
const FILE_VASCHETTA = () => path.join(DATI(), 'vaschetta.json');

// ---------- config ----------
const CONFIG_BASE = {
  posizione: 'centro',               // centro | sinistra | destra
  // valori di partenza per un PC nuovo (su questo PC c'e gia config.json e questi non si usano)
  scorciatoie: [
    { nome: 'Desktop', percorso: path.join(os.homedir(), 'Desktop') },
    { nome: 'Documenti', percorso: path.join(os.homedir(), 'Documents') },
    { nome: 'Download', percorso: path.join(os.homedir(), 'Downloads') },
    { nome: 'Immagini', percorso: path.join(os.homedir(), 'Pictures') },
    { nome: 'Video', percorso: path.join(os.homedir(), 'Videos') }
  ].filter(s => fs.existsSync(s.percorso)),
  // app da aprire con un clic: "percorso" (programma o collegamento .lnk), "appid" (app dello Store) o "url" (sito)
  app: [
    { nome: 'Chrome', percorso: 'C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Google Chrome.lnk' },
    { nome: 'Edge', percorso: 'C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Microsoft Edge.lnk' },
    { nome: 'Esplora file', percorso: 'C:\\Windows\\explorer.exe' }
  ].filter(a => fs.existsSync(a.percorso))
};
const salvaConfig = c => fs.writeFileSync(FILE_CONFIG, JSON.stringify(c, null, 2));
function leggiConfig() {
  try { return { ...CONFIG_BASE, ...JSON.parse(fs.readFileSync(FILE_CONFIG, 'utf8')) }; }
  catch { fs.writeFileSync(FILE_CONFIG, JSON.stringify(CONFIG_BASE, null, 2)); return CONFIG_BASE; }
}

// ---------- finestra ----------
function posiziona() {
  const d = screen.getPrimaryDisplay().bounds;
  const pos = leggiConfig().posizione;
  let x = Math.round(d.x + (d.width - LARGH) / 2);
  if (pos === 'sinistra') x = d.x + Math.round(d.width * 0.18);
  if (pos === 'destra') x = d.x + d.width - LARGH - Math.round(d.width * 0.18);
  win.setBounds({ x, y: d.y, width: LARGH, height: ALT });
}

function creaFinestra() {
  win = new BrowserWindow({
    width: LARGH, height: ALT, frame: false, transparent: true, resizable: false,
    movable: false, minimizable: false, maximizable: false, skipTaskbar: true,
    alwaysOnTop: true, hasShadow: false, focusable: true, show: false,
    backgroundColor: '#00000000',
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, nodeIntegration: false }
  });
  win.setAlwaysOnTop(true, 'screen-saver');
  win.setIgnoreMouseEvents(true, { forward: true });
  posiziona();
  win.loadFile('index.html');
  win.once('ready-to-show', () => win.showInactive());
  win.on('blur', () => { if (cercaTastiera) manda('cerca:sfocato'); });   // clic altrove: la ricerca si chiude
  screen.on('display-metrics-changed', posiziona);
  screen.on('display-added', posiziona);
  screen.on('display-removed', posiziona);
}
const manda = (canale, dati) => { if (win && !win.isDestroyed()) win.webContents.send(canale, dati); };

let controlloMouse;
ipcMain.on('mouse', (_e, dentro) => {
  clearInterval(controlloMouse);
  if (!win || win.isDestroyed()) return;
  if (dentro) {
    win.setIgnoreMouseEvents(false);
    // se il mouse esce di colpo dalla finestra, il pannello lo deve sapere comunque
    controlloMouse = setInterval(() => {
      if (!win || win.isDestroyed()) return clearInterval(controlloMouse);
      const p = screen.getCursorScreenPoint(), b = win.getBounds();
      if (p.x < b.x || p.x > b.x + b.width || p.y < b.y || p.y > b.y + b.height) {
        clearInterval(controlloMouse); manda('fuori');
      }
    }, 150);
  } else win.setIgnoreMouseEvents(true, { forward: true });
});

// ---------- richiamo: mouse fermo sul bordo alto, sopra il notch, per un attimo ----------
const TEMPO_BORDO = 400;     // millisecondi di mouse fermo sul bordo
let suBordoDa = 0, ultimoDiario = 0, ultimoSulBordo = 0;
const FILE_DIARIO = () => path.join(app.getPath('userData'), 'bordo.log');
function diario(riga) {   // registro per capire cosa vede il notch: si accende con "diario": true in config.json
  if (!leggiConfig().diario) return;
  try {
    const f = FILE_DIARIO();
    if (fs.existsSync(f) && fs.statSync(f).size > 200000) fs.renameSync(f, f + '.vecchio');
    fs.appendFileSync(f, new Date().toLocaleTimeString('it-IT') + ' ' + riga + '\n');
  } catch {}
}
ipcMain.on('diario', (_e, riga) => diario('notch: ' + riga));
setInterval(() => {
  if (!win || win.isDestroyed()) return;
  const p = screen.getCursorScreenPoint(), b = win.getBounds();
  const sch = screen.getDisplayMatching(b).bounds;   // lo schermo dove sta il notch
  const centro = b.x + LARGH / 2;
  const zonaX = p.x >= centro - 300 && p.x <= centro + 300;
  const sulBordo = p.x >= sch.x && p.x < sch.x + sch.width && p.y <= sch.y + 6 && zonaX;
  if (p.y <= sch.y + 20 && p.x >= sch.x && p.x < sch.x + sch.width && Date.now() - ultimoDiario > 700) {
    ultimoDiario = Date.now(); diario(`mouse ${p.x},${p.y} centro notch ${centro} zona=${zonaX} bordo=${sulBordo} da=${suBordoDa ? Date.now() - suBordoDa : 0}ms`);
  }
  if (!sulBordo) { if (Date.now() - ultimoSulBordo > 600) suBordoDa = 0; return; }   // uno scostamento breve non fa ripartire il conto
  ultimoSulBordo = Date.now();
  if (!suBordoDa) suBordoDa = Date.now();
  else if (suBordoDa > 0 && Date.now() - suBordoDa >= TEMPO_BORDO) { suBordoDa = -1; diario('-> faccio ricomparire il notch'); manda('bordo'); }   // -1: una volta sola finche resta li
}, 80);

// ---------- icona nella barra (vicino all'orologio) ----------
function iconaTray() {
  const s = 16, buf = Buffer.alloc(s * s * 4);
  for (let y = 0; y < s; y++) for (let x = 0; x < s; x++) {
    const i = (y * s + x) * 4;
    const pill = y >= 4 && y <= 11 && x >= 1 && x <= 14 && !((x === 1 || x === 14) && (y === 4 || y === 11));
    const punto = pill && x >= 10 && x <= 12 && y >= 6 && y <= 9;
    if (punto) { buf[i] = 80; buf[i + 1] = 200; buf[i + 2] = 255; buf[i + 3] = 255; }       // BGRA arancio
    else if (pill) { buf[i] = 255; buf[i + 1] = 255; buf[i + 2] = 255; buf[i + 3] = 255; }
  }
  return nativeImage.createFromBitmap(buf, { width: s, height: s });
}
function creaTray() {
  tray = new Tray(iconaTray());
  tray.setToolTip('Giggio Notch');
  tray.setContextMenu(Menu.buildFromTemplate([
    { label: 'Giggio Notch', enabled: false },
    { type: 'separator' },
    { label: 'Posizione: centro', click: () => cambiaPosizione('centro') },
    { label: 'Posizione: sinistra', click: () => cambiaPosizione('sinistra') },
    { label: 'Posizione: destra', click: () => cambiaPosizione('destra') },
    { type: 'separator' },
    { label: 'Modifica scorciatoie', click: () => shell.openPath(FILE_CONFIG) },
    { label: 'Apri cartella dell\'app', click: () => shell.openPath(__dirname) },
    { label: 'Riavvia', click: () => { app.relaunch(); app.exit(0); } },
    { label: 'Esci', click: () => app.exit(0) }
  ]));
}
function cambiaPosizione(p) {
  const c = leggiConfig(); c.posizione = p;
  fs.writeFileSync(FILE_CONFIG, JSON.stringify(c, null, 2)); posiziona();
}

// ---------- vaschetta file ----------
let vaschetta = [];
try { vaschetta = JSON.parse(fs.readFileSync(FILE_VASCHETTA(), 'utf8')); } catch { vaschetta = []; }
const icone = new Map();
const salvaVaschetta = () => fs.writeFileSync(FILE_VASCHETTA(), JSON.stringify(vaschetta, null, 2));
async function iconaDi(p) {
  if (icone.has(p)) return icone.get(p);
  let img;
  try { img = await app.getFileIcon(p, { size: 'normal' }); } catch { img = iconaTray(); }
  icone.set(p, img); return img;
}
async function listaVaschetta() {
  const out = [];
  for (const f of vaschetta) {
    const esiste = fs.existsSync(f.percorso);
    let dimensione = 0, cartella = false;
    if (esiste) { const st = fs.statSync(f.percorso); dimensione = st.size; cartella = st.isDirectory(); }
    const img = await iconaDi(f.percorso);
    out.push({ ...f, nome: path.basename(f.percorso), esiste, dimensione, cartella, icona: img.toDataURL() });
  }
  return out;
}
ipcMain.handle('vaschetta:lista', () => listaVaschetta());
ipcMain.handle('vaschetta:aggiungi', async (_e, percorsi) => {
  for (const p of percorsi) if (p && !vaschetta.some(v => v.percorso === p)) vaschetta.unshift({ percorso: p, quando: Date.now() });
  salvaVaschetta(); return listaVaschetta();
});
ipcMain.handle('vaschetta:togli', async (_e, p) => { vaschetta = vaschetta.filter(v => v.percorso !== p); salvaVaschetta(); return listaVaschetta(); });
ipcMain.handle('vaschetta:svuota', async () => { vaschetta = []; salvaVaschetta(); return []; });
ipcMain.on('vaschetta:trascina', async (e, p) => {
  const img = icone.get(p) || iconaTray();
  e.sender.startDrag({ file: p, icon: img.isEmpty() ? iconaTray() : img });
});
ipcMain.on('apri', (_e, p) => shell.openPath(p));
ipcMain.on('mostra', (_e, p) => shell.showItemInFolder(p));

// ---------- app (scorciatoie dei programmi) ----------
const iconeApp = new Map();
// logo di un'app dello Store: si legge dal suo pacchetto (Get-AppxPackage + AppxManifest.xml)
function logoStore(appid) {
  const famiglia = appid.split('!')[0].replace(/'/g, '');
  const cmd = `$p = Get-AppxPackage | Where-Object PackageFamilyName -eq '${famiglia}' | Select-Object -First 1; if ($p) { [xml]$x = Get-Content (Join-Path $p.InstallLocation 'AppxManifest.xml'); $v = @($x.Package.Applications.Application)[0].VisualElements; $l = @($v.Square44x44Logo)[0]; if (-not $l) { $l = @($v.Square150x150Logo)[0] }; Join-Path $p.InstallLocation $l }`;
  return new Promise(res => execFile('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', cmd], { windowsHide: true, timeout: 15000 }, (err, out) => {
    const base = (out || '').trim(); if (err || !base) return res(null);
    try {
      const dir = path.dirname(base), nome = path.basename(base, path.extname(base)).toLowerCase();
      const varianti = fs.readdirSync(dir).filter(f => f.toLowerCase().startsWith(nome) && /\.png$/i.test(f) && !/contrast|light/i.test(f))
        .map(f => path.join(dir, f)).sort((x, y) => fs.statSync(y).size - fs.statSync(x).size);
      const img = varianti.length ? nativeImage.createFromPath(varianti[0]) : null;
      res(img && !img.isEmpty() ? img.toDataURL() : null);
    } catch { res(null); }
  }));
}
// colora le parti chiare di un logo (es. Spotify: il logo dello Store è bianco, il verde lo mette Windows come sfondo)
function tingi(url, colore) {
  try {
    const img = nativeImage.createFromDataURL(url), { width, height } = img.getSize();
    const px = Buffer.from(img.toBitmap());   // BGRA
    const r = parseInt(colore.slice(1, 3), 16), g = parseInt(colore.slice(3, 5), 16), b = parseInt(colore.slice(5, 7), 16);
    for (let i = 0; i < px.length; i += 4) {
      const chiaro = (px[i] + px[i + 1] + px[i + 2]) / 765;   // 1 = bianco, 0 = nero
      px[i] = Math.round(b * chiaro); px[i + 1] = Math.round(g * chiaro); px[i + 2] = Math.round(r * chiaro);
    }
    return nativeImage.createFromBitmap(px, { width, height }).toDataURL();
  } catch { return url; }
}
async function iconaApp(a) {
  if (a.url) return a.icona || null;   // collegamento a un sito: icona scritta nella config
  if (a.appid) {
    const chiave = a.appid + (a.tinta || '');
    if (!iconeApp.has(chiave)) { let u = await logoStore(a.appid); if (u && /^#[0-9a-f]{6}$/i.test(a.tinta || '')) u = tingi(u, a.tinta); iconeApp.set(chiave, u); }
    return iconeApp.get(chiave);
  }
  if (!a.percorso) return null;
  if (iconeApp.has(a.percorso)) return iconeApp.get(a.percorso);
  let bersaglio = a.percorso, url = null;
  try { if (/\.lnk$/i.test(bersaglio)) { const l = shell.readShortcutLink(bersaglio); bersaglio = l.target || l.icon || bersaglio; } } catch {}
  for (const p of [bersaglio, a.percorso]) {
    try { const img = await app.getFileIcon(p, { size: 'large' }); if (!img.isEmpty()) { url = img.toDataURL(); break; } } catch {}
  }
  iconeApp.set(a.percorso, url); return url;
}
// le voci si indicano con un numero (app nella griglia) o con "c.j" (app j dentro la cartella c)
async function voceLista(a, i) { return { ...a, i, icona: a.cartella ? null : await iconaApp(a), manca: a.percorso ? !fs.existsSync(a.percorso) : false }; }
async function listaApp() {
  const lista = leggiConfig().app || [];
  return Promise.all(lista.map(async (a, i) => {
    if (!a.cartella) return voceLista(a, i);
    return { nome: a.nome, cartella: true, i, app: await Promise.all((a.app || []).map((x, j) => voceLista(x, j))) };
  }));
}
function trovaVoce(c, id) {
  const [x, y] = String(id).split('.').map(Number);
  if (y === undefined || isNaN(y)) return { lista: c.app, k: x };
  const cart = c.app[x];
  return cart && cart.cartella ? { lista: cart.app || (cart.app = []), k: y, cart: x } : { lista: [], k: -1 };
}
ipcMain.handle('app:lista', () => listaApp());
ipcMain.on('app:apri', (_e, id) => {
  const { lista, k } = trovaVoce(leggiConfig(), id); const a = lista[k]; if (!a || a.cartella) return;
  if (a.url) { if (/^https:\/\//i.test(a.url)) shell.openExternal(a.url); }
  else if (a.appid) spawn('explorer.exe', ['shell:AppsFolder\\' + a.appid], { detached: true, stdio: 'ignore' }).unref();
  else shell.openPath(a.percorso);
});
// percorsi trascinati o scelti: nella griglia o dentro la cartella aperta (cart = numero della cartella)
function aggiungiPercorsi(c, percorsi, cart) {
  c.app = c.app || [];
  const dove = Number.isInteger(cart) && c.app[cart] && c.app[cart].cartella ? (c.app[cart].app = c.app[cart].app || []) : c.app;
  for (const p of percorsi) if (p && !dove.some(a => a.percorso === p))
    dove.push({ nome: path.basename(p).replace(/\.(lnk|exe|url|appref-ms|bat)$/i, ''), percorso: p });
}
ipcMain.handle('app:aggiungi', (_e, percorsi, cart) => { const c = leggiConfig(); aggiungiPercorsi(c, percorsi || [], cart); salvaConfig(c); return listaApp(); });
ipcMain.handle('app:ordina', (_e, ordine, cart) => {
  const c = leggiConfig();
  const lista = Number.isInteger(cart) ? (c.app[cart] && c.app[cart].cartella ? c.app[cart].app || [] : null) : c.app || [];
  // deve essere una permutazione esatta degli indici attuali
  if (!lista || !Array.isArray(ordine) || ordine.length !== lista.length || [...ordine].sort((a, b) => a - b).some((v, i) => v !== i)) return listaApp();
  const nuova = ordine.map(i => lista[i]);
  if (Number.isInteger(cart)) c.app[cart].app = nuova; else c.app = nuova;
  salvaConfig(c); return listaApp();
});
// ✕: un'app nella griglia si toglie; un'app in una cartella torna nella griglia; una cartella si scioglie (le sue app tornano nella griglia)
ipcMain.handle('app:togli', (_e, id) => {
  const c = leggiConfig(); const { lista, k, cart } = trovaVoce(c, id);
  if (!lista[k]) return listaApp();
  if (cart !== undefined) {
    // l'app esce e si mette accanto alla cartella; una cartella rimasta vuota sparisce, con una sola app si scioglie
    const [a] = lista.splice(k, 1), f = c.app[cart];
    if (f.app.length === 0) c.app.splice(cart, 1, a);
    else if (f.app.length === 1) c.app.splice(cart, 1, f.app[0], a);
    else c.app.splice(cart + 1, 0, a);
  }
  else if (lista[k].cartella) c.app.splice(k, 1, ...(lista[k].app || []));
  else lista.splice(k, 1);
  salvaConfig(c); return listaApp();
});
// app trascinata sopra un'altra app (nuova cartella) o sopra una cartella (ci entra dentro)
ipcMain.handle('app:unisci', (_e, da, su) => {
  const c = leggiConfig(), l = c.app || [];
  if (!Number.isInteger(da) || !Number.isInteger(su) || da === su || !l[da] || !l[su] || l[da].cartella) return listaApp();
  const voce = l[da];
  if (l[su].cartella) (l[su].app = l[su].app || []).push(voce);
  else l[su] = { nome: 'Cartella', cartella: true, app: [l[su], voce] };
  l.splice(da, 1);
  salvaConfig(c); return listaApp();
});
ipcMain.handle('app:cartella', (_e, nome) => { const c = leggiConfig(); (c.app = c.app || []).push({ nome: String(nome || 'Nuova cartella').slice(0, 40), cartella: true, app: [] }); salvaConfig(c); return listaApp(); });
ipcMain.handle('app:rinomina', (_e, cart, nome) => {
  const c = leggiConfig(); nome = String(nome || '').trim().slice(0, 40);
  if (nome && c.app && c.app[cart] && c.app[cart].cartella) { c.app[cart].nome = nome; salvaConfig(c); }
  return listaApp();
});
ipcMain.handle('app:scegli', async (_e, cart) => {
  const { dialog } = require('electron');
  const r = await dialog.showOpenDialog({ title: 'Scegli un programma', defaultPath: 'C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs',
    filters: [{ name: 'Programmi e collegamenti', extensions: ['exe', 'lnk', 'url', 'bat'] }], properties: ['openFile', 'multiSelections'] });
  if (r.canceled) return null;
  const c = leggiConfig(); aggiungiPercorsi(c, r.filePaths, cart); salvaConfig(c); return listaApp();
});

// ---------- sezioni clienti nella scheda File (Grezzi, Definitivi, Repertorio) ----------
// config.sezioni: [{ nome, percorso }]. "{anno}" nel percorso = una cartella per anno (si sceglie l'anno nel notch)
const RIFIUTI_SEZIONI = /^([@.#~$]|aa - |zzz|clienti inattivi$)/i;
const conLimite = (p, ms) => Promise.race([p, new Promise((_, no) => setTimeout(() => no(new Error('non risponde')), ms))]);
async function cartelleDi(p) {
  const v = await conLimite(fs.promises.readdir(p, { withFileTypes: true }), 5000);
  return v.filter(d => d.isDirectory() && !RIFIUTI_SEZIONI.test(d.name)).map(d => d.name).sort((a, b) => a.localeCompare(b, 'it', { sensitivity: 'base' }));
}
async function anniDi(percorso) {
  const parti = percorso.split('\\'), k = parti.findIndex(x => x.includes('{anno}'));
  if (k < 0) return [];
  const [prima, dopo] = parti[k].split('{anno}');
  const anni = (await cartelleDi(parti.slice(0, k).join('\\')))
    .filter(n => n.startsWith(prima) && n.endsWith(dopo)).map(n => n.slice(prima.length, n.length - dopo.length)).filter(n => /^\d{4}$/.test(n));
  return [...new Set(anni)].sort();
}
ipcMain.handle('sezioni', async () => {
  const c = leggiConfig(), out = [];
  for (const s of c.sezioni || []) {
    if (!s || !s.nome || !s.percorso) continue;
    try {
      const anni = s.percorso.includes('{anno}') ? await anniDi(s.percorso) : [];
      let anno = (c.sezioniAnno || {})[s.nome];
      if (anni.length && !anni.includes(anno)) anno = anni.includes(String(new Date().getFullYear())) ? String(new Date().getFullYear()) : anni[anni.length - 1];
      const dir = anni.length ? s.percorso.split('{anno}').join(anno) : s.percorso;
      const clienti = (await cartelleDi(dir)).map(n => ({ nome: n.replace(/^\d{2} - /, ''), percorso: path.join(dir, n) }));
      out.push({ nome: s.nome, anni, anno: anni.length ? anno : '', cartella: dir, clienti });
    } catch (e) { out.push({ nome: s.nome, anni: [], anno: '', cartella: s.percorso, clienti: [], errore: 'Cartella non raggiungibile (NAS spento o non collegato?)' }); }
  }
  return out;
});
ipcMain.handle('sezioni:anno', (_e, nome, anno) => {
  const c = leggiConfig(); c.sezioniAnno = { ...(c.sezioniAnno || {}), [String(nome)]: String(anno) }; salvaConfig(c); return true;
});

// ---------- scorciatoie ----------
ipcMain.handle('scorciatoie', () => leggiConfig().scorciatoie);
ipcMain.on('modifica-config', () => shell.openPath(FILE_CONFIG));

// ---------- appunti (solo in memoria, mai su disco) ----------
let appunti = [], ultimo = clipboard.readText();
setInterval(() => {
  let t; try { t = clipboard.readText(); } catch { return; }
  if (!t || t === ultimo) return;
  ultimo = t;
  if (!t.trim()) return;
  appunti = [t, ...appunti.filter(a => a !== t)].slice(0, 30);
  manda('appunti', appunti);
}, 800);
ipcMain.handle('appunti:lista', () => appunti);
ipcMain.on('appunti:copia', (_e, t) => { ultimo = t; clipboard.writeText(t); });
ipcMain.on('appunti:svuota', () => { appunti = []; manda('appunti', appunti); });

// ---------- stato PC ----------
let cpuPrima = os.cpus();
function cpuUso() {
  const ora = os.cpus(); let idle = 0, tot = 0;
  ora.forEach((c, i) => {
    const a = cpuPrima[i].times, b = c.times;
    const t = (b.user - a.user) + (b.nice - a.nice) + (b.sys - a.sys) + (b.irq - a.irq) + (b.idle - a.idle);
    tot += t; idle += b.idle - a.idle;
  });
  cpuPrima = ora; return tot ? Math.round(100 * (1 - idle / tot)) : 0;
}
function gpu() {
  return new Promise(res => {
    execFile('nvidia-smi', ['--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu', '--format=csv,noheader,nounits'],
      { timeout: 2500, windowsHide: true }, (err, out) => {
        if (err || !out) return res(null);
        const [nome, uso, memUsata, memTot, temp] = out.trim().split('\n')[0].split(',').map(s => s.trim());
        res({ nome, uso: +uso, memUsata: +memUsata, memTot: +memTot, temp: +temp });
      });
  });
}
ipcMain.handle('pc', async () => {
  // se il lettore sensori e acceso usa i suoi dati (niente nvidia-smi = meno lavoro)
  const s = Date.now() - sensoriOra < 6000 && sensori && sensori.gpu ? sensori : null;
  let g = s && s.gpu.uso != null ? null : await gpu();
  if (!g && s) {
    const vram = await gpuVramLeggera();
    g = { nome: s.gpu.nome, uso: s.gpu.uso, temp: s.gpu.temp, memUsata: vram ? vram.u : 0, memTot: vram ? vram.t : 0 };
  }
  return { cpu: cpuUso(), cpuTemp: s && s.cpu ? s.cpu.temp : null, ramUsata: os.totalmem() - os.freemem(), ramTot: os.totalmem(), gpu: g, acceso: os.uptime() };
});
let vramCache = null, vramOra = 0;
function gpuVramLeggera() {   // VRAM ogni 10 secondi al massimo
  if (Date.now() - vramOra < 10000) return Promise.resolve(vramCache);
  vramOra = Date.now();
  return new Promise(res => execFile('nvidia-smi', ['--query-gpu=memory.used,memory.total', '--format=csv,noheader,nounits'], { timeout: 2500, windowsHide: true },
    (err, out) => { if (err || !out) return res(vramCache); const [u, t] = out.trim().split(',').map(Number); vramCache = { u, t }; res(vramCache); }));
}

// ---------- musica (controlli multimediali di Windows) ----------
function avviaMusica() {
  mediaProc = spawn('powershell.exe', ['-NoLogo', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', path.join(__dirname, 'musica.ps1')],
    { windowsHide: true, stdio: ['pipe', 'pipe', 'ignore'] });
  let buf = '';
  mediaProc.stdout.setEncoding('utf8');
  mediaProc.stdout.on('data', d => {
    buf += d; let i;
    while ((i = buf.indexOf('\n')) >= 0) {
      const riga = buf.slice(0, i).trim(); buf = buf.slice(i + 1);
      if (riga.startsWith('{')) { try { manda('musica', JSON.parse(riga)); } catch {} }
    }
  });
  mediaProc.on('exit', () => { if (!app.isQuitting) setTimeout(avviaMusica, 5000); });
}
// ---------- notifiche di Windows (WhatsApp, Chrome, Outlook...) dentro il notch ----------
// notifiche.ps1 le legge dal Centro notifiche e spegne i banner in basso a destra; alla chiusura del notch li riaccende
let notificheProc = null;
const fileBanner = () => path.join(DATI(), 'banner-spenti.json');
function avviaNotifiche() {
  if (process.argv.includes('--foto') || app.isQuitting || leggiConfig().notifiche_nel_notch === false) return;
  notificheProc = spawn('powershell.exe', ['-NoLogo', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', path.join(__dirname, 'notifiche.ps1'), '-FileBanner', fileBanner()],
    { windowsHide: true, stdio: ['ignore', 'pipe', 'ignore'] });
  let buf = '';
  notificheProc.stdout.setEncoding('utf8');
  notificheProc.stdout.on('data', d => {
    buf += d; let i;
    while ((i = buf.indexOf('\n')) >= 0) {
      const riga = buf.slice(0, i).trim(); buf = buf.slice(i + 1);
      if (!riga.startsWith('{')) continue;
      try { const o = JSON.parse(riga); if (o.id) manda('avviso', o); else if (o.errore) diario('notifiche: ' + o.errore); } catch {}
    }
  });
  notificheProc.on('exit', () => { notificheProc = null; if (!app.isQuitting) setTimeout(avviaNotifiche, 10000); });
}
function riaccendiBanner() {
  try { notificheProc && notificheProc.kill(); } catch {}
  try { require('child_process').spawnSync('powershell.exe', ['-NoLogo', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', path.join(__dirname, 'notifiche.ps1'), '-Ripristina', '-FileBanner', fileBanner()], { windowsHide: true, timeout: 8000 }); } catch {}
}
// clic sulla notifica nel notch: apre l'app che l'ha mandata
ipcMain.on('avviso:apri', (_e, aumid) => {
  aumid = String(aumid || '');
  if (!aumid || aumid.length > 300 || /["<>|\r\n]/.test(aumid)) return;
  spawn('explorer.exe', ['shell:AppsFolder\\' + aumid], { detached: true, stdio: 'ignore' }).unref();
});

ipcMain.on('musica:comando', (_e, c) => { if (mediaProc && mediaProc.stdin.writable) mediaProc.stdin.write(c + '\n'); });

// ---------- Giggio Cerca (Alt+Spazio): programma a parte in tools\Giggio Cerca, lo accende e spegne il notch ----------
const CERCA_DIR = path.join(__dirname, '..', 'Giggio Cerca');
const FILE_IMP_CERCA = path.join(CERCA_DIR, 'dati', 'impostazioni.txt');
let cercaProc = null, cercaStato = null, cercaPartito = 0, cercaErroreAvvisato = '';
function avviaCerca() {
  if (process.argv.includes('--foto') || app.isQuitting) return;
  const ps1 = path.join(CERCA_DIR, 'avvia-cerca.ps1');
  if (!fs.existsSync(ps1)) return;
  cercaPartito = Date.now();
  cercaProc = spawn('powershell.exe', ['-NoLogo', '-NoProfile', '-NonInteractive', '-STA', '-WindowStyle', 'Hidden', '-ExecutionPolicy', 'Bypass', '-File', ps1, '--sottofondo'],
    { windowsHide: true, stdio: 'ignore' });
  // se esce subito (per esempio era gia acceso) riprova fra un minuto, altrimenti fra 5 secondi
  cercaProc.on('exit', () => { cercaProc = null; if (!app.isQuitting) setTimeout(avviaCerca, Date.now() - cercaPartito < 15000 ? 60000 : 5000); });
}
function comandoCerca(c) {
  return new Promise(ok => {
    const net = require('net');
    const s = net.connect('\\\\.\\pipe\\GiggioCerca.Finestra');
    let risp = '';
    const fine = () => { try { s.destroy(); } catch {} ok(risp.trim()); };
    s.setEncoding('utf8');
    s.setTimeout(3000, fine);
    s.on('connect', () => s.write(c + '\n'));
    s.on('data', d => { risp += d; if (risp.includes('\n')) fine(); });
    s.on('error', () => ok(''));
  });
}
function riceviStatoCerca(s) {
  cercaStato = s;
  manda('cerca', s);
  if (s && s.errore && s.errore !== cercaErroreAvvisato) {
    cercaErroreAvvisato = s.errore;
    notifica('🔍 Giggio Cerca', s.errore + ' (scheda Cerca del notch)', true);
  }
  if (s && !s.errore) cercaErroreAvvisato = '';
}
ipcMain.handle('cerca', () => cercaStato);
ipcMain.handle('cerca:comando', async (_e, c) => {
  if (!['mostra', 'rifai', 'stato'].includes(c)) return null;
  const r = await comandoCerca(c);
  if (c === 'stato' && r.startsWith('{')) { try { riceviStatoCerca(JSON.parse(r)); } catch {} }
  return r;
});
// ---------- ricerca dentro il notch (i risultati li dà Giggio Cerca, che li chiede all'Indice) ----------
let cercaTastiera = false;   // notch aperto con Alt+Spazio: ha la tastiera e non si chiude quando il mouse è lontano
function apriCercaTastiera() {
  if (!win || win.isDestroyed()) return;
  if (cercaTastiera && win.isFocused()) { manda('cerca:chiudi'); return; }   // secondo Alt+Spazio: chiude
  cercaTastiera = true;
  win.focus(); win.webContents.focus();
  manda('cerca:apri');
}
ipcMain.on('cerca:tastiera', (_e, acceso) => {
  cercaTastiera = !!acceso;
  if (!acceso && win && !win.isDestroyed()) { win.setIgnoreMouseEvents(true, { forward: true }); if (win.isFocused()) win.blur(); }
});
function maniglia() { try { return win.getNativeWindowHandle().readBigInt64LE(0).toString(); } catch { return '0'; } }
ipcMain.handle('cerca:cerca', async (_e, { testo, filtro, da, quanti }) => {
  const pulito = v => String(v ?? '').replace(/[\t\r\n]/g, ' ');
  const r = await comandoCerca(['cerca', Number(filtro) | 0, Number(da) | 0, Number(quanti) | 0 || 60, pulito(testo)].join('\t'));
  if (!r) return { errore: 'Giggio Cerca non risponde (si sta avviando?)' };
  try { return JSON.parse(r); } catch { return { errore: 'risposta strana da Giggio Cerca' }; }
});
ipcMain.handle('cerca:azione', async (_e, { tipo, k, p }) => {
  if (!['apri', 'cartella', 'anteprima', 'anteprima-segui', 'anteprima-chiudi'].includes(tipo)) return false;
  const pulito = v => String(v ?? '').replace(/[\t\r\n]/g, ' ');
  const primo = tipo.startsWith('anteprima') ? maniglia() : pulito(k);
  await comandoCerca(tipo === 'anteprima-chiudi' ? tipo : [tipo, primo, pulito(p)].join('\t'));
  return true;
});
const iconeCerca = new Map();
ipcMain.handle('cerca:icona', async (_e, { p, cartella }) => {
  const ext = cartella ? '<cartella>' : (path.extname(p).toLowerCase() || '<nessuna>');
  const unica = ['.exe', '.lnk', '.ico', '.url'].includes(ext);   // iconeCerca diverse per ogni file
  const chiave = unica ? p : ext;
  if (iconeCerca.has(chiave)) return iconeCerca.get(chiave);
  let url = '';
  try { url = (await app.getFileIcon(p, { size: 'small' })).toDataURL(); } catch {}
  if (iconeCerca.size > 400) iconeCerca.clear();
  iconeCerca.set(chiave, url);
  return url;
});

ipcMain.handle('cerca:imposta', (_e, { chiave, valore }) => {
  const permesse = { cerca_acceso: /^[01]$/, sopra_giochi: /^[01]$/, anteprima_accesa: /^[01]$/, nel_notch: /^[01]$/, tasti: /^((Ctrl|Alt|Shift|Win)\+){1,3}(Spazio|[A-Z0-9]|F\d{1,2})$/ };
  valore = String(valore);
  if (!permesse[chiave] || !permesse[chiave].test(valore)) return false;
  let righe = [];
  try { righe = fs.readFileSync(FILE_IMP_CERCA, 'utf8').split(/\r?\n/); } catch {}
  let trovata = false;
  righe = righe.map(r => { if (r.split('=')[0].trim().toLowerCase() === chiave) { trovata = true; return chiave + '=' + valore; } return r; });
  if (!trovata) righe.splice(righe.length && righe[righe.length - 1] === '' ? righe.length - 1 : righe.length, 0, chiave + '=' + valore);
  fs.mkdirSync(path.dirname(FILE_IMP_CERCA), { recursive: true });
  fs.writeFileSync(FILE_IMP_CERCA, righe.join('\r\n'));
  setTimeout(() => comandoCerca('stato').then(r => { if (r.startsWith('{')) try { riceviStatoCerca(JSON.parse(r)); } catch {} }), 4000);
  return true;
});

// ---------- avvisi di Claude (hook HTTP di Claude Code) ----------
const sessioni = new Map();   // session_id -> { stato, titolo, cartella, quando, messaggio }
function traduci(m) {
  if (!m) return 'Ti aspetta';
  let r = m.match(/permission to use (.+)$/i);
  if (r) return 'Chiede il permesso per usare ' + r[1];
  if (/waiting for your input/i.test(m)) return 'Aspetta una tua risposta';
  if (/needs your (attention|approval)/i.test(m)) return 'Ha bisogno di te';
  return m;
}
function aggiornaClaude(ev, fonte = 'claude') {   // fonte: 'claude' (Claude Code) o 'chatgpt' (app ChatGPT / Codex)
  const id = fonte + ':' + (ev.session_id || 'sessione');
  const s = sessioni.get(id) || { titolo: '', cartella: '', stato: 'fermo', fonte };
  const nome = ev.hook_event_name;
  if (ev.cwd) s.cartella = path.basename(ev.cwd);
  if (nome === 'UserPromptSubmit' && ev.prompt) s.titolo = ev.prompt.replace(/\s+/g, ' ').slice(0, 80);
  let avviso = null;
  switch (nome) {
    case 'UserPromptSubmit': s.stato = 'lavora'; s.messaggio = ''; break;
    case 'PreToolUse': case 'PostToolUse': s.stato = 'lavora'; s.messaggio = ev.tool_name ? 'Usa ' + ev.tool_name : ''; break;
    case 'PermissionRequest': s.stato = 'aspetta'; s.messaggio = 'Chiede il permesso' + (ev.tool_name ? ' per ' + ev.tool_name : ''); avviso = 'aspetta'; break;
    case 'Notification': s.stato = 'aspetta'; s.messaggio = traduci(ev.message); avviso = 'aspetta'; break;
    case 'Stop': s.stato = 'finito'; s.messaggio = 'Ha finito'; avviso = 'finito'; break;
    case 'StopFailure': s.stato = 'errore'; s.messaggio = 'Si è fermato per un errore'; avviso = 'errore'; break;
    case 'Interrupt': s.stato = 'finito'; s.messaggio = 'Interrotto'; break;
    case 'SessionEnd': sessioni.delete(id); manda('claude', { sessioni: [...sessioni.values()] }); return;
    default: return;
  }
  s.quando = Date.now(); s.id = id;
  sessioni.set(id, s);
  manda('claude', { sessioni: [...sessioni.values()], avviso: avviso && { tipo: avviso, testo: s.messaggio, titolo: s.titolo || s.cartella, fonte } });
}
setInterval(() => {   // pulizia: sessioni ferme da più di 3 ore
  const limite = Date.now() - 3 * 3600e3;
  for (const [k, v] of sessioni) if (v.quando < limite) sessioni.delete(k);
}, 600e3);
ipcMain.handle('claude:lista', () => [...sessioni.values()]);
ipcMain.on('claude:togli', (_e, id) => { sessioni.delete(id); manda('claude', { sessioni: [...sessioni.values()] }); });

// ---------- notifiche di Windows (piccole, in basso a destra) ----------
const notificheAperte = new Set();
function preparaNotifiche() {   // Windows mostra le notifiche solo se c'e un collegamento nel menu Start con lo stesso nome
  try {
    const lnk = path.join(app.getPath('appData'), 'Microsoft', 'Windows', 'Start Menu', 'Programs', 'Giggio Notch.lnk');
    const ico = fs.existsSync(path.join(__dirname, 'icona.ico')) ? path.join(__dirname, 'icona.ico') : process.execPath;
    let ok = false; try { const l = shell.readShortcutLink(lnk); ok = l.appUserModelId === AUMID && (l.icon || '').toLowerCase() === ico.toLowerCase(); } catch {}
    if (!ok) shell.writeShortcutLink(lnk, fs.existsSync(lnk) ? 'replace' : 'create', { target: process.execPath, args: '"' + __dirname + '"', appUserModelId: AUMID, description: 'Giggio Notch', icon: ico, iconIndex: 0 });
  } catch {}
}
app.whenReady().then(preparaNotifiche);
function notifica(titolo, testo, muta) {
  // dentro il notch; la notifica di Windows solo se la finestra non c'e
  if (win && !win.isDestroyed() && !app.isQuitting) {
    manda('avviso', { id: 'n' + Date.now(), app: 'Giggio Notch', proprio: true, titolo, testo: testo || '', muta: !!muta, ora: new Date().toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' }) });
    return;
  }
  try {
    if (!Notification.isSupported()) return;
    const n = new Notification({ title: titolo, body: testo || '', silent: !!muta, icon: iconaTray() });
    notificheAperte.add(n);
    n.on('click', () => manda('bordo'));
    n.on('close', () => notificheAperte.delete(n));
    n.show();
    setTimeout(() => notificheAperte.delete(n), 120000);
  } catch {}
}
ipcMain.on('notifica', (_e, n) => { if (n && n.titolo) notifica(String(n.titolo), String(n.testo || ''), n.muta); });

// ---------- sveglie (tutti i giorni) ----------
const suonate = {};   // id -> giorno in cui ha gia suonato
function leggiSveglie() {
  const c = leggiConfig();
  if (!c.sveglie && c.sveglia) { c.sveglie = [{ id: 's1', ...c.sveglia }]; delete c.sveglia; salvaConfig(c); }   // vecchia sveglia singola
  return (c.sveglie || []).slice().sort((a, b) => a.ora.localeCompare(b.ora));
}
function giorniDi(s) { return Array.isArray(s.giorni) ? s.giorni : [0, 1, 2, 3, 4, 5, 6]; }   // 0 = domenica
function scriviSveglie(lista) { const c = leggiConfig(); c.sveglie = lista; delete c.sveglia; salvaConfig(c); return leggiSveglie(); }
ipcMain.handle('sveglie', () => leggiSveglie());
ipcMain.handle('sveglie:aggiungi', (_e, ora) => {
  if (!/^\d{2}:\d{2}$/.test(ora)) return leggiSveglie();
  return scriviSveglie([...leggiSveglie(), { id: 's' + Date.now(), ora, attiva: true, giorni: [0, 1, 2, 3, 4, 5, 6] }]);
});
ipcMain.handle('sveglie:cambia', (_e, s) => {
  const lista = leggiSveglie().map(x => x.id !== s.id ? x : { id: x.id, ora: /^\d{2}:\d{2}$/.test(s.ora) ? s.ora : x.ora, attiva: !!s.attiva, giorni: Array.isArray(s.giorni) ? s.giorni.filter(g => g >= 0 && g <= 6) : giorniDi(x) });
  delete suonate[s.id];   // orario nuovo: puo suonare anche oggi
  return scriviSveglie(lista);
});
ipcMain.handle('sveglie:togli', (_e, id) => scriviSveglie(leggiSveglie().filter(x => x.id !== id)));
setInterval(() => {
  const d = new Date(), oggi = d.toDateString(), ora = String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0');
  for (const s of leggiSveglie()) if (s.attiva && s.ora === ora && giorniDi(s).includes(d.getDay()) && suonate[s.id] !== oggi) { suonate[s.id] = oggi; manda('sveglia:suona', s.ora); notifica('⏰ Sveglia delle ' + s.ora, 'Passa il mouse sul notch per spegnerla', true); }
}, 15000);ipcMain.on('via-fuoco', () => { if (win && !win.isDestroyed() && win.isFocused()) win.blur(); });

// ---------- Google Calendar (indirizzo segreto iCal, sola lettura) ----------
const https = require('https');
let impegni = [], calErrore = '', calOra = 0;
function scaricaTesto(url, salti = 0) {
  return new Promise((ok, ko) => {
    if (!/^https:\/\//i.test(url)) return ko(new Error('indirizzo non https'));
    https.get(url, { timeout: 15000, headers: { 'User-Agent': 'GiggioNotch' } }, r => {
      if (r.statusCode >= 300 && r.statusCode < 400 && r.headers.location && salti < 4) { r.resume(); return scaricaTesto(new URL(r.headers.location, url).href, salti + 1).then(ok, ko); }
      if (r.statusCode !== 200) { r.resume(); return ko(new Error('risposta ' + r.statusCode)); }
      let t = ''; r.setEncoding('utf8'); r.on('data', c => { t += c; if (t.length > 2e7) r.destroy(); }); r.on('end', () => ok(t));
    }).on('error', ko).on('timeout', function () { this.destroy(new Error('tempo scaduto')); });
  });
}
function dataIcs(v, params) {
  // 20261214T093000Z | 20261214T093000 (ora locale/TZID) | 20261214 (tutto il giorno)
  const m = /^(\d{4})(\d{2})(\d{2})(?:T(\d{2})(\d{2})(\d{2})(Z)?)?/.exec(v || ''); if (!m) return null;
  const [, a, me, g, h, mi, s, z] = m;
  if (!h) return { d: new Date(+a, +me - 1, +g), tuttoGiorno: true };
  if (z) return { d: new Date(Date.UTC(+a, +me - 1, +g, +h, +mi, +s)), tuttoGiorno: false };
  return { d: new Date(+a, +me - 1, +g, +h, +mi, +s), tuttoGiorno: false };   // TZID: Giggio e in Italia, uso l'ora locale
}
function leggiIcs(testo, nomeCal) {
  const righe = testo.replace(/\r?\n[ \t]/g, '').split(/\r?\n/);
  const eventi = []; let e = null;
  for (const r of righe) {
    if (r === 'BEGIN:VEVENT') { e = { exdate: [] }; continue; }
    if (r === 'END:VEVENT') { if (e) eventi.push(e); e = null; continue; }
    if (!e) continue;
    const i = r.indexOf(':'); if (i < 0) continue;
    const chiave = r.slice(0, i).split(';')[0], val = r.slice(i + 1);
    if (chiave === 'SUMMARY') e.titolo = val.replace(/\\n/g, ' ').replace(/\\([,;\\])/g, '$1');
    else if (chiave === 'LOCATION') e.luogo = val.replace(/\\([,;\\])/g, '$1');
    else if (chiave === 'DTSTART') e.inizio = dataIcs(val);
    else if (chiave === 'DTEND') e.fine = dataIcs(val);
    else if (chiave === 'RRULE') e.rrule = Object.fromEntries(val.split(';').map(p => p.split('=')));
    else if (chiave === 'EXDATE') val.split(',').forEach(x => { const dx = dataIcs(x); if (dx) e.exdate.push(dx.d.getTime()); });
    else if (chiave === 'RECURRENCE-ID') e.ricorrenzaDi = dataIcs(val);
    else if (chiave === 'UID') e.uid = val;
    else if (chiave === 'STATUS') e.stato = val;
  }
  const da = Date.now() - 86400000, a = Date.now() + 8 * 86400000, out = [];
  const spostati = new Set(eventi.filter(x => x.ricorrenzaDi).map(x => x.uid + '|' + x.ricorrenzaDi.d.getTime()));
  const GIORNI = { SU: 0, MO: 1, TU: 2, WE: 3, TH: 4, FR: 5, SA: 6 };
  for (const ev of eventi) {
    if (!ev.inizio || ev.stato === 'CANCELLED') continue;
    const durata = ev.fine ? ev.fine.d - ev.inizio.d : (ev.inizio.tuttoGiorno ? 86400000 : 3600000);
    const metti = t => { if (t + durata >= da && t <= a && !ev.exdate.includes(t) && (ev.ricorrenzaDi || !spostati.has(ev.uid + '|' + t)))
      out.push({ titolo: ev.titolo || '(senza titolo)', luogo: ev.luogo || '', inizio: t, fine: t + durata, tuttoGiorno: ev.inizio.tuttoGiorno, cal: nomeCal }); };
    if (!ev.rrule || ev.ricorrenzaDi) { metti(ev.inizio.d.getTime()); continue; }
    const R = ev.rrule, passo = +(R.INTERVAL || 1), fino = R.UNTIL ? dataIcs(R.UNTIL).d.getTime() : Infinity, max = R.COUNT ? +R.COUNT : Infinity;
    const giorniSett = R.BYDAY && R.FREQ === 'WEEKLY' ? R.BYDAY.split(',').map(x => GIORNI[x.slice(-2)]) : null;
    let n = 0; const base = ev.inizio.d;
    for (let k = 0; k < 2000 && n < max; k++) {
      const d = new Date(base);
      if (R.FREQ === 'DAILY') d.setDate(base.getDate() + k * passo);
      else if (R.FREQ === 'WEEKLY') d.setDate(base.getDate() + k * 7 * passo);
      else if (R.FREQ === 'MONTHLY') d.setMonth(base.getMonth() + k * passo);
      else if (R.FREQ === 'YEARLY') d.setFullYear(base.getFullYear() + k * passo);
      else break;
      const candidati = [];
      if (giorniSett) { const lun = new Date(d); lun.setDate(d.getDate() - ((d.getDay() + 6) % 7));
        for (const gs of giorniSett) { const x = new Date(lun); x.setDate(lun.getDate() + ((gs + 6) % 7)); if (x >= base) candidati.push(x); } candidati.sort((p, q) => p - q); }
      else candidati.push(d);
      let stop = false;
      for (const x of candidati) { const t = x.getTime(); if (t > fino || n >= max) { stop = true; break; } n++; if (t > a) { stop = true; break; } metti(t); }
      if (stop) break;
    }
  }
  return out;
}
async function aggiornaCalendario() {
  const indirizzi = (leggiConfig().calendari || []).filter(Boolean);
  if (!indirizzi.length) { impegni = []; calErrore = ''; manda('calendario', { collegato: false, impegni }); return; }
  const tutti = []; calErrore = '';
  for (const [i, url] of indirizzi.entries()) {
    try { const t = await scaricaTesto(url); const nome = (/X-WR-CALNAME:(.*)/.exec(t) || [])[1] || 'Calendario ' + (i + 1); tutti.push(...leggiIcs(t, nome.trim())); }
    catch (e) { calErrore = 'Non riesco a leggere il calendario (' + e.message + ')'; }
  }
  impegni = tutti.sort((x, y) => x.inizio - y.inizio); calOra = Date.now();
  manda('calendario', { collegato: true, impegni, errore: calErrore });
}
ipcMain.handle('calendario', () => ({ collegato: (leggiConfig().calendari || []).length > 0, impegni, errore: calErrore }));
ipcMain.handle('calendario:collega', async () => {
  const url = clipboard.readText().trim();
  if (!/^https:\/\/calendar\.google\.com\/calendar\/ical\/.+\.ics$/i.test(url)) return { ok: false, msg: 'Negli appunti non c\'è un indirizzo iCal di Google Calendar. Copia l\'"Indirizzo segreto in formato iCal" e riprova.' };
  const c = leggiConfig(); c.calendari = [...new Set([...(c.calendari || []), url])]; salvaConfig(c);
  clipboard.clear();   // l'indirizzo e segreto: non lo lascio negli appunti
  appunti = appunti.filter(a => a !== url); manda('appunti', appunti);
  await aggiornaCalendario();
  return { ok: !calErrore, msg: calErrore || 'Collegato!' };
});
ipcMain.handle('calendario:scollega', async () => { const c = leggiConfig(); c.calendari = []; salvaConfig(c); await aggiornaCalendario(); return true; });
ipcMain.on('calendario:impostazioni', () => shell.openExternal('https://calendar.google.com/calendar/r/settings'));
ipcMain.on('calendario:aggiorna', () => { if (Date.now() - calOra > 60000) aggiornaCalendario(); });
setInterval(aggiornaCalendario, 10 * 60000);

// ---------- sensori, gioco e ventole (dati dal lettore da amministratore sensori.ps1) ----------
let sensori = null, sensoriOra = 0, vista = { aperto: false, scheda: '' }, comandiVentole = [];
ipcMain.on('vista', (_e, v) => { vista = v; });
ipcMain.on('ventola', (_e, c) => { comandiVentole = comandiVentole.filter(x => x.id !== c.id); comandiVentole.push(c); });
ipcMain.handle('sensori', () => (Date.now() - sensoriOra < 8000 ? sensori : null));
function riceviSensori(d) {
  if (d.leggero) { if (sensori && sensori.gioco) { sensori = { ...sensori, gioco: null, fps: null }; manda('sensori', sensori); } }
  else { sensori = d; manda('sensori', d); }
  sensoriOra = Date.now();
  const inGioco = !!(d && d.gioco);
  const risposta = {
    serve: inGioco || (vista.aperto && vista.scheda === 'pc'),
    serveVentole: vista.aperto && vista.scheda === 'pc',
    ventole: comandiVentole
  };
  comandiVentole = [];
  return risposta;
}

function avviaServer() {
  http.createServer((req, res) => {
    if (req.method === 'POST' && req.url.startsWith('/sensori')) {
      let corpo = '';
      req.on('data', c => { corpo += c; if (corpo.length > 2e6) req.destroy(); });
      req.on('end', () => {
        let r = {};
        try { r = riceviSensori(JSON.parse(corpo.replace(/^﻿/, ''))); } catch {}
        res.writeHead(200, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(r));
      });
      return;
    }
    if (req.method === 'POST' && req.url === '/cerca/apri') {   // Alt+Spazio ricevuto da Giggio Cerca
      req.resume(); res.writeHead(200); res.end('ok'); apriCercaTastiera(); return;
    }
    if (req.method === 'POST' && req.url.startsWith('/cerca')) {
      let corpo = '';
      req.on('data', c => { corpo += c; if (corpo.length > 1e5) req.destroy(); });
      req.on('end', () => { res.writeHead(200); res.end('ok'); try { riceviStatoCerca(JSON.parse(corpo.replace(/^﻿/, ''))); } catch {} });
      return;
    }
    if (req.method !== 'POST') { res.writeHead(200); return res.end('Giggio Notch'); }
    let corpo = '';
    req.on('data', c => { corpo += c; if (corpo.length > 2e6) req.destroy(); });
    req.on('end', () => {
      res.writeHead(200, { 'Content-Type': 'application/json' }); res.end('{}');
      try { aggiornaClaude(JSON.parse(corpo.replace(/^\uFEFF/, '')), req.url.startsWith('/codex') ? 'chatgpt' : 'claude'); } catch {}
    });
  }).on('error', e => console.error('server', e.message)).listen(PORTA_CLAUDE, '127.0.0.1');
}

// ---------- aggiornamento automatico da GitHub ----------
// Solo sui PC dove il notch e stato installato col pacchetto (c'e versione.json). Sul PC di sviluppo non c'e: niente aggiornamenti.
// La logica sta in aggiorna.js (si prova anche da sola con node).
let aggiornando = false, avvisatoInstallatore = '';
async function controllaAggiornamento() {
  if (aggiornando) return;
  aggiornando = true;
  try {
    const r = await require('./aggiorna.js').aggiorna(__dirname);
    if (r.stato === 'installatore' && avvisatoInstallatore !== r.versione) {
      avvisatoInstallatore = r.versione;
      notifica('⬆️ Giggio Notch ' + r.versione, 'Questo aggiornamento va installato a mano: scarica lo zip da GitHub ed esegui INSTALLA.bat.');
      shell.openExternal(r.pagina);
    }
    if (r.stato === 'aggiornato') {
      notifica('⬆️ Giggio Notch aggiornato', 'Versione ' + r.versione + (r.note ? ': ' + r.note : ''), true);
      setTimeout(() => { app.relaunch(); app.quit(); }, 2500);
    }
  } catch (e) {
    try { fs.appendFileSync(path.join(DATI(), 'aggiornamenti.log'), new Date().toISOString() + ' ' + e.message + '\n'); } catch {}
  } finally { aggiornando = false; }
}
// ---------- avvio ----------
app.whenReady().then(() => {
  creaFinestra(); creaTray(); avviaServer(); avviaMusica(); setTimeout(avviaNotifiche, 2000); setTimeout(aggiornaCalendario, 3000); setTimeout(avviaCerca, 4000);
  if (!process.argv.includes('--foto')) { setTimeout(controllaAggiornamento, 60000); setInterval(controllaAggiornamento, 6 * 3600e3); }
  // controllo: "electron . --foto" salva una foto chiuso e una aperto, poi esce (niente mouse)
  if (process.argv.includes('--foto')) win.webContents.once('did-finish-load', async () => {
    const attesa = ms => new Promise(r => setTimeout(r, ms));
    const scatta = async nome => fs.writeFileSync(path.join(DATI(), nome), (await win.webContents.capturePage()).toPNG());
    await attesa(2500); await scatta('foto-chiuso.png');
    manda('avviso', { id: 1, app: 'WhatsApp', aumid: 'prova', titolo: 'Marco', testo: 'Ciao! Ti ho mandato le clip dello shooting, quando puoi dai un’occhiata e dimmi cosa ne pensi', ora: '11:42', muta: true });
    manda('avviso', { id: 2, app: 'Chrome', aumid: 'prova2', titolo: 'Nuovo messaggio', testo: 'Seconda notifica in coda', ora: '11:42', muta: true });
    await attesa(1500); await scatta('foto-avviso.png');
    await win.webContents.executeJavaScript('chiudiAvviso(); 1'); await attesa(1200); await scatta('foto-avviso2.png');
    await win.webContents.executeJavaScript('chiudiAvviso(); 1'); await attesa(1200);
    manda('cerca', { voci: 2783865, tipo: 'indice', memIndice: 120 * 1048576, memCerca: 60 * 1048576, dischi: 'C:aggiornato:2783865:5,7:' + new Date().toISOString().slice(0, 19), tasti: 'Alt+Spazio', acceso: true, sopraGiochi: false, anteprima: true, quicklook: true, errore: '' });
    await win.webContents.executeJavaScript(`box.classList.add('aperto'); mostraScheda('cerca'); 1`); await attesa(1500); await scatta('foto-cerca.png');
    await win.webContents.executeJavaScript(`casella.value = 'giggio notch'; cercaOra(false); 1`); await attesa(1800); await scatta('foto-cerca-risultati.png');
    await win.webContents.executeJavaScript(`listaCerca.focus(); muovi(2); 1`); await attesa(500); await scatta('foto-cerca-scelta.png');
    await win.webContents.executeJavaScript(`casella.value = ''; cercaOra(false); 1`);
    // sessioni finte per la foto della scheda AI (restano solo in questa copia del notch)
    aggiornaClaude({ session_id: 'f1', hook_event_name: 'UserPromptSubmit', prompt: 'Sistema il report di fine mese', cwd: 'C:\\x\\Report' });
    aggiornaClaude({ session_id: 'f2', hook_event_name: 'Stop', cwd: 'C:\\x\\Giggio Notch' });
    aggiornaClaude({ session_id: 'f3', hook_event_name: 'UserPromptSubmit', prompt: 'Scrivi la mail per il fornitore', cwd: 'C:\\x\\Mail' }, 'chatgpt');
    aggiornaClaude({ session_id: 'f3', hook_event_name: 'PermissionRequest', tool_name: 'shell', cwd: 'C:\\x\\Mail' }, 'chatgpt');
    for (const s of ['tempo', 'pc', 'musica', 'claude', 'file', 'app']) {
      await win.webContents.executeJavaScript(`box.classList.add('aperto'); mostraScheda('${s}'); 1`);
      await attesa(s === 'pc' ? 5000 : 1800); await scatta(`foto-${s}.png`);
    }
    fs.writeFileSync(path.join(DATI(), 'sensori-ricevuti.json'), JSON.stringify({ eta: Date.now() - sensoriOra, sensori }, null, 1));
    // pillola gioco e scheda ventole con dati di prova
    riceviSensori({ gioco: { nome: 'Cyberpunk 2077', exe: 'Cyberpunk2077' }, fps: 144, cpu: { uso: 46, temp: 71 }, gpu: { uso: 97, temp: 68, nome: 'RTX 5060' },
      ventole: [{ id: '/lpc/0/control/0', nome: 'Fan #1', dove: 'Scheda madre', percentuale: 45, giri: 1180, comandabile: true, manuale: false },
                { id: '/gpu/0/control/0', nome: 'GPU Fan', dove: 'RTX 5060', percentuale: 70, giri: 2100, comandabile: true, manuale: true },
                { id: '/lpc/0/fan/2', nome: 'Fan #3', dove: 'Scheda madre', giri: 900, comandabile: false }] });
    // sezioni clienti e cartelle delle app (cartella finta: non tocca config.json)
    await win.webContents.executeJavaScript("mostraScheda('file'); 1"); await attesa(2500);
    await win.webContents.executeJavaScript("sezioneScelta = 'Grezzi'; disegnaSezione(); 1"); await attesa(600); await scatta('foto-file-grezzi.png');
    await win.webContents.executeJavaScript("sezioneScelta = 'Scorciatoie'; disegnaSezione(); mostraScheda('app'); 1"); await attesa(1800);
    await win.webContents.executeJavaScript("const L = ultimaListaApp.slice(0, 6).map((x, i) => ({ ...x, i })); L.push({ nome: 'Clienti', cartella: true, i: 6, app: ultimaListaApp.slice(6, 9).map((x, j) => ({ ...x, i: j })) }); window.__L = L; cartellaAperta = null; disegnaApp(L); 1");
    await attesa(800); await scatta('foto-app-cartella.png');
    await win.webContents.executeJavaScript("cartellaAperta = 6; disegnaApp(window.__L); 1"); await attesa(800); await scatta('foto-app-dentro.png');
    await win.webContents.executeJavaScript("const ib = document.querySelector('.indietro'); ib.classList.add('esci'); ib.textContent = '‹ Lascia qui per toglierla'; 1"); await attesa(500); await scatta('foto-app-esci.png');
    await win.webContents.executeJavaScript("cartellaAperta = null; 1");
    await win.webContents.executeJavaScript("mostraScheda('pc'); 1"); await attesa(1500); await scatta('foto-pc-ventole.png');
    await win.webContents.executeJavaScript("chiudi(); 1"); await attesa(1500); await scatta('foto-gioco.png');
    riceviSensori({ leggero: true, gioco: null });
    await win.webContents.executeJavaScript("avviaTimer(25 * 60); 1"); await attesa(1500); await scatta('foto-timer.png');
    await win.webContents.executeJavaScript("box.classList.add('aperto'); mostraScheda('tempo'); 1"); await attesa(1200); await scatta('foto-tempo-timer.png');
    await win.webContents.executeJavaScript("azzeraTimer(); chiudi(); programmaNascondi(1500); 1"); await attesa(3000); await scatta('foto-nascosto.png');
    fs.writeFileSync(path.join(DATI(), 'stato-nascosto.txt'), String(await win.webContents.executeJavaScript("box.className")));
    manda('bordo'); await attesa(1200); await scatta('foto-ricompare.png');
    await win.webContents.executeJavaScript("sveglie = [{ id: 'a', ora: '07:30', attiva: true, giorni: [1,2,3,4,5] }, { id: 'b', ora: '13:00', attiva: false }, { id: 'c', ora: '18:45', attiva: true, giorni: [1,3,5] }]; disegnaSveglie(); box.classList.add('aperto'); mostraScheda('tempo'); 1"); await attesa(1200); await scatta('foto-sveglia.png');
    await win.webContents.executeJavaScript("chiudi(); 1"); await attesa(800); manda('sveglia:suona', '07:30'); await attesa(1500); await scatta('foto-sveglia-suona.png');
    fs.writeFileSync(path.join(DATI(), 'stato-sveglia.txt'), String(await win.webContents.executeJavaScript("fermaSveglia(); box.className + ' / suono: ' + suonoSveglia")));
    app.exit(0);
  });
});
app.on('before-quit', () => { app.isQuitting = true; clearInterval(controlloMouse); riaccendiBanner(); try { mediaProc && mediaProc.kill(); } catch {} try { cercaProc && cercaProc.kill(); } catch {} });
app.on('window-all-closed', e => e.preventDefault());
