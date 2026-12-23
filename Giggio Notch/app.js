// Giggio Notch - interfaccia
const $ = s => document.querySelector(s);
const N = window.notch;
const box = $('#notch');

let dentro = false, timerApri, timerChiudi, timerSbircia;
let statoClaude = [], musica = { c: false }, fileCount = 0, sbirciaTesto = '';

// ---------- apri / chiudi al passaggio del mouse ----------
function sopraNotch(x, y) {
  const r = box.getBoundingClientRect();
  if (box.classList.contains('nascosto')) return false;
  return x >= r.left && x <= r.right && y >= r.top && y <= r.bottom;   // solo la pillola: sopra e intorno i clic passano
}
function apri() { clearTimeout(timerChiudi); rimettiAvviso(); box.classList.remove('sbircia'); box.classList.add('aperto'); aggiornaScheda(); N.vista({ aperto: true, scheda }); battito(); }
function chiudi(forza) { if (typeof tastiera !== 'undefined' && tastiera && forza !== true) return; box.classList.remove('aperto', 'trascina'); aggiornaBarra(); N.vista({ aperto: false, scheda }); battito(); programmaNascondi(); if (codaAvvisi.length && !avvisoOra) setTimeout(prossimoAvviso, 450); if (document.activeElement && document.activeElement !== document.body) document.activeElement.blur(); N.viaFuoco(); }

// ---------- sparire dopo un po' / ricomparire dal bordo alto ----------
let timerNascondi;
const ATTESA_NASCONDI = 4000;
function mostraNotch() { clearTimeout(timerNascondi); box.classList.remove('nascosto'); }
function programmaNascondi(ms = ATTESA_NASCONDI) {
  clearTimeout(timerNascondi);
  timerNascondi = setTimeout(() => {
    const occupato = dentro || contaDrag > 0 || ['aperto', 'sbircia', 'trascina', 'avviso'].some(c => box.classList.contains(c));
    if (sens && sens.gioco) return;                 // in gioco la striscia FPS resta
    if (occupato) return programmaNascondi(ms);
    box.classList.add('nascosto'); N.diario('nascosto');
  }, ms);
}
N.su('bordo', () => {
  N.diario('ricevuto, prima: ' + box.className);
  mostraNotch(); programmaNascondi();
  setTimeout(() => { const r = box.getBoundingClientRect(); N.diario('dopo: ' + box.className + ' | pillola ' + Math.round(r.left) + ',' + Math.round(r.top) + ' ' + Math.round(r.width) + 'x' + Math.round(r.height) + ' | visibile=' + document.visibilityState); }, 700);
});

document.addEventListener('mousemove', e => {
  const sopra = sopraNotch(e.clientX, e.clientY);
  if (sopra && !dentro) {
    dentro = true; N.mouse(true); mostraNotch();
    if (suonoSveglia) { fermaSveglia(); return; }
    clearTimeout(timerChiudi);
    if (box.classList.contains('avviso')) { fermaAvviso(true); return; }
    timerApri = setTimeout(apri, 140);
  } else if (!sopra && dentro) {
    dentro = false; N.mouse(false);
    clearTimeout(timerApri);
    if (box.classList.contains('avviso')) { fermaAvviso(false); return; }
    timerChiudi = setTimeout(chiudi, 380);
  }
});
N.su('fuori', () => {
  if (contaDrag > 0) return;
  dentro = false; N.mouse(false); clearTimeout(timerApri);
  if (box.classList.contains('avviso')) { fermaAvviso(false); return; }
  timerChiudi = setTimeout(chiudi, 380);
});
document.addEventListener('mouseleave', () => {
  if (!dentro) return;
  dentro = false; N.mouse(false); clearTimeout(timerApri);
  timerChiudi = setTimeout(chiudi, 380);
});

// ---------- schede ----------
let scheda = 'musica';
document.querySelectorAll('#schede button').forEach(b => b.addEventListener('click', () => mostraScheda(b.dataset.s)));
function mostraScheda(s) {
  scheda = s;
  document.querySelectorAll('#schede button').forEach(b => b.classList.toggle('attiva', b.dataset.s === s));
  document.querySelectorAll('.scheda').forEach(el => el.classList.toggle('attiva', el.id === 's-' + s));
  aggiornaScheda();
  N.vista({ aperto: box.classList.contains('aperto'), scheda: s });
  battito();
}
function aggiornaScheda() {
  if (scheda === 'pc') { aggiornaPC(); disegnaVentole(); }
  if (scheda === 'file') { caricaFile(); caricaScorciatoie(); }
  if (scheda === 'app') caricaApp();
  if (scheda === 'tempo') { disegnaTempo(); disegnaAgenda(); N.calendario.aggiorna(); }
  if (scheda === 'cerca') { disegnaCerca(); N.cerca.comando('stato'); }
}

