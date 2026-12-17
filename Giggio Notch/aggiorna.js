// Aggiornamento automatico di Giggio Notch da GitHub (repository pubblico creativemindbo04-crypto/giggio-notch).
// Usato dal notch (main.js); si puo provare anche da solo:  node aggiorna.js "<cartella Giggio Notch installata>"
// Funziona solo dove c'e versione.json (notch installato col pacchetto). Sul PC di sviluppo non c'e.
const fs = require('fs'), path = require('path'), crypto = require('crypto');

const REPO = 'creativemindbo04-crypto/giggio-notch';
const API_COMMIT = `https://api.github.com/repos/${REPO}/commits/main`;
const PAGINA = `https://github.com/${REPO}/releases/latest`;
const NON_TOCCARE = /(^|\/)(config\.json|impostazioni\.txt)$/i;   // impostazioni di chi usa il notch

function confrontaVersioni(a, b) {
  const x = String(a).split('.').map(Number), y = String(b).split('.').map(Number);
  for (let i = 0; i < Math.max(x.length, y.length); i++) { const d = (x[i] || 0) - (y[i] || 0); if (d) return d; }
  return 0;
}
const impronta = buf => crypto.createHash('sha256').update(buf).digest('hex');

// ritorna { stato: 'manca-versione' | 'nessuno' | 'installatore' | 'aggiornato', versione, note, cambiati }
async function aggiorna(dirNotch) {
  const fileVersione = path.join(dirNotch, 'versione.json');
  if (!fs.existsSync(fileVersione)) return { stato: 'manca-versione' };
  const base = path.join(dirNotch, '..');   // contiene "Giggio Notch" e "Giggio Cerca"
  const locale = JSON.parse(fs.readFileSync(fileVersione, 'utf8'));

  // ultimo commit, poi i file di QUEL commit: cosi non si mescolano copie vecchie (cache di GitHub) e nuove
  const c = await fetch(API_COMMIT, { headers: { Accept: 'application/vnd.github.sha', 'User-Agent': 'giggio-notch' }, cache: 'no-store' });
  if (!c.ok) throw new Error('GitHub non risponde (' + c.status + ')');
  const sha = (await c.text()).trim();
  if (!/^[0-9a-f]{40}$/.test(sha)) throw new Error('risposta strana da GitHub');
  const raw = `https://raw.githubusercontent.com/${REPO}/${sha}/`;
  const r = await fetch(raw + 'versione.json', { cache: 'no-store' });
  if (!r.ok) throw new Error('versione.json non trovato (' + r.status + ')');
  const remota = await r.json();

  if (confrontaVersioni(remota.versione, locale.versione) <= 0) return { stato: 'nessuno', versione: locale.versione };
  // parti che toccano Windows (motore Electron, sensori, Indice): vanno reinstallate con INSTALLA.bat
  if (confrontaVersioni(remota.installatore || 0, locale.installatore || 0) > 0) return { stato: 'installatore', versione: remota.versione, note: remota.note, pagina: PAGINA };

  // scarica solo i file cambiati e controlla che siano identici a quelli pubblicati
  const nuovi = [];
  for (const f of remota.file || []) {
    const rel = String(f.percorso || '');
    if (!/^Giggio (Notch|Cerca)\/[\w .\/-]+$/.test(rel) || rel.includes('..') || NON_TOCCARE.test(rel)) continue;
    const dove = path.join(base, ...rel.split('/'));
    if (fs.existsSync(dove) && impronta(fs.readFileSync(dove)) === f.sha256) continue;
    const d = await fetch(raw + rel.split('/').map(encodeURIComponent).join('/'), { cache: 'no-store' });
    if (!d.ok) throw new Error('download ' + rel + ' ' + d.status);
    const buf = Buffer.from(await d.arrayBuffer());
    if (impronta(buf) !== f.sha256) throw new Error('file diverso da quello pubblicato: ' + rel);
    nuovi.push({ rel, dove, buf });
  }
  // tutto scaricato e verificato: solo ora si sostituisce (prima .nuovo, poi rinomina)
  for (const n of nuovi) { fs.mkdirSync(path.dirname(n.dove), { recursive: true }); fs.writeFileSync(n.dove + '.nuovo', n.buf); }
  for (const n of nuovi) fs.renameSync(n.dove + '.nuovo', n.dove);
  fs.writeFileSync(fileVersione, JSON.stringify({ versione: remota.versione, installatore: locale.installatore || remota.installatore || 0 }, null, 2));
  return { stato: 'aggiornato', versione: remota.versione, note: remota.note, cambiati: nuovi.map(n => n.rel) };
}

module.exports = { aggiorna, confrontaVersioni, PAGINA };

if (require.main === module) {
  aggiorna(process.argv[2] || __dirname).then(r => console.log(JSON.stringify(r, null, 2)), e => { console.error('ERRORE', e.message); process.exit(1); });
}
