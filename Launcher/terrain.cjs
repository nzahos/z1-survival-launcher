'use strict';
// Read-only terrain queries for this exact local Z1 install. All file reads
// and decompression happen off the server thread. No cache files or map data
// are written to disk, sent to players or bundled with the launcher.
const fs=require('node:fs'),path=require('node:path');
const {isMainThread,Worker,parentPort,workerData}=require('node:worker_threads');
const samples=16*65*65,limit=4*1024*1024,cacheLimit=144;
const inside=(x,z)=>x>=-4096&&x<4096&&z>=-4096&&z<4096;
const keyFor=(x,z)=>inside(x,z)?(Math.floor(z/256)+16)*32+Math.floor(x/256)+16:-1;
function read(fd,b,n,at){
  let offset=0;
  while(offset<n){
    const got=fs.readSync(fd,b,offset,n-offset,at+offset);
    if(!got)throw Error('Incomplete terrain data');
    offset+=got;
  }
}
function directory(dir){
  // Legacy PACK v1 directory offsets and lengths are big endian.
  const sections=new Map(),buf=Buffer.alloc(65536);
  for(let i=0;i<256;i++){
    const file=path.join(dir,'Assets_'+String(i).padStart(3,'0')+'.pack');
    const fd=fs.openSync(file,'r');
    try{
      const {size}=fs.fstatSync(fd);
      let index=0,blocks=0;
      do{
        if(++blocks>64||index+8>size)throw Error('Invalid terrain directory');
        const length=Math.min(size-index,buf.length);
        read(fd,buf,length,index);
        const next=buf.readUInt32BE(0),count=buf.readUInt32BE(4);
        let cursor=8;
        for(let j=0;j<count;j++){
          if(cursor+4>length)throw Error('Short terrain directory');
          const n=buf.readUInt32BE(cursor);cursor+=4;
          if(n>1024||cursor+n+12>length)throw Error('Invalid directory record');
          const name=buf.toString('utf8',cursor,cursor+n);cursor+=n;
          const offset=buf.readUInt32BE(cursor),bytes=buf.readUInt32BE(cursor+4);
          cursor+=12;
          const parsed=/^Z1_(-?\d{1,2})_(-?\d{1,2})\.cnk0$/i.exec(name);
          if(!parsed)continue;
          const x=Number(parsed[2]),z=Number(parsed[1]),key=keyFor(x*64,z*64);
          if(key<0||x%4||z%4||sections.has(key)||bytes<20||bytes>limit||offset+bytes>size)
            throw Error('Unexpected Z1 terrain entry');
          sections.set(key,{file,offset,bytes,x,z});
        }
        if(!next||next===0xffffffff)break;
        if(next<=index)throw Error('Cyclic terrain directory');
        index=next;
      }while(true);
    }finally{fs.closeSync(fd);}
  }
  if(sections.size!==1024)throw Error('Incomplete Z1 terrain coverage');
  return sections;
}
function openReader(dir,wasm=path.join(__dirname,'height.wasm')){
  const mod=new WebAssembly.Module(fs.readFileSync(wasm));
  // No filesystem, clock, network or other WASI capabilities.
  const unavailable=()=>{throw Error('Unexpected request from terrain reader');};
  const {exports:v}=new WebAssembly.Instance(mod,{wasi_snapshot_preview1:{
    proc_exit:unavailable,fd_write:unavailable,fd_seek:unavailable,fd_close:unavailable,fd_fdstat_get:unavailable
  }});
  v._initialize?.();
  const sections=directory(dir);
  function load(key){
    const entry=sections.get(key);
    if(!entry)return;
    const {file,offset,bytes,x,z}=entry;
    const buffer=new Uint8Array(v.memory.buffer,v.source(),bytes),fd=fs.openSync(file,'r');
    try{read(fd,buffer,bytes,offset);}finally{fs.closeSync(fd);}
    const result=v.ground(bytes,x,z);
    if(!result)throw Error('Invalid ground data');
    return new Int16Array(v.memory.buffer,result,samples).slice();
  }
  return {count:sections.size,load};
}
function offset(ix,iz){
  return (((iz>>6)&3)*4+((ix>>6)&3))*4225+(ix&63)*65+(iz&63);
}
function interpolate(data,x,z,lookup){
  if(!data||!inside(x,z))return;
  const ix=Math.floor(x),iz=Math.floor(z),fx=x-ix,fz=z-iz;
  const index=offset(ix,iz);
  let east=data[index+65],south=data[index+1],corner=data[index+66];
  // Neighbours duplicate their border. A few disagree, so when both
  // are resident use one canonical vertex on each shared edge.
  if(lookup&&((ix&63)===63||(iz&63)===63)){
    const at=(a,b,fallback)=>lookup(keyFor(a,b))?.[offset(a,b)]??fallback;
    if((ix&63)===63)east=at(ix+1,iz,east);
    if((iz&63)===63)south=at(ix,iz+1,south);
    corner=at(ix+1,iz+1,corner);
  }
  const a=data[index]+fz*(south-data[index]);
  const b=east+fz*(corner-east);
  return (a+fx*(b-a))/32;
}
if(!isMainThread&&workerData?.type==='Z1-ground'){
  const reader=openReader(workerData.assets);
  parentPort.postMessage({ready:reader.count});
  parentPort.on('message',key=>{
    const data=reader.load(key);
    parentPort.postMessage({key,data},[data.buffer]);
  });
}

