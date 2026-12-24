'use strict';
// Two identical upstream death-drop implementations share this single
// table. Keep the first five rolls, draw counts and bag model. A separate
// key roll follows the five original groups.
// Prototype enemies and wildlife have different rewards and are untouched.
const path=require('node:path');
const {runtime}=require('./world.cjs');
const installed=Symbol('Z1 shared walker rewards');
function install(zone,local){
  const {Items:I,ModelIds:M,NpcIds:N}=local('models/enums');
  const {chance,randomIntFromInterval:pick,generateRandomGuid}=require(path.join(runtime,'out/utils/utils.js'));
  const {Lootbag}=local('entities/lootbag');
  const {ZombieWalker}=local('entities/zombiewalker');
  const {ZombieScreamer}=local('entities/zombiescreamer');
  // [probability out of 1000, independent picks on success, max stack, pool]
  const tables=[
    ['walkerLetter',50,1,1,[I.WORN_LETTER_CHURCH_PV,I.WORN_LETTER_LJ_PV,I.WORN_LETTER_MISTY_DAM,I.WORN_LETTER_RADIO,
      I.WORN_LETTER_RUBY_LAKE,I.WORN_LETTER_TOXIC_LAKE,I.WORN_LETTER_VILLAS,I.WORN_LETTER_WATER_TOWER]],
    ['walkerRifle',50,2,3,[I.AMMO_12GA,I.AMMO_223,I.AMMO_308,I.AMMO_762]],
    ['walkerHandgun',100,2,5,[I.AMMO_380,I.AMMO_9MM,I.AMMO_45]],
    ['walkerGear',150,3,1,[I.WEAPON_BOW_MAKESHIFT,I.BACKPACK_BLUE_ORANGE,I.CRUMPLED_NOTE,I.REFRIGERATOR_NOTE]],
    ['walkerCloth',800,1,3,[I.CLOTH]]
  ];
  const templates=tables.map(([key,threshold,n,limit,ids])=>{
    if(!ids.every(id=>Number.isSafeInteger(id)&&zone.getItemDefinition(id)))throw Error('Missing walker reward definition');
    return {key,threshold,n,limit,ids};
  });
  zone.walkerSupplies=()=>{
    let drops;
    for(const row of templates){
      if(!chance(zone.survivalRules?.[row.key]??row.threshold))continue;
      const {n,limit,ids}=row;
      for(let i=0;i<n;i++){
        const id=ids.length===1?ids[0]:ids[pick(0,ids.length-1)];
        const item=zone.generateItem(id,limit===1?1:pick(1,limit));
        if(item)(drops??=[]).push(item);
      }
    }
    return drops;
  };
  zone.dropWalkerLoot=actor=>{
    let drops=zone.walkerSupplies();
    if(chance(zone.survivalRules?.walkerKey??10)){
      const key=zone.generateItem(I.VEHICLE_KEY,1);
      if(key)(drops??=[]).push(key);
    }
    // Gas detonation can immediately remove the corpse. Leave the
    // crafting component in the death bag rather than a second corpse roll.
    if(actor.npcId===N.GASSER)(drops??=[]).push(zone.generateItem(3472));
    if(!drops)return;
    const guid=generateRandomGuid(),pos=actor.state.position;
    const bag=new Lootbag(guid,zone.getTransientId(guid),M.LOOT_BAG_CLEAN,
      new Float32Array([pos[0]+.7,pos[1],pos[2]+.7]),new Float32Array(4),zone);
    const inventory=bag.getContainer();
    if(!inventory)throw Error('Missing walker loot container');
    for(const item of drops)zone.addContainerItem(bag,item,inventory);
    zone._lootbags[guid]=bag;
  };
  for(const type of [ZombieWalker,ZombieScreamer]){
    const proto=type.prototype;
    if(proto[installed])continue;
    const stock=proto.addZombieLoot;
    if(typeof stock!=='function')throw Error('Unexpected walker class');
    proto[installed]=true;
    proto.addZombieLoot=function(server){
      if(!server.dropWalkerLoot)return stock.call(this,server);
      return server.dropWalkerLoot(this);
    };
  }
}
// Prepare the local world tables before the first spawn worker snapshots
// them. The client discovery records specify costs but no drop weights.
// Keep existing relative weights and put laboratory ingredients in medical
// loot. Equipment entries are ordinary loot, never account unlocks.
function prepare(zone){
  const tables=zone.worldObjectManager?.lootTableManager;
  if(!tables)return;
  const load=tables.load.bind(tables);
  tables.load=()=>{
    const result=load();
    const containers=tables.getContainerTables(),ground=tables.getGroundTables();
    function add(table,weight,...ids){
      const entries=table?.pools[0]?.entries;
      if(!entries)throw Error('Unrecognized survival loot table');
      for(const item of ids){
        const def=zone.getItemDefinition(item);
        if(!def||zone.isAccountItem(item))throw Error('Unexpected item in survival loot '+item);
        if(!entries.some(e=>e.item===item))entries.push({item,weight,count:{min:1,max:1}});
      }
    }
    add(containers.Hospital_Cabinets,9,2510,2511,2517,2522,2523);
    add(containers.Hospital_Desk,9,2510,2517,2520,2521);
    add(containers.Hospital_Refrigerator,5,2505,2511,2521);
    add(containers.Medical_Station,5,2510,2511,2517,2520,2521,2522,2523);
    add(containers.Weapons_Locker,1,2480);
    add(containers.Tool_Cabinet,7,2833);
    add(containers.Cabinets,4,2833);
    add(ground['ItemSpawner_Weapon_Machete01.adr'],10,3471);
    return result;
  };
}
module.exports={install,prepare};
