"""Build the embedded factory template from ChannelCad output and editable estimates.
Run python tools/BioBuzz.py .build/s4 [stage]. Units mm, kg, kg m^2.
"""
import json, sys, gzip, struct, hashlib, uuid, math
from pathlib import Path
import numpy as np

scratch = Path(sys.argv[1])
stage = int(sys.argv[2]) if len(sys.argv)>2 else 3
cad = json.loads((scratch/'channel.json').read_text())
# Mesh indices are specific to this revision and OCCT exporter.
assert cad['sha256']=='6488a9db12be37425b04eebe036d46eb70e4d0ca896fb5c8201c379e90cf4f0f'
parts = cad['parts']
groups = cad['root']['children'][0]['children']
assert len(parts)==441 and sorted(i for g in groups for i in g['meshes'])==list(range(441))
with (scratch/'channel.bin').open('rb') as f:
    for p in parts:
        p['v']=np.fromfile(f,'<f4',p['n']*3).reshape(-1,3).astype(float)[:,[2,0,1]]-[8,155.026871765814,-48]
        p['i']=np.fromfile(f,'<u4',p['t']*3).reshape(-1,3)
    assert not f.read(1)

nodes, bodies, assets, ids = [], [], {}, {}
cost = triangles = 0
def key(name):
    return uuid.uuid5(uuid.NAMESPACE_URL,'studio/biobuzz/'+name).hex

def mesh(v, faces):
    global cost, triangles
    # Weld position duplicates, keeping submillimetre features.
    v, remap = np.unique(v.round(3),axis=0,return_inverse=True)
    faces=remap.ravel()[faces]
    faces=faces[(faces!=np.roll(faces,1,axis=1)).all(1)]
    data=struct.pack('<iii',0x314d5452,len(v),faces.size)+(v/1000).astype('<f8').tobytes()+faces.astype('<i4').tobytes()
    digest=hashlib.sha256(data).hexdigest()
    assets[digest]=data
    cost+=4096+len(v)*128+faces.size*16
    triangles+=len(faces)
    return digest

def add(name,parent,kind='Group',pos=(0,0,0),size=(1,1,1),color='#8392A3',rot=(0,0,0),
        active=False,src='Onshape 1–4 + photos 6–9',accuracy='Estimated Model',mass=None,material='Al alloy',
        asset=None,role=None,label=None,confidence='medium'):
    assert name not in ids
    ids[name]=key(name)
    size=np.array(size,dtype=float)
    n=dict(Id=ids[name],Name=label or name,Parent=ids.get(parent),Kind=kind,Position=np.array(pos).round(5).tolist(),
           Rotation=list(rot),Size=size.round(5).tolist(),Scale=[1,1,1],Color=color,Visible=True,Expanded=False,Asset=asset)
    nodes.append(n)
    if kind in ('Group','Root'): return n
    if mass is None: mass=max(.0001,np.prod(size)*.45e-6)
    inertia=mass*(np.sum(size**2)-size**2)/12e6
    n['Part']=dict(Source=src,Accuracy=accuracy,Confidence=confidence,Material=material,Mass=round(mass,7),
                   Inertia=inertia.tolist(),Role=role,Key=name)
    t='Cylinder' if kind in ('Cylinder','Mecanum') else 'Box'
    cs=[size[0]/2,1,size[1 if kind=='Mecanum' else 2]] if t=='Cylinder' else list(size)
    bodies.append(dict(Id=key('proxy/'+name),NodeId=n['Id'],Name=n['Name'],Type=t,Method='Manual',
                       Position=[0,0,0],Rotation=[-90 if kind=='Mecanum' else 0,0,0],Size=cs,
                       Enabled=active,Visible=active,Approximate=True))
    return n

root=add('BioBuzz',None,'Root')
body=add('Chassis','BioBuzz',pos=[0,0,48],size=[408,338,45])
body['Physics']=dict(Mass=8,Center=[0,0,17],Inertia=[.11,.15,.21])
for g in ['Left Rail','Right Rail','Front Support','Rear Support','Mounting Plates','Brackets']:
    add(g,'Chassis',pos=[0,0,-48])
