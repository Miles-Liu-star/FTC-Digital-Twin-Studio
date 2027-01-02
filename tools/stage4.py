"""Studio Stage 4 integration tests. Run after studio.ps1 -Mode Build."""
import argparse
import json
import math
import statistics
import subprocess
import time
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("project", type=Path)
parser.add_argument("profile", type=Path)
parser.add_argument("--java", required=True)
parser.add_argument("--android", required=True)
parser.add_argument("--recording", type=Path, help="Optional StudioSmoke --stage4 recording for the factory field")
parser.add_argument("--out", type=Path, default=Path(".build/stage4.json"))
args = parser.parse_args()
scratch = Path(".build/stage4")
scratch.mkdir(exist_ok=True)
app = ".build/PhysicsPlayground.exe"
host = "PhysicsHost/bin/Release/net10.0/win-x64/PhysicsHost.exe"
go = "org.firstinspires.ftc.teamcode.teleop.go"
pose = [0,850,0]
report = {}


def export(flag, *params):
    target = scratch / (flag+".json")
    subprocess.run([app,"--bio-"+flag,*params,target], check=True)
    return json.loads(target.read_text(encoding="utf-8-sig"))


def request(p, **body):
    p.stdin.write(json.dumps(body)+"\n")
    p.stdin.flush()
    frame = json.loads(p.stdout.readline())
    assert frame.get("state") != "ERROR" and not frame.get("rejected"), frame.get("error")
    return frame


def child(*cmd):
    return subprocess.Popen(cmd, stdin=-1, stdout=-1, encoding="utf-8")


def stats(values):
    x = sorted(values)
    return dict(n=len(x),mean=statistics.mean(x),p95=x[math.ceil(.95*len(x))-1],peak=x[-1])


def vec(x=0,y=0,z=0):
    return dict(X=x,Y=y,Z=z)


def ball(x=.35,v=-.2,z=.0357):
    return dict(Position=vec(x,0,z-.048),Velocity=vec(v),Radius=.0357,Mass=.045,Friction=1.3,Restitution=.08)


def ramp(s):
    return ball(.302-.883*s+.4695*.035,0,.003+.4695*s+.883*.035-.0028)


def axis(f,role="Flywheel"):
    return next(a for a in f["axes"] if a["Role"]==role)


def events(fs,k=0):
    rows=[]
    for f in fs:
        b=f["pieces"][k]
        if not rows or rows[-1]["state"]!=b["State"] or f is fs[-1]:
            rows.append(dict(ms=f["ms"],state=b["State"],xyz=b["Position"],v=b["Velocity"]))
    return rows


def states(fs,k=0):
    return {f["pieces"][k]["State"] for f in fs}


def run(rig, balls, n, feed=lambda i:0, fire=999, power=lambda i:0, drive=(0,0,0,0), goal=None, transfer=None):
    spec=rig["Mechanism"]
    spec["Pieces"]=[dict(b,Id="ball"+str(i)) for i,b in enumerate(balls)]
    spec["Goal"]=goal
    mounts=[dict(Name=str(i),Id=w["Id"],Direction=1) for i,w in enumerate(rig["Wheels"])]
    with child(host,"drive") as p:
        frames=[request(p,Rig=rig,Mounts=mounts,Start=pose)]
        for i in range(n):
            commands=[dict(Power=u,Enabled=True,Brake=True) for u in drive]
            outputs={"Intake":feed(i),"Gate":int(i>=fire),"Flywheel":power(i)}
            if transfer is not None:
                outputs["Transfer"]=transfer(i)
            inputs=[dict(Id=a["Id"],Power=outputs[a["Role"]],Enabled=True,Brake=True)
                    for a in frames[0]["axes"] if a["Role"] in outputs]
            f=request(p,Seq=i+1,AtMs=i*20,Commands=commands,Inputs=inputs)
            assert f["ms"]==20*(i+1) and len(f["micros"])==4 and len(f["axes"])==11
            assert all(math.isfinite(a["Rpm"]) and abs(a["Rpm"])<7000 for a in f["axes"])
            frames.append(f)
    return frames


