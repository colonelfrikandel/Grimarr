// End-to-end collection workflow with loopback services and synthetic audio.
import http from 'node:http';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, mkdir, writeFile, readdir, rm } from 'node:fs/promises';
import path from 'node:path';
import os from 'node:os';
import assert from 'node:assert/strict';
import { libraryItems } from './library-fixture.mjs';

const root=await mkdtemp(path.join(os.tmpdir(),'grimarr-collections-'));
const config=path.join(root,'config'),downloads=path.join(root,'downloads'),library=path.join(root,'library');
await Promise.all([config,downloads,library].map(p=>mkdir(p,{recursive:true})));
const frame=Buffer.alloc(417);Buffer.from([0xff,0xfb,0x90,0x64]).copy(frame);
const audio=Buffer.concat(Array.from({length:60},()=>frame));
const hash='a'.repeat(40),author='Brandon Sanderson';
const files=['Collection/The Final Empire (standard)/01.mp3','Collection/The Final Empire (GraphicAudio)/01.mp3','Collection/The Well of Ascension/01.mp3','Collection/Unknown recording/01.mp3']
  .map((name,index)=>({name,index,size:audio.length,progress:0,priority:1}));
for(const file of files){const target=path.join(downloads,file.name);await mkdir(path.dirname(target),{recursive:true});await writeFile(target,audio);}
let added=false,adds=0,state='stoppedDL',server,cookie='',logs='',searches=[];
const mock=http.createServer(async(req,res)=>{
  const url=new URL(req.url,'http://localhost');let body='';for await(const chunk of req)body+=chunk;
  const json=value=>{res.setHeader('Content-Type','application/json');res.end(JSON.stringify(value));};
  if(url.pathname==='/api/v2/auth/login')return res.end('Ok.');
  if(url.pathname==='/api/v2/app/version')return res.end('v5.0.4');
  if(url.pathname==='/api/libraries/fixture/items')return json(await libraryItems(library));
  if(url.pathname==='/api/libraries/fixture/scan')return json({success:true});
  if(url.pathname==='/api/v1/search'){
    const query=url.searchParams.get('query');searches.push(query);
    return json(query===author?[{guid:'collection-fixture',title:`${author} Audiobook Collection English Unabridged`,indexer:'Fixture',indexerId:1,protocol:'torrent',size:4*audio.length,seeders:20,infoHash:hash,magnetUrl:`http://127.0.0.1:${mock.address().port}/2/download`}]:[]);
  }
  if(url.pathname==='/2/download'){res.statusCode=302;res.setHeader('Location',`magnet:?xt=urn:btih:${hash}`);return res.end();}
  if(url.pathname==='/api/v2/torrents/add'){
    assert(body.includes('MetadataReceived'));assert(body.includes(hash));adds++;added=true;return res.end('Ok.');
  }
  if(url.pathname==='/api/v2/torrents/info')return json(added?[{hash,state,progress:0.25,amount_left:audio.length*3,save_path:'/remote/downloads'}]:[]);
  if(url.pathname==='/api/v2/torrents/files')return json(files);
  if(url.pathname==='/api/v2/torrents/filePrio'){
    const data=new URLSearchParams(body);assert.equal(data.get('hash'),hash);
    for(const id of data.get('id').split('|'))files[Number(id)].priority=Number(data.get('priority'));
    return res.end('');
  }
  if(url.pathname==='/api/v2/torrents/start'){
    for(const file of files)if(file.priority>0)file.progress=1;
    state='uploading';return res.end('');
  }
  res.statusCode=404;res.end();
});
mock.listen(0,'127.0.0.1');await once(mock,'listening');
const probe=http.createServer();probe.listen(0,'127.0.0.1');await once(probe,'listening');const port=probe.address().port;await new Promise(r=>probe.close(r));
const base=`http://127.0.0.1:${port}`,mockUrl=`http://127.0.0.1:${mock.address().port}`;
async function waitFor(fn,label){for(let n=0;n<160;n++){if(await fn())return;await new Promise(r=>setTimeout(r,150));}throw Error(label+'\n'+logs);}
async function api(route,method='GET',body,status=200){const res=await fetch(base+'/api'+route,{method,headers:{'X-Grimarr':'1','Content-Type':'application/json',Cookie:cookie},body:body===undefined?undefined:JSON.stringify(body)});const text=await res.text();assert.equal(res.status,status,`${route}: ${text}`);return text?JSON.parse(text):null;}
async function start(){
  server=spawn(process.env.DOTNET_EXE||'dotnet',[path.resolve('src/Grimarr/bin/Debug/net10.0/Grimarr.dll'),'--contentRoot',path.resolve('src/Grimarr')],{env:{...process.env,ASPNETCORE_URLS:base,GRIMARR_CONFIG:config,GRIMARR_PASSWORD:'collection-fixture',GRIMARR_POLL_SECONDS:'1',PATH:(process.env.FFPROBE_DIR?process.env.FFPROBE_DIR+path.delimiter:'')+process.env.PATH},stdio:['ignore','pipe','pipe'],windowsHide:true});
  server.stdout.on('data',d=>logs+=d);server.stderr.on('data',d=>logs+=d);
  await waitFor(()=>fetch(base+'/health').then(r=>r.ok).catch(()=>false),'Server startup');
  const login=await fetch(base+'/api/login',{method:'POST',headers:{'X-Grimarr':'1','Content-Type':'application/json'},body:JSON.stringify({password:'collection-fixture'})});assert(login.ok);cookie=login.headers.get('set-cookie').split(';')[0];
}
async function stop(){if(server?.exitCode===null){server.kill();await once(server,'exit');}}
const getBook=async id=>(await api('/books')).find(b=>b.id===id);
const addBook=title=>api('/books','POST',{title,author,preferences:{narration:'standard',abridgement:'unabridged',minimumSeeders:1,preferM4b:true}});
try{
  await start();
  const settings=(await api('/settings')).settings;
  await api('/settings','PUT',{...settings,prowlarr:{url:mockUrl,apiKey:'fixture'},qbittorrent:{url:mockUrl,username:'admin',password:'fixture'},audiobookshelf:{url:mockUrl,apiKey:'fixture'},libraryId:'fixture',libraryRoot:library,downloadRoot:downloads,pathMappings:[{remote:'/remote/downloads',local:downloads}],automationEnabled:true});
  const first=await addBook('The Final Empire');
  await waitFor(async()=>((await getBook(first.id)).status==='available'),'First book imported');
  assert(searches.includes(author));assert.equal(adds,1);assert.deepEqual(files.map(f=>f.priority),[1,0,0,0]);
  const completedFirst=await getBook(first.id);assert.deepEqual(completedFirst.collectionFiles,[files[0].name]);
  assert((await readdir(completedFirst.importedPath)).includes('01.mp3'));
  console.log('PASS: Author fallback downloads only the standard edition and imports it independently');
  await stop();await start();
  const second=await addBook('The Well of Ascension');
  await waitFor(async()=>((await getBook(second.id)).status==='available'),'Second book imported');
  const completedSecond=await getBook(second.id);
  assert.equal(adds,1);assert.equal(completedFirst.torrentHash,completedSecond.torrentHash);
  assert.notEqual(completedFirst.importedPath,completedSecond.importedPath);assert.deepEqual(files.map(f=>f.priority),[1,0,1,0]);
  assert.deepEqual(completedSecond.collectionFiles,[files[2].name]);
  console.log('PASS: A second book reuses the torrent after restart and retains the first file priority');
  const third=await addBook('Unknown Book');
  await waitFor(async()=>((await getBook(third.id)).status==='collection-review'),'Ambiguous book requires review');
  assert.equal(adds,1);assert.deepEqual(files.map(f=>f.priority),[1,0,1,0]);
  await api(`/books/${third.id}/collection-review`,'POST',{indexes:[100]},400);
  await api(`/books/${third.id}/collection-review`,'POST',{indexes:[3]});
  await waitFor(async()=>((await getBook(third.id)).status==='available'),'Manual file import');
  assert.equal(adds,1);assert.deepEqual(files.map(f=>f.priority),[1,0,1,1]);
  console.log('PASS: Unclear matches require validated manual selection before enabling more files');
}finally{await stop();await new Promise(r=>mock.close(r));await rm(root,{recursive:true,force:true});}