add('Drivetrain','BioBuzz')
wheels=[]
for y in (195,-195):
    for x in (144,-144):
        name=('Left' if y>0 else 'Right')+('Front' if x>0 else 'Rear')
        w=add(name+' Mecanum','Drivetrain','Mecanum',[x,y,48],[96,37.20537,96],'#242B35',
              [0,0,0 if y>0 else 180],True,'3606-'+('0000' if x*y>0 else '0100')+'-0096 joined + assembly STEP',
              'CAD Verified',.207,'Rubber + hub',confidence='high')
        w['Part']['Inertia'][1]=.000238464
        wheels.append(dict(NodeId=w['Id'],RadiusMm=48))
        # Estimated 5 AF hex to 14 bore pilot with inboard flange, separate from the wheel CAD.
        for segment,lo,hi,r in [('Pilot',189,195,6.95),('Flange',183,189,14),('Sleeve',171,183,6.5)]:
            a=np.arange(48)*math.tau/48
            radii=2.53/np.cos((a+math.pi/6)%(math.pi/3)-math.pi/6)
            verts=np.vstack([np.c_[r0*np.cos(a),np.full(48,h),r0*np.sin(a)]
                             for h in [-(hi-lo)/2,(hi-lo)/2] for r0 in [r,radii]])
            faces=[]
            for u,v in [(0,96),(144,48),(48,0),(96,144)]:
                for j in range(48):
                    k=(j+1)%48
                    faces.extend([[u+j,u+k,v+k],[u+j,v+k,v+j]])
            add(name+' '+segment,name+' Mecanum','Mesh',[0,(hi+lo)/2-195,0],[2*r,hi-lo,2*r],
                '#EC742C',src='REV-41-1348 + 3606 core interface study',asset=mesh(verts,np.array(faces)))
# Remove the six wheel assemblies, two linked belts per side and idle shaft hardware.
exclude={3,4,10,12,13,14,15,17,19,25,30,31,32,45,46,47,92,97,*range(48,84)}
def retain(i,copy=False):
    p=parts[i]
    v=p['v']+[288 if copy else 0,0,0]
    pos=(v.max(0)+v.min(0))/2
    size=np.ptp(v,axis=0)
    name=p['name']
    side='Left Rail' if pos[1]>0 else 'Right Rail'
    parent=side if i<196 else 'Brackets' if i<284 or 287<=i<331 else 'Rear Support' if i<286 else 'Front Support' if i==286 else 'Mounting Plates'
    active=name in ['REV-41-1762','REV-41-1432','REV-41-1767','Motor Placeholder_Without Gearbox','REV-41-1621','REV-41-1607']
    color='#A7B3BF' if active else '#545F70' if i>=331 or 'Simple' in name else '#8293A6'
    if 'Motor Placeholder' in name: color='#384352'
    index=('front-' if copy else 'rev-')+str(i)
    src='Channel_Drivetrain.STEP #'+str(i)+(' / estimated front mount' if copy else '')
    add(index,parent,'Mesh',pos,size,color,active=active,src=src,accuracy='CAD Verified',
        confidence='medium' if copy else 'high',asset=mesh(v-pos,p['i']),label=name+' · '+index,
        material='Al alloy' if active else 'Hardware')
    # Swept wheel envelope against triangle boxes, except the intended axle.
    for x in (-144,144):
        if name=='REV-41-1348':continue
        t=v[p['i']]
        t=t[(abs(t[:,:,1]).max(1)>176.39)&(abs(t[:,:,1]).min(1)<213.61)]
        if len(t):
            q=t[:,:,[0,2]]-[x,48]
            near=np.maximum(0,np.maximum(q.min(1),-q.max(1)))
            assert np.linalg.norm(near,axis=1).min()>48,(i,x)

for i in range(441):
    if i<196 and i%98 in exclude: continue
    if 331<=i<411 and (i-331)%40 in (1,4,5,7,8,9,*range(12,30),*range(31,36),38,39): continue
    retain(i)
    if i>=331 or i in (29,127):retain(i,True)
for i in (29,127):
    v=parts[i]['v']
    assert np.allclose((v.max(0)+v.min(0))/2,[-144,(-1 if i==29 else 1)*152.5,48],atol=.01)
    assert abs(np.linalg.norm(v[:,[0,2]]-[-144,48],axis=1).max()*math.sqrt(3)-5)<.01
# The field asset provides a 35.7 mm pollen envelope. Allow estimated tread compression.
drop=np.array([0,0,6.2])
# Photo registration is qualitative. All dimensions below are estimates, in mm.
orange,black,silver,blue='#FF6A21','#222632','#D9DFE5','#294B76'
angle=28
a=math.radians(angle)
t=np.array([-math.cos(a),0,math.sin(a)])
normal=np.array([math.sin(a),0,math.cos(a)])
def path(s,h,y=0):
    return np.array([302,y,3])+s*t+h*normal

def beam(name,parent,p,q,width,depth,color,active=False):
    p,q=np.array(p),np.array(q)
    assert p[1]==q[1]
    v=q-p
    return add(name,parent,'Box',(p+q)/2,[np.linalg.norm(v),width,depth],color,
               [0,math.degrees(math.atan2(-v[2],v[0])),0],active)

