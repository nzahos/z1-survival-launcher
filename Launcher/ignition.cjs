'use strict';
// The client exposes the non-removable ignition action in the vehicle's
// loadout. Treat the seven-second interaction as belonging to the driver
// who started it and to that particular vehicle.
function install(z,local){
  const {Items:I,VehicleIds:V,ResourceIds:R}=local('models/enums');
  const road=new Set([V.OFFROADER,V.PICKUP,V.POLICECAR,V.ATV]),pending=new WeakMap();
  const timer=z.utilizeHudTimer.bind(z);
  function seated(car,c){
    return !!(c&&z._clients[c.sessionId]===c&&c.character.isAlive&&!c.character.isRespawning&&
      c.vehicle.mountedVehicle===car.characterId&&car.getDriver(z)===c.character&&
      z._vehicles[car.characterId]===car&&!car.isDestroyed&&car._resources[R.CONDITION]>0);
  }
  // Horn and turbo are held controls. A driver can leave before the
  // release packet arrives. Stop audible controls and boost, but leave
  // battery-powered lights alone.
  function release(car){
    if(car.getHornState())car.setHornState(z,false);
    if(car.getSirenState())car.setSirenState(z,false);
    if(car.getTurboState())car.setTurboState(z,undefined,false);
  }
  function cancel(c){
    const job=pending.get(c);
    if(!job)return;
    pending.delete(c);
    if(job.timer&&job.timer===c.hudTimer){
      clearTimeout(c.hudTimer);c.hudTimer=null;
      z.startTimer(c,0,0);
    }
    job.car.removeHotwireEffect(z);
  }
  function canStart(car,c,alert){
    if(!seated(car,c)||car.engineOn)return false;
    if(!car.hasRequiredEngineParts()){
      if(alert)car.sendNoPartsAlert(z,c);
      return false;
    }
    if(!car.hasFuel()){
      if(alert)car.sendNoFuelAlert(z,c);
      return false;
    }
    return true;
  }
  const owner=car=>z.getClientByCharId(car.getDriver(z)?.characterId||'');
  function allow(car){
    if(!road.has(car.vehicleId))return true;
    const c=owner(car);
    if(!canStart(car,c,false))return false;
    cancel(c);
    return true;
  }
  function request(car,c,item){
    if(!road.has(car.vehicleId)||!item||item!==car.getLoadoutItemById(I.VEHICLE_HOTWIRE)||
      !canStart(car,c,true))return false;
    if(car.hasVehicleKey(z)){car.startEngine(z);return false;}
    return !pending.has(c);
  }
  function begin(car,c,label){
    const job={car};
    pending.set(c,job);
    timer(c,label,7000,0,()=>{
      if(pending.get(c)!==job)return;
      pending.delete(c);
      car.removeHotwireEffect(z);
      if(job.timer===c.hudTimer&&canStart(car,c,true))car.startEngine(z);
    });
    job.timer=c.hudTimer;
  }
  z.utilizeHudTimer=(c,...args)=>{cancel(c);return timer(c,...args);};
  for(const event of ['OnPlayerDisconnected','OnPlayerDied'])z.hookManager.hook(event,c=>{
    if(!c)return;
    cancel(c);
    const car=z._vehicles[c.vehicle?.mountedVehicle??''];
    if(car&&road.has(car.vehicleId)&&car.getDriver(z)===c.character)release(car);
  });
  for(const action of ['mountVehicle','dismountVehicle','changeSeat']){
    const move=z[action].bind(z);
    z[action]=(c,...args)=>{
      const before=z._vehicles[c.vehicle.mountedVehicle??''],wasDriver=before?.getDriver(z)===c.character;
      const result=move(c,...args);
      if(wasDriver&&road.has(before.vehicleId)&&before.getDriver(z)!==c.character){
        cancel(c);release(before);
        if(before.engineOn)before.stopEngine(z);
      }
      const car=z._vehicles[c.vehicle.mountedVehicle??''];
      if(car&&road.has(car.vehicleId)&&!car.engineOn&&car.hasRequiredComponents(z)&&seated(car,owner(car)))
        car.startEngine(z);
      return result;
    };
  }
  // The upstream uninit and motor handlers also accept passengers.
  // Process only a current driver's controls for the mounted vehicle.
  const manager=z.abilitiesManager;
  const uninit=manager.processAbilityUninit.bind(manager);
  manager.processAbilityUninit=(server,c,car,data)=>{
    if(car&&seated(car,c))return uninit(server,c,car,data);
  };
  const {VehicleEffects:VE}=local('models/enums');
  const boost=new Set([VE.TURBO_OFFROADER,VE.TURBO_PICKUP_TRUCK,VE.TURBO_POLICE_CAR,VE.TURBO_ATV]);
  for(const add of [true,false]){
    const name=add?'processAddEffectPacket':'processRemoveEffectPacket',handle=manager[name].bind(manager);
    manager[name]=(server,c,data)=>{
      const effect=add?data?.effectData:data?.abilityEffectData;
      if(!effect)return;
      const id=effect.abilityEffectId1;
      if(boost.has(id)||id===VE.MOTOR_RUN_OFFROADER_1){
        const car=z._vehicles[c.vehicle.mountedVehicle??''];
        if(!car||!seated(car,c)||(!add&&data.targetCharacterId!==car.characterId))return;
        if(boost.has(id)){
          if(car.getTurboState()===add)return;
          if(add&&(!car.engineOn||!car.getLoadoutItemById(car.getTurboItemId())))return;
          if(!add&&!data.targetCharacterData?.characterId)return;
        }else if(!add&&!car.engineOn)return;
      }
      return handle(server,c,data);
    };
  }
  z.ignition={request,begin,allow};
}
function patches(edit,once){
  edit('entities/vehicle.js','d560a7ea4faf75e4d74dcd4433900b3af18c667055aab0b4f9048f9fa332c2c0',src=>{
    src=once(src,'startEngine(server) {','startEngine(server) { if(server.ignition&&!server.ignition.allow(this)) return;');
    // Repeated enable used to toggle an effect off. Repeated disable
    // spliced index -1 and removed an unrelated tag.
    for(const control of ['Headlight','Horn','Siren','Turbo']){
      const setter='set'+control+'State(server, '+(control==='Turbo'?'client, state':'state, client')+') {';
      src=once(src,setter,setter+' if(this.get'+control+'State()===!!state) return;');
    }
    const stop='stopEngine(server) {',recheck='checkEngineRequirements(server, runEngine = true) {';
    src=once(src,stop,stop+' if(this.getTurboState()) this.setTurboState(server,undefined,false);');
    src=once(src,recheck,recheck+' if(this.getTurboState()&&(!this.hasTurbo()||!this.hasBattery())) this.setTurboState(server,undefined,false);');
    // The normal three-second engine update can miss a short siren.
    // Give activation the same radius and agitation as a sustained one.
    const siren='this.effectTags.push(sirenEffect);';
    src=once(src,siren,siren+' server.pushSound({position:this.state.position,radius:200,agitation:20});');
    // A motor effect or a parts recheck must not trigger the inventory action.
    src=once(src,'if (!this.hasVehicleKey(server)) {','if (!server.ignition && !this.hasVehicleKey(server)) {');
    src=once(src,'hotwire(server) {','hotwire(server,actor,item) { if(server.ignition&&!server.ignition.request(this,actor,item)) return;');
    const action='server.utilizeHudTimer(client, enums_1.StringIds.HOTWIRE, 7000, 0, () => {';
    return once(src,action,'if(server.ignition) return server.ignition.begin(this,client,enums_1.StringIds.HOTWIRE);\n        '+action);
  });
}
module.exports={install,patches};