// ---------- barra chiusa ----------
function hhmm() { const d = new Date(); return d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' }); }
function statoPrincipale() {
  const ordine = ['aspetta', 'errore', 'lavora', 'finito'];
  for (const o of ordine) if (statoClaude.some(s => s.stato === o)) return o;
  return '';
}
function aggiornaBarra() {
  const st = statoPrincipale();
  $('#b-claude').className = 'pallino ' + st;
  ['lavora', 'aspetta', 'finito', 'errore'].forEach(s => box.classList.toggle('luce-' + s, s === st));
  $('#n-claude').className = 'mini ' + st;
  let t;
  if (box.classList.contains('sbircia')) t = sbirciaTesto;
  else if (st === 'aspetta') t = nomeAI(statoClaude.find(s => s.stato === 'aspetta')) + ' ti aspetta';
  else if (timer.fine || timer.pausa) t = '⏱ ' + mmss(restante()) + (timer.pausa ? ' (pausa)' : '');
  else if (st === 'lavora') t = nomeAI(statoClaude.find(s => s.stato === 'lavora')) + ' sta lavorando…';
  else if (prossimo()) t = testoProssimo(prossimo());
  else if (musica.c && musica.suona && musica.titolo) t = musica.titolo;
  else t = hhmm();
  $('#b-testo').textContent = t;
  const g = !!(sens && sens.gioco);
  $('#b-testo').hidden = g; $('#b-gioco').hidden = !g;
  $('#b-musica').hidden = g || !(musica.c && musica.suona);
  $('#b-file').hidden = g || fileCount === 0;
  if (g) $('#b-cover').hidden = true;
  $('#b-file').textContent = fileCount + (fileCount === 1 ? ' file' : ' file');
  $('#ora').textContent = hhmm();
}
setInterval(aggiornaBarra, 15000);

function sbircia(testo, durata = 7000) {
  if (box.classList.contains('aperto') || box.classList.contains('avviso')) return;
  sbirciaTesto = testo; mostraNotch();
  box.classList.add('sbircia'); aggiornaBarra();
  clearTimeout(timerSbircia);
  timerSbircia = setTimeout(() => { box.classList.remove('sbircia'); aggiornaBarra(); programmaNascondi(); }, durata);
}

// ---------- notifiche dentro il notch (WhatsApp, Chrome, sveglie...) ----------
const codaAvvisi = [];
let avvisoOra = null, timerAvviso, avvisoFermo = false;
const DURATA_AVVISO = 6500;
const COLORI_APP = ['#6d5dfc', '#30d158', '#ff9f0a', '#0a84ff', '#ff453a', '#bf5af2', '#ff375f', '#64d2ff'];
const COLORI_NOTI = { whatsapp: '#25D366', chrome: '#4285F4', outlook: '#0F6CBD', teams: '#5B5FC7', telegram: '#2AABEE', gmail: '#EA4335', spotify: '#1ED760', acrobat: '#E5252A', asana: '#F06A6A', canva: '#7D2AE8', capcut: '#111' };
const coloreApp = s => { const k = Object.keys(COLORI_NOTI).find(x => String(s).toLowerCase().includes(x)); if (k) return COLORI_NOTI[k]; let h = 0; for (const c of String(s)) h = (h * 31 + c.charCodeAt(0)) >>> 0; return COLORI_APP[h % COLORI_APP.length]; };
N.su('avviso', a => {
  if (!a || (!a.titolo && !a.testo)) return;
  codaAvvisi.push(a);
  if (codaAvvisi.length > 30) codaAvvisi.shift();
  // suono tolto su richiesta di Giggio (23/12): le notifiche arrivano in silenzio
  if (avvisoOra) contaAltre(); else prossimoAvviso();
});
function contaAltre() { const n = codaAvvisi.length; $('#av-altre').hidden = !n; $('#av-altre').textContent = '+' + n; }
function prossimoAvviso() {
  if (avvisoOra || box.classList.contains('aperto') || box.classList.contains('trascina')) return;
  const a = codaAvvisi.shift();
  if (!a) return;
  avvisoOra = a;
  const ic = $('#av-icona'); ic.innerHTML = ''; ic.style.background = '';
  if (a.icona && a.icona.startsWith('data:image/')) { const im = new Image(); im.src = a.icona; ic.append(im); }
  else if (a.proprio) { ic.style.background = 'linear-gradient(180deg,#2a2a31,#121215)'; ic.innerHTML = '<svg viewBox="0 0 42 42" width="42" height="42"><rect x="7" y="16" width="28" height="10" rx="5" fill="#f5f5f7"/><circle cx="29.5" cy="21" r="2.6" fill="#ffc850"/></svg>'; }
  else { ic.style.background = coloreApp(a.app || a.aumid); ic.textContent = (a.app || '?').trim().charAt(0).toUpperCase(); }
  $('#av-app').textContent = a.app || '';
  $('#av-ora').textContent = a.ora || '';
  $('#av-titolo').textContent = a.titolo || a.app || '';
  $('#av-testo').textContent = a.testo || '';
  $('#av-testo').hidden = !a.testo;
  contaAltre();
  mostraNotch();
  clearTimeout(timerSbircia); box.classList.remove('sbircia');
  box.classList.add('avviso');
  N.diario('avviso: ' + (a.app || '') + ' | ' + (a.titolo || ''));
  clearTimeout(timerAvviso);
  if (!avvisoFermo) timerAvviso = setTimeout(chiudiAvviso, DURATA_AVVISO);
}
function chiudiAvviso() {
  clearTimeout(timerAvviso);
  avvisoOra = null; avvisoFermo = false;
  box.classList.remove('avviso');
  if (codaAvvisi.length) setTimeout(prossimoAvviso, 380);
  else { aggiornaBarra(); programmaNascondi(); }
}
// mouse sopra: l'avviso resta; mouse via: si chiude poco dopo
function fermaAvviso(sopra) {
  avvisoFermo = sopra; clearTimeout(timerAvviso);
  if (!sopra && avvisoOra) timerAvviso = setTimeout(chiudiAvviso, 2200);
}
// il pannello si apre (Alt+Spazio, sveglia...): l'avviso torna in testa alla coda
function rimettiAvviso() {
  if (!avvisoOra) return;
  clearTimeout(timerAvviso); codaAvvisi.unshift(avvisoOra); avvisoOra = null; avvisoFermo = false;
  box.classList.remove('avviso');
}
$('#avviso').addEventListener('click', () => {
  const a = avvisoOra; if (!a) return;
  if (a.proprio) { chiudiAvviso(); apri(); return; }
  if (a.aumid) N.apriAvviso(a.aumid);
  chiudiAvviso();
});
$('#av-x').addEventListener('click', e => { e.stopPropagation(); chiudiAvviso(); });
// suono leggero all'arrivo (con i banner di Windows spenti non suonano piu loro)
let audioCtx;
function dlin() {
  try {
    audioCtx = audioCtx || new AudioContext();
    const t = audioCtx.currentTime;
    [[880, 0], [1318.5, 0.09]].forEach(([f, d]) => {
      const o = audioCtx.createOscillator(), g = audioCtx.createGain();
      o.type = 'sine'; o.frequency.value = f;
      g.gain.setValueAtTime(0.0001, t + d); g.gain.exponentialRampToValueAtTime(0.09, t + d + 0.015); g.gain.exponentialRampToValueAtTime(0.0001, t + d + 0.35);
      o.connect(g).connect(audioCtx.destination); o.start(t + d); o.stop(t + d + 0.4);
    });
  } catch {}
}

// ---------- vaschetta file ----------
const ICONA_CARTELLA = 'data:image/svg+xml;utf8,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48"><defs><linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#c4b5fd"/><stop offset="1" stop-color="#7c5cf6"/></linearGradient></defs><path d="M4 12a4 4 0 0 1 4-4h10l4 4h18a4 4 0 0 1 4 4v20a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4z" fill="#6d5dfc"/><path d="M4 17a3 3 0 0 1 3-3h34a3 3 0 0 1 3 3v19a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4z" fill="url(#g)"/></svg>');
function misura(b) {
  if (!b) return '';
  const u = ['B', 'KB', 'MB', 'GB', 'TB']; let i = 0;
  while (b >= 1024 && i < u.length - 1) { b /= 1024; i++; }
  return b.toFixed(i > 1 ? 1 : 0) + ' ' + u[i];
}
function disegnaFile(lista) {
  fileCount = lista.length;
  const el = $('#elenco-file'); el.innerHTML = '';
  $('#vuota').hidden = lista.length > 0;
  let tot = 0;
  for (const f of lista) {
    tot += f.cartella ? 0 : f.dimensione;
    const d = document.createElement('div');
    d.className = 'file' + (f.esiste ? '' : ' manca');
    d.draggable = f.esiste;
    d.title = f.percorso + (f.esiste ? '' : '\n(non trovato)') + '\nDoppio clic: apri · Clic destro: mostra nella cartella';
    const img = document.createElement('img'); img.src = f.cartella ? ICONA_CARTELLA : f.icona;
    const nome = document.createElement('span'); nome.textContent = f.nome;
    const x = document.createElement('button'); x.className = 'x'; x.textContent = '✕'; x.title = 'Togli dalla vaschetta';
    x.addEventListener('click', async ev => { ev.stopPropagation(); disegnaFile(await N.vaschetta.togli(f.percorso)); });
    d.append(img, nome, x);
    d.addEventListener('dragstart', ev => { ev.preventDefault(); N.vaschetta.trascina(f.percorso); });
    d.addEventListener('dblclick', () => N.apri(f.percorso));
    d.addEventListener('contextmenu', () => N.mostra(f.percorso));
    el.append(d);
  }
  $('#info-file').textContent = lista.length ? `${lista.length} elementi · ${misura(tot)}` : '';
  aggiornaBarra();
}
async function caricaFile() { disegnaFile(await N.vaschetta.lista()); }
$('#svuota-file').addEventListener('click', async () => disegnaFile(await N.vaschetta.svuota()));

// trascinamento dentro dal Desktop / Esplora file
let contaDrag = 0;
document.addEventListener('dragenter', e => {
  if (!e.dataTransfer || ![...e.dataTransfer.types].includes('Files')) return;
  contaDrag++;
  N.mouse(true); dentro = true; clearTimeout(timerChiudi);
  box.classList.remove('sbircia'); box.classList.add('trascina');
  if (scheda !== 'app') mostraScheda('file');
  (scheda === 'app' ? $('#zona-app') : $('#vaschetta')).classList.add('sopra');
});
document.addEventListener('dragleave', () => {
  contaDrag = Math.max(0, contaDrag - 1);
  if (contaDrag === 0) { $('#vaschetta').classList.remove('sopra'); $('#zona-app').classList.remove('sopra'); timerChiudi = setTimeout(() => { if (!box.matches(':hover')) { dentro = false; N.mouse(false); chiudi(); } }, 400); }
});
document.addEventListener('dragover', e => { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; });
document.addEventListener('drop', async e => {
  e.preventDefault(); contaDrag = 0;
  $('#vaschetta').classList.remove('sopra'); $('#zona-app').classList.remove('sopra');
  const percorsi = [...e.dataTransfer.files].map(f => N.percorsoDi(f)).filter(Boolean);
  if (percorsi.length) { if (scheda === 'app') disegnaApp(await N.app.aggiungi(percorsi, cartellaAperta)); else disegnaFile(await N.vaschetta.aggiungi(percorsi)); }
  box.classList.remove('trascina'); box.classList.add('aperto');
});

