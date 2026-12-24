'use strict';
// Read only the plain Steam content manifest and compare the installed files.
// No Steam account files, token handling, or external packages.
const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict');
const {createHash} = require('node:crypto'), {crc32} = require('node:zlib');
const root = path.resolve(__dirname, '..');
const gid = '8395659676467739522';
const manifest = path.join(root, 'Client', '295111_' + gid + '.manifest');
function fields(b) {
  let i = 0;
  const varint = () => {
    let v=0n;
    for(let k=0n;k<70n;k+=7n) {
      if(i>=b.length) throw Error('Incomplete manifest field');
      const c=b[i++]; v |= BigInt(c&127)<<k;
      if(c<128) return v;
    }
    throw Error('Invalid manifest field');
  };
  const out = {};
  while(i<b.length) {
    const key=Number(varint()), type=key&7;
    let val;
    if(!type) val=varint();
    else {
      const n=type===2 ? Number(varint()) : type===5 ? 4 : type===1 ? 8 : -1;
      if(n<0||n>b.length-i) throw Error('Bad wire type or length');
      val=b.subarray(i,i+n);i+=n;
    }
    (out[key>>3]??=[]).push(val);
  }
  return out;
}
function readManifest() {
  const b=fs.readFileSync(manifest);
  let i=0;
  function block(magic) {
    assert.equal(b.readUInt32LE(i),magic);const n=b.readUInt32LE(i+4);i+=8;
    assert(i+n<=b.length);const val=b.subarray(i,i+n);i+=n;return val;
  }
  const payload=block(0x71f617d0), meta=fields(block(0x1f4812be));
  assert.equal(String(meta[1][0]),'295111');assert.equal(String(meta[2][0]),gid);
  assert.equal(Number(meta[4]?.[0]??0n),0,'Only plaintext file names are supported');
  const created=new Date(1000*Number(meta[3][0])).toISOString();
  assert.equal(created,'2016-12-22T18:54:57.000Z');
  const disk=Number(meta[5][0]), compressed=Number(meta[6][0]);
  const rows=fields(payload)[1].map(f=>{
    const x=fields(f);
    const file=x[1][0].toString().replace(/\\/g,'/');
    if(!file || file.includes(':') || file.split('/').some(s=>!s||s==='.'||s==='..') || x[7]?.[0]?.length) throw Error('Unexpected depot path');
    return {file,size:Number(x[2]?.[0]||0),dir:!!(Number(x[3]?.[0]||0)&64),sha1:x[5]?.[0]?.toString('hex')};
  });
  assert.equal(new Set(rows.map(r=>r.file.toLowerCase())).size,rows.length);
  assert.equal(rows.reduce((t,r)=>t+r.size,0),disk);
  return {created,gid,disk,compressed,rows};
}
function validateExe(dir) {
  const exe=fs.readFileSync(path.join(dir,'H1Z1.exe'));
  const sha256=createHash('sha256').update(exe).digest('hex');
  assert.equal(sha256,'8d49bd11fa04b06da4b0c9b51977d3888704d1683affe83d9e404660ccb1414e','Wrong H1Z1.exe');
  const crc=crc32(exe).toString(16);
  assert.equal(crc,'bc5b3ab6');
  return {sha256,crc32:crc,peTime:new Date(1000*exe.readUInt32LE(exe.readUInt32LE(60)+8)).toISOString()};
}
async function verify(dir, allowConfig=false) {
  const {rows,...summary}=readManifest();
  const report={...summary,files:0,dirs:0,bytes:0,exe:validateExe(dir),sha256:{},exceptions:[]};
  for(const row of rows) {
    const file=path.join(dir,row.file), stat=fs.lstatSync(file);
    assert(!stat.isSymbolicLink(),row.file);
    if(row.dir){assert(stat.isDirectory(),row.file);report.dirs++;continue;}
    assert(stat.isFile(),row.file);
    if(allowConfig && row.file.toLowerCase()==='clientconfig.ini') {report.exceptions.push(row.file);continue;}
    assert.equal(stat.size,row.size,row.file);
    const sha=createHash('sha1'), sha256=createHash('sha256');
    for await (const b of fs.createReadStream(file,{highWaterMark:1024*1024})) {sha.update(b);sha256.update(b);}
    const digest=sha.digest('hex');
    if(row.size || row.sha1?.length) assert.equal(digest,row.sha1,row.file);
    report.sha256[row.file]=sha256.digest('hex');
    report.files++;report.bytes+=row.size;
  }
  return report;
}
module.exports={readManifest,verify,validateExe};
if(require.main===module) (async()=>{
  const paths=process.argv.slice(2);
  if(!paths.length) {const {rows,...meta}=readManifest();console.log(meta,rows.length,rows.slice(0,2));return;}
  for (const name of paths) {
    if(!['Original','Working','Configured'].includes(name))throw Error('Expected Original, Working or Configured');
    const report=await verify(path.join(root,'Client',name==='Configured'?'Working':name),name==='Configured');
    const {sha256,...summary}=report;
    fs.writeFileSync(path.join(root,'Logs','verified-'+name+'.json'),JSON.stringify(report,null,2)+'\n');
    console.log(name,summary);
  }
})().catch(e=>{console.error(e);process.exitCode=1;});
