'use strict';
const {root}=require('../Launcher/world.cjs');
const path=require('node:path'),assert=require('node:assert/strict');
// A single Local Server row in the 2016 UI has a single avatar slot.
// Only in the lab, show the first avatar not already in this zone.
// Leave the actual roster, normal login, character creation and game
// protocol untouched. Start the second client once the first is in Z1.
module.exports=function slots(login,zone,p) {
  assert(p.lab&&p.base===path.join(root,'State','Lab')&&zone._soloMode&&login._soloMode);
  const send=login.sendData.bind(login);
  login.sendData=function(client,name,payload,...rest){
    if(name==='CharacterSelectInfoReply'&&Array.isArray(payload?.characters)) {
      const free=payload.characters.filter(c=>!zone._characters[c.characterId]);
      payload={...payload,characters:free.slice(0,1)};
      console.log('Lab character slots available',free.length,'active',Object.keys(zone._characters).length);
    }
    return send(client,name,payload,...rest);
  };
};
