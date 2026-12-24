'use strict';
// Base equipment and inventory keep their normal network packets. A ground
// stack stays in the same world object until its last unit is accepted.
const installed=Symbol('survival ground pickup');
function install(z,local){
  const {Items:I,Effects}=local('models/enums');
  const {ItemObject}=local('entities/itemobject');
  const {Plant}=local('entities/plant');
  const auto=guid=>!guid||guid==='0x0000000000000000'||guid==='0xffffffffffffffff';
  function reachable(c,obj,extra=0){
    const u=c?.character;
    if(!u||z._clients[c.sessionId]!==c||c.isLoading||!u.isAlive||u.isSpectator||!obj?.item||
       obj instanceof Plant||z._spawnedItems[obj.characterId]!==obj)return false;
    const p=u.state.position,q=obj.state.position,dy=q[1]-p[1];
    if(!(Math.hypot(p[0]-q[0],p[2]-q[2])<=z.proximityItemsDistance+extra&&dy<=1.8&&dy>=-1))return false;
    const foundation=z._constructionFoundations[u.insideBuilding]??z._constructionSimple[u.insideBuilding]?.getParentFoundation(z);
    return !obj.checkBuildingObstruct(z,p,foundation);
  }
  function refresh(obj,c){
    for(const other of Object.values(z._clients)){
      if(!other?.character||other.isLoading)continue;
      const p=other.character.state.position,q=obj.state.position;
      if(other!==c&&Math.hypot(p[0]-q[0],p[1]-q[1],p[2]-q[2])>z.proximityItemsDistance+2)continue;
      z.sendData(other,'ClientUpdate.ProximateItems',z.getProximityItems(other));
    }
  }
  function erase(obj){
    const id=obj.characterId;
    if(obj.item.itemDefinitionId===I.FUEL_BIOFUEL||obj.item.itemDefinitionId===I.FUEL_ETHANOL)
      z.deleteEntity(id,z._explosives);
    z.deleteEntity(id,z._spawnedItems);
    if(obj.spawnerId>=0)delete z.worldObjectManager.spawnedLootObjects[obj.spawnerId];
  }
  function plan(u,item,guid,requested,slot){
    const id=item.itemDefinitionId,def=z.getItemDefinition(id);
    const all=auto(guid);
    if(!def||!Number.isSafeInteger(requested)||requested<=0||requested>item.stackCount)return [];
    if(all&&requested===item.stackCount&&item.stackCount===1&&u.getAvailableLoadoutSlot(z,id))
      return [{equip:true,n:1}];
    const max=def.MAX_STACK_SIZE||1;
    let left=requested;
    const steps=[];
    for(const bag of all?u.getSortedContainers():[u.getContainerFromGuid(guid)]){
      if(!bag?.canAcceptItems||!bag.isMutable||bag.loadoutItemOwnerGuid!==u.characterId)continue;
      if(bag.acceptedItems.length&&!bag.acceptedItems.includes(id))continue;
      let allowed=left;
      if(bag.getMaxBulk(z)&&def.BULK>0)allowed=Math.min(allowed,Math.floor(bag.getAvailableBulk(z)/def.BULK));
      if(allowed<=0)continue;
      const rows=z.inventorySlots.layout(bag);
      const slots=bag.getMaxSlots(z)||Infinity;
      if(!item.weapon&&max>1){
        for(const other of rows){
          if(other.itemDefinitionId!==id||other.currentDurability!==item.currentDurability||
             other.weapon||other.stackCount>=max)continue;
          const n=Math.min(allowed,max-other.stackCount);
          steps.push({bag,other,n});left-=n;allowed-=n;
          if(!allowed)break;
        }
      }
      for(let k=rows.length;k<slots&&allowed>0;k++){
        const n=Math.min(allowed,max);
        const target=!all&&k===rows.length&&Number.isInteger(slot)&&slot>=1&&slot<=slots?slot:undefined;
        steps.push({bag,n,target});allowed-=n;left-=n;
      }
      if(!left)break;
    }
    return steps;
  }
  function take(obj,c,guid,count,slot){
    if(!reachable(c,obj,.2))return false;
    const u=c.character,item=obj.item,id=item.itemDefinitionId;
    if(!Number.isSafeInteger(item.stackCount)||item.stackCount<1||z.isAccountItem(id))return false;
    const requested=count===0||count===undefined?item.stackCount:count;
    const steps=plan(u,item,guid,requested,slot);
    const total=steps.reduce((sum,s)=>sum+s.n,0);
    if(!total){refresh(obj,c);return false;}
    const full=total===item.stackCount;
    for(const step of steps){
      if(step.other)continue;
      if(full&&steps.length===1)step.item=item;
      else {
        if(item.weapon)return false;
        const part=z.generateItem(id,step.n);
        if(!part||part.stackCount!==step.n)return false;
        part.currentDurability=item.currentDurability;step.item=part;
      }
    }
    z.sendCompositeEffectToAllWithSpawnedEntity(z._spawnedItems,obj,z.getItemDefinition(id)?.PICKUP_EFFECT??Effects.SFX_Item_PickUp_Generic);
    if(full)erase(obj);else item.stackCount-=total;
    for(const step of steps){
      if(step.equip)u.lootItem(z,step.item);
      else if(step.other){
        step.other.stackCount+=step.n;
        z.updateContainerItem(u,step.other,step.bag);
      }else{
        if(step.target)z.inventorySlots.reserve(step.item,step.target);
        z.addContainerItem(u,step.item,step.bag,true);
      }
    }
    if(auto(guid))z.startInteractionTimer(c,0,0,9);
    refresh(obj,c);
    if(full&&obj.spawnerId>=0)z.lootCrateWithChance(c,5);
    return true;
  }
  z.pickup={take,reachable,erase,refresh};
  z.pickupItem=(c,id)=>take(z._spawnedItems[id],c);
  const p=ItemObject.prototype;
  if(!p[installed]){
    const stock=p.takeItem,select=p.OnPlayerSelect;
    p.takeItem=function(server,c,...args){
      return server.pickup?server.pickup.take(this,c,...args):stock.call(this,server,c,...args);
    };
    p.OnPlayerSelect=function(server,c,...args){
      return server.pickup?server.pickup.take(this,c):select.call(this,server,c,...args);
    };
    p[installed]=true;
  }
}
module.exports={install};
