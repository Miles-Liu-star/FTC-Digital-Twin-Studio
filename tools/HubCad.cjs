// node tools/HubCad.cjs <folder with both REV STEP files> <output folder> [occt-import-js path] [--glb]
// Local conversion only. The desktop application reads the embedded GZip resources.
const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const { gzipSync } = require('node:zlib');
const [source, output, modulePath] = process.argv.slice(2);
const parts = {
    1595: { sha:'49f7e6052dfff89e0b7b984c111cdce2ff378133d1442694fc2b6398e9be72b8' },
    1153: { sha:'f279f9daa954b9fc9aea96b64ced51bc4d37f09599725e37138f1cb06c5ac85e',
        order:[8,29,17,26,28,19,15,16,21,11,13,6,0,32,22,24,20,3,7,10,23,31,30,1,18,14,12,25,27,9,2,5] }
};

// AP203 REV-31-1153 has no styling. Keep only its existing display palette.
function expansionDisplayColor(i) {
    const j=parts[1153].order[i];
    if (j===0) return 0x46505d;
    if (j===1) return 0x42474c;
    if ([4,6].includes(j)) return 0x156757;
    if (j===22) return 0xe9ab42;
    if ([23,28].includes(j)) return 0xf2bb37;
    if ([2,3,5,21].includes(j)) return 0xc4ccd1;
    return 0xece8dd;
}

// OCCT returns linear RGB. WPF Color.FromRgb consumes sRGB bytes.
function srgb(rgb) {
    return rgb.reduce((packed,c)=>{
        const v=c<=0.0031308 ? 12.92*c : 1.055*c**(1/2.4)-0.055;
        return (packed<<8) | Math.round(255*Math.max(0,Math.min(1,v)));
    },0);
}

function batches(mesh,i,control) {
    const xyz=new Float32Array(mesh.attributes.position.array);
    const index=new Uint32Array(mesh.index.array);
    if (!control) {
        if (mesh.color || mesh.brep_faces.some(f=>f.color)) throw Error('Review new Expansion Hub colors');
        return [{xyz,index,color:expansionDisplayColor(i)}];
    }
    // Face ranges are inclusive triangle numbers. Partition within each solid
    // so the GLB keeps the original 33 parts and WPF gets one material per draw.
    const groups=new Map();
    let next=0;
    for (const face of mesh.brep_faces) {
        // A degenerate face may tessellate to an empty interval.
        if (face.first===next && face.last===next-1) continue;
        if (face.first!==next || face.last<face.first || !face.color) throw Error('Missing STEP face '+JSON.stringify({i,next,face}));
        next=face.last+1;
        const color=srgb(face.color);
        if (!groups.has(color)) groups.set(color,{color,linear:face.color,vertices:[],indices:[],map:new Map()});
        const g=groups.get(color);
        for (let k=face.first*3;k<next*3;k++) {
            const v=index[k];
            if (v>=xyz.length/3) throw Error('Invalid vertex');
            if (!g.map.has(v)) {
                g.map.set(v,g.map.size);
                g.vertices.push(xyz[3*v],xyz[3*v+1],xyz[3*v+2]);
            }
            g.indices.push(g.map.get(v));
        }
    }
    if (next*3!==index.length) throw Error('Incomplete STEP face coverage');
    return Array.from(groups.values(),g=>({color:g.color,linear:g.linear,
        xyz:new Float32Array(g.vertices),index:new Uint32Array(g.indices)}));
}

const words = (...values) => Buffer.from(new Uint32Array(values).buffer);
// Optional GLB for the styled AP214 model, using the same per-face batches.
function glb(solids) {
    const doc={asset:{version:'2.0'},scene:0,scenes:[{nodes:[]}],nodes:[],meshes:[],
        materials:[],accessors:[],bufferViews:[],buffers:[{byteLength:0}]};
    const binary=[],palette=new Map();
    function accessor(array,positions) {
        const buffer=doc.buffers[0];
        const view=doc.bufferViews.push({buffer:0,byteOffset:buffer.byteLength,
            byteLength:array.byteLength,target:positions?34962:34963})-1;
        binary.push(Buffer.from(array.buffer));
        buffer.byteLength+=array.byteLength;
        const item={bufferView:view,componentType:positions?5126:5125,
            type:positions?'VEC3':'SCALAR',count:array.length/(positions?3:1)};
        if (positions) {
            item.min=[Infinity,Infinity,Infinity];
            item.max=[-Infinity,-Infinity,-Infinity];
            array.forEach((v,i)=>{
                item.min[i%3]=Math.min(item.min[i%3],v);
                item.max[i%3]=Math.max(item.max[i%3],v);
            });
        }
        return doc.accessors.push(item)-1;
    }
    solids.forEach((groups,mesh)=>{
        doc.scenes[0].nodes.push(mesh);
        doc.nodes.push({name:'Solid '+mesh,mesh});
        doc.meshes.push({primitives:groups.map(g=>{
            if (!palette.has(g.color)) palette.set(g.color,doc.materials.push({
                name:'#'+g.color.toString(16).padStart(6,'0'),doubleSided:true,
                pbrMetallicRoughness:{baseColorFactor:[...g.linear,1],metallicFactor:0}
            })-1);
            return {attributes:{POSITION:accessor(g.xyz.map(v=>v/1000),true)},
                indices:accessor(g.index,false),material:palette.get(g.color)};
        })});
    });
    const json=Buffer.from(JSON.stringify(doc));
    const header=Buffer.concat([json,Buffer.alloc((4-json.length%4)%4,32)]);
    const bin=Buffer.concat(binary);
    return Buffer.concat([words(0x46546c67,2,28+header.length+bin.length,header.length,0x4e4f534a),
        header,words(bin.length,0x004e4942),bin]);
}

require(modulePath && modulePath!=='--glb' ? path.resolve(modulePath) : 'occt-import-js')().then(occt => {
    for (const [id, part] of Object.entries(parts)) {
        const base='REV-31-'+id;
        const bytes=fs.readFileSync(path.join(source,base+'.STEP'));
        if (createHash('sha256').update(bytes).digest('hex')!==part.sha)
            throw Error('Check connector positions and mesh order on changed STEP file '+base);
        const {success, meshes}=occt.ReadStepFile(bytes,{linearUnit:'millimeter',
            linearDeflectionType:'absolute_value',linearDeflection:0.65,angularDeflection:0.55});
        if (!success || meshes.length!==(part.order ? 32 : 33)) throw Error('Unexpected CAD assembly '+id);
        const solids=meshes.map((mesh,i)=>batches(mesh,i,id==='1595'));
        const draws=solids.flat();
        const data=[words(draws.length)];
        for (const {xyz,index,color} of draws)
            data.push(words(color,xyz.length/3,index.length),Buffer.from(xyz.buffer),Buffer.from(index.buffer));
        console.log(base,solids.length,'solids',draws.length,'batches',new Set(draws.map(g=>g.color)).size,
            id==='1595' ? 'STEP colors' : 'existing display colors');
        if (id==='1595' && process.argv.includes('--glb'))
            fs.writeFileSync(path.join(output,base+'.glb'),glb(solids));
        fs.writeFileSync(path.join(output,base+'.gz'),gzipSync(Buffer.concat(data),{level:9}));
    }
});
