// 3D-Druck-Manager – kleiner Google-Server für Filament-Etiketten (Apps Script, Web-App)
// Veröffentlichen als Web-App: Ausführen als „Ich“, Zugriff „Jeder“.
// KEY: derselbe Schlüssel wie in den Einstellungen des Programms (im Repository steht nur ein Platzhalter).
//
// Ablauf wie bei den Typenschildern in der Service-Mappe:
//   Programm  -> start      : Einmal-Link + QR-Code (gilt 30 Minuten)
//   Handy     -> h_foto     : Foto schicken, Google liest den Text (Drive-Texterkennung, kostenlos)
//   Programm  -> ergebnis   : erkannte Texte abholen, daraus werden die Filament-Sorten eingetragen
//   Programm  -> ocr        : einzelnes Foto lesen (Foto-Ordner / Foto einlesen …)
const KEY = 'HIER_SCHLUESSEL_EINTRAGEN';
const HANDY_URL = 'https://benjaminstockey-a11y.github.io/3d-druck-manager/handy/';
const BESTAND_URL = 'https://benjaminstockey-a11y.github.io/3d-druck-manager/handy/bestand.html';
const MINUTEN = 30;

function doPost(e) {
  let d;
  try { d = JSON.parse(e.postData.contents); } catch (x) { return out({ ok: false, error: 'Ungültige Anfrage.' }); }
  const ev = String((d && d.event) || '');
  try {
    if (/^h_(check|foto)$/.test(ev)) return out(handy(d));
    if (ev === 'b_lesen') return out(bestandLesen(d));
    if (ev === 'anfrage') return out(anfrage(d));
    if (ev === 'ang_info') return out(angebotInfo(d));
    if (ev === 'ang_antwort') return out(angebotKundenAntwort(d));
    if (!d || d.key !== KEY) return out({ ok: false, error: 'Nicht berechtigt.' });
    if (ev === 'start') return out(start(d));
    if (ev === 'ergebnis') return out(ergebnis(d));
    if (ev === 'ende') { CacheService.getScriptCache().remove('s_' + tok(d.token)); return out({ ok: true }); }
    if (ev === 'ocr') return out({ ok: true, text: googleOcr(foto(d.b64), mime(d.mime)) });
    if (ev === 'ping') return out({ ok: true });
    if (ev === 'bestand') return out(bestandSetzen(d));
    if (ev === 'a_liste') return out(anfragenListe());
    if (ev === 'a_setzen') return out(anfrageSetzen(d));
    if (ev === 'a_antwort') return out(anfrageAntworten(d));
    if (ev === 'ang_liste') return out({ ok: true, antworten: angAntwortenLesen() });
    if (ev === 'ang_reg') return out(angLinks(d));
    if (ev === 'ang_gesehen') return out(angGesehen(d));
    return out({ ok: false, error: 'Unbekannte Anfrage.' });
  } catch (x) {
    return out({ ok: false, error: x.message });
  }
}

function doGet() {
  return ContentService.createTextOutput('3D-Druck-Manager Server läuft.');
}

function out(o) { return ContentService.createTextOutput(JSON.stringify(o)).setMimeType(ContentService.MimeType.JSON); }
function tok(t) { return String(t || '').replace(/[^a-f0-9]/g, '').slice(0, 40); }
function foto(b64) {
  b64 = String(b64 || '').replace(/\s/g, '');
  if (b64.length < 100 || b64.length > 15000000) throw new Error('Kein gültiges Foto.');
  return b64;
}
function mime(m) { return /^image\/(jpeg|png|gif|bmp|webp)$/.test(String(m || '')) ? m : 'image/jpeg'; }

// Sitzung: s_<token> = {"exp":…, "n": Anzahl Fotos}; Texte: t_<token>_<nr>
function sitzung(token) {
  const v = CacheService.getScriptCache().get('s_' + token);
  if (!v) return null;
  const s = JSON.parse(v);
  return s.exp > Date.now() ? s : null;
}

function start(d) {
  const token = (Utilities.getUuid() + Utilities.getUuid()).replace(/-/g, '').slice(0, 32);
  const s = { exp: Date.now() + MINUTEN * 60000, n: 0 };
  CacheService.getScriptCache().put('s_' + token, JSON.stringify(s), MINUTEN * 60 + 600);
  const server = ScriptApp.getService().getUrl();
  const url = HANDY_URL + '?t=' + token + '&s=' + encodeURIComponent(server);
  return { ok: true, token: token, url: url, minuten: MINUTEN, qr: qrBmpBase64(url, 5) };
}

