const fs = require('fs'), crypto = require('crypto'), path = require('path');
const [source, output, modulePath] = process.argv.slice(2);
const input = fs.readFileSync(source);
const hash = crypto.createHash('sha256').update(input).digest('hex');
if (hash !== '05b35961c7df847741031f00fda73ddd068537f809e92a11b1cd59a94bcc8331')
    throw Error('Expected am-5850 BIOBUZZ STEP (2026-09-09). Check assembly before rebuilding.');
require(modulePath ? path.resolve(modulePath) : 'occt-import-js')().then(occt => {
    const settings = {linearUnit:'millimeter', linearDeflectionType:'absolute_value',
        linearDeflection:0.65, angularDeflection:0.55};
    const {success, meshes, root} = occt.ReadStepFile(input, settings);
    if (!success || !meshes.length) throw Error('STEP import failed');
    const meta = {source:path.basename(source), hash, settings, root, meshes:[]};
    const out = fs.openSync(output+'.bin','w');
    for (const m of meshes) {
        const xyz = new Float32Array(m.attributes.position.array);
        const indices = new Uint32Array(m.index.array);
        const lo=[Infinity,Infinity,Infinity], hi=lo.map(v=>-v);
        xyz.forEach((v,i)=>{lo[i%3]=Math.min(lo[i%3],v);hi[i%3]=Math.max(hi[i%3],v)});
        meta.meshes.push({name:m.name,color:m.color,lo,hi,n:xyz.length/3,t:indices.length/3});
        fs.writeSync(out,xyz);
        fs.writeSync(out,indices);
    }
    fs.closeSync(out);
    fs.writeFileSync(output+'.json',JSON.stringify(meta));
    console.log(root.name,meshes.length,meta.meshes.reduce((n,m)=>n+m.t,0),'triangles');
});
