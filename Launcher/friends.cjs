'use strict';
// Online limits are separate from durable access. Every new visitor gets a
// fresh identifier. Never assign a survivor merely because someone went offline.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {randomBytes,createHmac}=require('node:crypto');
const {read,write}=require('./world.cjs');
const dynamic=id=>typeof id==='string'&&/^friend[a-f0-9]{24}$/.test(id);
const guest=id=>typeof id==='string'&&(/^guest[1-7]$/.test(id)||dynamic(id));
const ceiling=2147483647;
const valid=n=>Number.isInteger(n)&&n>=0&&n<=ceiling;
const label=raw=>typeof raw==='string'?Array.from(raw.normalize('NFC').replace(/[^\p{L}\p{N} '.-]/gu,'').trim()).slice(0,24).join(''):'';
const available=(max,connected)=>max===0?ceiling:Math.max(0,max-1-connected);
const display=n=>n===0?'No limit':String(n);
// Only take changes from the local dashboard. A running server never
// disconnects players when a new limit would be below current use.
function hosting(p) {
  const file=path.join(p.state,'hosting.json');
  let observed=-1,next=8;
  function refresh(count) {
    let modified;
    try{modified=fs.statSync(file,{throwIfNoEntry:false})?.mtimeMs??0;}
    catch{if(observed<0)throw Error('Cannot read the host settings.');return;}
    if(modified!==observed) {
      try{
        const value=modified?read(file).maxPlayers:8;
        if(!valid(value))throw Error('Use a whole number for Max players, or 0 for Unlimited.');
        next=value;observed=modified;
      }catch(e){
        if(observed<0)throw e;
        // Keep the last valid setting if an external edit is incomplete.
        return;
      }
    }
    // Show the occupied places while the group shrinks. Admission uses
    // the requested value as soon as the host applies it.
    p.capacity=next===0?0:Math.max(next,count+1);
  }
  refresh(0);
  return {refresh,get requested(){return next;}};
}
function register(p,key,keys) {
  const file=path.join(p.state,'friends.json');
  const rows=fs.existsSync(file)?read(file):[];
  const derive=row=>{
    assert(typeof key==='string'&&/^[a-f0-9]{48}$/.test(key),'Update the host launcher to enable friend access.');
    return createHmac('sha256',Buffer.from(key,'hex')).update('Z1-friend-v1/'+row.slot+'/'+row.access).digest('hex').slice(0,48);
  };
  assert(Array.isArray(rows),'Cannot read saved player identities.');
  const used=new Set();
  for(const row of rows){
    assert(row&&dynamic(row.slot)&&!used.has(row.slot)&&/^[a-f0-9]{32}$/.test(row.access)&&
      typeof row.revoked==='boolean'&&typeof row.name==='string'&&Number.isSafeInteger(row.since),'Check the host friend list.');
    used.add(row.slot);
    if(!row.revoked)keys.set(row.slot,derive(row));
  }
  // Signing an unclaimed bookmark needs no disk write or connection slot.
  // The server chooses the random ID. The normal per-player HMAC covers
  // that ID. A recovered or revoked ID never falls back to its first key.
  const initial=slot=>({slot,access:'0'.repeat(32)});
  function issue(){
    let slot;
    do{slot='friend'+randomBytes(12).toString('hex');}while(used.has(slot));
    return {slot,secret:derive(initial(slot))};
  }
  function credential(slot){
    return keys.get(slot)??(dynamic(slot)&&!used.has(slot)?derive(initial(slot)):null);
  }
  // Only call after the saved credential, password and capacity checks
  // succeeded and the host is about to open a real login route.
  function remember(slot,name){
    if(keys.has(slot))return;
    assert(dynamic(slot)&&!used.has(slot),'Invalid player identity');
    const row={...initial(slot),name:label(name),since:Date.now(),revoked:false};
    const token=derive(row);
    write(file,[...rows,row]);
    used.add(slot);rows.push(row);keys.set(slot,token);
  }
  return {issue,credential,remember};
}
module.exports={dynamic,guest,valid,label,available,display,hosting,register,ceiling};
