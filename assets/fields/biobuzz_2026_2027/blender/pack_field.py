"""Build independently recoverable WPF cache sources from the validated viewport GLB.
Uses only Python's standard library. Coordinates and triangle winding stay unchanged.
"""
from collections import defaultdict
from datetime import datetime, timezone
from pathlib import Path
import gzip
import hashlib
import json
import struct
import sys

ROOT = Path(__file__).resolve().parents[1]
VERSION = 1
MAX_VERTICES = 16384
MAX_INDICES = 60000


def digest(data):
    return hashlib.sha256(data).hexdigest()


def text_digest(path):
    return digest(path.read_text(encoding='utf8').encode())


def module(name, node):
    if 'Soft Tiles' in name:
        return 'floor'
    if 'Perimeter' in name or 'Fastener' in name:
        return 'perimeter'
    if 'Gaffer Tape' in name:
        return 'markings'
    if 'Flower Assembly' in name:
        return 'flower-' + str(node)
    if 'Frame <' in name:
        return 'frame'
    if 'Hive' in name:
        return 'hive-blue' if 'Blue' in name else 'hive-red'
    if 'Pollen' in name:
        return 'pollen'
    if 'Nectar' in name:
        return 'nectar'
    if 'Artifact Tray' in name:
        return 'trays'
    raise ValueError('Review new assembly ' + name)


def pack(root):
    config = root/'config/field_config.json'
    report = root/'config/import_report.json'
    info = json.loads(report.read_text())
    cfg = json.loads(config.read_text())
    raw = (root/cfg['viewport']).read_bytes()
    magic, version, total, length, kind = struct.unpack_from('<4sIII4s', raw)
    assert (magic, version, total, kind) == (b'glTF', 2, len(raw), b'JSON')
    doc = json.loads(raw[20:20+length])
    data = memoryview(raw)[28+length:]
    assert len(data) == doc['buffers'][0]['byteLength']
    assert not info['failed'] and info['leafInstances'] == len(doc['meshes']) == 993
    groups = defaultdict(list)
    seen = set()
    nodes = doc['nodes']
    for g in cfg['structures']:
        node = nodes[g['node']]
        assert node['name'] == g['name'] and len(node['children']) == g['parts']
        groups[module(g['name'],g['node'])].append(g['node'])
    palette = [m['pbrMetallicRoughness']['baseColorFactor'] for m in doc['materials']]
    result = dict(version=VERSION, source=info['sha256'], viewportSha256=digest(raw),
                  config=text_digest(config), report=text_digest(report),
                  boxes=text_digest(root/cfg['staticBoxes']), collision=digest((root/cfg['collision']).read_bytes()),
                  palette=palette, modules=[])
    dest = root/'visual/runtime'
    dest.mkdir(exist_ok=True)

    def read(index, points):
        acc = doc['accessors'][index]
        view = doc['bufferViews'][acc['bufferView']]
        assert acc['componentType']==(5126 if points else 5125)
        assert acc['type']==('VEC3' if points else 'SCALAR')
        assert view['byteLength']==acc['count']*(12 if points else 4)
        start = view['byteOffset']
        return data[start:start+view['byteLength']]

    # Only exact XYZ duplicates within a single CAD piece are welded.
    # Keep material boundaries and bake no new transforms.
    for name in sorted(groups, key=lambda k:(k!='floor', k=='perimeter', k)):
        batches = []
        current = {}
        parts = 0
        for group in groups[name]:
            for child in nodes[group]['children']:
                mesh = nodes[child]['mesh']
                assert mesh not in seen
                seen.add(mesh)
                parts += 1
                p, = doc['meshes'][mesh]['primitives']
                color = p['material']
                xyz = read(p['attributes']['POSITION'], True)
                idx = read(p['indices'], False)
                assert sys.byteorder == 'little' and len(idx)%12 == 0
                unique, remap = {}, []
                for i in range(0,len(xyz),12):
                    point = bytes(xyz[i:i+12])
                    remap.append(unique.setdefault(point,len(unique)))
                assert len(unique)<=MAX_VERTICES and len(idx)//4<=MAX_INDICES
                if color not in current or len(current[color][1])//12+len(unique)>MAX_VERTICES or len(current[color][2])+len(idx)//4>MAX_INDICES:
                    current[color] = (color, bytearray(), [])
                    batches.append(current[color])
                _, points, indices = current[color]
                offset = len(points)//12
                points.extend(b''.join(unique))
                indices.extend(offset+remap[i] for i in idx.cast('I'))
        payload = bytearray(struct.pack('<4sIII', b'FTCM',VERSION,parts,len(batches)))
        for color, points, indices in sorted(batches,key=lambda b:palette[b[0]][3]<1):
            payload.extend(struct.pack('<III',color,len(points)//12,len(indices)))
            payload.extend(points)
            payload.extend(struct.pack('<%dH'%len(indices), *indices))
        target = dest/(name+'.mesh.gz')
        compressed = gzip.compress(payload, compresslevel=6, mtime=0)
        assert gzip.decompress(compressed)==payload
        if not target.exists() or target.read_bytes()!=compressed:
            temp = target.with_suffix('.tmp')
            temp.write_bytes(compressed)
            temp.replace(target)
        result['modules'].append(dict(name=name,nodes=groups[name],parts=parts,sha256=digest(payload),
                size=len(payload),batches=len(batches),vertices=sum(len(b[1])//12 for b in batches),
                triangles=sum(len(b[2])//3 for b in batches),maxVertices=max(len(b[1])//12 for b in batches),
                maxIndices=max(len(b[2]) for b in batches)))
    assert len(seen)==993 and sum(m['triangles'] for m in result['modules'])==info['viewportTriangles']
    index = root/'config/runtime_index.json'
    previous = json.loads(index.read_text()) if index.exists() else {}
    previous.pop('generatedUtc', None)
    if result != previous:
        result['generatedUtc'] = datetime.now(timezone.utc).isoformat()
        temp = index.with_suffix('.tmp')
        temp.write_text(json.dumps(result, indent=2),encoding='utf8')
        temp.replace(index)
    print(len(groups), 'modules', {k:sum(m[k] for m in result['modules']) for k in ('parts','size','batches','vertices','triangles')})


if __name__ == '__main__':
    pack(ROOT)
