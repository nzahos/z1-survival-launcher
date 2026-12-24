'use strict';
// Banshee screams refresh a single six-second effect. The gameplay timer
// must exist before any optional HUD or screen-effect packet is composed.
function install(zone,local){
  const {MovementModifiers,ResourceIndicators}=local('models/enums');
  const key='BANSHEE_CALL',hud=ResourceIndicators.BANSHEE_CALL,slow=MovementModifiers.SCREAM;
  installCough(zone);
  installStatus(zone,local('models/enums').ResourceIds);
  const apply=zone.applyMovementModifier.bind(zone);
  const active=new WeakMap();
  function clear(client,send=true) {
    const a=active.get(client);if(!a)return;
    active.delete(client);
    clearTimeout(a.timer);
    if(a.char.timeouts[key]===a.timer)delete a.char.timeouts[key];
    delete a.char.hudIndicators[hud];
    if(!send||client.character!==a.char)return;
    zone.divideMovementModifier(client,slow);
    if(a.fx)zone.removeScreenEffect(client,a.fx);
    if(a.hadHud)zone.sendHudIndicators(client);
  }
  function applyScream(client){
    const char=client?.character;
    if(!char?.isAlive||!char.initialized||client.isLoading)return;
    let a=active.get(client);
    if(a&&a.char!==char){clear(client,false);a=null;}
    if(!a){
      a={char};active.set(client,a);
      a.timer=setTimeout(()=>{if(active.get(client)===a)clear(client);},6000);
      char.timeouts[key]=a.timer;
      zone.multiplyMovementModifier(client,slow);
    }else a.timer.refresh();
    const indicator=zone._hudIndicators[hud],effect=zone._screenEffects[key];
    if(effect?.effectId){
      a.fx=effect;
      zone.addScreenEffect(client,effect);
    }
    if(indicator?.typeName===hud){
      a.hadHud=true;zone.setHudIndicator(client,indicator,6000);
    }else delete char.hudIndicators[hud];
  }
  zone.applyMovementModifier=(c,mod)=>mod===slow?applyScream(c):apply(c,mod);
  const all=zone.clearMovementModifiers.bind(zone);
  zone.clearMovementModifiers=c=>{clear(c);return all(c);};
  for(const name of ['OnPlayerDied','OnPlayerRespawned'])zone.hookManager.hook(name,c=>{clear(c);});
  zone.hookManager.hook('OnPlayerDisconnected',c=>{clear(c,false);});
}

// The stock projectile checks distance, PvE and the face slot before damage.
// Use its damage event so two overlapping clouds share one recoverable lock.
function installCough(zone){
  const blocked=new WeakMap();
  const publish=(c,u)=>{
    zone.updateCharacterState(c,u.characterId,{...u.characterStates},false);
    zone.updateCharacterState(c,u.characterId,{...u.characterStates},true);
  };
  function release(c,notify=true){
    const state=blocked.get(c);
    if(!state)return;
    blocked.delete(c);
    clearTimeout(state.timer);
    const {u,previous}=state;
    if(previous===undefined)delete u.characterStates.weaponFireBlocked;
    else u.characterStates.weaponFireBlocked=previous;
    if(notify&&u===c.character)publish(c,u);
  }
  zone.hookManager.hook('OnPlayerDamage',(c,hit)=>{
    if(hit?.entity!=='Server.GasGrenade'||!(hit.damage>=1)||zone.isPvE||c?.isLoading)return;
    const u=c?.character;
    if(!u?.isAlive||u.isRespawning||u.isGodMode()||zone.checkRespirator(u))return;
    const prior=blocked.get(c);
    if(prior?.u===u){prior.timer.refresh();return;}
    if(prior)release(c,false);
    const state={u,previous:u.characterStates.weaponFireBlocked};
    blocked.set(c,state);
    state.timer=setTimeout(()=>{if(blocked.get(c)===state)release(c);},1200);
    u.characterStates.weaponFireBlocked=true;
    publish(c,u);
  });
  for(const name of ['OnPlayerDied','OnPlayerRespawned'])zone.hookManager.hook(name,c=>{release(c);});
  zone.hookManager.hook('OnPlayerDisconnected',c=>{release(c,false);});
  const fire=zone.handleWeaponFire.bind(zone);
  zone.handleWeaponFire=(c,...args)=>{
    if(blocked.get(c)?.u===c.character)return;
    return fire(c,...args);
  };
}

// Remember the same named stages the stock resource and reset code consults.
// Leave the optional gameplay setting off unless the world owner enables it.
function installStatus(zone,R){
  const stages=['HALF_ZOMBIE','FULL_ZOMBIE'];
  const add=zone.addScreenEffect.bind(zone),remove=zone.removeScreenEffect.bind(zone);
  zone.addScreenEffect=(c,effect)=>{
    if(zone.infectionEnabled&&effect&&stages.includes(effect.typeName)&&effect===zone._screenEffects[effect.typeName]){
      const current=c.character.screenEffects;
      if(current.includes(effect.typeName))return;
      current.push(effect.typeName);
    }
    return add(c,effect);
  };
  zone.removeScreenEffect=(c,effect)=>{
    if(effect&&stages.includes(effect.typeName)&&effect===zone._screenEffects[effect.typeName]){
      const current=c.character.screenEffects;
      const index=current.indexOf(effect.typeName);
      if(index!==-1)current.splice(index,1);
    }
    return remove(c,effect);
  };
  zone.syncCondition=c=>{
    if(!c.character.isAlive||c.isLoading)return;
    const value=zone.infectionEnabled?c.character._resources[R.VIRUS]:0;
    const current=value>=7500?stages[1]:value>=2500?stages[0]:null;
    for(const name of stages){
      const effect=zone._screenEffects[name];
      if(!effect)continue;
      if(name===current)zone.addScreenEffect(c,effect);
      else if(c.character.screenEffects.includes(name))zone.removeScreenEffect(c,effect);
    }
  };
  zone.hookManager.hook('OnClientFinishedLoading',c=>{if(zone.infectionEnabled)zone.syncCondition(c);});
}
module.exports={install};
