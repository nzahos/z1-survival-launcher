'use strict';
// A scoped overlay for the 0.50.0 zone gateway. Keep the stock worker,
// authentication, reliable channel, packet formats, budgets and timeouts.
// The files in Server/Runtime are read-only. See Research/PERFORMANCE.md.
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {registerHooks}=require('node:module');
const {pathToFileURL}=require('node:url');
const {runtime,hash}=require('./world.cjs');
const home=path.join(runtime,'out','servers');
const worker='GatewayServer/gatewayserver.worker.js';
const pinned={
  [worker]:'56fbc285432834dec74593ef883da9f40b4654955640ca164fbd7f2d74cd17d9',
  'SoeServer/soeserver.js':'7e74addf2d684b53300fad5ba89f2dbf6e079f5eb1527a1151562644ce6d8b14',
  'SoeServer/soeinputstream.js':'1d6972181c143e01588f52b8d6bff7ad0631803d354b42631ab638d64086205b',
  'SoeServer/soeoutputstream.js':'905a23ec949fc43b39b8f35091c7426845d02454c127de8ed98171913ba8da18'
};
function change(src,before,after){
  const at=src.indexOf(before);
  assert(at>=0&&at===src.lastIndexOf(before),'Review the zone transport version.');
  return src.slice(0,at)+after+src.slice(at+before.length);
}
function checked(file){
  const target=path.join(home,file);
  assert.equal(hash(target),pinned[file],'Unsupported gateway module '+file);
  return target;
}
// postMessage clones the entire underlying buffer, even when passed a
// 20-byte slice. Never transfer/detach a pooled buffer or a shared broadcast.
const body='data.byteLength===data.buffer.byteLength?data:new Uint8Array(data)';
function patches(edit){
  for(const file of Object.keys(pinned))checked(file);
  edit('../GatewayServer/gatewayserver.threaded.js','f7c9e828ccd477d330454dff2aee8c1f2b30d5ee7f0a7a987b04e166c803d151',src=>{
    src=change(src,'node_path_1.default.join(__dirname, "gatewayserver.worker.js")',JSON.stringify(__filename));
    return change(src,'soeClientId,\n            data,\n            channel','soeClientId, data:'+body+', channel');
  });
}
// Measure only the initial, large reliable tables sent after a private
// Internet guest is accepted. Use acknowledged throughput instead of asking
// the host to know their uplink speed. Ordinary gameplay and retries stay
// on the default path. The limit can only reduce the server's real window.
function preloadBudget(menuRate){
  let started,firstAck,startSample,rate,at,previous,credit=0;
  return function budget(room,queued,ack,now){
    if(started===undefined){
      if(queued<768)return room;
      started=at=now;previous=ack;credit=40;
    }
    if(now-started>=25000||queued<16)return room;
    if(!rate&&previous!==ack){
      // Exclude the first round trip. Only count cumulative ACKs which
      // SOE has already accepted, including at the sequence wrap.
      previous=ack;
      if(startSample===undefined){startSample=now;firstAck=ack;}
      const span=now-startSample,packets=(ack-firstAck)&65535;
      if(span>=600&&(packets>=480||span>=1800)){
        rate=Math.min(8,Math.max(.35,.92*packets/span));
        // The gateway already measured acknowledged 512-byte packets per
        // millisecond. Keep roughly 40% of that space free for active play
        // when several players request large recipe tables together.
        if(menuRate)Atomics.store(menuRate,0,Math.max(325,Math.round(300*rate)));
        credit=0;
      }
    }
    // Spread the initial sample across several writes. Never turn a
    // skipped tick into a large catch-up burst.
    const current=rate??4.5;
    credit=Math.min(current*21,credit+current*Math.max(0,now-at));
    at=now;
    const count=Math.min(room,Math.floor(credit));
    credit-=count;
    return count;
  };
}
function output(src){
  // The sequence after 65535 is zero. Count packets already in flight in
  // the same sequence space, including when a cumulative ACK frees one slot.
  src=change(src,'const difference = this._last_available_reliable_sequence.get() - this.lastAck.get();',
    'const difference = (this._last_available_reliable_sequence.get() - this.lastAck.get()) & 65535;');
  src=change(src,'const sequenceAreEqual = this.lastAck.get() === this._reliable_sequence.get();',
    'const sequenceAreEqual = this._last_available_reliable_sequence.get() === this._reliable_sequence.get();');
  src=change(src,'const targetSequence = utils_1.wrappedUint16.wrap(first_LA_sequence + this.maxSequenceAvailable);',
    `let available = this.maxSequenceAvailable - ((first_LA_sequence - this.lastAck.get()) & 65535);
        if (available > 0 && this.preloadBudget) {
            const queued = (this._reliable_sequence.get() - first_LA_sequence) & 65535;
            available=this.preloadBudget(available,queued,this.lastAck.get(),performance.now());
        }
        if (available <= 0) return data;
        const targetSequence = utils_1.wrappedUint16.wrap(first_LA_sequence + available);`);
  // One flush per event-loop turn lets the existing MultiPacket writer
  // combine adjacent sends in order, with no additional timer or sleep.
  return change(src,`queueMicrotask(() => {
                this.emit(SOEOutputChannels.Reliable);
                this.hasPendingEmit = false;`,
    `this.hasPendingEmit = true;
            setImmediate(() => {
                this.hasPendingEmit = false;
                this.emit(SOEOutputChannels.Reliable);`);
}
function input(src){
  // Limit the forward ordering window and reject old duplicates across zero.
  src=change(src,'if (sequence >= this._nextSequence.get()) {',
    `const head = this._lastAck.get();
        if (head >= 0 && ((head - sequence) & constants_1.MAX_SEQUENCE) < MAX_BUFFERED_PACKETS)
            this.repeatAck = true;
        if (((sequence - this._nextSequence.get()) & constants_1.MAX_SEQUENCE) < MAX_BUFFERED_PACKETS) {`);
  src=change(src,'if (sequence > this._nextSequence.get()) {','if (sequence !== this._nextSequence.get()) {');
  return change(src,'(firstPacketSequence + i) % constants_1.MAX_SEQUENCE',
    '(firstPacketSequence + i) & constants_1.MAX_SEQUENCE');
}
function server(src){
  // A queued setImmediate can still run after closeTimers(). Retire the
  // actual clients before closing either socket, just like a disconnect.
  src=change(src,`// delete all _clients
        for (const client of this._clients.values()) {
            client.closeTimers();
        }`,`for (const client of this._clients.values()) this.deleteClient(client);`);
  // The private gateway authenticates each remote player then proxies
  // packets over its own loopback socket. Account for each admitted relay
  // separately so one group cannot exhaust another player's packet budget.
  // Keep the upstream thresholds and the shared pre-login admission budget.
  src=change(src,`if (!this._checkIpRateLimit(remote.address))
                return;
            const clientId = soeclient_1.default.getClientId(remote);
            debug(data.length + " bytes from ", clientId);
            let client = this._clients.get(clientId);`,
    `const clientId = soeclient_1.default.getClientId(remote);
            let client = this._clients.get(clientId);
            const budget = remote.address === "127.0.0.1" && client?.pairedRelay === true && !client.isDeleted
                ? clientId : remote.address;
            if (!this._checkIpRateLimit(budget)) return;
            debug(data.length + " bytes from ", clientId);`);
  // A duplicate of recently committed input may be the client's only
  // indication that the final ACK was lost. Coalesce replies and never
  // re-apply the action or advance the receive window on a duplicate.
  src=change(src,'if (client.lastAckSend.get() != lastAck) {',
    `const repeated = client.lastAckSend.get() === lastAck;
        if (!repeated || (client.inputStream.repeatAck && Date.now() >= (client.repeatAfter || 0))) {
            client.inputStream.repeatAck = false;
            if (repeated) client.repeatAfter = Date.now() + this._waitTimeMs;`);
  // Removing a packet shortened the array being counted. Half the burst
  // stayed queued until an unrelated ACK, send or the 24 ms service timer.
  src=change(src,`for (let index = 0; index < client.delayedLogicalPackets.length; index++) {
                const packet = client.delayedLogicalPackets.shift();`,
    `const ready = client.delayedLogicalPackets;
            client.delayedLogicalPackets = [];
            for (const packet of ready) {`);
  // Retire the old timestamp BEFORE queuing or directly sending a retry.
  // Removing it after a full-size send also removed the new retry timer.
  src=change(src,'client.unAckData.delete(resend.sequence);','');
  const loop='for (const resend of resends) {';
  src=change(src,loop,loop+'\n            client.unAckData.delete(resend.sequence);');
  // Only consider reported gaps in the sent window. Visit each missing
  // position once and keep the original retry budget, including near wrap.
  const from=src.indexOf('// check for possible accerated resends');
  const to=src.indexOf('client.outputStream.outOfOrder.clear();',from);
  assert(from>0&&to>from);
  return change(src,src.slice(from,to),`const out = client.outputStream;
        const head = out.lastAck.get();
        const inFlight = (out._last_available_reliable_sequence.get() - head) & 65535;
        let far = 0;
        for (const seq of out.outOfOrder) {
            const d = (seq - head) & 65535;
            if (d <= inFlight && d > far) far = d;
        }
        for (let d = 1; d < far; d++) {
            const seq = (head + d) & 65535;
            if (out.outOfOrder.has(seq) || resendedSequences.has(seq) || !client.unAckData.has(seq)) continue;
            const cache = out.getDataCache(seq);
            if (!cache || cache.resendCounter >= this._maxResentTries) continue;
            if (cache.resendCounter && currentTime - client.unAckData.get(seq) < this._waitTimeMs) continue;
            const pkt = this.createLogicalPacket(cache.fragment ? h1emu_core_1.SoeOpcode.DataFragment : h1emu_core_1.SoeOpcode.Data,
                {sequence:seq, data:cache.data});
            if (pkt) {
                cache.resendCounter++;
                client.stats.packetResend++;
                resends.push(pkt);
            }
        }
        `);
}
// The TLS guest link terminates on loopback, so the gateway assumes the
// real guest is on this PC. Restore the upstream remote send window only
// after the zone has accepted a paired guest. It is a local worker message
// on the ordered output port, never a client-supplied field or a timer.
function gateway(src){
  src=change(src,'{ sessionId, data, channel }','{ sessionId, data:'+body+', channel }');
  const handler='appDataChannel.on("message", (msg) => {';
  return change(src,handler,handler+`
    if (msg.privateGuest === true) {
        const client = gatewayServer._soeServer.getSoeClient(msg.soeClientId);
        if (client && client.address === "127.0.0.1" && !client.isDeleted) client.pairedRelay = true;
        if (client?.outputStream.maxSequenceAvailable === 100) {
            client.outputStream.maxSequenceAvailable = 300;
            if(msg.sharedUpload){
                const pace=(${preloadBudget})(msg.menuRate);
                let wake;
                client.outputStream.preloadBudget=(room,queued,ack,now)=>{
                    const count=pace(room,queued,ack,now);
                    if(count<room&&queued>count&&!wake){
                        wake=setTimeout(()=>{
                            wake=null;
                            if(!client.isDeleted&&client.outputStream.isReliableAvailable())
                                gatewayServer._soeServer.sendingProcess(client);
                        },10);
                        wake.unref();
                    }
                    return count;
                };
            }
        }
        return;
    }`);
}
const transforms={
  [worker]:gateway,
  'SoeServer/soeoutputstream.js':output,
  'SoeServer/soeinputstream.js':input,
  'SoeServer/soeserver.js':server
};
function loadWorker(test=false){
  const files=new Map();
  for(const file of Object.keys(pinned)){
    if(test&&file===worker)continue;
    const target=checked(file);
    assert(!require.cache[target],'Gateway transport already loaded.');
    files.set(pathToFileURL(target).href,transforms[file](fs.readFileSync(target,'utf8').replaceAll('\r\n','\n')));
  }
  const seen=new Set();
  const hook=registerHooks({load(url,ctx,next){
    const source=files.get(url);
    if(!source)return next(url,ctx);
    seen.add(url);
    return {format:'commonjs',source,shortCircuit:true};
  }});
  try{
    const result=require(path.join(home,test?'SoeServer/soeserver.js':worker));
    assert.equal(seen.size,files.size,'Gateway overlay incomplete.');
    return result;
  }finally{hook.deregister();}
}
if(require.main===module){
  assert(!require('node:worker_threads').isMainThread);
  loadWorker();
}
module.exports={patches,loadWorker,preloadBudget};
