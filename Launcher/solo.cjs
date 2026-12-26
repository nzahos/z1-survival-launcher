'use strict';
const {read,write,established,runtime} = require('./world.cjs');
const writers=new WeakMap();
const path=require('node:path'), assert=require('node:assert/strict');
const {setTimeout:wait}=require('node:timers/promises');

// 0.50.0's solo branch finds the first row by comparing an ID to itself,
// then persists only that row. Keep the complete roster and merge by ID.
// No account or ownership data is synthesized.
function mergeCharacter(file,update){mergeRoster(file,[update]);}
function mergeRoster(file,updates) {
  assert(Array.isArray(updates),'Invalid updates');
  if(!updates.length)return;
  // A single synchronous read/merge/atomic replace keeps a simultaneous
  // character creation from being overwritten by an earlier roster image.
  const roster=read(file),seen=new Set();
  assert(Array.isArray(roster),'Invalid roster');
  for(const update of updates){
    assert(update?.characterId&&!seen.has(update.characterId),'Invalid or repeated character');
    const matches=roster.filter(c=>c.characterId===update.characterId);
    assert.equal(matches.length,1,'Refusing to save an unknown or ambiguous character');
    Object.assign(matches[0],update);
    seen.add(update.characterId);
  }
  write(file,roster);
}
// The upstream solo writer returns early on the last foundation removal
// and ignores the retain list on partial serialization. Keep the last valid
// record for a failed object while allowing ordinary demolition to persist.
function saveRows(file,rows,retain=[]) {
  assert(Array.isArray(rows)&&Array.isArray(retain),'Invalid entity list');
  const ids=new Set(rows.map(r=>r.characterId));
  const keep=new Set(retain.filter(id=>!ids.has(id)));
  const preserved=keep.size?read(file).filter(row=>keep.has(row.characterId)):[];
  if(preserved.length!==keep.size)console.warn('An unsaved new object could not be serialized. Inspect the server log.');
  write(file,rows.concat(preserved));
}
// The stock farm converter saved placement but rebuilt the plot with a
// fresh clock. Preserve both original age and the post-harvest timeout.
// Older snapshots have no expiry, so retain their normal load-time grace.
function preserveFieldClocks(WDM) {
  const plotSave=WDM.getPlantingDiameterSaveData,plotLoad=WDM.loadPlantingDiameter;
  const trapSave=WDM.getTrapSaveData,trapLoad=WDM.loadTraps;
  for(const method of [plotSave,plotLoad,trapSave,trapLoad])assert.equal(typeof method,'function');
  WDM.getPlantingDiameterSaveData=function(bed,id){
    return {...plotSave.call(this,bed,id),disappearTimestamp:bed.disappearTimestamp};
  };
  WDM.loadPlantingDiameter=function(zone,data){
    const result=plotLoad.call(this,zone,data);
    const bed=zone._temporaryObjects[data.characterId];
    for(const key of ['placementTime','disappearTimestamp']){
      if(Number.isSafeInteger(data[key])&&data[key]>0)bed[key]=data[key];
    }
    return result;
  };
  // 0.50.0 schedules its 1,300-second decay charge on the first tick
  // unless seeded. Restore the partial interval, without charging time
  // spent offline. All traps on this server share one decay timer.
  const restored=new WeakSet(),period=1300000;
  WDM.getTrapSaveData=function(object,id){
    const row=trapSave.call(this,object,id);
    const last=object.server?.explosiveManager?.systemsCallsTime.get('degradeTraps');
    if(Number.isFinite(last))row.decayElapsedMs=Math.max(0,Math.min(period,Date.now()-last));
    return row;
  };
  WDM.loadTraps=function(zone,data){
    const elapsed=data.decayElapsedMs;
    if(!restored.has(zone)&&Number.isSafeInteger(elapsed)&&elapsed>=0&&elapsed<=period){
      zone.explosiveManager.systemsCallsTime.set('degradeTraps',Date.now()-elapsed);
      restored.add(zone);
    }
    return trapLoad.call(this,zone,data);
  };
}
// 0.50.0 admits a character into _characters before the loading screen
// succeeds. Do not overwrite the roster with a partial inventory or charge
// a minute for merely crossing a server timer boundary during a failed join.
// Keep a separate monotonic clock for each survivor. A repeated release
// packet must not reset it, and a delayed release cannot reopen a logout.
const lives=new WeakMap();
function survivalTime(zone,tick=()=>Math.floor(performance.now()),wall=Date.now){
  const hook=(name,fn)=>zone.hookManager.hook(name,c=>{if(c?.character)fn(c.character);});
  const valid=n=>Number.isSafeInteger(n)&&n>=0?n:0;
  hook('OnLoadedCharacterData',u=>{
    const m=u.metrics||{},now=wall(),start=valid(m.startedSurvivingTP);
    const played=valid(u.playTime)*60000+Math.min(59999,valid(m.playRemainderMs));
    // The legacy counter is a wall-clock timestamp. Bound its age by
    // recorded play time. A future timestamp cannot date the current life.
    const age=start&&start<=now?now-start:0;
    const life=Math.min(played,Number.isSafeInteger(m.lifeMs)?valid(m.lifeMs):age);
    lives.set(u,{played,life,active:null,entered:false,closed:false,tick});
  });
  function accrue(u,s){
    if(s.active===null)return;
    const now=s.tick(),delta=Math.max(0,now-s.active);
    s.played+=delta;s.life+=delta;s.active=now;
    u.playTime=Math.floor(s.played/60000);
  }
  function pause(u){
    const s=lives.get(u);if(!s)return;
    accrue(u,s);s.active=null;
    return s;
  }
  hook('OnPlayerDied',pause);
  hook('OnPlayerRespawned',u=>{const s=pause(u);if(s)s.life=0;});
  hook('OnPlayerDisconnected',u=>{const s=pause(u);if(s)s.closed=true;});
  // Preserve the upstream minute cadence for live rewards and /stats.
  // Save and logout also capture any fraction of the last minute.
  zone.playTimeManager.updatePlaytime=()=>{
    for(const u of Object.values(zone._characters)){
      const s=lives.get(u);
      if(s)accrue(u,s);
    }
  };
  zone.survivalTime={
    release(c){
      const u=c.character,s=lives.get(u);
      if(!s||s.closed||!u.isReady||c.isLoading||!c.characterReleased||!c.isSynced)return;
      s.entered=true;
      if(s.active===null&&u.isAlive&&!u.isRespawning){
        s.active=tick();u.metrics.startedSurvivingTP=wall()-s.life;
      }
    },
    entered(c){return !!lives.get(c.character)?.entered;}
  };
  return zone.survivalTime;
}
function guardSaves(WDM,p) {
  preserveFieldClocks(WDM);
  require('./stations.cjs').saves(WDM);
  require('./upkeep.cjs').saves(WDM);
  const convertAll=WDM.convertCharactersToSaveData;
  WDM.convertCharactersToSaveData=function(characters,...args){
    // mergeRoster preserves every omitted row. Other players in the same
    // save still commit, including those that died after entering play.
    return convertAll.call(this,characters.filter(u=>lives.get(u)?.entered!==false),...args);
  };
  const convert=WDM.convertToCharacterSaveData;
  WDM.convertToCharacterSaveData=function(character,...args){
    const row=convert.call(this,character,...args);
    const s=lives.get(character);
    if(s?.entered){
      const delta=s.active===null?0:Math.max(0,s.tick()-s.active);
      const played=s.played+delta;
      row.playTime=Math.floor(played/60000);
      row.metrics={...row.metrics,playRemainderMs:played%60000,lifeMs:s.life+delta};
    }
    if(typeof character.classicMedicine==='function')row.classicMedicine=character.classicMedicine();
    if(Array.isArray(character.classicRecipes))row.classicRecipes=character.classicRecipes.slice();
    return row;
  };
  const proto=WDM.prototype;
  proto.deleteWorld=async function(){throw Error('Automatic world deletion is prohibited');};
  for(const [method,file] of Object.entries({saveConstructionData:'construction',saveWorldFreeplaceConstruction:'worldconstruction',
    saveVehicles:'vehicles',saveCropData:'crops',saveTrapData:'traps'})) {
    assert.equal(typeof proto[method],'function','Unsupported server writer '+method);
    proto[method]=async function(rows,retain) {
      assert(this._soloMode,'Expected file-based persistence');
      const writer=writers.get(p);
      if(writer)return writer.run(file,rows,retain);
      saveRows(path.join(p.world,'h1emu','worlddata',file+'.json'),rows,retain);
    };
  }
  const saveServer=proto.saveServerData;
  proto.saveServerData=async function(lastItemGuid){
    assert(this._soloMode,'Expected file-based persistence');
    const writer=writers.get(p);
    if(!writer)return saveServer.call(this,lastItemGuid);
    const {toBigHex}=require(path.join(runtime,'out/utils/utils.js'));
    return writer.run('world',{serverId:this._worldId,lastItemGuid:toBigHex(lastItemGuid),worldSaveVersion:this.worldSaveVersion});
  };
  proto.saveCharacters=async function(updates) {
    assert(this._soloMode,'Expected file-based persistence');
    mergeRoster(path.join(p.world,'h1emu','single_player_characters2016.json'),updates);
  };
  proto.saveCharacterData=async function(update,lastGuid) {
    assert(this._soloMode,'Expected file-based persistence');
    if(lastGuid)await this.saveServerData(lastGuid);
    mergeCharacter(path.join(p.world,'h1emu','single_player_characters2016.json'),update);
  };
}
function serializeSaves(zone,p,onSaved) {
  if(zone.playTimeManager&&zone.hookManager)survivalTime(zone);
  if(zone.configManager)zone.worldSettings=require('./settings.cjs').install(zone,p);
  require('./loot.cjs').prepare(zone);
  require('./stations.cjs').prepare(zone);
  require('./upkeep.cjs').prepare(zone,p);
  const clocks=zone.explosiveManager?.systemsCallsTime;
  if(clocks&&!clocks.has('degradeTraps'))clocks.set('degradeTraps',Date.now());
  // This exclusive queue covers conversion, file writes and validation.
  // Once it drains, the next departure can save immediately.
  zone.privateSaveQueue=true;
  const upstream=zone.saveWorld.bind(zone);
  let tail=Promise.resolve(),pending;
  const writer=zone.configManager&&typeof zone.stop==='function'?require('./persistence.cjs').connect(p):null;
  if(writer){
    writers.set(p,writer);
    const stop=zone.stop.bind(zone);
    zone.stop=async(...args)=>{
      try{await idle();return await stop(...args);}
      finally{await idle();await writer.close();writers.delete(p);}
    };
  }
  async function idle(){
    let latest;
    do {latest=tail;await latest;}while(latest!==tail);
  }
  // A disconnect can coincide with an in-flight automatic save or its
  // 10-second cooldown. Queue it while the character is still attached.
  zone.saveWorld=function() {
    // The full snapshot includes every still-attached character. Requests
    // can share one snapshot only until the upstream conversion begins.
    // After that instant, a new request always schedules a subsequent save.
    if(pending)return pending;
    const action=tail.then(async()=>{
      // Coalesce exits arriving during this poll cycle before conversion.
      await new Promise(resolve=>setImmediate(resolve));
      const until=Date.now()+30000;
      while(zone._isSaving && !zone.worldSaveFailed) {
        if(Date.now()>until)throw Error('Save did not become idle');
        await wait(100);
      }
      if(zone.worldSaveFailed)throw Error('An earlier save failed. Preserve the previous backup.');
      pending=undefined;
      await upstream();
      if(zone.worldSaveFailed)throw Error('The server failed to save.');
      zone.saveFieldObjects?.();
      zone.upkeep?.save();
      const summary=writer?await writer.run('verify'):established(p);
      onSaved(summary);
    });
    pending=action;
    tail=action.catch(e=>{if(pending===action)pending=undefined;zone.worldSaveFailed=true;console.error('SAVE ERROR',e.message);});
    return action;
  };
  return async()=>{
    await idle();
    if(zone.worldSaveFailed)throw Error('Save failed. Inspect the log before continuing.');
  };
}
module.exports={survivalTime,guardSaves,mergeCharacter,mergeRoster,saveRows,serializeSaves};