def bench(rig):
    results={}
    for name,signs in [("forward",[1,1,1,1]),("left",[-1,1,1,-1]),("ccw",[-1,-1,1,1])]:
        f=run(rig,[],21,drive=[.55*s for s in signs])[-1]
        loads=[m["Load"] for m in f["motors"]]
        results[name]=dict(position=f["position"],yaw=f["yaw"],loads=loads,mass=f["mass"])
        print(name,results[name],flush=True)
        assert min(loads)>0 and dict(forward=f["position"]["X"],left=f["position"]["Y"]-.85,ccw=f["yaw"])[name]>.04
    report["A"]=results
    off=run(rig,[ball()],40)
    b=run(rig,[ball()],40,lambda i:1 if i<14 else -1)
    minimum=lambda fs:min(f["pieces"][0]["Position"]["X"] for f in fs)
    report["B"]=dict(motorOffMinX=minimum(off),minX=minimum(b),events=events(b))
    assert minimum(off)>.28 and minimum(b)<.22 and states(b)>={"Intaking","In Transfer","Intake Contact"}
    assert b[-1]["pieces"][0]["Position"]["X"]>.4
    c=run(rig,[ramp(.22),ramp(.12)],80,lambda i:.8 if i<40 else -.8)
    held=[axis(f,"Intake") for f in c[22:40]]
    gap=min(math.dist(*[list(p["Position"].values()) for p in f["pieces"]]) for f in c)
    report["C"]=dict(events=[events(c,k) for k in range(2)],minDistance=gap,
        running=axis(c[4],"Intake"),blocked=held[-1],reversed=axis(c[56],"Transfer"))
    print("C",gap,held[-1],flush=True)
    assert gap>.069 and "Stored" in states(c) and all(a["Current"]>4 for a in held)
    assert all(p["State"]=="Field" and p["Position"]["X"]>.4 for p in c[-1]["pieces"])
    # Independent transfer motor, without power to intake.
    tr=next(p for p in rig["Mechanism"]["Parts"] if p["Role"]=="Transfer")
    tr["Bound"]=True
    split=run(rig,[ramp(.15)],35,transfer=lambda i:.8)
    tr["Bound"]=False
    assert "Stored" in states(split) and axis(split[6],"Transfer")["Rpm"]>150
    assert abs(axis(split[6],"Intake")["Rpm"])<10
    report["C"]["separateDrive"]=dict(intake=axis(split[6],"Intake"),transfer=axis(split[6],"Transfer"),
                                      events=events(split))
    d=run(rig,[],340,power=lambda i:.8 if i<200 else 0)
    rpm=[axis(f)["Rpm"] for f in d]
    report["D"]={str(i*20):axis(d[i]) for i in (0,1,10,50,100,180,200,210,250,300,340)}
    assert 0<rpm[1]<rpm[10]<rpm[50]<rpm[180] and abs(rpm[200]-rpm[180])<25 and abs(rpm[-1])<100
    report["E"]={}
    for duty in (.38,.8):
        e=run(rig,[ball()],142,lambda i:1,80,lambda i:duty)
        k=next(i for i,f in enumerate(e) if f["exits"])
        drop=axis(e[k-2])["Rpm"]-axis(e[k])["Rpm"]
        vz=lambda i:e[i]["pieces"][0]["Velocity"]["Z"]
        gravity=(vz(k+5)-vz(k))/.1
        speed=e[-1]["exits"]["ball0"]
        print("E",duty,speed,drop,gravity,flush=True)
        report["E"][str(duty)]=dict(speed=speed,drop=drop,preContact=axis(e[k-2]),release=axis(e[k]),
            gravity=gravity,events=events(e))
        assert -10<gravity<-9.6 and drop>100 and "Airborne" in states(e)
        if duty==.38:
            assert e[-1]["pieces"][0]["State"]=="Field"
            low=speed
        else:
            assert speed>low*1.5
    f=run(rig,[ball(),ball(.51,-.32)],125,lambda i:1,80,lambda i:.55)
    assert len(f[-1]["exits"])==2 and all(states(f,i)>={"Intaking","In Transfer","Airborne"} for i in range(2))
    report["F"]=dict(events=[events(f,k) for k in range(2)],exits=f[-1]["exits"],
        physicsUs=stats(t for frame in f[1:] for t in frame["micros"]),
        warmUs=stats(t for frame in f[11:] for t in frame["micros"]),
        contacts=stats(frame["contacts"] for frame in f),constraints=stats(frame["constraints"] for frame in f))
    # Explicit practice plane, crossed downwards on the low power shot.
    goal=dict(Center=vec(-1.3,.85,.125),Radius=.25)
    scored=run(rig,[ball()],115,lambda i:1,80,lambda i:.38,goal=goal)
    assert scored[-1]["pieces"][0]["State"]=="Scored"
    report["practice"]=dict(goal=goal,crossing=events(scored)[-2])