// ---------- Claude ----------
const STATI = { lavora: 'Sta lavorando', finito: 'Ha finito', aspetta: 'Ti aspetta', errore: 'Errore', fermo: '' };
function fa(ms) {
  const s = Math.round((Date.now() - ms) / 1000);
  if (s < 60) return 'adesso'; if (s < 3600) return Math.round(s / 60) + ' min fa';
  return Math.round(s / 3600) + ' h fa';
}
// scheda AI: prima Claude, poi ChatGPT
const NOMI_AI = { claude: 'Claude', chatgpt: 'ChatGPT' };
function nomeAI(s) { return NOMI_AI[s && s.fonte] || 'Claude'; }
function disegnaClaude() {
  const el = $('#elenco-claude'); el.innerHTML = '';
  const ord = { aspetta: 0, errore: 1, lavora: 2, finito: 3, fermo: 4 };
  for (const fonte of ['claude', 'chatgpt']) {
    const gruppo = statoClaude.filter(s => (s.fonte || 'claude') === fonte);
    const tit = document.createElement('div'); tit.className = 'titoletto ai-gruppo'; tit.textContent = NOMI_AI[fonte];
    el.append(tit);
    if (!gruppo.length) {
      const v = document.createElement('div'); v.className = 'ai-vuoto';
      v.textContent = 'Nessuna sessione di ' + NOMI_AI[fonte] + ' attiva';
      el.append(v); continue;
    }
    gruppo.sort((a, b) => (ord[a.stato] - ord[b.stato]) || (b.quando - a.quando)).forEach(s => {
      const r = document.createElement('div'); r.className = 'riga';
      const p = document.createElement('span'); p.className = 'pallino ' + s.stato;
      const t = document.createElement('div'); t.className = 'testi';
      const chat = 'Chat di ' + NOMI_AI[fonte];
      const t1 = document.createElement('div'); t1.className = 't1'; t1.textContent = s.titolo || (/^scratch-/.test(s.cartella || '') ? chat : s.cartella) || chat;
      const t2 = document.createElement('div'); t2.className = 't2';
      t2.textContent = [STATI[s.stato], s.messaggio && s.messaggio !== STATI[s.stato] ? s.messaggio : '', fa(s.quando)].filter(Boolean).join(' · ');
      const x = document.createElement('button'); x.className = 'x'; x.textContent = '✕'; x.title = 'Togli';
      x.addEventListener('click', () => N.claude.togli(s.id));
      t.append(t1, t2); r.append(p, t, x); el.append(r);
    });
  }
  aggiornaBarra();
}
N.su('claude', d => {
  statoClaude = d.sessioni || [];
  disegnaClaude();
  if (d.avviso) {
    const icona = { finito: '✓', aspetta: '●', errore: '✕' }[d.avviso.tipo] || '';
    const chi = nomeAI(d.avviso);
    const frase = { finito: chi + ' ha finito', aspetta: chi + ' ti aspetta', errore: chi + ' si è fermato' }[d.avviso.tipo];
    sbircia(`${icona} ${frase}${d.avviso.titolo ? ' — ' + d.avviso.titolo : ''}`, d.avviso.tipo === 'aspetta' ? 12000 : 7000);
  }
});
setInterval(() => { if (scheda === 'claude' && box.classList.contains('aperto')) disegnaClaude(); }, 20000);

// ---------- musica ----------
N.su('musica', m => {
  musica = m;
  $('#musica').classList.toggle('suona', !!(m.c && m.suona));
  const disco = $('#m-disco');
  if (m.c && m.copertina) { disco.style.backgroundImage = `url("${m.copertina}")`; disco.classList.add('foto'); }
  else { disco.style.backgroundImage = ''; disco.classList.remove('foto'); }
  const bc = $('#b-cover');
  if (m.c && m.suona && m.copertina) { if (bc.src !== m.copertina) bc.src = m.copertina; bc.hidden = false; } else bc.hidden = true;
  $('#m-titolo').textContent = m.c && m.titolo ? m.titolo : 'Niente in riproduzione';
  $('#m-artista').textContent = m.c ? (m.artista || m.album || '') : '';
  $('#m-app').textContent = m.c ? (m.suona ? '▶ ' : '❚❚ ') + (m.app || '') : '';
  $('#m-play').innerHTML = m.suona
    ? '<svg viewBox="0 0 24 24"><path d="M6 5h4v14H6zM14 5h4v14h-4z"/></svg>'
    : '<svg viewBox="0 0 24 24"><path d="M7 4v16l13-8z"/></svg>';
  aggiornaBarra();
});
document.querySelectorAll('#m-tasti button').forEach(b => b.addEventListener('click', () => N.musica(b.dataset.c)));

// ---------- appunti ----------
function disegnaAppunti(lista) {
  const el = $('#elenco-appunti'); el.innerHTML = '';
  lista.forEach(testo => {
    const r = document.createElement('div'); r.className = 'riga clic';
    const t = document.createElement('div'); t.className = 'testi';
    const t1 = document.createElement('div'); t1.className = 't1'; t1.style.fontWeight = '400';
    t1.textContent = testo.replace(/\s+/g, ' ').slice(0, 200);
    const t2 = document.createElement('div'); t2.className = 't2';
    t2.textContent = testo.length + ' caratteri' + (testo.includes('\n') ? ' · più righe' : '');
    t.append(t1, t2); r.append(t);
    r.title = testo.slice(0, 1500);
    r.addEventListener('click', () => { N.appunti.copia(testo); t2.textContent = 'Copiato!'; t2.classList.add('copiato'); });
    el.append(r);
  });
}
N.su('appunti', disegnaAppunti);
$('#svuota-appunti').addEventListener('click', () => N.appunti.svuota());

// ---------- PC ----------
function colore(p) { return p > 85 ? 'var(--rosso)' : p > 60 ? 'var(--arancio)' : 'var(--verde)'; }
function barra(id, p, testo) {
  const b = $('#' + id); b.style.width = Math.min(100, p) + '%'; b.style.background = colore(p);
  $('#' + id + '-t').textContent = testo;
}
async function aggiornaPC() {
  const d = await N.pc();
  const tCpu = d.cpuTemp != null ? d.cpuTemp : (sens && sens.cpu && sens.cpu.temp != null ? sens.cpu.temp : null);   // se Windows non la da, la prende dal lettore sensori
  barra('pc-cpu', d.cpu, d.cpu + '%' + (tCpu != null ? ' · ' + tCpu + '°C' : ''));
  const rp = Math.round(100 * d.ramUsata / d.ramTot);
  barra('pc-ram', rp, `${(d.ramUsata / 1073741824).toFixed(1)} / ${Math.round(d.ramTot / 1073741824)} GB`);
  if (d.gpu) {
    barra('pc-gpu', d.gpu.uso, `${d.gpu.uso}% · ${d.gpu.temp}°C`);
    if (d.gpu.memTot) barra('pc-vram', Math.round(100 * d.gpu.memUsata / d.gpu.memTot), `${(d.gpu.memUsata / 1024).toFixed(1)} / ${Math.round(d.gpu.memTot / 1024)} GB`);
  } else { barra('pc-gpu', 0, '—'); barra('pc-vram', 0, '—'); }
}
setInterval(() => { if (scheda === 'pc' && box.classList.contains('aperto')) aggiornaPC(); }, 2000);

// scorciatoie + sezioni clienti (Grezzi, Definitivi, Repertorio: un bottone per cliente, letti dal NAS)
let sezioneScelta = localStorage.getItem('sezione') || 'Scorciatoie', scorciatoieCache = [], sezioniCache = [];
async function caricaScorciatoie() {
  [scorciatoieCache, sezioniCache] = await Promise.all([N.scorciatoie(), N.sezioni().catch(() => [])]);
  const nav = $('#sez-schede'); nav.innerHTML = '';
  const nomi = ['Scorciatoie', ...sezioniCache.map(s => s.nome)];
  if (!nomi.includes(sezioneScelta)) sezioneScelta = 'Scorciatoie';
  for (const n of nomi) {
    const b = document.createElement('button'); b.textContent = n; b.dataset.n = n;
    b.addEventListener('click', () => { sezioneScelta = n; localStorage.setItem('sezione', n); disegnaSezione(); });
    nav.append(b);
  }
  disegnaSezione();
}
function bottoneCartella(nome, percorso) {
  const b = document.createElement('button'); b.textContent = nome; b.title = percorso;
  b.addEventListener('click', () => N.apri(percorso));
  return b;
}
function disegnaSezione() {
  document.querySelectorAll('#sez-schede button').forEach(b => b.classList.toggle('attiva', b.dataset.n === sezioneScelta));
  const el = $('#scorciatoie'), anni = $('#sez-anni'); el.innerHTML = ''; anni.innerHTML = '';
  const s = sezioniCache.find(x => x.nome === sezioneScelta);
  el.classList.toggle('clienti', !!s);
  $('#modifica-sc').hidden = !!s;
  if (!s) { for (const x of scorciatoieCache || []) el.append(bottoneCartella(x.nome, x.percorso)); return; }
  for (const a of s.anni) {
    const b = document.createElement('button'); b.textContent = a; b.classList.toggle('attiva', a === s.anno);
    b.addEventListener('click', async () => { await N.sezioneAnno(s.nome, a); caricaScorciatoie(); });
    anni.append(b);
  }
  const apriTutta = document.createElement('button'); apriTutta.className = 'link'; apriTutta.textContent = 'apri'; apriTutta.title = s.cartella;
  apriTutta.addEventListener('click', () => N.apri(s.cartella)); anni.append(apriTutta);
  if (s.errore || !s.clienti.length) { const v = document.createElement('span'); v.className = 'sez-vuoto'; v.textContent = s.errore || 'Nessuna cartella qui dentro.'; el.append(v); return; }
  for (const c of s.clienti) el.append(bottoneCartella(c.nome, c.percorso));
}
$('#modifica-sc').addEventListener('click', () => N.modificaConfig());

