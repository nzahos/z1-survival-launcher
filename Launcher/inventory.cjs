'use strict';
// Inside one bag, slots are one-based and independent of item GUID insertion
// order. Movement between different containers still belongs to the normal
// server transfer path, with its weight, ownership and access checks.
function install(zone,local) {
  const classes=local?.('models/enums')?.ItemClasses;
  // Only detachable firearm ammunition can be recovered. Grenades, torches
  // and ordinary tools also carry a Weapon object in this protocol.
  const firearms=new Set(classes?[classes.WEAPONS_LONG,classes.WEAPONS_PISTOL]:[]);
  function magazine(item){
    const w=item.weapon,id=item.itemDefinitionId;
    if(!w||!firearms.has(zone.getItemDefinition(id)?.ITEM_CLASS)||w.ammoCount===0)return;
    if(item.stackCount!==1||!Number.isSafeInteger(w.ammoCount)||w.ammoCount<1||
       w.ammoCount>zone.getWeaponMaxAmmo(id)||w.reloadTimer)return false;
    const ammo=zone.getWeaponAmmoId(id,w.currentFiregroupIndex,w.currentFiremodeIndex);
    if(!ammo||ammo===id||!zone.getItemDefinition(ammo)||zone.isAccountItem(ammo))return false;
    return [ammo,w.ammoCount];
  }
  // Most 0.50 callers branch on the result synchronously. Returning a
  // Promise for ordinary bag removals made a failed lookup truthy. Only
  // account items actually use asynchronous storage. Leave that path alone.
  const upstream=zone.removeInventoryItem?.bind(zone);
  if(upstream)zone.removeInventoryItem=function(owner,item,count=1,update=true){
    if(!item||!owner||!Number.isSafeInteger(count)||count<1)return false;
    if(zone.isAccountItem(item.itemDefinitionId))return upstream(owner,item,count,update);
    if(!item.itemGuid)return false;
    const equipped=owner._loadout?.[item.slotId];
    if(equipped?.itemGuid===item.itemGuid&&equipped.itemDefinitionId===item.itemDefinitionId){
      if(equipped.stackCount!==count)return false;
      return zone.removeLoadoutItem(owner,item.slotId,update);
    }
    const bag=owner.getItemContainer?.(item.itemGuid);
    const current=bag?.items?.[item.itemGuid];
    if(!current||current.itemDefinitionId!==item.itemDefinitionId||count>current.stackCount)return false;
    return zone.removeContainerItem(owner,current,bag,count);
  };
  const reserved=new WeakMap();
  function layout(bag){
    const values=Object.values(bag.items),used=new Set(),unplaced=[];
    const ceiling=Math.max(values.length,bag.getMaxSlots(zone)||values.length);
    // Old save rows sometimes have zero or duplicate indices. Leave every
    // unambiguous position alone and fill only the missing ones.
    for(const item of values) {
      if(!Number.isSafeInteger(item.slotId)||item.slotId<1||item.slotId>ceiling||used.has(item.slotId))unplaced.push(item);
      else used.add(item.slotId);
    }
    let next=1;
    for(const item of unplaced){
      while(used.has(next))next++;
      item.slotId=next;used.add(next++);
    }
    return values.sort((a,b)=>a.slotId-b.slotId);
  }
  function slot(bag,item){
    const rows=layout(bag),suggested=reserved.get(item);
    reserved.delete(item);
    if(suggested&&!rows.some(v=>v.slotId===suggested))return suggested;
    if(bag.items[item.itemGuid]===item)return item.slotId;
    let next=1;
    for(const v of rows){if(v.slotId>next)break;next++;}
    return next;
  }
  function move(client,owner,bag,item,target,n){
    const refresh=()=>zone.updateContainer(owner,bag);
    if(owner!==client.character&&(client.character.mountedContainer!==owner||owner.mountedCharacter!==client.character.characterId))return;
    if(!bag.isMutable||!bag.canAcceptItems||!item||bag.items[item.itemGuid]!==item||
       (bag.acceptedItems.length&&!bag.acceptedItems.includes(item.itemDefinitionId)))return refresh();
    const rows=layout(bag),max=bag.getMaxSlots(zone);
    const count=n===0||n===undefined?item.stackCount:n;
    if(!Number.isSafeInteger(count)||count<=0||count>item.stackCount||!Number.isSafeInteger(target)||
       target<1||target>max||target===item.slotId)return refresh();
    const other=rows.find(v=>v.slotId===target);
    const stack=zone.getItemDefinition(item.itemDefinitionId)?.MAX_STACK_SIZE||1;
    const from=item.slotId;
    if(other&&stack>1&&other.itemDefinitionId===item.itemDefinitionId&&!item.weapon&&!other.weapon&&
       other.currentDurability===item.currentDurability){
      const amount=Math.min(count,stack-other.stackCount);
      if(amount<=0)return refresh();
      if(!zone.removeContainerItem(owner,item,bag,amount))return refresh();
      other.stackCount+=amount;
      return zone.updateContainerItem(owner,other,bag);
    }
    if(count<item.stackCount){
      if(other||item.weapon||stack<2||count>stack||rows.length>=max)return refresh();
      const part=zone.generateItem(item.itemDefinitionId,count);
      if(!part||part.weapon||bag.items[part.itemGuid]||part.stackCount!==count)return refresh();
      part.currentDurability=item.currentDurability;
      reserved.set(part,target);
      item.stackCount-=count;
      zone.addContainerItem(owner,part,bag,false);
      return zone.updateContainerItem(owner,item,bag);
    }
    item.slotId=target;
    if(other)other.slotId=from;
    zone.updateContainerItem(owner,item,bag);
    if(other)zone.updateContainerItem(owner,other,bag);
  }
  zone.inventorySlots={magazine,layout,slot,move,reserve:(item,target)=>reserved.set(item,target)};
}
module.exports={install};
