'use strict';
// Keep a vehicle and its mounted players in the same observer set. Only
// network state changes here. Seat choice, access and driving remain with
// the normal game, vehicle manager and ignition rules.
const path=require('node:path'),assert=require('node:assert/strict');
const {runtime}=require('./world.cjs');
function zone(src,once){
  const push='gridCell.objects.push(obj);';
  src=once(src,push,push+' this.motion?.track(obj,gridCell);');
  // Vehicles can cross a stationary client's view even when the client
  // never triggers a ten-metre world scan. Use the current spatial map.
  const scan=`const sp4 = tx?.startSpan("vehicleManager");
            this.vehicleManager(client);
            sp4?.end();`;
  src=once(src,scan,'');
  const players='const sp6 = tx?.startSpan("spawnCharacters");';
  src=once(src,players,scan+'\n        '+players);
  // A vehicle position is rounded to float32. Its passenger's decimal
  // position can land a fraction of a millimetre closer at the visibility
  // boundary. Neither the periodic nor the login path may send a rider
  // referencing a car the observer has yet to receive.
  const scanPc='this.sendData(client, "AddLightweightPc", characterObj.pGetLightweightPC(this, c));';
  src=once(src,scanPc,'if (this.motion?.waitingForCar(client,c)) continue; '+scanPc);
  const newPc='this.sendData(c, "AddLightweightPc", pcData);';
  src=once(src,newPc,'if (this.motion?.waitingForCar(c,client)) continue; '+newPc);
  const away=`if (entity.isManaged)
                this.dropManagedObject(client, entity);`;
  src=once(src,away,'this.motion?.leaving(client,entity);\n            '+away);
  const moving=`if (!packet.data.flags)
                return;
            const movingCharacter = this._characters[client.character.characterId];`;
  src=once(src,moving,moving+'\n            if (client.vehicle.mountedVehicle) this.motion?.seated(client,packet.data);');
  // A drop removes each element from the list. Iterate the original IDs
  // during logout, respawn or teleport to avoid skipping every other one.
  const drop='client.managedObjects?.forEach((characterId) => {';
  assert.equal(src.split(drop).length,3);
  src=src.replaceAll(drop,'client.managedObjects?.slice().forEach((characterId) => {');
  return once(src,'client.managedObjects.forEach((characterId) => {','client.managedObjects.slice().forEach((characterId) => {');
}
function handlers(src,once){
  // Do not alias mutable position vectors across the driver and riders.
  src=once(src,'passenger.state.position = positionUpdate.position;',
    'passenger.state.position = positionUpdate.position.slice();');
  const pos='vehicle.positionUpdate.position = fixedPosUpdate;';
  src=once(src,pos,pos+'\n            server.motion?.anchor(vehicle,positionUpdate.position);');
  // The original retained the previous tilt, yaw or RPM if the new value
  // equalled zero. Send the latest known fields to late observers too.
  const from=src.indexOf('if (positionUpdate.engineRPM)');
  const to=src.indexOf('\n    }\n    VehicleStateData(',from);
  assert(from>=0&&to>from&&to-from<1150);
  return once(src,src.slice(from,to),`const latest = vehicle.positionUpdate;
        for (const key of ['sequenceTime','orientation','frontTilt','sideTilt','engineRPM','horizontalSpeed','verticalSpeed','direction','angleChange']) {
            if (Number.isFinite(positionUpdate[key])) latest[key] = positionUpdate[key];
        }
        if (Number.isFinite(positionUpdate.engineRPM)) vehicle.engineRPM = positionUpdate.engineRPM;
        if (positionUpdate.rotation && positionUpdate.rotationRaw) {
            latest.rotation = positionUpdate.rotation;
            latest.rotationRaw = positionUpdate.rotationRaw;
        }
        const yaw = positionUpdate.orientation ?? positionUpdate.rotationRaw?.[0];
        if (Number.isFinite(yaw)) {
            vehicle.state.rotation = (0, utils_1.eul2quat)(new Float32Array([yaw,0,0,0]));
        }`);
}
// The original cell subscription tracks a static spawn. Actors can walk
// across both a viewer's radius and a map cell without that viewer moving.
// Run once per world tick for the entire zone. Keep normal visibility,
// equipment, loading and death rules in spawnEntityForClient.
function actors(z,local){
  const {Npc}=local('entities/npc');
  let table,homes;
  function track(obj,cell){if(homes&&obj instanceof Npc)homes.set(obj,cell);}
  function index(){
    table=z._gridLookup;homes=new WeakMap();
    for(const cell of z._grid)for(const obj of cell.objects)track(obj,cell);
  }
  function relocate(npc){
    const from=homes.get(npc),p=npc.state.position;
    if(!from)return;
    const x=p[0]-from.position[0],y=p[2]-from.position[2];
    if(x>=0&&x<from.width&&y>=0&&y<from.height)return;
    const to=z.getGridCellsInRadius(p,0)[0];
    if(!to||to===from)return;
    const i=from.objects.indexOf(npc);
    if(i<0)return;
    from.objects.splice(i,1);
    if(!to.objects.includes(npc))to.objects.push(npc);
    from.lastModified=to.lastModified=Date.now();
    homes.set(npc,to);
  }
  const rebuild=z._rebuildSpatialMaps;
  z._rebuildSpatialMaps=function(){
    rebuild.call(this);
    if(table!==z._gridLookup)index();
    // The private host has at most eight seats. Check those positions
    // directly instead of allocating a nearby-clients array per NPC.
    const viewers=[];
    for(const group of z._charSpatialMap.values())for(const c of group)viewers.push(c);
    for(const id in z._npcs){
      const npc=z._npcs[id];
      if(!npc.isAlive)continue;
      relocate(npc);
      if(!viewers.length)continue;
      const observers=z._entityObservers.get(id);
      for(const c of viewers){
        if(!z.filterOutOfDistance(npc,c.character.state.position)){
          if(!observers?.has(c))z.spawnEntityForClient(c,npc);
        }else if(observers?.has(c)){
          z.sendData(c,'Character.RemovePlayer',{characterId:id});
          c.spawnedEntities.delete(npc);
        }
      }
    }
  };
  index();
  return track;
}
function install(z,local){
  const {VehicleIds:V}=local('models/enums'),road=new Set([V.OFFROADER,V.PICKUP,V.POLICECAR,V.ATV]);
  const {readUnsignedIntWith2bitLengthValue:unsigned,readSignedIntWith2bitLengthValue:signed,packSignedIntWith2bitLengthValue:encode}=
    require(path.join(runtime,'out/packets/ClientProtocol/ClientProtocol_1080/shared.js'));
  const frames=new WeakMap();
  function anchor(car,point){
    if(road.has(car.vehicleId))frames.set(car,{location:car.state.position,point:point.slice()});
  }
  function seated(c,data){
    if(!data.position||!(data.flags&2)||!Buffer.isBuffer(data.raw))return;
    const car=z._vehicles[c.vehicle.mountedVehicle],entry=frames.get(car);
    if(!entry||entry.location!==car.state.position||car.getCharacterSeat(c.character.characterId)<0)return;
    // A rider can still send ordinary aim packets containing an older
    // world position. Relay aim, stance, timing and any unknown suffix as
    // received. Use the same seat coordinates as managed movement for
    // both the observer packet and subsequent zone processing.
    const {point}=entry,raw=data.raw;
    if(data.position[0]===point[0]&&data.position[1]===point[1]&&data.position[2]===point[2])return;
    const begin=7+((data.flags&1)?unsigned(raw,7).length:0);
    let end=begin;
    for(let i=0;i<3;i++)end+=signed(raw,end).length;
    data.position=point.slice();
    data.raw=Buffer.concat([raw.subarray(0,begin),encode(point[0]*100),encode(point[1]*100),
      encode(point[2]*100),raw.subarray(end)]);
  }
  function waitingForCar(viewer,owner){
    const id=owner.vehicle?.mountedVehicle;
    if(!id)return false;
    const car=z._vehicles[id];
    return !!car&&road.has(car.vehicleId)&&!viewer.spawnedEntities.has(car);
  }
  function leaving(viewer,car){
    if(!road.has(car.vehicleId))return;
    for(const id of car.getPassengerList()){
      const rider=z._characters[id];
      if(!rider||rider===viewer.character||!viewer.spawnedEntities.has(rider))continue;
      const owner=z.getClientByCharId(id);
      if(owner?.vehicle.mountedVehicle!==car.characterId)continue;
      z.sendData(viewer,'Character.RemovePlayer',{characterId:id});
      viewer.spawnedEntities.delete(rider);
    }
  }
  z.motion={anchor,seated,waitingForCar,leaving,track:actors(z,local)};
}
module.exports={zone,handlers,install};
