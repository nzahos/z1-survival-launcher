'use strict';
// This is applied only to the in-process, open-source server tables. It
// never rewrites the installation, a stored item or any client resource.
const assert=require('node:assert/strict'),path=require('node:path');
const {runtime,hash}=require('./world.cjs');
let installed=false;
function checked(name,digest){
  const file=path.join(runtime,'data/2016/dataSources',name+'.json');
  assert.equal(hash(file),digest,'Review compatibility data for '+name);
  return require(file);
}
// Keep the Dec 2016 visual and audio vocabulary. Preserve the corrected
// hip-fire cones, recurve fire groups and the extra crash-fix fire mode.
// The swap table predates upstream's Dec 2025 reduction to 150 ms.
function weapons(){
  const data=checked('ServerWeaponDefinitions','60593c0e611d5ea066780687b0de19ff158a9e5ca903c5b4383b030a89536e25');
  const shots=checked('ServerProjectileDefinitions','f96b11a87e41f3373982ef874ba50e82adbd2cb2e71ce2bd146b486b9bb8984e');
  const mode=id=>data.FIRE_MODE_DEFINITIONS[id].DATA.DATA;
  for(const [ms,ids] of [
    [750,[1373]],
    [550,[6,1374,1405,1424]],
    [250,[1400,1403,1434,1451]],
    [466,[1406,1407,1408,1409,1431,1432,1435,1442,1446,1448,1449,1450,1452,1455,1456,1457]]
  ])for(const id of ids){
    const gun=data.WEAPON_DEFINITIONS[id].DATA;
    assert.equal(gun.EQUIP_MS,150);
    gun.EQUIP_MS=ms;
  }
  Object.assign(mode(20).SWAY_AMPLITUDE,{SWAY_AMPLITUDE_X:1,SWAY_AMPLITUDE_Y:.5});
  Object.assign(mode(20).SWAY_PERIOD,{SWAY_PERIOD_X:7,SWAY_PERIOD_Y:7});
  // Groups 25/26 and 29/30 don't exist here. Use the assault rifle
  // muzzle and sights groups already used by the other AK fire modes.
  for(const [id,old,group] of [[78,25,3],[79,26,4],[165,25,3],[308,29,3],[309,30,4]]){
    assert.equal(mode(id).EFFECT_GROUP,old);
    mode(id).EFFECT_GROUP=group;
  }
  const byId=new Map(shots.PROJECTILE_DEFINITIONS.map(r=>[r.ID,r.DATA]));
  for(const id of [19000,19002,70040,70041,70047,70053,70055,70063,70126,70149]){
    const p=byId.get(id);
    assert(p.TRACER_EFFECT_ID>5669&&p.FP_TRACER_EFFECT_ID>5669);
    // The local bullet trail is already used by both views of other
    // firearms. Keep each projectile's own frequency and hide distance.
    p.TRACER_EFFECT_ID=p.FP_TRACER_EFFECT_ID=501;
  }
  // Route single projectiles through native start/stop pairs. This does
  // not create extra AI noise or a second shot. Don't emit a loop per
  // shotgun pellet or replace the special projectile effects.
  for(const id of [19000,19002,70053,70055,70063,70126,70149]){
    const p=byId.get(id);
    assert.equal(p.PROJECTILE_EFFECT_ID,0);
    p.PROJECTILE_EFFECT_ID=5275;
  }
  for(const id of [70041,70101])byId.get(id).PROJECTILE_EFFECT_ID=5276;
  for(const id of [70038,70046,70054,70061,70062,70064,70066,70067,70068,70069,70070,70071]){
    const p=byId.get(id);
    assert(p.MODEL_FILE_NAME==='Projectile_LongBow01_Arrow.adr'&&!p.PROJECTILE_EFFECT_ID);
    p.PROJECTILE_EFFECT_ID=5282;
  }
}
function install(){
  if(installed)return;
  const items=checked('ServerItemDefinitions','ab4785dd4540001b4662fc949a621660755693398915892970be74ea55413c90');
  const containers=checked('ContainerDefinitions','cdac0b25f44595ee9b2abfe37664281e2344f98aa4e0d0913676085a7346ae95');
  assert.deepEqual([items[11].BULK,items[1800].BULK,containers[77].MAXIMUM_SLOTS,containers[77].MAX_BULK],[50,1,10,5000]);
  assert.equal(items[1800].CODE_FACTORY_NAME,'AccountRecipe');
  assert.equal(items[1698].PARAM1,77);
  // Three additional server rows accidentally inherited another row's
  // identity. Keep the public key used by rewards, inventory and old saves.
  const mismatches=Object.keys(items).filter(k=>Number(k)!==items[k].ID);
  assert.deepEqual(mismatches.map(k=>[Number(k),items[k].ID]),[[5046,5023],[5074,5073],[5374,5375]]);
  for(const key of mismatches)items[key].ID=Number(key);
  items[11].BULK=10;
  items[1800].BULK=0;
  // For external containers zero means that bulk is unrestricted.
  // Carrying limits on clothing and bags remain in force on withdrawal.
  containers[77].MAXIMUM_SLOTS=9999;
  containers[77].MAX_BULK=0;
  weapons();
  installed=true;
}
function freshWorld(src,once){
  // Skip the community memorial gift on fresh maps. Do not identify,
  // remove or modify any existing stash in a saved world.
  const first=src.indexOf('if (isANewWorld) {');
  const end=src.indexOf('if (!this._soloMode) {',first);
  const gift=src.slice(first,end);
  assert(first>=0&&end>first&&gift.includes('.placeStashEntity(')&&gift.split('stash.lootItem(').length===7);
  return once(src,gift,'');
}
module.exports={install,freshWorld};