function ergebnis(d) {
  const token = tok(d.token), c = CacheService.getScriptCache();
  const v = c.get('s_' + token);
  if (!v) return { ok: false, abgelaufen: true, error: 'Der QR-Code ist abgelaufen.' };
  const s = JSON.parse(v), ab = Math.max(0, Number(d.ab) || 0), texte = [];
  for (let i = ab; i < s.n; i++) texte.push(c.get('t_' + token + '_' + i) || '');
  return { ok: true, texte: texte, n: s.n, aktiv: s.exp > Date.now() };
}

function handy(d) {
  const token = tok(d.token);
  if (d.event === 'h_check') return { ok: !!sitzung(token) };
  const s0 = sitzung(token);
  if (!s0) return { ok: false, error: 'Der QR-Code ist abgelaufen. Bitte im 3D-Druck-Manager einen neuen anzeigen lassen.' };
  const text = googleOcr(foto(d.b64), mime(d.mime));
  const lock = LockService.getScriptLock();
  lock.waitLock(20000);
  try {
    const c = CacheService.getScriptCache(), s = JSON.parse(c.get('s_' + token) || JSON.stringify(s0));
    if (s.n >= 50) throw new Error('Zu viele Fotos für einen QR-Code.');
    c.put('t_' + token + '_' + s.n, String(text).slice(0, 90000), MINUTEN * 60 + 600);
    s.n++;
    c.put('s_' + token, JSON.stringify(s), MINUTEN * 60 + 600);
  } finally { lock.releaseLock(); }
  return { ok: true, text: String(text).slice(0, 400) };
}

// Das Foto wird kurz als Google-Dokument mit Texterkennung in Drive abgelegt, der Text gelesen und
// die Datei sofort wieder endgültig gelöscht.
function googleOcr(b64, mimeType) {
  // Braucht vollen Drive-Zugriff (Datei anlegen/löschen), nicht nur Lesen – darum steht unten DriveApp.createFile
  DriveApp.getRootFolder();
  const auth = { Authorization: 'Bearer ' + ScriptApp.getOAuthToken() };
  const bd = 'ddmocr' + Date.now();
  const meta = { name: '3D-Druck-Manager Etikett', mimeType: 'application/vnd.google-apps.document' };
  const body = Utilities.newBlob('--' + bd + '\r\nContent-Type: application/json; charset=UTF-8\r\n\r\n' + JSON.stringify(meta) +
    '\r\n--' + bd + '\r\nContent-Type: ' + mimeType + '\r\nContent-Transfer-Encoding: base64\r\n\r\n' + b64 + '\r\n--' + bd + '--').getBytes();
  const r = UrlFetchApp.fetch('https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&ocrLanguage=de',
    { method: 'post', contentType: 'multipart/related; boundary=' + bd, payload: body, headers: auth, muteHttpExceptions: true });
  if (r.getResponseCode() >= 300) throw new Error('Texterkennung fehlgeschlagen (' + r.getResponseCode() + ') ' + r.getContentText().slice(0, 300));
  const id = JSON.parse(r.getContentText()).id;
  try {
    let t = UrlFetchApp.fetch('https://www.googleapis.com/drive/v3/files/' + id + '/export?mimeType=text/plain', { headers: auth }).getContentText();
    t = t.replace(/\r/g, '').replace(/^\uFEFF/, '').replace(/^[_\s]+/, '');   // Trennlinie fürs eingebettete Bild
    return t;
  } finally {
    UrlFetchApp.fetch('https://www.googleapis.com/drive/v3/files/' + id, { method: 'delete', headers: auth, muteHttpExceptions: true });
  }
}

// Einmal im Editor ausführen, damit Google die Berechtigungen abfragt.
function berechtigungenPruefen() {
  DriveApp.getRootFolder();
  if (false) DriveApp.createFile('nie', 'nie');   // nur damit Google vollen Drive-Zugriff abfragt
  UrlFetchApp.fetch('https://www.googleapis.com/drive/v3/about?fields=user', { headers: { Authorization: 'Bearer ' + ScriptApp.getOAuthToken() } });
}

