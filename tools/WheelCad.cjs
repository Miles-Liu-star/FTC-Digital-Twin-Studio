// node tools/WheelCad.cjs <source directory> <scratch directory> [OCCT module]
const fs=require('node:fs'), path=require('node:path'), crypto=require('node:crypto');
const [src,out,occt='.build/cad/package/dist/occt-import-js.js']=process.argv.slice(2);
fs.mkdirSync(out,{recursive:true});
require(path.resolve(occt))().then(reader=>{
  for(const variant of ['0000','0100']) for(const form of ['assembly','joined']){
    const file='3606-'+variant+'-0096 '+form+'.STEP';
    const data=fs.readFileSync(path.join(src,file));
    const {success,root,meshes}=reader.ReadStepFile(data,{linearUnit:'millimeter',
      linearDeflectionType:'absolute_value',linearDeflection:0.08,angularDeflection:0.42});
    if(!success) throw Error(file);
    const base=path.join(out,variant+form);
    const binary=[];
    const parts=meshes.map(m=>{
      const p=new Float32Array(m.attributes.position.array), i=new Uint32Array(m.index.array);
      binary.push(Buffer.from(p.buffer),Buffer.from(i.buffer));
      return {name:m.name,n:p.length/3,t:i.length/3};
    });
    fs.writeFileSync(base+'.bin',Buffer.concat(binary));
    fs.writeFileSync(base+'.json',JSON.stringify({file,sha256:crypto.createHash('sha256').update(data).digest('hex'),root,parts}));
    console.log(file,parts.length,parts.reduce((s,p)=>s+p.t,0));
  }
});
