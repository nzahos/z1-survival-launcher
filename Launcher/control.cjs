'use strict';
// One-shot management commands and a Play session supervisor. The dashboard
// may close at any time. It never owns a game process or an open save file.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {spawn}=require('node:child_process'),{setTimeout:delay}=require('node:timers/promises');
const {root,paths,stamp,read,write,alive,acquire,release,checkWorld,validateForStart,snapshot,restore,verifySnapshot}=require('./world.cjs');
const {node,working,tasks,checkRuntime,checkClient,checkSteam,checkConfig,gamePorts,endpoints,socketCheck}=require('./checks.cjs');
const args=process.argv.slice(2);
const lab=args.includes('--lab'),coop=args.includes('--coop');
assert(!(lab&&coop),'Select a single world.');
const selector=require('./worlds.cjs');
const p=selector.selected(lab?'lab':coop?'coop':false,args);
const profile=lab?'lab':coop?'coop':'solo';
const bind=args.find(a=>a.startsWith('--bind='))?.slice(7);
const gate={state:p.state,lock:path.join(p.state,'operation.json')};
const fileIfPresent=f=>{try{return read(f);}catch(e){if(e.code!=='ENOENT')throw e;return null;}};
const job=args.find(a=>a.startsWith('--job='));
if(job&&!/^--job=[0-9a-f]{32}$/.test(job))throw Error('Invalid operation ID');
const receipt=job?path.join(p.state,job.slice(6)+'.job.json'):null;
const command=args[0]||'status';
const log=path.join(p.logs,'launcher-'+stamp()+'.log');
const silent=['status','list'].includes(command);
function message(text,stage='working') {
  const str=String(text).trim();
  if(!silent)fs.appendFileSync(log,new Date().toISOString()+' '+str+'\n');
  if(receipt)write(receipt,{stage,text:str,at:Date.now(),command,log:path.basename(log)});
  else console.log(str);
}
function active() {
  const owner=fileIfPresent(p.lock);
  if(!owner)return null;
  if(!lab&&!coop&&(owner.worldKey??'main')!==(p.key??'main'))throw Error('A different solo world is active. Wait for it to finish saving.');
  if(!alive(owner.pid))throw Error('Unclean shutdown. Open the recovery instructions in INSTALLATION.md. The saved world is still in place.');
  if(owner.mode!=='server')throw Error('World busy with '+owner.mode+'. Try again when it finishes.');
  return owner;
}
function readStatus(owner,strict=true) {
  const s=fileIfPresent(p.status);
  if(!s||s.id!==owner.id||s.pid!==owner.pid) {
    if(strict)throw Error('Waiting for this server to publish its status.');
    return null;
  }
  if(s.state==='failed'||s.saveFailed)throw Error(s.saveFailed?'Save failed. Preserve the backup and review Logs.':s.phase);
  if(strict && Date.now()-s.updated>15000)throw Error('The server has stopped responding. See Logs. No processes were terminated.');
  return s;
}
async function exclusive(action,waitForGate=false) {
  const until=Date.now()+(waitForGate?100000:0);
  let key;
  for(;;) {
    try {key=acquire(gate,command);break;}
    catch(e) {
      const o=fileIfPresent(gate.lock);
      if(o&&!alive(o.pid)) {
        // This lease only guards an outstanding control request. The separate
        // world lease is never automatically reclaimed.
        const retired=gate.lock+'.interrupted-'+stamp();
        if(fileIfPresent(gate.lock)?.id===o.id)fs.renameSync(gate.lock,retired);
        continue;
      }
      if(Date.now()>=until)throw e;
      await delay(300);
    }
  }
  try{return await action();}finally{release(gate,key);}
}
function withoutGame(purpose) {
  if(tasks('H1Z1.exe').length)throw Error('Just Survive is open. Exit the game before '+purpose+'.');
}
function startProcess(exe,argv,cwd,basename,game=false) {
  const out=fs.openSync(basename+'.out.log','wx'),err=fs.openSync(basename+'.err.log','wx');
  try {
    const child=spawn(exe,argv,{cwd,detached:!game,windowsHide:!game,
      stdio:['ignore',out,err],shell:false});
    let failure=null;
    child.on('error',e=>{failure=e;});
    return {child,error:()=>failure};
  } finally {fs.closeSync(out);fs.closeSync(err);}
}
let publicIp=null;
async function start() {
  let owner=active(),launch;
  checkRuntime();checkConfig(p);
  if(!owner) {
    if(coop&&!require('./private.cjs').validBind(bind))throw Error('Select a private network and start the host first.');
    validateForStart(p);
    const parallelSolo=command==='on-demand'&&!coop&&!lab&&fs.existsSync(paths('coop').lock);
    const {login,zone}=gamePorts(parallelSolo);
    const busy=endpoints(-1,parallelSolo);
    if(busy.length)throw Error('Another process is already using UDP '+login+' or '+zone+'. It was left running.');
    message('Starting the Z1 server on this computer…');
    const base=path.join(p.logs,'host-'+stamp());
    launch=startProcess(node,[path.join(__dirname,'host.cjs'),...(p.key?['--world='+p.key]:[]),...(parallelSolo?['--parallel-solo']:lab?['--lab']:coop?['--coop','--bind='+bind,...(publicIp?['--public-ip='+publicIp]:[])]:[])],root,base);
    launch.child.unref();
    launch.basename=path.basename(base);
  } else message('Checking the running server…');
  const until=Date.now()+95000;
  while(Date.now()<until) {
    if(launch?.error())throw launch.error();
    const candidate=fileIfPresent(p.lock);
    if(launch && candidate && candidate.pid!==launch.child.pid)throw Error('A separate server started during launch. Try again.');
    if(!owner&&candidate)owner=candidate;
    if(owner&&candidate&&owner.id!==candidate.id)throw Error('The server instance changed during startup.');
    if(owner) {
      const s=readStatus(owner,false);
      if(s?.state==='stopping')throw Error('The server is saving and stopping. Try Launch Game after it finishes.');
      if(s?.state==='ready' && Date.now()-s.updated<12000 && alive(owner.pid)&&candidate) {
        const parallelSolo=!coop&&!lab&&s.parallelSolo===true;
        socketCheck(owner.pid,false,coop,parallelSolo);
        return {owner,auto:!!launch,parallelSolo};
      }
    }
    if((launch&&launch.child.exitCode!==null)||(owner&&!alive(owner.pid))) {
      const detail=fileIfPresent(p.status);
      throw Error('Server startup failed. '+(detail?.state==='failed'?detail.phase+' ':'')+'See '+(launch?.basename||'the server')+'.err.log');
    }
    await delay(200);
  }
  throw Error('The server did not reach readiness in 95 seconds. Inspect Logs before retrying.');
}
async function empty(owner) {
  const until=Date.now()+95000;
  while(Date.now()<until) {
    if(fileIfPresent(p.lock)?.id!==owner.id)throw Error('Server instance changed while waiting for logout.');
    const s=readStatus(owner);
    if(s.guests)throw Error('Guests are still connected. Wait for them to exit before stopping the server.');
    if(!s.clients&&!s.players&&(!s.exited||s.lastSave>=s.exited))return s;
    await delay(400);
  }
  throw Error('Still waiting for the character to disconnect and save. The server remains open. Check Logs.');
}
// Windows may keep a just-exited image in Tasklist for a few seconds.
// Only the automatic, instance-bound release can wait. A manual stop
// still refuses an open game immediately. Never terminate a process.
async function waitForExit(isOpen=()=>tasks('H1Z1.exe').length,sleep=delay){
  for(let i=0;i<60&&isOpen();i++)await sleep(250);
  if(isOpen())throw Error('H1Z1 is still open. The solo server was left running.');
}
async function stop(expected=null) {
  const owner=active();
  if(!owner)return;
  if(expected&&expected.id!==owner.id)throw Error('The server changed. The new process was left alone.');
  if(expected)await waitForExit();
  else withoutGame('stopping the server');
  const status=await empty(owner);
  withoutGame('stopping the server');
  if(active()?.id!==owner.id)throw Error('The server instance changed during logout.');
  if(!['ready','stopping'].includes(status.state))throw Error('Server is still starting. Wait until it is ready.');
  message('Saving the world and verifying a backup…','saving');
  if(status.state==='ready') {
    socketCheck(owner.pid,false,coop,!coop&&!lab&&status.parallelSolo===true);
    write(path.join(p.state,'stop-'+owner.id+'.json'),{id:owner.id});
  }
  const until=Date.now()+95000;
  while(Date.now()<until) {
    const current=readStatus(owner,false);
    if(current?.phase==='Stop cancelled. Players connected.')throw Error(current.phase);
    if(!alive(owner.pid)) {
      if(current?.state==='stopped'&&!fileIfPresent(p.lock)) {
        checkWorld(p.world,{allowNew:false});return;
      }
      throw Error('The server exited without confirming a clean save. See Logs.');
    }
    await delay(300);
  }
  throw Error('Still waiting for a clean save. No process was forced to exit.');
}
function checkNoSession() {
  withoutGame('launching another session');
  const s=fileIfPresent(p.session);
  if(s?.live&&alive(s.monitor))throw Error('The previous session is finishing its save. Please wait.');
}
async function launchClient(owner,slot) {
  socketCheck(owner.pid,false,coop);
  const launcher=path.join(root,'H1Z1 Launcher.exe');
  if(!fs.existsSync(launcher))throw Error('Build the desktop launcher first.');
  const base=path.join(p.logs,'client-'+stamp());
  const game=startProcess(launcher,['--launch',profile,slot,owner.id],root,base,true).child;
  const result=new Promise(resolve=>{
    game.once('error',e=>resolve({error:e.message}));
    game.once('exit',(code,signal)=>resolve({code,signal}));
  });
  await new Promise((resolve,reject)=>{game.once('spawn',resolve);game.once('error',reject);});
  return {game,result};
}
async function openGame() {
  checkNoSession();
  message('Checking the 2016 client and Steam…');
  checkSteam();checkClient();
  const session=await start();
  try {
    const status=coop?readStatus(session.owner):await empty(session.owner);
    if(status.state!=='ready')throw Error('Server is no longer ready.');
    checkNoSession();checkSteam();
    const began=Date.now();
    message('Opening Just Survive…');
    const {game,result}=await launchClient(session.owner,'host');
    const details={id:session.owner.id,live:true,monitor:process.pid,pid:game.pid,began,auto:session.auto};
    write(p.session,details);
    message('Select your character and enter Z1. Exit through the game menu to save.','playing');
    return {...session,game,details,result};
  } catch(e) {
    if(session.auto&&!tasks('H1Z1.exe').length)await stop(session.owner);
    throw e;
  }
}
async function play() {
  const session=await exclusive(openGame),{details,owner}=session;
  let loaded=false,lastPhase='',reportedProblem='',warned=false,second,startedPair=false,pairReady=false;
  const poll=()=>{
    try {
      const s=readStatus(owner);
      if(s.phase!==lastPhase) {
        fs.appendFileSync(log,new Date().toISOString()+' '+s.phase+'\n');lastPhase=s.phase;
      }
      const list=(lab||coop)?fileIfPresent(path.join(p.state,'players.json')):null;
      const players=list?.server===owner.id&&Date.now()-list.at<3000?list.players:[];
      if(!loaded&&(lab||coop?players.some(v=>v.slot==='host'&&v.inWorld):s.loaded>=details.began)) {
        loaded=true;
        message('Connected to the Z1 survival world.','connected');
      } else if(!loaded&&!warned&&Date.now()-details.began>90000&&!s.joined&&s.phase==='ready on loopback') {
        warned=true;message('No client login yet. Check Steam and the game window.','attention');
      }
      if(command==='pair'&&!startedPair&&players.some(v=>v.slot==='host'&&v.ready)) {
        startedPair=true;
        message('First survivor joined. Opening the second client…','playing');
        second=launchClient(owner,'second').then(v=>v.result).catch(e=>({error:e.message}));
      }
      if(command==='pair'&&!pairReady&&players.length===2) {
        pairReady=true;message('Both survivors connected. Meet-up runs when both are alive and on foot.','connected');
      }
    } catch(e) {
      if(reportedProblem!==e.message){reportedProblem=e.message;message(e.message,'attention');}
    }
  };
  const interval=setInterval(poll,800);
  const exit=await session.result;
  if(second) {
    message('Waiting for both test windows to close…','playing');
    const other=await second;
    if(other.error||other.code!==0)exit.error=other.error||'second client exit '+other.code;
  }
  startedPair=true;
  clearInterval(interval);poll();
  fs.appendFileSync(log,new Date().toISOString()+' Client exit '+JSON.stringify(exit)+' enteredWorld='+loaded+'\n');
  message('Game closed. Waiting for the character save…','saving');
  try {
    await exclusive(async()=>{
      const current=active();
      if(!current||current.id!==owner.id)throw Error('The original server stopped unexpectedly. Check the last backup.');
      if(!coop)await empty(owner);
      else if(!session.auto) {
        const until=Date.now()+95000;
        while(Date.now()<until) {
          const host=readStatus(owner);
          if(!host.localPresent&&(!host.exited||host.lastSave>=host.exited))return;
          await delay(300);
        }
        throw Error('Still waiting for local logout. The private server remains running.');
      }
      if(session.auto)await stop(owner);
    },true);
  } finally {
    write(p.session,{...details,live:false,ended:Date.now(),...exit,loaded});
  }
  if(exit.error||exit.code!==0)throw Error('The client exited unexpectedly ('+(exit.error||exit.code||exit.signal)+'). See Logs.');
  if(!loaded)return 'Game closed before entering Z1. If Steam offers the public version, cancel the install and check Logs.';
  if(command==='pair'&&!pairReady)return 'Test saved. Both players did not finish logging in together.';
  return session.auto?'World saved. Backup verified. Server stopped.':'Character saved. Your manually started server is still running.';
}
function offline(mode,action) {
  if(active())throw Error('Stop the server first to make sure the save files are idle.');
  const key=acquire(p,mode);
  try{return action(key);}finally{release(p,key);}
}
async function run() {
  publicIp=require('./private.cjs').advertisedAddress(args);
  if(publicIp&&(!['start','restart'].includes(command)||!require('./private.cjs').validBind(bind)))
    throw Error('Select a local IPv4 adapter before starting Internet hosting.');
  switch(command) {
    case 'play':return play();
    case 'pair':assert(lab,'Two local windows require the test world.');return play();
    case 'meet':{
      assert(lab);const owner=active();
      if(!owner||readStatus(owner).clients!==2)throw Error('Wait for both test players to enter the world.');
      write(path.join(p.state,'meet-now.json'),{server:owner.id,id:require('node:crypto').randomUUID()});
      return 'Meet-up requested.';
    }
    case 'status':{
      const owner=active();
      return JSON.stringify(owner?readStatus(owner):{state:'stopped'});
    }
    case 'list':return JSON.stringify(fs.readdirSync(p.backups).filter(n=>/^\d{4}-.*Z-[a-f\d]{8}-(manual|startup|shutdown|before-restore|recovery)$/.test(n)).sort().reverse());
    case 'preflight':checkRuntime();checkConfig(p);return 'Portable server verified.';
    case 'check':checkRuntime();checkConfig(p);checkClient();checkSteam();return 'The historical client, server, configuration and Steam checks passed.';
    case 'on-demand':return exclusive(async()=>{
      assert(!lab&&!coop);
      const result=await start();
      return JSON.stringify({id:result.owner.id,auto:result.auto,parallelSolo:result.parallelSolo});
    });
    case 'release':return exclusive(async()=>{
      assert(!lab&&!coop&&/^[a-f0-9-]{36}$/.test(args[1]));
      await stop({id:args[1]});return 'World saved. Backup verified. Server stopped.';
    });
    case 'start':return exclusive(async()=>{await start();return 'Z1 is ready. This server will stay on until you stop it.';});
    case 'stop':return exclusive(async()=>{await stop();return 'Server stopped. Your world is safe to back up.';});
    case 'restart':return exclusive(async()=>{await stop();await start();return 'Server restarted. Z1 is ready.';});
    case 'backup':return exclusive(()=>offline('backup',key=>{
      checkWorld(p.world,{allowNew:false});snapshot(p,'manual',key);return 'World and settings backed up. All file hashes match.';
    }));
    case 'restore':return exclusive(()=>offline('restore',key=>{
      if(!args[1]||args[1].startsWith('--'))throw Error('Choose a backup first.');
      restore(p,args[1],key);return 'Restore verified. The previous world is saved in Backups.';
    }));
    case 'verify':verifySnapshot(p,args[1]);return 'All backup files verified.';
    case 'recover':return exclusive(()=>{
      const o=fileIfPresent(p.lock);
      if(!o||alive(o.pid)||o.mode!=='server')throw Error('No abandoned server lease found.');
      withoutGame('recovery');
      const last=fileIfPresent(p.status);
      assert.equal(endpoints(-1,!coop&&!lab&&last?.id===o.id&&last.parallelSolo===true).length,0,'Ports are occupied');
      const lost=o.worldKey?selector.library().resolve(o.worldKey):p;
      validateForStart(lost);checkWorld(lost.world,{allowNew:false});
      snapshot(lost,'recovery',o);
      assert.equal(read(p.lock).id,o.id);
      fs.renameSync(p.lock,p.lock+'.recovered-'+stamp());
      return 'The interrupted save was preserved. Inspect the recovery copy and the previous verified backup before playing.';
    });
    default:throw Error('Unknown command. Use play, check, status, start, stop, restart, backup, list, verify, restore or recover.');
  }
}
module.exports={startProcess,waitForExit};
if(require.main===module)run().then(result=>message(result,'done')).catch(e=>{
  try {fs.appendFileSync(log,new Date().toISOString()+' '+(e.stack||e)+'\n');message(e.message||String(e),'error');}
  catch{console.error(e.message||e);}
  process.exitCode=1;
});
