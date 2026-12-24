'use strict';
// Queue planning uses integer craft counts (not fractional component
// bundles). Resolve materials again after each cancellable game HUD timer.
const distance=(p,q)=>Math.hypot(p[0]-q[0],p[1]-q[1],p[2]-q[2]);
const total=stacks=>stacks.reduce((sum,s)=>sum+s.item.stackCount,0);
function plan(book,recipeId,available,allowed,explicitOnly){
  const byReward=new Map(),stock=new Map(available),active=new Set(),steps=[];
  let work=0;
  for(const [id,r] of Object.entries(book))if(!byReward.has(r.rewardId))byReward.set(r.rewardId,Number(id));
  const credit=(id,count)=>stock.set(id,(stock.get(id)??0)+count);
  function build(id,repeats){
    const r=book[id];
    if(!r||active.has(id)||!Number.isSafeInteger(repeats)||repeats<1||work+repeats>500||!allowed(r))return false;
    work+=repeats;active.add(id);
    for(const {itemDefinitionId:key,requiredAmount} of r.components){
      const cost=requiredAmount*repeats,missing=cost-(stock.get(key)??0);
      if(missing>0){
        const sub=byReward.get(key);
        // A weapon must be dismantled intentionally, never as an
        // incidental side effect of an unrelated craft queue.
        if(!sub||explicitOnly.has(key)||!build(sub,Math.ceil(missing/(book[sub].bundleCount||1))))return false;
      }
      if((stock.get(key)??0)<cost)return false;
      credit(key,-cost);
    }
    active.delete(id);
    credit(r.rewardId,(r.bundleCount||1)*repeats);
    for(const id of r.leftOverItems??[])credit(id,repeats);
    steps.push({id,repeats});return true;
  }
  return build(recipeId,1)?steps:null;
}
function install(z,local){
  const {Items:I,ModelIds:M,FilterIds:F,ConstructionPermissionIds:P}=local('models/enums');
  const {ChallengeType:C}=local('managers/challengemanager');
  const challenges=new Map([[I.IED,C.IED],[I.FOUNDATION,C.MY_LAND],[I.SHACK,C.MY_HOME]]);
  const explicitOnly=new Set([I.GUN_PART]);
  const active=new WeakMap();
  function connected(c){
    return z._clients[c.sessionId]===c&&!c.isLoading&&c.character.isAlive&&c.character.isReady;
  }
  function mount(c){
    const ch=c.character,owner=ch.mountedContainer;
    if(!owner||owner.mountedCharacter!==ch.characterId||!owner.state?.position)return;
    const vehicle=z._vehicles[owner.characterId];
    if(vehicle){
      if(c.vehicle?.mountedVehicle!==owner.characterId||vehicle.getDriver(z)?.characterId!==ch.characterId)return;
    }else if(!(distance(ch.state.position,owner.state.position)<=owner.interactionDistance))return;
    if(z.getEntity(owner.characterId)!==owner)return;
    const parent=z._lootableConstruction[owner.characterId]?.getParent(z);
    if(parent?.isSecured&&!parent.getHasPermission(z,ch.characterId,P.CONTAINERS))return;
    return owner;
  }
  function available(c){
    const result=new Map(),seen=new Set(),ch=c.character;
    function add(item,source){
      if(!item?.itemGuid||seen.has(item.itemGuid)||!Number.isSafeInteger(item.stackCount)||item.stackCount<=0)return;
      seen.add(item.itemGuid);
      const id=item.itemDefinitionId;
      if(!result.has(id))result.set(id,[]);
      result.get(id).push({item,...source});
    }
    for(const bag of Object.values(ch._containers))for(const item of Object.values(bag.items))add(item,{bag,owner:ch});
    const owner=mount(c),bag=owner?.getContainer();
    if(bag)for(const item of Object.values(bag.items))add(item,{bag,owner});
    for(const row of z.getCraftingProximityItems(c)?.items??[]){
      const ground=z._spawnedItems[row.associatedCharacterGuid];
      if(ground&&ground.item.itemGuid===row.itemData.guid&&z.pickup.reachable(c,ground))add(ground.item,{ground});
    }
    return result;
  }
  const counts=c=>new Map(Array.from(available(c),([id,items])=>[id,total(items)]));
  function workstation(c,r){
    if([F.COOKING,F.FURNACE].includes(r.filterId))return 'Use a lit campfire, barbecue or furnace for this recipe.';
    const pos=c.character.state.position;
    if(r.requireMixer){
      if(!Object.values(z._questContainerProps).some(v=>v.actorModelId===M.HOSPITAL_LAB_WORKBENCH&&distance(pos,v.state.position)<=3))
        return 'Stand within 3 metres of a hospital medical mixer.';
    }
    for(const [required,id,name] of [[r.requireWeaponWorkbench,I.WORKBENCH_WEAPON,'weapon workbench'],[r.requireWorkbench,I.WORKBENCH,'workbench']]){
      if(!required)continue;
      const nearby=[z._constructionSimple,z._worldSimpleConstruction].some(group=>
        Object.values(group).some(v=>v.itemDefinitionId===id&&distance(pos,v.state.position)<=3));
      if(!nearby)return 'Stand within 3 metres of a '+name+'.';
    }
  }
  function apply(c,recipe,repeats){
    const ch=c.character,materials=available(c),take=[];
    if(ch.mountedContainer&&!mount(c))return false;
    for(const part of recipe.components){
      let remaining=part.requiredAmount*repeats;
      for(const src of materials.get(part.itemDefinitionId)??[]){
        const count=Math.min(remaining,src.item.stackCount);
        take.push({src,count});remaining-=count;
        if(!remaining)break;
      }
      if(remaining)return false;
    }
    // Preflight every source and output before the first debit. The
    // synchronous mutation phase cannot interleave with another player.
    const rewards=[];
    function output(id,amount,crafted){
      const def=z.getItemDefinition(id);
      if(!def||z.isAccountItem(id)||!Number.isSafeInteger(amount)||amount<1)return false;
      while(amount>0){
        const n=Math.min(amount,def.MAX_STACK_SIZE||1);
        const item=z.generateItem(id,n,crafted);
        if(!item||item.stackCount!==n)return false;
        rewards.push(item);amount-=n;
      }
      return true;
    }
    if(!output(recipe.rewardId,(recipe.bundleCount||1)*repeats,true))return false;
    for(const id of recipe.leftOverItems??[])if(!output(id,repeats,false))return false;
    for(const {src:{bag,item,ground},count} of take){
      if(count<1||count>item.stackCount)return false;
      const ammo=z.inventorySlots.magazine(item);
      if(ammo===false||(ammo&&!output(ammo[0],ammo[1],false)))return false;
      if(ground?z._spawnedItems[ground.characterId]?.item!==item:bag?.items[item.itemGuid]!==item)return false;
    }
    const refresh=new Set();
    for(const {src:{bag,item,owner,ground},count} of take){
      if(ground){
        if(item.stackCount===count)z.pickup.erase(ground);
        else item.stackCount-=count;
        refresh.add(ground);
      }else z.removeContainerItem(owner,item,bag,count);
    }
    for(const ground of refresh)z.pickup.refresh(ground,c);
    for(const item of rewards)ch.lootItem(z,item);
    const task=challenges.get(recipe.rewardId);
    if(task!==undefined)z.challengeManager.registerChallengeProgression(c,task,repeats);
    return true;
  }

  const timer=z.utilizeHudTimer.bind(z);
  function cancel(c){
    const task=active.get(c);
    if(!task)return;
    active.delete(c);
    if(task.timer&&task.timer===c.hudTimer){
      clearTimeout(c.hudTimer);c.hudTimer=null;
    }
    task.resume?.(false);
  }
  // A new use action supersedes a pending craft. Resolve its await even
  // when the upstream cancellation path would just clear the timeout.
  z.utilizeHudTimer=(c,...args)=>{cancel(c);return timer(c,...args);};
  z.hookManager.hook('OnPlayerDisconnected',cancel);
  z.hookManager.hook('OnPlayerDied',cancel);
  function delay(task,c,r,count,animation=0){
    const origin=c.character.state.position.slice();
    return new Promise(resolve=>{
      task.resume=resolve;
      timer(c,z.getItemDefinition(r.rewardId).NAME_ID,1000*count,animation,()=>{
        resolve(c.hudTimer===task.timer&&distance(c.character.state.position,origin)<=1);
      });
      task.timer=c.hudTimer;
    });
  }
  async function start(c,id,amount){
    if(!connected(c)||!Number.isSafeInteger(id)||!Object.hasOwn(c.character.recipes,id)||
      !Number.isSafeInteger(amount)||amount<=0||amount>500||active.has(c))return false;
    const task={};active.set(c,task);
    const failed=message=>{z.sendAlert(c,message);return false;};
    try{
      for(let n=0;n<amount;n++){
        let reason;
        const steps=plan(c.character.recipes,id,counts(c),r=>!(reason=workstation(c,r)),explicitOnly);
        if(!steps)return failed(reason??'Missing ingredients or an undiscovered component recipe.');
        for(const step of steps){
          const r=c.character.recipes[step.id];
          if(!r||active.get(c)!==task||!connected(c))return false;
          if(!(await delay(task,c,r,step.repeats)))return false;
          if(active.get(c)!==task||!connected(c)||c.character.recipes[step.id]!==r)return false;
          const blocked=workstation(c,r);
          if(blocked)return failed(blocked);
          if(!apply(c,r,step.repeats))return failed('Crafting stopped because the materials are no longer available.');
        }
      }
      return true;
    }catch(error){
      console.error('Crafting failed',error.message);
      if(connected(c))z.sendAlert(c,'Crafting stopped. Check the server log.');
      return false;
    }finally{
      if(active.get(c)===task)active.delete(c);
    }
  }
  const rounds=new Set([I.AMMO_12GA,I.AMMO_223,I.AMMO_308,I.AMMO_380,I.AMMO_44,I.AMMO_45,I.AMMO_762,I.AMMO_9MM]);
  const large=new Set([I.AMMO_12GA,I.AMMO_762,I.AMMO_308,I.AMMO_44]);
  async function salvage(c,owner,item,amount,animation){
    if(!connected(c)||active.has(c)||!Number.isSafeInteger(amount)||amount<1||
      !rounds.has(item?.itemDefinitionId)||amount>item.stackCount)return false;
    const task={},id=item.itemDefinitionId,lead=large.has(id)?2:1;
    const owns=()=>connected(c)&&active.get(c)===task&&(owner===c.character||owner===mount(c))&&
      !!owner&&owner.getInventoryItem(item.itemGuid)===item&&item.itemDefinitionId===id&&item.stackCount>0;
    active.set(c,task);
    try{
      for(let i=0;i<amount;i++){
        if(!owns()||!await delay(task,c,{rewardId:id},1,animation)||!owns())return false;
        if(!await z.salvageItemPass(owner,item,lead))return false;
      }
      return true;
    }finally{if(active.get(c)===task)active.delete(c);}
  }
  z.crafting={start,cancel,workstation,counts,mount,salvage};
}
module.exports={install,plan};