def roller(name,parent,pos,r,length,color,role=None,mass=None):
    n=add(name,parent,'Cylinder',pos,[2*r,2*r,length],color,[-90,0,0],bool(role),mass=mass,
          role=role,material='Elastomer' if role else 'Al alloy')
    if role:
        n['Part']['Inertia'][2]=mass*(r/1000)**2/2
        add(name+' spindle',name,'Cylinder',[0,0,0],[8,8,136],silver,material='Steel')
        add(name+' index',name,'Box',[r-.4,0,0],[1,2,length-1],orange if color==black else black)
    return n

# Separate visual components. Toothed pulleys inherit spindle rotation.
def pulley(name,parent,z,r,width,color):
    count=round(r*2)
    angles=np.arange(4*count)*math.tau/(4*count)
    outer=np.where(np.arange(len(angles))%4<2,r,r-1.25)
    v=np.vstack([np.c_[radius*np.cos(angles),radius*np.sin(angles),np.full(len(angles),height)]
                 for height in [-width/2,width/2] for radius in [outer,4]])
    n=len(angles)
    faces=[]
    for i,j in [(0,2),(3,1),(1,0),(2,3)]:
        for a in range(n):
            b=(a+1)%n
            faces.extend([[i*n+a,i*n+b,j*n+b],[i*n+a,j*n+b,j*n+a]])
    add(name,parent,'Mesh',[0,0,z],[2*r,2*r,width],color,asset=mesh(v,np.array(faces)),material='Polymer')

def cable(name,points,color):
    # Catmull-Rom centerline. Parallel transport the normal to avoid twisting the jacket.
    ctrl=np.array([points[0],*points,points[-1]],float)
    chain=[]
    for a,b,c,d in zip(ctrl,ctrl[1:],ctrl[2:],ctrl[3:]):
        for t0 in np.arange(10)/10:
            chain.append(b+.5*t0*(c-a+t0*((2*a-5*b+4*c-d)+t0*(3*(b-c)+d-a))))
    chain.append(ctrl[-1])
    angles=np.arange(8)*math.pi/4
    rings=[]
    u=np.array([1.,0,0])
    for v,p in zip(np.gradient(chain,axis=0),chain):
        v/=np.linalg.norm(v)
        u-=v@u*v
        u/=np.linalg.norm(u)
        rings.append(p+1.4*(np.outer(np.sin(angles),u)+np.outer(np.cos(angles),np.cross(v,u))))
    vertices=np.vstack(rings)
    mid=(vertices.min(0)+vertices.max(0))/2
    faces=[]
    for i in range(len(vertices)-8):
        j=i+1 if i%8!=7 else i-7
        faces.extend([[i,j,j+8],[i,j+8,i+8]])
    add(name,'Electronics','Mesh',mid,np.ptp(vertices,axis=0),color,asset=mesh(vertices-mid,np.array(faces)),
        material='Insulated wire',src='Photos 6,9 / estimated routing',confidence='low')

