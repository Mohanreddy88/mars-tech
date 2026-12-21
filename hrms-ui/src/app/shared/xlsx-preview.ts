/**
 * A small reader for the preview window: the first sheets of an .xlsx file as rows of text, using the
 * browser's own unzip (DecompressionStream) — no library. Good enough to look at an export before saving
 * it; formulas show their saved value, formatting is ignored.
 */
export interface SheetPreview { name: string; rows: string[][]; more: boolean; }

const MAX_ROWS = 300;
const MAX_COLS = 40;

export async function readXlsx(blob: Blob, maxSheets = 5): Promise<SheetPreview[]> {
  const files = await unzip(new Uint8Array(await blob.arrayBuffer()));
  const xml = (path: string) => files.get(path) ? new DOMParser().parseFromString(files.get(path)!, 'application/xml') : null;

  const shared: string[] = [];
  const sst = xml('xl/sharedStrings.xml');
  sst?.querySelectorAll('si').forEach(si =>
    shared.push(Array.from(si.getElementsByTagName('t')).map(t => t.textContent ?? '').join('')));

  // Sheet names in workbook order, and where each sheet's file is
  const book = xml('xl/workbook.xml');
  const rels = xml('xl/_rels/workbook.xml.rels');
  const target = new Map<string, string>();
  rels?.querySelectorAll('Relationship').forEach(r => target.set(r.getAttribute('Id') ?? '', r.getAttribute('Target') ?? ''));
  const sheets = Array.from(book?.getElementsByTagName('sheet') ?? []).slice(0, maxSheets).map(s => {
    const rid = s.getAttribute('r:id') ?? s.getAttributeNS('http://schemas.openxmlformats.org/officeDocument/2006/relationships', 'id') ?? '';
    let path = target.get(rid) ?? '';
    path = path.startsWith('/') ? path.slice(1) : 'xl/' + path.replace(/^\.\//, '');
    return { name: s.getAttribute('name') ?? 'Sheet', path };
  });

  return sheets.map(s => {
    const doc = xml(s.path);
    const rows: string[][] = [];
    let more = false;
    doc?.querySelectorAll('sheetData > row').forEach(row => {
      const r = Number(row.getAttribute('r') ?? rows.length + 1) - 1;
      if (r >= MAX_ROWS) { more = true; return; }
      while (rows.length <= r) rows.push([]);
      row.querySelectorAll('c').forEach(c => {
        const col = colIndex(c.getAttribute('r') ?? '');
        if (col < 0 || col >= MAX_COLS) return;
        const type = c.getAttribute('t');
        const v = c.getElementsByTagName('v')[0]?.textContent ?? '';
        let text = v;
        if (type === 's') text = shared[Number(v)] ?? '';
        else if (type === 'inlineStr') text = Array.from(c.getElementsByTagName('t')).map(t => t.textContent ?? '').join('');
        else if (type === 'b') text = v === '1' ? 'TRUE' : 'FALSE';
        else if (v !== '' && !isNaN(Number(v)) && v.includes('.')) text = String(Math.round(Number(v) * 10000) / 10000);
        const cells = rows[r];
        while (cells.length <= col) cells.push('');
        cells[col] = text;
      });
    });
    const width = Math.max(0, ...rows.map(r => r.length));
    rows.forEach(r => { while (r.length < width) r.push(''); });
    return { name: s.name, rows, more };
  });
}

/** "C12" → 2. */
function colIndex(ref: string): number {
  const m = /^([A-Z]+)/.exec(ref);
  if (!m) return -1;
  return m[1].split('').reduce((n, ch) => n * 26 + ch.charCodeAt(0) - 64, 0) - 1;
}

/** The text files of a zip (only the .xml parts are needed). */
async function unzip(data: Uint8Array): Promise<Map<string, string>> {
  const view = new DataView(data.buffer, data.byteOffset, data.byteLength);
  // End of central directory: the last 0x06054b50 signature
  let eocd = -1;
  for (let i = data.length - 22; i >= Math.max(0, data.length - 65557); i--)
    if (view.getUint32(i, true) === 0x06054b50) { eocd = i; break; }
  if (eocd < 0) throw new Error('Not a valid Excel file.');
  const count = view.getUint16(eocd + 10, true);
  let p = view.getUint32(eocd + 16, true);
  const out = new Map<string, string>();
  const dec = new TextDecoder();
  for (let n = 0; n < count; n++) {
    if (view.getUint32(p, true) !== 0x02014b50) break;
    const method = view.getUint16(p + 10, true);
    const size = view.getUint32(p + 20, true);
    const nameLen = view.getUint16(p + 28, true), extraLen = view.getUint16(p + 30, true), commentLen = view.getUint16(p + 32, true);
    const local = view.getUint32(p + 42, true);
    const name = dec.decode(data.subarray(p + 46, p + 46 + nameLen));
    p += 46 + nameLen + extraLen + commentLen;
    if (!name.endsWith('.xml') && !name.endsWith('.rels')) continue;
    const start = local + 30 + view.getUint16(local + 26, true) + view.getUint16(local + 28, true);
    const raw = data.subarray(start, start + size);
    if (method === 0) out.set(name, dec.decode(raw));
    else if (method === 8) out.set(name, await inflate(raw));
  }
  return out;
}

async function inflate(raw: Uint8Array): Promise<string> {
  const stream = new Blob([raw as BlobPart]).stream().pipeThrough(new DecompressionStream('deflate-raw'));
  return await new Response(stream).text();
}
