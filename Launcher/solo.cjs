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
function guardSaves(WDM,p) {
  preserveFieldClocks(WDM);
  require('./stations.cjs').saves(WDM);
  require('./upkeep.cjs').saves(WDM);
  const convert=WDM.convertToCharacterSaveData;
  WDM.convertToCharacterSaveData=function(character,...args){
    const row=convert.call(this,character,...args);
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
module.exports={guardSaves,mergeCharacter,mergeRoster,saveRows,serializeSaves};
