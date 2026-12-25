'use strict';
// Active admin mode always starts off. Hosted eligibility belongs to the
// local server policy, separate from saved characters and inventory.
const {read,write,runtime,stamp}=require('./world.cjs');
const path=require('node:path'),assert=require('node:assert/strict');
const {AsyncLocalStorage}=require('node:async_hooks');
const {randomBytes}=require('node:crypto');
function sameGuid(a,b) {
  return [a,b].every(s=>typeof s==='string'&&/^0x[a-f0-9]{1,16}$/i.test(s))&&BigInt(a)!==0n&&BigInt(a)===BigInt(b);
}
const pretty=t=>String(t??'').replace(/h1emu/ig,'H1Z1');
const banned=new Set(['listmodules','listinfo','listprocesses','listwindows','console','reboot','rebootcancel','savecurrentweather','disablesave','enablesave','reloadconfig','dev','ban','banid','unban','unbanid','globalmute','globalunmute','unclaimbases','deletebase','savebuildings','addbuilding','serverlock','deepcover','superman','vanish','decoy','spamied','spamzombies']);
function makePlayer(zone,c,cleanup=false) {
  c.isAdmin=false;c.permissionLevel=0;c.isDebugMode=false;
  zone.lightingPreview?.set(c,false);
  if(cleanup&&c.character?.isAlive) {
    if(c.character.godMode)zone.setGodMode(c,false);
    zone.sendData(c,'Command.RunSpeed',{runSpeed:0});
  }
}
function adminCommand(zone,c) {
  if(!c.character?.isAlive||c.isLoading)return zone.sendChatText(c,'Finish spawning before changing admin mode.');
  if(c.isAdmin)makePlayer(zone,c,true);
  else if(zone.canAdmin&&!zone.canAdmin(c))
    return zone.sendChatText(c,'Admin access is restricted. Ask the host to promote you under Host Server > Players.');
  else {c.isAdmin=true;c.permissionLevel=2;}
  zone.sendAlert(c,c.isAdmin?(zone.adminMessage||'Admin on')+'    |    F8 opens the test menu':'Admin off    |    Normal survival');
  zone.sendChatText(c,c.isAdmin?'Admin enabled. Use F8 for tools or /admin to turn off.':'Admin disabled.');
}
function installPlayers(zone,login,p) {
  require('./survival.cjs').install(zone,p);
  require('./lighting.cjs').installLighting(zone);
  zone.canAdmin=c=>!p.coop||c.loginSessionId==='host'||!!zone.hostPolicy?.allowed(c.loginSessionId);
  // The login schema pads uint64s. The gateway can omit leading zeroes
  // when converting the very same identifier back to a hex string.
  if(!p.coop){
    const gateway=zone._gatewayServer,emit=gateway.emit.bind(gateway);
    gateway.emit=(event,...args)=>{
      if(event==='login'){
        const match=read(path.join(p.world,'h1emu','single_player_characters2016.json')).find(r=>sameGuid(r.characterId,args[1]));
        if(match)args[1]=match.characterId;
      }
      return emit(event,...args);
    };
  }
  const handler=zone.commandHandler;
  const {flhash}=require(path.join(runtime,'out/utils/utils.js'));
  const hash=flhash('ADMIN');
  assert(!handler.commands[hash]);
  handler.commands[hash]={name:'admin',permissionLevel:0,execute:adminCommand};
  const mayUse=handler.clientHasCommandPermission.bind(handler);
  handler.clientHasCommandPermission=(s,c,cmd)=>!banned.has(cmd.name.toLowerCase())&&
    cmd.permissionLevel<=c.permissionLevel&&(!cmd.permissionLevel||zone.canAdmin(c))&&mayUse(s,c,cmd);
  zone.prependListener('login',c=>{
    makePlayer(zone,c);
    zone.accountInventoriesManager.clearCrates(c.loginSessionId);
  });
  zone.hookManager.hook('OnPlayerDied',c=>makePlayer(zone,c));
  zone.hookManager.hook('OnPlayerRespawned',c=>{
    makePlayer(zone,c);
    for(const item of zone.accountInventoriesManager.clearCrates(c.loginSessionId))
      zone.sendData(c,'Items.RemoveAccountItem',{itemId:item.itemGuid,itemDefinitionId:item.itemDefinitionId});
  });
  // Do not change internal packet names, the licensed client, save paths or
  // attribution. Only re-label strings presented to a player.
  const send=login.sendData.bind(login);
  login.sendData=(client,name,payload,...rest)=>{
    if(name==='ServerListReply'&&payload?.servers) {
      const n=zone.totalInWorld?.()??Object.values(zone._clients).filter(c=>!c.isLoading&&c.character.isReady).length;
      const limit=p.coop?p.capacity??8:p.lab?2:1;
      // LoginUdp_11 still has a category field. Put the literal count in
      // the display strings rather than sending an invalid category ID.
      const show=s=>({...s,name:'H1Z1   '+n+'/'+(limit||'No limit'),nameId:0,descriptionId:0,
        description:(p.coop?'Private survival':p.lab?'Local test':'Z1 survival')+'   /   '+n+(n===1?' player':' players'),
        populationLevel:0,populationData:s.populationData.replace(/PctCap="\d+"/,'PctCap="'+(limit?Math.round(100*n/limit):0)+'"').replace('Rulesets="Permadeath"','Rulesets="Survival"')});
      payload={...payload,servers:payload.servers.map(show)};
    }
    return send(client,name,payload,...rest);
  };
  zone.welcomeMessage=pretty(zone.welcomeMessage);
  const templates=zone.weatherManager?.templates;
  if(templates)for(const key of Object.keys(templates)) {
    if(!/h1emu/i.test(key))continue;
    const newName=key.replace(/h1emubaseweather/i,'z1').replace(/h1emu/i,'z1');
    templates[newName]={...templates[key],templateName:newName};
    if(zone.weatherManager.defaultTemplate===key)zone.weatherManager.defaultTemplate=newName;
    delete templates[key];
  }
  // Mutate display labels only, after the server has read its data tables.
  const items=require(path.join(runtime,'data/2016/dataSources/ServerItemDefinitions.json'));
  for(const d of Object.values(items)) if(/h1emu/i.test(d.NAME))d.NAME=pretty(d.NAME);
  for(const method of ['sendAlert','sendChatText']) {
    const original=zone[method].bind(zone);
    zone[method]=(c,text,...rest)=>original(c,typeof text==='string'?pretty(text):text,...rest);
  }
  // Keep diagnostic and process-control commands inaccessible to testers.
  // Game-side "admin" is level 2, never the upstream developer level 3.
  guardAccounts(zone.accountInventoriesManager);
}
function guardAccounts(manager) {
  assert(manager.isInSoloMode&&manager._soloDataPath);
  const scope=new AsyncLocalStorage(),queues=new Map(),file=manager._soloDataPath;
  process.env.DISABLE_DEFAULT_SOLO_ITEMS='true';
  const items=require(path.join(runtime,'data/2016/dataSources/ServerItemDefinitions.json'));
  const crateIds=new Set(require(path.join(runtime,'data/2016/dataSources/AccountCrates.json')).map(c=>c.itemDefinitionId));
  // The unlocked Renegade crate uses GiveRewardSet instead of RewardCrate.
  // Do not filter unrelated reward sets such as bandages or face coverings.
  crateIds.add(2899);
  const isCrate=r=>crateIds.has(r.itemDefinitionId)||['RewardCrate','LockedRewardCrate'].includes(items[r.itemDefinitionId]?.CODE_FACTORY_NAME);
  const previous=read(file),archive=previous.filter(isCrate);
  if(archive.length) {
    const archiveFile=path.join(path.dirname(file),'archived-crates-'+stamp()+'.json');
    write(archiveFile,archive);
    assert.deepEqual(read(archiveFile),archive);
    write(file,previous.filter(r=>!isCrate(r)));
    console.log('Preserved old cosmetic crate stacks separately',archive.length);
  }
  // Open crates only in the life where they were obtained. Unlocked
  // cosmetics use the regular persistent account writer.
  const crates=new Map();
  manager.clearCrates=id=>{const rows=crates.get(id)||[];crates.delete(id);return rows;};
  const run=(id,action)=>{
    if(scope.getStore()===id)return action();
    const previous=queues.get(id)||Promise.resolve();
    const next=previous.catch(()=>{}).then(()=>scope.run(id,action));
    queues.set(id,next);
    const clear=()=>{if(queues.get(id)===next)queues.delete(id);};
    next.then(clear,clear);
    return next;
  };
  // A file can hold several inventories. The upstream solo writer previously
  // replaced the entire file with one filtered player's items, including on
  // the first default-crate grant. Keep independent accounts across joins.
  for(const method of ['getAccountItems','getAccountItem','addAccountItem','updateAccountItem','removeAccountItem','rollbackItems']) {
    const original=manager[method].bind(manager);
    manager[method]=(id,...args)=>run(id,()=>original(id,...args));
  }
  manager._getSoloAccountItems=async id=>read(file).filter(item=>item.loginSessionId===id)
    .concat(structuredClone(crates.get(id)||[]));
  manager._saveSoloAccountItems=async rows=>{
    const id=scope.getStore();
    assert(typeof id==='string'&&id.length>0&&rows.every(v=>v.loginSessionId===id),'Mixed local inventory owners');
    const stored=read(file);
    const permanent=rows.filter(r=>!isCrate(r));
    if(JSON.stringify(stored.filter(v=>v.loginSessionId===id))!==JSON.stringify(permanent))
      write(file,stored.filter(v=>v.loginSessionId!==id).concat(permanent));
    crates.set(id,structuredClone(rows.filter(isCrate)));
  };
  manager.flushLocal=async()=>{await Promise.all([...queues.values()]);};
}
// Private slots belong to invitations. The base game's local session argument
// is never accepted as proof of slot ownership. A one-use handoff also binds
// the game server login to its assigned local relay port and character.
function privateRoster(login,zone,p,bridge) {
  assert(p.coop&&zone._soloMode&&login._soloMode);
  const file=path.join(p.world,'h1emu','single_player_characters2016.json');
  const {generateRandomGuid}=require(path.join(runtime,'out/utils/utils.js'));
  const {getCharacterModelData}=require(path.join(runtime,'out/servers/shared/functions.js'));
  const template=require(path.join(runtime,'data/2016/sampleData/character.json'));
  const tickets=new Map(), slots=new WeakMap();
  zone.hostPolicy=bridge.moderation;
  const revoke=c=>{
    if(!c.isAdmin&&c.permissionLevel===0)return;
    makePlayer(zone,c,true);
    zone.sendChatText(c,'Your host has disabled admin mode for this login.');
  };
  bridge.moderation?.attach({
    revoke(){
      for(const c of Object.values(zone._clients))if(!zone.canAdmin(c))revoke(c);
    },
    remove(slot,reason){
      if(!require('./friends.cjs').guest(slot))return;
      tickets.delete(slot);
      for(const c of Object.values(zone._clients)){
        if(c.loginSessionId!==slot)continue;
        // The normal server kick saves the character, dismounts vehicles
        // and removes observers. It refuses active admins, so demote first.
        try{revoke(c);zone.sendAlert(c,reason==='banned'?'The host banned this login.':'The host removed you from this session.');}
        finally{zone.kickPlayer(c);}
      }
    }
  });
  // One rate estimate per world, written by the host's gateway worker.
  // No additional messages or measurements are needed from the guest.
  const menuRate=new Int32Array(new SharedArrayBuffer(4));
  if(zone.discovery)zone.discovery.sharedRate=()=>bridge.sharedUpload?(Atomics.load(menuRate,0)||550):0;
  const owner=c=>slots.get(c);
  const players=()=>read(file);
  const publishSeats=()=>write(path.join(p.state,'seats.json'),players().map(c=>({slot:c.privateSlot,name:c.characterName})));
  publishSeats();
  const originalLogin=login.LoginRequest.bind(login);
  login.LoginRequest=async(c,req)=>{
    const slot=bridge.slot(c.soeClientId,1);
    if(!slot||c.protocolName!=='LoginUdp_11')return;
    bridge.record(slot,'login');
    slots.set(c,slot);
    await originalLogin(c,req);
    if(c.gameVersion!==2)slots.delete(c);
  };
  const reply=login.sendData.bind(login);
  login.sendData=(c,name,payload,...rest)=>{
    if(name==='CharacterSelectInfoReply') {
      const slot=owner(c),ids=new Set(players().filter(v=>slot&&v.privateSlot===slot).map(v=>v.characterId));
      payload={...payload,characters:payload.characters.filter(v=>ids.has(v.characterId)).slice(0,1)};
    }
    return reply(c,name,payload,...rest);
  };
  login.CharacterDeleteRequest=async(c,msg)=>login.sendData(c,'CharacterDeleteReply',{characterId:msg.characterId,status:0,payload:'Private characters are protected.'});
  login.CharacterCreateRequest=async(c,msg)=>{
    const slot=owner(c), rows=players(), name=String(msg.payload?.characterName||'').trim();
    const fail=()=>login.sendData(c,'CharacterCreateReply',{status:0,characterId:'0x0'});
    if(!slot||bridge.slot(c.soeClientId,1)!==slot||!name||name.length>32||/[\x00-\x1f<>]/.test(name)||msg.serverId!==1||
      rows.some(r=>r.privateSlot===slot||r.characterName.toLowerCase()===name.toLowerCase()))return fail();
    const data=getCharacterModelData(msg.payload),characterId=generateRandomGuid();
    if(!data.modelId)return fail();
    rows.push({...structuredClone(template),privateSlot:slot,characterName:name,characterId,serverId:1,gender:msg.payload.gender,
      actorModelId:data.modelId,headActor:data.headActor,eyeActor:data.eyeActor,hairModel:data.hairModel});
    write(file,rows);
    publishSeats();
    login.sendData(c,'CharacterCreateReply',{status:1,characterId});
  };
  login.CharacterLoginRequest=async(c,msg)=>{
    const slot=owner(c);
    const id=slot&&players().find(v=>v.privateSlot===slot&&sameGuid(v.characterId,msg.characterId))?.characterId;
    if(!id||msg.serverId!==1||bridge.slot(c.soeClientId,1)!==slot||zone._characters[id]){
      login.sendData(c,'CharacterLoginReply',{status:0,characterId:msg.characterId,serverId:msg.serverId,unknownDword2:0,
        applicationData:{serverAddress:'',serverTicket:'',encryptionKey:Buffer.alloc(0),guid:'0x0',characterName:''}});
      return false;
    }
    const data=await login.getCharactersLoginInfoSolo(c,id);
    if(bridge.slot(c.soeClientId,1)!==slot)return false;
    const token=randomBytes(16).toString('hex');
    tickets.set(slot,{id,token,expires:Date.now()+90000});
    data.applicationData.serverTicket=token;
    login.sendData(c,'CharacterLoginReply',data);
    return true;
  };
  const gateway=zone._gatewayServer,emit=gateway.emit.bind(gateway);
  gateway.emit=function(event,...args) {
    if(event!=='login')return emit(event,...args);
    const [source,id,ticket,protocol]=args,slot=bridge.slot(source,2),expected=tickets.get(slot);
    if(!expected||expected.token!==ticket||!sameGuid(expected.id,id)||expected.expires<Date.now()||
      zone._characters[expected.id]||protocol!==zone._clientProtocol){
      console.warn('Private login declined',!expected?'no handoff':expected.token!==ticket?'ticket':!sameGuid(expected.id,id)?'character':expected.expires<Date.now()?'expired':zone._characters[expected.id]?'already present':'protocol');
      return false;
    }
    if(expected.id!==id)console.log('Matched padded character identifier.');
    tickets.delete(slot);bridge.record(slot,'zone');
    if(require('./friends.cjs').guest(slot)){
      gateway.appDataChannel.port2.postMessage({privateGuest:true,soeClientId:source,sharedUpload:bridge.sharedUpload===true,menuRate});
    }
    return emit('login',source,expected.id,slot,protocol);
  };
}
module.exports={installPlayers,guardAccounts,privateRoster,makePlayer,adminCommand,pretty,sameGuid};