// ---------- app ----------
function iniziali(n) { return n.split(/\s+/).map(p => p[0]).join('').slice(0, 2).toUpperCase(); }
// cartelle: trascina un'app sopra un'altra (nuova cartella) o sopra una cartella (ci entra); clic sulla cartella per aprirla
let cartellaAperta = null, ultimaListaApp = [];
function iconaVoce(a) {
  let ic;
  if (a.icona) { ic = document.createElement('img'); ic.src = a.icona; ic.draggable = false; }
  else { ic = document.createElement('div'); ic.className = 'segnaposto'; ic.textContent = iniziali(a.nome); }
  return ic;
}
function disegnaApp(lista) {
  ultimaListaApp = lista;
  const el = $('#zona-app'); el.innerHTML = '';
  if (cartellaAperta !== null && !(lista[cartellaAperta] && lista[cartellaAperta].cartella)) cartellaAperta = null;
  const cart = cartellaAperta !== null ? lista[cartellaAperta] : null;
  el.classList.toggle('in-cartella', !!cart);
  if (cart) {
    const testa = document.createElement('div'); testa.className = 'testa-cartella';
    const indietro = document.createElement('button'); indietro.className = 'indietro'; indietro.textContent = '‹ App'; indietro.title = 'Torna a tutte le app';
    indietro.addEventListener('click', () => { cartellaAperta = null; disegnaApp(ultimaListaApp); });
    const nome = document.createElement('input'); nome.className = 'nome-cartella'; nome.value = cart.nome; nome.maxLength = 40; nome.spellcheck = false; nome.title = 'Clic per cambiare il nome';
    const salva = async () => { const v = nome.value.trim(); if (v && v !== cart.nome) disegnaApp(await N.app.rinomina(cartellaAperta, v)); };
    nome.addEventListener('keydown', e => { if (e.key === 'Enter') nome.blur(); if (e.key === 'Escape') { nome.value = cart.nome; nome.blur(); } });
    nome.addEventListener('blur', salva);
    const nota = document.createElement('span'); nota.className = 'nota-cartella'; nota.textContent = cart.app.length + (cart.app.length === 1 ? ' app' : ' app');
    testa.append(indietro, nome, nota);
    el.append(testa);
  }
  const voci = cart ? cart.app : lista;
  voci.forEach(a => {
    const id = cart ? cartellaAperta + '.' + a.i : a.i;
    const b = document.createElement('div'); b.className = 'app' + (a.manca ? ' manca' : '') + (a.cartella ? ' cartella' : '');
    let ic;
    if (a.cartella) {
      ic = document.createElement('div'); ic.className = 'anteprima';
      a.app.slice(0, 4).forEach(x => ic.append(iconaVoce(x)));
      b.title = a.nome + ' · ' + a.app.length + ' app';
    } else { ic = iconaVoce(a); b.title = a.nome + (a.manca ? ' (non trovata)' : ''); }
    const n = document.createElement('span'); n.textContent = a.nome;
    const x = document.createElement('button'); x.className = 'x'; x.textContent = '✕';
    x.title = cart ? 'Togli dalla cartella (torna tra le app)' : a.cartella ? 'Sciogli la cartella (le app tornano qui)' : 'Togli';
    x.addEventListener('click', async ev => { ev.stopPropagation(); disegnaApp(await N.app.togli(id)); });
    b.append(ic, n, x);
    b.dataset.i = a.i;
    b.addEventListener('click', () => {
      if (appAppenaSpostata) { appAppenaSpostata = false; return; }   // fine di uno spostamento, non un clic
      if (a.cartella) { cartellaAperta = a.i; disegnaApp(ultimaListaApp); return; }
      N.app.apri(id); b.classList.add('lancia'); setTimeout(() => b.classList.remove('lancia'), 600);
    });
    tieniPerSpostare(b, el);
    el.append(b);
  });
  const piu = document.createElement('div'); piu.className = 'app piu'; piu.title = cart ? 'Aggiungi un programma in questa cartella' : 'Aggiungi un programma';
  piu.innerHTML = '<div class="segnaposto">+</div><span>Aggiungi</span>';
  piu.addEventListener('click', async () => { const l = await N.app.scegli(cartellaAperta); if (l) disegnaApp(l); });
  el.append(piu);
  if (!cart) {
    const nc = document.createElement('div'); nc.className = 'app piu nuova-cartella'; nc.title = 'Nuova cartella (oppure trascina un\'app sopra un\'altra)';
    nc.innerHTML = '<div class="segnaposto"><svg viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><path d="M12 10.5v5M9.5 13h5"/></svg></div><span>Cartella</span>';
    nc.addEventListener('click', async () => { const l = await N.app.cartella('Nuova cartella'); cartellaAperta = l.length - 1; disegnaApp(l); setTimeout(() => { const i = $('.nome-cartella'); if (i) { i.focus(); i.select(); } }, 50); });
    el.append(nc);
  }
}
async function caricaApp() { disegnaApp(await N.app.lista()); }

