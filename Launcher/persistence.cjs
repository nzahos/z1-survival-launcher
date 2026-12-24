'use strict';
// Per-world file worker for the serialized local save path. World changes
// are acknowledged only after the original writers and verification finish.
// The roster stays on the zone thread alongside login and seat creation.
const path=require('node:path'),assert=require('node:assert/strict');
const {Worker,isMainThread,parentPort,workerData}=require('node:worker_threads');
const {root,write,established}=require('./world.cjs');
const resources=new Set(['construction','worldconstruction','vehicles','crops','traps']);
function validate(p){
  for(const file of [p.world,p.history]){
    const short=path.relative(root,file);
    assert(path.isAbsolute(file)&&short&&!short.startsWith('..')&&!path.isAbsolute(short),'Expected a local project save');
  }
}
function worker(){
  const p=workerData;
  validate(p);
  const {saveRows}=require('./solo.cjs');
  parentPort.on('message',({id,kind,rows,retain})=>{
    try{
      let result;
      if(kind==='verify')result=established(p);
      else if(kind==='world')write(path.join(p.world,'h1emu','worlddata','world.json'),rows);
      else{
        assert(resources.has(kind),'Unsupported save table');
        saveRows(path.join(p.world,'h1emu','worlddata',kind+'.json'),rows,retain);
      }
      parentPort.postMessage({id,result});
    }catch(error){parentPort.postMessage({id,error});}
  });
}
function connect(p){
  validate(p);
  const fileWorker=new Worker(__filename,{workerData:{world:p.world,history:p.history}});
  let next=0,closing=false,failed;
  const jobs=new Map();
  function fail(error){
    failed??=error;
    for(const entry of jobs.values())entry.reject(failed);
    jobs.clear();
  }
  fileWorker.on('error',fail);
  fileWorker.on('exit',code=>{
    if(!closing||jobs.size)fail(Error('Save worker ended before shutdown ('+code+')'));
  });
  fileWorker.on('message',({id,result,error})=>{
    const entry=jobs.get(id);
    if(!entry){fail(Error('Unknown save completion'));return;}
    jobs.delete(id);
    if(error){entry.reject(error);fail(error);}
    else entry.resolve(result);
    if(!jobs.size)fileWorker.unref();
  });
  fileWorker.unref();
  function run(kind,rows,retain){
    if(failed)throw failed;
    assert(!closing,'World is closing');
    const id=++next,entry=Promise.withResolvers();
    jobs.set(id,entry);fileWorker.ref();
    try{
      // postMessage snapshots values synchronously. Never send handles,
      // game instances, mutable shared arrays or live client references.
      fileWorker.postMessage({id,kind,rows,retain});
    }catch(error){fail(error);fileWorker.unref();}
    return entry.promise;
  }
  async function close(){
    if(closing)return;
    closing=true;
    await Promise.allSettled([...jobs.values()].map(v=>v.promise));
    await fileWorker.terminate();
  }
  return {run,close};
}
if(!isMainThread&&require.main===module)worker();
module.exports={connect};
