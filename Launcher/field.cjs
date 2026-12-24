'use strict';
// Solo 0.50.0 saves structures on decks and free-standing containers, but
// omits the separate dictionary of simple constructions. Never persist
// scenery or serialize the same object in two different save files.
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const models=new Map([[51,9456],[1385,9126],[1891,9406],[3778,10065]]);
const duration=24*60*60*1000; // real time, including when the host is off (upstream #2919)
const installed=Symbol('corn mash');
function validate(list){
  assert(Array.isArray(list),'Invalid field construction list');
  const ids=new Set();
  for(const v of list){
    assert(v&&Object.hasOwn(v,'itemDefinitionId')&&models.has(v.itemDefinitionId)&&models.get(v.itemDefinitionId)===v.actorModelId,'Unknown field construction');
    assert(/^0x[0-9a-f]{1,16}$/i.test(v.characterId)&&!ids.has(BigInt(v.characterId)),'Duplicate or invalid field construction ID');
    ids.add(BigInt(v.characterId));
    assert(Number.isSafeInteger(v.placementTime)&&v.placementTime>0&&Number.isFinite(v.health)&&v.health>0,'Invalid field construction state');
    for(const a of [v.position,v.rotation,v.scale])
      assert(Array.isArray(a)&&a.length===4&&a.every(n=>Number.isFinite(n)&&Math.abs(n)<100000),'Invalid field construction transform');
  }
  return list;
}
function install(zone,p,local){
  const {read,write}=require('./world.cjs');
  const {ConstructionChildEntity:Child}=local('entities/constructionchildentity');
  const {Items,ConstructionPermissionIds:Perm,StringIds}=local('models/enums');
  installStakes(zone,Items);
  const file=path.join(p.world,'h1emu','worlddata','field.json');
  const free=zone._worldSimpleConstruction;
  for(const [id,model] of models)assert.equal(zone.getItemDefinition(id)?.PLACEMENT_MODEL_ID,model);
  if(fs.existsSync(file))for(const row of validate(read(file))){
    const id=row.characterId;
    assert(!zone.getEntity(id),'Field construction ID is already in use');
    const obj=new Child(id,zone.getTransientId(id),row.actorModelId,Float32Array.from(row.position),
      Float32Array.from(row.rotation),zone,row.itemDefinitionId,'','');
    assert(row.health<=obj.maxHealth,'Unexpected health of field object');
    obj.health=row.health;obj.placementTime=row.placementTime;obj.scale=Float32Array.from(row.scale);
    free[id]=obj;
  }
  zone.saveFieldObjects=()=>{
    const rows=[];
    for(const obj of Object.values(free)){
      if(!(obj instanceof Child)||!models.has(obj.itemDefinitionId)||obj.parentObjectCharacterId===zone._serverGuid||obj.getParent(zone))continue;
      const {characterId,itemDefinitionId,actorModelId,placementTime,health}=obj;
      rows.push({characterId,itemDefinitionId,actorModelId,placementTime,health,scale:[...obj.scale],
        position:[...obj.state.position],rotation:[...obj.state.rotation]});
    }
    if(rows.length||fs.existsSync(file))write(file,validate(rows));
  };
  if(Child.prototype[installed])return;
  Child.prototype[installed]=true;
  const select=Child.prototype.OnPlayerSelect,prompt=Child.prototype.OnInteractionString;
  function near(obj,server,client){
    const c=client.character,id=obj.characterId;
    if(!c?.isAlive||client.isLoading||server.getEntity(id)!==obj)return false;
    const a=c.state.position,b=obj.state.position;
    return Math.hypot(a[0]-b[0],a[1]-b[1],a[2]-b[2])<=obj.interactionDistance;
  }
  const left=o=>o.placementTime+duration-Date.now();
  Child.prototype.OnInteractionString=function(server,client,...args){
    if(this.itemDefinitionId!==Items.CORN_MASH||this.canUndoPlacement(server,client))return prompt.call(this,server,client,...args);
    if(near(this,server,client))server.sendData(client,'Command.InteractionString',{
      guid:this.characterId,stringId:left(this)>0?StringIds.SEARCH:StringIds.TAKE_ITEM
    });
  };
  Child.prototype.OnPlayerSelect=function(server,client,...args){
    if(this.itemDefinitionId!==Items.CORN_MASH)return select.call(this,server,client,...args);
    if(!near(this,server,client))return;
    if(this.canUndoPlacement(server,client))return select.call(this,server,client,...args);
    const player=client.character,parent=this.getParentFoundation(server);
    const forbidden=f=>!f.getHasPermission(server,player.characterId,Perm.CONTAINERS);
    if((parent&&forbidden(parent))||Array.from(server.constructionManager.getFoundationsNear(server,this.state.position))
        .some(f=>f.isSecured&&f.isInside(this.state.position)&&forbidden(f))){
      return server.sendChatText(client,'You need container permission on this base.');
    }
    const minutes=Math.ceil(left(this)/60000);
    if(minutes>0)return server.sendChatText(client,'Corn mash is fermenting. '+Math.floor(minutes/60)+'h '+minutes%60+'m remaining.');
    if(!player.getAvailableContainer(server,Items.MOONSHINE,1))return server.sendChatText(client,'Make space in your pack for one bottle.');
    const bottle=server.generateItem(Items.MOONSHINE);
    // No await between existence check, removal and reward. A repeated
    // interaction, even in the same tick, cannot grant a second bottle.
    if(bottle&&this.destroy(server))player.lootItem(server,bottle);
  };
}
// The ten-metre row has a real world model, but upstream has neither a
// placement model nor a hit area larger than a single set of punji sticks.
// In the client's placement frame the long side runs across local X.
function stakeContact(trap,pos,row){
  const at=trap.state.position,x=pos[0]-at[0],z=pos[2]-at[2];
  if(Math.abs(pos[1]-at[1])>.5)return false;
  if(!row)return x*x+z*z<=.64;
  const angle=trap.state.rotation[1],s=Math.sin(angle),c=Math.cos(angle);
  const across=x*c-z*s,along=x*s+z*c;
  return Math.abs(across)<=4.84&&along>=-1.39&&along<=1.32;
}
function installStakes(zone,I){
  const row=I.PUNJI_STICK_ROW,def=zone.getItemDefinition(row);
  assert.equal(def.WORLD_MODEL_ID,10005);
  zone._itemDefinitions={...zone._itemDefinitions,[row]:{...def,PLACEMENT_MODEL_ID:def.WORLD_MODEL_ID}};
  const clock=zone.explosiveManager,regular=clock.checkTraps.bind(clock);
  const bucket=(x,z)=>Math.floor(x/12)*65536+Math.floor(z/12);
  let next=0;
  clock.checkTraps=()=>{
    regular();
    if(!clock.trapEntities.size||next>clock.now)return;
    next=clock.now+100;
    const buckets=new Map();
    for(const trap of clock.trapEntities){
      const long=trap.itemDefinitionId===row;
      if(!long&&trap.itemDefinitionId!==I.PUNJI_STICKS)continue;
      if(trap.lastTrigger+trap.cooldown>clock.now||zone._traps[trap.characterId]!==trap)continue;
      const [x,,z]=trap.state.position,r=long?5.05:.81;
      for(let a=Math.floor((x-r)/12);a<=Math.floor((x+r)/12);a++){
        for(let b=Math.floor((z-r)/12);b<=Math.floor((z+r)/12);b++){
          const key=a*65536+b;
          if(!buckets.has(key))buckets.set(key,[]);
          buckets.get(key).push(trap);
        }
      }
    }
    if(!buckets.size)return;
    function check(obj,player){
      if(!obj.isAlive||obj.isSpectator)return;
      const p=obj.state.position,nearby=buckets.get(bucket(p[0],p[2]));
      if(!nearby)return;
      for(const t of nearby){
        const long=t.itemDefinitionId===row;
        if(player&&!long||t.lastTrigger+t.cooldown>clock.now||!obj.isAlive)continue;
        if(stakeContact(t,p,long))t.detonate(obj.characterId);
      }
    }
    // The ordinary checker only registers Character2016 in playerEntities.
    // Nearby NPCs already have a working trap damage handler. Use the same
    // cooldown, bleed, damage and wear regardless of target or entry point.
    for(const c of clock.playerEntities)check(c,true);
    for(const id in zone._npcs)check(zone._npcs[id],false);
  };
}
module.exports={install,validate,duration,stakeContact};
