'use strict';
// Scoped source overlay for the GPL-3.0 server, NOT the game. Only the
// hash-checked, compiled 0.50.0 JS modules below are adjusted in this Node
// process. The stock build and source remain available for comparison.
const assert=require('node:assert/strict');
const path=require('node:path'),fs=require('node:fs');
const {pathToFileURL}=require('node:url');
const {registerHooks}=require('node:module');
const {runtime,hash}=require('./world.cjs');
let loaded;
function once(src,before,after) {
  const at=src.indexOf(before);
  assert(at!==-1&&at===src.lastIndexOf(before),'Server release changed. Recheck the 2016 compatibility edits.');
  return src.slice(0,at)+after+src.slice(at+before.length);
}
function inventoryPackets(src){
  src=require('./motion.cjs').handlers(src,once);
  // Track time only at the server's normal, synchronized player release.
  const release='if (!client.characterReleased)\n                    return;\n                if (isFirstReleased) {';
  src=once(src,release,release.replace('if (isFirstReleased) {','server.survivalTime?.release(client);\n                if (isFirstReleased) {'));
  const dismantle='case enums_1.ItemUseOptions.SALVAGE:';
  src=once(src,dismantle,dismantle+' if(server.crafting&&!server.isBattleRoyale()) return server.crafting.salvage(client,character,item,count,animationId);');
  src=once(src,'vehicle.hotwire(server);','vehicle.hotwire(server,client,item);');
  src=once(src,'case "Recipe.Discovery":',`case "Recipe.Discovery":
                server.discovery?.refresh(client);
                break;
            case "Recipe.RequestDiscovery":
                server.discovery?.discover(client,packet.data.componentHash);`);
  src=once(src,'new craftmanager_1.CraftManager(client, server, packet.data.recipeId, packet.data.count);',
    `if(server.crafting) return server.crafting.start(client,packet.data.recipeId,packet.data.count);
        new craftmanager_1.CraftManager(client, server, packet.data.recipeId, packet.data.count);`);
  // Original checks on ownership, mounted containers and distance have
  // already run at both insertion points. A drop within a backpack must
  // not invoke the ordinary unequip routine, which unloads ammunition.
  const weapon=`if (item.weapon) {
                        const weaponAmmoId = server.getWeaponAmmoId(item.itemDefinitionId, item.weapon.currentFiregroupIndex, item.weapon.currentFiremodeIndex);`;
  src=once(src,weapon,`if (server.inventorySlots && sourceContainer === targetContainer) {
                        return server.inventorySlots.move(client,sourceCharacter,sourceContainer,item,newSlotId,count);
                    }
                    `+weapon);
  const remount='// remount container if trying to move around items in one container since slotIds aren\'t setup yet';
  return once(src,remount,`if (server.inventorySlots && sourceCharacter.getContainerFromGuid(containerGuid) === sourceContainer) {
                    return server.inventorySlots.move(client,sourceCharacter,sourceContainer,item,newSlotId,count);
                }`);
}
function inventoryWire(src){
  src=once(src,'pGetInventoryItems(server) {',`pGetInventoryItems(server) {
        if (server.inventorySlots) for(const container of Object.values(this._containers)) server.inventorySlots.layout(container);`);
  return once(src,`items: Object.values(container.items).map((item, idx) => {
                container.items[item.itemGuid].slotId = idx + 1;`,
    `items: (server.inventorySlots?.layout(container) ?? Object.values(container.items)).map((item, idx) => {
                if (!server.inventorySlots) container.items[item.itemGuid].slotId = idx + 1;`);
}
function recurve(src){
  src=require('./definitions.cjs').freshWorld(src,once);
  src=require('./motion.cjs').zone(src,once);
  // Legacy solo characters can have lastLoginDate="0x0". Adding the
  // time since 1970 on logout sends their survival start decades ahead.
  const shift='client.character.metrics.startedSurvivingTP +=\n                Date.now() - Number(client.character.lastLoginDate);';
  src=once(src,shift,'if (!this.survivalTime) '+shift);
  // Only the serialized file adapter releases the guard on completion.
  // No stale timer can drop the guard while a subsequent save is active.
  const cooldown=`setTimeout(() => {
                this._isSaving = false;
            }, 10000);`;
  src=once(src,cooldown,'if(this._soloMode && this.privateSaveQueue) this._isSaving = false; else '+cooldown);
  const remove='vehicle.removeHotwireEffect(this);';
  assert.equal(src.split(remove).length,3,'Expected driver and HUD cancellation paths');
  src=src.replaceAll(remove,'if(vehicle.getDriver(this)===client.character) '+remove);
  src=once(src,'item.slotId = Object.keys(container.items).length;',
    'item.slotId = this.inventorySlots?.slot(container,item) ?? Object.keys(container.items).length;');
  // The bundled crowd lerps its last interpolated output toward the new
  // simulation state using elapsed % step. An exact tick leaves it frozen
  // and a near tick can cut across corners and suspend feet over a slope.
  src=once(src,'const navPos = npc.navAgent.interpolatedPosition;','const navPos = npc.navAgent.position();');
  src=once(src,'updatePathfindingPositions() {','updatePathfindingPositions() {\n        this.ground?.refresh();');
  src=once(src,'const gamePos = recast_1.NavManager.navToGame(navPos);',
    'const gamePos = recast_1.NavManager.navToGame(navPos);\n                if (this.ground) { this.ground.step(npc,gamePos); continue; }');
  const grid='this._spawnGrid.forEach((spawnCell) => {';
  src=once(src,grid,'if(this.hazards) this.hazards.mark(client); else '+grid);
  const cell='this.calculatePosFromSpawnCell(this._spawnGrid[(0, utils_1.randomIntFromInterval)(0, 99)])';
  src=once(src,cell,'this.hazards ? this.calculatePosFromSpawnCell(this.hazards.automatic(client)) : '+cell);
  // Select the noise by weapon definition. A firearm and its skins often
  // have different item ids. Reject a repeated shot before making an AI
  // event, consuming a second round or awarding challenge credit.
  const fire='switch (weaponItem.weapon.itemDefinitionId) {';
  const begin=src.indexOf(fire),end=src.indexOf('/*if (!client.vehicle.mountedVehicle && this.fairPlayManager.fairPlayValues)',begin);
  if(begin===-1||end<=begin||end-begin>6000)throw Error('Unexpected weapon fire block');
  const effects=src.slice(begin,end);
  if(!effects.includes('weaponItem.weapon.ammoCount -= 1;')||!effects.includes('GLOBAL_DISARMAMENT'))throw Error('Incomplete weapon fire block');
  src=once(src,effects,'');
  const launch='let hitNumber = 0;';
  const sounds=once(once(effects,fire,'switch (weaponDefinitionId) {'),
    'case enums_1.WeaponDefinitionIds.WEAPON_AK47_SKULL:', 'case 1424: case enums_1.WeaponDefinitionIds.WEAPON_AK47_SKULL:');
  src=once(src,launch,sounds+launch);
  // Capture the selected ammunition when the shot leaves the weapon. The
  // base and both skins have weapon definition 1399, with three firegroups.

  src=once(src,'weaponItem: weaponItem,',`weaponItem: weaponItem,
                recurveAmmo: weaponDefinitionId === enums_1.WeaponDefinitionIds.WEAPON_BOW_RECURVE
                    ? this.getWeaponAmmoId(weaponItem.itemDefinitionId, weaponItem.weapon.currentFiregroupIndex, weaponItem.weapon.currentFiremodeIndex)
                    : undefined,`);
  src=once(src,`else if (itemDefinition.ID == enums_1.Items.WEAPON_BOW_RECURVE) {
            this.createThrowableProjectile(client, packet, itemDefinition, false, true);`,
    `else if (weaponDefinitionId === enums_1.WeaponDefinitionIds.WEAPON_BOW_RECURVE) {
            if (client.fireHints[packet.packet.sessionProjectileCount]?.recurveAmmo === enums_1.Items.AMMO_ARROW_EXPLOSIVE)
                this.createThrowableProjectile(client, packet, this.getItemDefinition(enums_1.Items.WEAPON_BOW_RECURVE), false, true);`);
  // The old base-bow special case fired BEFORE normal target and FairPlay
  // checks and exploded even wood. Move blast resolution AFTER those checks.
  src=once(src,`if (weaponItem.itemDefinitionId == enums_1.Items.WEAPON_BOW_RECURVE) {
            const projectile = Object.values(this._throwableProjectiles).find((p) => p.projectileUniqueId === fireHint.projectileUniqueId);
            if (projectile) {
                projectile.applyPosition(packet.hitReport.position);
                projectile.onTrigger(this);
            }
            return;
        }`,`if (fireHint.recurveAmmo !== undefined) {
            const mark = fireHint.marked;
            if (fireHint.resolved || !fireHint.recurveAmmo || !mark || !mark.position || !hitReport.position ||
                mark.characterId !== hitReport.characterId || Math.abs(gameTime - mark.gameTime) > 5 ||
                !(utils_1.getDistance(mark.position, hitReport.position) <= 0.1)) return;
        }`);
  src=once(src,'const hitValidation = this.validateHit(client, entity);',`const hitValidation = this.validateHit(client, entity);
        if (!hitValidation.isValid) return;
        if (fireHint.recurveAmmo !== undefined) {
            fireHint.resolved = true;
            if (fireHint.recurveAmmo === enums_1.Items.AMMO_ARROW_EXPLOSIVE) {
                const projectile = Object.values(this._throwableProjectiles).find(p =>
                    p.projectileUniqueId === fireHint.projectileUniqueId &&
                    p.managerCharacterId === client.character.characterId &&
                    p.itemDefinitionId === enums_1.Items.WEAPON_BOW_RECURVE);
                if (projectile) {
                    projectile.applyPosition(hitReport.position);
                    projectile.onTrigger(this);
                }
                return;
            }
        }`);
  return once(src,'switch (this.getWeaponAmmoId(weaponItem.itemDefinitionId, weaponItem.weapon?.currentFiregroupIndex',
    'switch (fireHint.recurveAmmo ?? this.getWeaponAmmoId(weaponItem.itemDefinitionId, weaponItem.weapon?.currentFiregroupIndex');
}
function library(){
  if(loaded)return loaded;
  const files=new Map();
  function edit(file,digest,transform){
    const target=path.join(runtime,'out','servers','ZoneServer2016',file);
    assert.equal(hash(target),digest,'Unsupported server module '+file);
    assert(!require.cache[target],'Load the server overlay before constructing the zone');
    const src=fs.readFileSync(target,'utf8').replaceAll('\r\n','\n');
    files.set(pathToFileURL(target).href,transform(src));
  }
  edit('../../utils/recast.js','42c0dabd83f3f91aefa3d1460e19b8a1b246a2a6628764127ab3cfe1fa2e17a1',src=>{
    src=once(src,'this.crowd.update(this.updateFrequency, timeSinceLastCalled, 1);',
      'this.advanceCrowd(timeSinceLastCalled);');
    const start=src.indexOf('createAgent(gamePos) {');
    const end=src.indexOf('const agent = this.crowd.addAgent(spawnPoint,',start);
    assert(start>0&&end>start);
    return once(src,src.slice(start,end),`createAgent(gamePos,spawnerId=0) {
        const spawnPoint=this.npcStart(gamePos,spawnerId);
        if (!spawnPoint) return;
        `);
  });
  edit('handlers/commands/commands.js','ee4ab96253716286ee90cd431b8187b0f2a171ff821e2bbdd5a5e48085df2529',src=>{
    const spawn='for (let i = 0; i < count; i++) {\n                const offsetX = (Math.random() - 0.5) * 2 * scatterRadius;';
    return once(src,spawn,'if(server.ground) return server.ground.scatter(client,modelId,npcIdMap[args[0]],count,scatterRadius); '+spawn);
  });
  edit('entities/npc.js','d2fac6f7b9677c60f2946111d05294f302326cd6bfc47cd18411c8f52eef3359',src=>{
    src=once(src,'this.server.navManager.createAgent(this.state.position);',
      'this.server.navManager.createAgent(this.state.position,this.spawnerId);');
    // PvE filters the attacker's character id. Mirroring the victim's id
    // there made every claw or bite look like a hit from another player.
    src=once(src,'characterId: client.character.characterId,','characterId: this.characterId,');
    src=once(src,'if (mountedVehicleId) {','if (mountedVehicleId && !this.server.survivalCombat?.exposed(client)) {');
    const bite='if (this.server.isSurvival() && this.server.infectionEnabled) {';
    src=once(src,bite,'if(this.server.medicine) this.server.medicine.expose(this,client); else '+bite);
    const award='if (!preRewardedItems.includes(selectedRange.item.itemDefId)) {';
    src=once(src,award,award+' count=1;'); // a prior double must not carry over
    const damage='async damage(server, damageInfo) {';
    src=once(src,damage,damage+' if(this.isAlive && damageInfo.damage>0) server.senses?.attacked(this,damageInfo.entity);');
    // Body pitch driven by a vertical correction over a tiny XZ step can
    // flip a whole humanoid. The NPC animation already handles the upper body.
    const tilt='const frontTilt = Math.atan2(dy, horizontalDist);';
    assert.equal(src.split(tilt).length,3);
    return src.replaceAll(tilt,'const frontTilt = this.server.ground?.isZombie(this) ? 0 : Math.atan2(dy, horizontalDist);');
  });
  edit('managers/worldobjectmanager.js','2836345faa3e53212d2c54b551f19e465080574bcc2c0f17cc6259c1a167efb5',src=>{
    // This static fragment exists in the original map but has no network
    // model in either table. Keep it on the map instead of hiding it and
    // sending a replacement with an undefined model and no hit effect.
    const destroyable='Z1_destroyables.forEach((propType) => {';
    src=once(src,destroyable,destroyable+`
            if (propType.actorDefinition === "Common_Props_Signs_StopSign_Parts02.adr" &&
                propType.instances.length === 1 && propType.instances[0].id === 714074562 &&
                propType.instances[0].modelId == null) return;`);
    // Three fixed residential hinges have a second model at the same
    // opening. Both were interactive and opening one still left it blocked.
    // Scope this filter to the original map loader and the measured pairs.
    src=once(src,'createDoors(server) {','createDoors(server) { const hinges = new Map();');
    const visit='doorType.instances.forEach((doorInstance) => {';
    src=once(src,visit,visit+`
                const {position:p,rotation:r,scale:s}=doorInstance;
                const key=Math.round(p[0]*10)+','+Math.round(p[1]*10)+','+Math.round(p[2]*10);
                if(modelId===9171||modelId===9497)hinges.set(key,{modelId,p,r,s});
                else if(modelId===9167||modelId===9165){
                    const other=hinges.get(key);
                    if(other?.modelId===(modelId===9167?9171:9497)&&
                       r.every((v,i)=>v===other.r[i])&&s.every((v,i)=>v===other.s[i])&&
                       Math.hypot(p[0]-other.p[0],p[2]-other.p[2])<.02&&Math.abs(p[1]-other.p[1])<.05)return;
                }`);
    src=once(src,'case "Hospital":','break;\n            case "Hospital":');
    // The replenishment worker plans spawns off-thread. Keep the main
    // loop available while projecting and instantiating them, including
    // rejected candidates. Refresh occupancy after each yield and include
    // every NPC created in the current synchronous slice.
    const start=src.indexOf('let i = 0;',src.indexOf('const plan = await worker.createNpcPlan('));
    const end=src.indexOf('\n        }\n        catch (error)',start);
    assert(start>0&&end>start&&end-start<550);
    src=once(src,src.slice(start,end),`let occupied=Object.values(server._npcs);
            let due=performance.now()+2,processed=0;
            for (const entry of plan) {
                if(processed>=12||performance.now()>=due){
                    await promises_1.scheduler.yield();
                    due=performance.now()+2;
                    processed=0;
                    occupied=Object.values(server._npcs);
                }
                processed++;
                if(occupied.length>=this.npcSpawnCap) break;
                const pos=server.navManager.spawnFoot(entry.position,entry.spawnerId,server,occupied);
                if(!pos) continue;
                const npc=this.createNpc(server,entry.modelId,pos,new Float32Array((0,utils_1.eul2quat)(new Float32Array(entry.rotation))),entry.spawnerId,entry.npcId);
                if(npc)occupied.push(npc);
            }`);
    return once(src,'this.createNpc(server, modelId, new Float32Array(npcInstance.position),',
      `const spawnFoot=server.navManager.spawnFoot(npcInstance.position,npcInstance.id,server);
                    if(!spawnFoot) continue;
                    this.createNpc(server, modelId, spawnFoot,`);
  });
  // Both Wood Spear item rows point to the same weapon definition. Its
  // primary melee ability was landing in the unarmed right-hook fallback.
  // Preserve the original item ID, validation, impact and target handling.
  edit('managers/abilitiesmanager.js','4ec92351374668dc434d1a4ed61415234a73cb62987e7d0834a9807d3ad6d42d',src=>
    once(src,'case enums_1.Items.WEAPON_MACHETE01:',`case enums_1.Items.WEAPON_SPEAR:
            case 3454:
                effectString += "Blade_ForwardStab";
                meleeType = enums_1.MeleeTypes.BLADE;
                damage *= 3;
                break;
            case 1727: // lead pipe
                effectString += "Blunt_ForehandChop";
                meleeType = enums_1.MeleeTypes.BLUNT;
                damage *= 2;
                break;
            case 1707: case 1747: case 3062: // axe and hatchet variants
            case 2962: case 2963: case 2964: case 2965: case 3402: // katana variants
            case 3039: // second machete definition
            case 3371: // Blue Crescendo shares the katana slash
            case enums_1.Items.WEAPON_MACHETE01:`));
  edit('zoneserver.js','6a434efb461ad7df0907a2437e1f1dea7683349b3a1dc563cc12ad83bf3426bf',recurve);
  edit('zonepackethandlers.js','79e56d591eb0e2cbdafc1b831418a58d50f58b4959b73733edcda30743d17287',inventoryPackets);
  edit('entities/basefullcharacter.js','28d12c8cd5685bfaae3b2d1dbd98ff085a0e21b984ea0de876fbf8be9510384d',inventoryWire);
  require('./network.cjs').patches(edit);
  require('./senses.cjs').patches(edit,once);
  require('./hazards.cjs').patches(edit,once);
  require('./delivery.cjs').patches(edit,once);
  require('./ignition.cjs').patches(edit,once);
  edit('entities/character.js','9d5514ff2b07bd20e02b932d049a16274fada1381e96e81621777dc98462ae02',src=>{
    for(const name of ['startVirusBurnTick','startImmunityFadeTick']){
      const start=name+'(client, server) {';
      src=once(src,start,start+' if(server.medicine) return server.medicine.start(client);');
    }
    const heal='client.character._resources[enums_1.ResourceIds.HEALTH] += 100;';
    src=once(src,heal,'if(!server.medicine?.severe(client.character)) '+heal);
    for(const [stat,rate,n] of [['HUNGER','hungerDrain',2],['HYDRATION','hydrationDrain',4],['ENDURANCE','energyDrain',2],['COMFORT','comfortDrain',3]]){
      const drain='client.character._resources[enums_1.ResourceIds.'+stat+'] -= ';
      src=once(src,drain+n+';',drain+'(server.survivalRules?.'+rate+' ?? '+n+');');
    }
    return require('./vitals.cjs').character(src,once);
  });
  const seen=new Set();
  const hook=registerHooks({load(url,context,next){
    if(!files.has(url))return next(url,context);
    seen.add(url);
    return {format:'commonjs',source:files.get(url),shortCircuit:true};
  }});
  try{
    require('./definitions.cjs').install();
    const lib=require(path.join(runtime,'h1z1-server.js'));
    assert.equal(typeof lib.ZoneServer2016,'function');
    require(path.join(runtime,'out','servers','ZoneServer2016','jsms','screamer.jsm.js'));
    assert.equal(seen.size,files.size,'Server compatibility modules did not load');
    require('./ground.cjs').installNavigation(require(path.join(runtime,'out/utils/recast.js')).NavManager);
    loaded=lib;return lib;
  }finally{hook.deregister();}
}
module.exports={library};
