"""Stage 3 integration. Run at repo root after studio.ps1 -Mode Build. Requires psutil."""
import argparse
import copy
import json
import math
import shutil
import statistics
import subprocess
import time
from pathlib import Path

import psutil

parser = argparse.ArgumentParser()
parser.add_argument("project", type=Path, help="Unmodified Guangzhou1 project containing teleop.go")
parser.add_argument("profile", type=Path, help="Studio profile wired to the saved default")
parser.add_argument("--java", required=True)
parser.add_argument("--android", required=True, help="Path to android.jar")
parser.add_argument("--out", type=Path, default=Path(".build/stage3-results.json"))
parser.add_argument("--forward-stick-y", type=int, choices=(-1,1), default=-1,
                    help="Raw gamepad Y sign consumed as forward by the supplied OpMode")
args = parser.parse_args()
model_path = Path(".build/drive3.json")
subprocess.run([".build/PhysicsPlayground.exe", "--export-drive", model_path], check=True)
model = json.loads(model_path.read_text(encoding="utf-8-sig"))
spec = model["wiringSpec"]
host = "PhysicsHost/bin/Release/net10.0/win-x64/PhysicsHost.exe"
go = "org.firstinspires.ftc.teamcode.teleop.go"
probe = "fixture.DriveProbe"
report = {}


def child(*command):
    return subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8")


def request(p, **body):
    p.stdin.write(json.dumps(body)+"\n")
    p.stdin.flush()
    frame = json.loads(p.stdout.readline())
    assert frame.get("state") != "ERROR" and not frame.get("rejected"), frame.get("error")
    return frame


def launch(project):
    return child(args.java, "-Dfile.encoding=UTF-8", "-cp", ".build/classes;.build/lib/*;"+args.android,
                 "studio.Main", "serve", str(project.resolve()), str(args.profile.resolve()))


def start(p, mode, geometry=model, pose=(0, 0, 0)):
    r = request(p, cmd="init", className=mode, startPose=pose, **geometry)
    assert r["drivetrain"] == "READY" and r["physics"]["statics"] == 730
    request(p, cmd="start")


def step(p, n=1, **pad):
    for _ in range(n):
        r = request(p, cmd="step", gamepad1=pad)
        assert r["physics"]["ms"] == 20*r["tick"]
    return r


def summary(frame):
    f = frame["physics"]
    for m in f["motors"]:
        d = frame["hardware"][m["Name"]]
        assert abs(d["shaftEncoder"] - m["Angle"]*m["Ticks"]/math.tau) <= .501
        assert abs(d["shaftVelocity"] - m["Rpm"]*m["Ticks"]/60) < 1e-5
    return dict(ms=f["ms"], pose=frame["pose"], velocity=f["velocity"], angular=f["angular"],
                contacts=f["contacts"], constraints=f["constraints"], hits=f["hits"],
                imu=frame["hardware"]["imu"], odo=frame["hardware"]["odo"],
                wheels=[{k: m[k] for k in ("Name","Command","TargetRpm","Rpm","Torque","Load","Spin",
                                          "Slip","Current","Brake","Angle","Ticks")} for m in f["motors"]])


