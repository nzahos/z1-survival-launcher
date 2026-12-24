'use strict';
// July 2016 survival balance announcement. All server health is in
// hundredths of one point. These values are unarmored body hits.
const installed=Symbol('survival combat');
const {runtime}=require('./world.cjs');
const abilities=require('node:path').join(runtime,'data/2016/dataSources/AbilityEx.json');
const reaches=new Map(require(abilities).filter(row=>row.DISTANCE_MAX>0&&row.DISTANCE_MAX<=4)
  .map(row=>[row.ID,row.DISTANCE_MAX]));
function install(z,local){
  const {Items:I,WeaponDefinitionIds:W,Effects:E,ResourceIds:R,VehicleIds:V}=local('models/enums');
  const {Character2016:Player}=local('entities/character');
  const {Vehicle2016:Vehicle}=local('entities/vehicle');
  const {Npc}=local('entities/npc');
  const melee=new Map([[I.WEAPON_FISTS,900],[I.WEAPON_COMBATKNIFE,2100],[I.WEAPON_TOXIC_COMBATKNIFE,2100],
    [I.WEAPON_MACHETE01,2500],[I.WEAPON_HISREGARD_MACHETE,2500],[3039,2500],[I.WEAPON_AXE_WOOD,3400]]);
  const experimental=new Set([I.WEAPON_BLAZE,I.WEAPON_FROSTBITE,I.WEAPON_PURGE,I.WEAPON_REAPER,I.WEAPON_NAGAFENS_RAGE]);
  const base=z.getItemBaseDurability.bind(z),generate=z.generateItem.bind(z),bullet=z.getProjectileDamage.bind(z);
  if(experimental.size!==5||experimental.has(undefined)||melee.has(undefined))throw Error('Unexpected survival weapon identifiers');
  // Higher prototype endurance is indicated by the client, without an
  // exact number. Existing stacks keep their saved condition.
  z.getItemBaseDurability=id=>id===I.WEAPON_WRENCH?2500:experimental.has(id)?3000:base(id);
  z.generateItem=(id,...args)=>{
    const item=generate(id,...args);
    if(item&&(id===I.WEAPON_WRENCH||experimental.has(id)))item.currentDurability=z.getItemBaseDurability(id);
    return item;
  };
  z.getProjectileDamage=(id,...args)=>{
    const type=z.getItemDefinition(id)?.PARAM1;
    if(type===W.WEAPON_R380)return 1700;
    if(type===W.WEAPON_PURGE)return bullet(I.WEAPON_M9,...args);
    if(type===1424)return bullet(I.WEAPON_AK47,...args);
    return bullet(id,...args);
  };
  function swing(info){
    // The player receiver halves ordinary inbound damage. Only adjust
    // survivor melee. An NPC also uses a machete ID for claw damage.
    const base=melee.get(info.weapon);
    if(!base||!z._characters[info.entity]||!info.damage||info.damage<0)return info;
    const head=['HEAD','GLASSES','NECK'].includes(info.hitReport?.hitLocation);
    return {...info,damage:2*base*(head?2:1)};
  }
  const reach=id=>reaches.get(z.getItemDefinition(id)?.ACTIVATABLE_ABILITY_ID)??2;
  // Positions track the feet at the centre of each actor. Allow an extra
  // 35 cm to reach the near side of a body, then recheck for closed doors.
  function within(c,entity,weapon,allowance=.35){
    const a=c.character.state.position,b=entity.state.position;
    return Math.hypot(a[0]-b[0],a[1]-b[1],a[2]-b[2])<=reach(weapon.itemDefinitionId)+allowance;
  }
  const manager=z.abilitiesManager,hit=manager.handleMeleeHit.bind(manager);
  manager.handleMeleeHit=(server,c,entity,weapon)=>{
    if(entity instanceof Player||entity instanceof Npc){
      if(!c.character.isAlive||c.isLoading||!weapon||!within(c,entity,weapon)||
         !z.senses.clear(c.character.state.position,entity.state.position)){
        c.character.abilityInitTime=0;
        return;
      }
    }
    return hit(server,c,entity,weapon);
  };
  function repair(car,c,weapon,info){
    if(!within(c,car,weapon,1.75)||z.senses.walls.blocked(c.character.state.position,car.state.position,1.25))return;
    if(!car.isMountable||car.isInvulnerable||car.isDestroyed||!c.character.isAlive||c.isLoading)return;
    const deficit=100000-car._resources[R.CONDITION];
    if(deficit<=0||weapon.currentDurability<=0)return;
    car.damage(z,{...info,damage:-Math.min(2000,deficit)});
    z.damageItem(c.character,weapon,100);
  }
  const frozen=new WeakMap(),chill=new WeakMap(),effects=new WeakMap();
  function thaw(c,notify=true){
    const prior=frozen.get(c);
    if(!prior)return;
    frozen.delete(c);clearTimeout(prior.timer);
    if(notify&&c.character===prior.target)z.divideMovementModifier(c,.5);
  }
  function frost(c){
    const target=c.character;
    if(!target.isAlive||target.isGodMode()||target.isRespawning||c.isLoading)return;
    const prior=frozen.get(c);
    if(prior&&prior.target===target)prior.timer.refresh();
    else{
      thaw(c,false);
      z.multiplyMovementModifier(c,.5);
      const timer=setTimeout(()=>thaw(c),5000);timer.unref();
      frozen.set(c,{timer,target});
    }
    z.applyCharacterEffect(target,E.PFX_Seasonal_Holiday_Snow_skel,0,5000);
  }
  function clear(c,notify){
    if(!c?.character)return;
    thaw(c,notify);
    const active=c.character._characterEffects;
    delete active[E.PFX_Seasonal_Holiday_Snow_skel];
    delete active[E.PFX_Fire_Person_loop];
  }
  z.hookManager.hook('OnPlayerDisconnected',c=>clear(c,false));
  for(const name of ['OnPlayerDied','OnPlayerRespawned'])z.hookManager.hook(name,c=>clear(c,true));
  const clearMotion=z.clearMovementModifiers.bind(z);
  z.clearMovementModifiers=c=>{thaw(c);return clearMotion(c);};
  function live(npc){return npc.isAlive&&z._npcs[npc.characterId]===npc;}
  function speed(npc,n){
    const state=chill.get(npc);
    if(!state)return n;
    state.speed=n;return n*.5;
  }
  function slow(npc){
    const current=chill.get(npc);
    if(current){current.timer.refresh();return;}
    const state={speed:npc.navAgent?.maxSpeed};
    chill.set(npc,state);
    if(Number.isFinite(state.speed))npc.setSpeed(state.speed);
    state.timer=setTimeout(()=>{
      chill.delete(npc);if(live(npc)&&Number.isFinite(state.speed))npc.setSpeed(state.speed);
    },5000);
    state.timer.unref();
  }
  function periodic(npc,info,each,ticks){
    let all=effects.get(npc);
    if(!all){all=new Map();effects.set(npc,all);}
    const prior=all.get(info.weapon);
    if(prior){prior.ticks=ticks;prior.source=info.entity;return;}
    const state={source:info.entity,ticks};
    all.set(info.weapon,state);
    const timer=setInterval(()=>{
      if(live(npc))npc.damage(z,{entity:state.source,weapon:info.weapon,damage:each,causeBleed:false});
      if(!live(npc)||--state.ticks===0){clearInterval(timer);all.delete(info.weapon);}
    },1000);
    timer.unref();
  }
  function special(npc,info){
    if(!live(npc)||!(info.damage>0)||!z._characters[info.entity])return;
    // Refresh one timer for each effect instead of stacking callbacks
    // for repeated shots. Purge only works against infected targets.
    if(info.weapon===I.WEAPON_FROSTBITE)slow(npc);
    if(info.weapon===I.WEAPON_BLAZE)periodic(npc,info,400,10);
    if(info.weapon===I.WEAPON_PURGE&&z.ground.isZombie(npc))periodic(npc,info,300,5);
  }
  function exposed(c){
    const car=z._vehicles[c.vehicle?.mountedVehicle];
    if(!car)return false;
    const seat=car.getCharacterSeat(c.character.characterId);
    if(seat<0)return false;
    return car.vehicleId===V.ATV||car.vehicleId===V.PICKUP&&seat>=2;
  }
  z.survivalCombat={exposed,reach,swing,repair,speed,special,frost};
  if(Player.prototype[installed])return;
  Player.prototype[installed]=true;
  const body=Player.prototype.OnMeleeHit;
  Player.prototype.OnMeleeHit=function(server,info){
    const health=this.getHealth();
    const result=body.call(this,server,server.survivalCombat?.swing(info)??info);
    server.vitals?.wounded(this,info,health);
    return result;
  };
  const effect=Player.prototype.applySpecialWeaponEffect;
  Player.prototype.applySpecialWeaponEffect=function(server,c,id){
    if(!this.isAlive||this.isGodMode()||this.isRespawning)return;
    if(id===W.WEAPON_FROSTBITE&&server.survivalCombat)return server.survivalCombat.frost(c);
    return effect.call(this,server,c,id);
  };
  const swingAtCar=Vehicle.prototype.OnMeleeHit;
  Vehicle.prototype.OnMeleeHit=function(server,info){
    const client=server.getClientByCharId(info.entity),weapon=client?.character.getEquippedWeapon();
    if(server.survivalCombat&&weapon?.itemDefinitionId===I.WEAPON_WRENCH)
      return server.survivalCombat.repair(this,client,weapon,info);
    // PvE protects cars from player hits. A claw attack from an NPC
    // still strikes the car if the targeted occupant is in the cab.
    if(server.isPvE&&server._npcs[info.entity]&&info.damage>0)
      return this.damage(server,{...info,damage:info.damage*2});
    return swingAtCar.call(this,server,info);
  };
  const set=Npc.prototype.setSpeed,shot=Npc.prototype.OnProjectileHit;
  Npc.prototype.setSpeed=function(speed){
    return set.call(this,this.server?.survivalCombat?.speed(this,speed)??speed);
  };
  Npc.prototype.OnProjectileHit=function(server,info){
    const hp=this.health;
    const result=shot.call(this,server,info);
    if(this.health<hp&&this.isAlive)server.survivalCombat?.special(this,info);
    return result;
  };
}
module.exports={install};
