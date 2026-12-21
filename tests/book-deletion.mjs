import http from 'node:http';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, mkdir, writeFile, rm, stat } from 'node:fs/promises';
import { DatabaseSync } from 'node:sqlite';
import path from 'node:path';
import os from 'node:os';
import assert from 'node:assert/strict';

const root = await mkdtemp(path.join(os.tmpdir(), 'grimarr-delete-'));
const config = path.join(root, 'config'), library = path.join(root, 'library'), downloads = path.join(root, 'downloads');
await Promise.all([config, library, downloads].map(dir => mkdir(dir)));
const imported = path.join(library, 'Author', 'Book');
const source = path.join(downloads, 'original.m4b');
await mkdir(imported, { recursive: true });
await writeFile(path.join(imported, 'audio.m4b'), 'fixture audio');
await writeFile(source, 'original');
let exists = true, mode = 'ok', deletes = 0, qbitCalls = 0;
const mock = http.createServer(async (req, res) => {
  if (req.url.startsWith('/api/v2/')) { qbitCalls++; res.statusCode = 500; return res.end(); }
  if (!req.url.startsWith('/api/items/confirmed-item')) { res.statusCode = 404; return res.end(); }
  if (mode === 'offline') { res.statusCode = 503; return res.end(); }
  if (!exists) { res.statusCode = 404; return res.end(); }
  if (req.method === 'DELETE') {
    deletes++;
    assert.equal(req.url, '/api/items/confirmed-item?hard=1');
    if (mode === 'denied') { res.statusCode = 403; return res.end(); }
    exists = false;
    if (mode !== 'files-remain') await rm(imported, { recursive: true, force: true });
    return res.end();
  }
  res.setHeader('Content-Type', 'application/json');
  return res.end(JSON.stringify({ id: 'confirmed-item', libraryId: mode === 'wrong-library' ? 'other' : 'fixture', mediaType: 'book', path: '/audiobooks/Author/Book', relPath: mode === 'wrong-path' ? 'Other/Book' : 'Author/Book' }));
});
mock.listen(0, '127.0.0.1'); await once(mock, 'listening');
const probe = http.createServer(); probe.listen(0, '127.0.0.1'); await once(probe, 'listening');
const base = `http://127.0.0.1:${probe.address().port}`; await new Promise(resolve => probe.close(resolve));
let processHandle, db, cookie = '', checks = 0;
async function api(route, method = 'GET', body, status = 200, session = cookie, csrf = true) {
  const res = await fetch(base + '/api' + route, { method, headers: { 'Content-Type': 'application/json', Cookie: session, ...(csrf ? {'X-Grimarr':'1'} : {}) }, body: body === undefined ? undefined : JSON.stringify(body) });
  const text = await res.text(); assert.equal(res.status, status, route + ': ' + text); return text ? JSON.parse(text) : null;
}
async function check(label, fn) { await fn(); checks++; console.log('PASS:', label); }
try {
  processHandle = spawn(process.env.DOTNET_EXE || 'dotnet', [path.resolve('src/Grimarr/bin/Debug/net10.0/Grimarr.dll'), '--contentRoot', path.resolve('src/Grimarr')], { env: { ...process.env, ASPNETCORE_URLS: base, GRIMARR_CONFIG: config, GRIMARR_PASSWORD: 'deletion-fixture' }, stdio: 'ignore', windowsHide: true });
  for (let i=0; i<100; i++) { if (await fetch(base+'/health').then(r=>r.ok).catch(()=>false)) break; await new Promise(resolve=>setTimeout(resolve,100)); }
  const login = await fetch(base+'/api/login', {method:'POST',headers:{'Content-Type':'application/json','X-Grimarr':'1'},body:JSON.stringify({password:'deletion-fixture'})}); assert(login.ok); cookie=login.headers.get('set-cookie').split(';')[0];
  const settings = (await api('/settings')).settings;
  const mockUrl = `http://127.0.0.1:${mock.address().port}`;
  await api('/settings', 'PUT', {...settings, automationEnabled:false, libraryId:'fixture', libraryRoot:library, audiobookshelfLibraryPath:'/audiobooks', downloadRoot:downloads, audiobookshelf:{url:mockUrl,apiKey:'fixture'}, qbittorrent:{url:mockUrl,username:'fixture',password:'fixture'}});
  db = new DatabaseSync(path.join(config,'grimarr.db'));
  async function create(title, properties) {
    const book = await api('/books','POST',{title,author:'Author'});
    const raw = JSON.parse(db.prepare('SELECT json FROM books WHERE id=?').get(book.id).json);
    db.prepare('UPDATE books SET json=? WHERE id=?').run(JSON.stringify({...raw,...properties}),book.id);
    return book.id;
  }
  const linked = {status:'available',audiobookshelfItemId:'confirmed-item',verifiedLibraryId:'fixture',importedPath:imported};
  const failed = await create('Failed fixture',{status:'download-failed',torrentHash:'a'.repeat(40),suspended:true});
  await check('Deletion requires authentication and CSRF header',async()=>{await api('/books/'+failed,'DELETE',undefined,401,'');await api('/books/'+failed,'DELETE',undefined,403,cookie,false);});
  await check('A failed download can be deleted without touching the download client',async()=>{await api('/books/'+failed,'DELETE',undefined,204);assert(!(await api('/books')).some(b=>b.id===failed));assert.equal(qbitCalls,0);assert(await stat(source));});
  const missingLink=await create('Unconfirmed fixture',{status:'indexing'});
  await check('Unconfirmed items cannot request Audiobookshelf deletion',async()=>{await api('/books/'+missingLink+'?deleteFromAudiobookshelf=true','DELETE',undefined,409);assert((await api('/books')).some(b=>b.id===missingLink));assert.equal(deletes,0);});
  const keep=await create('Grimarr only',linked);
  await check('Grimarr-only removal keeps the linked audiobook and its files',async()=>{await api('/books/'+keep,'DELETE',undefined,204);assert(exists);assert(await stat(imported));assert.equal(deletes,0);});
  const book=await create('Delete both',linked), other=await create('Other reference',linked);
  const route='/books/'+book+'?deleteFromAudiobookshelf=true';
  await check('Multiple Grimarr references prevent deleting a shared item',async()=>{await api(route,'DELETE',undefined,409);assert.equal(deletes,0);await api('/books/'+other,'DELETE',undefined,204);});
  for(const failure of ['wrong-library','wrong-path','offline','denied']) {
    mode=failure;
    await check('Deletion fails safely on '+failure,async()=>{const previous=deletes;await api(route,'DELETE',undefined,400);assert(exists);assert((await api('/books')).some(b=>b.id===book));assert.equal(deletes,previous+(failure==='denied'?1:0));});
  }
  mode='files-remain';
  await check('An incomplete Audiobookshelf file deletion retains the Grimarr entry',async()=>{await api(route,'DELETE',undefined,400);assert(!exists);assert(await stat(imported));assert((await api('/books')).some(b=>b.id===book));await api(route,'DELETE',undefined,400);});
  await rm(imported,{recursive:true});
  await check('Already deleted linked items can be removed after the files are gone',async()=>{await api(route,'DELETE',undefined,204);assert(!(await api('/books')).some(b=>b.id===book));});
  exists=true;mode='ok';await mkdir(imported,{recursive:true});await writeFile(path.join(imported,'audio.m4b'),'fixture');
  const final=await create('Complete delete',linked);
  await check('Permanent deletion verifies the exact item and removes the library copy only',async()=>{await api('/books/'+final+'?deleteFromAudiobookshelf=true','DELETE',undefined,204);assert(!exists);await assert.rejects(stat(imported));assert(await stat(source));assert.equal(qbitCalls,0);assert(!(await api('/books')).some(b=>b.id===final));});
  console.log(`${checks} book deletion integration checks passed.`);
} finally {
  db?.close();
  if(processHandle?.exitCode===null){processHandle.kill();await once(processHandle,'exit');}
  await new Promise(resolve=>mock.close(resolve));await rm(root,{recursive:true,force:true});
}
