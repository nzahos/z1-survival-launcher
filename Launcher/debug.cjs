'use strict';
// Only actions from the server's catalogue. No eval, shell, free-form
// administrative commands, changes to Steam items or arbitrary file paths.
const fs=require('node:fs'),path=require('node:path');
const {read,write,liveFile,runtime}=require('./world.cjs');
const {catalog}=require('./catalog.cjs');
const load=name=>require(path.join(runtime,'out/servers/ZoneServer2016',name+'.js'));
const rotation=()=>new Float32Array([0,0,0,1]);
const scale=()=>new Float32Array([1,1,1,1]);
function offset(c,d=2,y=0) {
  const [x,h,z]=c.character.state.position;
  const yaw=Number(c.character.state.yaw)||0;
  return new Float32Array([x+d*Math.cos(yaw),h+y,z+d*Math.sin(yaw),1]);
}
function command(z,c,name,args=[]) {
  const h=z.commandHandler,entry=Object.values(h.commands).find(v=>v.name===name);
  if(!entry||!h.clientHasCommandPermission(z,c,entry))throw Error('Permission denied. Type /admin to enable the tools.');
  return entry.execute(z,c,args.map(String));
}
function meeting(z,who,anchor) {
  if(!who||!anchor||who===anchor||[who,anchor].some(v=>v.isLoading||!v.character.isAlive||v.vehicle?.mountedVehicle))throw Error('Both players must be alive, loaded and on foot.');
  const [x,h,q]=anchor.character.state.position;
  // Server-side placement only. This never promotes the target or allows
  // them to submit coordinates. The permission check belongs to the caller.
  const tp=Object.values(z.commandHandler.commands).find(v=>v.name==='tp');
  return tp.execute(z,who,[x+2.25,h+0.3,q].map(v=>v.toFixed(2)));
}
function placeProp(z,c,entry) {
  const treasure=entry.type==='treasure';
  const C=treasure?load('entities/treasurechest').TreasureChest:load('entities/lootableprop').LootableProp;
  const id=z.generateGuid();
  const prop=new C(id,z.getTransientId(id),treasure?9347:entry.key,offset(c),new Float32Array([0,0,0,0]),z,scale(),treasure?entry.key:0,125);
  if(!prop.containerId)throw Error('This prop has no storage.');
  prop.equipItem(z,z.generateItem(prop.containerId),false);
  const container=prop.getContainer();
  if(!container)throw Error('Unavailable storage definition.');
  z._lootableProps[id]=prop;
  if(treasure) {
    z._questContainerProps[id]=prop;
    if(prop.requiredItemId)c.character.lootItem(z,z.generateItem(prop.requiredItemId));
  } else {
    container.canAcceptItems=false;
    prop.nameId=z.getItemDefinition(prop.containerId)?.NAME_ID||0;
    const {getRandomItem,getRandomSkin}=load('managers/worldobjectmanager');
    const table=z.worldObjectManager.lootTableManager.getContainerTables()[prop.lootSpawner];
    const used=new Set(),roll=range=>range?range.min+Math.floor(Math.random()*(range.max-range.min+1)):1;
    for(const pool of table?.pools||[]) {
      const n=roll(pool.rolls);
      for(let i=0;i<n;i++) {
        const pick=getRandomItem(pool.entries);
        if(!pick?.item||used.has(pick.item)||(pick.type||'item')!=='item')continue;
        const item=z.generateItem(getRandomSkin(pick.item),roll(pick.count));
        if(item)z.addContainerItem(prop,item,container);
        used.add(pick.item);
      }
    }
  }
  return id;
}
function placeEntity(z,c,id) {
  const cm=z.constructionManager,model=z.getItemDefinition(id).PLACEMENT_MODEL_ID,point=offset(c,2.5);
  const rot=new Float32Array([0,0,0,0]);
  if(!model)throw Error('Missing object model.');
  if([1982,2792].includes(id))return cm.placeLootableConstruction(z,id,model,point,rot);
  if(id===1697)return cm.placeStashEntity(z,id,model,point,rot,scale());
  if([15,64,1447].includes(id))return cm.placeSmeltingEntity(z,id,model,point,rot,scale());
  if([91,97,2034].includes(id))return cm.placeCollectingEntity(z,id,model,point,rot);
  if([1891,3778].includes(id))return cm.placeSimpleConstruction(z,model,point,rot,scale(),'',id);
  throw Error('Unknown entity.');
}
const authorized=(z,c)=>!!c.isAdmin&&c.permissionLevel>=2&&(!z.canAdmin||z.canAdmin(c));
async function act(z,c,actions,request) {
  if(!c||!c.character.isAlive||c.isLoading||!c.character.isReady)throw Error('Enter the world with a living character first.');
  if(!authorized(z,c))throw Error('Admin mode required. Ask your host for access to /admin.');
  if(request.id==='meet'||request.id==='visit') {
    const other=Object.values(z._clients).find(v=>v.character.characterId===request.player);
    if(request.id==='meet')await meeting(z,other,c);else await meeting(z,c,other);
    return 'Meet-up sent.';
  }
  const a=actions.get(request.id);
  if(!a)throw Error('Choose an available action.');
  const n=request.count??1;
  if(!Number.isSafeInteger(n)||n<1||n>a.max)throw Error('Choose a quantity from 1 to '+a.max+'.');
  if(c.vehicle?.mountedVehicle&&['tp','vehicle','entity','prop','treasure'].includes(a.type))throw Error('Get out of the vehicle first.');
  const k=a.key;
  switch(a.type) {
    case 'lighting':
      z.lightingPreview.set(c,k);
      if(k==='clear')return 'Clear weather for your view only. The live clock continues.';
      return k==='afternoon'?'Clear afternoon for your view only. Use Restore live lighting to finish.':'Live weather and time restored.';
    case 'climate':{
      const w=z.weatherManager;
      if(w.dynamicEnabled)return 'Dynamic weather is already on.';
      clearTimeout(w.dynamicWorker);
      w.weather=w.chooseWeather();w.dynamicEnabled=true;w.startWeatherWorker(z);
      w.sendUpdateToAll(z,c,true);
      return 'Dynamic weather resumed.';
    }
    case 'item':case 'crate':{
      const item=z.generateItem(k,n,true);
      if(!item)throw Error('Item unavailable.');
      if(a.type==='crate')await z.lootAccountItem(z,c,item);
      else if(request.ground===true) {
        if(!z.worldObjectManager.createLootEntity(z,item,offset(c,1,0.12),rotation(),0))throw Error('Could not place loot.');
      } else c.character.lootItem(z,item);
      return a.name+' × '+n+(request.ground&&a.type==='item'?' placed nearby.':' sent to inventory.');
    }
    case 'vehicle':{
      const id=c.character.ownedVehicle;
      z.commandHandler.executeInternalCommand(z,c,'vehicle',{data:{vehicleId:k,position:offset(c,5,0.5)}});
      if(!c.character.ownedVehicle||c.character.ownedVehicle===id)throw Error('Vehicle was not created.');
      break;
    }
    case 'treasure':case 'prop':placeProp(z,c,a);break;
    case 'entity':if(!placeEntity(z,c,k))throw Error('Placement failed.');break;
    case 'npc':{
      const placed=await command(z,c,'spawn',[k,n]);
      if(!placed)throw Error('No suitable ground nearby. Try an open area with navigation enabled.');
      return a.name+' · '+placed+' of '+n+' placed nearby.';
    }
    case 'time':case 'weather':case 'tp':case 'kit':await command(z,c,a.type,[k]);break;
    case 'control':await command(z,c,k);break;
    default:throw Error('Unavailable action.');
  }
  return a.name+' requested.';
}
function tools(z,p,server) {
  const {rows,actions}=catalog(z),directory=p.state;
  const menu={server,rows},roster=liveFile(path.join(directory,'players.json'));
  write(path.join(directory,'menu.json'),menu);
  const seats=new Map(),loaded=new Set(),limits=new WeakMap(),seen=new Set(),busy=new Set();
  const seat=c=>p.coop?c.loginSessionId:p.lab?seats.get(c):'host';
  z.prependListener('login',c=>{
    if(p.lab)seats.set(c,[...seats.values()].includes('host')?'second':'host');
  });
  z.hookManager.hook('OnClientFinishedLoading',c=>{loaded.add(c);});
  z.hookManager.hook('OnPlayerDisconnected',c=>{seats.delete(c);loaded.delete(c);});
  z.isInWorld=c=>loaded.has(c)&&!!c.character.isReady&&!c.isLoading;
  z.totalInWorld=()=>Object.values(z._clients).filter(z.isInWorld).length;
  function status() {
    const players=Object.values(z._clients).filter(c=>loaded.has(c)).map(c=>({
      slot:seat(c),name:c.character.name||'Survivor',id:c.character.characterId,admin:authorized(z,c),canAdmin:!z.canAdmin||z.canAdmin(c),
      inWorld:z.isInWorld(c),
      ready:!!c.character.isReady&&!!c.character.isAlive&&!c.isLoading,
      pos:Array.from(c.character.state.position).slice(0,3).map(v=>Math.round(v*10)/10)}));
    return {server,at:Date.now(),players,total:z.totalInWorld(),capacity:p.coop?p.capacity??8:p.lab?2:1};
  }
  async function request(slot,req) {
    const key=req?.key;
    try {
      if(!/^[a-f0-9]{32}$/.test(key)||req.server!==server||seen.has(key))throw Error('Stale request. Reopen the menu.');
      seen.add(key);if(seen.size>1024)seen.delete(seen.values().next().value);
      const c=Object.values(z._clients).find(v=>seat(v)===slot&&loaded.has(v)&&v.character.characterId===req.character);
      if(!c)throw Error('Waiting for your character in Z1.');
      if(busy.has(c)||Date.now()-(limits.get(c)||0)<300)throw Error('Wait a moment between actions.');
      limits.set(c,Date.now());busy.add(c);
      try {
        if(req.id==='settings.read'||req.id==='settings.apply'){
          const authorize=()=>Object.values(z._clients).includes(c)&&seat(c)===slot&&c.character.characterId===req.character&&
            z.isInWorld(c)&&c.character.isAlive&&authorized(z,c);
          if(!authorize())throw Error('Only a living admin in this world can edit settings.');
          if(!z.worldSettings)throw Error('This host needs a settings update.');
          return {key,ok:true,...await z.worldSettings.request(req,authorize)};
        }
        return {key,ok:true,text:await act(z,c,actions,req)};
      }finally{busy.delete(c);}
    }catch(e){return {key,ok:false,text:String(e.message).slice(0,200)};}
  }
  const local=p.lab?['host','second']:['host'];
  let tick=0;
  const timer=setInterval(()=>{
    try {
      if(++tick%4===0&&(Object.keys(z._clients).length||tick%20===0))roster.post(status());
      for(const slot of local) {
        const file=path.join(directory,'request-'+slot+'.json');
        if(!fs.existsSync(file))continue;
        const req=read(file);fs.unlinkSync(file);
        request(slot,req).then(result=>write(path.join(directory,'reply-'+slot+'.json'),result)).catch(e=>console.warn('Debug reply',e.message));
      }
    }catch(e){console.warn('Debug menu',e.message);}
  },140);
  timer.unref();
  console.log('Debug menu',rows.length,'catalog entries');
  return {menu,status,request,stop:()=>{clearInterval(timer);roster.stop();}};
}
module.exports={tools,act,meeting,command,placeProp,placeEntity};