function create({assets=path.join(__dirname,'..','Client','Working','Resources','Assets'),report=()=>{}}={}){
  const cache=new Map(),pending=new Set();
  let worker,ready=false,busy=-1,stopped=false,timer,failed=false,completed=0;
  function close(){
    stopped=true;clearTimeout(timer);pending.clear();cache.clear();
    return worker?.terminate();
  }
  function stopWithError(){
    if(stopped)return;
    failed=true;void close();
    report('Ground heights unavailable. Using navigation surfaces only.');
  }
  function deadline(){
    clearTimeout(timer);
    timer=setTimeout(stopWithError,30000);timer.unref();
  }
  function advance(){
    if(stopped||!ready||busy!==-1||!pending.size)return;
    busy=pending.values().next().value;
    pending.delete(busy);
    worker.postMessage(busy);deadline();
  }
  function start(){
    if(worker||stopped)return;
    try{
      worker=new Worker(__filename,{workerData:{type:'Z1-ground',assets}});
      worker.on('error',stopWithError);
      worker.on('exit',()=>{if(!stopped)stopWithError();});
      worker.on('message',({ready:count,key,data})=>{
        if(stopped)return;
        clearTimeout(timer);
        if(count===1024&&!ready){
          ready=true;
        }else if(ready&&busy===key&&data instanceof Int16Array&&data.length===samples){
          busy=-1;
          if(cache.size>=cacheLimit)cache.delete(cache.keys().next().value);
          cache.set(key,data);completed++;
          if(completed===1)report('Local Z1 terrain heights ready.');
        }else return stopWithError();
        advance();
      });
      worker.unref();deadline();
    }catch{stopWithError();}
  }
  // At most one section is in flight. Every refresh drops requests that
  // ceased being relevant when the last nearby player left or teleported.
  function focus(positions,radius=210){
    if(stopped)return;
    pending.clear();
    const requested=new Map();
    for(const pos of positions){
      if(!pos||!inside(pos[0],pos[2]))continue;
      const [x,,z]=pos;
      for(let a=Math.floor((x-radius)/256);a<=Math.floor((x+radius)/256);a++){
        for(let b=Math.floor((z-radius)/256);b<=Math.floor((z+radius)/256);b++){
          const key=keyFor(a*256,b*256);
          if(key<0||key===busy)continue;
          const dist=Math.hypot(Math.max(0,Math.abs(a*256+128-x)-128),Math.max(0,Math.abs(b*256+128-z)-128));
          if(dist<=radius)requested.set(key,Math.min(dist,requested.get(key)??Infinity));
        }
      }
    }
    for(const [key] of [...requested].sort((a,b)=>a[1]-b[1]).slice(0,cacheLimit-1)){
      if(!cache.has(key))pending.add(key);
      else{const data=cache.get(key);cache.delete(key);cache.set(key,data);}
    }
    if(pending.size){start();advance();}
  }
  const lookup=key=>cache.get(key);
  return {close,focus,sample:(x,z)=>interpolate(lookup(keyFor(x,z)),x,z,lookup),
    status:()=>({ready,failed,completed,pending:pending.size+Number(busy>=0),cached:cache.size})};
}
module.exports={directory,openReader,interpolate,keyFor,create};
