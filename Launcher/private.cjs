'use strict';
// Direct IP gateway for the original two UDP services. The game ports
// stay on loopback. One TLS connection carries the two fixed services and
// the same validated F8 catalogue requests as the local player.
const fs=require('node:fs'),path=require('node:path'),os=require('node:os'),tls=require('node:tls');
const {spawnSync}=require('node:child_process'),dgram=require('node:dgram');
const {once}=require('node:events'),{randomBytes,timingSafeEqual,X509Certificate,pbkdf2}=require('node:crypto');
const {root,write}=require('./world.cjs');
const friends=require('./friends.cjs');
const port=31117,local='127.0.0.1';
function privateAddress(ip) {
  if(require('node:net').isIPv4(ip)===false)return false;
  const [a,b]=ip.split('.').map(Number);
  return ip===local||a===10||a===192&&b===168||a===172&&b>=16&&b<32||a===100&&b>=64&&b<=127;
}
// Forwarding changes which peers may request access. The server still
// binds only the one selected, existing private interface, never a WAN IP.
function publicAddress(ip){
  if(typeof ip!=='string'||!require('node:net').isIPv4(ip)||privateAddress(ip))return false;
  const [a,b,c]=ip.split('.').map(Number);
  if(a===0||a===127||a>=224||a===169&&b===254)return false;
  if(a===192&&((b===0&&(c===0||c===2))||(b===88&&c===99)))return false;
  if(a===198&&(b===18||b===19||b===51&&c===100))return false;
  return !(a===203&&b===0&&c===113);
}
function advertisedAddress(argv){
  const flags=argv.filter(v=>v==='--public-ip'||v.startsWith('--public-ip='));
  if(!flags.length)return null;
  const ip=flags[0].slice('--public-ip='.length);
  if(flags.length!==1||!argv.includes('--coop')||argv.includes('--lab')||argv.includes('--trial')||!publicAddress(ip))
    throw Error('Internet hosting needs one public IPv4 address and a multiplayer world.');
  return ip;
}
function accessPolicy(bind,outside=null){
  if(!privateAddress(bind))throw Error('Select a private IPv4 address on this computer.');
  if(outside!==null&&!publicAddress(outside))throw Error('Use your router’s public IPv4 address for Internet hosting.');
  const allows=peer=>privateAddress(peer)||outside!==null&&publicAddress(peer);
  // Save the exact endpoint the guest used. For a router that translates
  // both source and destination, the observed peer can itself be private.
  function destination(peer,requested){
    if(!allows(peer))return null;
    if(outside!==null&&requested===outside)return outside;
    if(privateAddress(peer)&&(requested===undefined||requested===bind))return bind;
    if(requested===undefined)return outside;
    return null;
  }
  return {share:outside||bind,allows,destination};
}
// Limit repeated public handshakes before doing TLS work. Existing live
// connections are unaffected. The table is deliberately small and expires.
function publicStarts(clock=Date.now){
  const rows=new Map();
  return peer=>{
    if(privateAddress(peer))return true;
    const now=clock();
    let row=rows.get(peer);
    if(!row||row.until<=now){
      if(rows.size>=256){
        for(const [key,entry] of rows)if(entry.until<=now)rows.delete(key);
        if(rows.size>=256)return false;
      }
      row={n:0,until:now+10000};rows.set(peer,row);
    }
    return ++row.n<=24;
  };
}
function validBind(ip) {
  return privateAddress(ip)&&Object.values(os.networkInterfaces()).flat().some(v=>v.address===ip);
}
function material(persistent) {
  const child=spawnSync(path.join(root,'H1Z1 Launcher.exe'),[persistent?'--identity':'--certificate'],{
    cwd:root,windowsHide:true,timeout:30000,encoding:'utf8',maxBuffer:32768
  });
  if(child.status!==0||!child.stdout?.trim())throw Error('Could not generate the private host certificate. Check the launcher build.');
  return JSON.parse(child.stdout);
}
function frame(ch,data) {
  const bytes=Buffer.isBuffer(data)?data:Buffer.from(JSON.stringify(data));
  const result=Buffer.allocUnsafe(5+bytes.length);
  result[0]=ch;result.writeUInt32BE(bytes.length,1);bytes.copy(result,5);return result;
}
// The fixed catalog contains no credentials or player state. Precompute
// both forms once, before players join. Only an authenticated admin gets
// the menu, and older launchers can still ask for the original JSON.
function catalogFrames(menu){
  const {brotliCompressSync,constants:z}=require('node:zlib');
  const plain=Buffer.from(JSON.stringify({op:'menu',menu}));
  if(!menu)return {plain,small:plain};
  const body=Buffer.from(JSON.stringify(menu));
  const packed=brotliCompressSync(body,{params:{[z.BROTLI_PARAM_QUALITY]:4}});
  const small=Buffer.from(JSON.stringify({op:'menu.br',size:body.length,content:packed.toString('base64')}));
  return {plain,small:small.length<plain.length?small:plain};
}
function receiver(handler,max=65507) {
  let tail=Buffer.alloc(0);
  return chunk=>{
    let buf=tail.length?Buffer.concat([tail,chunk]):chunk;
    while(buf.length>=5) {
      const ch=buf[0],n=buf.readUInt32BE(1);
      if(ch>2||n<1||n>max||(!ch&&max===65507&&n>4096))throw Error('Invalid private frame.');
      if(buf.length<n+5)break;
      handler(ch,buf.subarray(5,5+n));
      buf=buf.subarray(5+n);
    }
    tail=buf;
  };
}
// Both UDP services retain the stock five-sessions-per-minute limit. All
// private guests share loopback, so reserve both handshakes together and
// advertise a countdown before another player enters the login flow.
function joinWindow(clock=Date.now){
  let visits=[];
  const pending=new Map();
  const delay=()=>{
    const now=clock();visits=visits.filter(v=>v.until>now);
    for(const [slot,v] of pending)if(v.until<=now)pending.delete(slot);
    return visits.length<5?0:Math.ceil((visits.map(v=>v.until).sort((a,b)=>a-b)[visits.length-5]-now)/1000);
  };
  function note(slot,phase){
    delay();
    let entry=pending.get(slot);
    if(!entry||phase==='reserve'||phase==='login'&&entry.phase!=='reserve'){
      entry={};visits.push(entry);pending.set(slot,entry);
    }
    entry.phase=phase;entry.until=clock()+61000;
    if(phase==='zone')pending.delete(slot);
  }
  return {delay,note};
}
// The host retains a salted verifier in the Windows-protected identity.
// Passwords arrive on an explicit TLS unlock request only. Status and
// normal game links use a random, in-memory, player-specific permission.
const keyText=value=>typeof value==='string'&&/^[a-f0-9]{48}$/.test(value);
const equalKey=(a,b)=>keyText(a)&&keyText(b)&&timingSafeEqual(Buffer.from(a,'hex'),Buffer.from(b,'hex'));
function passwordGate(config,clock=Date.now){
  if(config==null)return {locked:false,allowed:()=>true,clear(){}};
  if(config.version!==1||typeof config.salt!=='string'||!/^[a-f0-9]{32}$/.test(config.salt)||
    typeof config.hash!=='string'||!/^[a-f0-9]{64}$/.test(config.hash))throw Error('Cannot read the server password. Check it in the launcher.');
  const expected=Buffer.from(config.hash,'hex'),salt=Buffer.from(config.salt,'hex');
  const grants=new Map(),attempts=new Map();
  let jobs=0,closed=false,next=0;
  function tidy(now){
    if(now<next)return;
    next=now+10000;
    for(const [peer,a] of attempts)if(a.until<=now&&!a.busy)attempts.delete(peer);
    for(const [id,a] of grants)if(a.until<=now)grants.delete(id);
  }
  async function verify(peer,input){
    const now=clock();tidy(now);
    if(closed||typeof input!=='string'||input.length>128||!input.trim()||!input.isWellFormed())return 'password';
    let row=attempts.get(peer);
    if(!row&&attempts.size>=512||jobs>=4)return 'busy';
    if(!row||!row.busy&&row.until<=now){row={until:now+60000,count:0,busy:0};attempts.set(peer,row);}
    if(row.count>=6||row.busy>=2)return 'busy';
    jobs++;row.busy++;
    const bytes=Buffer.from(input,'utf8');
    try{
      const proof=await new Promise((resolve,reject)=>{
        pbkdf2(bytes,salt,600000,32,'sha256',(error,value)=>error?reject(error):resolve(value));
      });
      const valid=timingSafeEqual(proof,expected);
      proof.fill(0);
      if(closed)return 'busy';
      if(!valid){row.count++;return 'password';}
      return 'ok';
    }finally{bytes.fill(0);jobs--;row.busy--;}
  }
  function unlock(slot){
    const token=randomBytes(24).toString('hex');
    grants.set(slot,{token,until:clock()+35*60*1000});
    return token;
  }
  function allowed(slot,pass){
    const active=grants.get(slot);
    return !closed&&!!active&&active.until>clock()&&equalKey(active.token,pass);
  }
  return {locked:true,allowed,unlock,verify,clear(){closed=true;attempts.clear();grants.clear();expected.fill(0);}};
}
function privateGateway(p,id,ip,debug,options={}) {
  if(!p.coop||!validBind(ip))throw Error('Choose an existing private IPv4 address on this computer.');
  const publicIp=options.publicIp??null,access=accessPolicy(ip,publicIp),allowStart=publicStarts();
  const file=path.join(p.state,'invitations.json'),routes=new Map(),sessions=new Map(),sockets=new Set();
  const persistent=ip!==local||publicIp!==null||options.persistent===true;
  const arrivals=joinWindow(),catalog=catalogFrames(debug.menu);
  const keys=new Map(),creds=(options.material||material)(persistent);
  if(persistent&&creds.secrets?.length!==7)throw Error('Host identity could not be loaded.');
  if(!options.material&&creds.joinVersion!==2)throw Error('Update the launcher before starting this host.');
  const gate=passwordGate(creds.password);
  const pendingFile=path.join(p.state,'pending.json');
  const certHash=new X509Certificate(creds.cert).fingerprint256.replaceAll(':','').toLowerCase();
  const issue=(address,slot,secret=keys.get(slot))=>['Z1',address,slot,certHash,secret].join('|');
  const invitations=Array.from({length:7},(_,i)=>{
    const slot='guest'+(i+1),secret=creds.secrets?.[i]||randomBytes(24).toString('hex');keys.set(slot,secret);
    return {slot,code:issue(access.share,slot)};
  });
  const host=friends.hosting(p);
  const moderation=require('./moderation.cjs').moderation(p,id);
  const contacts=friends.register(p,creds.accessKey||(!persistent?randomBytes(24).toString('hex'):null),keys);
  const available=()=>friends.available(host.requested,sessions.size);
  let closing=false,boardTimer,previousBoard='';
  function board(){
    const next={server:id,capacity:p.capacity,requested:host.requested,password:gate.locked,active:[...sessions.keys()].sort(),...moderation.board()};
    const serial=JSON.stringify(next);
    if(serial!==previousBoard){write(pendingFile,next);previousBoard=serial;}
  }
  function updateHost(){
    try{moderation.tick();host.refresh(sessions.size);board();}catch{console.warn('Could not refresh player settings.');}
  }
  function client(stream) {
    stream.on('error',()=>{});
    if(closing||!access.allows(stream.remoteAddress))return stream.destroy();
    stream.setNoDelay(true);stream.setKeepAlive(true,10000);stream.setTimeout(8000,()=>stream.destroy());
    const udp=[],sources=[];
    let leave,ending=false;
    function remove(reason){
      if(ending)return;
      ending=true;
      for(const source of sources){
        const route=routes.get(source);
        if(route?.stream===stream)route.removed=true;
      }
      // Let the zone's normal logout notification reach the game before
      // closing the tunnel. Incoming traffic stops immediately.
      setTimeout(()=>{
        if(!stream.destroyed&&!stream.writableEnded)stream.end(frame(0,{op:reason}));
        setTimeout(()=>stream.destroy(),500).unref();
      },180).unref();
    }
    let owner='',ready=false,lastRequest=0,second=0,load=0,sentMenu=false,compact=false;
    function update(){
      if(!ready||ending)return;
      const status=debug.status(),player=status.players.find(p=>p.slot===owner);
      if(player?.admin&&player.ready) {
        if(!sentMenu)send(0,compact?catalog.small:catalog.plain);
        sentMenu=true;
      } else {
        sentMenu=false;
        status.players=player?[player]:[];
      }
      send(0,{op:'status',status});
    }
    function send(ch,b) {
      if(stream.destroyed||stream.writableEnded)return;
      if(stream.writableLength>4194304)return stream.destroy();
      stream.write(frame(ch,b));
    }
    stream.once('close',()=>{
      leave?.();
      if(sessions.get(owner)===stream)sessions.delete(owner);
      for(const sock of udp)if(sock)try{sock.close();}catch{}
      for(const source of sources)if(routes.get(source)?.stream===stream)routes.delete(source);
    });
    async function admit(msg) {
      // A public lookup reveals version, count and the lock icon only.
      // An old bookmark or a recovery code never bypasses a new password.
      const slot=msg?.slot;
      const known=()=>friends.guest(slot)&&equalKey(msg.secret,contacts.credential(slot));
      if(msg?.version===1&&(msg.op==='access'||msg.op==='join'))moderation.refresh();
      if(msg?.version===1&&msg.op==='info') {
        const status=debug.status();
        const info={op:'info',version:1,build:1537083,total:status.total,direct:true,password:gate.locked,
          capacity:p.capacity===0?0:Math.max(p.capacity,status.total),available:available(),waitSeconds:arrivals.delay()};
        if(known()&&moderation.banned(slot))info.banned=true;
        else if(!moderation.paused()&&known()&&gate.allowed(slot,msg.pass)){
          info.paired=true;info.taken=sessions.has(slot);
          const rows=JSON.parse(fs.readFileSync(path.join(p.world,'h1emu','single_player_characters2016.json'),'utf8'));
          const c=rows.find(row=>row.privateSlot===slot);
          if(c)info.avatar={id:c.characterId,name:c.characterName,model:c.actorModelId,gender:c.gender};
        }
        stream.end(frame(0,info));return;
      }
      if(msg?.version===1&&msg.op==='access'){
        const peer=stream.remoteAddress,destination=access.destination(peer,msg.address);
        const finish=op=>stream.end(frame(0,{op}));
        if(!destination||!msg.address)return finish('address');
        if(moderation.paused())return finish('busy');
        if(known()&&moderation.banned(slot))return finish('banned');
        if(!available())return finish('full');
        const returning=slot!==undefined||msg.secret!==undefined;
        if(returning&&!known())return finish('identity');
        if(gate.locked){
          const result=await gate.verify(peer,msg.password);
          if(closing||stream.destroyed)return;
          if(result!=='ok')return finish(result);
          moderation.refresh();
          if(moderation.paused())return finish('busy');
          if(returning&&moderation.banned(slot))return finish('banned');
          if(!available())return finish('full');
        }
        if(returning&&sessions.has(slot))return finish('taken');
        const player=returning?{slot,secret:msg.secret}:contacts.issue();
        const code=issue(destination,player.slot,player.secret);
        stream.end(frame(0,{op:'access',code,...(gate.locked?{pass:gate.unlock(player.slot)}:{})}));return;
      }
      if(msg?.op!=='join'||msg.version!==1||!known()||sessions.has(slot)){
        stream.end(frame(0,{op:'error',text:'Check your saved server or recovery code.'}));return;
      }
      if(moderation.banned(slot)){stream.end(frame(0,{op:'banned'}));return;}
      if(moderation.paused()){stream.end(frame(0,{op:'busy'}));return;}
      if(!gate.allowed(slot,msg.pass)){stream.end(frame(0,{op:'password'}));return;}
      if(!available()){stream.end(frame(0,{op:'error',text:'The server is full. Try again when someone leaves.'}));return;}
      const waitSeconds=arrivals.delay();
      if(waitSeconds){stream.end(frame(0,{op:'wait',waitSeconds}));return;}
      contacts.remember(slot,msg.name);
      leave=moderation.enter(slot,msg.name,remove);
      arrivals.note(slot,'reserve');
      compact=msg.compactMenu===true;
      owner=slot;sessions.set(slot,stream);
      for(const ch of [1,2]) {
        if(stream.destroyed||ending)return;
        const sock=udp[ch]=dgram.createSocket('udp4');
        sock.on('error',()=>stream.destroy());
        sock.bind(0,local);await once(sock,'listening');
        if(stream.destroyed||ending){sock.close();return;}
        // Absorb initial zone snapshot bursts on machines with small UDP queues.
        sock.setRecvBufferSize(2*1024*1024);
        const source=local+':'+sock.address().port;sources.push(source);routes.set(source,{slot,ch,stream});
        sock.on('message',b=>send(ch,b));
        sock.connect((options.ports||[0,1115,1117])[ch],local);await once(sock,'connect');
      }
      if(stream.destroyed||ending)return;
      stream.setTimeout(35000);ready=true;
      send(0,{op:'ready',slot,server:id});
      update();
    }
    let attempted=false;
    const receive=receiver((ch,data)=>{
      if(ending)return;
      const now=Date.now();
      if(now-second>=1000){second=now;load=0;}
      if((load+=data.length+40)>2097152)throw Error('Private stream is too busy.');
      if(!ready) {
        if(ch||attempted)throw Error('Expected invitation.');
        attempted=true;void admit(JSON.parse(data)).catch(()=>stream.destroy());return;
      }
      if(ch) {
        if(data.length>4096)throw Error('Too large for the game protocol.');
        udp[ch].send(data);return;
      }
      const msg=JSON.parse(data);
      if(msg.op==='ping'){send(0,{op:'pong'});return;}
      if(msg.op!=='action'||now-lastRequest<100)throw Error('Bad control request');
      lastRequest=now;
      debug.request(owner,msg.request).then(result=>send(0,{op:'reply',result})).catch(()=>stream.destroy());
    });
    stream.on('data',chunk=>{try{receive(chunk);}catch{stream.destroy();}});
    const interval=setInterval(update,500);
    interval.unref();stream.once('close',()=>clearInterval(interval));
  }
  const listener=tls.createServer({cert:creds.cert,key:creds.key,minVersion:'TLSv1.2',handshakeTimeout:7000},client);
  // Bound incomplete handshakes separately. Established friends consume
  // the host's configured player limit, never a fixed socket pool.
  listener.prependListener('connection',socket=>{
    sockets.add(socket);socket.once('close',()=>sockets.delete(socket));
    if(closing||sockets.size-sessions.size>24||!access.allows(socket.remoteAddress)||!allowStart(socket.remoteAddress))socket.destroy();
  });
  return {
    async start(){
      listener.listen(options.port??port,ip);
      await once(listener,'listening');
      write(file,{server:id,ip,publicIp,password:gate.locked,cert:certHash,...(persistent?{}:{invitations})});
      board();boardTimer=setInterval(updateHost,350);boardTimer.unref();
      return listener.address().port;
    },
    slot(source,channel) {
      const route=routes.get(source);
      if(route)return !route.removed&&route.ch===channel?route.slot:null;
      if(!/^127\.0\.0\.1:\d+$/.test(source))return null;
      return 'host';
    },
    get active(){return sessions.size;},
    get sharedUpload(){return publicIp!==null&&sessions.size>1;},
    get waitSeconds(){return arrivals.delay();},
    record:arrivals.note,moderation,
    async stop(){
      closing=true;
      clearInterval(boardTimer);gate.clear();
      for(const s of sockets)s.destroy();
      if(listener.listening)await new Promise(resolve=>listener.close(resolve));
      if(fs.existsSync(file))fs.unlinkSync(file);
      if(fs.existsSync(pendingFile))fs.unlinkSync(pendingFile);
      keys.clear();
    }
  };
}
module.exports={catalogFrames,passwordGate,joinWindow,privateGateway,privateAddress,publicAddress,advertisedAddress,accessPolicy,publicStarts,validBind,frame,receiver,port};
