'use strict';
// The crowd is the path planner. Keep its coordinates in Recast space even
// when the floor that should be sent to a player is below a coarse polygon.
const path=require('node:path');
const {runtime}=require('./world.cjs');
const finite=pos=>pos&&Number.isFinite(pos[0])&&Number.isFinite(pos[1])&&Number.isFinite(pos[2]);
function projection(query,pos,radius=.5,vertical=1.8){
  if(!query||!finite(pos))return;
  const [x,y,z]=pos,origin={x,y,z};
  const candidates=query.queryPolygons(origin,{x:radius,y:vertical,z:radius},{maxPolys:96});
  if(!candidates.success)return;
  let best,score=Infinity;
  for(const ref of candidates.polyRefs){
    const result=query.closestPointOnPoly(ref,origin);
    if(!result.success)continue;
    const q=result.closestPoint,h=Math.abs(q.y-y),dist=Math.hypot(q.x-x,q.z-z);
    if(!(dist<=radius&&h<=vertical))continue;
    const cost=dist+Math.min(.1,h)*.1+Math.max(0,h-.1)*.24;
    if(cost<score){score=cost;best=q;}
  }
  return best;
}
function installNavigation(Type){
  // The engine schedules sixty navigation steps per second, but Windows
  // can deliver fewer timer callbacks. Keep the same fixed simulation step,
  // carry fractional time, and cap catch-up after suspension. The Z1 sender
  // reads agent.position() directly, so no per-agent interpolation pass is
  // needed on each physics callback.
  Type.prototype.advanceCrowd=function(elapsed){
    const dt=this.updateFrequency;
    if(!(elapsed>0&&Number.isFinite(elapsed)&&dt>0&&Number.isFinite(dt)))return;
    const available=(this.localRemainder||0)+Math.min(elapsed,dt*4);
    const steps=Math.min(4,Math.floor(available/dt+1e-9));
    this.localRemainder=Math.max(0,available-steps*dt);
    for(let i=0;i<steps;i++)this.crowd.update(dt);
  };
  // Recast's random-circle call limits which polygons may be sampled, not
  // which part of the final polygon. A half-metre request could place the
  // first frame tens of metres away. Project to the actual footprint first.
  Type.prototype.spawnFoot=function(position,id,server,nearby){
    if(!this.navMeshQuery)return new Float32Array(position);
    const point=this.npcStart(position,id);
    if(!point)return null;
    // Keep authored heel heights on the original footprint. For blocked
    // natural spawners project before replication, never warp on tick one.
    const direct=Math.hypot(point.x-position[0],point.z-position[2])<.03;
    const pos=direct
      ?new Float32Array(position):new Float32Array([point.x,point.y,point.z,1]);
    if(server){
      const radius2=server.worldObjectManager.npcSpawnRadius**2;
      for(const npc of nearby??Object.values(server._npcs)){
        const other=npc.state.position;
        if((other[0]-pos[0])**2+(other[2]-pos[2])**2<radius2&&Math.abs(other[1]-pos[1])<1.8)return null;
      }
    }
    if(server?.ground&&!direct)pos[1]=floorHeight(pos,server.ground.terrain,server.ground.anchor);
    return pos;
  };
  Type.prototype.npcStart=function(position,spawnerId){
    const q=this.navMeshQuery;
    return projection(q,position)??projection(q,position,spawnerId?8:2,1.3);
  };
}
function floorIndex(){
  const index=new Map(),size=8;
  const key=(x,z)=>Math.floor(x/size)*4096+Math.floor(z/size);
  // A camper threshold sits roughly half a metre above the campsite.
  // Local dresser and loot positions put the cabin on the negative-depth
  // side of its hinge. A circular sill radius would lift the whole yard.
  const cabins=[];
  function inside(cabin,x,z){
    const dx=x-cabin.pos[0],dz=z-cabin.pos[2];
    const along=dx*cabin.c-dz*cabin.s,depth=dx*cabin.s+dz*cabin.c;
    return along>=-4.6&&along<=1.6&&depth>=-3.2&&depth<=.08;
  }
  for(const table of ['Z1_npcs','Z1_doors','Z1_lootableProps']){
    const groups=require(path.join(runtime,'data/2016/zoneData/'+table+'.json'));
    for(const group of groups){
      if(table==='Z1_lootableProps'&&!/Fridge|Dresser|FilingCabinet|Kitchen03|FileCabinet|WashingMachine|Dryer|Bookcase/i.test(group.actorDefinition))continue;
      const spawn=table==='Z1_npcs';
      const camper=table==='Z1_doors'&&/CamperDoor/.test(group.actorDefinition);
      for(const {position:pos,rotation} of group.instances){
        const cabin=camper?{pos,c:Math.cos(rotation[0]),s:Math.sin(rotation[0])}:null;
        if(cabin)cabins.push(cabin);
        if(table==='Z1_lootableProps'&&/Dresser/.test(group.actorDefinition)&&
           cabins.some(d=>Math.abs(d.pos[1]-pos[1])<.06&&inside(d,pos[0],pos[2])))continue;
        const id=key(pos[0],pos[2]);
        if(!index.has(id))index.set(id,[]);
        index.get(id).push({pos,spawn,cabin,furniture:table==='Z1_lootableProps'});
      }
    }
  }
  return (x,y,z,g,terrain)=>{
    // Prefer the known foot position at an authored spawner. Nearby door
    // sills and floor-standing props keep a raised room above the soil.
    const center=key(x,z);
    let floor,score=Infinity;
    for(let i=-1;i<=1;i++)for(let j=-1;j<=1;j++){
      const objects=index.get(center+i*4096+j);if(!objects)continue;
      for(const {pos,spawn,cabin,furniture} of objects){
        const d2=(pos[0]-x)**2+(pos[2]-z)**2,h=pos[1],diff=y-h;
        if(spawn&&d2<.0225&&Math.abs(diff)<1.8&&h>=g-.15)
          return Math.abs(h-g)<=.075?g:h;
        if(d2>(cabin?34:spawn?4:furniture?6.25:16)||h<g+.085||diff<-.08||diff>.7)continue;
        if(cabin&&!inside(cabin,x,z))continue;
        // Walking downhill past a ground-level reference is not a step.
        const surface=terrain?.sample(pos[0],pos[2]);
        if(Number.isFinite(surface)&&h-surface<.085)continue;
        const rank=d2+diff*diff*12;
        if(rank<score){score=rank;floor=h;}
      }
    }
    return floor;
  };
}
function floorHeight(point,terrain,anchor){
  const [x,y,z]=point;
  const g=terrain?.sample(x,z);
  // A roof or another storey must not be pulled down to bare soil.
  // Less than the agent's standing clearance is not a usable lower
  // storey. Some local navigation tiles are below the visible relief.
  if(!Number.isFinite(g)||y-g< -1.8)return y;
  if(y-g>1.8){
    const level=anchor?.(x,y,z,g,terrain);
    return Number.isFinite(level)&&level-g>1&&Math.abs(y-level)<.75?level:y;
  }
  return anchor?.(x,y,z,g,terrain)??g;
}
function onSurface(zone,[x,y,z]){
  const q=zone.navManager.navMeshQuery;
  if(!q)return false;
  const nav=q.findNearestPoly({x,y,z},{halfExtents:{x:.08,y:.12,z:.08}});
  if(!nav.success||!nav.nearestRef)return false;
  const p=nav.nearestPoint;
  return Math.hypot(p.x-x,p.z-z)<.04&&Math.abs(p.y-y)<.065;
}