// ---------------- QR-Code (aus der Service-Mappe übernommen) ----------------
// Kleiner QR-Code-Erzeuger (Byte-Modus, Fehlerkorrektur M, Version 1–20) nach dem Verfahren von ISO/IEC 18004.
// qrBmpBase64(text) liefert ein 1-Bit-BMP-Bild (Base64), das Excel direkt anzeigen kann.

var QR_ECC_M = [-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26];
var QR_BLOCKS_M = [-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16];

function qrRawModules(ver) {
  var r = (16 * ver + 128) * ver + 64;
  if (ver >= 2) {
    var n = Math.floor(ver / 7) + 2;
    r -= (25 * n - 10) * n - 55;
    if (ver >= 7) r -= 36;
  }
  return r;
}
function qrDataCodewords(ver) { return Math.floor(qrRawModules(ver) / 8) - QR_ECC_M[ver] * QR_BLOCKS_M[ver]; }
function qrMul(x, y) {
  var z = 0;
  for (var i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >>> 7) * 0x11D); z ^= ((y >>> i) & 1) * x; }
  return z & 0xFF;
}
function qrDivisor(deg) {
  var r = [], root = 1, i, j;
  for (i = 0; i < deg - 1; i++) r.push(0);
  r.push(1);
  for (i = 0; i < deg; i++) {
    for (j = 0; j < r.length; j++) { r[j] = qrMul(r[j], root); if (j + 1 < r.length) r[j] ^= r[j + 1]; }
    root = qrMul(root, 0x02);
  }
  return r;
}
function qrRemainder(data, div) {
  var r = div.map(function () { return 0; });
  data.forEach(function (b) {
    var f = b ^ r.shift(); r.push(0);
    div.forEach(function (c, i) { r[i] ^= qrMul(c, f); });
  });
  return r;
}
function qrAlignPos(ver, size) {
  if (ver === 1) return [];
  var n = Math.floor(ver / 7) + 2, step = (ver === 32) ? 26 : Math.ceil((ver * 4 + 4) / (n * 2 - 2)) * 2, res = [6];
  for (var pos = size - 7; res.length < n; pos -= step) res.splice(1, 0, pos);
  return res;
}

