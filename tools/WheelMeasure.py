"""After WheelCad.cjs: python tools/WheelMeasure.py .build/wheels desktop/assets
Only numpy is required. No CAD import at Studio runtime.
"""
import gzip
import json
import struct
import sys
from pathlib import Path
import numpy as np

scratch, output = map(Path, sys.argv[1:])
norm = np.linalg.norm


def read(base):
    data = json.loads((scratch / (base + '.json')).read_text())
    with (scratch / (base + '.bin')).open('rb') as f:
        for p in data['parts']:
            p['v'] = np.fromfile(f, '<f4', p['n']*3).reshape(-1, 3).astype(float)
            p['i'] = np.fromfile(f, '<u4', p['t']*3).reshape(-1, 3)
        assert not f.read(1)
    return data


def bounds(v):
    return (v.min(0)+v.max(0))/2


def axis(v):
    # PCA locates the two cap planes. Fit their circles to avoid sampling bias.
    z = np.linalg.eigh(np.cov(v.T))[1][:, -1]
    d = v @ z
    def cap(q):
        m = q.mean(0)
        basis = np.linalg.svd(q-m, full_matrices=False)[2][:2]
        xy = (q-m) @ basis.T
        center = np.linalg.lstsq(np.c_[2*xy, np.ones(len(q))], (xy**2).sum(1), rcond=None)[0][:2]
        return m+center @ basis
    a, b = cap(v[d < d.min()+.01]), cap(v[d > d.max()-.01])
    return (a+b)/2, (b-a)*np.sign((b-a)[2])/norm(b-a), norm(b-a)


def cluster(vertices, triangles):
    # Indexed display LOD. Average vertices in submillimeter cells, drop collapsed faces.
    cells = np.rint(vertices/.55).astype(int)
    _, idx = np.unique(cells, axis=0, return_inverse=True)
    idx = idx.ravel()
    xyz = np.stack([np.bincount(idx, x)/np.bincount(idx) for x in vertices.T], axis=1)
    faces = idx[triangles]
    faces = faces[(faces != np.roll(faces, 1, axis=1)).all(1)]
    return xyz, faces


