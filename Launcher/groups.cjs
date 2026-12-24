'use strict';
// Session groups for the private, file-backed zone. Only living connections
// belong to a party. Shelf permissions and ownership stay in normal base data.
const {randomInt}=require('node:crypto');
function install(z) {
  if(!z._soloMode)throw Error('Expected a file-backed group manager');
  const g=z.groupManager;
  const pending=new Map(),slots=new WeakMap();
  const id=c=>c?.character.characterId,online=who=>z.getClientByCharId(who);
  const current=c=>c&&online(id(c))===c&&c.character.isReady&&!c.isLoading;
  const named=name=>Object.values(z._clients).find(v=>v.character.name?.replaceAll(' ','_').toLowerCase()===String(name).replaceAll(' ','_').toLowerCase());
  const groupOf=who=>Object.values(g.soloGroups).find(t=>t.members.includes(who));
  const role=(group,who)=>group.leader===who?2:1;
  const identity=c=>({characterFirstName:c.character.name,characterName:c.character.name,unknownQword1:id(c)});
  function roster(group){
    let map=slots.get(group);
    if(!map){map=new Map();slots.set(group,map);}
    for(const key of map.keys())if(!group.members.includes(key))map.delete(key);
    const used=new Set(map.values()),out=[];
    for(const who of new Set(group.members)){
      const c=online(who);if(!c||c.character.groupId!==group.groupId)continue;
      if(!map.has(who)){
        let n=1;while(used.has(n))n++;used.add(n);map.set(who,n);
      }
      const char=c.character;
      out.push({characterId:who,inviteData:{characterId:who,identity:identity(c),memberRole:role(group,who)},
        unknownByte1:char.isAlive?0:-1,zoneId:5,position:[...char.state.position].slice(0,3),
        rotation:[...char.state.rotation],unknownQword2:who,memberId:map.get(who)});
    }
    return out;
  }
  function broadcast(group){
    const leader=online(group.leader);
    if(!leader)return;
    g.groupSync[group.groupId]=Date.now();
    const members=roster(group);
    const packet={groupId:group.groupId,groupHeader:{groupId:group.groupId,ownerCharacterId:group.leader},
      groupName:leader.character.name,members};
    for(const row of members)z.sendData(online(row.characterId),'Group.Roster',packet);
  }
  const refresh=members=>g.reevalShelterVisibilityForMembers(z,members);
  g.getGroupId=async(_s,c)=>groupOf(id(c))?.groupId??null;
  g.getGroupMembers=async(group)=>roster(group);
  g.syncGroup=async(_s,num,force=false)=>{
    const group=g.soloGroups[num];
    if(group&&(force||Date.now()-(g.groupSync[num]||0)>=1500))broadcast(group);
  };
  function forget(who){pending.delete(who);delete g.pendingInvites[who];}
  function cancelBy(source){for(const [key,v] of pending)if(v.source===source)forget(key);}
  function validParty(source,target){
    if(!current(source)||!current(target)||source===target||!g.enabled||z.isBattleRoyale())return false;
    const group=groupOf(id(source));
    if(groupOf(id(target)))return false;
    if(group&&(group.leader!==id(source)||group.members.length>=g.playerLimit))return false;
    return g.playerLimit>=2;
  }
  g.sendGroupInvite=async(_s,source,target)=>{
    if(!validParty(source,target)){if(source)z.sendAlert(source,'Cannot invite that survivor. Check group membership and capacity.');return;}
    const now=Date.now(),key=id(target);
    if(pending.get(key)?.expires>now){z.sendAlert(source,'This survivor already has a pending invite.');return;}
    pending.set(key,{source,expires:now+60000});
    g.pendingInvites[key]=source.character.groupId;
    const card=c=>({characterId:id(c),identity:identity(c),memberRole:1});
    z.sendData(target,'Group.Invite',{inviteType:1,unknownDword2:5,unknownDword3:5,
      inviteData:{groupId:id(source),hasRaidError:0,sourceCharacter:card(source),targetCharacter:card(target)}});
  };
  g.handleGroupJoin=async(_s,source,target,accept)=>{
    const key=id(target),invite=pending.get(key);
    if(!invite||invite.source!==source)return;
    forget(key);
    if(invite.expires<=Date.now()||!validParty(source,target)){z.sendAlert(target,'The group invite expired.');return;}
    if(!accept){z.sendAlert(source,target.character.name+' declined your invite.');return;}
    // Commit the entire membership change before any observer can issue
    // another join. Two acceptances can arrive on the same UDP tick.
    let group=groupOf(id(source));
    if(!group){
      let num;do{num=randomInt(1,0xffffffff);}while(g.soloGroups[num]);
      group=g.soloGroups[num]={groupId:num,leader:id(source),members:[id(source)]};
      source.character.groupId=num;
    }
    cancelBy(target);
    target.character.groupId=group.groupId;
    group.members.push(key);
    refresh(group.members);broadcast(group);
    for(const who of group.members)if(online(who))z.sendAlert(online(who),who===key?'Group joined.':target.character.name+' joined your group.');
  };
  function detach(who,num,departing){
    const c=online(who);if(!c||c.character.groupId!==num)return;
    c.character.groupId=0;
    cancelBy(c);forget(who);
    if(!departing)z.sendData(c,'Group.RemoveGroup',{unknownDword1:num,groupId:num});
  }
  function dissolve(group,departing){
    const num=group.groupId;
    delete g.soloGroups[num];delete g.groupSync[num];
    for(const who of group.members)detach(who,num,who===departing);
    refresh(group.members);
  }
  function elect(group,who){
    if(!group.members.includes(who)||!online(who))return;
    cancelBy(online(group.leader));group.leader=who;
    for(const member of group.members)if(online(member))z.sendData(online(member),'Group.SetGroupOwner',{characterId:who,groupId:group.groupId});
    broadcast(group);
  }
  function remove(who,num,departing=false){
    const group=g.soloGroups[num];
    if(!group?.members.includes(who))return;
    if(group.members.length<=2)return dissolve(group,departing?who:undefined);
    const before=[...group.members];
    group.members=group.members.filter(x=>x!==who);
    detach(who,num,departing);refresh(before);
    if(group.leader===who)elect(group,group.members.find(m=>online(m)));
    else broadcast(group);
  }
  g.removeGroupMember=async(_s,who,num)=>{remove(who,num);};
  g.disbandGroup=async(_s,num)=>{if(g.soloGroups[num])dissolve(g.soloGroups[num]);};
  g.handleGroupDisband=(_s,c,group)=>{if(group?.leader===id(c))dissolve(group);};
  g.handleGroupLeader=(_s,c,group,name)=>{
    const target=named(name);
    if(!target||group?.leader!==id(c)||!group.members.includes(id(target)))return z.sendAlert(c,'Choose a member of your own group.');
    elect(group,id(target));
  };
  const command=g.handleGroupCommand.bind(g);
  g.handleGroupCommand=async(s,c,args)=>{
    if(args[0]==='invite'){
      const t=args[1]&&named(args[1]);
      if(!t)return z.sendAlert(c,'Use /group invite followed by the survivor name.');
      return g.sendGroupInvite(s,c,t);
    }
    return command(s,c,args);
  };
  z.hookManager.hook('OnPlayerDisconnected',c=>{
    if(!c)return;
    forget(id(c));cancelBy(c);remove(id(c),c.character.groupId,true);
  });
}
module.exports={install};
