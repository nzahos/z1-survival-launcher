'use strict';
// Only the local launcher writes policy and kick requests. Neither a remote
// packet, an alias, a character name nor an IP address grants this authority.
const fs=require('node:fs'),path=require('node:path');
const {randomBytes}=require('node:crypto');
const {read,write}=require('./world.cjs');
const {guest,label}=require('./friends.cjs');
const nonce=()=>randomBytes(16).toString('hex');
const token=v=>typeof v==='string'&&/^[a-f0-9]{32}$/.test(v);
const defaults=()=>({version:1,revision:'0'.repeat(32),allowEveryone:false,admins:[],denied:[],banned:[]});
function policy(data){
  if(!data||data.version!==1||!token(data.revision)||typeof data.allowEveryone!=='boolean')
    throw Error('Check the host player settings.');
  const used=new Set();
  function members(rows){
    if(!Array.isArray(rows))throw Error('Check the host player list.');
    for(const id of rows){
      if(!guest(id)||used.has(id))throw Error('Invalid or conflicting guest rule.');
      used.add(id);
    }
    return new Set(rows);
  }
  const admins=members(data.admins),denied=members(data.denied),bans=members(data.banned);
  return {
    revision:data.revision,allowEveryone:data.allowEveryone,
    banned:id=>bans.has(id),
    allowed:id=>id==='host'||(guest(id)&&!bans.has(id)&&!denied.has(id)&&(data.allowEveryone||admins.has(id)))
  };
}
function moderation(p,server){
  const file=path.join(p.state,'moderation.json'),history=path.join(p.state,'visits.json'),kick=path.join(p.state,'kick.json');
  const visits=fs.existsSync(history)?read(history):[];
  if(!Array.isArray(visits)||visits.some(v=>!v||!guest(v.slot)||typeof v.name!=='string'||
    !Number.isSafeInteger(v.first)||!Number.isSafeInteger(v.last)))throw Error('Check the host player history.');
  const people=new Map(visits.map(v=>[v.slot,v])),connections=new Map();
  if(people.size!==visits.length)throw Error('Duplicate saved player history.');
  let rules=policy(defaults()),stamp,failed=false,receipt=null,game;
  const allowed=id=>id==='host'||(!failed&&rules.allowed(id)&&connections.get(id)?.ending===false);
  function disconnect(id,reason){
    const socket=connections.get(id);
    if(socket?.ending)return false;
    if(socket)socket.ending=true;
    try{game?.remove(id,reason);}finally{socket?.end(reason);}
    return !!socket;
  }
  function reconcile(){
    game?.revoke();
    for(const id of connections.keys())if(rules.banned(id))disconnect(id,'banned');
  }
  function refresh(initial=false){
    let changed=false;
    try{
      const stat=fs.statSync(file,{throwIfNoEntry:false,bigint:true});
      const next=stat?[stat.ino,stat.mtimeNs,stat.size].join(':'):'none';
      if(!stat&&stamp&&stamp!=='none')throw Error('Player settings disappeared.');
      if(next!==stamp||failed){
        rules=policy(stat?read(file):defaults());stamp=next;
        failed=false;changed=true;
      }
    }catch(e){
      if(initial)throw e;
      if(!failed){failed=true;changed=true;console.warn('Check player settings. Guest access paused.');}
    }
    if(changed)reconcile();
  }
  function enter(slot,name,end){
    if(!guest(slot)||failed||rules.banned(slot)||connections.has(slot))throw Error('Guest access unavailable.');
    const now=Date.now(),before=people.get(slot);
    const next={slot,name:label(name)||before?.name||'',first:before?.first??now,last:now};
    people.set(slot,next);
    try{write(history,[...people.values()]);}
    catch(e){if(before)people.set(slot,before);else people.delete(slot);throw e;}
    const session={slot,id:nonce(),end,ending:false};
    connections.set(slot,session);
    return ()=>{if(connections.get(slot)===session)connections.delete(slot);};
  }
  function tick(){
    refresh();
    if(!fs.existsSync(kick))return;
    let request;
    try{request=read(kick);}catch{return;}
    // The nonce belongs only to this particular connection. An old click
    // from before a restart or a reconnect cannot kick the new session.
    if(token(request?.id)&&request.id!==receipt?.id){
      const entry=connections.get(request.slot);
      const eligible=request.server===server&&entry&&entry.id===request.session&&
        Number.isSafeInteger(request.at)&&Math.abs(Date.now()-request.at)<=10000;
      receipt={id:request.id,ok:!!eligible&&disconnect(request.slot,'kicked')};
    }
    try{fs.unlinkSync(kick);}catch{ /* A sharing conflict is retried next tick. */ }
  }
  function board(){
    return {revision:rules.revision,allowEveryone:rules.allowEveryone,policyError:failed,kick:receipt,
      connections:[...connections.values()].filter(c=>!c.ending).map(c=>({slot:c.slot,session:c.id}))};
  }
  refresh(true);
  return {tick,refresh,board,allowed,banned:id=>rules.banned(id),paused:()=>failed,enter,
    attach(owner){game=owner;reconcile();}};
}
module.exports={moderation,defaults,policy};
