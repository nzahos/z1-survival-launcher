'use strict';
// Resolve a harvest once, after a successful HUD timer. Recheck both
// identities and all inputs. A corpse may despawn, lose a race or be left
// behind while the client is still playing the harvesting animation.
const wrapped=Symbol('survival harvest');
function install(zone,local){
  const {Items:I,ModelIds:M,ResourceIds:R,StringIds:S}=local('models/enums');
  const {Npc}=local('entities/npc'),{Lootbag}=local('entities/lootbag');
  const pending=new WeakMap(),taken=new WeakSet();
  const body=obj=>obj instanceof Lootbag&&obj.actorModelId===M.LOOT_BAG_BLOODY;
  function canReach(obj,c){
    const u=c?.character;
    if(!u||zone._clients[c.sessionId]!==c||c.isLoading||!u.isAlive||!u.isReady||u.isSpectator||c.vehicle?.mountedVehicle)return false;
    if(body(obj)?zone._lootbags[obj.characterId]!==obj:zone._npcs[obj.characterId]!==obj||obj.isAlive)return false;
    const a=u.state.position,b=obj.state.position;
    return Math.hypot(a[0]-b[0],a[1]-b[1],a[2]-b[2])<=Math.min(4,obj.interactionDistance||3);
  }
  function choose(obj,c){
    if(taken.has(obj)||!canReach(obj,c))return;
    const u=c.character;
    // A survivor's bloody loot bag remains searchable after feeding. Do not
    // confuse it with a random walker bag, a vehicle or an airdrop.
    if(zone.medicine.severe(u)&&(u._resources[R.HUNGER]<9000||u._resources[R.HYDRATION]<9000))
      return {type:'feed'};
    if(body(obj))return;
    const knife=u.getItemById(I.SKINNING_KNIFE);
    if(!knife||knife.currentDurability<=0)return;
    if(zone.ground.isZombie(obj)){
      const needle=u.getItemById(I.SYRINGE_EMPTY),vial=u.getItemById(I.VIAL_EMPTY);
      if(needle)return {type:'draw',knife,tool:needle,output:I.SYRINGE_INFECTED_BLOOD};
      if(vial)
        return {type:'draw',knife,tool:vial,output:obj.actorModelId===M.ZOMBIE_SCREAMER?I.VIAL_H1Z1_B_INFECTED_BLOOD:2505};
    }
    return {type:'cut',tool:knife};
  }
  function interact(obj,c,preview){
    const action=choose(obj,c);
    if(!action)return false;
    const id=action.type==='draw'?S.EXTRACT_BLOOD:S.HARVEST;
    if(preview){
      zone.sendData(c,'Command.InteractionString',{guid:obj.characterId,stringId:id});
      return true;
    }
    const locked=pending.get(obj);
    if(locked&&locked.until>Date.now()&&locked.owner.hudTimer===locked.timer)return true;
    const reservation={until:Date.now()+5300,owner:c};
    pending.set(obj,reservation);
    zone.utilizeHudTimer(c,obj.nameId||id,5000,0,()=>{
      if(pending.get(obj)!==reservation)return;
      pending.delete(obj);
      const check=choose(obj,c),u=c.character;
      if(!check||action.knife!==check.knife||action.tool!==check.tool||action.type!==check.type||check.output!==action.output)return;
      taken.add(obj);
      if(action.type==='feed'){
        if(!zone.medicine.feed(c,!body(obj)&&zone.ground.isZombie(obj))){taken.delete(obj);return;}
        zone.sendChatText(c,'You fed on the remains.');
      }else if(action.type==='draw'){
        const reward=zone.generateItem(action.output);
        if(!reward||!zone.removeInventoryItem(u,action.tool,1)){taken.delete(obj);return;}
        u.lootContainerItem(zone,reward);
        zone.damageItem(u,action.knife,200);
      }else{
        obj.onHarvest(zone,c);
        zone.damageItem(u,action.tool,200);
      }
      if(!body(obj))zone.deleteEntity(obj.characterId,zone._npcs);
    });
    reservation.timer=c.hudTimer;
    return true;
  }
  zone.harvest={choose,interact};
  for(const type of [Npc,Lootbag]){
    const p=type.prototype;
    if(p[wrapped])continue;
    for(const [key,preview] of [['OnInteractionString',true],['OnPlayerSelect',false]]){
      const stock=p[key];
      p[key]=function(z,c,...args){
        if(z.harvest){
          if(type===Npc)return z.harvest.interact(this,c,preview);
          if(this.actorModelId===M.LOOT_BAG_BLOODY&&z.harvest.interact(this,c,preview))return;
        }
        return stock.call(this,z,c,...args);
      };
    }
    p[wrapped]=true;
  }
}
module.exports={install};
