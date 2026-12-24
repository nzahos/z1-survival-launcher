'use strict';
// Only these fields can leave the host. Never transmit the config, server
// identity, networking, credentials, fair-play or asset validation data.
const path=require('node:path'),fs=require('node:fs');
const {root,runtime}=require('./world.cjs');
const yaml=require(path.join(runtime,'node_modules','js-yaml'));
const extra=Object.freeze({
  structureDecay:true,cleanVacant:true,vehicleDecay:true,trapDecay:true,
  hungerDrain:2,hydrationDrain:4,energyDrain:2,comfortDrain:3,
  seasonalSnow:true,trapHours:24,rabbitTrapHours:60,upkeepHours:24,recipeDiscovery:true,respawnMinutes:5,
  walkerKey:10,walkerRifle:50,walkerHandgun:100,walkerLetter:50,walkerGear:150,walkerCloth:800
});
const read=(object,key)=>key.split('.').reduce((o,k)=>o?.[k],object);
function put(object,key,value){
  const parts=key.split('.'),last=parts.pop();
  const parent=parts.reduce((o,k)=>o[k]??={},object);
  parent[last]=value;
}
function base(){
  const config=yaml.load(fs.readFileSync(path.join(root,'Server','Config','survival.example.yaml'),'utf8'));
  config.survivalRules={...extra};return config;
}
const fields=[];
const add=(group,key,name,help,options={})=>fields.push({
  group,key,name,help,kind:'toggle',unit:'',when:'Live',factor:1,step:1,...options
});
const field=(group,prefix)=>{
  const pathFor=k=>k.includes('.')?k:prefix+'.'+k;
  const toggle=(k,name,help,when)=>add(group,pathFor(k),name,help,when?{when}:{});
  const number=(k,name,min,max,unit,help,step=1,factor=1,when='Live')=>
    add(group,pathFor(k),name,help,{kind:'number',min,max,unit,step,factor,when});
  return [toggle,number];
};
{
  const [on,n]=field('Decay & upkeep','decay');
  on('survivalRules.structureDecay','Base decay','Switch off to stop structure wear, repair costs and vacant base removal.');
  on('survivalRules.cleanVacant','Remove abandoned bases','Check empty and unfinished foundations only while base decay is on.');
  on('survivalRules.vehicleDecay','Vehicle decay','Parked vehicles lose condition on the decay schedule. Driving damage is separate.');
  on('survivalRules.trapDecay','Trap decay','Turn off passive wear on traps. Players can still destroy them.');
  n('decayTickInterval','Check interval',1,1440,'min','How often the server checks base and vehicle wear. Changing this starts a new interval.',1,60000);
  n('constructionDamageTicks','Checks per base hit',1,1440,'checks','How many checks pass before structures take damage and due repairs run.');
  n('ticksToFullDecay','Hits to full decay',1,100000,'hits','Number of hits needed to wear down a full, unmaintained structure.');
  n('worldFreeplaceDecayMultiplier','Freestanding wear',0,20,'×','Multiplier for the decay of unattached world containers and constructions.',0.25);
  n('vacantFoundationTicks','Empty base grace',1,10000,'checks','Number of empty checks allowed before removal. Storage alone does not count as a structure.');
  n('griefFoundationTimer','Unfinished base grace',1,8760,'h','After this long, unfinished builds can be removed. Existing placement dates still count.');
  n('griefCheckSlotAmount','Minimum walls',0,16,'slots','Wall slots required to keep a bare foundation past its grace period.');
  n('vehicleDamageTicks','Checks per vehicle hit',1,1440,'checks','Checks between applications of parked vehicle wear.');
  n('baseVehicleDamage','Vehicle wear per hit',0,100000,'HP','Condition removed from parked vehicles before crowding penalties.');
  n('maxVehiclesPerArea','Vehicles per area',1,100,'vehicles','Allow this many nearby vehicles before extra wear applies.');
  n('vehicleDamageRange','Vehicle crowding radius',1,500,'m','Search radius for nearby parked vehicles.');
  n('survivalRules.rabbitTrapHours','Rabbit trap lifetime',1,8760,'h','Online hours before an undamaged animal trap wears out. Uses the base decay and trap decay switches.');
  n('survivalRules.upkeepHours','Repair interval',1,8760,'h','Online hours between automatic repair checks. One complete set of materials covers up to one interval of wear per base. Checks run on base hits.');
  n('survivalRules.trapHours','Trap lifetime',1,8760,'h','Approximate online lifetime of a full, undamaged trap. Current health stays intact.');
}
{
  for(const [id,title] of [[16,'Wood logs'],[109,'Wood planks'],[135,'Nails'],[141,'Metal brackets'],[46,'Metal sheets'],[114,'Metal shards'],[111,'Wood sticks']]){
    add('Repair box','repair.'+id,title,'Amount required for one automatic repair. Set to zero to omit this material.',
      {kind:'number',min:0,max:1000,unit:'items',material:id,when:'Next repair'});
  }
}
{
  const [on,n]=field('Survival & PvP','server');
  on('isPvE','PvE mode','Prevent normal player-versus-player damage. Zombies and survival hazards remain active.');
  on('isHeadshotOnly','Headshots only','Use the server’s headshot rule when resolving hits.');
  on('isFirstPersonOnly','First person only','The client receives camera rules when it enters the world.','Next join');
  on('damageWeapons','Weapon wear','Firing a weapon reduces its durability.');
  n('baseConstructionDamage','Raid damage',0,1000000,'HP','Structure damage for a direct explosive hit. PvE and distance checks still apply.',1000);
  n('survivalRules.respawnMinutes','Respawn lockout',0,1440,'min','Time to block the place of death and adjacent cells. Existing timers keep their expiry. Zero adds no new blocks.',1,1,'Next death');
  on('survivalRules.recipeDiscovery','Recipe discovery','Learn combinations in the inventory Discovery tab. Switch off to show all recipes. Learned recipes are retained.');
  on('ai.infection','Infection','Enable the optional survival condition and its progressive effects.');
  n('survivalRules.hungerDrain','Hunger drain',0,500,'per tick','Food lost each survival update. Zero stops ordinary food loss.');
  n('survivalRules.hydrationDrain','Water drain',0,500,'per tick','Hydration lost each survival update. Zero stops ordinary thirst.');
  n('survivalRules.energyDrain','Energy drain',0,500,'per tick','Endurance lost each survival update. Rest and stimulants remain available.');
  n('survivalRules.comfortDrain','Comfort drain',0,500,'per tick','Comfort lost each survival update. Campfire bonuses still apply.');
}
{
  const [on,n]=field('Time & weather','gametime');
  on('timeFrozen','Freeze time','Hold the sun at the current hour. Switch off to resume the clock.');
  n('baseTime','Set world hour',0,23,'hour','Set the time for everyone now, and when the world starts. Use 0 for midnight or 12 for noon.');
  n('timeMultiplier','Day speed',1,360,'×','Game seconds per real second in daylight. Higher numbers shorten the day.');
  n('nightTimeMultiplier','Night speed',1,20,'×','Extra clock multiplier from 7 PM to 5 AM. Set 1 for equal speed.');
  on('weather.dynamicEnabled','Dynamic weather','Automatic weather changes. Switch off to use the fixed sky below.');
  add('Time & weather','weather.defaultTemplate','Fixed sky','Used when dynamic weather is off. Personal lighting previews still take priority.',
    {kind:'choice',choices:['z1','morning','foggyday','foggynight','sunset','z1nightcustom','winter'],labels:['Clear skies','Morning','Foggy day','Foggy night','Sunset','Night','Winter'],when:'Fixed sky'});
  on('survivalRules.seasonalSnow','December snow','Allow the winter override during dynamic weather. Off lets the regular forecast run.');
}
{
  const [on,n]=field('Zombies & AI','worldobjects');
  on('ai.enabled','Zombie AI','Run NPC decision-making, pathfinding and movement. Existing NPCs stay in the world.');
  n('npcSpawnCap','NPC cap',0,4000,'NPCs','Ceiling for natural NPC spawning. Lowering the cap leaves existing NPCs alive.',25,1,'New spawns');
  n('npcRespawnTimer','NPC respawn',0.5,1440,'min','Time between NPC replenishment passes.',0.5,60000);
  n('npcSpawnRadius','NPC spacing',0,150,'m','Minimum separation from another nearby NPC.',0.5,1,'New spawns');
  n('chanceNpc','NPC spawn chance',0,100,'%','Chance of a normal spawn at an eligible point.',5,1,'New spawns');
  n('chanceRabbit','Rabbit chance',0,100,'%','Rabbit spawn roll at an eligible point.',5,1,'New spawns');
  n('chanceScreamer','Screamer chance',0,100,'%','Chance to roll a screamer. Stored in tenths of a percent.',0.1,10,'New spawns');
  n('chanceGasser','Gasser chance',0,100,'%','Chance to roll a gas carrier. Stored in tenths of a percent.',0.1,10,'New spawns');
  n('chanceGasserPropagation','Gas spread chance',0,100,'%','Chance per nearby walker of becoming a carrier inside a gas cloud.');
  n('chanceExploder','Exploder chance',0,100,'%','Chance for a normal walker to become an exploder.',0.1,10,'New spawns');
  n('ai.aiTickRate','AI decision interval',100,5000,'ms','Lower values use more CPU. Applies while AI is enabled.',25);
  n('ai.pathfindingUpdateRate','Movement interval',75,3000,'ms','Delay between position updates. Lower values increase network traffic.',25);
}
{
  const [on,n]=field('Loot & cleanup','worldobjects');
  // Keep loot probabilities in the same thousand-point scale as zombie types.
  for(const [key,name,detail] of [
    ['Key','Vehicle key','One ignition key, usable in any road vehicle.'],
    ['Letter','Worn letter','One clue to a location in the world.'],
    ['Rifle','Long gun ammunition','Two draws from rifle rounds and shotgun shells.'],
    ['Handgun','Pistol ammunition','Two draws from .380, 9 mm and .45 ammunition.'],
    ['Gear','Gear and notes','Three draws from a bow, pack and notes.'],
    ['Cloth','Cloth','One to three scraps.']
  ])n('survivalRules.walker'+key,'Zombie loot · '+name,0,100,'%',detail+' Independent chance on each walker or screamer kill.',.1,10,'Next kill');
  on('hasCustomLootRespawnTime','Custom loot timer','Override the normal population-based restock schedule.');
  n('lootRespawnTimer','Loot respawn',0.5,1440,'min','Restock interval with the custom timer enabled.',0.5,60000,'Custom timer');
  for(const [k,name,help] of [
    ['itemDespawnTimer','Dropped items','How long player-dropped items stay on the ground.'],
    ['lootDespawnTimer','Ground loot','How long spawned objects can remain on the ground.'],
    ['deadNpcDespawnTimer','Dead NPCs','How long a corpse remains after death.'],
    ['lootbagDespawnTimer','Loot bags','How long a dropped loot bag lasts. Shorter times also affect old bags.']
  ])n(k,name,0.5,10080,'min',help,0.5,60000,'Next cleanup');
  n('maxNpcDespawnsPerRun','Corpse cleanup limit',1,500,'per pass','Maximum number of expired NPCs removed at once.');
  n('maxLootbagDespawnsPerRun','Bag cleanup limit',1,500,'per pass','Maximum expired loot bags removed at once.');
  n('maxItemDespawnsPerRun','Item cleanup limit',1,1000,'per pass','Maximum expired loose items removed at once.');
}
{
  const [on,n]=field('Vehicles & scrap','worldobjects');
  n('vehicleSpawnCap','Vehicle cap',0,500,'vehicles','Cap on natural vehicle spawns. Existing vehicles remain.',5,1,'New spawns');
  n('vehicleRespawnTimer','Vehicle respawn',0.5,1440,'min','Time between vehicle replenishment passes.',0.5,60000);
  n('vehicleSpawnRadius','Vehicle spacing',0,1000,'m','Minimum distance from another vehicle at spawn.',5,1,'New spawns');
  on('gridScrapLimitEnabled','Limit scrap per cell','Apply the grid-cell scrap limit during scavenging.');
  n('gridScrapLimit','Scrap per cell',1,10000,'items','Scrap budget in one map grid cell when limits are on.',5);
  n('crowbarHitRewardChance','Crowbar success',0,100,'%','Chance of a reward on a crowbar strike.');
  n('crowbarHitDamage','Crowbar wear',0,5000,'HP','Durability consumed by a crowbar strike.');
}

