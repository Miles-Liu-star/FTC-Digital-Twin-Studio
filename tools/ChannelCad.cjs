// node tools/ChannelCad.cjs Channel_Drivetrain.STEP scratch [occt-import-js.js]
const fs=require('node:fs'), path=require('node:path'), crypto=require('node:crypto');
const [src,out,occt='.build/cad/package/dist/occt-import-js.js']=process.argv.slice(2);
fs.mkdirSync(out,{recursive:true});
require(path.resolve(occt))().then(reader=>{
  const start=performance.now(), data=fs.readFileSync(src);
  const {success,root,meshes}=reader.ReadStepFile(data,{linearUnit:'millimeter',
    linearDeflectionType:'absolute_value',linearDeflection:0.14,angularDeflection:0.55});
  if(!success) throw Error(src);
  const binary=[];
  const parts=meshes.map(m=>{
    const p=new Float32Array(m.attributes.position.array), i=new Uint32Array(m.index.array);
    binary.push(Buffer.from(p.buffer),Buffer.from(i.buffer));
    return {name:m.name,n:p.length/3,t:i.length/3};
  });
  fs.writeFileSync(path.join(out,'channel.bin'),Buffer.concat(binary));
  const info={file:path.basename(src),sha256:crypto.createHash('sha256').update(data).digest('hex'),root,parts};
  fs.writeFileSync(path.join(out,'channel.json'),JSON.stringify(info));
  console.log(src,parts.length,parts.reduce((s,p)=>s+p.t,0),performance.now()-start,process.memoryUsage().rss);
});