if stage>=2:
    for g in ('Frame','Electronics','Intake','Transfer'):add(g,'BioBuzz')
    for side,k in [('L',1),('R',-1)]:
        y=119*k
        edge=[(-202,y,74),(-118,y,162),(8,y,173),(176,y,112),(196,y,75),(-202,y,74)]
        for j,(p,q) in enumerate(zip(edge,edge[1:])):
            beam(side+' side '+str(j),'Frame',p,q,5,10,black,True)
        for j,x in enumerate([-143,-25,102,166]):
            beam(side+' brace '+str(j),'Frame',(x,y,76),(x+24,y,[155,170,129,105][j]),5,8,blue)
        add(side+' foot','Frame','Box',[0,k*140,74],[364,32,5],black,active=True)
        add(side+' outer rail','Frame','Box',[0,k*165,104],[378,5,7],black,active=True)
        for j,x in enumerate((-181,0,181)):
            add(side+' post '+str(j),'Frame','Box',[x,k*165,90],[6,5,35],black)
        beam(side+' intake arm','Intake',(158,y,96),(323,y,96),6,19,orange,True)
        beam(side+' lip strut','Intake',(316,y,94),(299,y,12),6,10,orange,True)
        beam(side+' guide','Transfer',path(72,37,51*k),path(436,37,51*k),4,72,blue,True)
        beam(side+' spine','Transfer',path(58,93,55*k)-drop,path(420,93,55*k)-drop,5,13,black,True)
        for j,s in enumerate((98,232,358)):
            beam(side+' web '+str(j),'Transfer',path(s,2,56*k),path(s+40,95,56*k),5,12,orange)
        for j,x in enumerate((-96,18,127)):
            z=3+(302-x)*math.tan(a)
            beam(side+' tower '+str(j),'Frame',(x,k*61,76),(x,k*61,z),6,9,black)

            add(side+' cross tie '+str(j),'Frame','Box',[x,k*92,78],[9,64,7],black)
    add('Pickup lip','Intake','Box',[300,0,5],[5,235,4],orange,active=True)
    beam('Incline','Transfer',path(8,-2),path(343,-2),94,4,orange,True)
    beam('Exit guide','Transfer',path(353,-2),path(464,-2),94,4,orange,True)
    for i in range(9):
        s=26+i*46
        g='Intake' if i<2 else 'Transfer'
        name='Rotor '+str(i)
        role='Intake' if i==0 else 'Transfer' if i==2 else 'Follower'
        roller(name,g,path(s,92)-drop,22,226 if i==0 else 86,orange if i<2 else black,role,.085 if i==0 else .04)
        if i==0:
            nodes[-2]['Size'][2]=252
        for k in [-1,1]:
            pulley(name+' pulley '+str(k),name,(128 if i==0 else 65)*k,10,6,orange if k==1 else silver)
            add(name+' bearing '+str(k),name,'Cylinder',[0,0,(123 if i==0 else 60)*k],[16,16,4],black)
    for h in (82,102):
        beam('Pickup belt '+str(h),'Intake',path(26,h,128)-drop,path(72,h,128)-drop,4,2,black)
    add('Drive extension','Rotor 1','Cylinder',[0,0,98],[8,8,68],silver)
    pulley('Outer cog','Rotor 1',128,10,6,orange)
    beam('Pickup plate','Intake',path(72,92,119)-drop,path(26,92,119)-drop,6,20,orange)
    for k in (-1,1):
        add('Ramp cheek '+str(k),'Intake','Box',[266,55*k,37],[86,5,29],orange,[0,28,0])
        beam('Chassis stringer '+str(k),'Frame',(-184,165*k,75),(187,165*k,75),5,8,black)
        for j,(x0,x1) in enumerate([(-181,-56),(-56,0),(0,56),(56,181)]):
            beam('Outer web '+str(k)+' '+str(j),'Frame',(x0,165*k,75 if j%2 else 104),(x1,165*k,104 if j%2 else 75),5,6,black)
    for name,s,h,y in [('Intake',72,92,-110),('Feed',256,92,-111)]:
        roller(name+' end cap',name if name=='Intake' else 'Transfer',path(s,h,y)-drop,18.5,10,black)
    for h in (82,102):
        beam('Timing belt '+str(h),'Transfer',path(72,h,65)-drop,path(394,h,65)-drop,4,2,black)
    roller('Intake gearbox','Intake',path(72,92,-93)-drop,18,47,silver)
    roller('Feed motor','Transfer',path(256,92,-94)-drop,18,46,silver)
    for name,x,y,size in [('Control Hub',0,91,[140,39,72]),('Expansion Hub',0,-91,[140,39,72]),('Battery',-151,89,[85,44,46])]:
        add(name,'Electronics','Box',[x,y,84+size[2]/2],size,black,active=True,accuracy='Visual Placeholder',
            confidence='low',src='Photos 6,7,9 / packaging only',material='Electronics')
        add(name+' tray','Electronics','Box',[x,y,82],[size[0]+4,size[1]+3,4],orange)
        if name!='Battery':
            for j in range(8):
                add(name+' port '+str(j),'Electronics','Box',[-55+16*j,y,157],[10,15,3],silver if j<4 else orange)
    for k in (-1,1):
        for j,color in enumerate(['#A02432','#262631','#69549D','#F0E4DE']):
            x=-54+16*j
            cable(('L' if k==1 else 'R')+' loom '+str(j),[(x,k*91,158),(x,k*(101-j*3),183+j*3),
                  (-33,k*(100-j*4),201+j*3),(-88-j*4,k*(103-j*3),182),(-115,k*(98-j*4),130),
                  (-113,k*(98-j*4),77)],color)
        for j,color in enumerate(['#B32534','#161620']):
            cable(('L' if k==1 else 'R')+' power '+str(j),[(54-j*14,k*92,156),(68,k*(90-j*5),180),
                  (120,k*(91-j*5),164),(153,k*(98-j*5),123),(160,k*(97-j*5),72)],color)
    assert path(8,-4)[2]>3  # maintain floor clearance at the lower ramp edge
    assert path(0,0)[2]+(302-166)*math.tan(a)-4/math.cos(a)>70
    for n in nodes:
        if n.get('Part') and n['Part']['Accuracy']!='CAD Verified' and 'interface' not in n['Part']['Source']:
            assert abs(n['Position'][1])+n['Size'][1]/2<176.39,n['Name']