function qrMatrix(text) {
  var bytes = Utilities.newBlob(String(text)).getBytes().map(function (b) { return b & 0xFF; });
  var ver;
  for (ver = 1; ver <= 20; ver++) {
    var need = 4 + (ver < 10 ? 8 : 16) + bytes.length * 8;
    if (need <= qrDataCodewords(ver) * 8) break;
  }
  if (ver > 20) throw new Error('Text zu lang für den QR-Code.');
  // Bits: Modus Byte, Länge, Daten, Ende, auffüllen
  var bits = [], cap = qrDataCodewords(ver) * 8;
  var put = function (v, n) { for (var i = n - 1; i >= 0; i--) bits.push((v >>> i) & 1); };
  put(4, 4); put(bytes.length, ver < 10 ? 8 : 16);
  bytes.forEach(function (b) { put(b, 8); });
  put(0, Math.min(4, cap - bits.length));
  put(0, (8 - bits.length % 8) % 8);
  for (var pad = 0xEC; bits.length < cap; pad ^= 0xEC ^ 0x11) put(pad, 8);
  var data = [];
  for (var i = 0; i < bits.length; i += 8) { var v = 0; for (var k = 0; k < 8; k++) v = (v << 1) | bits[i + k]; data.push(v); }

  // Fehlerkorrektur und Verschränkung
  var nb = QR_BLOCKS_M[ver], ecl = QR_ECC_M[ver], raw = Math.floor(qrRawModules(ver) / 8);
  var nShort = nb - raw % nb, shortLen = Math.floor(raw / nb), div = qrDivisor(ecl), blocks = [], pos = 0;
  for (i = 0; i < nb; i++) {
    var dat = data.slice(pos, pos + shortLen - ecl + (i < nShort ? 0 : 1));
    pos += dat.length;
    var ecc = qrRemainder(dat, div);
    if (i < nShort) dat.push(0);
    blocks.push(dat.concat(ecc));
  }
  var all = [];
  for (i = 0; i < blocks[0].length; i++)
    for (var j = 0; j < blocks.length; j++)
      if (i !== shortLen - ecl || j >= nShort) all.push(blocks[j][i]);

  // Matrix aufbauen
  var size = ver * 4 + 17, m = [], fn = [];
  for (i = 0; i < size; i++) { m.push([]); fn.push([]); for (j = 0; j < size; j++) { m[i].push(false); fn[i].push(false); } }
  var set = function (x, y, dark) { m[y][x] = dark; fn[y][x] = true; };
  for (i = 0; i < size; i++) { set(6, i, i % 2 === 0); set(i, 6, i % 2 === 0); }
  var finder = function (x, y) {
    for (var dy = -4; dy <= 4; dy++) for (var dx = -4; dx <= 4; dx++) {
      var d = Math.max(Math.abs(dx), Math.abs(dy)), xx = x + dx, yy = y + dy;
      if (xx >= 0 && xx < size && yy >= 0 && yy < size) set(xx, yy, d !== 2 && d !== 4);
    }
  };
  finder(3, 3); finder(size - 4, 3); finder(3, size - 4);
  var ap = qrAlignPos(ver, size), na = ap.length;
  for (i = 0; i < na; i++) for (j = 0; j < na; j++) {
    if ((i === 0 && j === 0) || (i === 0 && j === na - 1) || (i === na - 1 && j === 0)) continue;
    for (var ay = -2; ay <= 2; ay++) for (var ax = -2; ax <= 2; ax++) set(ap[i] + ax, ap[j] + ay, Math.max(Math.abs(ax), Math.abs(ay)) !== 1);
  }
  var mask = 0;
  var format = function () {
    var d = (0 << 3) | mask, rem = d;   // M = 00
    for (var q = 0; q < 10; q++) rem = (rem << 1) ^ ((rem >>> 9) * 0x537);
    var b = ((d << 10) | rem) ^ 0x5412, bit = function (n) { return ((b >>> n) & 1) !== 0; };
    for (q = 0; q <= 5; q++) set(8, q, bit(q));
    set(8, 7, bit(6)); set(8, 8, bit(7)); set(7, 8, bit(8));
    for (q = 9; q < 15; q++) set(14 - q, 8, bit(q));
    for (q = 0; q < 8; q++) set(size - 1 - q, 8, bit(q));
    for (q = 8; q < 15; q++) set(8, size - 15 + q, bit(q));
    set(8, size - 8, true);
  };
  format();
  if (ver >= 7) {
    var rem = ver;
    for (i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >>> 11) * 0x1F25);
    var vb = (ver << 12) | rem;
    for (i = 0; i < 18; i++) {
      var bit = ((vb >>> i) & 1) !== 0, a = size - 11 + i % 3, b2 = Math.floor(i / 3);
      set(a, b2, bit); set(b2, a, bit);
    }
  }
  // Daten im Zickzack eintragen
  var bi = 0;
  for (var right = size - 1; right >= 1; right -= 2) {
    if (right === 6) right = 5;
    for (var vert = 0; vert < size; vert++) for (j = 0; j < 2; j++) {
      var x = right - j, up = ((right + 1) & 2) === 0, y = up ? size - 1 - vert : vert;
      if (!fn[y][x] && bi < all.length * 8) { m[y][x] = ((all[bi >>> 3] >>> (7 - (bi & 7))) & 1) !== 0; bi++; }
    }
  }
  // Maske 0: (x + y) gerade -> umkehren
  for (y = 0; y < size; y++) for (x = 0; x < size; x++) if (!fn[y][x] && (x + y) % 2 === 0) m[y][x] = !m[y][x];
  return m;
}

// 1-Bit-BMP mit Ruhezone (4 Module) und `px` Pixeln pro Modul
function qrBmpBase64(text, px) {
  px = px || 6;
  var m = qrMatrix(text), n = m.length, q = 4, w = (n + 2 * q) * px;
  var rowBytes = Math.ceil(w / 32) * 4, img = rowBytes * w, off = 62, total = off + img;
  var b = [];
  var u16 = function (v) { b.push(v & 255, (v >>> 8) & 255); }, u32 = function (v) { u16(v & 0xFFFF); u16(v >>> 16); };
  b.push(0x42, 0x4D); u32(total); u32(0); u32(off);
  u32(40); u32(w); u32(w); u16(1); u16(1); u32(0); u32(img); u32(2835); u32(2835); u32(2); u32(2);
  b.push(0, 0, 0, 0, 255, 255, 255, 0);   // Farbe 0 = schwarz, 1 = weiß
  for (var row = w - 1; row >= 0; row--) {   // BMP: unterste Zeile zuerst
    var my = Math.floor(row / px) - q, line = [];
    for (var k = 0; k < rowBytes; k++) line.push(0);
    for (var col = 0; col < w; col++) {
      var mx = Math.floor(col / px) - q;
      var dark = my >= 0 && my < n && mx >= 0 && mx < n && m[my][mx];
      if (!dark) line[col >> 3] |= 0x80 >> (col & 7);
    }
    for (k = 0; k < rowBytes; k++) b.push(line[k]);
  }
  return Utilities.base64Encode(b.map(function (v) { return v > 127 ? v - 256 : v; }));
}



