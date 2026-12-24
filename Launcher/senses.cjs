'use strict';
const path=require('node:path');
const {runtime}=require('./world.cjs');
const valid=p=>p&&Number.isFinite(p[0])&&Number.isFinite(p[1])&&Number.isFinite(p[2]);
function distance(a,b){
  return Math.hypot(a[0]-b[0],a[1]-b[1],a[2]-b[2]);
}
// Vertical wall segment, clipped to the relevant storey. Touching one end
// of an open doorway does not block all traffic through that location.
function crosses(a,b,wall,eye=1){
  const {x,z,dx,dz,y,height}=wall;
  const rx=b[0]-a[0],rz=b[2]-a[2],det=rx*dz-rz*dx;
  if(Math.abs(det)<1e-7)return false;
  const ox=x-a[0],oz=z-a[2];
  const t=(ox*dz-oz*dx)/det,u=(ox*rz-oz*rx)/det;
  if(t<0||t>1||u<0||u>1)return false;
  const level=a[1]+(b[1]-a[1])*t+eye;
  return level>=y-.08&&level<=y+height;
}
function gates(zone,I){
  // The fixed door hinges belong to the map. Their geometry stays put
  // while open, destruction and removal are checked at every crossing.
  // Player-built walls and gates have a smaller, independent index.
  const fixed=new Map(),built=new Map(),maps=[fixed,built],size=12;
  let update=0,mapDoors;
  function add(index,dict,entry,x,z,dx,dz,height){
    const key=Math.floor((x+dx/2)/size)*4096+Math.floor((z+dz/2)/size);
    if(!index.has(key))index.set(key,[]);
    index.get(key).push({dict,entry,x,z,dx,dz,y:entry.state.position[1],height});
  }
  function doors(index,dict){
    for(const door of Object.values(dict)){
      const p=door.state.position,m=door.fixedPosition;
      if(!valid(p)||!Number.isFinite(door.openAngle))continue;
      const dx=m?(m[0]-p[0])*2:Math.cos(-door.openAngle)*1.15;
      const dz=m?(m[2]-p[2])*2:Math.sin(-door.openAngle)*1.15;
      add(index,dict,door,p[0],p[2],dx,dz,door.itemDefinitionId===I.METAL_GATE?3.5:2.25);
    }
  }
  function refresh(){
    built.clear();update=Date.now()+1000;
    doors(built,zone._constructionDoors);
    const walls=zone._constructionSimple;
    for(const wall of Object.values(walls)){
      if(wall.itemDefinitionId!==I.METAL_WALL&&wall.itemDefinitionId!==I.METAL_WALL_UPPER)continue;
      const p=wall.state.position,angle=wall.eulerAngle;
      if(!valid(p)||!Number.isFinite(angle))continue;
      const dx=5*Math.cos(-angle),dz=5*Math.sin(-angle);
      add(built,walls,wall,p[0]-dx/2,p[2]-dz/2,dx,dz,3.5);
    }
  }
  function rebuild(){
    fixed.clear();mapDoors=zone._doors;doors(fixed,mapDoors);refresh();
  }
  function blocked(a,b,eye){
    if(mapDoors!==zone._doors)rebuild();
    else if(Date.now()>=update)refresh();
    const x0=Math.floor((Math.min(a[0],b[0])-3)/size),x1=Math.floor((Math.max(a[0],b[0])+3)/size);
    const z0=Math.floor((Math.min(a[2],b[2])-3)/size),z1=Math.floor((Math.max(a[2],b[2])+3)/size);
    for(const index of maps){
      if(!index.size)continue;
      for(let i=x0;i<=x1;i++)for(let j=z0;j<=z1;j++){
        const entries=index.get(i*4096+j);if(!entries)continue;
        for(const wall of entries){
          const d=wall.entry;
          if(wall.dict[d.characterId]!==d||d.isOpen||d.destroyed)continue;
          if(crosses(a,b,wall,eye))return true;
        }
      }
    }
    return false;
  }
  // The normal notification runs after the constructor and dictionary
  // insertion. A newly built door or wall should block the very next tick.
  const added=zone.onEntityAddedToCell;
  zone.onEntityAddedToCell=function(e,cell){
    const id=e.characterId;
    if(zone._doors[id]===e)mapDoors=null;
    else if(zone._constructionDoors[id]===e||zone._constructionSimple[id]===e)update=0;
    return added.call(this,e,cell);
  };
  rebuild();
  return {blocked,rebuild};
}
function navFoot(q,pos){
  const [x,y,z]=pos;
  const result=q.findNearestPoly({x,y,z},{halfExtents:{x:.8,y:2,z:.8}});
  if(!result.success||!result.nearestRef)return;
  const p=result.nearestPoint;
  if(Math.hypot(p.x-x,p.z-z)>.8||Math.abs(p.y-y)>2)return;
  return {ref:result.nearestRef,p};
}
function install(zone,local){
  const {isHostile}=local('jsms/factions');
  const walls=gates(zone,local('models/enums').Items);
  const lazy=new Set(require(path.join(runtime,'data/2016/zoneData/Z1_npcs.json'))
    .filter(g=>g.actorDefinition==='NPCSpawner_ZombieLazy.adr').flatMap(g=>g.instances.map(row=>row.id)));
  const awake=n=>n.isAlive&&!n.isVanished&&!n.isHidden&&!n.isSpectator;
  const {NpcIds:N}=local('models/enums');
  const grudges=new WeakMap();
  function attacked(npc,id){
    const source=zone._characters[id];
    if(!source||!zone.ground.isZombie(npc))return;
    if(!grudges.has(npc))grudges.set(npc,new WeakMap());
    grudges.get(npc).set(source,Date.now()+30000);
  }
  // The body enters the spatial map before the client finishes loading.
  // A cached owner keeps normal perception checks constant-time. Verify it
  // against the live session table on every check, including impact.
  const owners=new WeakMap();
  function eligible(npc,target){
    if(!target||!awake(target))return false;
    if(zone._characters[target.characterId]===target){
      if(!target.isReady)return false;
      let client=owners.get(target);
      if(!client||zone._clients[client.sessionId]!==client||client.character!==target){
        client=zone.getClientByCharId(target.characterId);
        if(!client||client.character!==target)return false;
        owners.set(target,client);
      }
      if(client.isLoading!==false)return false;
    }
    if(zone.ground.isZombie(npc)&&zone.medicine?.advanced(target)&&
       !((grudges.get(npc)?.get(target)??0)>Date.now()))return false;
    if(npc.npcId===N.DEER&&target.isDeerScented&&!target.isRunning){
      const [x,,z]=npc.state.position,[tx,,tz]=target.state.position,yaw=npc.state.yaw??0;
      if((tx-x)*Math.sin(yaw)+(tz-z)*Math.cos(yaw)<0&&Math.hypot(tx-x,tz-z)>1.5)return false;
    }
    return true;
  }
  const byId=id=>zone._characters[id]??zone._npcs[id];
  function clear(a,b){
    if(!valid(a)||!valid(b))return false;
    const dist=Math.hypot(a[0]-b[0],a[2]-b[2]);
    if(dist>80||Math.abs(a[1]-b[1])>1.65+.42*dist||walls.blocked(a,b,1.25))return false;
    const terrain=zone.ground?.terrain;
    if(terrain&&dist>2){
      for(let t=1.5/dist;t<1;t+=1.5/dist){
        const h=terrain.sample(a[0]+(b[0]-a[0])*t,a[2]+(b[2]-a[2])*t);
        if(Number.isFinite(h)&&h>a[1]+(b[1]-a[1])*t+1.45)return false;
      }
    }
    const q=zone.navManager.navMeshQuery;
    if(!q||dist<.08)return true;
    const start=navFoot(q,a),end=navFoot(q,b);
    // No ray through a missing tile. A survivor just off the edge of the
    // mesh can still be reached in close combat, subject to the wall tests.
    if(!start||!end)return dist<=1.9;
    const ray=q.raycast(start.ref,start.p,end.p);
    return ray.success!==false&&ray.t>=.995;
  }
  function nearest(actor,radius,passive=false){
    const npc=actor.npc,pos=npc.state.position;
    const cx=Math.floor(pos[0]/50),cz=Math.floor(pos[2]/50);
    let best,dmin=radius;
    for(let dx=-1;dx<=1;dx++)for(let dz=-1;dz<=1;dz++){
      const entries=zone.aiTargetSpatialMap.get((cx+dx)+','+(cz+dz));if(!entries)continue;
      for(const entry of entries){
        if(entry.id===npc.characterId||(passive?entry.faction===npc.faction:!isHostile(npc.faction,entry.faction)))continue;
        const target=byId(entry.id);
        if(!eligible(npc,target))continue;
        const to=target.state.position,d=distance(pos,to);
        if(!(d<dmin)||!clear(pos,to))continue;
        best={id:entry.id,position:to};dmin=d;
      }
    }
    return best;
  }

  // Sound has a location but does not identify a player. Use the
  // upstream hearing radius, limited to the nearby wildlife. Do not
  // re-request a path for every engine packet from the same place.
  const alerts=new WeakMap();
  function heard(actor){
    if(!zone.sounds.length)return;
    const from=actor.npc.state.position;
    let best,score=-Infinity,range=Infinity;
    for(const s of zone.sounds){
      if(!(s.agitation>0))continue;
      const d=distance(from,s.position);
      if(!(d<Math.min(40,s.radius)))continue;
      const p=s.priority??0;
      if(p>score||p===score&&d<range){best=s;score=p;range=d;}
    }
    return best?.position;
  }
  function threat(actor,radius){
    const visible=nearest(actor,radius,true);
    if(visible){alerts.delete(actor);return visible.position;}
    const pos=heard(actor);
    if(pos){
      alerts.set(actor,{pos,until:Date.now()+3000});
      return pos;
    }
    const last=alerts.get(actor);
    if(last&&last.until>Date.now())return last.pos;
    if(last)alerts.delete(actor);
    return null;
  }
  function investigate(actor,move){
    const last=alerts.get(actor),pos=heard(actor);
    if(!last&&!pos)return;
    const now=Date.now();
    if(pos&&(!last||now>=last.next&&distance(pos,last.pos)>2)){
      alerts.set(actor,{pos,next:now+1000,until:now+6000});
      const p=zone.navManager.npcStart(pos,0);
      if(p&&distance(actor.npc.state.position,pos)>3){
        const target=new Float32Array([p.x,p.y,p.z,1]);
        actor.targetPos=target;actor.patrolTimer=0;
        move(actor.npc,target,zone);
        return;
      }
    }
    if(last&&(now>=last.until||distance(actor.npc.state.position,last.pos)<3)){
      alerts.delete(actor);
      if(now>=last.until)actor.targetPos=null;
    }
  }
  function animalTarget(actor){
    alerts.delete(actor);
    const obj=byId(actor.targetCharacterId);
    if(!obj)return null;
    if(obj.isAlive&&(!eligible(actor.npc,obj)||!clear(actor.npc.state.position,obj.state.position)))return null;
    return {position:obj.state.position,isAlive:obj.isAlive};
  }
  function acquire(actor){
    // A pulsed attractor must not be cancelled by a fresh sight check
    // between its 500 ms pulses. Ordinary noises still yield to sight.
    if(actor.luredUntil>Date.now()||zone.sounds.some(s=>s.priority>=10&&distance(s.position,actor.npc.state.position)<s.radius))return false;
    const match=nearest(actor,10);
    if(!match)return false;
    actor.targetCharacterId=match.id;
    actor.lastSeen=match.position.slice();
    actor.event('seePlayer');
    return true;
  }
  function track(actor,position){
    if(!eligible(actor.npc,byId(actor.targetCharacterId))){actor.lastSeen=null;actor.event('lostPlayer');return false;}
    if(clear(actor.npc.state.position,position)){
      actor.lastSeen=position.slice();return true;
    }
    if(actor.lastSeen){
      actor.lastNoisePos=actor.lastSeen;actor.lastSeen=null;
      actor.event('hearNoise');
    }else actor.event('lostPlayer');
    return false;
  }
  function impact(actor,reach){
    const target=byId(actor.targetCharacterId);
    return eligible(actor.npc,target)&&actor.npc.isAlive&&
      distance(actor.npc.state.position,target.state.position)<=reach&&
      clear(actor.npc.state.position,target.state.position);
  }
  function patrol(center,radius){
    const q=zone.navManager.navMeshQuery;
    const origin=zone.navManager.npcStart(center,0);
    if(!origin)return null;
    for(let i=0;i<5;i++){
      const {success,randomPoint:p}=q.findRandomPointAroundCircle(origin,radius);
      if(!success)continue;
      const d=Math.hypot(p.x-origin.x,p.z-origin.z);
      if(d>=3&&d<=radius&&Number.isFinite(p.y))return new Float32Array([p.x,p.y,p.z,0]);
    }
    return null;
  }
  const sound=zone.pushSound.bind(zone);
  zone.pushSound=s=>{
    if(!valid(s?.position)||!Number.isFinite(s.radius)||s.radius<=0||!Number.isFinite(s.agitation))return;
    sound({...s,position:s.position.slice()});
  };
  zone.senses={acquire,nearest,clear,track,impact,patrol,walls,attacked,eligible,threat,investigate,animalTarget,
    roams:n=>!lazy.has(n.spawnerId)};
}
// Keep the upstream FSM, animation, damage, species and timing rules.
// Each transform is checked against the pinned compiler output before use.
const sources={
  zombie:'8212d06a3b74fee783e81efb7bb7a9f7c1af520b966c29774639cf29ca690779',
  gasser:'a63360db2ec69dfea314104278563805b43b014b23df0b648428b5949d207367',
  exploder:'ee9b981d967c11a237247d57a737cb366ebfad395b3cab5e1ebc8d78fed73d3e',
  screamer:'5c268e20dfb2ebb687a6dcd7d5c6e3103bac235552f3e05ac97c2be42c1a0e44',
  wolf:'418e072b35b8eb00d7a6e47ace37f34e7cfdf7c928e05d8690e043e4dc944a4d',
  bear:'0c33584754657db567f2459bd68d854e709900954b05cfa984bc3c2080b35f5f',
  deer:'428f6daefff4ce93388705c661e565235f4096925345a9b42fe9a4f02461a056',
  rabbit:'65b18583d03535cb3a670e470437e4b105f851e8ada3896d3ead84d1577b6922'
};

