'use strict';
// Native Z1 recipes and per-survivor learning. Keep catalogue data separate
// from character progress. No inventory unlocks or account rewards here.
const {runtime}=require('./world.cjs');
const path=require('node:path');
const {guest}=require('./friends.cjs');
const captured=require(path.join(runtime,'data/2016/dataSources/ClientDiscoveries.json')).recipes;
const sorted=components=>components.map(t=>t.itemDefinitionId).sort((a,b)=>a-b);
function combination(ids){
  // The wire field is four unsigned item numbers, lowest in the most
  // significant occupied word. A JS bitwise shift drops the first two.
  if(!ids.length||ids.length>4||ids.some(id=>!Number.isInteger(id)||id<1||id>65535))return;
  return '0x'+ids.reduce((n,id)=>(n<<16n)|BigInt(id),0n).toString(16).padStart(16,'0');
}
function makeBook(local){
  const {Items:I,FilterIds:F}=local('models/enums');
  const original=local('data/Recipes').recipes,book=structuredClone(original);
  for(const row of Object.values(book)){
    if([I.IED,I.LANDMINE,I.TRAP_IGNITION_KIT,I.AMMO_ARROW_EXPLOSIVE].includes(row.rewardId)){
      delete row.requireWorkbench;row.requireWeaponWorkbench=true;
    }
  }
  const add=(id,filterId,flags={})=>{
    const source=captured.find(row=>row.itemDefinitionId===id);
    if(!source||Object.values(book).some(r=>r.rewardId===id))throw Error('Incompatible recipe '+id);
    book[2000+source.recipeId]={rewardId:id,filterId,...flags,
      components:source.components.map(({itemDefinitionId,requiredAmount})=>({itemDefinitionId,requiredAmount}))};
  };
  add(I.PUNJI_STICK_ROW,F.SURVIVAL);
  add(I.BRAIN_TREATED,F.SURVIVAL,{requireMixer:true});
  add(2483,F.WEAPONS,{requireWeaponWorkbench:true}); // upgraded Toxic AK
  add(3371,F.WEAPONS); // Blue Crescendo
  add(2514,F.SURVIVAL); // medicated bandage
  add(2515,F.SURVIVAL); // suppressant syringe
  add(1510,F.SURVIVAL); // infected blood syringe
  for(const id of [2516,2504,2513])add(id,F.COMPONENT,{requireMixer:true});
  const basics=new Set([I.BANDAGE,I.WOOD_STICK,I.WOOD_PLANK,I.CAMPFIRE,I.BACKPACK_SATCHEL,
    I.WEAPON_BOW_MAKESHIFT,I.AMMO_ARROW,I.WEAPON_SPEAR,I.METAL_BAR,I.SHARD_PLASTIC]);
  const starter=new Set(Object.keys(book).filter(k=>basics.has(book[k].rewardId)||
    book[k].components.length>4||[F.COOKING,F.FURNACE].includes(book[k].filterId)).map(Number));
  return {book,starter,previous:new Set(Object.keys(original).map(Number))};
}
function catalog(zone,character,book){
  const view=Object.create(character);view.recipes=book;
  const rendered=view.pGetRecipes(zone);
  const exact=new Map(),subsets=new Map(),recipes=[];
  for(const recipe of rendered){
    const recipeId=recipe.recipeId,ingredients=sorted(book[recipeId].components);
    if(!combination(ingredients)||ingredients.length!==recipe.components.length)continue;
    const key=combination(ingredients);
    if(!exact.has(key))exact.set(key,[]);
    exact.get(key).push(recipeId);
    recipes.push({...recipe,unk:recipeId,memberOnly:false,
      components:recipe.components.map(c=>({...c,unknownDword3:-1,itemDefinitionId2:c.itemDefinitionId}))});
    for(let mask=1;mask<1<<ingredients.length;mask++){
      const id=combination(ingredients.filter((v,i)=>(mask&(1<<i))!==0));
      if(!subsets.has(id))subsets.set(id,new Set());
      subsets.get(id).add(recipeId);
    }
  }
  function remaining(known){
    const available=recipes.filter(v=>!known.has(v.recipeId));
    const unkArray1=[],unkArray2=[];
    for(const [unknownQword1,set] of subsets){
      const values=Array.from(set).filter(i=>!known.has(i));
      if(values.length)unkArray1.push({unknownQword1,unkArray1:values.map(id=>({unknownDword1:id,unknownDword2:id}))});
    }
    for(const [unknownQword1,rows] of exact)for(const id of rows)
      if(!known.has(id))unkArray2.push({unknownQword1,unknownDword1:id});
    return {recipes:available,unkArray1,unkArray2};
  }
  return {exact,remaining,rendered};
}
// Several guests may ask for 31 KB each in the same frame. Leave capacity
// for movement by starting only one large discovery reply at a time. Never
// change the original reliable packet. The host and LAN have no wait.
function menuSender(zone,now=()=>performance.now(),later=setTimeout){
  const pending=new Map();
  let next=0,scheduled=false;
  function pump(){
    scheduled=false;
    for(const [c,item] of pending){
      if(zone._clients[c.sessionId]!==c||c.character!==item.character||c.isLoading||!item.character.isReady){
        pending.delete(c);continue;
      }
      const at=now(),rate=zone.discovery.sharedRate();
      if(rate&&at<next){
        scheduled=true;
        later(pump,Math.ceil(next-at)).unref();
        return;
      }
      pending.delete(c);
      next=rate?at+item.bytes.length/rate:at;
      zone.sendRawDataReliable(c,item.bytes);
    }
  }
  return (c,bytes)=>{
    if(bytes.length<4096||!zone.discovery.sharedRate?.()||!guest(c.loginSessionId)||c.isLoading||!c.character.isReady){
      pending.delete(c);
      zone.sendRawDataReliable(c,bytes);
      return;
    }
    // One pending snapshot per session. A newly learned recipe replaces
    // the old response without moving this survivor to the back of the line.
    pending.set(c,{character:c.character,bytes});
    if(!scheduled)pump();
  };
}
function install(zone,local){
  const sendMenu=menuSender(zone);
  const {book,starter,previous}=makeBook(local);
  let menu;
  const byCharacter=new WeakMap(),encoded=new Map();
  const all=Object.keys(book).map(Number);
  const enabled=()=>zone.survivalRules?.recipeDiscovery!==false;
  const menuFor=c=>menu??=catalog(zone,c.character,book);
  function select(character){
    const known=byCharacter.get(character);
    if(!known)return;
    character.recipes=Object.fromEntries((enabled()?Array.from(known):all).map(id=>[id,book[id]]));
    character.classicRecipes=Array.from(known).sort((a,b)=>a-b);
  }
  function initialize(character,row){
    const first=row.position?.length>=3&&row.position[0]===0&&row.position[1]===0&&row.position[2]===0;
    const learned=Array.isArray(row.classicRecipes)?row.classicRecipes.filter(id=>Number.isSafeInteger(id)&&book[id])
      :first?[]:Array.from(previous);
    const known=new Set([...starter,...learned]);
    byCharacter.set(character,known);select(character);
  }
  function refresh(c,sendList=false){
    const known=byCharacter.get(c.character);
    if(!known)return;
    if(sendList){
      select(c.character);
      zone.sendData(c,'Recipe.List',{recipes:c.character.pGetRecipes(zone)});
    }
    // The discovery view contains only static catalogue rows selected by
    // this exact set of known recipe IDs. Never cache inventory or player
    // state. The lookup key changes as soon as a discovery is accepted.
    const active=enabled(),key=active?[...known].sort((a,b)=>a-b).join(','):'all';
    let bytes=encoded.get(key);
    if(bytes)encoded.delete(key);
    else{
      const data=menuFor(c).remaining(active?known:new Set(all));
      bytes=zone._protocol.pack('Recipe.Discoveries',data);
      if(!bytes)throw Error('Discovery menu did not encode.');
      if(encoded.size>=12)encoded.delete(encoded.keys().next().value);
    }
    encoded.set(key,bytes);
    sendMenu(c,bytes);
  }
  function discover(c,componentHash){
    if(!enabled()||c.isLoading||!c.character.isAlive||!c.character.isReady||typeof componentHash!=='string'||
       !/^0x[0-9a-f]{1,16}$/i.test(componentHash))return false;
    const key='0x'+componentHash.slice(2).padStart(16,'0').toLowerCase();
    const char=c.character,known=byCharacter.get(char);
    const ids=menuFor(c).exact.get(key)?.filter(id=>!known?.has(id));
    if(!known||!ids?.length)return false;
    // Discovery proves possession of one real sample of each ingredient.
    // It grants knowledge only. The actual recipe consumes its full cost.
    const owned=new Set();
    for(const bag of Object.values(char._containers))
      for(const item of Object.values(bag.items))if(item.stackCount>0)owned.add(item.itemDefinitionId);
    if(sorted(book[ids[0]].components).some(id=>!owned.has(id))){
      zone.sendChatText(c,'Carry one of each ingredient to learn this combination.');
      return false;
    }
    for(const id of ids)known.add(id);
    select(char);
    zone.sendData(c,'Recipe.Add',{recipes:menuFor(c).rendered.filter(r=>ids.includes(r.recipeId))});
    refresh(c);
    return true;
  }
  const load=zone.loadCharacterData.bind(zone);
  zone.loadCharacterData=async(c,row,...args)=>{
    await load(c,row,...args);
    initialize(c.character,row);
  };
  function sync(){
    for(const c of Object.values(zone._clients)){
      if(!byCharacter.has(c.character))continue;
      if(!c.isLoading&&c.character.isReady)refresh(c,true);else select(c.character);
    }
  }
  zone.discovery={book,starter,initialize,refresh,discover,sync};
}
module.exports={install,combination,makeBook,menuSender};