def java(flag,world=False):
    start_pose=pose
    if flag=="official":
        with args.recording.open(encoding="utf-8-sig") as stream:
            recorded=json.loads(stream.readline())
        assert recorded["className"]==go and len(recorded["groundPieces"])==4
        start_pose=recorded["startPose"]
        model={key:recorded[key] for key in ("bodies","wiringSpec","groundPieces")}
    else:
        model=export(flag,args.profile)
    if world:
        # Match a stationary field editor ball, with no optional test feed.
        rig=json.loads(model["wiringSpec"]["rig"])
        rig["Mechanism"]["Pieces"]=None
        model["wiringSpec"]["rig"]=json.dumps(rig)
        model["groundPieces"]=[dict(Id="node-4",World=True,Position=vec(.49,.85,.0357),
                                    Radius=.0357,Mass=.045,Friction=1.3,Restitution=.08)]
    with child(args.java,"-Dfile.encoding=UTF-8","-cp",".build/classes;.build/lib/*;"+args.android,
               "studio.Main","serve",str(args.project.resolve()),str(args.profile.resolve())) as p:
        init=request(p,cmd="init",className=go,startPose=start_pose,**model)
        assert init["drivetrain"]=="READY" and init["physics"]["statics"]==730
        request(p,cmd="start")
        frames=[]
        elapsed=[]
        errors=[]
        for i in range(165):
            start=time.perf_counter()
            reply=request(p,cmd="step",gamepad1=dict(right_trigger=1 if i<90 else 0,left_bumper=i>=90,
                          left_stick_y=.32 if world and i<24 else 0))
            elapsed.append((time.perf_counter()-start)*1000)
            f=reply["physics"]
            frames.append(f)
            assert f["ms"]==20*reply["tick"] and len(f["pieces"])==(5 if flag=="official" else 1)
            motor=reply["hardware"]["smallshooter"]
            a=axis(f)
            errors.append(abs(motor["shaftVelocity"]-a["Rpm"]*28/60))
            assert abs(motor["shaftEncoder"]-a["Angle"]*28/math.tau)<=.501
        request(p,cmd="stop")
    ev=events(frames)
    print(flag,world,[(x["ms"],x["state"]) for x in ev],frames[-1]["exits"],max(errors),flush=True)
    assert max(errors)<1e-5 and len(frames[-1]["exits"])==1
    assert states(frames)>={"Field","Intaking","In Transfer","Stored","Airborne"}
    assert axis(frames[105],"Gate")["Angle"]<-1.4
    if world:
        assert frames[0]["pieces"][0]["Id"]=="node-4" and abs(ev[0]["xyz"]["X"]-.49)<.001
        assert frames[30]["position"]["X"]>.14
    return dict(events=ev,exits=frames[-1]["exits"],ms=frames[-1]["ms"],maxEncoderVelocityError=max(errors),
                stepRttMs=stats(elapsed),
                chassis600ms=frames[29]["position"],gate=axis(frames[105],"Gate"),
                flywheel=axis(frames[89]),intake=axis(frames[19],"Intake"))


def reverse_and_reset():
    model=export("wired",args.profile)
    with child(args.java,"-Dfile.encoding=UTF-8","-cp",".build/classes;.build/lib/*;"+args.android,
               "studio.Main","serve",str(args.project.resolve()),str(args.profile.resolve())) as p:
        request(p,cmd="init",className=go,startPose=pose,**model)
        request(p,cmd="start")
        samples=[request(p,cmd="step",gamepad1=dict(right_trigger=int(i<18),left_trigger=int(i>=18)))
                 ["physics"] for i in range(55)]
        request(p,cmd="stop")
    assert states(samples)>={"Intaking","In Transfer","Intake Contact"}
    assert axis(samples[36],"Intake")["Rpm"]<-100 and samples[-1]["pieces"][0]["Position"]["X"]>.4
    report["goReverse"]=dict(events=events(samples),reversed=axis(samples[36],"Intake"))
    rig=export("rig")
    rig.update(BioTest=6,Power=.55,CaptureStep=0)
    with child(host,"mecanum") as p:
        def send(line):
            p.stdin.write(line+"\n")
            p.stdin.flush()
            return json.loads(p.stdout.readline())
        p.stdin.write(json.dumps(rig)+"\n")
        results=[]
        for repeat in range(2):
            if repeat:
                f=send("reset")
                assert f["Steps"]==0 and not f["Exits"] and all(a["Rpm"]==0 for a in f["Axes"])
            for _ in range(94):
                f=send("run")
            assert f["Steps"]==376 and len(f["Exits"])==2
            results.append(f["Exits"])
    assert results[0]==results[1]
    report["reset"]=results
    print("PASS go RT/LT and dual shot reset", results,flush=True)


if __name__=="__main__":
    reverse_and_reset()
    report["go"]=java("wired")
    report["goSwapField"]=java("swap",True)
    if args.recording:
        report["goOfficial"]=java("official")
    bench(export("rig"))
    args.out.write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
    print("PASS BioBuzz Stage 4",args.out)
