'use strict';
// Live updates to the pinned open-source zone. Avoid applyConfig() on a
// running world: it jumps the clock, replaces unrelated runtime values and
// does not rearm already scheduled work.
const {read,put,fields,extra}=require('./rules.cjs');
const path=require('node:path');
const {runtime}=require('./world.cjs');
const mapped={
  worldobjects:'worldObjectManager',construction:'constructionManager',speedtree:'speedtreeManager',
  decay:'decayManager',smelting:'smeltingManager',groups:'groupManager',weather:'weatherManager',
  gametime:'inGameTimeManager',survivalRules:'survivalRules',randomevents:'randomEventsManager'
};
const renamed={
  'worldobjects.crowbarHitRewardChance':'crowbarHitRewardChance','worldobjects.crowbarHitDamage':'crowbarHitDamage',
  'groups.foundation_player_limit':'groupManager.foundationPlayerLimit','groups.player_limit':'groupManager.playerLimit',
  'ai.enabled':'aiEnabled','ai.infection':'infectionEnabled','gametime.timeFrozen':'inGameTimeManager.timeFrozenByConfig',
  'gametime.nightTimeMultiplier':'inGameTimeManager.nightTimeMultiplierValue','gametime.timeMultiplier':'inGameTimeManager.baseTimeMultiplier'
};
function target(key){
  const [group,name]=key.split('.');
  return renamed[key]??(mapped[group]?mapped[group]+'.'+name:name);
}
function prepare(z,config){
  z.survivalRules={...extra};
  for(const f of fields.filter(f=>f.key.startsWith('survivalRules.'))){
    const k=f.key.split('.')[1],v=read(config,f.key);
    if(f.kind==='toggle'?typeof v==='boolean':Number.isSafeInteger(v)&&v>=f.min*f.factor&&v<=f.max*f.factor)
      z.survivalRules[k]=v;
  }
  const local=z.survivalRules,dm=z.decayManager,em=z.explosiveManager;
  for(const [fn,enabled] of [
    ['contructionExpirationCheck',()=>local.structureDecay&&local.cleanVacant],
    ['contructionDecayDamage',()=>local.structureDecay],
    ['vehicleDecayDamage',()=>local.vehicleDecay],
  ]){
    const original=dm[fn].bind(dm);
    dm[fn]=(...args)=>enabled()?original(...args):undefined;
  }
  const damage=em.degradeTraps.bind(em);
  // scheduleExecute uses the function name as the timer key.
  em.degradeTraps=function degradeTraps(){
    if(!local.trapDecay)return;
    for(const trap of em.trapEntities)trap.degradationTime=3600000*local.trapHours;
    return damage();
  };
  const wob=z.worldObjectManager,spawn=wob.createNpc.bind(wob);
  const {ModelIds}=require(path.join(runtime,'out/servers/ZoneServer2016/models/enums.js'));
  wob.createNpc=(server,model,position,rotation,spawner,...rest)=>{
    if(model===ModelIds.RABBIT&&spawner>0&&wob.chanceRabbit<100&&Math.random()*100>=wob.chanceRabbit)return;
    return spawn(server,model,position,rotation,spawner,...rest);
  };
  const sky=z.weatherManager,original=sky.dynamicWeather.bind(sky);
  sky.dynamicWeather=time=>{
    const result=original(time);
    if(!local.seasonalSnow&&result.temperature===-0.1){
      result.globalPrecipitation=sky.globalPrecipation;
      result.temperature=sky.temperature;
    }
    return result;
  };
  const init=sky.init.bind(sky);
  sky.init=()=>{init();if(!sky.dynamicEnabled)fixedSky(sky);};
}
function fixedSky(sky){
  // "z1" is the unbranded clear option. Always supply the full packet.
  const data=sky.templates[sky.defaultTemplate];
  sky.weather=data?structuredClone(data):{...sky.weather,globalPrecipitation:0,rainMinStrength:0,
    rainRampupTimeSeconds:0,temperature:80,skyClarity:.05,cloudWeight0:0,cloudWeight1:0,cloudWeight2:0,
    cloudWeight3:0,cloudShadows:0,overcast:1,fogDensity:.00001,fogGradient:.00001,transitionTime:0};
}
function updateClock(z,hour){
  const t=z.inGameTimeManager;
  const previous=t.time;
  t.stop();
  t.time=hour===undefined?previous:hour*3600;
  t.nightTimeMultiplier=t.time>=5*3600&&t.time<19*3600?1:t.nightTimeMultiplierValue;
  t.start();
  for(const c of Object.values(z._clients))if(c.character.isReady)z.sendGameTimeSync(c);
}
function updateWeather(z){
  const s=z.weatherManager;
  clearTimeout(s.dynamicWorker);s.dynamicWorker=undefined;
  if(s.dynamicEnabled){
    s.weather=s.chooseWeather();
    s.weather=s.dynamicWeather(z.inGameTimeManager.time);
    s.startWeatherWorker(z);
  }else fixedSky(s);
  // The original sends the weather update twice for this client.
  s.sendUpdateToAll(z);s.sendUpdateToAll(z);
}
function updateAi(z){
  for(const timer of ['aiTickRoutine','pathfindingRoutine','recastRoutine']){
    clearInterval(z[timer]);z[timer]=undefined;
  }
  if(z.aiEnabled&&!process.env.DISABLE_AI){
    z.ground?.resume();
    z.aiTickRoutine=setInterval(()=>z.tickAi(),z.aiTickRate);
    z.pathfindingRoutine=setInterval(()=>z.updatePathfindingPositions(),z.pathfindingUpdateRate);
    z.recastRoutine=setInterval(()=>z.navManager.updt(),z.navManager.updateFrequency*1000);
  }
}
function apply(z,config,keys){
  const changed=(...names)=>names.some(k=>keys.has(k));
  const section=prefix=>Array.from(keys).some(k=>k.startsWith(prefix+'.'));
  for(const key of keys){
    if(key.startsWith('repair.'))continue;
    const value=read(config,key);
    put(z.configManager.config,key,value);
    if(key.startsWith('airdrop.')||key==='gametime.baseTime')continue;
    put(z,target(key),value);
  }
  if(section('repair')){
    const list=structuredClone(config.decay.dailyRepairMaterials);
    z.configManager.config.decay.dailyRepairMaterials=list;
    z.decayManager.dailyRepairMaterials=list;
  }
  if(section('airdrop')){
    z.airdropManager.applyConfig(z.configManager.config.airdrop);
    z.airdropManager.sendDeliveryStatus();
  }
  if(changed('server.isPvE','server.isFirstPersonOnly','server.isHeadshotOnly','server.isNoBuildInPois'))
    z.serverGameRules=[z.isPvE?'PvE':'PvP',z.isFirstPersonOnly&&'FirstPersonOnly',z.isHeadshotOnly&&'Headshots',z.isNoBuildInPois&&'NoBuildNearPois'].filter(Boolean).join(',');
  if(changed('worldobjects.hasCustomLootRespawnTime','worldobjects.lootRespawnTimer')){
    const m=z.worldObjectManager;
    if(m.hasCustomLootRespawnTime)m.lootRespawnTimer=config.worldobjects.lootRespawnTimer;
    else m.getItemRespawnTimer(z);
  }
  if(changed('decay.decayTickInterval')){
    const m=z.decayManager;
    // An in-flight pass schedules the next check itself.
    if(m.runTimer&&!m.runTimer._destroyed){
      if(z.upkeep)z.upkeep.schedule();
      else{clearTimeout(m.runTimer);m.runTimer=setTimeout(()=>void m.run(z),m.decayTickInterval);}
    }
  }
  if(changed('server.worldRoutineRate')){
    clearTimeout(z.worldRoutineTimer);
    z.worldRoutineTimer=setTimeout(()=>void z.worldRoutine(),z.worldRoutineRate);
  }
  if(changed('ai.enabled','ai.aiTickRate','ai.pathfindingUpdateRate'))updateAi(z);
  if(changed('survivalRules.recipeDiscovery'))z.discovery?.sync();
  if(changed('ai.infection'))for(const c of Object.values(z._clients)){
    if(z.medicine)z.medicine.refresh(c);else z.syncCondition?.(c);
  }
  if(changed('randomevents.enabled')){
    z.randomEventsManager.stop();z.randomEventsManager.start();
  }
  if(section('gametime'))updateClock(z,changed('gametime.baseTime')?config.gametime.baseTime:undefined);
  if(changed('weather.dynamicEnabled','gametime.timeMultiplier','survivalRules.seasonalSnow')||
      (changed('weather.defaultTemplate')&&!z.weatherManager.dynamicEnabled))updateWeather(z);
}
module.exports={target,prepare,apply};
