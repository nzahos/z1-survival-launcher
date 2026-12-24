'use strict';
// Enabled only in State\Lab. Pair once when both players have actually
// finished loading. Request another meeting with Tests\pair.cjs meet.
const {read,write,root}=require('../Launcher/world.cjs');
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
module.exports=function meeting(zone,p,id){
  assert(p.lab && p.base===path.join(root,'State','Lab')&&zone._soloMode);
  const file=path.join(p.state,'meeting.json'),request=path.join(p.state,'meet-now.json');
  let handled='',pair='',sent=0,seen=0,ready=0,firstDistance=null,mutual=0;
  const loaded=new Set();
  zone.hookManager.hook('OnClientFinishedLoading',c=>{loaded.add(c);});
  zone.hookManager.hook('OnPlayerDisconnected',c=>{loaded.delete(c);});
  const tick=()=>{
    const clients=Object.values(zone._clients);
    const people=clients.map(c=>({name:c.character.name,finished:loaded.has(c),loading:c.isLoading,alive:c.character.isAlive,
      position:Array.from(c.character.state.position).slice(0,3).map(v=>+v.toFixed(2)),seesOther:clients.some(other=>other!==c&&c.spawnedEntities.has(other.character))}));
    const state={server:id,updated:Date.now(),people,sent,seen,mutual,firstDistance};
    if(people.length===2) {
      const [a,b]=clients;
      const [ax,ay,az]=people[0].position,[bx,by,bz]=people[1].position;
      state.distance=+Math.hypot(ax-bx,ay-by,az-bz).toFixed(2);
      state.differentCharacters=a.character.characterId!==b.character.characterId;
      const now=Date.now();
      if(people.every(c=>c.seesOther)) {
        if(!seen){seen=now;console.log('Both players spawned for one another at distance',state.distance);}
        mutual++;
      }
      const key=clients.map(c=>c.sessionId).sort().join('/');
      if(state.differentCharacters&&people.every(c=>c.alive&&c.finished&&!c.loading)&&!clients.some(c=>c.vehicle?.mountedVehicle)) {
        if(!ready)ready=now;
        const req=fs.existsSync(request)?read(request):null;
        const asked=req?.server===id&&req.id!==handled;
        if((pair!==key||asked)&&now-ready>=2500&&now-sent>6000) {
          if(asked)handled=req.id;
          pair=key;
          // The upstream /tphere assigns the target first and checks range
          // afterwards. /tp calculates distance first and creates a separate
          // vector, which is important across the map and when one player moves.
          firstDistance=state.distance;sent=now;
          require('../Launcher/debug.cjs').meeting(zone,b,a);
          console.log('Lab meet-up using /tp, previous distance',firstDistance);
        }
      } else ready=0;
    } else ready=0;
    if(people.length||seen||sent)write(file,state);
  };
  setInterval(()=>{try{tick();}catch(e){console.error('Lab observer error',e.message);}},1000).unref();
};
