'use strict';
// Fast integrity and dependency checks on every launch. Use verify-client.cjs
// for a complete content hash pass over the 12.6 GB depot.
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),{execFileSync}=require('node:child_process');
const {root,runtime,read,hash}=require('./world.cjs');
const {validateExe,readManifest}=require('../Tools/verify-client.cjs');
const working=path.join(root,'Client','Working');
const node=path.join(root,'Dependencies','node-v24.24.0-win-x64','node.exe');
const system=path.join(process.env.SystemRoot,'System32');
// An on-demand solo world can coexist with the private host. Never
// change the host's listeners or expose either pair to the network.
const gamePorts=(parallelSolo=false)=>parallelSolo?{login:12115,zone:12117}:{login:1115,zone:1117};
const named=(name,args)=>execFileSync(path.join(system,name),args,{encoding:'utf8',windowsHide:true,timeout:12000,maxBuffer:16*1024*1024});
function tasks(exe) {
  assert(['H1Z1.exe','steam.exe'].includes(exe));
  return named('tasklist.exe',['/FI','IMAGENAME eq '+exe,'/NH','/FO','CSV']).split(/\r?\n/)
    .filter(l=>l.toLowerCase().startsWith('"'+exe.toLowerCase()+'","')).map(l=>Number(l.split('"')[3]));
}
function endpoints(pid,parallelSolo=false) {
  const {login,zone}=gamePorts(parallelSolo);
  return named('netstat.exe',['-ano']).split(/\r?\n/).map(l=>l.trim().split(/\s+/))
    .filter(v=>v[0]==='UDP' && (Number(v.at(-1))===pid || v[1]?.endsWith(':'+login) || v[1]?.endsWith(':'+zone)))
    .map(v=>[v[1],Number(v.at(-1))]);
}
function socketCheck(pid,allowPending=false,coop=false,parallelSolo=false) {
  const {login,zone}=gamePorts(parallelSolo);
  const expected=[login,zone].flatMap(n=>['127.0.0.1:'+n,'[::1]:'+n]).sort();
  const rows=endpoints(pid,parallelSolo).filter(([addr,owner])=>!coop||owner!==pid||!/^127\.0\.0\.1:\d+$/.test(addr)||expected.includes(addr));
  if(rows.some(([addr,owner])=>owner!==pid||!expected.includes(addr)))
    throw Error('A local port is in use or a listener is outside loopback. Check UDP '+login+' and '+zone+'. '+JSON.stringify(rows));
  if(allowPending && rows.length!==4)return false;
  assert.deepEqual(rows.map(v=>v[0]).sort(),expected,'Login and zone sockets are not both ready');
  return true;
}
function checkFile(file,digest) {
  assert(fs.lstatSync(file).isFile(),'Expected a regular file at '+file);
  assert.equal(hash(file),digest,'File has changed. Check '+file);
}
function checkRuntime() {
  assert.equal(process.versions.node,'24.24.0','Use the project Node runtime');
  assert.equal(process.arch,'x64');
  checkFile(node,'48d1892809ac34d21aed7b21b3fbf6d6a4273b34a6637215e02f2d8fcefcB38e'.toLowerCase());
  const pkg=read(path.join(runtime,'package.json'));
  assert.equal(pkg.version,'0.50.0','Unexpected server release');
  for(const [name,digest] of Object.entries({
    'package-lock.json':'81cd7a1f09af82f8b8e4b16b2ad251acafab443dfbe0f719bba598ca1c4420cd',
    'h1z1-server.js':'1123201b9e3ae68250434d91a84e7e6190cdcb824f7aeac860536a710834783f',
    'out/servers/ZoneServer2016/zoneserver.js':'6a434efb461ad7df0907a2437e1f1dea7683349b3a1dc563cc12ad83bf3426bf',
    'out/servers/ZoneServer2016/managers/worlddatamanager.js':'281504ddc29e68c045d064e4d3958bdbbd2b01891b13cff53913bcf3fad853a9',
    'out/servers/LoginServer/loginserver.js':'035888e481527544e9d61d5825d9b405a1ae714002789c6244cf4ba20e706a32'
  }))checkFile(path.join(runtime,name),digest);
  for(const [name,v] of Object.entries(pkg.dependencies)) {
    const actual=read(path.join(runtime,'node_modules',name,'package.json'));
    assert.equal(actual.version,v,'Dependency mismatch for '+name);
  }
}
function checkConfig(p) {
  assert(fs.lstatSync(p.config).isFile(),'Invalid configuration file');
  const config=require(path.join(runtime,'node_modules','js-yaml')).load(fs.readFileSync(p.config,'utf8'));
  assert.equal(config.server.gameMode,'SURVIVAL','Solo requires SURVIVAL');
  assert(!config.rcon?.port&&!config.rcon?.password,'RCon must remain off');
  assert(!config.voicechat?.serverAddress&&!config.voicechat?.joinVoiceChatOnConnect,'Remote voice is not part of solo');
  assert(config.fairplay?.useFairplay===true && config.fairplay?.useAssetValidation===true,'Retain upstream protection settings');
}
function checkClient(workingDir=working) {
  const working=workingDir;
  const table=path.join(root,'Client','depot.tsv');
  // A portable install carries only the validated file metadata. The
  // development tree additionally verifies the original depot manifest.
  let rows;
  if(fs.existsSync(table)){
    checkFile(table,'c0ddecc9670325ffe4f677b09081c90e1f8a2eb0357172467e00330fcc1820c4');
    rows=fs.readFileSync(table,'utf8').trim().split('\n').map(line=>{
      const [file,size]=line.split('\t');return {file,size:Number(size),dir:size==='-1'};
    });
  }else{
    checkFile(path.join(root,'Client','295111_8395659676467739522.manifest'),'0df4598728abc6200775e98553d0339a2651a8f789ce08d7c9204a616b678efe');
    rows=readManifest().rows;
  }
  validateExe(working);
  checkFile(path.join(working,'H1Z1_BE.exe'),'16abe7a9a90e4d42b591a0181cbedb3194457e4db3ab0db848e1ac06b5725a75');
  checkFile(path.join(working,'steam_api64.dll'),'71af8666392acad2080a816b9f1196fe9ccb950e1db8a549f8312c4d231f55a8');
  checkFile(path.join(working,'ClientConfig.ini'),'f7d811b9059cc5da35a5d5096f8725f98f0dac2fbff6179dc78424174e2cf6c3');
  assert.equal(fs.readFileSync(path.join(working,'steam_appid.txt'),'ascii'),'295110','Restore the local Steam app ID file');
  for(const r of rows) {
    const st=fs.lstatSync(path.join(working,r.file));
    assert(r.dir?st.isDirectory():st.isFile() && (r.file==='ClientConfig.ini'||st.size===r.size),'Game file mismatch in '+r.file);
  }
  for(const name of ['d3d11.dll','d3dcompiler_43.dll','XAudio2_7.dll','xinput1_3.dll']) {
    assert(fs.existsSync(path.join(system,name)),'Missing DirectX component '+name);
  }
}
function checkSteam() {
  if(!tasks('steam.exe').length)throw Error('Open Steam and sign in to the account that owns Just Survive, then choose Launch Game.');
}
module.exports={gamePorts,working,node,tasks,endpoints,socketCheck,checkRuntime,checkConfig,checkClient,checkSteam};