// ---------------- Bestand fuers Handy (nur lesen): das Programm laedt eine Zusammenfassung hoch,
// die Handy-Seite liest sie mit einem geheimen Lese-Schluessel (steht im QR-Code).
function bestandSetzen(d) {
  const lt = String(d.lesetoken || '').replace(/[^a-f0-9]/g, '').slice(0, 64);
  if (lt.length < 20) throw new Error('Lese-Schlüssel fehlt.');
  const daten = JSON.stringify(d.daten || {});
  if (daten.length > 400000) throw new Error('Bestand zu groß.');
  const p = PropertiesService.getScriptProperties();
  const alt = Number(p.getProperty('b_n') || 0);
  const teile = [];
  for (let i = 0; i < daten.length; i += 8000) teile.push(daten.slice(i, i + 8000));
  const neu = { b_t: lt, b_n: String(teile.length), b_z: String(Date.now()) };
  teile.forEach((t, i) => neu['b_' + i] = t);
  p.setProperties(neu);
  for (let i = teile.length; i < alt; i++) p.deleteProperty('b_' + i);
  const server = ScriptApp.getService().getUrl();
  const url = BESTAND_URL + '?t=' + lt + '&s=' + encodeURIComponent(server);
  return d.qr ? { ok: true, url: url, qr: qrBmpBase64(url, 4) } : { ok: true, url: url };
}

function bestandLesen(d) {
  const p = PropertiesService.getScriptProperties();
  const lt = p.getProperty('b_t');
  if (!lt || String(d.token || '') !== lt) return { ok: false, error: 'Link ungültig – bitte im Programm „Bestand aufs Handy“ neu öffnen.' };
  const n = Number(p.getProperty('b_n') || 0);
  let s = '';
  for (let i = 0; i < n; i++) s += p.getProperty('b_' + i) || '';
  return { ok: true, zeit: Number(p.getProperty('b_z') || 0), daten: s ? JSON.parse(s) : {} };
}


// ------------------------------------------------------------------ Kundenanfragen (Seite /anfrage/)
// Kein Schlüssel nötig (öffentliches Formular) – deshalb Spam-Schutz: verstecktes Feld, Mindest-Ausfüllzeit, Begrenzung je Stunde.
const ANFRAGE_AN = 'bens3dstudio@gmail.com';

function kurz(v, max) { return String(v == null ? '' : v).replace(/\u0000/g, '').trim().slice(0, max); }

