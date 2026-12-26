'use strict';
// The only long-lived process. Both protocol services share this process,
// with the upstream worker for the zone gateway and normal AI workers.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {setTimeout:wait}=require('node:timers/promises');
const {runtime,read,liveFile,acquire,release,checkWorld,validateForStart,snapshot}=require('./world.cjs');
const {checkRuntime,checkConfig,gamePorts,endpoints,socketCheck}=require('./checks.cjs');
const {guardSaves,serializeSaves}=require('./solo.cjs');
const p=require('./worlds.cjs').selected(process.argv.includes('--lab')?'lab':process.argv.includes('--coop')?'coop':process.argv.includes('--trial'),process.argv.slice(2));
const parallelSolo=process.argv.includes('--parallel-solo');
assert(!parallelSolo||!p.coop&&!p.lab&&!p.trial,'Only a standalone solo save can use alternate sockets.');
const ports=gamePorts(parallelSolo);
const bind=process.argv.find(s=>s.startsWith('--bind='))?.slice(7);
const publicIp=require('./private.cjs').advertisedAddress(process.argv.slice(2));
let bridge,debug;
const events=[],preparing=new WeakSet(),entered=new WeakSet();
let lease,login,zone,drain,watchdog,state='starting',lastSave=null,phase='server startup',errors=0,joined=0,loaded=0,exited=0,lastEarlyLogout=0;
const counts=bag=>Object.keys(bag||{}).length;
const dashboard=liveFile(p.status);
function report() {
  if(!lease)return;
  const v={id:lease.id,pid:process.pid,worldKey:p.key,state,phase,updated:Date.now(),started:Date.parse(lease.created),lastSave,errors,trial:p.trial,coop:p.coop,parallelSolo,capacity:p.coop?p.capacity??8:p.lab?2:1,guests:bridge?.active||0,waitSeconds:bridge?.waitSeconds||0,joined,loaded,exited,lastEarlyLogout};
  if(zone?._ready)Object.assign(v,{clients:counts(zone._clients),players:counts(zone._characters),inWorld:zone.totalInWorld?.()||0,npcs:counts(zone._npcs),
    localPresent:Object.values(zone._clients).some(c=>c.loginSessionId==='host'),
    vehicles:counts(zone._vehicles),loot:counts(zone._spawnedItems),props:counts(zone._lootableProps),ai:zone.aiEnabled,
    loading:Object.values(zone._clients).filter(c=>c.isLoading).length,world:zone._worldId,
    foundations:counts(zone._constructionFoundations),worldLootables:counts(zone._worldLootableConstruction),
    time:zone.inGameTimeManager.time,saveFailed:!!zone.worldSaveFailed});
  v.events=events;
  if(state==='stopped'||state==='failed'){
    try{dashboard.stop(v);}catch(error){console.warn('Final status unavailable',error.code);}
  }else dashboard.post(v);
}
function notice(event) {
  phase=event;
  const names={OnServerReady:'World initialized',OnLoadedCharacterData:'Character loaded',OnSentCharacterData:'Character sent',
    OnClientFinishedLoading:'Loading world',OnPlayerRespawned:'Player respawned',OnPlayerDied:'Player died',OnPlayerDisconnected:'Player disconnected',
    CharacterCreateRequest:'Creating a survivor',CharacterLoginRequest:'Entering Z1',CharacterSelectInfoRequest:'Character selection',
    LoginRequest:'Login received',ServerListRequest:'Server list requested','ready on loopback':p.coop?'Private host ready':'Local server ready'};
  events.unshift({at:Date.now(),text:names[event]||event});
  if(events.length>40)events.length=40;
  console.log(new Date().toISOString(),event);report();
}
async function ready() {
  for(let n=0;n<100;n++){
    if(zone._ready&&socketCheck(process.pid,true,p.coop,parallelSolo)) {
      console.log('Loopback sockets',endpoints(process.pid,parallelSolo));return;
    }
    await wait(150);
  }
  throw Error('Zone or login listener not ready');
}
function setupEnv() {
  // Drop unrelated database, telemetry, public server and gameplay overrides.
  const keep=/^(SYSTEMROOT|WINDIR|TEMP|TMP|COMSPEC|SYSTEMDRIVE|PROCESSOR_ARCHITECTURE|NUMBER_OF_PROCESSORS|PATHEXT|USERPROFILE|LOCALAPPDATA)$/i;
  for(const k of Object.keys(process.env))if(!keep.test(k))delete process.env[k];
  Object.assign(process.env,{
    PATH:path.dirname(process.execPath)+';'+path.join(process.env.SystemRoot,'System32'),
    APPDATA:p.world,HOME:p.world,CONFIG_PATH:p.config,WORLD_ID:'2',
    SERVER_BIND_ADDRESS:'127.0.0.1',SERVER_BIND_ADDRESS_V6:'::1',SOLO_PLAY_IP:'127.0.0.1',
    DISABLE_DEFAULT_SOLO_ITEMS:'true',FORCE_DISABLE_WS:'1',DISABLE_PLUGINS:'1',ENABLE_SAVES:'true',ELASTIC_APM_ACTIVE:'false'
  });
  process.chdir(runtime);
}
async function stop() {
  if(state!=='ready')return;
  if(counts(zone._clients)||counts(zone._characters)||bridge?.active){
    notice('waiting for player disconnect');return;
  }
  clearInterval(watchdog);
  state='stopping';notice('saving before shutdown');
  try {
    await bridge?.stop();
    debug?.stop();
    await login.stop();
    await zone.accountInventoriesManager.flushLocal?.();
    await drain();
    await zone.saveWorld();
    await drain();
    await zone.stop();
    checkWorld(p.world,{allowNew:false});
    snapshot(p,'shutdown',lease);
    state='stopped';notice('world saved, services stopped');
    release(p,lease);lease=null;
    process.exit(0);
  } catch(e) {fatal(e,true);}
}
function fatal(err,dirty=false) {
  console.error('HOST ERROR',err?.stack||String(err));
  if(lease) {
    errors++;state='failed';
    try {notice('error: '+String(err?.message||err).split('\n')[0]);}catch{}
    if(!dirty && !zone?._ready)try{release(p,lease);}catch{}
  }
  process.exit(1);
}
async function main() {
  lease=acquire(p,'server');report();
  if(p.coop&&fs.existsSync(path.join(p.state,'access-change.lock')))throw Error('Finish editing friend access before starting your server.');
  checkRuntime();checkConfig(p);
  const existing=endpoints(process.pid,parallelSolo);if(existing.length)throw Error('UDP ports already in use: '+JSON.stringify(existing));
  const existingWorld=validateForStart(p);
  if(!existingWorld.fresh||existingWorld.characters)snapshot(p,'startup',lease);
  setupEnv();
  const server=require('./server.cjs').library();
  const {DEFAULT_CRYPTO_KEY}=require(path.join(runtime,'out/utils/constants.js'));
  const Zone=server.ZoneServer2016;
  const {WorldDataManager}=require(path.join(runtime,'out/servers/ZoneServer2016/managers/worlddatamanager.js'));
  guardSaves(WorldDataManager,p);
  server.Utils.setupAppDataFolder();
  login=new server.LoginServer(ports.login,'');
  login._protocol=new server.LoginProtocol('LoginUdp_11');
  zone=new Zone(ports.zone,Buffer.from(DEFAULT_CRYPTO_KEY,'base64'),'',2,'','ClientProtocol_1080');
  assert(login._soloMode && zone._soloMode && zone.enableWorldSaves,'Solo mode required');
  assert.equal(zone.worldSaveVersion,2,'Incompatible world format');
  assert.equal(path.resolve(server.Utils.getAppDataFolderPath()),path.join(p.world,'h1emu'));
  drain=serializeSaves(zone,p,summary=>{lastSave=Date.now();notice('saved '+summary.characters+' character(s)');});
  for(const event of ['OnServerReady','OnLoadedCharacterData','OnSentCharacterData','OnClientFinishedLoading','OnPlayerRespawned','OnPlayerDied','OnPlayerDisconnected']) {
    zone.hookManager.hook(event,c=>{
      if(event==='OnClientFinishedLoading'){
        if(!c||preparing.has(c))return;
        preparing.add(c);
      }
      if(event==='OnPlayerDisconnected')exited=Date.now();
      notice(event);
    });
  }
  for(const key of ['LoginRequest','ServerListRequest','CharacterSelectInfoRequest','CharacterCreateRequest','CharacterLoginRequest']) {
    const original=login[key]?.bind(login);
    if(original)login[key]=async(...args)=>{notice(key);return original(...args);};
  }
  zone.on('login',()=>{joined=Date.now();notice('zone login');});
  zone._gatewayServer.worker.on('error',e=>fatal(e,true));
  process.on('unhandledRejection',e=>{errors++;console.error('Unhandled rejection',e?.stack||e);});
  process.on('uncaughtException',e=>fatal(e,true));
  for(const signal of ['SIGINT','SIGTERM','SIGBREAK']){
    process.removeAllListeners(signal);
    process.on(signal,()=>{if(state==='ready')void stop();});
  }
  notice('loading Z1');
  await zone.start();
  const readyHandler=zone._packetHandlers.ClientIsReady.bind(zone._packetHandlers);
  zone._packetHandlers.ClientIsReady=(...args)=>{notice('Client ready for world data');return readyHandler(...args);};
  const logoutHandler=zone._packetHandlers.ClientLogout.bind(zone._packetHandlers);
  zone._packetHandlers.ClientLogout=(server,client,packet)=>{
    // Observe the request separately from a transport loss or an ordinary
    // exit. Always leave the original client's logout handling in charge.
    if(client?.character&&!zone.survivalTime.entered(client)){
      if(!p.coop||client.loginSessionId==='host')lastEarlyLogout=Date.now();
      notice('Client requested logout before entering the world');
    }
    return logoutHandler(server,client,packet);
  };
  require('./players.cjs').installPlayers(zone,login,p);
  debug=require('./debug.cjs').tools(zone,p,lease.id);
  if(p.coop) {
    bridge=require('./private.cjs').privateGateway(p,lease.id,bind,debug,{publicIp});
    require('./players.cjs').privateRoster(login,zone,p,bridge);
    await bridge.start();
    notice(publicIp?'Internet hosting selected. Forward TCP 31117.':'LAN or private network only');
  }
  if(p.lab){
    require('../Tests/observe.cjs')(zone,p,lease.id);
    require('../Tests/slots.cjs')(login,zone,p);
  }
  await login.start();
  await ready();
  state='ready';notice('ready on loopback');
  watchdog=setInterval(async()=>{
    if(state!=='ready')return;
    // The original client sends multiple loading packets. Count a player
    // and record arrival only after the released character is usable.
    for(const c of Object.values(zone._clients)){
      if(!entered.has(c)&&zone.isInWorld(c)){
        entered.add(c);loaded=Date.now();notice('Entered the world');
      }
    }
    report();
    const file=path.join(p.state,'stop-'+lease.id+'.json');
    if(fs.existsSync(file)&&read(file).id===lease.id) {
      if(bridge?.active||counts(zone._clients)||counts(zone._characters)){
        fs.unlinkSync(file);notice('Stop cancelled. Players connected.');return;
      }
      await stop();
    }
  },1000);
}
main().catch(e=>fatal(e));
