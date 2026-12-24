'use strict';
// Compatibility changes for the pinned 2016 server. The upstream checkout
// and release output are kept unmodified. All extensions run in a zone.
const assert=require('node:assert/strict'),path=require('node:path');
const {runtime}=require('./world.cjs');
const local=name=>require(path.join(runtime,'out/servers/ZoneServer2016',name+'.js'));
const installed=Symbol('local survival behavior');
function structures(){
  const {ConstructionChildEntity:Child}=local('entities/constructionchildentity');
  const {ConstructionDoor:Door}=local('entities/constructiondoor');
  if(Child.prototype[installed])return;
  Child.prototype[installed]=true;
  // A detached free-placed component can retain a slot number from an old
  // parent. Only the actual occupant may release or time-lock that slot.
  for(const Type of [Child,Door]){
    const original=Type.prototype.destroy;
    assert.equal(typeof original,'function');
    Type.prototype.destroy=function(zone,damage,delay=0,cooldown=30000) {
      const parent=this.getParent(zone),index=this.getSlotNumber();
      const owner=this.characterId;
      if(Type===Child&&zone._constructionSimple[owner]===this) {
        // Destroy attached doors before their only support disappears.
        // The upstream method did this only for explicitly flagged blasts.
        for(const door of Object.values(this.occupiedWallSlots)){
          if(door instanceof Door&&door.parentObjectCharacterId===owner&&zone._constructionDoors[door.characterId]===door)
            door.destroy(zone,damage,delay,cooldown);
        }
      }
      const expiry=cooldown>0&&cooldown<=600000?Date.now()+cooldown:cooldown;
      if(!parent||!index)return original.call(this,zone,damage,delay,expiry);
      const timers=[];
      const maps=['wall','shelter','upperWall'];
      for(const name of maps){
        const occupied=parent['occupied'+name[0].toUpperCase()+name.slice(1)+'Slots'];
        const timer=parent[name+'SlotsPlacementTimer'];
        if(occupied&&timer&&occupied[index]?.characterId!==owner)
          timers.push([timer,timer[index],Object.hasOwn(timer,index)]);
      }
      const own=Object.hasOwn(parent,'clearSlot'),clear=parent.clearSlot;
      parent.clearSlot=function(i,slots){if(slots[i]?.characterId===owner)return clear.call(this,i,slots);};
      try{return original.call(this,zone,damage,delay,expiry);}
      finally{
        if(own)parent.clearSlot=clear;else delete parent.clearSlot;
        for(const [timer,before,had] of timers)if(had)timer[index]=before;else delete timer[index];
      }
    };
  }
}
// The appearance definitions are loaded before the first world sweep.
// Thousands of item pickups used to filter the whole table individually.
// The two lookups have different meanings. Preserve the first match for
// duplicate rows and keep the observed ID -> semantic -> shader relation.
function indexAppearance(zone){
  const originalGroup=zone.getShaderParameterGroup.bind(zone);
  const originalId=zone.getShaderGroupId.bind(zone);
  const data=zone.dynamicappearance;
  const semantic=data.SHADER_SEMANTIC_DEFINITIONS,appearances=data.ITEM_APPEARANCE_DEFINITIONS;
  const groups=new Map(),first=new Map();
  for(const row of semantic){
    const key=row.SHADER_PARAMETER_GROUP_ID;
    if(!groups.has(key))groups.set(key,row.SHADER_PARAMETER_GROUP);
  }
  for(const row of appearances){
    const v=row.ITEM_APPEARANCE_DATA;
    if(!first.has(v.ITEM_ID))first.set(v.ITEM_ID,v.SHADER_PARAMETER_GROUP_ID);
  }
  zone.getShaderParameterGroup=id=>Number.isSafeInteger(id)&&zone.dynamicappearance.SHADER_SEMANTIC_DEFINITIONS===semantic?
    groups.get(id)??[]:originalGroup(id);
  zone.getShaderGroupId=id=>Number.isSafeInteger(id)&&zone.dynamicappearance.ITEM_APPEARANCE_DEFINITIONS===appearances?
    first.get(id)??0:originalId(id);
}
function install(zone,p){
  indexAppearance(zone);
  // The spatial grid is normally rebuilt on the next server tick. A player
  // can leave between that snapshot and another player's local spawn sweep.
  // Retire the exact session now so the sweep never sees a stale character.
  zone.hookManager.hook('OnPlayerDisconnected',c=>{
    if(!c)return;
    for(const [key,nearby] of zone._charSpatialMap)if(nearby.includes(c)){
      if(nearby.length===1)zone._charSpatialMap.delete(key);
      else zone._charSpatialMap.set(key,nearby.filter(v=>v!==c));
    }
  });
  structures();
  require('./ground.cjs').install(zone,p,local);
  require('./senses.cjs').install(zone,local);
  require('./loot.cjs').install(zone,local);
  require('./inventory.cjs').install(zone,local);
  require('./pickup.cjs').install(zone,local);
  require('./discovery.cjs').install(zone,local);
  require('./delivery.cjs').install(zone,local);
  require('./ignition.cjs').install(zone,local);
  require('./motion.cjs').install(zone,local);
  require('./crafting.cjs').install(zone,local);
  require('./field.cjs').install(zone,p,local);
  require('./effects.cjs').install(zone,local);
  require('./vitals.cjs').install(zone,local);
  require('./medicine.cjs').install(zone,local);
  require('./combat.cjs').install(zone,local);
  require('./harvest.cjs').install(zone,local);
  require('./stations.cjs').install(zone,local);
  require('./upkeep.cjs').install(zone,local);
  require('./hazards.cjs').install(zone,local);
  require('./groups.cjs').install(zone);
}
module.exports={install,structures};
