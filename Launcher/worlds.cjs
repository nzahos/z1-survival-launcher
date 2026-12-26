'use strict';
// A folder is a save slot, never a display name. All solo slots share one
// loopback service, lock, log directory and F8 mailbox. Their terrain saves,
// survivors, config, undo history and backups are independent.
const fs=require('node:fs'),path=require('node:path'),{randomUUID}=require('node:crypto');
const {paths,read,write,acquire,release,validateForStart,inventory,hash,verifySnapshot,established}=require('./world.cjs');
const extra=/^[a-f0-9]{32}$/;
const check=(ok,message)=>{if(!ok)throw Error(message);};
function dir(file){
  check(fs.lstatSync(file).isDirectory(),'A world folder is missing or linked. Check the save before playing.');
  return file;
}
function regular(file,limit=Infinity){
  const st=fs.lstatSync(file);
  check(st.isFile()&&st.size<=limit,'A world file is invalid. Check the save before playing.');
  return st;
}
function title(value){
  check(typeof value==='string','Enter a world name.');
  const name=value.normalize('NFC').trim().replace(/ +/g,' ');
  check(name.length<=36&&/^[\p{L}\p{N}][\p{L}\p{M}\p{N} _'.’()-]*$/u.test(name),
    'Use up to 36 letters, numbers, spaces or simple punctuation.');
  return name;
}
function survivor(name,head){
  check(typeof name==='string'&&/^[A-Za-z][A-Za-z0-9]{2,19}$/.test(name.trim()),
    'Use 3 to 20 letters or numbers for your survivor. Start with a letter.');
  check([1,2,3,5,6].includes(head),'Select a survivor appearance.');
  return {empireId:2,profileType:3,gender:[3,6].includes(head)?2:1,headType:head,characterName:name.trim()};
}
function library(base=paths()) {
  check(!base.coop&&!base.lab&&!base.trial,'Select a solo profile.');
  const home=path.join(base.state,'SoloWorlds'),main=path.join(base.state,'solo-world.json');
  function resolve(key){
    if(key==='main')return {...base,key,metadata:main};
    check(typeof key==='string'&&extra.test(key),'Select a saved world.');
    const folder=dir(path.join(dir(home),key));
    const world=dir(path.join(folder,'World')),backups=dir(path.join(folder,'Backups'));
    const config=path.join(folder,'solo.yaml');
    regular(config,262144);
    return {...base,key,base:folder,world,backups,config,settingsRoot:folder,
      history:path.join(folder,'established.json'),metadata:path.join(folder,'world-info.json')};
  }
  function info(p){
    if(p.key==='main'&&!fs.existsSync(main))return null;
    regular(p.metadata,2048);
    const data=read(p.metadata);
    check(data?.key===p.key&&data.version===1&&title(data.name)===data.name&&Number.isSafeInteger(data.created)
      &&data.created>0&&typeof data.archived==='boolean','Check the world details file.');
    return data;
  }
  function describe(key){
    const p=resolve(key),meta=info(p);
    const roster=path.join(p.world,'h1emu','single_player_characters2016.json');
    let last=0,name='',head=0,minutes=0,zombies=0,wildlife=0,respawning=false;
    const count=v=>Number.isSafeInteger(v)&&v>=0?v:0;
    if(fs.existsSync(roster)){
      dir(path.dirname(roster));
      const file=regular(roster),rows=read(roster);
      check(Array.isArray(rows)&&rows.length<=1,'This world needs a save check.');
      if(rows.length){
        const c=rows[0];
        check(typeof c?.characterName==='string'&&c.characterName.length&&c.characterId,'Check the saved survivor.');
        name=c.characterName;last=Math.trunc(file.mtimeMs);
        // The server records one unit per full minute. Never expose the
        // survivor ID, inventory, position or account data to the library.
        minutes=count(c.playTime);zombies=count(c.metrics?.zombiesKilled);
        wildlife=count(c.metrics?.wildlifeKilled);respawning=c.isRespawning===true;
        head=c.gender==2?(c.headActor?.includes('_03.')?6:3):c.headActor?.includes('_03.')?5:c.headActor?.includes('_02.')?2:1;
      }
    }
    const known=fs.existsSync(p.history)||fs.readdirSync(p.backups).some(n=>n.endsWith('-shutdown'));
    if(!meta&&!name&&!known&&!fs.readdirSync(p.world).length)return null;
    if(!name&&known&&!fs.existsSync(roster))throw Error('Missing saved survivor file.');
    return {key,name:meta?.name??'My World',survivor:name,head,last,minutes,zombies,wildlife,respawning,created:meta?.created??last,archived:!!meta?.archived};
  }
  function list(){
    const keys=['main'];
    if(fs.existsSync(home))keys.push(...fs.readdirSync(dir(home)).filter(n=>extra.test(n)));
    const rows=[];
    for(const key of keys)try{const row=describe(key);if(row)rows.push(row);}
    catch{
      rows.push({key,name:key==='main'?'My World':'World '+key.slice(0,6),survivor:'',head:0,last:0,created:0,
        archived:false,problem:'Save unavailable. Check your backups.'});
    }
    return rows.sort((a,b)=>(b.last||b.created)-(a.last||a.created)||a.name.localeCompare(b.name));
  }
  function playable(key){
    const p=resolve(key);
    check(!info(p)?.archived,'Restore this world before playing.');
    return p;
  }
  function backups(key){
    const p=resolve(key);
    return fs.readdirSync(p.backups,{withFileTypes:true}).filter(d=>d.isDirectory()&&
      /^\d{4}-\d\d-\d\dT[\d-]+Z-[a-f0-9]{8}-(manual|startup|shutdown|before-restore|recovery)$/.test(d.name)).map(d=>d.name).sort().reverse();
  }
  function copyName(base,rows){
    for(let i=1;;i++){
      const tag=i===1?' - Copy':' - Copy '+i;
      const name=base.slice(0,36-tag.length).trimEnd()+tag;
      if(!rows.some(w=>w.name.toLowerCase()===name.toLowerCase()))return title(name);
    }
  }
  function edit(action,key,value){
    check(['create','rename','archive','restore','copy'].includes(action),'Unknown world operation.');
    const lease=acquire(base,'world list');
    try{
      const all=list();
      const source=action==='copy'?all.find(w=>w.key===key):null;
      if(action==='copy')check(source&&backups(key).includes(value),'Choose an existing backup.');
      const name=source?copyName(source.name,all):['create','rename'].includes(action)?title(value):'';
      if(name)check(!all.some(w=>(action==='create'||w.key!==key)&&w.name.toLowerCase()===name.toLowerCase()),
        'That name is already in use. Choose another world name.');
      if(action==='create'||source){
        const useMain=!source&&!all.some(w=>w.key==='main')&&validateForStart(base).fresh;
        key=useMain?'main':randomUUID().replaceAll('-','');
        const meta={version:1,key,name,created:Date.now(),archived:false};
        if(useMain)write(main,meta);
        else {
          // Recover only into an unused slot. A bad snapshot can never
          // replace, roll back or delete a playable world.
          let data;
          if(source){
            const original=resolve(source.key);
            try{
              data=verifySnapshot(original,value);
              regular(path.join(data,'solo.yaml'),262144);
            }catch{throw Error('The backup failed verification. Choose another backup.');}
          }
          if(!fs.existsSync(home))fs.mkdirSync(home);
          const stage=path.join(dir(home),key+'.creating');
          fs.mkdirSync(stage);
          fs.mkdirSync(path.join(stage,'Backups'));
          if(!data)fs.mkdirSync(path.join(stage,'World'));
          const config=data?path.join(data,'solo.yaml'):path.join(base.base,'Server','Config','survival.example.yaml');
          regular(config,262144);
          fs.copyFileSync(config,path.join(stage,'solo.yaml'),fs.constants.COPYFILE_EXCL);
          if(data){
            const world=path.join(stage,'World'),saved=path.join(data,'World');
            fs.cpSync(saved,world,{recursive:true,errorOnExist:true,force:false});
            check(require('node:util').isDeepStrictEqual(inventory(world),inventory(saved))&&hash(config)===hash(path.join(stage,'solo.yaml')),
              'Could not verify the copied world.');
            established({world,history:path.join(stage,'established.json')});
          }
          write(path.join(stage,'world-info.json'),meta);
          fs.renameSync(stage,path.join(home,key));
        }
      }else{
        const row=all.find(w=>w.key===key);
        check(row&&!row.problem,'Select an available world first.');
        const p=resolve(key);
        write(p.metadata,{version:1,key,name:name||row.name,created:row.created||Date.now(),
          archived:action==='rename'?row.archived:action==='archive'});
      }
      return key;
    }finally{release(base,lease);}
  }
  return {resolve,describe,list,playable,edit,backups};
}
function selected(profile,args){
  const choices=args.filter(arg=>arg.startsWith('--world='));
  if(!choices.length)return paths(profile);
  check(!profile&&choices.length===1,'Select one solo world.');
  return library().playable(choices[0].slice(8));
}
module.exports={library,selected,title,survivor};