def directions():
    results = {}
    with launch(args.project) as p:
        for name, x, y, turn in [
            ("forward",1,0,0), ("back",-1,0,0), ("left",0,1,0), ("right",0,-1,0),
            ("frontLeft",1,1,0), ("frontRight",1,-1,0), ("rearLeft",-1,1,0), ("rearRight",-1,-1,0),
            ("ccw",0,0,1), ("cw",0,0,-1), ("mixed",1,0,1)]:
            start(p, go)
            f = step(p, 21, left_stick_y=args.forward_stick_y*x*.48, left_stick_x=-y*.48, right_stick_x=-turn*.4)
            result = results[name] = summary(f)
            dx, dy, yaw = (f["pose"][k] for k in ("xMm","yMm","headingRad"))
            print(name, round(dx,2), round(dy,2), round(yaw,4), flush=True)
            assert (x*dx>35 if x else abs(dx)<5)
            assert (y*dy>35 if y else abs(dy)<(50 if turn else 5))
            assert (turn*yaw>.15 if turn else abs(yaw)<.04)
            assert abs(result["imu"]["yaw"]-math.degrees(yaw))<.05
            assert abs(result["odo"]["x"]-dx)<1 and abs(result["odo"]["y"]-dy)<1
            assert all(w["Load"]>0 for w in result["wheels"])
            request(p,cmd="stop")
        for name,pose,pad,axis,limit in [("obstacle",[0,0,0],dict(left_stick_y=args.forward_stick_y*.65),"xMm",405),
                ("boundary",[0,1000,0],dict(left_stick_x=-.65),"yMm",1605)]:
            start(p,go,pose=pose)
            hits = set()
            for i in range(100):
                f = step(p,**pad)
                hits.update(f["physics"]["hits"])
                assert f["pose"][axis]<limit+10
            results[name] = dict(summary(f),allHits=sorted(hits))
            print(name,hits,f["pose"],flush=True)
            assert any(id.startswith("edge" if name=="boundary" else "fixed") for id in hits)
            assert f["pose"][axis]>limit-60
            request(p,cmd="stop")
    return results


def stop_test(p, coast):
    start(p,probe,pose=(0,850,0))
    step(p,20)
    pad = dict(dpad_down=True,left_bumper=coast)
    first = step(p,**pad)
    prev = first["pose"]
    samples = []
    distance = 0
    stable = 0
    for i in range(201):
        f = step(p,**pad) if i else first
        a = f["physics"]
        assert not a["hits"]
        loc = f["pose"]
        distance += math.hypot(loc["xMm"]-prev["xMm"],loc["yMm"]-prev["yMm"])
        prev = loc
        v = math.hypot(a["velocity"]["X"],a["velocity"]["Y"])
        w = a["angular"]["Z"]
        spin = [m["Spin"] for m in a["motors"]]
        samples.append(dict(ms=i*20,mm=distance,v=v,w=w,spin=spin,current=[m["Current"] for m in a["motors"]]))
        stable = stable+1 if v<.02 and abs(w)<.05 and max(map(abs,spin))<.5 else 0
        if stable==5:
            break
    print("FLOAT" if coast else "BRAKE",samples[-1],flush=True)
    assert stable==5 and samples[1]["v"]>.1
    assert all((amps==0)==coast for amps in samples[1]["current"])
    request(p,cmd="stop")
    return dict(ms=samples[-5]["ms"],mm=samples[-5]["mm"],samples=samples)


def api():
    with launch(Path("runtime/fixtures/stage3")) as p:
        brake = stop_test(p,False)
        coast = stop_test(p,True)
        assert brake["samples"][0]==coast["samples"][0]
        assert brake["ms"]<coast["ms"] and brake["mm"]<coast["mm"]
        custom = copy.deepcopy(model)
        custom["wiringSpec"]["bindings"][0]["ticksPerRevolution"] = 410
        start(p,probe,custom,pose=(0,850,0))
        mixed = step(p,15,right_bumper=True)
        assert [m["Brake"] for m in mixed["physics"]["motors"]]==[False,True,True,True]
        assert summary(mixed)["wheels"][0]["Ticks"]==410
        f = step(p,2,a=True)
        assert f["hardware"]["lf"]["encoder"]==0 and abs(f["physics"]["motors"][0]["Angle"])>1
        f = step(p,65,b=True)
        print("RTP",f["telemetry"],flush=True)
        assert all(abs(f["hardware"][n]["encoder"]-150)<=5 for n in ("lf","lb","rf","rb"))
        assert any("busy false" in line for line in f["telemetry"])
        pos = f["telemetry"]
        f = step(p,40,x=True)
        print("velocity",f["telemetry"],flush=True)
        assert not f["physics"]["hits"]
        assert all(abs(f["hardware"][n]["velocity"]-550)<80 for n in ("lf","lb","rf","rb"))
        assert not any(m["Enabled"] for m in step(p,2,y=True)["physics"]["motors"])
        request(p,cmd="stop")
    return dict(brake=brake,coast=coast,position=pos,velocity=f["telemetry"],mixed=summary(mixed))