// tieni premuta un'app per mezzo secondo, poi trascinala dove vuoi: l'ordine si salva quando la lasci
let appAppenaSpostata = false;
function tieniPerSpostare(b, griglia) {
  let timer = null, presa = false, x0 = 0, y0 = 0, presaX = 0, presaY = 0;
  let mx = 0, my = 0;          // dove sta il puntatore
  let cx = 0, cy = 0, ang = 0; // dove sta disegnata la casella (insegue il puntatore)
  let giro = 0;
  let bersaglio = null;   // casella su cui si sta per lasciare l'app (diventano una cartella)
  const segnaUnisci = el => { if (bersaglio === el) return; if (bersaglio) bersaglio.classList.remove('unisci'); bersaglio = el; if (el) el.classList.add('unisci'); };
  let esce = null;        // il bottone "‹ App" acceso: lasciando qui l'app esce dalla cartella
  const segnaFuori = el => {
    if (esce === el) return;
    if (esce) { esce.classList.remove('esci'); esce.textContent = '‹ App'; }
    esce = el;
    if (el) { el.classList.add('esci'); el.textContent = '‹ Lascia qui per toglierla'; }
  };
  // niente trascinamento nativo del browser (icona fantasma col divieto): lo spostamento lo facciamo noi
  b.draggable = false; b.querySelectorAll('img').forEach(i => { i.draggable = false; });
  b.addEventListener('dragstart', e => { e.preventDefault(); e.stopPropagation(); });

  // posizione "naturale" della casella nella griglia (senza transform), in coordinate dello schermo
  const naturale = () => { const g = griglia.getBoundingClientRect(); return { x: g.left + b.offsetLeft, y: g.top + b.offsetTop }; };

  // le altre caselle scivolano al loro nuovo posto (tecnica FLIP)
  const sposta = rif => {
    const altre = [...griglia.querySelectorAll('.app:not(.presa)')];
    const prima = new Map(altre.map(x => [x, x.getBoundingClientRect()]));
    griglia.insertBefore(b, rif);
    for (const x of altre) {
      const p = prima.get(x), d = x.getBoundingClientRect();
      const dx = p.left - d.left, dy = p.top - d.top;
      if (!dx && !dy) continue;
      x.style.transition = 'none'; x.style.transform = `translate(${dx}px, ${dy}px)`;
      x.getBoundingClientRect();   // forza il ridisegno prima di animare
      x.style.transition = 'transform .28s cubic-bezier(.2,.9,.25,1)'; x.style.transform = '';
    }
  };

  // ogni fotogramma la casella si avvicina al puntatore: segue morbida e si inclina col movimento
  const anima = () => {
    if (!presa) return;
    const n = naturale();
    const tx = mx - presaX - n.x, ty = my - presaY - n.y;
    const vx = tx - cx;
    cx += (tx - cx) * 0.35; cy += (ty - cy) * 0.35;
    ang += (Math.max(-12, Math.min(12, vx * 0.6)) - ang) * 0.2;
    b.style.transform = `translate(${cx}px, ${cy}px) scale(1.1) rotate(${ang}deg)`;
    giro = requestAnimationFrame(anima);
  };

  const prendi = () => {
    if (presa) return; clearTimeout(timer); timer = null;
    presa = true; cx = 0; cy = 0; ang = 0;
    b.style.transition = 'none';
    b.classList.add('presa'); griglia.classList.add('ordino');
    giro = requestAnimationFrame(anima);
  };

  const muovi = e => {
    mx = e.clientX; my = e.clientY;
    if (!presa) { if (Math.hypot(mx - x0, my - y0) > 6) prendi(); else return; }
    // dentro una cartella: portata su "‹ App" o sopra la griglia, l'app esce dalla cartella
    if (cartellaAperta !== null) {
      const indietro = griglia.querySelector('.indietro'), g = griglia.getBoundingClientRect();
      const r0 = indietro && indietro.getBoundingClientRect();
      const fuori = my < g.top + 4 || (r0 && my <= r0.bottom + 6) || !!document.elementFromPoint(mx, my)?.closest('.testa-cartella');
      segnaFuori(fuori ? indietro : null);
      if (fuori) return;
    }
    const sotto = document.elementFromPoint(mx, my)?.closest('#zona-app .app:not(.piu):not(.presa)');
    if (!sotto) { segnaUnisci(null); return; }
    const r = sotto.getBoundingClientRect();
    // al centro di un'altra casella: si uniscono in una cartella (solo nella griglia principale, un'app e non una cartella)
    const alCentro = Math.abs(mx - (r.left + r.width / 2)) < r.width * 0.24 && Math.abs(my - (r.top + r.height / 2)) < r.height * 0.3;
    if (alCentro && cartellaAperta === null && !b.classList.contains('cartella')) { segnaUnisci(sotto); return; }
    segnaUnisci(null);
    const rif = mx > r.left + r.width / 2 ? sotto.nextSibling : sotto;
    if (rif !== b && b.nextSibling !== rif) {
      const prima = naturale(); sposta(rif); const dopo = naturale();
      cx -= dopo.x - prima.x; cy -= dopo.y - prima.y;   // la casella resta sotto il dito anche se il suo posto cambia
    }
  };

  const lascia = async () => {
    window.removeEventListener('pointermove', muovi, true);
    window.removeEventListener('pointerup', lascia, true);
    window.removeEventListener('pointercancel', lascia, true);
    window.removeEventListener('blur', lascia);
    clearTimeout(timer); timer = null;
    if (!presa) return;
    presa = false; cancelAnimationFrame(giro);
    const unireCon = bersaglio; segnaUnisci(null);
    const uscire = !!esce; segnaFuori(null);
    if (uscire && cartellaAperta !== null) {
      appAppenaSpostata = true; setTimeout(() => { appAppenaSpostata = false; }, 400);
      b.style.transition = 'transform .25s ease, opacity .25s ease'; b.style.transform += ' scale(.4)'; b.style.opacity = '0';
      griglia.classList.remove('ordino');
      await new Promise(r => setTimeout(r, 230));
      disegnaApp(await N.app.togli(cartellaAperta + '.' + b.dataset.i));
      return;
    }
    if (unireCon) {
      appAppenaSpostata = true; setTimeout(() => { appAppenaSpostata = false; }, 400);
      b.style.transition = 'transform .25s ease, opacity .25s ease'; b.style.transform += ' scale(.4)'; b.style.opacity = '0';
      griglia.classList.remove('ordino');
      await new Promise(r => setTimeout(r, 230));
      disegnaApp(await N.app.unisci(Number(b.dataset.i), Number(unireCon.dataset.i)));
      return;
    }
    appAppenaSpostata = true; setTimeout(() => { appAppenaSpostata = false; }, 400);
    // atterra al suo posto con un piccolo rimbalzo
    b.style.transition = 'transform .32s cubic-bezier(.3,1.4,.5,1)';
    b.style.transform = '';
    griglia.classList.remove('ordino');
    await new Promise(r => setTimeout(r, 330));
    b.classList.remove('presa'); b.style.transition = '';
    const ordine = [...griglia.querySelectorAll('.app:not(.piu)')].map(x => Number(x.dataset.i));
    if (ordine.some((v, i) => v !== i)) disegnaApp(await N.app.ordina(ordine, cartellaAperta));
  };

  b.addEventListener('pointerdown', e => {
    if (e.button !== 0 || e.target.closest('.x')) return;
    e.preventDefault();
    x0 = mx = e.clientX; y0 = my = e.clientY;
    const n = naturale(); presaX = x0 - n.x; presaY = y0 - n.y;
    timer = setTimeout(prendi, 400);   // tenendo premuto fermo
    window.addEventListener('pointermove', muovi, true);
    window.addEventListener('pointerup', lascia, true);
    window.addEventListener('pointercancel', lascia, true);
    window.addEventListener('blur', lascia);
  });
}
// ---------- sensori: modalita gioco e ventole ----------
let sens = null;
function gradi(t) { return t == null ? '' : ` <em>${t}°</em>`; }
function perc(v) { return v == null ? '–' : v + '%'; }
function coloreTemp(t, lim) { return t == null ? '' : t >= lim ? 'caldo' : t >= lim - 15 ? 'tiepido' : ''; }
N.su('sensori', d => {
  const eraGioco = !!(sens && sens.gioco);
  sens = d;
  const g = !!(d && d.gioco);
  box.classList.toggle('gioco', g); document.body.classList.toggle('in-gioco', g);
  if (g) mostraNotch(); else if (eraGioco) programmaNascondi();
  if (g) {
    const fps = d.fps == null ? '<b class="fps">…</b>' : `<b class="fps">${d.fps}</b>`;
    $('#b-gioco').innerHTML =
      `<span class="blocco">${fps}<small>FPS</small></span>` +
      `<span class="blocco ${coloreTemp(d.cpu && d.cpu.temp, 90)}"><small>CPU</small>${perc(d.cpu && d.cpu.uso)}${gradi(d.cpu && d.cpu.temp)}</span>` +
      `<span class="blocco ${coloreTemp(d.gpu && d.gpu.temp, 85)}"><small>GPU</small>${perc(d.gpu && d.gpu.uso)}${gradi(d.gpu && d.gpu.temp)}</span>`;
    $('#b-gioco').title = d.gioco.nome;
    if (!eraGioco) sbircia('🎮 ' + d.gioco.nome, 3000);
  }
  aggiornaBarra();
  if (scheda === 'pc' && box.classList.contains('aperto')) disegnaVentole();
});
let trascinoVentola = false;
function disegnaVentole() {
  if (trascinoVentola) return;   // non ridisegnare mentre muovi un cursore
  const el = $('#elenco-ventole'), vuoto = $('#ventole-vuoto');
  el.innerHTML = '';
  if (!sens) { vuoto.innerHTML = 'Il lettore sensori non è acceso.<br>Si avvia da solo all\'accensione del PC (come amministratore).'; return; }
  const lista = sens.ventole || [];
  if (!lista.length) { vuoto.innerHTML = 'Nessuna ventola leggibile su questo PC.<br>Sui portatili Alienware le ventole le comanda Alienware Command Center; su un PC fisso compaiono qui.'; return; }
  lista.forEach(v => {
    const r = document.createElement('div'); r.className = 'riga ventola';
    const t = document.createElement('div'); t.className = 'testi';
    t.innerHTML = `<div class="t1"></div><div class="t2"></div>`;
    t.querySelector('.t1').textContent = v.nome + ' · ' + v.dove;
    t.querySelector('.t2').textContent = (v.giri != null ? v.giri + ' giri/min' : 'giri non letti') + (v.comandabile ? (v.manuale ? ' · manuale' : ' · automatico') : ' · solo lettura');
    r.append(t);
    if (v.comandabile) {
      const cur = document.createElement('input'); cur.type = 'range'; cur.min = 20; cur.max = 100; cur.step = 5; cur.value = v.percentuale ?? 50;
      const val = document.createElement('span'); val.className = 'valore'; val.textContent = (v.percentuale ?? '–') + '%';
      cur.addEventListener('input', () => { trascinoVentola = true; val.textContent = cur.value + '%'; });
      cur.addEventListener('change', () => { trascinoVentola = false; N.ventola(v.id, +cur.value); });
      const auto = document.createElement('button'); auto.className = 'auto' + (v.manuale ? '' : ' attivo'); auto.textContent = 'Auto';
      auto.addEventListener('click', () => { N.ventola(v.id, null); auto.classList.add('attivo'); });
      r.append(cur, val, auto);
    }
    el.append(r);
  });
}

// ---------- tempo: orologio, timer, agenda ----------
const timer = { durata: 300, fine: 0, pausa: 0 };   // secondi; fine = ms quando scade; pausa = secondi rimasti in pausa
function mmss(s) { s = Math.max(0, Math.ceil(s)); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60), x = s % 60;
  return (h ? h + ':' + String(m).padStart(2, '0') : String(m).padStart(2, '0')) + ':' + String(x).padStart(2, '0'); }
