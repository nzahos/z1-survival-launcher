'use strict';
const fs = require('node:fs'), path = require('node:path'), crypto = require('node:crypto');
const assert = require('node:assert/strict');
const root = path.resolve(__dirname,'..');
const runtime = path.join(root,'Server','Runtime');
const stamp = () => new Date().toISOString().replaceAll(':','-').replace('.','-')+'-'+crypto.randomUUID().slice(0,8);
const read = file => JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,''));
// On Windows even an otherwise valid replacement can briefly lose the
// race with a file reader. Never remove or truncate the existing target.
const sharingConflict=e=>process.platform==='win32'&&['EPERM','EBUSY','EACCES'].includes(e.code);
const pause=new Int32Array(new SharedArrayBuffer(4));
function commit(file,obj,durable){
  const tmp=file+'.'+crypto.randomUUID()+'.tmp';
  fs.writeFileSync(tmp,JSON.stringify(obj,null,2)+'\n',{flag:'wx',mode:0o600});
  // A save must complete or propagate an error to the save guard.
  // Retry the same staged bytes only on short sharing conflicts.
  for(let n=0;;n++)try{fs.renameSync(tmp,file);return;}
  catch(error){
    if(durable&&n<6&&sharingConflict(error)){
      Atomics.wait(pause,0,0,1<<n);
      continue;
    }
    // Only this invocation's new temporary, never a pre-existing file.
    try{fs.unlinkSync(tmp);}catch{}
    throw error;
  }
}
function write(file,obj){commit(file,obj,true);}
// Replaceable dashboard and roster updates must never hold up the zone.
// A new report supersedes any outstanding timer. Closing the reporter
// cancels it, so an older tick cannot replace the final stopped state.
function liveFile(file){
  let timer,closed=false,reported=false;
  function cancel(){clearTimeout(timer);timer=undefined;}
  function post(value){
    if(closed)return;
    cancel();
    let delay=4;
    function deliver(){
      timer=undefined;
      try{commit(file,value,false);reported=false;}
      catch(error){
        if(!sharingConflict(error)||delay>1024){
          if(!reported)console.warn('Cannot update '+path.basename(file),error.code);
          reported=true;return;
        }
        timer=setTimeout(deliver,delay);timer.unref();delay*=2;
      }
    }
    deliver();
  }
  function stop(last){
    cancel();closed=true;
    if(last!==undefined)write(file,last);
  }
  return {post,stop};
}
function paths(profile=false) {
  assert([false,true,'lab','coop'].includes(profile),'Unrecognized profile');
  const trial=profile===true||profile==='lab', lab=profile==='lab',coop=profile==='coop';
  const base=profile?path.join(root,'State',coop?'Coop':lab?'Lab':'Trial'):root;
  const state=path.join(base,'State'), world=path.join(base,'World'), backups=path.join(base,'Backups');
  const config=path.join(base,'Server','Config','solo.yaml');
  const logs=path.join(base,'Logs');
  for (const dir of [state,world,backups,logs,path.dirname(config)]) {
    fs.mkdirSync(dir,{recursive:true});
    assert(!fs.lstatSync(dir).isSymbolicLink(),'Unexpected directory link: '+dir);
  }
  if(profile && !fs.existsSync(config)) fs.copyFileSync(path.join(root,'Server','Config','survival.example.yaml'),config,fs.constants.COPYFILE_EXCL);
  return {base,state,world,backups,config,logs,trial,lab,coop,lock:path.join(state,'owner.json'),status:path.join(state,'status.json'),
    history:path.join(state,'established.json'),session:path.join(state,'client.json')};
}
function alive(pid) {
  if (!Number.isSafeInteger(pid)||pid<=0) return false;
  try { process.kill(pid,0); return true; } catch(e) { return e.code!=='ESRCH'; }
}
// One atomic lease covers server start, play, save snapshots and restore.
// A crash leaves an explicit recovery blocker instead of guessing which files were flushed.
function acquire(p,mode) {
  const updating=()=>fs.existsSync(path.join(root,'State','Updates','pending.json'));
  if(updating())throw Error('Launcher update in progress. Reopen the launcher before starting a world.');
  const owner={pid:process.pid,id:crypto.randomUUID(),mode,created:new Date().toISOString()};
  if(p.key)owner.worldKey=p.key;
  const tmp=path.join(p.state,'lease-'+owner.id+'.json');
  write(tmp,owner);
  try { fs.linkSync(tmp,p.lock); }
  catch(e) {
    if(e.code!=='EEXIST') throw e;
    const other=read(p.lock);
    throw Error(alive(other.pid)?'Busy: '+other.mode+' already active (PID '+other.pid+').':'Unclean shutdown. Preserve the world and check recovery instructions before restarting.');
  } finally {fs.unlinkSync(tmp);}
  if(updating()){
    release(p,owner);
    throw Error('Wait for the launcher update to finish.');
  }
  return owner;
}
function release(p,owner) {
  assert.equal(read(p.lock).id,owner.id,'Lease changed');
  fs.unlinkSync(p.lock);
}
function list(dir) {
  assert(fs.lstatSync(dir).isDirectory(),'Missing directory: '+dir);
  const out=[];
  for(const e of fs.readdirSync(dir,{withFileTypes:true})) {
    if(e.isSymbolicLink()||!(e.isDirectory()||e.isFile()))throw Error('Unsafe file: '+e.name);
    if(e.isDirectory())out.push(...list(path.join(dir,e.name)).map(f=>e.name+'/'+f));
    else out.push(e.name);
  }
  return out.sort();
}
function checkWorld(world,{allowNew=true}={}) {
  const files=list(world);
  if(!files.length && allowNew && !fs.readdirSync(world).length)return {fresh:true,characters:0};
  const h=path.join(world,'h1emu');
  const meta=read(path.join(h,'worlddata','world.json'));
  const arrays=['single_player_characters2016','single_player_accountitems','worlddata/vehicles','worlddata/construction','worlddata/worldconstruction','worlddata/crops','worlddata/traps'];
  const counts={};
  const upkeep=path.join(h,'worlddata','upkeep.json');
  if(fs.existsSync(upkeep))require('./upkeep.cjs').validate(read(upkeep));
  const field=path.join(h,'worlddata','field.json');
  if(fs.existsSync(field))counts['worlddata/field']=require('./field.cjs').validate(read(field)).length;
  for(const name of arrays) {
    const value=read(path.join(h,name+'.json'));
    assert(Array.isArray(value),'Invalid save: '+name);
    counts[name]=value.length;
    if(name==='single_player_characters2016') {
      const ids=new Set();
      for(const c of value) {
        assert(c && c.characterId && !ids.has(c.characterId),'Missing or duplicate character ID');
        assert(typeof c.characterName==='string' && c.characterName.length,'Missing character name');
        assert(Array.isArray(c.position)&&c.position.length===4&&c.position.every(Number.isFinite),'Invalid character position');
        if(c.worldSaveVersion!=null)assert.equal(c.worldSaveVersion,2,'Character version mismatch');
        ids.add(c.characterId);
      }
    }
  }
  assert(meta&&typeof meta==='object'&&!Array.isArray(meta),'Invalid world metadata');
  if(Object.keys(meta).length) {
    assert.equal(meta.serverId,2,'Unexpected world ID');
    assert.equal(meta.worldSaveVersion,2,'World version mismatch. Refusing the upstream reset.');
    assert(/^0x[a-f0-9]+$/i.test(meta.lastItemGuid),'Invalid item counter');
  } else assert(allowNew && !Object.values(counts).some(Boolean),'Refusing to treat existing data as a fresh world');
  return {fresh:!Object.keys(meta).length,characters:counts.single_player_characters2016,counts};
}
function hash(file) { return crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex'); }
function validateForStart(p) {
  const existing=checkWorld(p.world);
  if(p.coop&&existing.characters) {
    const rows=read(path.join(p.world,'h1emu','single_player_characters2016.json'));
    assert(rows.every(c=>c.privateSlot==='host'||require('./friends.cjs').guest(c.privateSlot)) &&
      new Set(rows.map(c=>c.privateSlot)).size===rows.length,'Invalid multiplayer character ownership. Check the private backup.');
  }
  if(existing.fresh&&(fs.existsSync(p.history)||fs.readdirSync(p.backups).some(n=>n.includes('-shutdown'))))
    throw Error('This world previously had a save. Refusing to start over. Inspect the backups.');
  return existing;
}
function established(p) {
  const summary=checkWorld(p.world,{allowNew:false});
  if(!fs.existsSync(p.history))write(p.history,{version:2,firstVerified:new Date().toISOString()});
  return summary;
}
function inventory(dir) {return Object.fromEntries(list(dir).map(f=>[f,hash(path.join(dir,f))]));}
function verifySnapshot(p,id) {
  if(!/^\d{4}-\d\d-\d\dT[\d-]+Z-[a-f\d]{8}-(manual|startup|shutdown|before-restore|recovery)$/.test(id))throw Error('Invalid backup name');
  const dir=path.join(p.backups,id);
  assert(fs.lstatSync(dir).isDirectory(),'Invalid snapshot directory');
  const data=path.join(dir,'data'), index=read(path.join(dir,'snapshot.json'));
  assert.equal(index.id,id);assert.equal(index.version,'0.50.0');
  assert.deepEqual(inventory(data),index.files,'Backup verification failed');
  assert(fs.lstatSync(path.join(data,'solo.yaml')).isFile());
  checkWorld(path.join(data,'World'));
  return data;
}
function snapshot(p,reason,lease) {
  assert.equal(read(p.lock).id,lease.id);
  assert(['manual','startup','shutdown','before-restore','recovery'].includes(reason));
  const summary=checkWorld(p.world);
  const id=stamp()+'-'+reason, dir=path.join(p.backups,id), tmp=dir+'.partial', data=path.join(tmp,'data');
  fs.mkdirSync(data,{recursive:true});
  assert(fs.lstatSync(p.config).isFile());
  const before=inventory(p.world), cfg=hash(p.config);
  fs.cpSync(p.world,path.join(data,'World'),{recursive:true,errorOnExist:true,force:false});
  fs.copyFileSync(p.config,path.join(data,'solo.yaml'),fs.constants.COPYFILE_EXCL);
  const files=inventory(data);
  assert.deepEqual(inventory(path.join(data,'World')),before,'Copy mismatch');
  assert.deepEqual(inventory(p.world),before,'World changed during backup');
  assert.equal(files['solo.yaml'],cfg);
  write(path.join(tmp,'snapshot.json'),{id,version:'0.50.0',created:new Date().toISOString(),summary,files});
  fs.renameSync(tmp,dir);
  verifySnapshot(p,id);
  console.log('Verified backup '+id);
  return id;
}
function restore(p,id,lease) {
  assert.equal(lease.mode,'restore');assert.equal(read(p.lock).id,lease.id);
  const data=verifySnapshot(p,id);
  if(checkWorld(path.join(data,'World')).fresh)throw Error('An empty initial directory cannot be restored as a saved game.');
  const previous=snapshot(p,'before-restore',lease);
  const folder=path.join(p.state,'restore-'+stamp());
  fs.mkdirSync(folder);
  fs.cpSync(data,path.join(folder,'next'),{recursive:true,force:false,errorOnExist:true});
  assert.deepEqual(inventory(path.join(folder,'next')),read(path.join(p.backups,id,'snapshot.json')).files);
  const pairs=[[p.world,'World'],[p.config,'solo.yaml']], done=[];
  try {
    for(const [live,name] of pairs) {
      const old=path.join(folder,'previous-'+name), staged=path.join(folder,'next',name);
      fs.renameSync(live,old);done.push([old,live]);
      fs.renameSync(staged,live);done.push([live,staged]);
    }
    established(p);
    assert.deepEqual(inventory(p.world),inventory(path.join(data,'World')));
    assert.equal(hash(p.config),hash(path.join(data,'solo.yaml')));
  } catch(e) {
    for(const [from,to] of done.reverse())fs.renameSync(from,to);
    throw e;
  }
  console.log('Restored '+id+'. Previous world preserved in '+previous);
  return previous;
}
module.exports={root,runtime,paths,stamp,alive,read,write,liveFile,acquire,release,checkWorld,validateForStart,established,hash,inventory,snapshot,verifySnapshot,restore};
