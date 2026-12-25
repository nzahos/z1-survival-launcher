'use strict';
const fs=require('node:fs'),path=require('node:path');
const {randomBytes,createHash}=require('node:crypto');
const {isDeepStrictEqual}=require('node:util');
const {fields,popular,pairs,value,setValue,read,base,extra,yaml}=require('./rules.cjs');
const {prepare,apply}=require('./tuning.cjs');
const {stamp}=require('./world.cjs');
const revision=()=>randomBytes(16).toString('hex');
const digest=bytes=>createHash('sha256').update(bytes).digest('hex');
const stock=base();
const requireThat=(ok,text)=>{if(!ok)throw Error(text);};
const printable=s=>typeof s==='string'&&s.length<=120&&!/[\p{Cc}\p{Cf}\p{Cs}\p{Zl}\p{Zp}<>]/u.test(s);
function display(cfg,f){
  const v=value(cfg,f);
  if(f.kind==='number')return String(Number((v/f.factor).toFixed(6)));
  if(f.kind==='text'&&!printable(v))return '';
  return String(v);
}
function parse(f,input){
  requireThat(typeof input==='string'&&input.length<=120,'Unexpected value for '+f.name+'.');
  if(f.kind==='text'){
    requireThat(printable(input),'Use plain text without formatting in '+f.name+'.');
    return input.trim();
  }
  if(f.kind==='choice'){
    requireThat(f.choices.includes(input),'Choose one of the listed options for '+f.name+'.');return input;
  }
  if(f.kind==='toggle'){
    requireThat(['true','false'].includes(input),'Use on or off for '+f.name+'.');
    return input==='true';
  }
  const v=Number(input);
  requireThat(/^\d{1,9}(?:\.\d{1,6})?$/.test(input)&&Number.isFinite(v)&&v>=f.min&&v<=f.max,
    f.name+' must be between '+f.min+' and '+f.max+' '+f.unit+'.');
  const encoded=Number((v*f.factor).toFixed(6));
  if(f.factor>=1&&f.step*f.factor>=1&&Number.isInteger(f.step*f.factor))
    requireThat(Number.isSafeInteger(encoded),'Use '+(f.factor===10?'tenths of a percent':'whole units')+' for '+f.name+'.');
  return encoded;
}
function edited(current,changes){
  requireThat(changes&&typeof changes==='object'&&!Array.isArray(changes),'No changes supplied.');
  const entries=Object.entries(changes);
  requireThat(entries.length>0&&entries.length<=fields.length,'Choose one or more settings.');
  const next=structuredClone(current),keys=new Set();
  for(const [wire,raw] of entries){
    const f=/^(?:0|[1-9]\d{0,2})$/.test(wire)&&fields[Number(wire)];
    requireThat(f,'Unknown setting. Refresh the menu.');
    const v=parse(f,raw);
    if(v===value(current,f))continue;
    keys.add(f.key);setValue(next,f,v);
  }
  requireThat(keys.size,'No settings have changed.');
  for(const [a,b] of pairs)if(keys.has(a)||keys.has(b))
    requireThat(read(next,a)<=read(next,b),fields.find(f=>f.key===a).name+' cannot exceed its maximum.');
  if([...keys].some(k=>k.startsWith('repair.'))){
    const items=next.decay.dailyRepairMaterials;
    requireThat(items.length&&items.some(m=>m.requiredCount>0),'Keep at least one repair material.');
    requireThat(new Set(items.map(m=>m.itemDefinitionId)).size===items.length,'Duplicate repair materials. Check the stopped configuration.');
  }
  return {next,keys};
}
function present(config,token,previous,profile){
  return {revision:token,profile,rows:fields.map((f,i)=>({
    index:i,key:f.key,group:f.group,name:f.name,help:f.help,kind:f.kind,unit:f.unit,when:f.when,
    step:f.step,min:f.min,max:f.max,choices:f.choices,labels:f.labels,
    value:display(config,f),standard:display(stock,f),previous:previous?display(previous,f):undefined,
    popular:popular.includes(f.key)
  }))};
}
// Preserve normal template comments, ordering and unrelated hand edits.
// Nonstandard YAML is round-tripped by the same safe parser as the server.
function serialize(source,config,changed){
  const eol=source.includes('\r\n')?'\r\n':'\n';
  const keys=new Set(Array.from(changed,k=>k.startsWith('repair.')?'decay.dailyRepairMaterials':k));
  const lines=source.replace(/^\uFEFF/,'').split(/\r?\n/),stack=[];
  const scalar=v=>typeof v==='string'?JSON.stringify(v):String(v);
  const out=[];
  for(let i=0;i<lines.length;i++){
    const m=/^( *)([A-Za-z_]\w*):(?:\s*(.*))?$/.exec(lines[i]);
    if(!m){out.push(lines[i]);continue;}
    stack.length=Math.floor(m[1].length/2);stack.push(m[2]);
    const key=stack.join('.');
    if(!keys.has(key)){out.push(lines[i]);continue;}
    keys.delete(key);
    if(key==='decay.dailyRepairMaterials'){
      out.push('  dailyRepairMaterials:');
      for(const material of config.decay.dailyRepairMaterials){
        out.push('    - itemDefinitionId: '+material.itemDefinitionId,'      requiredCount: '+material.requiredCount);
      }
      while(i+1<lines.length&&/^    \s*\S/.test(lines[i+1]))i++;
    }else{
      const comment=/^(?:"(?:[^"\\]|\\.)*"|'[^']*'|[^#'"]*?)(\s+#.*)$/.exec(m[3]||'')?.[1]||'';
      out.push(m[1]+m[2]+': '+scalar(read(config,key))+comment);
    }
  }
  if(!source.match(/^survivalRules:\s*$/m)&&[...keys].some(k=>k.startsWith('survivalRules.'))){
    out.push('','# In-game survival settings','survivalRules:');
    for(const k of keys)if(k.startsWith('survivalRules.')){
      out.push('  '+k.split('.')[1]+': '+scalar(read(config,k)));keys.delete(k);
    }
  }else if([...keys].some(k=>k.startsWith('survivalRules.'))){
    const index=out.findIndex(l=>/^survivalRules:\s*$/.test(l));
    if(index>=0)for(const k of keys)if(k.startsWith('survivalRules.')){
      out.splice(index+1,0,'  '+k.split('.')[1]+': '+scalar(read(config,k)));keys.delete(k);
    }
  }
  if(!keys.size){
    const candidate=out.join(eol).trimEnd()+eol;
    try{if(isDeepStrictEqual(yaml.load(candidate),config))return candidate;}catch{}
  }
  const normalized=yaml.dump(config,{noRefs:true,lineWidth:-1}).replaceAll('\n',eol);
  requireThat(isDeepStrictEqual(yaml.load(normalized),config),'Configuration did not round-trip. No settings changed.');
  return normalized;
}
function install(z,p){
  const load=()=>{
    const stat=fs.lstatSync(p.config);
    requireThat(stat.isFile()&&!stat.isSymbolicLink()&&stat.size<262144,'Check the local configuration file.');
    return fs.readFileSync(p.config,'utf8');
  };
  let source=load(),current=yaml.load(source),token=revision(),busy=false;
  const {migrate}=require('./delivery.cjs'),legacy=migrate(current);
  if(legacy.length){
    const cfg=z.configManager.config.airdrop;
    cfg.minimumPlayers=current.airdrop.minimumPlayers;
    cfg.zombieSpawnRadius=current.airdrop.zombieSpawnRadius;
    z.airdropManager.applyConfig(cfg);
  }
  prepare(z,current);
  const history=path.join(p.settingsRoot??p.state,'Settings');
  const profile=p.coop?'Private host':p.lab?'Test world':'Single player';
  const record=()=>path.join(history,digest(source)+'.previous.yaml');
  const safeHistory=()=>{
    const stat=fs.lstatSync(history);
    requireThat(stat.isDirectory()&&!stat.isSymbolicLink(),'Check the local settings history.');
  };
  let previous=null;
  if(fs.existsSync(history)){
    safeHistory();
    if(fs.existsSync(record())){
      try{
        const stat=fs.lstatSync(record());
        if(stat.isFile()&&!stat.isSymbolicLink()&&stat.size<262144){
          const candidate=yaml.load(fs.readFileSync(record(),'utf8'));
          migrate(candidate);present(current,token,candidate,profile);previous=candidate;
        }
      }catch{console.warn('Skipping unreadable previous settings.');}
    }
  }
  function check(req,authorize){
    requireThat(authorize(),'Only a living admin in this world can edit settings.');
    requireThat(load()===source,'The configuration changed outside the game. Restart this world before editing.');
    if(req.id==='settings.apply')requireThat(req.revision===token,'Another admin applied changes. Reload settings and review your edits.');
  }
  async function request(req,authorize){
    check(req,authorize);
    if(req.id==='settings.read')return {text:'Settings loaded.',settings:present(current,token,previous,profile)};
    requireThat(req.id==='settings.apply'&&!busy,'A settings update is in progress. Try again.');
    busy=true;
    try{
      const {next,keys}=edited(current,req.changes);
      for(const k of legacy)keys.add(k);
      const body=serialize(source,next,keys);
      requireThat(Buffer.byteLength(body)<262144,'This configuration is too large.');
      if((keys.has('ai.enabled')&&next.ai.enabled||keys.has('airdrop.useNavmesh')&&next.airdrop.useNavmesh)&&!z.navManager.crowd){
        await z.navManager.loadNav();
      }
      check(req,authorize);
      const old=current,oldText=source;
      const prior=structuredClone(old);
      // Custom rates absent in earlier versions use the documented defaults.
      prior.survivalRules={...extra,...prior.survivalRules};
      const newToken=revision(),snapshot=present(next,newToken,old,profile);
      fs.mkdirSync(history,{recursive:true});safeHistory();
      const filename=path.join(history,stamp()+'-before.yaml');
      const nextRecord=path.join(history,digest(body)+'.previous.yaml');
      const staged=p.config+'.'+revision()+'.tmp';
      let applying=false;
      try{
        fs.writeFileSync(filename,oldText,{flag:'wx',mode:0o600});
        requireThat(fs.readFileSync(filename,'utf8')===oldText,'Settings history failed verification.');
        fs.writeFileSync(staged,body,{flag:'wx',mode:0o600});
        requireThat(fs.readFileSync(staged,'utf8')===body,'The settings write did not verify.');
        check(req,authorize);
        // Synchronous changes and same-directory rename form one game-loop
        // operation. Roll back the live values if the replace is refused.
        applying=true;apply(z,next,keys);fs.renameSync(staged,p.config);legacy.length=0;
      }catch(error){
        if(applying){
          try{apply(z,prior,keys);}catch{console.error('Live rollback failed. Stop and check the world.');}
        }
        console.warn('Settings update cancelled.',error.code||error.name);
        throw Error('Could not apply settings. Check the host log and reload.');
      }finally{
        try{if(fs.existsSync(staged))fs.unlinkSync(staged);}catch{}
      }
      previous=old;current=next;source=body;token=newToken;
      try{
        const temp=nextRecord+'.'+revision()+'.tmp';
        fs.writeFileSync(temp,oldText,{flag:'wx',mode:0o600});fs.renameSync(temp,nextRecord);
      }catch{console.warn('Settings saved. Previous configuration is in local history.');}
      console.log('Server settings updated:',[...keys].join(', '));
      return {text:'Applied '+keys.size+(keys.size===1?' change':' changes')+' to this world. Saved for next time.',settings:snapshot};
    }finally{busy=false;}
  }
  return {request};
}
module.exports={install,parse,display,edited,present,serialize,stock};
