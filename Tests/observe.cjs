'use strict';
// Lab only. Compare original saved data with the server's in-memory state.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {read,write,root}=require('../Launcher/world.cjs');
const values=o=>Object.values(o||{});
const near=(a,b)=>Array.from(a||[]).length===b.length&&b.every((v,i)=>Math.abs(a[i]-v)<0.01);
const list=bag=>values(bag).map(i=>[i.itemDefinitionId,i.stackCount,i.itemGuid]).sort();
const gear=c=>[list(c._loadout),values(c._containers).map(b=>[b.itemDefinitionId,list(b.items)]).sort()];
function observe(zone,p,id) {
  assert(p.lab&&p.base===path.join(root,'State','Lab'));
  const h=path.join(p.world,'h1emu');
  const load=file=>read(path.join(h,file+'.json'));
  const proof={server:'0.50.0',savedAt:new Date().toISOString()};
  const proofFile=path.join(p.logs,'compare-'+id+'.json');
  const save=()=>write(proofFile,proof);
  for(const [file,bag] of Object.entries({vehicles:zone._vehicles,construction:zone._constructionFoundations,worldconstruction:zone._worldLootableConstruction})) {
    const rows=load('worlddata/'+file);
    const present=rows.filter(r=>bag[r.characterId]);
    const same=present.filter(r=>near(bag[r.characterId].state.position,r.position));
    proof[file]={saved:rows.length,sameId:present.length,samePosition:same.length};
  }
  const chars=load('single_player_characters2016');
  proof.roster=chars.length;
  proof.localItemCount=load('single_player_accountitems').length;
  save();
  zone.hookManager.hook('OnLoadedCharacterData',client=>{
    const c=client.character,old=chars.find(r=>r.characterId===c.characterId);
    if(!old)return;
    proof.characters??={};
    proof.characters[old.characterName]={name:c.name===old.characterName,model:c.actorModelId===old.actorModelId,
      position:near(c.state.position,old.position),equipmentAndInventory:JSON.stringify(gear(c))===JSON.stringify(gear(old)),
      resources:Object.keys(old._resources||{}).every(k=>c._resources[k]===old._resources[k])};save();
  });
  zone.hookManager.hook('OnClientFinishedLoading',()=>{proof.finishedLoading=true;save();});
  require('./meeting.cjs')(zone,p,id);
}
module.exports=observe;