function anfrage(d) {
  if (kurz(d.web, 200)) return { ok: true };                       // Bot hat das versteckte Feld ausgefüllt
  if (Number(d.dauer || 0) < 4000) return { ok: true };            // in unter 4 s abgeschickt = Bot
  const name = kurz(d.name, 80), mail = kurz(d.mail, 120), tel = kurz(d.tel, 40);
  const was = kurz(d.was, 4000), menge = kurz(d.menge, 40), farbe = kurz(d.farbe, 80), termin = kurz(d.termin, 40), uebergabe = kurz(d.uebergabe, 60);
  if (name.length < 2) return { ok: false, error: 'Bitte deinen Namen angeben.' };
  const mailOk = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/.test(mail);
  if (!mailOk && tel.replace(/\D/g, '').length < 6) return { ok: false, error: 'Bitte E-Mail-Adresse oder Telefonnummer angeben, damit ich antworten kann.' };
  if (was.length < 5) return { ok: false, error: 'Bitte kurz beschreiben, was gedruckt werden soll.' };
  if (!d.zustimmung) return { ok: false, error: 'Bitte der Verarbeitung deiner Angaben zustimmen.' };

  const c = CacheService.getScriptCache();
  const stunde = Number(c.get('a_std') || 0);
  if (stunde >= 30) return { ok: false, error: 'Gerade kommen sehr viele Anfragen – bitte später noch einmal versuchen.' };
  const wer = 'a_' + Utilities.base64EncodeWebSafe(Utilities.computeDigest(Utilities.DigestAlgorithm.MD5, (mail || tel).toLowerCase())).slice(0, 20);
  const je = Number(c.get(wer) || 0);
  if (je >= 5) return { ok: false, error: 'Du hast schon mehrere Anfragen geschickt – ich melde mich so schnell wie möglich.' };

  // Anhänge: höchstens 3 Dateien, zusammen etwa 10 MB
  const anh = [];
  let summe = 0;
  (Array.isArray(d.dateien) ? d.dateien : []).slice(0, 3).forEach(function (f) {
    const b64 = String(f && f.b64 || '').replace(/\s/g, '');
    if (!b64) return;
    summe += b64.length * 0.75;
    if (summe > 10 * 1024 * 1024) return;
    const fname = kurz(f.name, 100).replace(/[\\/:*?"<>|]/g, '_') || 'datei';
    anh.push(Utilities.newBlob(Utilities.base64Decode(b64), kurz(f.mime, 80) || 'application/octet-stream', fname));
  });

  const nr = 'AN-' + Utilities.formatDate(new Date(), 'Europe/Berlin', 'yyMMdd-HHmm');
  const text = [
    'Neue Anfrage über die Anfrage-Seite (' + nr + ')', '',
    'Name:      ' + name,
    'E-Mail:    ' + (mail || '–'),
    'Telefon:   ' + (tel || '–'),
    'Menge:     ' + (menge || '–'),
    'Farbe:     ' + (farbe || '–'),
    'Bis wann:  ' + (termin || '–'),
    'Übergabe:  ' + (uebergabe || '–'),
    'Anhänge:   ' + (anh.length ? anh.map(function (b) { return b.getName(); }).join(', ') : 'keine'), '',
    'Was soll gedruckt werden?', was, '',
    '— Antworten: einfach auf diese E-Mail antworten' + (mailOk ? ' (geht an ' + mail + ').' : '; der Kunde hat nur eine Telefonnummer angegeben.')
  ].join('\n');

  // für das Programm merken (ohne Anhänge), die letzten 50
  try {
    const props = PropertiesService.getScriptProperties();
    const liste = JSON.parse(props.getProperty('anfragen') || '[]');
    liste.unshift({ nr: nr, status: 'neu', zeit: Date.now(), name: name, mail: mail, tel: tel, was: was.slice(0, 1500), menge: menge, farbe: farbe, termin: termin, uebergabe: uebergabe, anh: anh.length });
    while (JSON.stringify(liste).length > 8500 && liste.length > 1) liste.pop();
    props.setProperty('anfragen', JSON.stringify(liste.slice(0, 50)));
  } catch (x) { }

  try {
    const opt = { to: ANFRAGE_AN, subject: '3D-Druck-Anfrage von ' + name + (menge ? ' (' + menge + ' Stück)' : ''), body: text, name: "Ben's 3D Studio – Anfrage" };
    if (mailOk) opt.replyTo = mail;
    if (anh.length) opt.attachments = anh;
    MailApp.sendEmail(opt);
  } catch (x) {
    return { ok: false, error: 'Die Anfrage konnte gerade nicht verschickt werden. Bitte schreib direkt an ' + ANFRAGE_AN + '.' };
  }
  c.put('a_std', String(stunde + 1), 3600);
  c.put(wer, String(je + 1), 3600);
  return { ok: true, nr: nr };
}


// ------------------------------------------------------------------ Anfragen fürs Programm (mit Schlüssel)
function anfragenLesen() { return JSON.parse(PropertiesService.getScriptProperties().getProperty('anfragen') || '[]'); }
function anfragenSchreiben(l) {
  while (JSON.stringify(l).length > 8500 && l.length > 1) l.pop();
  PropertiesService.getScriptProperties().setProperty('anfragen', JSON.stringify(l));
}
function anfragenListe() { return { ok: true, anfragen: anfragenLesen() }; }

// status: neu | beantwortet | erledigt | loeschen
function anfrageSetzen(d) {
  const l = anfragenLesen(), nr = kurz(d.nr, 40), st = kurz(d.status, 20);
  const i = l.findIndex(function (a) { return a.nr === nr; });
  if (i < 0) return { ok: false, error: 'Anfrage nicht gefunden.' };
  if (st === 'loeschen') l.splice(i, 1); else { l[i].status = st; if (d.hinweis !== undefined) l[i].hinweis = kurz(d.hinweis, 60); }
  anfragenSchreiben(l);
  return { ok: true };
}

// Antwort an den Kunden; Absender ist das Google-Konto dieses Skripts, Antworten des Kunden gehen an ANFRAGE_AN
function anfrageAntworten(d) {
  const an = kurz(d.an, 120);
  if (!/^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/.test(an)) return { ok: false, error: 'Keine gültige E-Mail-Adresse.' };
  const betreff = kurz(d.betreff, 200) || 'Ihre Anfrage bei Ben\'s 3D Studio';
  const text = kurz(d.text, 20000);
  if (text.length < 2) return { ok: false, error: 'Bitte einen Text schreiben.' };
  const opt = { to: an, subject: betreff, body: text, name: "Ben's 3D Studio", replyTo: ANFRAGE_AN, bcc: d.kopie ? ANFRAGE_AN : undefined };
  if (!opt.bcc) delete opt.bcc;
  // Angebot mit Antwort-Knöpfen (Annehmen / Ablehnen / Frage)
  if (d.angebot && d.angebot.nr) {
    const t = angebotRegistrieren(d.angebot, an);
    const u = function (a) { return ANGEBOT_URL + '?t=' + t + '&a=' + a + '&s=' + encodeURIComponent(ScriptApp.getService().getUrl()); };
    opt.body = text + '\n\n' + 'So können Sie auf das Angebot antworten:\n'
      + 'Angebot annehmen:  ' + u('ja') + '\n'
      + 'Angebot ablehnen:  ' + u('nein') + '\n'
      + 'Frage stellen:     ' + u('frage') + '\n';
    const esc = function (v) { return String(v).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;'); };
    const knopf = function (a, txt, farbe) { return '<a href="' + esc(u(a)) + '" style="display:inline-block;margin:4px 8px 4px 0;padding:12px 18px;border-radius:10px;background:' + farbe + ';color:#fff;text-decoration:none;font-weight:600;font-family:Segoe UI,Arial,sans-serif">' + txt + '</a>'; };
    opt.htmlBody = '<div style="font-family:Segoe UI,Arial,sans-serif;font-size:15px;color:#0f172a">' + esc(text).replace(/\n/g, '<br>')
      + '<div style="margin:22px 0 6px;font-weight:600">So können Sie auf das Angebot ' + esc(d.angebot.nr) + ' antworten:</div>'
      + knopf('ja', '✓ Angebot annehmen', '#16a34a') + knopf('nein', 'Ablehnen', '#64748b') + knopf('frage', 'Frage stellen', '#2563eb')
      + '<div style="color:#64748b;font-size:13px;margin-top:8px">Oder antworten Sie einfach auf diese E-Mail.</div></div>';
  }
  const anh = [];
  (Array.isArray(d.dateien) ? d.dateien : []).slice(0, 3).forEach(function (f) {
    const b64 = String(f && f.b64 || '').replace(/\s/g, '');
    if (b64 && b64.length < 14000000) anh.push(Utilities.newBlob(Utilities.base64Decode(b64), kurz(f.mime, 80) || 'application/pdf', kurz(f.name, 120) || 'Angebot.pdf'));
  });
  if (anh.length) opt.attachments = anh;
  MailApp.sendEmail(opt);
  if (d.nr) {
    const l = anfragenLesen(), i = l.findIndex(function (a) { return a.nr === d.nr; });
    if (i >= 0) { l[i].status = 'beantwortet'; l[i].antwort = Date.now(); anfragenSchreiben(l); }
  }
  return { ok: true };
}


// ------------------------------------------------------------------ Antworten des Kunden auf ein Angebot (Seite /angebot/)
const ANGEBOT_URL = 'https://bens3dstudio.github.io/angebot/';

function angListe() { return JSON.parse(PropertiesService.getScriptProperties().getProperty('ang') || '[]'); }
function angAntwortenLesen() { return JSON.parse(PropertiesService.getScriptProperties().getProperty('ang_antw') || '[]'); }
function angAntwortenSchreiben(l) {
  while (JSON.stringify(l).length > 8500 && l.length > 1) l.pop();
  PropertiesService.getScriptProperties().setProperty('ang_antw', JSON.stringify(l));
}

// beim Versand: geheimes Kennwort fuer den Link anlegen (die letzten 50 Angebote)
function angebotRegistrieren(a, mail) {
  const t = (Utilities.getUuid() + Utilities.getUuid()).replace(/-/g, '').slice(0, 24);
  const l = angListe().filter(function (x) { return x.nr !== kurz(a.nr, 40); });
  l.unshift({ t: t, nr: kurz(a.nr, 40), name: kurz(a.name, 60), summe: kurz(a.summe, 30), mail: kurz(mail, 120), zeit: Date.now() });
  while (JSON.stringify(l).length > 8500 && l.length > 1) l.pop();
  PropertiesService.getScriptProperties().setProperty('ang', JSON.stringify(l.slice(0, 50)));
  return t;
}

function angFinden(t) {
  t = String(t || '').replace(/[^a-f0-9]/g, '').slice(0, 40);
  if (t.length < 20) return null;
  return angListe().filter(function (x) { return x.t === t; })[0] || null;
}

function angebotInfo(d) {
  const a = angFinden(d.t);
  if (!a) return { ok: false, error: 'Dieser Link ist nicht mehr gültig. Bitte antworten Sie einfach auf die E-Mail.' };
  const fr = angAntwortenLesen().filter(function (x) { return x.nr === a.nr; })[0];
  return { ok: true, nr: a.nr, name: String(a.name || '').split(' ')[0], summe: a.summe, letzte: fr ? fr.aktion : '' };
}

function angebotKundenAntwort(d) {
  const a = angFinden(d.t);
  if (!a) return { ok: false, error: 'Dieser Link ist nicht mehr gültig. Bitte antworten Sie einfach auf die E-Mail.' };
  const aktion = ({ ja: 'angenommen', nein: 'abgelehnt', frage: 'frage' })[String(d.aktion || '')];
  if (!aktion) return { ok: false, error: 'Unbekannte Antwort.' };
  const text = kurz(d.text, 2000);
  if (aktion === 'frage' && text.length < 3) return { ok: false, error: 'Bitte Ihre Frage eintragen.' };
  const c = CacheService.getScriptCache(), k = 'ang_' + a.t, n = Number(c.get(k) || 0);
  if (n >= 10) return { ok: false, error: 'Zu viele Antworten – bitte später erneut versuchen.' };
  c.put(k, String(n + 1), 3600);

  const l = angAntwortenLesen();
  const id = Utilities.getUuid().slice(0, 8);
  l.unshift({ id: id, nr: a.nr, name: a.name, mail: a.mail, aktion: aktion, text: text, zeit: Date.now(), neu: true });
  angAntwortenSchreiben(l.slice(0, 60));

  const was = aktion === 'angenommen' ? 'ANGENOMMEN' : aktion === 'abgelehnt' ? 'abgelehnt' : 'eine Frage';
  try {
    MailApp.sendEmail({ to: ANFRAGE_AN, subject: 'Angebot ' + a.nr + ': ' + (a.name || 'Kunde') + ' hat ' + (aktion === 'frage' ? 'eine Frage' : 'das Angebot ' + was),
      body: (a.name || 'Der Kunde') + ' (' + (a.mail || '–') + ') hat auf Angebot ' + a.nr + (a.summe ? ' (' + a.summe + ')' : '') + ' geantwortet: ' + was + '\n\n' + (text || '(keine Nachricht)'),
      name: "Ben's 3D Studio – Angebot", replyTo: a.mail || undefined });
  } catch (x) { }
  return { ok: true, aktion: aktion };
}

function angGesehen(d) {
  const ids = Array.isArray(d.ids) ? d.ids.map(String) : [];
  const l = angAntwortenLesen();
  l.forEach(function (x) { if (ids.indexOf(x.id) >= 0) x.neu = false; });
  angAntwortenSchreiben(l);
  return { ok: true };
}

// Links fuer Versand ausserhalb von E-Mail (z. B. WhatsApp)
function angLinks(d) {
  if (!d.angebot || !d.angebot.nr) return { ok: false, error: 'Angebotsnummer fehlt.' };
  const t = angebotRegistrieren(d.angebot, kurz(d.mail, 120));
  const u = function (a) { return ANGEBOT_URL + '?t=' + t + '&a=' + a; };
  return { ok: true, ja: u('ja'), nein: u('nein'), frage: u('frage') };
}