function patches(edit,once){
  for(const [type,hash] of Object.entries(sources))edit('jsms/'+type+'.jsm.js',hash,src=>{
    const change=(a,b)=>{src=once(src,a,b);};
    const after=(a,b)=>change(a,a+'\n        '+b);
    const prefix=type+'.server.senses';
    const guard=(f,what)=>after('function '+f+' {','if ('+prefix+') return '+prefix+'.'+what+';');
    after('function '+(type==='rabbit'?'pickWanderPoint':'pickPatrolPoint')+'(server, center) {',
      'if(server.senses) return server.senses.patrol(center,'+(type==='rabbit'?30:60)+');');
    if(type==='screamer'){
      const sight='if (!hasLineOfSight(screamer.server, pos, entry.position))';
      if(src.split(sight).length!==3)throw Error('Unexpected screamer sight checks');
      src=src.replaceAll(sight,'if (screamer.server.senses && !screamer.server.senses.eligible(screamer.npc,screamer.server._characters[entry.id])) continue;\n                '+sight);
      after('function getChaseTarget(screamer) {','if(screamer.server.senses && !screamer.server.senses.eligible(screamer.npc,screamer.server._characters[screamer.targetCharacterId])) return null;');
      change('npc.fsm.event("coverEars");','if (npc.fsm.transitionsHashMap?.coverEars) npc.fsm.event("coverEars");');
      after('function hasLineOfSight(server, from, to) {','if(server.senses) return server.senses.clear(from,to);');
      change('screamer.npc.applyDamage(screamer.targetCharacterId);',
        'if (!screamer.server.senses || screamer.server.senses.impact(screamer,2)) screamer.npc.applyDamage(screamer.targetCharacterId);');
    }else if(type==='deer'||type==='rabbit'){
      guard('findThreat('+type+', radius)','threat('+type+',radius)');
    }else if(type==='bear'||type==='wolf'){
      guard('findTarget('+type+')','nearest('+type+',DETECT_RADIUS)?.id ?? null');
      guard('getTarget('+type+')','animalTarget('+type+')');
      const arrived='const arrived = '+type+'.targetPos != null &&';
      change(arrived,prefix+'?.investigate('+type+',moveToward);\n            '+arrived);
      after('function applyDamageToTarget('+type+') {',
        'if ('+prefix+' && !'+prefix+'.impact('+type+',ATTACK_RANGE)) return;');
      const dist='(0, utils_1.getDistance2d)('+type+'.npc.state.position, target.position)';
      change(dist,dist.replace('getDistance2d','getDistance'));
    }else{
      guard('trySeePlayer('+type+')','acquire('+type+')');
      const heard='(0, utils_1.getDistance2d)('+type+'.npc.state.position, sound.position)';
      change(heard,heard.replace('getDistance2d','getDistance'));
      change('return nearest;','if(nearest?.priority>=10) '+type+'.luredUntil=Date.now()+650;\n    return nearest;');
      const chase='const chaseDist = (0, utils_1.getDistance2d)('+type+'.npc.state.position, chaseTarget.position);';
      const track=target=>'if ('+prefix+' && !'+prefix+'.track('+type+','+target+'.position)) return;\n            ';
      change(chase,track('chaseTarget')+chase.replace('getDistance2d','getDistance'));
      const attack=type+'.npc.lookAtTarget = attackTarget.position;';
      change(attack,track('attackTarget')+attack);
      if(type!=='exploder')
        after('function applyDamageToTarget(zombie) {','if (zombie.server.senses && !zombie.server.senses.impact(zombie,2)) return;');
      // Walking spawners may resume a patrol after resting. Authored lazy
      // spawners still wait for a stimulus. Stagger wakeups across ticks.
      after('["idle" /* ZombieTransitions.Idle */]: (dt) => {',
        'if('+prefix+'?.roams('+type+'.npc) && '+type+'.stateTimer>=15+('+type+'.npc.transientId%31)){ '+type+'.event("resumePatrol"); return; }');
      const idle='eventId: "idleTimeout" /* ZombieEvents.IdleTimeout */,';
      change(idle,'eventId: "resumePatrol", from: ["idle"], to: "wander", EnterTransition: () => enterWander('+type+')\n        },{\n            '+idle);
    }
    return src;
  });
}
module.exports={patches,install,crosses};
