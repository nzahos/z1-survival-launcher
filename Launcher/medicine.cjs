'use strict';
// The drug descriptions distinguish a temporary change of rate from an
// immediate reduction. No live-server potency table survives in this build.
// Keep the upstream scale, thresholds and 3 second base rate. The constants
// below are local tuning choices, not claims of measured retail values.
const minutes=60000;
const rules=Object.freeze({minorHeal:500,reducer:1500,antibiotic:250,
  coldRate:.75,suppressRate:.25,immunityLow:300,immunityMedium:600,immunityCost:50,
  duration:10*minutes,advanced:5000,severe:7500});
function install(z,local){
  const {Items:I,ResourceIds:R,ResourceTypes:T}=local('models/enums');
  const {UseOptions}=local('data/useoptions');
  const status=new WeakMap(),timers=new WeakMap();
  const touched=['COLD_MEDICINE','IMMUNITY_BOOST_LOW','IMMUNITY_BOOST_MEDIUM','DEER SCENT'];
  const ready=c=>!!c&&z._clients[c.sessionId]===c&&!c.isLoading&&c.character.isReady&&c.character.isAlive;
  const enabled=()=>z.infectionEnabled&&z.isSurvival();
  const amount=u=>enabled()?u?._resources?.[R.VIRUS]||0:0;
  const severe=u=>amount(u)>=rules.severe;
  const advanced=u=>amount(u)>=rules.advanced;
  const validTime=t=>Number.isSafeInteger(t)&&t>Date.now()&&t<=Date.now()+rules.duration?t:0;
  function data(u){
    let row=status.get(u);
    if(!row){row={cold:0,suppress:0,boost:0,scent:0};status.set(u,row);}
    return row;
  }
  function bind(u,saved){
    if(saved&&Number.isFinite(saved.immunity)&&saved.immunity>=0&&saved.immunity<=1000)u.immunity=saved.immunity;
    const d={cold:validTime(saved?.cold),suppress:validTime(saved?.suppress),boost:validTime(saved?.boost),scent:validTime(saved?.scent)};
    status.set(u,d);
    u.classicMedicine=()=>({...d,immunity:u.immunity});
  }
  const load=z.loadCharacterData.bind(z);
  z.loadCharacterData=async(c,row,...args)=>{
    await load(c,row,...args);
    bind(c.character,row.classicMedicine);
  };
  function indicators(c){
    const u=c.character,d=data(u);
    const desired=enabled()?{COLD_MEDICINE:Math.max(d.cold,d.suppress),
      [u.immunity>=600?'IMMUNITY_BOOST_MEDIUM':'IMMUNITY_BOOST_LOW']:u.immunity>0?d.boost:0}:{};
    desired['DEER SCENT']=d.scent;
    let change=false;
    for(const key of touched){
      const id=z._hudIndicators[key]?.typeName;
      if(!id)continue;
      const old=u.hudIndicators[id],until=desired[key]||0;
      if(until>Date.now()){
        if(old?.expirationTime!==until){u.hudIndicators[id]={typeName:id,expirationTime:until};change=true;}
      }else if(old){delete u.hudIndicators[id];change=true;}
    }
    if(change)z.sendHudIndicators(c);
  }
  function change(c,id,delta){
    const u=c.character,before=u._resources[id]||0;
    u._resources[id]=Math.max(0,Math.min(10000,before+delta));
    if(id===R.HEALTH)u.checkResource(z,id);
    if(id===R.VIRUS){
      if(delta>0)u.applyVirusThresholds(c,z,before);
      z.syncCondition(c);
    }
    z.updateResource(c,u.characterId,u._resources[id],id,id===R.VIRUS?T.VIRUS:undefined);
  }
  function rate(u,now=Date.now()){
    const d=data(u);
    return .3*(1-Math.min(1000,Math.max(0,u.immunity))/1000)*
      (d.suppress>now?rules.suppressRate:d.cold>now?rules.coldRate:1);
  }
  function expose(npc,c){
    if(!enabled()||!ready(c)||!z.ground.isZombie(npc))return;
    const u=c.character,d=data(u);
    if(u.isGodMode()||u.isSpectator||u.isRespawning||(c.vehicle?.mountedVehicle&&!z.survivalCombat?.exposed(c)))return;
    const infected=amount(u)>0;
    const protectedNow=d.boost>Date.now()&&u.immunity>=rules.immunityCost;
    if(infected||protectedNow){
      u.immunity=Math.max(0,u.immunity-rules.immunityCost);
      indicators(c);
    }else change(c,R.VIRUS,200);
  }
  function progress(c,elapsed){
    const u=c.character;
    if(!enabled()||!ready(c)||u.isGodMode())return;
    if(elapsed%3===0&&amount(u)>0){
      change(c,R.VIRUS,rate(u));
      if(u.isAlive&&advanced(u)){
        change(c,R.ENDURANCE,-4);
        if(elapsed%30===0){
          u.damage(z,{entity:'Server.Character.Virus',damage:25,causeBleed:false});
          z.pushSound({position:u.state.position,radius:18,agitation:3});
        }
      }
    }
    if(u.immunity>0)u.immunity=Math.max(0,u.immunity-1);
    if(u.immunity===0||u.immunity===599)indicators(c);
  }
  function stop(c){
    const timer=timers.get(c);
    if(!timer)return;
    clearInterval(timer);timers.delete(c);
  }
  function start(c){
    if(!enabled())return stop(c);
    if(timers.has(c))return;
    let t=0;
    const u=c.character;
    const timer=setInterval(()=>{
      if(z._clients[c.sessionId]!==c||c.character!==u||!enabled())return stop(c);
      progress(c,++t);
    },1000);
    timer.unref();timers.set(c,timer);
  }
  function clearScent(u){
    clearTimeout(u.timeouts.DEER_SCENT);delete u.timeouts.DEER_SCENT;
    u.isDeerScented=false;
  }
  function scent(c){
    const u=c.character,d=data(u);
    clearScent(u);
    const remaining=d.scent-Date.now();
    if(remaining<=0){d.scent=0;return;}
    u.isDeerScented=true;
    const t=setTimeout(()=>{
      if(u.timeouts.DEER_SCENT!==t)return;
      clearScent(u);d.scent=0;
      if(ready(c)&&u===c.character)indicators(c);
    },remaining);
    t.unref();u.timeouts.DEER_SCENT=t;
  }
  z.useDeerScent=(c,owner,item)=>{
    if(!available(c,owner,item)||item.itemDefinitionId!==I.DEER_SCENT||!z.removeInventoryItem(owner,item))return false;
    data(c.character).scent=Date.now()+10*minutes;
    scent(c);indicators(c);return true;
  };
  function refresh(c){
    if(!c?.character)return;
    start(c);scent(c);
    if(ready(c)){indicators(c);z.syncCondition(c);}
  }
  z.hookManager.hook('OnClientFinishedLoading',refresh);
  z.hookManager.hook('OnPlayerDisconnected',c=>{stop(c);clearScent(c.character);});
  z.hookManager.hook('OnPlayerDied',c=>{clearScent(c.character);data(c.character).scent=0;});
  z.hookManager.hook('OnPlayerRespawned',c=>{bind(c.character);refresh(c);});
  function feed(c,infected){
    if(!ready(c)||!severe(c.character))return false;
    change(c,R.HUNGER,3000);change(c,R.HYDRATION,1500);
    if(infected)change(c,R.VIRUS,100);
    return true;
  }
  const meds=new Set([I.COLD_MEDICINE,I.ANTIBIOTICS,I.VITAMINS,I.IMMUNITY_BOOSTERS,I.SYRINGE_H1Z1_REDUCER,2515]);
  function available(c,owner,item){
    if(!ready(c)||!owner||!item)return false;
    if(owner!==c.character&&z.crafting.mount(c)!==owner)return false;
    const bag=owner.getItemContainer?.(item.itemGuid),live=bag?.items[item.itemGuid];
    return live===item&&live.stackCount>=1;
  }
  function take(c,owner,item){
    if(!available(c,owner,item)||!meds.has(item.itemDefinitionId))return false;
    const u=c.character,d=data(u),id=item.itemDefinitionId;
    const boost=id===I.VITAMINS||id===I.IMMUNITY_BOOSTERS;
    if(boost&&!enabled()){z.sendChatText(c,'Infection is disabled in this world.');return false;}
    if(!z.removeInventoryItem(owner,item,1))return false;
    if(!boost)change(c,R.HEALTH,rules.minorHeal);
    if(id===2515||id===I.SYRINGE_H1Z1_REDUCER)u.lootContainerItem(z,z.generateItem(1509));
    if(!enabled())return true;
    const expires=Date.now()+rules.duration;
    if(id===I.COLD_MEDICINE)d.cold=expires;
    else if(id===2515)d.suppress=expires;
    else if(id===I.SYRINGE_H1Z1_REDUCER||id===I.ANTIBIOTICS)
      change(c,R.VIRUS,-(id===I.ANTIBIOTICS?rules.antibiotic:rules.reducer));
    else {
      u.immunity=Math.min(1000,u.immunity+(id===I.VITAMINS?rules.immunityLow:rules.immunityMedium));
      d.boost=expires;
    }
    indicators(c);start(c);
    return true;
  }
  const pass=z.useConsumablePass.bind(z);
  z.useConsumablePass=(c,owner,item,eat,drink,comfort,stamina,trash,healing,bleed,...rest)=>{
    if(meds.has(item.itemDefinitionId))return take(c,owner,item);
    if(severe(c.character)){
      if(eat||drink){
        z.sendChatText(c,'At this stage of infection, feed from a corpse or use a reducer.');
        return false;
      }
      // Bleeding may still be stopped. Separate direct medicine from
      // the healing over time granted by wound dressings.
      if(healing&&bleed)healing=0;
    }
    if(healing===0&&bleed){
      if(!available(c,owner,item)||!z.removeInventoryItem(owner,item))return false;
      const u=c.character;
      u._resources[R.BLEEDING]=Math.max(0,u._resources[R.BLEEDING]-bleed);
      z.updateResourceToAllWithSpawnedEntity(u.characterId,u._resources[R.BLEEDING],R.BLEEDING,T.BLEEDING,z._characters);
      return true;
    }
    return pass(c,owner,item,eat,drink,comfort,stamina,trash,healing,bleed,...rest);
  };
  for(const key of ['useItem','useConsumable']){
    const stock=z[key].bind(z);
    z[key]=(c,owner,item,animation)=>{
      const id=item.itemDefinitionId;
      if(!meds.has(id)&&id!==2514)return stock(c,owner,item,animation);
      if(!available(c,owner,item))return;
      const dressing=UseOptions[8],delay=id===2514?dressing.timeout:
        (id===I.SYRINGE_H1Z1_REDUCER||id===2515?2000:1000);
      z.utilizeHudTimer(c,z.getItemDefinition(id).NAME_ID,delay,animation,()=>{
        if(!available(c,owner,item))return;
        if(id===2514)return z.useConsumablePass(c,owner,item,0,0,0,0,0,dressing.healCount,
          dressing.bandagingCount,0,dressing.healType);
        return take(c,owner,item);
      });
    };
  }
  z.usePills=take;
  z.medicine={refresh,start,stop,progress,expose,feed,advanced,severe,rate};
}
module.exports={install,rules};