def bench():
    bindings = {b["nodeId"]: b for b in spec["bindings"] if b["enabled"]}
    mounts = []
    for w in spec["drivetrain"]["wheels"]:
        b = bindings[w["nodeId"]]
        mounts.append(dict(Name=b["hardwareName"],Id=b["nodeId"],Direction=b["direction"],
                           Ticks=b["ticksPerRevolution"]))
    base = json.loads(spec["rig"])
    result = {}
    for name, count, mass, lift, power in [
            ("single",1,8,0,.45),("pair",2,8,0,.45),("four",4,8,0,.45),
            ("heavy",4,16,0,.45),("air",4,8,.1,.45),("low",4,8,0,.20)]:
        rig = copy.deepcopy(base)
        rig["Chassis"]["Mass"] = mass
        rig["Chassis"]["Position"]["Z"] += lift
        with child(host,"drive") as p:
            request(p,Rig=rig,Mounts=mounts,Start=[-850,960,0])
            commands = [dict(Power=power*b["Direction"] if i<count else 0,Enabled=True,Brake=False)
                        for i,b in enumerate(mounts)]
            for i in range(15):
                a = request(p,Seq=i+1,AtMs=20*i,Commands=commands)
                if i==2 and lift:
                    assert all(m["Load"]==0 and abs(m["Spin"])>8 for m in a["motors"])
                    result["flight"] = a
            assert all(m["Load"]>0 for m in a["motors"]) and not a["hits"]
            assert sum(abs(m["Duty"])>0 for m in a["motors"])==count
            result[name] = a
            print(name, a["velocity"], a["motors"][0]["Rpm"],flush=True)
    def avg(case,k):
        return statistics.mean(abs(m[k]) for m in result[case]["motors"])
    assert avg("four","Rpm")>avg("heavy","Rpm") and avg("four","Torque")<avg("heavy","Torque")
    assert avg("low","Rpm")<avg("four","Rpm")
    # Exercise the catalog in a private copy, leaving the active application's settings alone.
    isolated = Path(".build/stage3-motor-catalog")
    isolated.mkdir(exist_ok=True)
    for file in Path(host).parent.iterdir():
        if file.is_file():
            shutil.copy2(file,isolated/file.name)
    catalog = isolated/"motors.json"
    settings = json.loads(catalog.read_text(encoding="utf-8"))
    settings.update(Voltage=9,ByName={mounts[0]["Name"]:"estimated-13"})
    catalog.write_text(json.dumps(settings),encoding="utf-8")
    with child(str(isolated/Path(host).name),"drive") as p:
        request(p,Rig=base,Mounts=mounts,Start=[0,0,0])
        commands = [dict(Power=.45*b["Direction"],Enabled=True,Brake=False) for b in mounts]
        for i in range(15):
            a = request(p,Seq=i+1,AtMs=20*i,Commands=commands)
        motors = a["motors"]
        assert motors[0]["Model"]=="estimated-13" and motors[1]["Model"]=="estimated-19"
        assert motors[0]["FreeRpm"]>motors[1]["FreeRpm"] and motors[1]["Voltage"]==9
        assert abs(motors[1]["Rpm"])<abs(result["four"]["motors"][1]["Rpm"])
        result["catalog"] = a
    return result


def stats(values):
    return dict(mean=statistics.mean(values),p95=sorted(values)[math.ceil(len(values)*.95)-1],peak=max(values))


