'use strict';
const {floorHeight}=require('./ground.cjs');
// Old file-backed worlds ignored the population field. Keep their one-player
// access when they have the stock, unreachable ten-player setting.
function migrate(config){
  const keys=[];
  if(config.airdrop?.minimumPlayers===10){
    config.airdrop.minimumPlayers=1;keys.push('airdrop.minimumPlayers');
    if(config.airdrop.zombieSpawnRadius===.5){
      config.airdrop.zombieSpawnRadius=8;keys.push('airdrop.zombieSpawnRadius');
    }
  }
  return keys;
}
function install(z,local){
  const {Items:I,ModelIds:M}=local('models/enums'),m=z.airdropManager;
  const connected=()=>Object.keys(z._clients).length;
  const enough=()=>connected()>=m.minimumPlayers;
  m.sendDeliveryStatus=()=>{
    const status=!enough()?2:!m.allowedAirdropSpawn()?1:0;
    z.sendDataToAll('Command.DeliveryManagerStatus',{deliveryAvailable:status===0?1:0,status});
  };
  const use=z.useAirdrop.bind(z);
  z.useAirdrop=(c,owner,item)=>{
    if(z._clients[c.sessionId]!==c||!c.character.isAlive||c.character.isRespawning||c.isLoading||!item)return;
    if(!enough()&&!c.isDebugMode){z.sendAlert(c,'Not enough survivors for a delivery.');return;}
    // A previous HUD action may have finished after the code changed
    // hands, or after the caller walked away from storage.
    if(item.itemDefinitionId===I.AIRDROP_CODE&&
      (!owner||(owner!==c.character&&z.crafting.mount(c)!==owner)||
       owner.getInventoryItem(item.itemGuid)!==item||item.stackCount<1))return;
    return use(c,owner,item);
  };
  const drop=m.spawnAirdrop.bind(m);
  m.spawnAirdrop=(pos,...args)=>{
    if(!pos||!Number.isFinite(pos[0]+pos[1]+pos[2]))return false;
    const p=new Float32Array(pos);
    const {terrain,anchor}=z.ground;
    if(terrain)terrain.focus([p,...Object.values(z._characters).map(u=>u.state.position)]);
    p[1]=floorHeight(p,terrain,anchor);
    return drop(p,...args);
  };
  const create=z.worldObjectManager.createAirdropContainer.bind(z.worldObjectManager);
  z.worldObjectManager.createAirdropContainer=(server,point,type)=>{
    point[1]=floorHeight(point,z.ground.terrain,z.ground.anchor);
    return create(server,point,type);
  };
  m.spawnAirdropZombies=(pos,count=m.zombiesPerAirdrop,radius=m.zombieSpawnRadius)=>{
    const choose=()=>Math.random()<.5?M.ZOMBIE_MALE_WALKER:M.ZOMBIE_FEMALE_WALKER;
    return z.ground.place(pos,new Float32Array([0,0,0,1]),choose,0,count,radius);
  };
}
function patches(edit,once){
  edit('managers/airdropmanager.js','a00d71df15b5f45619a9aa9df076d0a7dfc54be6377f00a5884df9e2f1d4b454',src=>{
    // Retain the delivery slot until the crate reaches the ground, even
    // with a fast plane and a slow descent chosen in live settings.
    const end='}, movementSpeed);';
    return once(src,end,'}, type==="normal"?Math.max(movementSpeed,Math.ceil(tickAtPos+config.crateDropSpeed)):movementSpeed);');
  });
}
module.exports={migrate,install,patches};