function restante() { return timer.fine ? (timer.fine - Date.now()) / 1000 : timer.pausa || timer.durata; }
let tic = null;
function battito() {   // un solo intervallo da 1 secondo, acceso solo quando serve
  const serve = timer.fine || (scheda === 'tempo' && box.classList.contains('aperto'));
  if (serve && !tic) tic = setInterval(ogniSecondo, 1000);
  if (!serve && tic) { clearInterval(tic); tic = null; }
}
function ogniSecondo() {
  if (timer.fine && Date.now() >= timer.fine) fineTimer();
  if (scheda === 'tempo' && box.classList.contains('aperto')) disegnaTempo();
  if (timer.fine && !box.classList.contains('aperto') && !box.classList.contains('sbircia')) aggiornaBarra();
  battito();
}
function avviaTimer(sec) { if (sec) timer.durata = sec; timer.fine = Date.now() + (timer.pausa || timer.durata) * 1000; timer.pausa = 0; box.classList.add('con-timer'); disegnaTempo(); aggiornaBarra(); battito(); }
function pausaTimer() { timer.pausa = restante(); timer.fine = 0; disegnaTempo(); aggiornaBarra(); battito(); }
function azzeraTimer() { timer.fine = 0; timer.pausa = 0; box.classList.remove('con-timer'); disegnaTempo(); aggiornaBarra(); battito(); }
function fineTimer() {
  timer.fine = 0; timer.pausa = 0; box.classList.remove('con-timer');
  suona(); box.classList.add('squilla'); setTimeout(() => box.classList.remove('squilla'), 12000);
  sbircia('⏱ Timer finito! (' + mmss(timer.durata) + ')', 12000); disegnaTempo();
}
function suona() {
  try { const ac = new AudioContext();
    [0, .35, .7, 1.4, 1.75, 2.1].forEach(t => { const o = ac.createOscillator(), g = ac.createGain(); o.type = 'sine'; o.frequency.value = 880;
      g.gain.setValueAtTime(0, ac.currentTime + t); g.gain.linearRampToValueAtTime(.25, ac.currentTime + t + .02); g.gain.exponentialRampToValueAtTime(.001, ac.currentTime + t + .3);
      o.connect(g).connect(ac.destination); o.start(ac.currentTime + t); o.stop(ac.currentTime + t + .32); });
    setTimeout(() => ac.close(), 3000); } catch {}
}
document.querySelectorAll('.preset button').forEach(b => b.addEventListener('click', () => { timer.pausa = 0; timer.fine = 0; avviaTimer(+b.dataset.min * 60); }));
$('#t-via').addEventListener('click', () => timer.fine ? pausaTimer() : avviaTimer());
$('#t-piu').addEventListener('click', () => { if (timer.fine) timer.fine += 60000; else if (timer.pausa) timer.pausa += 60; else timer.durata += 60; disegnaTempo(); aggiornaBarra(); });
$('#t-meno').addEventListener('click', () => { if (timer.fine) timer.fine = Math.max(Date.now() + 1000, timer.fine - 60000); else if (timer.pausa) timer.pausa = Math.max(1, timer.pausa - 60); else timer.durata = Math.max(60, timer.durata - 60); disegnaTempo(); aggiornaBarra(); });
$('#t-reset').addEventListener('click', azzeraTimer);
function disegnaTempo() {
  const d = new Date();
  $('#t-ora').textContent = d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' });
  $('#t-sec').textContent = String(d.getSeconds()).padStart(2, '0');
  const data = d.toLocaleDateString('it-IT', { weekday: 'long', day: 'numeric', month: 'long' });
  $('#t-data').textContent = data.charAt(0).toUpperCase() + data.slice(1);
  $('#t-timer').textContent = mmss(restante());
  $('#t-timer').classList.toggle('va', !!timer.fine);
  $('#t-via').textContent = timer.fine ? 'Pausa' : timer.pausa ? 'Riprendi' : 'Avvia';
}

// sveglie tutti i giorni (piu di una)
let sveglie = [], suonoSveglia = null, fineSveglia = null;
const ICONA_SVEGLIA = '<svg viewBox="0 0 24 24"><circle cx="12" cy="13" r="7"/><path d="M12 9.5V13l2.2 1.6M5 4 2.8 6.2M19 4l2.2 2.2"/></svg>';
const GIORNI = [['L', 1, 'Lunedì'], ['M', 2, 'Martedì'], ['M', 3, 'Mercoledì'], ['G', 4, 'Giovedì'], ['V', 5, 'Venerdì'], ['S', 6, 'Sabato'], ['D', 0, 'Domenica']];
function testoGiorni(g) {
  const k = [...g].sort().join('');
  if (k === '0123456') return 'ogni giorno';
  if (k === '12345') return 'lun-ven';
  if (k === '06') return 'weekend';
  return GIORNI.filter(x => g.includes(x[1])).map(x => x[2].slice(0, 3).toLowerCase()).join(' ');
}
function disegnaSveglie() {
  const el = $('#sveglie'); el.innerHTML = '';
  for (const s of sveglie) {
    const r = document.createElement('div'); r.className = 'sveglia' + (s.attiva ? ' acceso' : '');
    const giorni = Array.isArray(s.giorni) ? s.giorni : [0, 1, 2, 3, 4, 5, 6];
    r.innerHTML = '<div class="sv-riga">' + ICONA_SVEGLIA + '<input type="time"><span class="quando"></span><button class="interruttore"><i></i></button><button class="togli" title="Togli">×</button></div><div class="giorni"></div>';
    r.querySelector('.quando').textContent = testoGiorni(giorni);
    const inp = r.querySelector('input'); inp.value = s.ora;
    // salva a ogni cifra ma ridisegna solo quando esci dalla casella: cosi si scrivono ore e minuti di fila
    let cambiata = false;
    inp.addEventListener('change', async () => { if (inp.value) { cambiata = true; sveglie = await N.sveglie.cambia({ id: s.id, ora: inp.value, attiva: true, giorni }); if (document.activeElement !== inp) disegnaSveglie(); } });
    inp.addEventListener('blur', () => { if (cambiata) setTimeout(disegnaSveglie, 0); });
    inp.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === 'Escape') inp.blur(); });
    const sw = r.querySelector('.interruttore'); sw.classList.toggle('acceso', s.attiva);
    sw.addEventListener('click', async () => { sveglie = await N.sveglie.cambia({ id: s.id, ora: s.ora, attiva: !s.attiva, giorni }); disegnaSveglie(); });
    const gg = r.querySelector('.giorni');
    GIORNI.forEach(([lettera, n, nome]) => {
      const b = document.createElement('button'); b.textContent = lettera; b.title = nome;
      b.classList.toggle('si', giorni.includes(n));
      b.addEventListener('click', async () => {
        let nuovi = giorni.includes(n) ? giorni.filter(x => x !== n) : [...giorni, n];
        if (!nuovi.length) return;   // almeno un giorno
        sveglie = await N.sveglie.cambia({ id: s.id, ora: s.ora, attiva: s.attiva, giorni: nuovi }); disegnaSveglie();
      });
      gg.append(b);
    });
    r.querySelector('.togli').addEventListener('click', async () => { sveglie = await N.sveglie.togli(s.id); disegnaSveglie(); });
    el.append(r);
  }
  const piu = document.createElement('button'); piu.className = 'aggiungi-sveglia'; piu.textContent = '+ Sveglia';
  piu.addEventListener('click', async () => {
    const d = new Date(Date.now() + 3600000); d.setMinutes(0);   // proposta: la prossima ora piena
    sveglie = await N.sveglie.aggiungi(String(d.getHours()).padStart(2, '0') + ':00'); disegnaSveglie();
    const ultimo = [...el.querySelectorAll('input')]; ultimo.length && el.scrollTo({ top: el.scrollHeight });
  });
  el.append(piu);
}
N.su('sveglia:suona', ora => {
  fermaSveglia(); mostraNotch();
  box.classList.add('squilla', 'sveglia-suona');
  sbircia('⏰ Sveglia ' + ora + ' · passa il mouse per spegnerla', 60000);
  suona(); suonoSveglia = setInterval(suona, 3000);
  fineSveglia = setTimeout(fermaSveglia, 60000);   // da sola dopo un minuto
});
function fermaSveglia() {
  if (!suonoSveglia) return;
  clearInterval(suonoSveglia); clearTimeout(fineSveglia); suonoSveglia = null;
  box.classList.remove('squilla', 'sveglia-suona');
  clearTimeout(timerSbircia); box.classList.remove('sbircia'); aggiornaBarra(); programmaNascondi();
}

