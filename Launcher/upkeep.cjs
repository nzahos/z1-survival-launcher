'use strict';
// Use elapsed running time. Starting a solo world is neither a free repair
// nor a charge for the time that the private host was closed.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const wear=Symbol('unrepaired decay'),installed=Symbol('world upkeep');
const hour=3600000;
const integer=(v,lo,hi)=>Number.isSafeInteger(v)&&v>=lo&&v<=hi;
function validate(v){
  assert(v?.version===1&&integer(v.interval,1,24*hour)&&integer(v.remaining,0,v.interval)&&
    integer(v.structure,0,1440)&&integer(v.vehicle,0,1440)&&integer(v.repair,0,8760*hour),
    'Invalid world upkeep clock');
  return v;
}
function prepare(z,p){
  const m=z.decayManager;
  if(!m)return;
  const file=path.join(p.world,'h1emu','worlddata','upkeep.json');
  const {read,write}=require('./world.cjs');
  const prior=fs.existsSync(file)?validate(read(file)):null;
  let next,started=false,stopped=false,working=false;
  if(prior){
    m.constructionDamageTickCount=prior.structure;
    m.vehicleDamageTickCount=prior.vehicle;
  }
  const state=z.upkeep={due:false,repair:prior?.repair??0,schedule,advance};
  function schedule(delay=m.decayTickInterval){
    if(stopped)return;
    clearTimeout(m.runTimer);
    next=Date.now()+delay;
    m.runTimer=setTimeout(()=>void m.run(z),delay);
  }
  function advance(){
    const structure=z.survivalRules?.structureDecay!==false;
    if(structure){
      const period=(z.survivalRules?.upkeepHours??24)*hour;
      state.repair=Math.min(8760*hour,state.repair+m.decayTickInterval);
      if(++m.constructionDamageTickCount>=m.constructionDamageTicks){
        m.constructionDamageTickCount=0;
        state.due=state.repair>=period;
        try{m.contructionDecayDamage(z);}
        finally{
          if(state.due)state.repair%=period;
          state.due=false;
        }
      }
    }
    if(z.survivalRules?.vehicleDecay!==false&&++m.vehicleDamageTickCount>=m.vehicleDamageTicks){
      m.vehicleDamageTickCount=0;m.vehicleDecayDamage(z);
    }
  }
  m.run=async()=>{
    if(stopped||working)return;
    if(!started){
      started=true;
      schedule(prior?.interval===m.decayTickInterval?prior.remaining:m.decayTickInterval);
      return;
    }
    working=true;
    try{
      await m.contructionExpirationCheck(z);
      if(!stopped)advance();
    }finally{working=false;schedule();}
  };
  const clear=m.clearTimers.bind(m);
  m.clearTimers=()=>{stopped=true;clear();};
  state.save=()=>{
    if(!started)return;
    const interval=m.decayTickInterval;
    write(file,validate({version:1,interval,remaining:Math.min(interval,Math.max(0,next-Date.now())),
      structure:m.constructionDamageTickCount,vehicle:m.vehicleDamageTickCount,repair:state.repair}));
  };
}
function saves(WDM){
  if(WDM[installed]||!WDM.getBaseConstructionSaveData)return;
  WDM[installed]=true;
  const save=WDM.getBaseConstructionSaveData;
  WDM.getBaseConstructionSaveData=function(entity,...args){
    const row=save.call(this,entity,...args);
    if(entity[wear]>0)row.classicWear=Math.min(entity[wear],Math.max(0,entity.maxHealth-entity.health));
    if(Number.isSafeInteger(entity.ticksWithoutObjects)&&entity.ticksWithoutObjects>0)
      row.classicVacant=entity.ticksWithoutObjects;
    return row;
  };
  for(const name of ['loadConstructionDoorEntity','loadConstructionChildEntity','loadConstructionParentEntity','loadLootableConstructionEntity']){
    const load=WDM[name];
    WDM[name]=function(zone,row,...args){
      const obj=load.call(this,zone,row,...args);
      if(!obj)return obj;
      if(Number.isFinite(row.classicWear)&&row.classicWear>0)
        obj[wear]=Math.min(row.classicWear,Math.max(0,obj.maxHealth-obj.health));
      if(integer(row.classicVacant,1,10000))obj.ticksWithoutObjects=row.classicVacant;
      return obj;
    };
  }
}
function debit(bag,materials){
  if(!bag||!materials.length)return;
  const rows=[],seen=new Set();
  for(const {itemDefinitionId:id,requiredCount:amount} of materials){
    if(!integer(amount,1,100000)||seen.has(id))return;
    seen.add(id);
    let left=amount;
    for(const item of Object.values(bag.items)){
      if(item.itemDefinitionId!==id||!integer(item.stackCount,1,2147483647))continue;
      const n=Math.min(left,item.stackCount);
      rows.push({item,n});left-=n;
      if(!left)break;
    }
    if(left)return;
  }
  return rows;
}
function parts(start){
  const result=new Set([start]);
  for(const piece of result)for(const k of ['occupiedExpansionSlots','occupiedWallSlots','occupiedUpperWallSlots',
    'occupiedShelterSlots','occupiedRampSlots','freeplaceEntities']){
    for(const o of Object.values(piece[k]??{}))if(o?.health>0)result.add(o);
  }
  return Array.from(result);
}

