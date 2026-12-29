"""Verify both GLBs against OCCT instance bounds and the collision box list."""
import gzip
import hashlib
import json
import struct
import sys
from pathlib import Path
import numpy as np

root = Path(__file__).resolve().parents[1]
config = json.loads((root/'config/field_config.json').read_text())
cad = json.loads(Path(sys.argv[1]).read_text())['meshes']


def read(path):
    raw = path.read_bytes()
    magic, version, total, length, kind = struct.unpack_from('<4sIII4s', raw)
    assert (magic, version, total, kind) == (b'glTF', 2, len(raw), b'JSON')
    gltf = json.loads(raw[20:20+length])
    size, kind = struct.unpack_from('<I4s', raw, 20+length)
    assert kind == b'BIN\0' and size == len(raw)-28-length
    data = memoryview(raw)[28+length:]

    def get(index, dtype):
        acc = gltf['accessors'][index]
        view = gltf['bufferViews'][acc['bufferView']]
        values = np.frombuffer(data, dtype, view['byteLength']//4, view['byteOffset'])
        assert values.size == acc['count']*(3 if acc['type']=='VEC3' else 1)
        return values

    nodes = gltf['nodes']
    assert sorted(i for n in nodes for i in n.get('children', [])) == list(range(1,len(nodes)))
    assert sorted(n['mesh'] for n in nodes if 'mesh' in n) == list(range(len(gltf['meshes'])))
    result = []
    for m in gltf['meshes']:
        p, = m['primitives']
        xyz = get(p['attributes']['POSITION'], '<f4').reshape(-1,3)
        tri = get(p['indices'], '<u4').reshape(-1,3)
        assert len(tri) and tri.max() < len(xyz) and np.isfinite(xyz).all()
        points = xyz[tri.ravel()][:,[0,2,1]] * [1000.,-1000.,1000.]
        result.append([points.min(0), points.max(0)])
    if path.name == 'viewport.glb':
        index = json.loads((root/'config/runtime_index.json').read_text())
        assert index['viewportSha256'] == hashlib.sha256(raw).hexdigest()
        assert index['palette'] == [m['pbrMetallicRoughness']['baseColorFactor'] for m in gltf['materials']]
        assert sorted(g for mod in index['modules'] for g in mod['nodes']) == nodes[0]['children']
        for mod in index['modules']:
            # Hash the ordered triangle coordinates per material, independently
            # of indexes, welds and batch boundaries. Exact float32 comparison.
            expected, actual = {}, {}
            for number in mod['nodes']:
                for child in nodes[number]['children']:
                    m = gltf['meshes'][nodes[child]['mesh']]
                    p, = m['primitives']
                    xyz = get(p['attributes']['POSITION'], '<f4').reshape(-1,3)
                    idx = get(p['indices'],'<u4')
                    expected.setdefault(p['material'],hashlib.sha256()).update(xyz[idx].tobytes())
            buf = gzip.decompress((root/'visual/runtime'/(mod['name']+'.mesh.gz')).read_bytes())
            assert hashlib.sha256(buf).hexdigest() == mod['sha256']
            assert struct.unpack_from('<4sIII',buf)==(b'FTCM',1,mod['parts'],mod['batches'])
            at = 16
            for _ in range(mod['batches']):
                color, nv, ni = struct.unpack_from('<III',buf,at)
                assert nv <= 16384 and ni <= 60000 and ni%3 == 0
                at += 12
                xyz = np.frombuffer(buf,'<f4',nv*3,at).reshape(-1,3)
                at += nv*12
                idx = np.frombuffer(buf,'<u2',ni,at)
                at += ni*2
                actual.setdefault(color,hashlib.sha256()).update(xyz[idx].tobytes())
            assert at == len(buf) and set(expected) == set(actual)
            assert all(expected[k].digest()==actual[k].digest() for k in actual), mod['name']
        print('PASS',len(index['modules']),'runtime modules, all triangles and materials match viewport GLB')
    return nodes, np.array(result)


def check(actual, expected):
    np.testing.assert_allclose(actual, expected, atol=.002, rtol=0)


for key in ['visual','viewport']:
    nodes, boxes = read(root/config[key])
    assert len(boxes) == len(cad) == 993
    for i, item in enumerate(cad):
        a,b = item['lo'],item['hi']
        check(boxes[i], [[a[0],-b[2],a[1]], [b[0],-a[2],b[1]]])
    for group in config['structures']:
        n = nodes[group['node']]
        assert n['name']==group['name'] and len(n['children'])==group['parts']
        subset = boxes[[nodes[k]['mesh'] for k in n['children']]]
        low, high = subset[:,0].min(0), subset[:,1].max(0)
        check((low+high)/2, group['centerMm'])
        check(high-low, group['sizeMm'])
    print('PASS', key, len(boxes), 'CAD envelopes and', len(config['structures']), 'assemblies')
nodes, boxes = read(root/config['collision'])
items = json.loads((root/config['staticBoxes']).read_text())
assert len(items) == len(boxes) == 198
for box, entry in zip(boxes, items):
    check(box.mean(0), entry['centerMm'])
    check(box[1]-box[0], entry['sizeMm'])
    if entry['name']=='Tile deck':
        check(box, config['floorBoundsMm'])
    else:
        source = cad[int(entry['name'].split()[0].split('.')[0])]
        assert source['name'] in entry['name']
for label, key, count in [('Side Glass','glassBoundsMm',12), ('Rail with','railBoundsMm',24)]:
    subset = boxes[[i for i,x in enumerate(items) if label in x['name']]]
    assert len(subset)==count
    check([subset[:,0].min(0), subset[:,1].max(0)],config[key])
print('PASS', len(boxes), 'collision boxes, floor, glass panels and rails')
