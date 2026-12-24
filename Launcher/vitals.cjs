'use strict';
// Use the 2016 resource scale and existing per-item amounts. Persistent
// survivors can have lower caps while infected. Clamp before sending.
const assert=require('node:assert/strict');
const sprint=.9;
function install(z,local){
  const {Items:I,ResourceIds:R,ResourceTypes:T,MovementModifiers:M,HealTypes:D,ItemUseOptions:O,ResourceIndicators:H}=local('models/enums');
  const {UseOptions:U}=local('data/useoptions');
  const byClient=new WeakMap();
  const state=c=>{
    let s=byClient.get(c);
    if(!s){s={carry:0,events:new Map()};byClient.set(c,s);}
    return s;
  };
  const alive=c=>c?.character?.isAlive&&!c.character.isRespawning&&z._clients[c.sessionId]===c;
  const types=new Map(['HEALTH','HUNGER','HYDRATION','COMFORT','STAMINA','ENDURANCE','BLEEDING'].map(k=>[R[k],T[k]]));
  function add(c,id,n){
    if(!n)return;
    const u=c.character,r=u._resources,last=r[id]??0;
    r[id]=Math.max(0,last+n);u.checkResource(z,id);
    if(id===R.BLEEDING)z.updateResourceToAllWithSpawnedEntity(u.characterId,r[id],id,T.BLEEDING,z._characters);
    else u.updateResource(z,c,id,types.get(id),last);
  }
  function setSlow(c,s,slow){
    if(!!s.slow===slow)return;
    s.slow=slow;
    if(slow)z.multiplyMovementModifier(c,sprint);else z.divideMovementModifier(c,sprint);
  }
  function status(c){
    if(!z.isSurvival())return;
    const u=c.character,r=u._resources,s=state(c);
    const fed=r[R.HUNGER]>(z.survivalRules?.hungerDrain??2);
    const hydrated=r[R.HYDRATION]>(z.survivalRules?.hydrationDrain??4);
    setSlow(c,s,!!(u.initialized&&u.isRunning&&!c.vehicle.mountedVehicle&&!hydrated));
    const recovery=base=>{
      if(!fed||!hydrated||r[R.STAMINA]>=z.getResourceMaxValue(R.STAMINA)){s.carry=0;return 0;}
      const percent=r[R.COMFORT]>2001?10:r[R.COMFORT]>=751?5:0;
      const extra=base*percent+s.carry;
      s.carry=extra%100;
      return base+Math.floor(extra/100);
    };
    return {hydrated,recovery,boost:!!s.boost};
  }
  function warm(u){
    const [x,y,a]=u.state.position;
    if(!z.stations)return false;
    for(const obj of z.stations.active.keys()){
      if(obj.itemDefinitionId!==I.CAMPFIRE||!obj.subEntity?.isWorking)continue;
      const p=obj.state.position;
      if(Math.hypot(x-p[0],y-p[1],a-p[2])<=4)return true;
    }
    return false;
  }
  function wounded(u,info,health){
    if(!z.isSurvival()||!u.isAlive||health<=u.getHealth()||!z._npcs[info.entity])return;
    const c=z.getClientByCharId(u.characterId);
    if(c)add(c,R.COMFORT,-Math.min(500,health-u.getHealth()));
  }
  function marker(c,name,on){
    const list=c.character.resourceHudIndicators,i=list.indexOf(name);
    if(on&&i<0)list.push(name);
    else if(!on&&i>=0)list.splice(i,1);
    else return;
    z.sendHudIndicators(c);
  }
  // One finite course per effect. Reapplying food cannot remove an
  // unrelated warning when the prior effect ends.
  function course(c,name,n,ms,pulse,flag){
    const u=c.character,s=state(c),job={};
    clearTimeout(s.events.get(name)?.timer);
    s.events.set(name,job);u[flag]=true;marker(c,name,true);
    function next(){
      if(!alive(c)||s.events.get(name)!==job)return;
      if(n--<=0){
        u[flag]=false;s.events.delete(name);marker(c,name,false);return;
      }
      pulse();
      if(alive(c)&&s.events.get(name)===job)job.timer=setTimeout(next,ms);
    }
    next();
  }
  const raw=new Set([I.MEAT_ROTTEN,I.MEAT_BEAR,I.MEAT_VENISON,I.MEAT_RABBIT,I.MEAT_WOLF]);
  const food=new Map(Object.values(U).filter(v=>v.type===O.EAT||v.type===O.DRINK).map(v=>[v.itemDef,v]));
  assert(food.get(I.BLACKBERRY)?.eatCount&&food.get(I.BLACKBERRY_HANDFUL)?.eatCount===10*food.get(I.BLACKBERRY).eatCount);
  food.get(I.BLACKBERRY).timeout=500;
  function available(c,owner,item){
    return alive(c)&&!c.isLoading&&c.character.isReady&&owner&&item&&item.stackCount>0&&
      (owner===c.character||z.crafting.mount(c)===owner)&&owner.getInventoryItem(item.itemGuid)===item;
  }
  function eat(c,owner,item,v){
    if(!available(c,owner,item)||!z.removeInventoryItem(owner,item,1))return false;
    const id=item.itemDefinitionId;
    for(const [r,n] of [[R.HUNGER,v.eatCount],[R.HYDRATION,v.drinkCount],[R.STAMINA,v.staminaCount],
      [R.COMFORT,v.comfortCount],[R.ENDURANCE,v.enduranceCount]])add(c,r,n);
    if(v.givetrash)owner.lootContainerItem(z,z.generateItem(v.givetrash),undefined,owner===c.character);
    if(c.character._resources[R.HYDRATION]>0)setSlow(c,state(c),false);
    if(raw.has(id))course(c,H.FOOD_POISONING,12,500,
      ()=>c.character.damage(z,{entity:'Server.Character.Food',damage:25}),'isPoisoned');
    if(id===I.WATER_DIRTY)c.character.damage(z,{entity:'Server.Character.Water',damage:500});
    if(id===I.COFFEE_SUGAR)course(c,H.COFFEE_SUGAR,10,1000,()=>{
      add(c,R.STAMINA,40);add(c,R.ENDURANCE,400);
    },'isCoffeeSugared');
    return true;
  }

  const names={[D.OTHER]:'HEALING_BANDAGE_DRESSED',[D.BANDAGE]:'HEALING_BANDAGE',[D.MEDKIT]:'HEALING_FIRST_AID'};
  function finish(c,type){
    const u=c.character;
    clearTimeout(u.healingIntervals[type]);u.healingIntervals[type]=null;
    u.healType[type].healingTicks=0;u.healType[type].healingMaxTicks=0;
    marker(c,names[type],false);
  }
  function dress(c,owner,item,count,bleed,kind){
    const u=c.character,type=item.itemDefinitionId===I.BANDAGE_DRESSED||item.itemDefinitionId===2514?D.OTHER:kind;
    if(!names[type]||!available(c,owner,item))return false;
    const kit=!!u.healingIntervals[D.MEDKIT];
    if(kit&&(type===D.MEDKIT||u._resources[R.BLEEDING]<=0)){
      z.sendChatText(c,'A first aid kit is already active.');return false;
    }
    if(!z.removeInventoryItem(owner,item,1))return false;
    add(c,R.BLEEDING,-bleed);
    if(kit)return true;
    if(type===D.MEDKIT)for(const t of [D.OTHER,D.BANDAGE])finish(c,t);
    const track=u.healType[type];
    track.healingMaxTicks+=count===9||count===99?count+1:count;
    if(u.healingIntervals[type])return true;
    marker(c,names[type],true);
    const timer=u.healingIntervals[type]=setTimeout(function pulse(){
      if(timer!==u.healingIntervals[type])return;
      if(!alive(c)){finish(c,type);return;}
      if(!z.medicine?.severe(u)&&u._resources[R.HYDRATION]>0)add(c,R.HEALTH,100);
      if(++track.healingTicks>=track.healingMaxTicks)finish(c,type);
      else timer.refresh();
    },1000);
    return true;
  }
  const pass=z.useConsumablePass.bind(z);
  z.useConsumablePass=(c,owner,item,a,b,d,e,f,heal,bleed,endurance,kind)=>{
    const v=food.get(item.itemDefinitionId);
    if(v)return eat(c,owner,item,v);
    if(heal&&bleed)return dress(c,owner,item,heal,bleed,kind);
    return pass(c,owner,item,a,b,d,e,f,heal,bleed,endurance,kind);
  };
  function hud(c,k,ms){
    if(z._hudIndicators[k])z.setHudIndicator(c,z._hudIndicators[k],ms);
  }
  function stopShot(c,s,send){
    clearTimeout(s.boost);clearTimeout(s.wait);clearTimeout(s.after);
    if(send&&s.boost)z.divideMovementModifier(c,M.ADRENALINE);
    const active=!!(s.boost||s.after);
    delete s.boost;delete s.wait;delete s.after;
    delete c.character.hudIndicators[H.ADRENALINE];
    delete c.character.hudIndicators[H.ADRENALINE_AFTER_EFFECTS];
    if(send&&active)z.sendHudIndicators(c);
  }
  function boost(c){
    if(!alive(c))return;
    const s=state(c);
    if(s.boost)return;
    stopShot(c,s,true);
    z.multiplyMovementModifier(c,M.ADRENALINE);
    add(c,R.STAMINA,z.getResourceMaxValue(R.STAMINA));
    hud(c,H.ADRENALINE,30000);
    s.boost=setTimeout(()=>{
      stopShot(c,s,true);
      if(!alive(c))return;
      s.wait=setTimeout(()=>{
        delete s.wait;
        if(!alive(c))return;
        hud(c,H.ADRENALINE_AFTER_EFFECTS,30000);
        let steps=30;
        s.after=setTimeout(()=>{
          if(!alive(c))return stopShot(c,s,false);
          add(c,R.STAMINA,-24);
          if(--steps)s.after.refresh();else stopShot(c,s,true);
        },1000);
      },2000);
    },30000);
  }
  const apply=z.applyMovementModifier.bind(z);
  z.applyMovementModifier=(c,m)=>m===M.ADRENALINE?boost(c):apply(c,m);
  const use=z.useItem.bind(z);
  z.useItem=(c,owner,item,anim)=>{
    if(item.itemDefinitionId!==I.ADRENALINE_SHOT)return use(c,owner,item,anim);
    if(!available(c,owner,item)||state(c).boost)return;
    z.utilizeHudTimer(c,z.getItemDefinition(item.itemDefinitionId).NAME_ID,3000,anim,()=>{
      if(!available(c,owner,item)||state(c).boost)return;
      if(z.removeInventoryItem(owner,item,1))boost(c);
    });
  };
  const clear=z.clearMovementModifiers.bind(z);
  z.clearMovementModifiers=c=>{
    const s=byClient.get(c);
    if(s){stopShot(c,s,true);setSlow(c,s,false);}
    return clear(c);
  };
  function reset(c,send){
    if(!c?.character)return;
    const u=c.character,s=byClient.get(c);
    if(s){
      stopShot(c,s,send);
      if(send)setSlow(c,s,false);
      for(const job of s.events.values())clearTimeout(job.timer);
      s.events.clear();byClient.delete(c);
    }
    if(u.healingIntervals)for(const k of Object.keys(names))if(u.healingIntervals[k])finish(c,k);
    u.isCoffeeSugared=false;u.isPoisoned=false;
    for(const key of [H.COFFEE_SUGAR,H.FOOD_POISONING,H.STARVING,H.DEHYDRATED])marker(c,key,false);
  }
  for(const event of ['OnPlayerDied','OnPlayerRespawned','OnPlayerDisconnected'])
    z.hookManager.hook(event,c=>{reset(c,event!=='OnPlayerDisconnected');});
  z.vitals={status,warm,wounded,reset};
}