function install(z,local){
  const {Items:I}=local('models/enums');
  const dm=z.decayManager,cm=z.constructionManager,state=z.upkeep;
  if(!state)return;
  const {ConstructionChildEntity:Child}=local('entities/constructionchildentity');
  const {ConstructionDoor:Door}=local('entities/constructiondoor');
  const {LootableConstructionEntity:Box}=local('entities/lootableconstructionentity');
  function repair(server,foundation){
    if(!state.due||!z.survivalRules.structureDecay||foundation.itemDefinitionId===I.FOUNDATION_EXPANSION)return;
    const members=parts(foundation);
    const damaged=members.filter(o=>o[wear]>0&&o.health>0&&o.health<o.maxHealth&&o.itemDefinitionId!==I.ANIMAL_TRAP);
    if(!damaged.length)return;
    const limit=Math.max(1,Math.ceil(z.survivalRules.upkeepHours*hour/(dm.constructionDamageTicks*dm.decayTickInterval)));
    for(const box of members){
      if(!(box instanceof Box)||box.itemDefinitionId!==I.REPAIR_BOX)continue;
      const bag=box.getContainer(),charge=debit(bag,dm.dailyRepairMaterials);
      if(!charge||!charge.every(({item,n})=>bag.items[item.itemGuid]===item&&item.stackCount>=n))continue;
      for(const {item,n} of charge){
        if(!z.removeContainerItem(box,item,bag,n))throw Error('Unexpected repair box debit failure');
      }
      for(const o of damaged){
        // A paid period can cover up to one period of wear. Hammer damage,
        // explosives and unclassified deficits in older saves stay separate.
        const n=Math.min(o[wear],o.maxHealth-o.health,o.maxHealth*limit/dm.ticksToFullDecay);
        if(n>0)cm.repairConstruction(z,o,n);
        o.isDecayProtected=true;
      }
      return true;
    }
  }
  dm.useRepairBox=repair;
  state.wear=o=>o[wear]??0;
  state.parts=parts;
  for(const p of [Child.prototype,Door.prototype,Box.prototype]){
    if(Object.hasOwn(p,installed))continue;
    p[installed]=true;
    const damage=p.damage;
    p.damage=function(server,info){
      const prior=this.health;
      const decay=info.entity==='Server.DecayManager'&&info.damage>0;
      const clock=server.decayManager,rules=server.survivalRules;
      const stamps=[];
      if(decay){
        if(rules?.structureDecay===false)return;
        let amount=info.damage;
        if(this.itemDefinitionId===I.ANIMAL_TRAP){
          if(rules?.trapDecay===false)return;
          amount=this.maxHealth*clock.constructionDamageTicks*clock.decayTickInterval/((rules?.rabbitTrapHours??60)*hour);
        }
        if(Math.abs(prior-amount)<.00001)amount=prior;
        info={...info,damage:amount};
        // Passive wear must not start the post-raid manual repair cooldown.
        for(const part of new Set([this,this.getParent?.(server),this.getParentFoundation?.(server)]))
          if(part)stamps.push([part,part.lastDamagedTimestamp]);
      }
      const value=damage.call(this,server,info);
      if(decay){
        for(const [o,t] of stamps)o.lastDamagedTimestamp=t;
        if(prior>this.health&&this.health>0)this[wear]=(this[wear]??0)+(prior-this.health);
      }else if(this.health>prior&&this[wear]){
        this[wear]=Math.max(0,this[wear]-(this.health-prior));
        if(this[wear]<.00001)this[wear]=0;
      }
      return value;
    };
  }
  const full=cm.fullyRepairConstruction.bind(cm);
  cm.fullyRepairConstruction=(server,o)=>{
    const value=full(server,o);o[wear]=0;return value;
  };
}
module.exports={validate,prepare,saves,install};
