'use strict';
const path=require('node:path'),assert=require('node:assert/strict'),{once}=require('node:events');
const {runtime}=require('./world.cjs');
const {SOEClient}=require(path.join(runtime,'out/clients/soeclient.js'));
const {LoginProtocol2016}=require(path.join(runtime,'out/protocols/loginprotocol2016.js'));

const {DEFAULT_CRYPTO_KEY}=require(path.join(runtime,'out/utils/constants.js'));
const clientKey=Buffer.from(DEFAULT_CRYPTO_KEY,'base64');
const proto=new LoginProtocol2016();
// The stock serializer advances offsets in UTF-16 code units even though
// LoginUdp_11 carries length-prefixed UTF-8. Use the pinned field schema
// with byte lengths only for the two server-list messages. Never change
// Buffer methods or the codec used by other game traffic.
const serverFields=proto.loginPackets.Packets[0x0f].schema;
function encodeServers(name,value){
  const list=name==='ServerListReply';
  assert(list||name==='ServerUpdate');
  const parts=[Buffer.from([list?0x0e:0x0f])];
  const put=n=>{const d=Buffer.alloc(4);d.writeUInt32LE(n);parts.push(d);};
  const rows=list?value.servers:[value];
  assert(Array.isArray(rows)&&rows.length<=66);
  if(list)put(rows.length);
  for(const row of rows)for(const field of serverFields){
    const v=row[field.name]??field.defaultValue;
    switch(field.type){
      case 'uint32':put(v);break;
      case 'boolean':parts.push(Buffer.from([v?1:0]));break;
      case 'string':{
        const bytes=Buffer.from(v,'utf8');
        assert(bytes.length<=4096,'Server label too long');
        put(bytes.length);parts.push(bytes);break;
      }
      default:throw Error('Unsupported server field');
    }
  }
  return Buffer.concat(parts);
}
function parseReply(data){
  const type=data[0];
  if(type!==0x0e&&type!==0x0f)return proto.parse(data);
  let at=1;
  const get=()=>{const v=data.readUInt32LE(at);at+=4;return v;};
  const list=type===0x0e,count=list?get():1;
  if(count>66)throw Error('Unexpected server count');
  const servers=[];
  for(let i=0;i<count;i++){
    const row={};
    for(const {name,type} of serverFields){
      switch(type){
        case 'uint32':row[name]=get();break;
        case 'boolean':row[name]=!!data.readUInt8(at++);break;
        case 'string':{
          const n=get();if(n>4096||n>data.length-at)throw Error('Invalid server field length');
          row[name]=data.toString('utf8',at,at+n);at+=n;break;
        }
        default:throw Error('Unsupported server field');
      }
    }
    servers.push(row);
  }
  if(at!==data.length)throw Error('Unexpected server data');
  return {type,name:list?'ServerListReply':'ServerUpdate',result:list?{servers}:servers[0]};
}
// The bundled sample client predates the queued Reliable event in 0.50.0.
// Consume its public stream API just as the server does, using negotiated
// stream parameters. This adapter is also used by the private loopback gateway.
function reliableStreams(conn) {
  const {Soeprotocol,append_crc_legacy}=require(path.join(runtime,'node_modules/h1emu-core'));
  const out=conn._outputStream,input=conn._inputStream,udp=conn._connection;
  out.removeAllListeners('Reliable');
  conn.once('connect',(_,session)=>{
    const wire=new Soeprotocol(Boolean(session.crc_length),session.crc_seed);
    const send=packet=>udp.send(session.crc_length?append_crc_legacy(packet,session.crc_seed):packet,conn._serverPort,'127.0.0.1');
    out.on('Reliable',()=>{
      for(const v of out.getAvailableReliableData())
        send(v.fragment?wire.pack_fragment_data_packet(v.data,v.sequence):wire.pack_data_packet(v.data,v.sequence));
    });
    input.on('error',err=>console.error('Transport error',err.message));
    udp.removeAllListeners('message');
    let last=-1;
    const ack=setInterval(()=>{
      const n=input._lastAck.get();
      if(n>=0&&last!==n){send(wire.pack_ack_packet(n));last=n;}
    },30);
    udp.once('close',()=>clearInterval(ack));
    function receive(p){
      switch(p.name){
        case 'MultiPacket':for(const sub of p.sub_packets)receive(sub);break;
        case 'Ack':out.ack(p.sequence,new Map());break;
        case 'Data':case 'DataFragment':
          input.write(Buffer.from(p.data),p.sequence,p.name==='DataFragment');
          break;
      }
    }
    udp.on('message',(data,from)=>{
      if(from.address!=='127.0.0.1'||from.port!==conn._serverPort)return;
      try{receive(JSON.parse(wire.parse(data)));}catch(e){console.warn('Dropped invalid local reply',e.message);}
    });
  });
}
function limit(p,label,ms=6500){
  let t;
  return Promise.race([p,new Promise((_,reject)=>{t=setTimeout(()=>reject(Error('Timeout waiting for '+label)),ms);})]).finally(()=>clearTimeout(t));
}
async function backend(port,ms=9000) {
  const conn=new SOEClient('LoginUdp_11','127.0.0.1',port,clientKey,0);
  reliableStreams(conn);
  function receive(name,packet) {
    let onData;
    const promise=new Promise((resolve,reject)=>{
      onData=(err,data)=>{
        if(err)return reject(Error('Protocol failure.'));
        try{
          const response=parseReply(Buffer.from(data));
          if(response?.name===name.replace('Request','Reply'))resolve(response.result);
        }catch(e){reject(e);}
      };
      conn.on('appdata',onData);
    });
    try{if(packet)conn.sendAppData(packet,true);}
    catch(e){conn.off('appdata',onData);throw e;}
    return limit(promise,name,ms).finally(()=>conn.off('appdata',onData));
  }
  function call(name,fields={}) {
    const packet=proto.pack(name,fields);
    assert(packet,'Missing request '+name);
    return receive(name,packet);
  }
  try{
  const linked=once(conn,'connect');conn.connect();await limit(linked,'login handshake');
  const login=await call('LoginRequest',{sessionId:JSON.stringify({sessionId:'0',gameVersion:2}),systemFingerPrint:'local'});
  assert.equal(login.status,1);
  const list=await call('ServerListRequest');
  const roster=await call('CharacterSelectInfoRequest');
  // A player may leave character selection open past the login server's
  // idle timeout. Keep this client-owned login session alive until it is
  // handed off or closed. Never create a second session on the same route.
  const {SoeOpcode}=require(path.join(runtime,'node_modules/h1emu-core'));
  const pulse=setInterval(()=>conn._sendPacket(SoeOpcode.Ping,{}),15000);
  pulse.unref();
  conn._connection.once('close',()=>clearInterval(pulse));
  let closed=false;
  return {call,roster,list,nextLogin:()=>receive('CharacterLoginReply'),stopPulse:()=>clearInterval(pulse),close:()=>{if(!closed){closed=true;clearInterval(pulse);conn.disconnect();}}};
  }catch(error){conn.disconnect();throw error;}
}

module.exports={reliableStreams,backend,limit,clientKey,encodeServers,parseReply};
