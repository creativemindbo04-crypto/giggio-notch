const { contextBridge, ipcRenderer, webUtils } = require('electron');

contextBridge.exposeInMainWorld('notch', {
  mouse: dentro => ipcRenderer.send('mouse', dentro),
  percorsoDi: file => webUtils.getPathForFile(file),
  vaschetta: {
    lista: () => ipcRenderer.invoke('vaschetta:lista'),
    aggiungi: p => ipcRenderer.invoke('vaschetta:aggiungi', p),
    togli: p => ipcRenderer.invoke('vaschetta:togli', p),
    svuota: () => ipcRenderer.invoke('vaschetta:svuota'),
    trascina: p => ipcRenderer.send('vaschetta:trascina', p)
  },
  apri: p => ipcRenderer.send('apri', p),
  mostra: p => ipcRenderer.send('mostra', p),
  scorciatoie: () => ipcRenderer.invoke('scorciatoie'),
  sezioni: () => ipcRenderer.invoke('sezioni'),
  sezioneAnno: (nome, anno) => ipcRenderer.invoke('sezioni:anno', nome, anno),
  app: {
    lista: () => ipcRenderer.invoke('app:lista'),
    apri: i => ipcRenderer.send('app:apri', i),
    aggiungi: (p, cart) => ipcRenderer.invoke('app:aggiungi', p, cart),
    togli: i => ipcRenderer.invoke('app:togli', i),
    unisci: (da, su) => ipcRenderer.invoke('app:unisci', da, su),
    cartella: nome => ipcRenderer.invoke('app:cartella', nome),
    rinomina: (cart, nome) => ipcRenderer.invoke('app:rinomina', cart, nome),
    ordina: (ordine, cart) => ipcRenderer.invoke('app:ordina', ordine, cart),
    scegli: cart => ipcRenderer.invoke('app:scegli', cart)
  },
  modificaConfig: () => ipcRenderer.send('modifica-config'),
  appunti: {
    lista: () => ipcRenderer.invoke('appunti:lista'),
    copia: t => ipcRenderer.send('appunti:copia', t),
    svuota: () => ipcRenderer.send('appunti:svuota')
  },
  pc: () => ipcRenderer.invoke('pc'),
  sensori: () => ipcRenderer.invoke('sensori'),
  diario: r => ipcRenderer.send('diario', r),
  notifica: n => ipcRenderer.send('notifica', n),
  apriAvviso: aumid => ipcRenderer.send('avviso:apri', aumid),
  sveglie: { lista: () => ipcRenderer.invoke('sveglie'), aggiungi: ora => ipcRenderer.invoke('sveglie:aggiungi', ora), cambia: s => ipcRenderer.invoke('sveglie:cambia', s), togli: id => ipcRenderer.invoke('sveglie:togli', id) },
  viaFuoco: () => ipcRenderer.send('via-fuoco'),
  calendario: {
    lista: () => ipcRenderer.invoke('calendario'),
    collega: () => ipcRenderer.invoke('calendario:collega'),
    scollega: () => ipcRenderer.invoke('calendario:scollega'),
    impostazioni: () => ipcRenderer.send('calendario:impostazioni'),
    aggiorna: () => ipcRenderer.send('calendario:aggiorna')
  },
  cerca: {
    stato: () => ipcRenderer.invoke('cerca'),
    comando: c => ipcRenderer.invoke('cerca:comando', c),
    imposta: (chiave, valore) => ipcRenderer.invoke('cerca:imposta', { chiave, valore }),
    cerca: (testo, filtro, da, quanti) => ipcRenderer.invoke('cerca:cerca', { testo, filtro, da, quanti }),
    azione: (tipo, k, p) => ipcRenderer.invoke('cerca:azione', { tipo, k, p }),
    icona: (p, cartella) => ipcRenderer.invoke('cerca:icona', { p, cartella }),
    tastiera: acceso => ipcRenderer.send('cerca:tastiera', acceso)
  },
  vista: v => ipcRenderer.send('vista', v),
  ventola: (id, valore) => ipcRenderer.send('ventola', { id, valore }),
  musica: c => ipcRenderer.send('musica:comando', c),
  claude: {
    lista: () => ipcRenderer.invoke('claude:lista'),
    togli: id => ipcRenderer.send('claude:togli', id)
  },
  su: (canale, fn) => ipcRenderer.on(canale, (_e, d) => fn(d))
});
