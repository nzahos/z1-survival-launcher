'use strict';
const {runtime}=require('./world.cjs');
const path=require('node:path');
const {pretty}=require('./players.cjs');
const locations={
  pv:'Pleasant Valley',ranchito:'Ranchito Taquito',cranberry:'Cranberry',dam:'Misty Peak Dam',
  military:'Military camp',hospital:'Hospital',radiotower:'Radio tower',farm:'Farm',zimms:"Zimms",
  br:'BR overlook',church:'Church',desoto:'De Soto',toxic:'Toxic lake',villas:'Villas',
  bubbas:"Bubba’s",opfer:'Opfer',crescent:'Crescent Bay',dart:'Dart',spence:'Spence'
};
const npcs={zombie_male:'Walker · male',zombie_female:'Walker · female',zombie_screamer:'Screamer',
  gasser:'Gasser',exploder:'Exploder',deer:'Doe',deer_buck:'Buck',rabbit:'Rabbit',wolf:'Wolf',bear:'Bear'};
const entities={1982:'Metal storage chest',2792:'Repair box',1697:'Buried stash',15:'Campfire',64:'Furnace',1447:'Barbecue',
  2034:'Bee box',97:'Dew collector',91:'Animal trap',1891:'Workbench',3778:'Weapon workbench'};
const vehicles={1:'Off-roader',2:'Pickup truck',3:'Police car',5:'ATV'};
const title=s=>pretty(s).toLowerCase().replaceAll('_',' ').replace(/\b[a-z]/g,s=>s.toUpperCase());
function catalog(zone){
  const rows=[],actions=new Map();
  function add(group,type,key,name,info,verb,max=1,more={}) {
    const id=type+'-'+String(key);
    if(actions.has(id))return;
    const entry={group,id,name:pretty(name),info:pretty(info),verb,max,ground:type==='item'};
    rows.push(entry);actions.set(id,{...entry,type,key,...more});
  }
  const defs=zone._itemDefinitions,crates=require(path.join(runtime,'data/2016/dataSources/AccountCrates.json'));
  for(const c of crates) {
    const key=c.itemDefinitionId;
    if(!defs[key])continue;
    add('Crates','crate',key,c.name,'#'+key+'   /   '+c.rewards.length+' possible rewards   /   Local inventory','Give crate',10);
  }
  for(const [k,label] of Object.entries(entities)) {
    add(['1982','2792','1697'].includes(k)?'Chests':'Entities','entity',Number(k),label,'#'+k+'   /   Place on clear, level ground   /   Saves with world','Place nearby');
  }
  const models=require(path.join(runtime,'data/2016/dataSources/Models.json'));
  const modelIndex=new Map(models.map(m=>[m.ID,m]));
  const enums=require(path.join(runtime,'out/servers/ZoneServer2016/models/enums.js'));
  for(const [name,id] of Object.entries(enums.Items)){
    if(!name.startsWith('CHEST_')||typeof id!=='number')continue;
    add('Chests','treasure',id,'Treasure · '+title(name.slice(6)),'Quest chest    /    Place with matching worn letter','Place chest',1,{model:9347});
  }
  for(const prop of Object.values(zone._lootableProps||{})) {
    const key=prop.actorModelId;
    if(!key||key===9347||!prop.containerId||!prop.getContainer()||!prop.lootSpawner)continue;
    const label=title(prop.lootSpawner);
    const model=modelIndex.get(key);
    add(/chest|crate|box|locker|safe/i.test(label)?'Chests':'Props','prop',key,label,
      'Model '+key+'    /    '+(model?.DESCRIPTION||model?.MODEL_FILE_NAME||'Searchable prop')+'    /    Temporary','Place nearby');
  }
  for(const [key,name] of Object.entries(vehicles))add('Vehicles','vehicle',Number(key),name,'Ready vehicle    /    Allow 6 m of space','Spawn vehicle');
  for(const [key,name] of Object.entries(npcs))add('NPCs','npc',key,name,'Live AI    /    Spawns within 10 m','Spawn nearby',12);
  for(const [key,name] of Object.entries(locations))add('Teleport','tp',key,name,'Z1    /    On foot only','Travel');
  for(const [k,name] of Object.entries({pvp:'Combat',parts:'Vehicle parts',skins:'Cosmetics',build:'Construction',farm:'Farming'}))add('Kits','kit',k,name,'Changes equipped gear','Equip kit');
  for(const [key,name] of Object.entries({heal:'Restore health and resources',gm:'Toggle god mode',debug:'Toggle construction debug',location:'Print position to chat',
    forcerandomairdrop:'Request supply drop',spawnloot:'Run world loot cycle',save:'Save current world'}))
    add('World','control',key,name,'Server command   /   /'+key,'Run');
  add('World','lighting','clear','Clear skies at current time','Only your view    /    Keeps the live clock    /    Clears rain, snow and fog','Preview');
  add('World','lighting','afternoon','Clear afternoon test','Only your view    /    Fixed 3 PM, clear skies    /    Ends when admin turns off','Preview');
  add('World','lighting','normal','Restore live lighting','Only your view    /    Rejoin the live clock and weather','Restore');
  add('World','climate','dynamic','Resume dynamic weather','Restarts changing weather    /    Affects all players','Resume');
  for(const n of [0,5,7,12,16,19,22])add('World','time',n,'Time · '+String(n).padStart(2,'0')+':00','In-game clock    /    Affects all players','Set time');
  for(const key of Object.keys(zone.weatherManager?.templates||{}))add('World','weather',key,'Weather · '+title(key),'Weather preset    /    Affects all players','Apply');
  const allow=new Set(['Generic','Ammo','Weapon','EquippableContainer','InfantryEquipment','InfantryCosmetic','RepairKit','Foundation','ConstructionSocketBound','VehicleCosmetic','CreateRecipe','Implant','GiveItem']);
  for(const d of Object.values(defs)) {
    if(!d.ID||!d.NAME||!allow.has(d.CODE_FACTORY_NAME)||d.CODE_FACTORY_NAME==='EquippableContainer'&&!d.BULK)continue;
    const max=Math.max(1,Math.min(500,Number(d.MAX_STACK_SIZE)||1));
    add('Items','item',d.ID,d.NAME,'#'+d.ID+'    /    '+d.CODE_FACTORY_NAME+'    /    Stack '+max,'Give item',max);
  }
  return {rows,actions};
}
module.exports={catalog,locations,npcs,entities,vehicles};
