'use strict';
// A loopback login service for the original LoginUdp_11 character screen.
// The embedded save library uses a dedicated local Play action. Multiplayer
// keeps the original survivor screen, creation and Join Game requests.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {once}=require('node:events'),{spawn}=require('node:child_process'),{randomUUID}=require('node:crypto');
const {setTimeout:delay}=require('node:timers/promises');
const {root,runtime,read,write,paths,alive}=require('./world.cjs');
const {sameGuid}=require('./players.cjs');
const friends=require('./friends.cjs');
const {library,survivor}=require('./worlds.cjs');
const {node,checkRuntime,gamePorts,endpoints}=require('./checks.cjs');
const readIf=f=>{try{return read(f);}catch(e){if(e.code==='ENOENT')return null;throw e;}};
const send=obj=>process.stdout.write('Z1UI '+JSON.stringify(obj)+'\n');
const log=text=>console.log(new Date().toISOString(),text);
const safeName=n=>Array.from(String(n||'').normalize('NFC').replace(/[^\p{L}\p{N} _'.-]/gu,'').trim()).slice(0,40).join('');
const avatar=c=>({id:c.characterId,name:c.characterName,model:c.actorModelId,gender:c.gender});
function view(p){
  const owner=readIf(p.lock),v=readIf(p.status);
  const correct=!owner||p.coop||(owner.worldKey??'main')===(p.key??'main');
  const online=correct&&owner&&v&&owner.id===v.id&&owner.pid===v.pid&&Date.now()-v.updated<13000&&v.state==='ready'&&!v.saveFailed&&alive(owner.pid);
  const roster=readIf(path.join(p.world,'h1emu','single_player_characters2016.json'))||[];
  const mine=p.coop?roster.find(v=>v.privateSlot==='host'):roster[0];
  const waitSeconds=online&&p.coop?v.waitSeconds||0:0;
  return {id:p.coop?2:1,owner:owner?.id,available:!!online&&!waitSeconds,waitSeconds,occupied:!!owner,online:!!online,
    total:online?v.inWorld:0,capacity:p.coop?v?.capacity??8:1,name:p.coop?'My private server':'Single player',
    avatar:mine&&avatar(mine),paired:true,password:!!online&&p.coop&&readIf(path.join(p.state,'invitations.json'))?.password===true};
}
function remote(row){
  assert(Number.isInteger(row.id)&&row.id>=100&&row.id<2147483647);
  const name=safeName(row.name)||'Saved server',info=row.info;
  const online=info?.version===1&&info.build===1537083&&friends.valid(info.capacity)&&friends.valid(info.total)&&(!info.capacity||info.total<=info.capacity);
  const waitSeconds=online&&Number.isInteger(info.waitSeconds)?Math.min(61,Math.max(0,info.waitSeconds)):0;
  const password=online&&info.password===true;
  const paired=online&&!info.banned&&(info.paired===true||info.direct===true&&info.fresh===true&&!password),available=paired&&!waitSeconds&&!info.taken&&(!info.capacity||info.total<info.capacity)&&
    Number.isInteger(info.available)&&info.available>0&&info.available<=friends.available(info.capacity,0);
  const a=info?.avatar;
  const player=paired&&info.paired===true&&a&&sameGuid(a.id,a.id)&&safeName(a.name)&&Number.isInteger(a.model)&&['1','2'].includes(String(a.gender))?
    {id:a.id,name:safeName(a.name),gender:a.gender,model:a.model}:null;
  return {id:row.id,name,paired,password,online,available,waitSeconds,avatar:player,total:online?info.total:0,capacity:online?info.capacity:8,full:online&&info.available===0&&!info.taken};
}
// A reserved seat is usable by the same live, paired connection only.
// Discovery still owns the online state and the server's actual player count.
function withRoute(row,route){
  if(!route||!row.online||!row.paired||row.capacity&&row.total>=row.capacity)return row;
  if(row.id<100&&(row.id!==2||row.owner!==route.owner))return row;
  return {...row,available:true,full:false,waitSeconds:0};
}
function rowFor(entry){
  const sample=require(path.join(runtime,'data/2016/sampleData/single_player_server.json'));
  const {online,available,total,capacity,id,paired}=entry;
  const flag=!online?'Offline':entry.full||capacity&&total>=capacity?'Full':!paired?(entry.password?'Locked':'Select'):entry.waitSeconds?'Wait '+entry.waitSeconds+'s':!available?'Busy':'';
  const compact=total+' online';
  const label=online?(capacity>=100000||!capacity&&total>=10000000?
    compact.length+(flag?flag.length+2:0)>22?String(total):compact:total+'/'+(capacity||'Open')):'Offline';
  // Reserve space for the count even for long or double-width aliases.
  const lock=entry.password?' [PW]':'';
  const decorated='  '+label+lock+(online&&flag?'  '+flag:'');
  const suffix=decorated.length<=25?decorated:'  '+total+lock+(flag?' '+flag.replace(/^Wait /,''):'');
  const budget=Math.max(3,Math.min(19,28-suffix.length));
  let used=0,title='';
  for(const ch of entry.name){
    const cost=ch.codePointAt(0)>=0x2e80?2:1;
    if(used+cost>budget){title=Array.from(title).slice(0,-1).join('')+'…';break;}
    used+=cost;title+=ch;
  }
  const hint=!online?'Offline':entry.full?'Server full':!paired?entry.password?'Enter password in Multiplayer':'Select in Multiplayer':entry.waitSeconds?'Next join in '+entry.waitSeconds+'s':!available?'Currently in use':total+(total===1?' player':' players')+' in game';
  const pct=online&&capacity?Math.round(total*100/capacity):0;
  return {...sample,serverId:id,nameId:0,descriptionId:0,name:title+suffix,
    description:entry.name+(entry.password?'  /  Password protected':'')+'  /  '+hint,allowedAccess:available,locked:!available,serverState:online?2:0,
    populationLevel:0,populationData:sample.populationData.replace(/PctCap="\d+"/,'PctCap="'+pct+'"').replace('Rulesets="Permadeath"','Rulesets="Survival"')};
}
function listings(extra=[],selected=paths()) {
  const solo=view(selected),host=view(paths('coop')),lab=readIf(paths('lab').lock);
  solo.online=solo.available=(!solo.occupied||solo.online)&&!lab;
  const all=[solo];
  if(host.occupied)all.push(host);
  for(const item of extra)all.push(remote(item));
  return all;
}
function characters(rows) {
  return rows.filter(r=>r.avatar&&r.paired).map(r=>({
    serverId:r.id,characterId:r.avatar.id,payload:{name:r.avatar.name,modelId:r.avatar.model,gender:r.avatar.gender}
  }));
}
async function control(command,arg,key) {
  const p=paths(),job=randomUUID().replaceAll('-','');
  const child=spawn(node,[path.join(__dirname,'control.cjs'),command,...(arg?[arg]:[]),...(key?['--world='+key]:[]),'--job='+job],{
    cwd:root,windowsHide:true,stdio:'ignore'
  });
  const [code]=await once(child,'exit');
  const receipt=readIf(path.join(p.state,job+'.job.json'));
  if(code!==0||receipt?.stage!=='done')throw Error(receipt?.text??'Server operation failed');
  return receipt.text;
}
function configure(login,getRows,connect,onChange,onFailure=()=>{}){
  const {backend,encodeServers}=require('./peer.cjs');
  const protocol=login._protocol2016;
  if(protocol){
    const original=protocol.pack.bind(protocol);
    protocol.pack=(name,payload)=>name==='ServerListReply'||name==='ServerUpdate'?
      encodeServers(name,payload):original(name,payload);
  }
  const clients=new Set(),pending=new Set(),guests=new Map();
  let shutting=false;
  // The local control process lives for one game's lifetime. An authenticated
  // client may sit in the stock character list while the player adds a server
  // in Multiplayer or waits for a friend. Retain only that local UI connection longer.
  // All guests, game sessions and unfinished logins keep their normal timeout.
  const extended=new WeakSet();
  function retainLocalMenu(c){
    const transport=login._soeServer;
    if(extended.has(c)||!c.lastKeepAliveTimer||!transport||
       !['127.0.0.1','::1'].includes(c.address)||login.clients.get(c.soeClientId)!==c||
       transport.getSoeClient(c.soeClientId)!==c)return;
    extended.add(c);
    clearTimeout(c.lastKeepAliveTimer);
    c.lastKeepAliveTimer=setTimeout(()=>{
      if(transport.getSoeClient(c.soeClientId)===c)transport.emit('disconnect',c);
    },30*60*1000);
    c.lastKeepAliveTimer.unref();
  }
  let last=[],sent='',published='';
  function refresh(force=false){
    // Starting a world reserves the local ports before it reports ready.
    // Do not send an offline/reselection event in the middle of Join Game.
    if(shutting||pending.size)return;
    const rows=getRows(),info=rows.map(rowFor),results=characters(rows);
    const serial=JSON.stringify([info,results]);
    if(force||sent!==serial) {
      for(const c of clients){
        if(!login.clients.has(c.soeClientId)){clients.delete(c);continue;}
        const changed=last.length!==info.length||info.some((v,i)=>last[i].serverId!==v.serverId);
        if(changed||force)login.sendData(c,'ServerListReply',{servers:info});
        else info.forEach((row,i)=>{
          // A partial scan can update one server among dozens. Avoid sending
          // the other rows or disturbing the selected survivor each time.
          if(JSON.stringify(last[i])!==JSON.stringify(row))login.sendData(c,'ServerUpdate',row);
        });
        if(changed||force||published!==JSON.stringify(results))
          login.sendData(c,'CharacterSelectInfoReply',{status:1,canBypassServerLock:false,characters:results});
      }
      sent=serial;last=info;published=JSON.stringify(results);
    }
  }
  function forget(id){
    const old=guests.get(id);
    guests.delete(id);old?.close();
  }
  const logout=login.Logout.bind(login);
  login.Logout=c=>{
    clients.delete(c);
    for(const [id,peer] of guests)if(peer.client===c){peer.close();guests.delete(id);}
    return logout(c);
  };
  login.ServerListRequest=async c=>{
    if(c.gameVersion!==2)return;
    retainLocalMenu(c);
    const list=getRows();clients.add(c);last=list.map(rowFor);
    login.sendData(c,'ServerListReply',{servers:last});sent=JSON.stringify([last,characters(list)]);published=JSON.stringify(characters(list));
    onChange('The original server list opened.');
  };
  login.CharacterSelectInfoRequest=async c=>{
    if(c.gameVersion!==2)return;
    retainLocalMenu(c);clients.add(c);
    login.sendData(c,'CharacterSelectInfoReply',{status:1,canBypassServerLock:false,characters:characters(getRows())});
    onChange('Choose a server and survivor in H1Z1.');
  };
  login.CharacterDeleteRequest=async(c,m)=>login.sendData(c,'CharacterDeleteReply',{characterId:m.characterId,status:0,payload:'Saved survivors are protected.'});
  async function handle(c,msg,create){
    const response=create?'CharacterCreateReply':'CharacterLoginReply';
    const fail=()=>login.sendData(c,response,create?{status:0,characterId:'0x0'}:{
      status:0,characterId:msg.characterId,serverId:msg.serverId,unknownDword2:0,applicationData:{serverAddress:'',serverTicket:'',encryptionKey:Buffer.alloc(0),guid:'0x0',characterName:''}});
    if(c.gameVersion!==2)return fail();
    if(shutting||pending.has(c))return;
    pending.add(c);
    let connection,attempt=0;
    try{
      const rows=getRows(),requested=rows.find(r=>r.id===msg.serverId);
      const matches=!create&&msg.serverId===0?rows.filter(r=>sameGuid(r.avatar?.id,msg.characterId)):[];
      if(matches.length>1)throw Error('Select the intended server before joining this survivor.');
      const row=requested||(matches.length===1&&matches[0]);
      if(row?.waitSeconds)throw Error('The private host can accept another join in '+row.waitSeconds+'s.');
      if(!row||!row.available)throw Error('Check this server in the main menu. Use Multiplayer to enter a password.');
      if(create&&row.avatar)throw Error('This server already has a saved survivor.');
      if(!create&&!sameGuid(row.avatar?.id,msg.characterId))throw Error('Mismatched survivor. Refresh the server list.');
      onChange(create?'Preparing survivor creation…':'Join Game requested. Contacting the selected world…');
      const ports=await connect(row,create);
      if(shutting)return false;
      attempt=row.id;
      // A guest slot uses a single login socket on the host. Preserve its
      // protocol sequence and session between creating and joining a survivor.
      const previous=guests.get(row.id);
      if(previous&&previous.client===c&&previous.port===ports.login) {
        guests.delete(row.id);
        connection=previous;
        connection.roster=await connection.call('CharacterSelectInfoRequest');
      }else {forget(row.id);connection=await backend(ports.login);}
      const roster=connection.roster.characters;
      if(create?roster.length!==0:!roster.some(v=>sameGuid(v.characterId,msg.characterId)))throw Error('The selected survivor changed. Refresh the server list.');
      const method=create?'CharacterCreateRequest':'CharacterLoginRequest';
      const answer=await connection.call(method,{...msg,serverId:1});
      if(answer?.status!==1)throw Error(create?'Character creation failed. Check the name and selected server.':'The server refused the login.');
      if(!create){
        assert.equal(answer.applicationData.serverAddress,'127.0.0.1:1117');
        answer.serverId=row.id;
        answer.applicationData.serverAddress='127.0.0.1:'+ports.zone;
      }
      if(create&&row.id!==1){
        const list=await connection.call('CharacterSelectInfoRequest');
        const result=list.characters.find(x=>sameGuid(x.characterId,answer.characterId));
        if(result&&row.id>=100)onChange('Guest survivor ready.',row.id,{id:result.characterId,name:result.payload.name,model:result.payload.modelId,gender:result.payload.gender});
        guests.set(row.id,{...connection,client:c,port:ports.login,roster:list});
        connection=null;
      }
      if(shutting)return false;
      onChange(create?'Survivor created.':'Entering the selected world…',row.id,create?{id:answer.characterId,name:msg.payload.characterName}:null);
      login.sendData(c,response,answer);
      return true;
    }catch(error){
      if(shutting)return false;
      if(attempt>=100){forget(attempt);onFailure(attempt);}
      onChange(error.message,0,null,true);try{fail();}catch{}return false;
    }
    finally{pending.delete(c);connection?.close();}
  }
  // A Play World press comes from the embedded page via the launcher's
  // private pipe. It can only target the sole authenticated local menu
  // connection and its selected on-disk solo roster, never a remote ID.
  // The backend supplies both the survivor ID and the normal zone ticket.
  async function playSolo(create,progress,live){
    const eligible=[...clients].filter(c=>c.gameVersion===2&&['127.0.0.1','::1'].includes(c.address)&&login.clients.get(c.soeClientId)===c);
    if(eligible.length!==1||pending.size||shutting)throw Error('Wait for the game menu and select Play World again.');
    const c=eligible[0],rows=getRows(),row=rows[0];
    if(rows.length!==1||row.id!==1||!row.available||!row.paired)throw Error('This world is busy. Wait for it to finish saving.');
    if(!!row.avatar===!!create)throw Error('The saved survivor changed. Open Single Player again.');
    const check=()=>{
      if(shutting||!live()||login.clients.get(c.soeClientId)!==c||!clients.has(c))throw Error('The game closed before the world opened.');
    };
    pending.add(c);
    let connection;
    try{
      const ports=await connect(row,false);check();
      progress('Opening your survivor…');
      connection=await backend(ports.login);check();
      let roster=connection.roster.characters;
      if(create){
        if(roster.length)throw Error('A survivor already lives here. Open Single Player again.');
        const born=await connection.call('CharacterCreateRequest',{serverId:1,unknown:0,payload:create});
        check();
        if(born?.status!==1)throw Error('Could not create this survivor. Check the name and try again.');
        roster=(await connection.call('CharacterSelectInfoRequest')).characters;check();
        if(roster.length!==1||!sameGuid(roster[0].characterId,born.characterId))throw Error('Cannot verify the new survivor.');
      }else if(roster.length!==1||!sameGuid(roster[0].characterId,row.avatar.id))throw Error('The saved survivor changed. Open Single Player again.');
      const current=getRows();
      if(current.length!==1||current[0].owner!==ports.owner||!sameGuid(current[0].avatar?.id,roster[0].characterId))
        throw Error('The selected world changed. Return to Single Player.');
      const id=roster[0].characterId;
      if(create)login.sendData(c,'CharacterSelectInfoReply',{status:1,canBypassServerLock:false,characters:characters(current)});
      progress('Entering Z1…');
      const reply=await connection.call('CharacterLoginRequest',{characterId:id,serverId:1,payload:{locale:'en_US',localeId:1,preferredGatewayId:0}});
      check();
      if(reply?.status!==1||!sameGuid(reply.characterId,id)||reply.applicationData?.serverAddress!=='127.0.0.1:1117')
        throw Error('The solo world refused this survivor.');
      reply.serverId=1;
      reply.applicationData.serverAddress='127.0.0.1:'+ports.zone;
      login.sendData(c,'CharacterLoginReply',reply);
      return ports;
    }finally{pending.delete(c);connection?.close();}
  }
  login.CharacterCreateRequest=(c,m)=>handle(c,m,true);
  login.CharacterLoginRequest=(c,m)=>handle(c,m,false);
  return {refresh,clients,forget,playSolo,get busy(){return pending.size!==0;},
    async stop(){
      shutting=true;
      while(pending.size)await delay(25);
      for(const peer of guests.values())peer.close();
      guests.clear();
    }};
}
module.exports={view,rowFor,remote,withRoute,listings,characters,configure,control};

async function main() {
  const scratch=path.join(root,'State','Menu');fs.mkdirSync(scratch,{recursive:true});
  const port=1125;
  for(const k of Object.keys(process.env))if(!/^(SYSTEMROOT|WINDIR|TEMP|TMP|COMSPEC|SYSTEMDRIVE|PROCESSOR_ARCHITECTURE|NUMBER_OF_PROCESSORS|PATHEXT|USERPROFILE|LOCALAPPDATA|PATH)$/i.test(k))delete process.env[k];
  Object.assign(process.env,{APPDATA:scratch,HOME:scratch,SERVER_BIND_ADDRESS:'127.0.0.1',SERVER_BIND_ADDRESS_V6:'::1',SOLO_PLAY_IP:'127.0.0.1',
    DISABLE_DEFAULT_SOLO_ITEMS:'true',FORCE_DISABLE_WS:'1',DISABLE_PLUGINS:'1',ELASTIC_APM_ACTIVE:'false'});
  checkRuntime();process.chdir(runtime);
  const lib=require(path.join(runtime,'h1z1-server.js'));
  const login=new lib.LoginServer(port,'');
  login._protocol=new lib.LoginProtocol('LoginUdp_11');
  let extra=[],auto='',closing=false,timer,connected=0,started=false;
  const waits=new Map();
  const routes=new Map();
  const saves=library();
  let focus=0,solo=paths(),playing=false,selectedKey,awaitingZone;
  const allRows=entries=>listings(entries,solo).map(r=>withRoute(r,routes.get(r.id)));
  const rows=()=>allRows(extra).filter(r=>!focus||r.id===focus);
  function setAddresses(entries){
    entries.forEach(remote);
    for(const id of routes.keys())if(id>=100&&!entries.some(r=>r.id===id))unlink(id,true);
    extra=entries;
    if(focus>=100&&!entries.some(r=>r.id===focus))focus=0;
  }
  function unlink(id,request=false){
    if(id<100||id===connected)return;
    routes.delete(id);menu.forget(id);
    waits.get(id)?.(null);
    if(request)send({op:'unlink',id});
  }
  function notify(text,id,player,error=false){
    log(text);
    if(text==='The original server list opened.'||text==='Choose a server and survivor in H1Z1.'||text==='Survivor created.'||error)
      send({op:'menu',visible:!connected&&!closing});
    else if(text==='Preparing survivor creation…'||text.startsWith('Join Game requested.'))send({op:'menu',visible:false});
    if(player?.model&&id>=100){
      const row=extra.find(r=>r.id===id);
      if(row?.info){row.info.avatar=player;row.info.paired=true;}
    }
    if(text.startsWith('Entering the selected world')){connected=id;awaitingZone=null;}
    send({op:'state',text,error,connected});
  }
  let working=Promise.resolve();
  async function connect(row){
    if(closing)throw Error('The game is closing.');
    if(row.id===1){
      if(!routes.has(1)||routes.get(1).owner!==row.owner) {
        notify('Starting your persistent solo world…');
        const v=JSON.parse(await control('on-demand',null,solo.key));
        if(v.auto){auto=v.id;selectedKey=solo.key;}
        routes.set(1,{...gamePorts(v.parallelSolo===true),owner:v.id});
      }
    }else if(row.id===2){
      routes.set(2,{...gamePorts(),owner:row.owner});
    }else if(!routes.has(row.id)){
      notify('Opening the private connection…');
      const ports=await new Promise((resolve,reject)=>{
        const timeout=setTimeout(()=>{waits.delete(row.id);reject(Error('Guest connection timed out.'));},15000);
        waits.set(row.id,result=>{clearTimeout(timeout);waits.delete(row.id);result?.login?resolve(result):reject(Error(result?.waitSeconds?'The next player can join in '+result.waitSeconds+'s.':'Unable to join. Check the server or enter its password in Multiplayer.'));});
        send({op:'connect',id:row.id});
      });
      routes.set(row.id,ports);
    }
    const route=routes.get(row.id);
    send({op:'selected',id:row.id,server:route.owner??''});
    return route;
  }
  const menu=configure(login,rows,row=>{
    const action=working.then(()=>connect(row));working=action.catch(()=>{});return action;
  },notify,id=>unlink(id,true));
  // This channel is private to the launcher. The game socket never accepts
  // a folder, world key, title, or file-management command.
  async function worlds(msg){
    const {request,action}=msg;
    const answer=body=>{if(!closing)send({op:'worlds',request,...body});};
    if(!started||closing||connected||playing||menu.busy||!menu.clients.size){
      answer({error:'Wait for the game menu to finish loading.'});return;
    }
    if(action!=='play'){
      try{
        if(action==='backups'){answer({backups:saves.backups(msg.key)});return;}
        const key=action==='list'?null:saves.edit(action,msg.key,msg.name);
        answer({rows:saves.list(),key});
      }catch(e){answer({error:e.message});}
      return;
    }
    playing=true;
    let poll,last='';
    const progress=text=>{
      if(!closing&&text!==last){
        last=text;log('Single Player / '+text);
        send({op:'progress',request,text});
      }
    };
    try{
      progress('Checking your save…');
      const p=saves.playable(msg.key),info=saves.describe(msg.key);
      if(!info||info.problem)throw Error('Select an available world.');
      if((msg.survivor??'')!==info.survivor)throw Error('The saved survivor changed. Open Single Player again.');
      const create=info.survivor?null:survivor(msg.character,msg.head);
      if(auto&&(selectedKey??'main')!==p.key)throw Error('Close H1Z1 to finish saving the previous world.');
      if(!fs.existsSync(p.lock))require('./world.cjs').validateForStart(p);
      solo=p;focus=1;
      const row=rows()[0];
      if(!row?.available)throw Error('A world is already running. Wait for it to finish saving.');
      menu.refresh(true);
      const began=Date.now();
      progress('Preparing the world…');
      poll=setInterval(()=>{
        try{
          const state=readIf(p.status);
          if(state?.started>=began&&state.state==='starting'&&state.phase==='loading Z1')
            progress('Loading the Z1 map…');
        }catch{}
      },250);
      const ports=await menu.playSolo(create,progress,()=>!closing);
      clearInterval(poll);
      // Wait for a real gateway login before lifting the loading page. If
      // this client needs a native confirmation, leave the prepared world
      // selected. Never claim a successful handoff from a sent ticket alone.
      const until=Date.now()+8000;
      while(!closing&&Date.now()<until){
        const state=readIf(p.status);
        if(state?.id!==ports.owner||state.state!=='ready')throw Error('The solo server stopped during loading. Check View logs.');
        if(state.joined>=began&&state.joined>state.exited){
          notify('Entering the selected world…',1);
          answer({entered:true});return;
        }
        await delay(80);
      }
      if(!closing){
        if(!menu.clients.size)throw Error('The game left the menu before joining. Restart H1Z1 and try again.');
        awaitingZone={owner:ports.owner,began};
        menu.refresh(true);
        log('Waiting for the original survivor screen to confirm the solo join.');
        answer({manual:true});
      }
    }catch(e){
      if(!closing){
        log('Single Player could not start. '+e.message);
        answer({error:e.message});
      }
    }finally{clearInterval(poll);playing=false;}
  }
  const input=require('node:readline').createInterface({input:process.stdin});
  async function finish(){
    if(closing)return;
    closing=true;clearInterval(timer);
    for(const resolve of waits.values())resolve(null);
    await working;
    await menu.stop();if(started)await login.stop();
    let text='Main menu closed.';
    if(auto){notify('Saving your solo world and verifying a backup…');text=await control('release',auto,selectedKey);}
    else if(connected===2)text='Game closed. The private host is still running.';
    else if(connected>=100)text='Game closed. Your character is stored on the host.';
    send({op:'closed',text});process.exit(0);
  }
  function fail(e){send({op:'error',text:e.message});console.error(e.stack);process.exit(1);}
  input.on('close',()=>finish().catch(fail));
  input.on('line',line=>{
    try{
      if(line.length>131072)return;
      const msg=JSON.parse(line);
      if(msg.op==='close'){void finish().catch(fail);return;}
      if(msg.op==='unlink'&&Number.isInteger(msg.id)){
        unlink(msg.id);
        if(started&&!connected)menu.refresh();
        return;
      }
      if(msg.op==='link'&&waits.has(msg.id)){
        const valid=[msg.login,msg.zone].every(n=>Number.isInteger(n)&&n>=1024&&n<=65535);
        waits.get(msg.id)(valid?{login:msg.login,zone:msg.zone}:Number.isInteger(msg.waitSeconds)&&msg.waitSeconds>0?{waitSeconds:msg.waitSeconds}:null);
      }
      if(msg.op==='worlds'&&Number.isSafeInteger(msg.request)){void worlds(msg);return;}
      if(msg.op==='focus'&&Number.isInteger(msg.request)){
        let ok=false;
        try{
          if(started&&!closing&&!connected&&!playing&&!menu.busy&&menu.clients.size&&Number.isInteger(msg.id)&&
              Array.isArray(msg.rows)&&msg.rows.length<=64){
            const target=allRows(msg.rows).find(r=>r.id===msg.id);
            if(target?.available&&target.paired){
              setAddresses(msg.rows);
              focus=target.id;
              menu.refresh(true);
              ok=menu.clients.size>0;
            }
          }
        }finally{send({op:'focused',request:msg.request,ok});}
        return;
      }
      if(msg.op==='list'&&Array.isArray(msg.rows)&&msg.rows.length<=64){
        setAddresses(msg.rows);
        if(started&&!connected&&!playing)menu.refresh(msg.force===true);
      }
    }catch(e){console.warn('Menu request',e.message);}
  });
  await login.start();started=true;
  for(let i=0;i<80;i++){
    const list=endpoints(process.pid).filter(v=>v[1]===process.pid).map(v=>v[0]).sort();
    if(list.length>0&&list.some(x=>!['127.0.0.1:1125','[::1]:1125'].includes(x)))throw Error('Game menu must use loopback.');
    if(list.length===2)break;
    if(i===79)throw Error('Login service failed to open its local ports.');
    await delay(125);
  }
  timer=setInterval(()=>{
    try{
      if(!connected&&!playing&&awaitingZone&&focus===1){
        // A busy renderer can accept a ticket after the confirmation
        // control appeared. Release the page on that exact zone arrival.
        const state=readIf(solo.status);
        if(state?.id===awaitingZone.owner&&state.joined>=awaitingZone.began&&state.joined>state.exited)
          notify('Entering the selected world…',1);
      }
      if(!connected&&!playing&&menu.clients.size)menu.refresh();
    }catch(e){console.warn(e.message);}
  },2500);
  send({op:'ready',port});
}
if(require.main===module)main().catch(e=>{send({op:'error',text:e.message});console.error(e.stack);process.exit(1);});