def analyze(code):
    a, j = read(code+'assembly'), read(code+'joined')
    children = a['root']['children'][0]['children']
    parts = a['parts']
    core = next(p['v'] for p in parts if p['name'].endswith('0096 core'))
    origin = bounds(core)
    v = np.vstack([p['v'] for p in parts])-origin
    w = np.vstack([p['v'] for p in j['parts']])
    offset = bounds(w)-bounds(v)
    w -= offset
    # Joined has no roller tree. Check both the envelope and 40 bearing submeshes
    # against assembly vertices in the hub frame.
    assert np.max(abs(np.ptp(v, axis=0)-np.ptp(w, axis=0))) < .01
    assert abs(norm(w[:, :2], axis=1).min()-norm((core-origin)[:, :2], axis=1).min()) < .001
    rollers = []
    covers = []
    for child in children:
        if not child['name'].endswith('roller assembly'):
            continue
        items = [parts[i] for i in child['meshes']]
        axle, cover = [next(p['v'] for p in items if p['name'].endswith(s))-origin
                       for s in ('roller axle', 'roller cover')]
        covers.append(cover)
        p, u, length = axis(axle)
        t = np.cross([0, 0, 1], p)
        t /= norm(t)
        rollers.append((p, u, t @ u, length, np.ptp(cover @ u), norm(np.cross(cover-p, u), axis=1).max()))
    # Independent evidence of handedness in joined: the centers of the bearing rings
    # lie along the measured assembly axle, well away from the hub midplane.
    errors = []
    for sub in j['parts'][1:]:
        q = bounds(sub['v'])-offset
        errors.append(min(norm(np.cross(q-p, u)) for p, u, *_ in rollers))
    assert len(errors) == len(rollers)*4 and max(errors) < .1, max(errors)
    # Pick the axle closest to CAD +X, then rotate it to twelve o'clock.
    p, u, *_ = max(rollers, key=lambda row: row[0][0])
    phase = np.arctan2(p[1], p[0])
    c, s = np.cos(phase), np.sin(phase)
    basis = np.array([[-s, c, 0], [0, 0, 1], [c, s, 0]])
    # Test-only compound candidate. Select extreme vertices of each cover,
    # preserving its true location, barrel shape and slant in the common frame.
    samples = []
    k = np.arange(96)
    z = 1-(2*k+1)/len(k)
    phi = k*np.pi*(3-np.sqrt(5))
    plane = np.sqrt(1-z*z)
    dirs = np.stack([plane*np.cos(phi), plane*np.sin(phi), z])
    for cover in covers:
        points = cover @ basis.T / 1000
        samples.append(points[np.unique(np.argmax(points @ dirs, axis=0))].round(8).tolist())
    (scratch / (code+'-hulls.json')).write_text(json.dumps(samples))
    top = basis @ u
    if top[0] < 0:
        top = -top
    expected = 1 if code == '0000' else -1
    assert all(expected*r[2] > .6 for r in rollers) and expected*top[1] > .6, 'STOP: unexpected slant'
    radius = norm(w[:, :2], axis=1).max()
    assert abs(radius-48) < .25
    info = dict(Variant='3606-'+code+'-0096', Source=j['file'], Assembly=a['file'],
                Width=round(np.ptp(w[:, 2]), 5), Radius=48, Count=len(rollers),
                Angle=np.degrees(np.arctan2(top[1], top[0])), TopAxis=top.round(8).tolist(),
                Axles=[dict(Center=(basis @ p).round(6).tolist(), Axis=(basis @ u).round(8).tolist())
                        for p, u, *_ in rollers])
    # Preserve all joined solids in the visual. Palette is for legibility, not STEP material.
    triangles, start = [], 0
    for sub in j['parts']:
        triangles.append(sub['i']+start)
        start += sub['n']
    xyz, faces = cluster(w, np.vstack(triangles))
    mid = xyz[faces].mean(1)
    color = np.where((norm(mid[:, :2], axis=1)<27) & (abs(mid[:, 2])<6.1), 1, 0)
    for p, u, _, _, length, r in rollers:
        d = (mid-p) @ u
        radial = norm(np.cross(mid-p, u), axis=1)
        color[(abs(d) < length/2+.2) & (radial < r+.25)] = 2
    info['Triangles'] = len(faces)
    # Separate audit file retains pre-LOD metrology without growing the runtime resource.
    audit = dict(info, SourceSHA256=j['sha256'], AssemblySHA256=a['sha256'],
                 AssemblyOriginMm=origin.round(7).tolist(), JoinedOriginMm=offset.round(7).tolist(),
                 CadToLocal=basis.round(9).tolist(), RadialMaxMm=radius,
                 HubBoxMm=np.ptp(core, axis=0).round(6).tolist(),
                 MinimumBoreDiameterMm=2*norm((core-origin)[:, :2], axis=1).min(),
                 BearingResidualMaxMm=max(errors),
                 AssemblyMeshes=len(parts), JoinedMeshes=len(j['parts']),
                 AssemblyTriangles=sum(p['t'] for p in parts), JoinedTriangles=sum(p['t'] for p in j['parts']),
                 RollerDimensionsMm=[dict(AxleLength=l, CoverLength=h, CoverMaxRadius=r)
                                     for _, _, _, l, h, r in rollers])
    (scratch / (code+'-measure.json')).write_text(json.dumps(audit, indent=2)+'\n')
    meta = json.dumps(info).encode()
    buf = struct.pack('<ii', len(meta), len(xyz))+meta+(xyz @ basis.T/1000).astype('<f4').tobytes()
    for k in range(3):
        indices = faces[color == k].astype('<i4')
        buf += struct.pack('<i', indices.size)+indices.tobytes()
    print(code, 'origins', origin, offset, 'phase', np.degrees(phase), 'top', top, 'Rmax', radius,
          'hub', np.ptp(core, axis=0), 'roller', rollers[0], 'bearing residual', max(errors),
          'solids', len(parts), len(j['parts']), 'counts', np.bincount(color))
    return info, gzip.compress(buf, mtime=0), core-origin


left, right = map(analyze, ['0000', '0100'])
assert left[0]['Count'] == right[0]['Count'] and abs(left[0]['Angle']+right[0]['Angle']) < .1
print('core maximum vertex delta', norm(left[2]-right[2], axis=1).max())
assert np.allclose(left[2], right[2], atol=.025)
for info, data, _ in (left, right):
    print(info['Variant'], info['Width'], info['Angle'], info['Count'])
    (output / (info['Variant']+'.gz')).write_bytes(data)