{
  const [on,n]=field('Building','construction');
  on('server.isNoBuildInPois','Protect points of interest','Block building inside marked points of interest.');
  on('allowStackedPlacement','Allow stacked placement','Permit overlapping construction where the placement rule allows it.');
  on('allowOutOfBoundsPlacement','Build beyond foundations','Permit placement beyond the allowed construction footprint.');
  on('lowerStrongholdDefenses','Lower walls and gates','Lower new defenses 10 cm to close the gap at ground level.','New builds');
  n('placementRange','Placement reach',1,100,'m','Maximum reach for placing a construction.');
  n('spawnPointBlockedPlacementRange','Player spawn clearance',0,500,'m','No construction within this radius of a spawn point.');
  n('vehicleSpawnPointBlockedPlacementRange','Vehicle spawn clearance',0,500,'m','Protect space around vehicle spawns.');
  n('playerFoundationBlockedPlacementRange','Foundation clearance',0,500,'m','Required separation from another survivor’s foundation.');
  n('playerShackBlockedPlacementRange','Shack clearance',0,500,'m','Required separation from another survivor’s shack.');
  n('groups.foundation_player_limit','Foundation members',1,64,'players','Limit permissions per foundation. Current members stay on the list.');
  on('constructionOrphanCheck','Audit detached structures','Log objects that are missing from the normal construction save graph.');
}
{
  const [,n]=field('Harvest & crafting','speedtree');
  const pair=(name,label,unit,max=100)=>{
    n('min'+name,label+' minimum',1,max,unit,'Lower end of the range for '+label.toLowerCase()+'.');
    n('max'+name,label+' maximum',1,max,unit,'Upper end of the range for '+label.toLowerCase()+'.');
  };
  pair('BlackberryHarvest','Berry yield','berries');
  n('branchHarvestChance','Branch chance',0,100,'%','Extra branch chance when gathering berries.',1,0.01);
  pair('StickHarvest','Stick yield','sticks');
  pair('WoodLogHarvest','Log yield','logs');
  pair('TreeHits','Tree hits','hits',200);
  n('treeRespawnTimeMS','Tree regrowth',0.5,10080,'min','Wait before a newly cut tree returns.',0.5,60000,'New harvests');
  n('worldobjects.waterSourceRefillAmount','Water restored',1,100,'uses','Water added per refill at renewable water sources.');
  n('worldobjects.waterSourceReplenishTimer','Water refill interval',0.5,1440,'min','Delay between water source refills.',0.5,60000);
  n('smelting.burnTime','Fuel duration',5,3600,'sec','Duration of one fuel unit. Burning fuel finishes its current cycle.',5,1000,'Next burn');
  n('smelting.smeltTime','Smelt duration',1,3600,'sec','Time per item in a smelter.',1,1000,'Next item');
}
{
  const [on,n]=field('Airdrops','airdrop');
  on('randomevents.enabled','Random events','Allow periodic server events, including random airdrops.');
  n('minimumPlayers','Required players',0,8,'players','Minimum connected survivors for a delivery. Set 1 for solo. A higher value blocks calls until enough players join.');
  on('useNavmesh','Use terrain heights','Use the navigation mesh to pick a valid landing spot.','Next drop');
  on('spawnZombiesOnLanding','Guard landed crates','Spawn a group of zombies when a crate touches down.');
  n('zombiesPerAirdrop','Guards per drop',0,100,'zombies','Maximum group around a landed crate.');
  n('zombieSpawnRadius','Guard radius',0.1,100,'m','How far from the crate the group can appear.',0.1);
  n('airdrop.types.normal.planeSpeed','Plane travel time',5,600,'sec','Time the supply plane takes to fly its route.',5,1000,'Next drop');
  n('airdrop.types.normal.crateDropSpeed','Crate descent',3,600,'sec','Time between release and landing.',1,1000,'Next drop');
}
{
  const group='Supply raids';
  const [on,n]=field(group,'airdrop.types.bombing');
  n('planeSpeed','Flyover time',5,300,'sec','Travel time of the raid plane.',1,1000,'Next raid');
  on('levelFlight','Level flight','Keep the raid plane at constant altitude.','Next raid');
  n('bombCount','Drops per run',1,200,'drops','Number of game effects along the flight corridor.',1,1,'Next raid');
  n('bombBlastRadius','Damage radius',1,50,'m','In-game area affected by each impact.',1,1,'Next raid');
  n('bombBlastDamage','Impact damage',0,500000,'HP','In-game damage at the center of an impact.',1000,1,'Next raid');
  n('bombReleaseHeight','Release height',50,2000,'m','In-game drop height for the flyover.',10,1,'Next raid');
  n('bombFallSpeed','Descent speed',5,300,'m/s','Vertical travel speed of raid effects.',5,1,'Next raid');
  n('corridorLength','Path length',10,1000,'m','Length of the affected area along the flight path.',10,1,'Next raid');
  n('corridorWidth','Path width',5,500,'m','Width of the affected area along the flight path.',5,1,'Next raid');
}
{
  const [on,n]=field('Server & groups','server');
  on('groups.enabled','Parties','Allow group invitations. Switching off stops new invitations.');
  n('groups.player_limit','Party size',2,64,'players','Maximum party size for new invitations. Server capacity remains separate.');
  for(const [key,title,desc] of [['welcomeMessage','Welcome message','Greeting sent when a survivor enters.'],['adminMessage','Admin message','Message for testers enabling admin mode.']])
    add('Server & groups','server.'+key,title,desc,{kind:'text',max:120,when:key==='adminMessage'?'Next toggle':'Next join'});
  n('proximityItemsDistance','Nearby loot distance',0.5,10,'m','Radius for displaying nearby ground items.',0.5);
  n('interactionDistance','Interaction reach',0.5,10,'m','Maximum reach for ordinary world interactions.',0.5);
  n('charactersRenderDistance','Character distance',30,650,'m','Range for replicating other survivors. Larger ranges increase traffic.',10);
  n('worldRoutineRate','World updates',2,120,'sec','Interval between main world maintenance passes.',1,1000);
  on('disablePOIManager','Hide place names','Disable announcements when entering marked areas.');
  on('disableMapBoundsCheck','Allow leaving map','Turn off world boundary checks. Travel outside the map can leave a survivor stranded.');
  on('disableBaseCheck','Bypass base protection','Skip in-base permission enforcement. This affects all survivors.');
}
const popular=['survivalRules.structureDecay','survivalRules.vehicleDecay','server.isPvE','server.baseConstructionDamage',
  'worldobjects.npcSpawnCap','worldobjects.hasCustomLootRespawnTime','worldobjects.lootRespawnTimer','gametime.timeMultiplier',
  'gametime.nightTimeMultiplier','weather.dynamicEnabled','weather.defaultTemplate','airdrop.minimumPlayers'];
const pairs=['BlackberryHarvest','StickHarvest','WoodLogHarvest','TreeHits'].map(s=>['speedtree.min'+s,'speedtree.max'+s]);
function value(config,f){
  if(f.material)return config.decay.dailyRepairMaterials.find(r=>r.itemDefinitionId===f.material)?.requiredCount??0;
  return read(config,f.key)??read({survivalRules:extra},f.key);
}
function setValue(config,f,v){
  if(!f.material){put(config,f.key,v);return;}
  const items=config.decay.dailyRepairMaterials,i=items.findIndex(r=>r.itemDefinitionId===f.material);
  if(v===0){if(i>=0)items.splice(i,1);}
  else if(i>=0)items[i].requiredCount=v;
  else items.push({itemDefinitionId:f.material,requiredCount:v});
}
module.exports={fields,popular,pairs,extra,read,put,value,setValue,base,yaml};