function excludeUnsafeRespawns(zone){
  // These two original grid rows disagree with both independent terrain
  // and Recast by roughly forty metres. Drop only those options from
  // respawn selection. Existing character coordinates never pass here.
  const bad=pos=>(Math.abs(pos[0]-1228.90)<.01&&Math.abs(pos[1]-98.65)<.01&&Math.abs(pos[2]-3116.67)<.01)||
    (Math.abs(pos[0]-88.85)<.01&&Math.abs(pos[1]-79.04)<.01&&Math.abs(pos[2]-3607.26)<.01);
  for(const cell of zone._spawnGrid){
    const good=cell.spawnPoints.filter(pos=>!bad(pos));
    if(good.length&&good.length<cell.spawnPoints.length)cell.spawnPoints=good;
  }
}
function install(zone,p,local,reader){
  excludeUnsafeRespawns(zone);
  const {Factions}=local('jsms/factions');
  const anchor=floorIndex(),stats={walk:0,settle:0,adjusted:0,large:0,highest:0};
  const report=message=>console.log('[Ground] '+message);
  // Disposable engine fixtures supply a reader explicitly when exercising
  // terrain. A normal solo or co-op world uses the local installation.
  const terrain=reader??(p.logs?require('./terrain.cjs').create({report}):null);
  const isZombie=npc=>npc.faction===Factions.ZOMBIE;
  let next=0;
  function refresh(){
    if(!terrain||Date.now()<next)return;
    next=Date.now()+500;
    terrain.focus(Object.values(zone._characters).map(c=>c.state.position));
  }
  function step(npc,point){
    const pos=npc.state.position;
    if(!npc.isAlive||!finite(pos)||!finite(point)||(!point[0]&&!point[1]&&!point[2]))return;
    const moving=point[0]!==pos[0]||point[2]!==pos[2];
    if(moving&&zone.senses&&Math.hypot(pos[0]-point[0],pos[2]-point[2])<3&&
       zone.senses.walls.blocked(pos,point,.85)){
      // The static mesh cannot know a door just closed. Stop on this
      // side, keeping the agent and the replicated position together.
      const back=projection(zone.navManager.navMeshQuery,pos,.45);
      if(back&&npc.navAgent?.teleport){
        npc.navAgent.teleport(back);npc.stopMovement();
        if(npc.fsm)npc.fsm.targetPos=null;
        return;
      }
    }
    if(!isZombie(npc)){
      if(moving)npc.goTo(point);
      return;
    }
    const y=point[1],floor=floorHeight(point,terrain,anchor),correction=y-floor;
    if(!moving){
      const diff=pos[1]-floor;
      // Correct a position left behind after the crowd stopped, or when
      // a nearby tile arrived. Ignore normal packet quantization and do
      // not chase a moving surface between two storeys.
      if(!(Math.abs(diff)>.085&&Math.abs(diff)<=(terrain&&Math.abs(correction)>.01?1.85:1.1)))return;
      if((Math.abs(correction)<.01&&diff<0)||!onSurface(zone,point))return;
      if(diff<-.22&&(correction>=0||Math.abs(pos[1]-y)>.12))return;
      const yaw=npc.state.yaw??0;
      npc.state.position=new Float32Array([point[0],floor,point[2],pos[3]]);
      npc.lookAt(new Float32Array([point[0]+Math.sin(yaw)*5,floor,point[2]+Math.cos(yaw)*5,1]));
      stats.settle++;
    }else{
      // The agent retains its own navigation elevation. The authoritative
      // state, combat origin, lightweight spawn and movement packet agree.
      point[1]=floor;
      npc.goTo(point);
      stats.walk++;
    }
    if(Math.abs(correction)>.085){
      stats.adjusted++;
      if(correction>.5)stats.large++;
      stats.highest=Math.max(stats.highest,Math.round(correction*100)/100);
    }
  }
  function resume(){
    if(!zone.aiEnabled||process.env.DISABLE_AI||!zone.navManager.crowd)return;
    const types=[
      ['exploder','Exploder','exploder'],['gasser','Gasser','gasser'],
      ['zombiescreamer','ZombieScreamer','screamer'],['zombiewalker','ZombieWalker','zombie'],
      ['prototypezombie','PrototypeZombie','zombie'],['bear','Bear','bear'],
      ['wolf','Wolf','wolf'],['rabbit','Rabbit','rabbit'],['deer','Deer','deer']
    ].map(([file,name,kind])=>[local('entities/'+file)[name],local('jsms/'+kind+'.jsm')['create'+kind[0].toUpperCase()+kind.slice(1)]]);
    for(const npc of Object.values(zone._npcs)){
      if(!npc.isAlive)continue;
      if(!npc.navAgent)npc.navAgent=zone.navManager.createAgent(npc.state.position,npc.spawnerId);
      if(!npc.fsm){
        const factory=types.find(([type])=>npc instanceof type)?.[1];
        if(factory)npc.fsm=factory(npc,zone);
      }
    }
    zone.navManager.lastTimeCall=Date.now();
    zone.navManager.localRemainder=0;
    zone.lastFsmTick=Date.now();
  }
  const stop=zone.stop.bind(zone);
  zone.stop=async(...args)=>{
    try{return await stop(...args);}
    finally{
      if(terrain){
        report('Movement summary '+JSON.stringify({...stats,...terrain.status()}));
        await terrain.close();
      }
    }
  };
  function place(center,look,model,npcId,count,radius){
    const [x,y,z]=center,q=zone.navManager.navMeshQuery;
    const made=[];
    if(q&&finite(center)&&count>0&&radius>0){
      const existing=Object.values(zone._npcs).filter(n=>n.isAlive&&
        Math.hypot(n.state.position[0]-x,n.state.position[2]-z)<radius+2).map(n=>n.state.position);
      const phase=Math.random()*Math.PI*2;
      // Spread attempts over the disc. A failed projection spends an
      // attempt, never an NPC slot. Limit total work on crowded ground.
      const scattered=Math.min(256,16+count*6);
      // Narrow strips of ground can fall between two rings. Only when
      // those probes fail, sample along the clearance boundary of nearby
      // bodies. Bound the fallback regardless of the local population.
      let edges;
      for(let a=0;a<scattered+768+1024&&made.length<count;a++){
        const i=a-scattered;
        let px,pz;
        if(i<768){
          const alpha=i<0?phase+a*2.39996323:2*Math.PI*((i%96)+Math.floor(i/96)*.23)/96;
          const r=i<0?2.5+(radius-3)*((a*37+17)%97)/97:radius-.04-Math.floor(i/96)*.94;
          if(r<=.05||r>radius)continue;
          px=x+r*Math.cos(alpha);pz=z+r*Math.sin(alpha);
        }else{
          edges??=existing.slice(-16);
          const index=i-768,point=edges[index>>6];
          if(!point)break;
          const angle=index%64*(Math.PI/32);
          px=point[0]+.956*Math.cos(angle);pz=point[2]+.956*Math.sin(angle);
          if(Math.hypot(px-x,pz-z)>radius+.8)continue;
        }
        const p=projection(q,[px,y,pz],.8,2.3);
        if(!p||Math.hypot(p.x-x,p.z-z)>radius-.001)continue;
        const pos=new Float32Array([p.x,p.y,p.z,1]);
        pos[1]=floorHeight(pos,terrain,anchor);
        if(i>=768&&Math.hypot(pos[0]-x,pos[2]-z)<Math.min(2,radius*.2))continue;
        if(Math.abs(pos[1]-y)>1.8||existing.some(v=>Math.hypot(v[0]-pos[0],v[2]-pos[2])<(i<0?1.15:.95)))continue;
        if(!zone.navManager.npcStart(pos)||zone.senses?.walls.blocked(center,pos,1))continue;
        const npc=zone.worldObjectManager.createNpc(zone,typeof model==='function'?model():model,pos,look.slice(),0,npcId);
        if(!npc)continue;
        if(zone.aiEnabled&&!npc.navAgent){npc.destroy(zone);continue;}
        made.push(npc);existing.push(pos);
      }
    }
    return made;
  }
  function scatter(c,model,npcId,count,radius){
    const made=place(c.character.state.position,c.character.state.lookAt,model,npcId,count,radius);
    zone.sendChatText(c,made.length+' of '+count+' placed on nearby walkable ground.'+
      (made.length<count?' Try a clearer area.':''));
    return made.length;
  }
  zone.ground={refresh,step,isZombie,resume,scatter,place,stats,terrain,anchor};
}
module.exports={installNavigation,projection,floorHeight,floorIndex,install};
