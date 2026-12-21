// Real owner API and persisted workflow state, with isolated loopback download-client fixtures.
import http from 'node:http';
import {spawn} from 'node:child_process';
import {once} from 'node:events';
import {mkdtemp,mkdir,readFile,rm} from 'node:fs/promises';
import {DatabaseSync} from 'node:sqlite';
import path from 'node:path';
import os from 'node:os';
import assert from 'node:assert/strict';
const root=await mkdtemp(path.join(os.tmpdir(),'grimarr-settings-diagnostics-')),config=path.join(root,'config');await mkdir(config);
let mode='active',writes=0,logs='',server,db,cookie='',checks=0;
const initial='settings-diagnostics-fixture';
const mock=http.createServer(async(req,res)=>{
 const send=value=>{res.setHeader('Content-Type','application/json');res.end(JSON.stringify(value));};
 if(mode==='outage'){res.statusCode=503;return res.end('private-client-error-sentinel');}
 if(req.url==='/api/v2/auth/login'){res.setHeader('Set-Cookie','SID=fixture');return res.end('Ok.');}
 if(req.url.startsWith('/api/v2/torrents/info')){
  if(mode==='missing')return send([]);
  const states={active:'downloading',metadata:'metaDL',noseeds:'stalledDL',reported:'stalledDL',partial:'stalledDL',queued:'queuedDL',paused:'stoppedDL',checking:'checkingDL',storage:'error',unknown:'stalledDL'};
  const torrent={state:states[mode],progress:0.4,amount_left:30,tracker:'https://private-tracker-sentinel',content_path:'/private-client-path'};
  if(mode!=='unknown')Object.assign(torrent,{dlspeed:mode==='active'?1024:0,num_seeds:mode==='active'?2:0,num_leechs:mode==='partial'?3:0,num_complete:mode==='reported'?4:0,availability:mode==='partial'?0.5:0,eta:mode==='active'?60:8640000});
  return send([torrent]);
 }
 writes++;res.statusCode=500;res.end('Unexpected mutation');
});mock.listen(0,'127.0.0.1');await once(mock,'listening');
const probe=http.createServer();probe.listen(0,'127.0.0.1');await once(probe,'listening');const port=probe.address().port;await new Promise(r=>probe.close(r));const base=`http://127.0.0.1:${port}`;
async function request(route,method='GET',body,status=200,session=cookie,csrf=true){const response=await fetch(base+'/api'+route,{method,headers:{'Content-Type':'application/json',...(csrf?{'X-Grimarr':'1'}:{}),Cookie:session},body:body===undefined?undefined:JSON.stringify(body)});const text=await response.text();assert.equal(response.status,status,route+': '+text);return {response,value:text?JSON.parse(text):null};}
async function api(...args){return (await request(...args)).value;}
async function login(password){return (await request('/login','POST',{password},200,'')).response.headers.get('set-cookie').split(';')[0];}
async function check(label,fn){await fn();checks++;console.log('PASS:',label);}
try{
 server=spawn(process.env.DOTNET_EXE||'dotnet',[path.resolve('src/Grimarr/bin/Debug/net10.0/Grimarr.dll'),'--contentRoot',path.resolve('src/Grimarr')],{env:{...process.env,ASPNETCORE_URLS:base,GRIMARR_CONFIG:config,GRIMARR_PASSWORD:initial,GRIMARR_DASHBOARD_STATS:"true"},stdio:['ignore','pipe','pipe'],windowsHide:true});server.stdout.on('data',d=>logs+=d);server.stderr.on('data',d=>logs+=d);
 let ready=false;for(let i=0;i<100;i++){try{if((await fetch(base+'/health')).ok){ready=true;break;}}catch{}await new Promise(r=>setTimeout(r,100));}assert(ready,logs);cookie=await login(initial);
 const s=(await api('/settings')).settings;s.qbittorrent={url:`http://127.0.0.1:${mock.address().port}`,username:'fixture',password:'private-qbit-fixture'};s.downloadRoot=path.join(root,'downloads');s.libraryRoot=path.join(root,'library');await Promise.all([s.downloadRoot,s.libraryRoot].map(p=>mkdir(p)));s.automationEnabled=false;await api('/settings','PUT',s);
 const created=await api('/books/quick-add','POST',{title:'Diagnostics fixture',author:'Fixture author',source:'a'.repeat(40)});
 db=new DatabaseSync(path.join(config,'grimarr.db'));const original=JSON.parse(db.prepare('SELECT json FROM books WHERE id=?').get(created.id).json);Object.assign(original,{status:'downloading',torrentHash:'a'.repeat(40),suspended:true,nextSearch:new Date(Date.now()+3600000).toISOString(),lastProgressAt:new Date(Date.now()-300000).toISOString(),lastDownloadCheck:new Date(Date.now()-60000).toISOString(),missingSince:new Date(Date.now()-60000).toISOString()});db.prepare('UPDATE books SET json=? WHERE id=?').run(JSON.stringify(original),created.id);
 await check('Opt-in dashboard exposes only aggregate workflow counts without a session',async()=>{
  const cases={available:{available:1,wanted:0,queued:0,failed:0},wanted:{available:0,wanted:1,queued:0,failed:0},'library-review':{available:0,wanted:1,queued:0,failed:0},downloading:{available:0,wanted:0,queued:1,failed:0},'import-pending':{available:0,wanted:0,queued:1,failed:0},'download-failed':{available:0,wanted:0,queued:0,failed:1},'import-failed':{available:0,wanted:0,queued:0,failed:1}};
  for(const [status,counts] of Object.entries(cases)){
   db.prepare('UPDATE books SET json=? WHERE id=?').run(JSON.stringify({...original,status,audiobookshelfItemId:status==='available'?'fixture-item':null}),created.id);
   assert.deepEqual(await api('/dashboard/stats','GET',undefined,200,''),counts);
  }
  db.prepare('UPDATE books SET json=? WHERE id=?').run(JSON.stringify(original),created.id);
  await api('/books','GET',undefined,401,'');
 });
 const route='/books/'+created.id+'/diagnostics';
 await check('Diagnostics require owner authentication and the mutation header',async()=>{await api(route,'POST',{},401,'');await api(route,'POST',{},403,cookie,false);});
 for(const [fixture,code] of Object.entries({active:'downloading',metadata:'metadata',noseeds:'no-peers',reported:'waiting-connections',partial:'partial-availability',queued:'queued',paused:'paused',checking:'checking',storage:'storage-error',unknown:'waiting',missing:'missing'})){
  mode=fixture;await check('Diagnostic refresh explains '+fixture,async()=>assert.equal((await api(route,'POST',{})).downloadHealth.code,code));
 }
 mode='active';const sample=(await api(route,'POST',{})).downloadHealth;mode='outage';
 await check('Connection failures mark existing metrics stale without leaking service errors',async()=>{const result=await api(route,'POST',{});assert(result.downloadHealth.stale);assert.equal(result.downloadHealth.sampledAt,sample.sampledAt);assert.equal(result.downloadHealth.etaSeconds,null);assert(!JSON.stringify(result).includes('private-client-error-sentinel'));});
 await check('Observing diagnostics preserves paused workflow, recovery clocks and failure policy',async()=>{const after=JSON.parse(db.prepare('SELECT json FROM books WHERE id=?').get(created.id).json);for(const field of ['status','suspended','torrentHash','failedReleases','progress'])assert.deepEqual(after[field],original[field],field);for(const field of ['nextSearch','lastProgressAt','lastDownloadCheck','missingSince'])assert.equal(Date.parse(after[field]),Date.parse(original[field]),field);assert.equal(writes,0);assert(!(await api('/settings')).settings.automationEnabled);});
 await check('Diagnostics omit private client paths, tracker data and connection passwords',async()=>{const text=JSON.stringify(await api('/books'));for(const privateValue of ['private-tracker-sentinel','private-client-path','private-qbit-fixture'])assert(!text.includes(privateValue));});
 await check('Unknown books and non-download stages cannot be inspected as transfers',async()=>{await api('/books/missing/diagnostics','POST',{},404);const changed={...original,status:'available'};db.prepare('UPDATE books SET json=? WHERE id=?').run(JSON.stringify(changed),created.id);await api(route,'POST',{},400);db.prepare('UPDATE books SET json=? WHERE id=?').run(JSON.stringify(original),created.id);});
 db.close();
 const secondCookie=await login(initial);
 const payload={currentPassword:initial,newPassword:'',confirmation:''};
 await check('Password changes require authentication and the mutation header',async()=>{await api('/password','POST',payload,401,'');await api('/password','POST',payload,403,cookie,false);});
 for(const [label,body] of [['mismatched confirmation',{...payload,confirmation:'different'}],['incorrect current password',{...payload,currentPassword:'wrong'}],['missing fields',{newPassword:'',confirmation:''}]]){
  await check('Password change rejects '+label+' without mutating credentials or logging out',async()=>{const before=await readFile(path.join(config,'owner-password.json'),'utf8');await api('/password','POST',body,400);assert.equal(await readFile(path.join(config,'owner-password.json'),'utf8'),before);await api('/session');});
 }
 await check('An explicitly empty password revokes both existing browser sessions immediately',async()=>{await api('/password','POST',payload);await api('/session','GET',undefined,401);await api('/session','GET',undefined,401,secondCookie);});
 cookie=await login('');const old=cookie;const unicode='  é🔒$" new password  ';
 await check('Empty current passwords and exact Unicode new passwords work without restarting',async()=>{await api('/password','POST',{currentPassword:'',newPassword:unicode,confirmation:unicode});await api('/session','GET',undefined,401,old);cookie=await login(unicode);await api('/session');const record=await readFile(path.join(config,'owner-password.json'),'utf8');assert(!record.includes(unicode));assert.equal(JSON.parse(record).Iterations,600000);});
 await check('Password changes have a separate authenticated attempt limit',async()=>{await api('/password','POST',{currentPassword:unicode,newPassword:'x',confirmation:'x'},429);await api('/session');});
 await check('Changing passwords does not save or change service settings',async()=>assert.equal((await api('/settings')).settings.qbittorrent.url,s.qbittorrent.url));
 assert(!logs.includes(unicode));console.log(`${checks} settings/diagnostics integration checks passed.`);
}finally{
 try{db?.close();}catch{}
 if(server?.exitCode===null){server.kill();await once(server,'exit');}
 await new Promise(r=>mock.close(r));await rm(root,{recursive:true,force:true});
}
