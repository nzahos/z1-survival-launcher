'use strict';
// Make the burn clock local to the particular fire and the particular
// session. Restore the paid fraction of a cycle without cooking offline.
const station=Symbol('survival station'),saved=Symbol('station data');
const duration=(n,min=1,max=3600000)=>Number.isFinite(n)?Math.min(max,Math.max(min,Math.round(n))):min;
function saves(WDM){
  const save=WDM.getLootableConstructionSaveData,load=WDM.loadLootableConstructionEntity;
  if(!save||!load||WDM[saved])return;
  WDM[saved]=true;
  WDM.getLootableConstructionSaveData=function(obj,...args){
    const row=save.call(this,obj,...args),sub=obj.subEntity,t=obj[station];
    if(t?.burn)row.classicHeat={burn:duration(t.burn-Date.now()),cook:duration(t.cook-Date.now())};
    if(sub?.subType==='CollectingEntity'){
      row.classicCollect={used:!!sub.wasUsed,ticks:sub.currentTicks,comb:sub.currentHoneycombTicks,
        next:duration((t?.next??Date.now()+300000)-Date.now(),1,300000)};
    }
    return row;
  };
  WDM.loadLootableConstructionEntity=function(z,row,...args){
    const obj=load.call(this,z,row,...args),sub=obj.subEntity;
    if(sub?.subType==='SmeltingEntity'&&row.classicHeat?.burn>0&&row.classicHeat?.cook>0)
      obj[saved]={burn:duration(row.classicHeat.burn),cook:duration(row.classicHeat.cook)};
    if(sub?.subType==='CollectingEntity'&&row.classicCollect){
      const v=row.classicCollect;
      sub.wasUsed=v.used===true;
      sub.currentTicks=duration(v.ticks,0,sub.requiredTicks);
      sub.currentHoneycombTicks=duration(v.comb,0,sub.requiredHoneycombTicks);
      obj[saved]={next:duration(v.next,1,z.smeltingManager.collectingTickTime)};
    }
    return obj;
  };
}
function prepare(z){
  const sm=z.smeltingManager;if(!sm)return;
  // Suppress the unearned startup tick before the first session is ready.
  sm.checkSmeltables=()=>{};
  sm.checkCollectors=()=>z.stations?.pulse();
}
function install(z,local){
  const {Items:I,ConstructionPermissionIds:P}=local('models/enums');
  const rows=Object.values(local('data/Recipes').smeltingData);
  const sm=z.smeltingManager,active=new Map();
  const entity=id=>z._lootableConstruction[id]??z._worldLootableConstruction[id];
  const qty=(items,id)=>items.reduce((n,a)=>n+(a.itemDefinitionId===id?a.stackCount:0),0);
  const distance=(a,b)=>Math.hypot(a[0]-b[0],a[1]-b[1],a[2]-b[2]);
  const openFire=new Set([I.CAMPFIRE,I.BARBEQUE]);
  const roofs=new Set([I.SHELTER,I.SHELTER_UPPER,I.SHELTER_LARGE,I.SHELTER_UPPER_LARGE,I.SHACK,I.SHACK_SMALL,I.SHACK_BASIC].filter(Boolean));
  function outside(obj){
    if(!openFire.has(obj.itemDefinitionId))return false;
    const parent=obj.getParent(z);
    return !(parent&&roofs.has(parent.itemDefinitionId)&&parent.isInside(obj.state.position));
  }
  // Preflight all stacks, remaining capacity and outputs, then mutate
  // without yielding to other station or inventory callbacks.
  function convert(obj,input,output){
    const bag=obj.getContainer();
    if(!bag)return false;
    const items=Object.values(bag.items),take=[],rewards=[];
    let free=bag.getMaxBulk(z)?bag.getAvailableBulk(z):Infinity;
    for(const [id,n] of input){
      let left=n;
      for(const v of items){
        if(v.itemDefinitionId!==id||v.stackCount<1)continue;
        const count=Math.min(v.stackCount,left);
        take.push({v,count});free+=count*(z.getItemDefinition(id)?.BULK||0);left-=count;
        if(!left)break;
      }
      if(left)return false;
    }
    const results=output.map(id=>[id,1]);
    for(const {v} of take){
      const ammo=z.inventorySlots.magazine(v);
      if(ammo===false)return false;
      if(ammo)results.push(ammo);
    }
    for(const [id,n] of results){
      const def=z.getItemDefinition(id);
      if(!def||z.isAccountItem(id)||n>(def.MAX_STACK_SIZE||1))return false;
      free-=n*(def.BULK||0);
    }
    if(free<0)return false;
    for(const [id,n] of results){
      const reward=z.generateItem(id,n);
      if(!reward||reward.stackCount!==n)return false;
      rewards.push(reward);
    }
    for(const {v,count} of take){
      if(bag.items[v.itemGuid]!==v||v.stackCount<count)return false;
    }
    for(const {v,count} of take){
      if(!z.removeContainerItem(obj,v,bag,count))throw Error('Station lost an ingredient during conversion');
    }
    for(const reward of rewards)obj.lootContainerItem(z,reward,reward.stackCount,false);
    return true;
  }
  function cook(obj){
    const bag=obj.getContainer(),sub=obj.subEntity;
    if(!bag||!sub?.isWorking)return false;
    const items=Object.values(bag.items);
    for(const recipe of rows){
      if(recipe.filterId!==sub.filterId)continue;
      if(!recipe.components.every(p=>qty(items,p.itemDefinitionId)>=p.requiredAmount))continue;
      const input=recipe.components.map(p=>[p.itemDefinitionId,p.requiredAmount]);
      if(convert(obj,input,[recipe.rewardId]))return true;
    }
    return false;
  }
  function fuel(obj){
    const sub=obj.subEntity,bag=obj.getContainer();
    if(!bag)return false;
    for(const item of Object.values(bag.items)){
      const id=item.itemDefinitionId;
      if(!sub.allowedFuel.includes(id))continue;
      if(convert(obj,[[id,1]],id===I.WOOD_LOG?[I.CHARCOAL]:[]))return true;
    }
    return false;
  }
  function show(obj){
    const sub=obj.subEntity,t=obj[station];
    z.sendDataToAllWithSpawnedEntity(sub.dictionary,obj.characterId,'Character.PlayWorldCompositeEffect',{
      characterId:obj.characterId,effectId:sub.workingEffect,position:obj.state.position,
      effectTime:Math.max(1,Math.ceil((t.burn-Date.now())/1000))
    });
  }
  function extinguish(obj){
    const t=active.get(obj);
    if(!t)return;
    clearTimeout(t.timer);active.delete(obj);
    delete obj[station];delete sm._smeltingEntities[obj.characterId];
    obj.subEntity.isWorking=obj.subEntity.isSmelting=false;
    if(entity(obj.characterId)===obj)
      z.sendDataToAllWithSpawnedEntity(obj.subEntity.dictionary,obj.characterId,'Command.PlayDialogEffect',
        {characterId:obj.characterId,effectId:0});
  }
  function schedule(obj,t){
    const due=Math.min(t.cook,t.burn);
    t.timer=setTimeout(()=>{
      if(active.get(obj)!==t)return;
      if(entity(obj.characterId)!==obj||!obj.subEntity?.isWorking||!obj.getContainer())return extinguish(obj);
      const now=Date.now();
      // Finish a recipe at the exact end of the last paid cycle, never
      // after it. A stalled host cannot fast-forward a whole inventory.
      if(t.cook<=now&&t.cook<=t.burn){
        cook(obj);t.cook=now+sm.smeltTime;
      }
      if(t.burn<=now){
        if((z.weatherManager.rain>0&&outside(obj))||!fuel(obj))return extinguish(obj);
        t.burn=now+sm.burnTime;show(obj);
      }
      schedule(obj,t);
    },Math.max(1,due-Date.now()));
    t.timer.unref();
  }
  function light(obj,c,restore){
    const sub=obj?.subEntity;
    if(!sub||sub.subType!=='SmeltingEntity'||active.has(obj)||entity(obj.characterId)!==obj)return false;
    if(z.weatherManager.rain>0&&outside(obj)){
      if(c)z.sendChatText(c,'Shelter this fire from the rain.');
      return false;
    }
    if(!restore){
      const u=c?.character;
      if(!u?.isAlive||c.isLoading||u.isSpectator||distance(u.state.position,obj.state.position)>2.5)return false;
      const parent=obj.getParent(z);
      if(parent?.isSecured&&!obj.getHasPermission(z,u.characterId,P.CONTAINERS))return false;
      if(!fuel(obj)){z.sendChatText(c,'Add wood or charcoal first.');return false;}
    }
    const now=Date.now(),t={burn:now+(restore?.burn??sm.burnTime),cook:now+(restore?.cook??sm.smeltTime)};
    obj[station]=t;active.set(obj,t);
    sm._smeltingEntities[obj.characterId]=obj.characterId;
    sub.isWorking=sub.isSmelting=true;
    show(obj);schedule(obj,t);
    return true;
  }
  z.igniteoptionPass=async c=>{
    if(!c.character.isAlive||c.isLoading||c.character.isSpectator)return;
    const p=c.character.state.position;
    for(const obj of Object.values(z._explosives)){
      if(distance(p,obj.state.position)<=2){obj.ignite(z,c);return;}
    }
    for(const map of [z._worldLootableConstruction,z._lootableConstruction]){
      for(const obj of Object.values(map))
        if(obj.subEntity?.subType==='SmeltingEntity'&&distance(p,obj.state.position)<=1.5)light(obj,c);
    }
  };
  const cm=z.constructionManager,hit=cm.OnMeleeHit.bind(cm);
  cm.OnMeleeHit=(server,info,obj)=>{
    const c=server.getClientByCharId(info.entity),id=c?.character.getEquippedWeapon()?.itemDefinitionId;
    if([I.WEAPON_TORCH,I.WEAPON_TORCH_ETHANOL].includes(id)&&obj.subEntity?.subType==='SmeltingEntity'){
      if(!active.has(obj))light(obj,c);
      return;
    }
    return hit(server,info,obj);
  };

  function collect(obj,rain=false){
    const sub=obj?.subEntity,bag=obj?.getContainer();
    if(!bag||sub?.subType!=='CollectingEntity'||entity(obj.characterId)!==obj)return;
    const id=obj.itemDefinitionId,items=Object.values(bag.items);
    const count=k=>qty(items,k);
    if(rain){
      if(id===I.DEW_COLLECTOR&&count(I.WATER_EMPTY))convert(obj,[[I.WATER_EMPTY,1]],[I.WATER_STAGNANT]);
      return;
    }
    if(id===I.ANIMAL_TRAP){
      if(items.length)return;
      if(sub.wasUsed){obj.destroy(z);return;}
      if(++sub.currentTicks>=sub.requiredTicks&&convert(obj,[],[I.MEAT_RABBIT])){
        sub.currentTicks=0;sub.wasUsed=true;obj.actorModelId=35;
        z.sendDataToAllWithSpawnedEntity(sub.dictionary,obj.characterId,'Character.ReplaceBaseModel',
          {characterId:obj.characterId,modelId:obj.actorModelId});
      }
      return;
    }
    const bees=id===I.BEE_BOX;
    if(!bees&&id!==I.DEW_COLLECTOR)return;
    const comb=count(I.HONEYCOMB),honey=count(I.HONEY);
    if(count(I.WATER_EMPTY)&&(!bees||(comb>0&&honey<10))){
      sub.currentTicks=Math.min(sub.requiredTicks,sub.currentTicks+1);
      if(sub.currentTicks>=sub.requiredTicks){
        const ok=bees?convert(obj,[[I.WATER_EMPTY,1],[I.HONEYCOMB,1]],[I.HONEY,I.WAX]):
          convert(obj,[[I.WATER_EMPTY,1]],[I.WATER_STAGNANT]);
        if(ok){
          sub.currentTicks=0;
          if(bees)z.sendDataToAllWithSpawnedEntity(sub.dictionary,obj.characterId,'Command.PlayDialogEffect',
            {characterId:obj.characterId,effectId:sub.workingEffect});
        }
      }
    }
    if(!bees||comb>=5||honey>=10)return;
    const now=Object.values(bag.items);
    if(qty(now,I.HONEYCOMB)>=5||qty(now,I.HONEY)>=10)return;
    sub.currentHoneycombTicks=Math.min(sub.requiredHoneycombTicks,sub.currentHoneycombTicks+1);
    if(sub.currentHoneycombTicks>=sub.requiredHoneycombTicks&&convert(obj,[],[I.HONEYCOMB])){
      sub.currentHoneycombTicks=0;
      z.sendDataToAllWithSpawnedEntity(sub.dictionary,obj.characterId,'Character.PlayWorldCompositeEffect',
        {characterId:obj.characterId,effectId:sub.workingEffect,position:obj.state.position,effectTime:Math.ceil(sm.collectingTickTime/1000)});
    }
  }
  function collectors(action){
    for(const id in sm._collectingEntities){
      const obj=entity(id);
      if(obj?.subEntity?.subType!=='CollectingEntity'){delete sm._collectingEntities[id];continue;}
      action(obj);
    }
  }
  function pulse(){
    const now=Date.now();
    collectors(obj=>{
      const t=obj[station]??={next:now+sm.collectingTickTime};
      if(now<t.next)return;
      t.next=now+sm.collectingTickTime;collect(obj);
    });
  }
  sm.fillDewCollectors=()=>{
    collectors(obj=>collect(obj,true));
    for(const obj of active.keys())if(outside(obj))extinguish(obj);
  };
  const cleanup=sm.clearTimers.bind(sm);
  sm.clearTimers=()=>{
    cleanup();clearInterval(sm.checkCollectorsTimer);
    for(const t of active.values())clearTimeout(t.timer);
    active.clear();
  };
  sm.checkCollectorsTimer=setInterval(pulse,1000);sm.checkCollectorsTimer.unref();
  for(const map of [z._worldLootableConstruction,z._lootableConstruction]){
    for(const obj of Object.values(map)){
      const data=obj[saved];
      if(data?.burn)light(obj,null,data);
      if(obj.subEntity?.subType==='CollectingEntity')obj[station]={next:Date.now()+(data?.next??sm.collectingTickTime)};
      delete obj[saved];
    }
  }
  z.stations={light,cook,collect,pulse,extinguish,active};
}
module.exports={prepare,saves,install};
