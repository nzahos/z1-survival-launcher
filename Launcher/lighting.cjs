'use strict';
// This is a one-player rendering comparison. The simulation, clock, rain
// effects and other survivors keep using the real server weather.
const path=require('node:path');
const {runtime}=require('./world.cjs');
function installLighting(zone) {
  const {Int64String}=require(path.join(runtime,'out/utils/utils.js'));
  const previews=new Map();
  const send=zone.sendData.bind(zone),broadcast=zone.sendDataToAll.bind(zone);
  function personal(client,packet,value) {
    if(!previews.has(client)||!client.isAdmin||client.permissionLevel<2)return value;
    if(packet==='GameTimeSync'&&previews.get(client)==='afternoon')
      return {...value,time:Int64String(15*3600),cycleSpeed:0};
    // December's forced winter packets and rain ramp must both clear.
    if(packet==='UpdateWeatherData')return {...value,globalPrecipitation:0,rainMinStrength:0,rainRampupTimeSeconds:0,
      temperature:80,skyClarity:0.05,
      cloudWeight0:0,cloudWeight1:0,cloudWeight2:0,cloudWeight3:0,cloudShadows:0,
      overcast:1,fogDensity:0.00001,fogGradient:0.00001,transitionTime:0};
    return value;
  }
  zone.sendData=(client,packet,value,...args)=>send(client,packet,personal(client,packet,value),...args);
  zone.sendDataToAll=(packet,value,...args)=>{
    if(!previews.size||!['UpdateWeatherData','GameTimeSync'].includes(packet))return broadcast(packet,value,...args);
    for(const c of Object.values(zone._clients))zone.sendData(c,packet,value,...args);
  };
  function set(client,mode){
    if(mode&&mode!=='normal') {
      if(!['clear','afternoon'].includes(mode))throw Error('Invalid lighting comparison.');
      if(!client.isAdmin||client.permissionLevel<2)throw Error('Admin mode required.');
      previews.set(client,mode);
    } else if(!previews.delete(client))return;
    zone.sendData(client,'UpdateWeatherData',zone.weatherManager.weather);
    zone.sendGameTimeSync(client);
  }
  zone.hookManager.hook('OnPlayerDisconnected',client=>{previews.delete(client);});
  zone.lightingPreview={set,enabled:client=>previews.has(client),personal};
}
module.exports={installLighting};