def performance():
    # Record engine step times in a separate direct run. Neither Java nor replay
    # includes nondeterministic wall time in the state passed to WPF.
    rig = json.loads(spec["rig"])
    mounts = [dict(Name=b["hardwareName"],Id=b["nodeId"],Direction=b["direction"])
              for b in spec["bindings"] if b["enabled"] and b["nodeId"] in {w["Id"] for w in rig["Wheels"]}]
    times, latencies, contacts, constraints = [], [], [], []
    with child(host,"drive") as p:
        request(p,Rig=rig,Mounts=mounts,Start=[0,0,0])
        for i in range(1100):
            commands = [dict(Power=.45*b["Direction"]*sign,Brake=True,Enabled=True)
                        for b,sign in zip(mounts,[-1,-1,1,1])]
            t0 = time.perf_counter()
            a = request(p,Seq=i+1,AtMs=i*20,Commands=commands)
            elapsed = 1000*(time.perf_counter()-t0)
            if i>=100:
                times.extend(a["micros"])
                latencies.append(elapsed)
                contacts.append(a["contacts"])
                constraints.append(a["constraints"])
                assert not a["hits"] and abs(a["angular"]["Z"])>1
    with launch(args.project) as p:
        start(p,go)
        step(p,40,right_stick_x=.45)
        jvm = psutil.Process(p.pid)
        worker, = [c for c in jvm.children() if c.name().lower()=="physicshost.exe"]
        def cpu(proc):
            c = proc.cpu_times()
            return c.user+c.system
        initial = cpu(worker)
        total = cpu(jvm)
        start_time = time.perf_counter()
        rtt, lag, rss = [], [], []
        for i in range(500):
            deadline = start_time+(i+1)*.02
            time.sleep(max(0,deadline-time.perf_counter()))
            t0 = time.perf_counter()
            a = step(p,right_stick_x=.45)
            end = time.perf_counter()
            lag.append(1000*(end-deadline))
            rtt.append(1000*(end-t0))
            rss.append(worker.memory_info().rss/1048576)
            assert a["physics"]["contacts"]>0 and abs(a["physics"]["angular"]["Z"])>1
        elapsed = time.perf_counter()-start_time
        data = dict(seconds=elapsed,physicsHz=2000/elapsed,controlHz=500/elapsed,
                    hostCpuPercentOfOneCore=100*(cpu(worker)-initial)/elapsed,
                    javaCpuPercentOfOneCore=100*(cpu(jvm)-total)/elapsed,hostMiB=stats(rss),
                    stepUs=stats(times),directRoundTripMs=stats(latencies),javaRoundTripMs=stats(rtt),
                    completionLagMs=stats(lag),overPeriod=sum(ms>20 for ms in lag),
                    constraints=stats(constraints),contacts=stats(contacts))
        print(data,flush=True)
        assert min(contacts)>0 and data["stepUs"]["p95"]<5000
        # Terminate ONLY the test's own child. Java must surface a fault, never
        # resume planar motion when its source of physics state disappears.
        worker.kill()
        worker.wait(5)
        p.stdin.write('{"cmd":"step"}\n')
        p.stdin.flush()
        failure = json.loads(p.stdout.readline())
        assert failure["state"]=="ERROR" and "PhysicsHost" in failure["error"],failure.get("error")
        data["disconnect"] = failure["error"]
    with subprocess.Popen([host,"drive"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE,encoding="utf-8") as p:
        request(p,Rig=rig,Mounts=mounts,Start=[0,0,0])
        _, err = p.communicate(json.dumps(dict(Seq=1,AtMs=-20,Commands=commands))+"\n",timeout=5)
        assert p.returncode!=0 and "Expired" in err
        data["expired"] = err.splitlines()[0]
    return data


for section,run in [("api",api),("bench",bench),("directions",directions),("performance",performance)]:
    report[section] = run()
    args.out.write_text(json.dumps(report,indent=2),encoding="utf-8")
print("PASS Stage 3",args.out)