function character(src,once){
  const range=(start,end,fn)=>{
    const i=src.indexOf(start),j=src.indexOf(end,i+1);
    assert(i>=0&&j>i&&j-i<1800,'Review resource update');
    const segment=src.slice(i,j);
    src=once(src,segment,fn(segment));
  };
  const running='if (client.character.isRunning &&';
  src=once(src,running,'const nutrition=server.vitals?.status(client);\n        '+running);
  const regen='client.character._resources[enums_1.ResourceIds.STAMINA] += isHalfZombie';
  range(regen,';',x=>regen.split(' +=')[0]+' += nutrition ? nutrition.recovery(isHalfZombie?6:12) : '+x.slice(x.indexOf('isHalfZombie')));
  range('if (client.character.isSitting &&','client.character._resources[enums_1.ResourceIds.COMFORT] += 30;',x=>
    'if (client.character.isSitting && server.isSurvival() && (server.vitals ? server.vitals.warm(this) : '+x.slice(x.indexOf('(server.constructionManager'),x.indexOf(' {'))+') {\n            ');
  for(const type of ['COMFORT_PLUSPLUS','COMFORT_PLUS']){
    const begin='desiredComfortIndicator = enums_1.ResourceIndicators.'+type+';';
    range(begin,'break;',x=>x.replace('if (!isFullZombie) {',
      'if (!isFullZombie && nutrition?.hydrated!==false && !server.medicine?.severe(this)) {').replace(regen,'if(!nutrition) '+regen));
  }
  const stamina='this.checkResource(server, enums_1.ResourceIds.STAMINA);';
  src=once(src,stamina,`if(nutrition?.boost) this._resources[enums_1.ResourceIds.STAMINA]=600;
            `+stamina+`
            this.isExhausted=this._resources[enums_1.ResourceIds.STAMINA]<120;`);
  for(const [v,k] of [['hunger','HUNGER'],['hydration','HYDRATION']]){
    src=once(src,'if ('+v+' == 0) {','if(this._resources[enums_1.ResourceIds.'+k+']===0) {');
  }
  const wrong='this.resourceHudIndicators.splice(indexFoodPoison);';
  for(const k of ['indexFoodPoison','indexCoffeeSugared']){
    const start='if ('+k+' > -1) {';
    range(start,'server.sendHudIndicators(client);',x=>once(x,wrong,'this.resourceHudIndicators.splice('+k+',1);'));
  }
  const second='this.checkResource(server, enums_1.ResourceIds.HUNGER, () => {';
  const n=src.lastIndexOf(second);
  assert(n>src.indexOf(second)&&n>src.indexOf('const indexCoffeeSugared ='));
  const end=src.indexOf('this.checkResource(server, enums_1.ResourceIds.HYDRATION, () => {',n);
  assert(end>n&&end-n<260);
  return src.slice(0,n)+src.slice(end);
}
module.exports={install,character};
