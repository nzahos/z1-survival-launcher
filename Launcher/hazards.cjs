'use strict';
// The native client can report both a passenger and its vehicle in the
// same volume. Resolve one set of targets before consuming an area trap.
function install(z,local){
  const {Items:I,ConstructionPermissionIds:P}=local('models/enums');
  const life=new WeakMap();
  const advance=c=>life.set(c,(life.get(c)||0)+1);
  for(const event of ['OnPlayerDied','OnPlayerRespawned','OnPlayerDisconnected'])
    z.hookManager.hook(event,c=>{if(c)advance(c);});
  const distance=(a,b)=>Math.hypot(a[0]-b[0],a[1]-b[1],a[2]-b[2]);
  const sameLife=(c,k)=>z._clients[c.sessionId]===c&&life.get(c)===k&&c.character.isAlive;
  const blast=new Set([I.TRAP_FLASH,I.TRAP_FIRE,I.TRAP_SHOCK,I.TRAP_GAS]);
  function broken(obj,info){
    if(!blast.has(obj.itemDefinitionId)||!z.explosiveManager.trapEntities.has(obj))return obj.destroy();
    return area(obj,info);
  }
  function area(obj,brokenBy){
    if(obj.isTriggered||z._traps[obj.characterId]!==obj||!z.explosiveManager.trapEntities.has(obj))return;
    const pos=obj.state.position,targets=new Set();
    const selected=c=>{
      if(c&&!c.isLoading&&c.character.isAlive&&!c.character.isSpectator)targets.add(c.character.characterId);
    };
    const radius=obj.itemDefinitionId===I.TRAP_FLASH||obj.itemDefinitionId===I.TRAP_FIRE?5:1;
    let trigger=!!brokenBy;
    for(const c of Object.values(z._clients)){
      const d=distance(c.character.state.position,pos);
      if(d<radius)selected(c);
      if(d<1&&targets.has(c.character.characterId))trigger=true;
    }
    for(const car of z.getVehiclesInRange(pos,2))if(distance(car.state.position,pos)<2){
      for(const id of car.getPassengerList()){
        selected(z.getClientByCharId(id));if(targets.has(id))trigger=true;
      }
    }
    if(!trigger)return;
    if(brokenBy&&obj.itemDefinitionId===I.TRAP_GAS&&!targets.size)selected(z.getClientByCharId(brokenBy.entity));
    if(!targets.size)return brokenBy?obj.destroy():undefined;
    for(const id of targets){
      obj.detonateTrap(z,{entity:id,damage:0});obj.isTriggered=true;
      if(obj.itemDefinitionId===I.TRAP_GAS)break; // one cloud already searches all characters
    }
    obj.destroy();
  }
  function protectedOnBase(c){
    const parent=z.constructionManager.getFreeplaceParentCharacterId(z,c.character.state.position);
    if(!parent)return false;
    const obj=z._constructionFoundations[parent]??z._constructionSimple[parent];
    if(!obj)return false;
    const foundation=obj.getParentFoundation?.(z)??obj;
    return !!foundation.getHasPermission?.(z,c.character.characterId,P.VISIT);
  }
  // Keep world collisions, falls, explosions and ordinary vehicle damage.
  const handlers=z._packetHandlers,collision=handlers.CollisionDamage.bind(handlers);
  handlers.CollisionDamage=(server,c,packet)=>{
    const data=packet.data;
    if(data.characterId===c.character.characterId&&data.causeOfDamage===1&&
       z._vehicles[data.objectCharacterId]&&protectedOnBase(c))
      packet={...packet,data:{...data,damage:0}};
    return collision(server,c,packet);
  };
  // Keep the remaining time of an overlapping square. The same book
  // governs the native map, a respawn request and an automatic re-entry.
  function locks(c,now=Date.now()){
    const prior=c.character.spawnGridData??[];
    return z._spawnGrid.map((_,i)=>Number.isSafeInteger(prior[i])&&prior[i]>now&&prior[i]<=now+86400000?prior[i]:0);
  }
  function print(c,now=Date.now()){
    z.sendData(c,'ClientUpdate.UpdateLockoutTimes',{bool:true,
      unk:locks(c,now).map(t=>({unk:t?Math.ceil((t-now)/1000):0}))});
  }
  function mark(c){
    const now=Date.now(),until=locks(c,now),pos=c.character.state.position;
    const min=z.survivalRules?.respawnMinutes??5;
    const center=z._spawnGrid.find(t=>Math.abs(pos[0]-t.position[0])<=t.width/2&&Math.abs(pos[2]-t.position[2])<=t.height/2);
    if(center&&min>0)for(const [i,cell] of z._spawnGrid.entries()){
      if(Math.abs(cell.position[0]-center.position[0])<=center.width+.1&&
         Math.abs(cell.position[2]-center.position[2])<=center.height+.1&&!until[i])until[i]=now+min*60000;
    }
    c.character.spawnGridData=until;
  }
  function automatic(c){
    const until=locks(c);
    const choices=z._spawnGrid.filter((v,i)=>!until[i]&&v.spawnPoints.length);
    // Only a completely locked map can reach this fallback.
    return choices.length?choices[Math.floor(Math.random()*choices.length)]:z._spawnGrid[until.indexOf(Math.min(...until))];
  }
  const respawn=handlers.CharacterRespawn.bind(handlers);
  handlers.CharacterRespawn=(server,c,packet)=>{
    if(!z.isSurvival())return respawn(server,c,packet);
    if(!c.character.isRespawning)return;
    const pos=packet.data?.gridPosition;
    const index=pos?z._spawnGrid.findIndex(v=>Math.hypot(v.position[0]-pos[0],v.position[2]-pos[2])<=50):-1;
    if(index<0||locks(c)[index]){print(c);return;}
    return respawn(server,c,packet);
  };
  z.hazards={area,broken,sameLife,life,protectedOnBase,mark,automatic,locks};
}
function patches(edit,once){
  edit('entities/projectileentity.js','d00e7abf2d34005a530f14cdb330e368d92bea345314481d4122c42087daf0ec',src=>{
    // July 2016 M47 update. Count actual one-second ticks after detonation,
    // independently of the fuse or the generic projectile timeout.
    const gas='if (this.itemDefinitionId == enums_1.Items.GRENADE_GAS) {';
    src=once(src,'clearTimeout(this.triggerTimeout);',
      'if(this.itemDefinitionId===enums_1.Items.GRENADE_GAS && (this.triggered||server._throwableProjectiles[this.characterId]!==this))return; clearTimeout(this.triggerTimeout);');
    src=once(src,gas,gas+' clearTimeout(this.destroyTimeout); let ticks=0; this.destroyTimeout=setTimeout(()=>this.destroy(server),server.isPvE?20000:25500);');
    const timer='this.gasDamageInterval = setInterval(() => {';
    src=once(src,timer,timer+' if(server._throwableProjectiles[this.characterId]!==this)return this.destroy(server); ticks++; if(server.isPvE){if(ticks>=20)this.destroy(server);return;}');
    src=once(src,'entity: "Server.GasGrenade",\n                            damage: 500','entity: "Server.GasGrenade",\n                            damage: 300');
    src=once(src,'}, 1000);','if(ticks>=20)this.destroy(server); }, 1000);');
    return once(src,'clearInterval(this.gasDamageInterval);',
      'clearTimeout(this.triggerTimeout); clearTimeout(this.destroyTimeout); clearInterval(this.gasDamageInterval); this.gasDamageInterval=undefined;');
  });
  edit('entities/trapentity.js','93b1e785a61eccd185f96f3f1c681b7eef56279258dd61f8ad418517929d58df',src=>{
    const delay='await new Promise((resolve) => setTimeout(resolve, 10000));';
    src=once(src,delay,delay+' if(this.server._traps[this.characterId]!==this) return;');
    const area='triggerAreaTrap(server) {';
    src=once(src,area,area+' if(server.hazards) return server.hazards.area(this);');
    const broken='if (this.destroy())\n            this.detonateTrap(server, damageInfo);';
    src=once(src,broken,'if(server.hazards) return server.hazards.broken(this,damageInfo); '+broken);
    const tick='const timerId = setInterval(() => {';
    src=once(src,tick,'const life=server.hazards?.life.get(client); '+tick+
      ' if(server.hazards&&!server.hazards.sameLife(client,life)){ clearInterval(timerId);return; }');
    return src;
  });
  edit('managers/constructionmanager.js','6e9a5e0991d16447e9ba152f9df5c85369f5e4a64f634a67af7f62e92f0223eb',src=>{
    const up='client.startLoc = foundationY + yOffset;';
    src=once(src,up,up+' client.character.state.position[1]=client.startLoc;');
    const dest='const newPos = (0, utils_1.movePoint)(client.character.state.position, currentAngle, 2.5);';
    src=once(src,dest,`let newPos = (0, utils_1.movePoint)(client.character.state.position, currentAngle, 2.5);
        for(let step=3;step<=40&&(foundation.isInside(newPos)||foundation.isUnder(newPos));step+=.5)
          newPos=(0, utils_1.movePoint)(client.character.state.position,currentAngle,step);`);
    // A visitor may have been admitted in the time since the displacement.
    // Re-evaluate current ownership, permissions and occupancy on that deck.
    const check=`if (!server.disableBaseCheck &&
                foundation.isSecured &&
                foundation.isInside(client.character.state.position)) {
                const damageInfo = {
                    entity: "Server.Permissions",
                    damage: 99999
                };
                client.character.damage(server, damageInfo);
            }`;
    return once(src,check,`if (!server.disableBaseCheck && server._clients[client.sessionId]===client &&
              server._constructionFoundations[foundation.characterId]===foundation &&
              foundation.isSecured && client.character.isAlive && foundation.isInside(client.character.state.position)) {
              this.checkFoundationPermission(server,client,foundation);
            }`);
  });
}
module.exports={install,patches};