if stage>=3:
    first=len(nodes)
    add('Shooter','BioBuzz')
    station=457
    radius=38
    fw=path(station,70+radius)-drop
    roller('Flywheel','Shooter',fw,radius,76,black,'Flywheel',.19)
    for side,k in [('L',1),('R',-1)]:
        y=k*54
        corners=[(380,6),(481,7),(505,123),(478,157),(431,151),(383,102)]
        pts=[path(s,h,y) for s,h in corners]
        for j,(p,q) in enumerate(zip(pts,pts[1:]+pts[:1])):
            beam(side+' cage '+str(j),'Shooter',p,q,5,11,black,True)
        for j,(s,h) in enumerate([(384,102),(481,7),(478,157)]):
            beam(side+' rib '+str(j),'Shooter',path(s,h,y),path(station,108,y)-drop,5,11,black)
        roller(side+' bearing','Shooter',path(station,108,y)-drop,15,10,orange)
        roller(side+' spacer','Shooter',path(station,108,43*k)-drop,10,8,silver)
    for s,h in [(480,148),(435,141),(480,-1)]:
        roller('Bridge '+str(s)+' '+str(h),'Shooter',path(s,h),4,110,silver)
    roller('Shooter motor','Shooter',path(403,51,-94)-drop,18,73,silver)
    roller('Shooter drive shaft','Shooter',path(403,51,-95)-drop,4,96,silver)
    roller('Shooter end cap','Shooter',path(403,51,-125)-drop,18.5,12,black)
    roller('Shooter pulley 403','Shooter',path(403,51,-64)-drop,14,7,orange)
    pulley('Shooter pulley 457','Flywheel',-64,14,7,orange)
    pulley('Outboard flywheel hub','Flywheel',64,24,6,orange)
    for k in (-1,1):
        add('Flywheel flange '+str(k),'Flywheel','Cylinder',[0,0,39*k],[73,73,2],silver)
        add('Flywheel rim '+str(k),'Flywheel','Cylinder',[0,0,40.5*k],[63,63,1],black)
        for j in range(6):
            theta=j*math.tau/6
            add('Hub pin '+str(k)+' '+str(j),'Flywheel','Cylinder',[18*math.cos(theta),18*math.sin(theta),41.5*k],[4,4,2],silver)
        beam('Hood rail '+str(k),'Shooter',path(435,142,46*k),path(480,149,46*k),6,9,orange)
    for k in [-1,1]:
        beam('Flywheel belt '+str(k),'Shooter',path(403+10*k,51-10*k,-64)-drop,path(457+10*k,108-10*k,-64)-drop,4,2,black)
    # Gate rotates below the guide when open. Local origin is at the pivot.
    gate=add('Gate','Shooter','Box',path(348,-8),[7,68,66],orange,[0,angle,0],True,mass=.038,role='Gate')
    gate['Part']['Inertia'][1]=.001  # includes estimated servo drive reflected to pivot
    gate['Kind']='Group'
    bodies[-1]['Position']=[0,0,33]
    blade=add('Blade','Gate','Box',[0,0,33],[7,68,66],orange)
    roller('Gate shaft','Gate',[0,0,0],4,139,silver)
    add('Gate servo','Shooter','Box',path(348,-8,-82),[32,28,30],black,[0,angle,0])
    for n in nodes[first:]:
        if n.get('Part'): n['Part']['Source']='Onshape sketch 5 + photos 6,7,9'
    assert np.linalg.norm(path(394,92)-drop-fw)>radius+22 and len(bodies)<=1024


model=dict(Version=1,Units='mm',Nodes=nodes,Selected=root['Id'],Collisions=dict(Version=1,Mode='Balanced',Bodies=bodies),
           Drivetrain=dict(ChassisId=ids['Drivetrain'],Wheels=wheels,Enabled=False,Kind='Mecanum'))
print(len(nodes),'nodes',len(bodies),'colliders',sum(c['Enabled'] for c in bodies),'active',triangles,'triangles',cost/2**20,'MiB')
assert cost<96*2**20 and len(bodies)<=1024
meta=json.dumps(model,separators=(',',':')).encode()
data=struct.pack('<i',len(meta))+meta+struct.pack('<i',len(assets))+b''.join(struct.pack('<i',len(b))+b for b in assets.values())
Path('desktop/assets/BioBuzz.gz').write_bytes(gzip.compress(data,compresslevel=5,mtime=0))