// agenda (Google Calendar)
let cal = { collegato: false, impegni: [] };
const avvisati = new Set();
function oraDi(t) { return new Date(t).toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' }); }
function giornoDi(t) {
  const d = new Date(t), oggi = new Date(); oggi.setHours(0, 0, 0, 0);
  const diff = Math.round((new Date(d).setHours(0, 0, 0, 0) - oggi) / 86400000);
  if (diff === 0) return 'Oggi'; if (diff === 1) return 'Domani';
  const s = d.toLocaleDateString('it-IT', { weekday: 'short', day: 'numeric' }); return s.charAt(0).toUpperCase() + s.slice(1);
}
function prossimo() {   // impegno (non di tutto il giorno) che inizia entro 15 minuti o e in corso da meno di 5
  const ora = Date.now();
  return (cal.impegni || []).find(e => !e.tuttoGiorno && e.inizio - ora <= 15 * 60000 && ora - e.inizio < 5 * 60000);
}
function testoProssimo(e) { const min = Math.round((e.inizio - Date.now()) / 60000); return '📅 ' + e.titolo + (min > 0 ? ' tra ' + min + ' min' : ' adesso'); }
function controllaAvvisi() {
  const ora = Date.now();
  for (const e of cal.impegni || []) {
    if (e.tuttoGiorno) continue;
    const prima = e.inizio - ora, k = e.titolo + e.inizio;
    if (prima <= 10 * 60000 && prima > 9 * 60000 - 60000 && !avvisati.has(k + 'a')) { avvisati.add(k + 'a'); sbircia(testoProssimo(e), 10000); N.notifica({ titolo: '📅 ' + e.titolo, testo: 'Tra 10 minuti · alle ' + oraDi(e.inizio) }); }
    if (prima <= 0 && prima > -90000 && !avvisati.has(k + 'b')) { avvisati.add(k + 'b'); sbircia('📅 Adesso: ' + e.titolo, 10000); N.notifica({ titolo: '📅 ' + e.titolo, testo: 'Comincia adesso' }); }
  }
}
setInterval(() => { controllaAvvisi(); if (!timer.fine) aggiornaBarra(); }, 30000);
N.su('calendario', d => { cal = d; disegnaAgenda(); aggiornaBarra(); });
function disegnaAgenda() {
  const el = $('#cal-lista'), az = $('#cal-azioni'); el.innerHTML = ''; az.innerHTML = '';
  if (!cal.collegato) {
    el.innerHTML = '<div class="cal-guida">1. <a id="cal-imp">Apri le impostazioni di Google Calendar</a><br>2. Clicca il tuo calendario › <b>Integra calendario</b><br>3. Copia l\'<b>Indirizzo segreto in formato iCal</b><br>4. Premi <a id="cal-incolla">Incolla indirizzo</a></div><div id="cal-msg"></div>';
    $('#cal-imp').onclick = () => N.calendario.impostazioni();
    $('#cal-incolla').onclick = async () => { const r = await N.calendario.collega(); $('#cal-msg').textContent = r.msg; };
    return;
  }
  const x = document.createElement('a'); x.textContent = 'scollega'; x.onclick = async () => { await N.calendario.scollega(); }; az.append(x);
  if (cal.errore) { const e = document.createElement('div'); e.className = 'cal-err'; e.textContent = cal.errore; el.append(e); }
  const ora = Date.now(), lista = (cal.impegni || []).filter(e => e.fine > ora).slice(0, 4);
  if (!lista.length) { el.insertAdjacentHTML('beforeend', '<div class="cal-vuoto">Niente in agenda nei prossimi giorni</div>'); return; }
  for (const e of lista) {
    const r = document.createElement('div'); r.className = 'impegno' + (e.inizio <= ora ? ' ora' : '');
    const q = document.createElement('div'); q.className = 'quando';
    q.innerHTML = `<b></b><span></span>`; q.querySelector('b').textContent = giornoDi(e.inizio); q.querySelector('span').textContent = e.tuttoGiorno ? 'tutto il giorno' : oraDi(e.inizio);
    const t = document.createElement('div'); t.className = 'cosa'; t.textContent = e.titolo; if (e.luogo) t.title = e.luogo;
    r.append(q, t); el.append(r);
  }
}

// ---------- avvio ----------
programmaNascondi(6000);
(async () => {
  caricaFile(); caricaScorciatoie(); caricaApp();
  disegnaAppunti(await N.appunti.lista());
  statoClaude = await N.claude.lista(); disegnaClaude();
  sens = await N.sensori();
  cal = await N.calendario.lista(); disegnaAgenda();
  sveglie = await N.sveglie.lista(); disegnaSveglie();
  aggiornaBarra();
})();

// ---------- Cerca (Alt+Spazio): stato e impostazioni del programma Giggio Cerca ----------
let cerca = null;
N.su('cerca', s => { cerca = s; if (scheda === 'cerca') disegnaCerca(); });
function migliaia(n) { return Number(n || 0).toLocaleString('it-IT'); }
function quando(iso) {
  const d = new Date(iso); if (isNaN(d) || d.getFullYear() < 2000) return '';
  const s = (Date.now() - d) / 1000;
  return s < 90 ? 'aggiornato ora' : s < 3600 ? 'aggiornato ' + Math.round(s / 60) + ' min fa' : 'aggiornato alle ' + d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' });
}
function disegnaCerca() {
  const st = $('#cerca-stato'); st.innerHTML = '';
  const riga = (t1, t2, cls) => { const r = document.createElement('div'); r.className = 'cerca-riga ' + (cls || ''); r.innerHTML = '<b></b><span></span>'; r.children[0].textContent = t1; r.children[1].textContent = t2; st.append(r); };
  if (!cerca) { riga('Cerca non risponde', 'Si sta avviando oppure manca la cartella tools\\Giggio Cerca', 'avviso'); return; }
  $('#cerca-tasti').textContent = cerca.acceso ? cerca.tasti : 'spento';
  if (cerca.errore) riga('Attenzione', cerca.errore, 'avviso');
  if (cerca.tipo === 'indice') riga('Indice', migliaia(cerca.voci) + ' file e cartelle · ' + Math.round(cerca.memIndice / 1048576) + ' MB');
  else if (cerca.tipo === 'riserva') riga('Senza Indice', 'Scansione di riserva da utente normale (più lenta) · ' + migliaia(cerca.voci) + ' voci', 'avviso');
  else riga('Indice', 'in collegamento…');
  for (const d of (cerca.dischi || '').split('|').filter(Boolean)) {
    const [lettera, stato, voci, secondi, agg] = d.split(':').length > 5 ? [d.split(':')[0], d.split(':')[1], d.split(':')[2], d.split(':')[3], d.split(':').slice(4).join(':')] : d.split(':');
    riga(lettera.startsWith('\\\\') ? 'NAS ' + lettera.slice(2) : 'Disco ' + lettera + ':',(stato.startsWith('aggiornato') ? quando(agg) || stato : stato) + ' · ' + migliaia(voci) + ' voci' + (Number(String(secondi).replace(',', '.')) > 0 ? ' · letto in ' + secondi + ' s' : ''));
  }
  if (cerca.anteprima && cerca.quicklook) riga('QuickLook', 'è ancora aperto: con Spazio si aprono due anteprime. Chiudilo dalla sua icona vicino all’orologio.', 'avviso');
  document.querySelectorAll('#s-cerca .interruttore').forEach(b => {
    const v = b.dataset.k === 'cerca_acceso' ? cerca.acceso : b.dataset.k === 'sopra_giochi' ? cerca.sopraGiochi : cerca.anteprima;
    b.classList.toggle('acceso', !!v);
  });
  const sel = $('#cerca-combo');
  if (![...sel.options].some(o => o.value === cerca.tasti)) sel.append(new Option(cerca.tasti));
  sel.value = cerca.tasti;
}
// ---------- ricerca dentro il notch (Alt+Spazio): i risultati li dà Giggio Cerca, che li chiede all'Indice ----------
const FILTRI = ['Tutto', 'Cartelle', 'Documenti', 'Immagini', 'Video', 'Audio', 'Programmi'];
const casella = $('#cerca-casella'), listaCerca = $('#cerca-risultati');
listaCerca.tabIndex = 0;
let cFiltro = 0, cRighe = [], cSel = -1, cMostrati = 0, cGiro = 0, cTimer, cAltri = false, cAnteprima = false, tastiera = false;

function modoTastiera(acceso) {
  if (tastiera === acceso) return;
  tastiera = acceso; N.cerca.tastiera(acceso);
}
function chiudiCerca() {
  chiudiAnteprima();
  modoTastiera(false);
  chiudi(true);
}
function chiudiAnteprima() { if (cAnteprima) { cAnteprima = false; N.cerca.azione('anteprima-chiudi'); } }
N.su('cerca:apri', () => {
  mostraNotch(); apri(); mostraScheda('cerca'); modoTastiera(true);
  casella.focus(); casella.select();
  if (casella.value.trim()) cercaOra(false);
});
N.su('cerca:chiudi', chiudiCerca);
N.su('cerca:sfocato', () => { if (tastiera && !cAnteprima) chiudiCerca(); });
casella.addEventListener('focus', () => modoTastiera(true));

function peso(b) {
  if (b < 0) return '';
  if (b < 1024) return b + ' B';
  const u = ['KB', 'MB', 'GB', 'TB']; let i = -1;
  do { b /= 1024; i++; } while (b >= 1024 && i < u.length - 1);
  return b.toLocaleString('it-IT', { maximumFractionDigits: b < 10 ? 1 : 0 }) + ' ' + u[i];
}
function dataBreve(d) { return d ? d.slice(8, 10) + '/' + d.slice(5, 7) + '/' + d.slice(2, 4) : ''; }
function evidenziato(nome) {
  const parole = casella.value.toLowerCase().split(/\s+/).filter(p => p && !/[\\*?]/.test(p));
  const segni = new Array(nome.length).fill(false), basso = nome.toLowerCase();
  for (const p of parole) { let i = basso.indexOf(p); while (i >= 0) { for (let j = i; j < i + p.length; j++) segni[j] = true; i = basso.indexOf(p, i + p.length); } }
  const frammento = document.createDocumentFragment(); let i = 0;
  while (i < nome.length) {
    let j = i; while (j < nome.length && segni[j] === segni[i]) j++;
    const pezzo = nome.slice(i, j);
    if (segni[i]) { const m = document.createElement('mark'); m.textContent = pezzo; frammento.append(m); } else frammento.append(pezzo);
    i = j;
  }
  return frammento;
}
function rigaCerca(r, i) {
  const el = document.createElement('div'); el.className = 'cr'; el.dataset.i = i;
  const img = document.createElement('img'); img.alt = '';
  if (r.c) img.src = ICONA_CARTELLA; else N.cerca.icona(r.p, false).then(u => { if (u) img.src = u; });
  const nome = r.p.length <= 3 ? r.p : r.p.slice(r.p.lastIndexOf('\\') + 1);
  const b = document.createElement('b'); b.append(evidenziato(nome));
  const small = document.createElement('small'); small.textContent = r.p.length <= 3 ? '' : r.p.slice(0, r.p.lastIndexOf('\\'));
  const info = document.createElement('i'); info.textContent = [r.c ? 'cartella' : peso(r.s), dataBreve(r.d)].filter(Boolean).join(' · ');
  el.append(img, b, small, info);
  return el;
}
function notaCerca(testo) { $('#cerca-nota').textContent = testo; }
const NOTA_CERCA = 'Invio apre · Ctrl+Invio apre la cartella · Spazio anteprima · Tab cambia filtro · Esc chiude';
async function cercaOra(altri) {
  const giro = ++cGiro, testo = casella.value;
  $('#s-cerca').classList.toggle('cercando', testo.trim() !== '');
  if (!testo.trim()) { cRighe = []; listaCerca.innerHTML = ''; notaCerca(NOTA_CERCA); chiudiAnteprima(); return; }
  const da = altri ? cRighe.length : 0;
  cAltri = altri;
  const r = await N.cerca.cerca(testo, cFiltro, da, altri ? 120 : 60);
  if (giro !== cGiro) return;
  cAltri = false;
  if (r.errore) { listaCerca.innerHTML = ''; const v = document.createElement('div'); v.className = 'cerca-vuoto'; v.textContent = r.errore; listaCerca.append(v); return; }
  cMostrati = r.mostrati;
  if (!altri) { cRighe = r.righe; cSel = cRighe.length ? 0 : -1; listaCerca.innerHTML = ''; listaCerca.scrollTop = 0; }
  else cRighe = cRighe.concat(r.righe);
  const frammento = document.createDocumentFragment();
  for (let i = da; i < cRighe.length; i++) frammento.append(rigaCerca(cRighe[i], i));
  listaCerca.append(frammento);
  if (!cRighe.length) { const v = document.createElement('div'); v.className = 'cerca-vuoto'; v.textContent = 'Nessun risultato' + (cFiltro ? ' tra ' + FILTRI[cFiltro].toLowerCase() : ''); listaCerca.append(v); }
  segnaSel(false);
  notaCerca(migliaia(r.totale) + ' risultati' + (r.totale > r.mostrati ? ' (si scorrono i primi ' + migliaia(r.mostrati) + ')' : '') + ' · ' + String(r.ms).replace('.', ',') + ' ms');
  if (!altri && cAnteprima && cRighe[cSel]) N.cerca.azione('anteprima-segui', '', cRighe[cSel].p);
}
function segnaSel(segui = true) {
  listaCerca.querySelectorAll('.cr.sel').forEach(e => e.classList.remove('sel'));
  const el = listaCerca.querySelector('.cr[data-i="' + cSel + '"]');
  if (el) { el.classList.add('sel'); el.scrollIntoView({ block: 'nearest' }); }
  if (segui && cAnteprima && cRighe[cSel]) N.cerca.azione('anteprima-segui', '', cRighe[cSel].p);
}
function muovi(d) {
  if (!cRighe.length) return;
  cSel = Math.max(0, Math.min(cRighe.length - 1, cSel + d));
  segnaSel();
  if (cSel > cRighe.length - 15 && cRighe.length < cMostrati && !cAltri) cercaOra(true);
}
function apriRiga(cartella) {
  const r = cRighe[cSel]; if (!r) return;
  N.cerca.azione(cartella ? 'cartella' : 'apri', r.k, r.p);
  chiudiCerca();
}
function cambiaFiltro(d) {
  cFiltro = (cFiltro + d + FILTRI.length) % FILTRI.length;
  $('#cerca-filtro').textContent = FILTRI[cFiltro]; $('#cerca-filtro').classList.toggle('attivo', cFiltro > 0);
  cercaOra(false);
}
$('#cerca-filtro').addEventListener('click', () => { cambiaFiltro(1); casella.focus(); });
casella.addEventListener('input', () => { clearTimeout(cTimer); cTimer = setTimeout(() => cercaOra(false), 40); });
function tastiComuni(e) {
  switch (e.key) {
    case 'ArrowDown': muovi(1); return true;
    case 'ArrowUp': muovi(-1); return true;
    case 'PageDown': muovi(10); return true;
    case 'PageUp': muovi(-10); return true;
    case 'Enter': apriRiga(e.ctrlKey); return true;
    case 'Tab': cambiaFiltro(e.shiftKey ? -1 : 1); return true;
    case 'Escape':
      if (cAnteprima) chiudiAnteprima();
      else if (tastiera || box.classList.contains('aperto')) chiudiCerca();
      return true;
  }
  return false;
}
casella.addEventListener('keydown', e => {
  if (e.key === 'ArrowDown' && cRighe.length) { e.preventDefault(); listaCerca.focus({ preventScroll: true }); if (cSel < 0) cSel = 0; segnaSel(); return; }
  if (tastiComuni(e)) e.preventDefault();
});
// nella lista: Spazio = anteprima; le lettere tornano nella casella
listaCerca.addEventListener('keydown', e => {
  if (e.key === ' ') {
    e.preventDefault();
    const r = cRighe[cSel]; if (!r) return;
    cAnteprima = true; N.cerca.azione('anteprima', '', r.p);
    return;
  }
  if (e.key === 'ArrowUp' && cSel <= 0) { e.preventDefault(); casella.focus(); return; }
  if (e.key === 'Home' && e.ctrlKey) { e.preventDefault(); cSel = 0; segnaSel(); return; }
  if (e.key === 'End' && e.ctrlKey) { e.preventDefault(); cSel = cRighe.length - 1; segnaSel(); return; }
  if (tastiComuni(e)) { e.preventDefault(); return; }
  if ((e.key.length === 1 || e.key === 'Backspace') && !e.ctrlKey && !e.altKey) casella.focus();
});
listaCerca.addEventListener('click', e => { const el = e.target.closest('.cr'); if (!el) return; cSel = +el.dataset.i; segnaSel(); listaCerca.focus({ preventScroll: true }); });
listaCerca.addEventListener('dblclick', e => { const el = e.target.closest('.cr'); if (!el) return; cSel = +el.dataset.i; apriRiga(false); });
listaCerca.addEventListener('contextmenu', e => { const el = e.target.closest('.cr'); if (!el) return; e.preventDefault(); cSel = +el.dataset.i; apriRiga(true); });
listaCerca.addEventListener('scroll', () => {
  if (listaCerca.scrollTop + listaCerca.clientHeight > listaCerca.scrollHeight - 200 && cRighe.length < cMostrati && !cAltri) cercaOra(true);
});
$('#cerca-rifai').addEventListener('click', async () => { $('#cerca-rifai').textContent = 'Rifaccio…'; await N.cerca.comando('rifai'); setTimeout(() => { $('#cerca-rifai').textContent = "Rifai l'indice"; N.cerca.comando('stato'); }, 8000); });
document.querySelectorAll('#s-cerca .interruttore').forEach(b => b.addEventListener('click', async e => {
  e.preventDefault(); if (!cerca) return;
  const acceso = !b.classList.contains('acceso'); b.classList.toggle('acceso', acceso);
  await N.cerca.imposta(b.dataset.k, acceso ? '1' : '0');
}));
$('#cerca-combo').addEventListener('change', e => N.cerca.imposta('tasti', e.target.value));N.cerca.stato().then(s => { if (s) cerca = s; });
