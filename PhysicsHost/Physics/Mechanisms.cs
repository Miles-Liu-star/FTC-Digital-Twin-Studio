using System.Numerics;
using BepuPhysics.Constraints;
using static System.Numerics.Vector3;

namespace PhysicsHost.Physics;

internal sealed record Component(string Id, string? Role, Vector3 Position, Vector3 Offset, Vector3 Size,
    Quaternion Rotation, bool Cylinder, float Mass, double Inertia, bool Bound, int Direction)
{
    internal ColliderSpec Shape() => new() { Kind=Cylinder ? Geometry.Cylinder : Geometry.Box,
        Size=Size, Offset=Position+Offset, Rotation=Rotation };
}
internal sealed record Piece(string Id, Vector3 Position, Vector3 Velocity, float Radius=.0357f,
    float Mass=.045f, float Friction=1.3f, float Restitution=.08f, bool World=false);
// Optional practice target. Only an explicitly supplied downward crossing rule scores.
internal sealed record TargetPlane(Vector3 Center,float Radius);
internal sealed record MechanismSpec(Component[] Parts, Piece[]? Pieces, TargetPlane? Goal=null);
internal sealed record Input(string Id, double Power, double? Rpm=null, bool Brake=true, bool Enabled=true);
internal sealed record AxisSample(string Id,string Role,double Angle,double Rpm,double Current,double Torque,double Load);
internal sealed record PieceSample(string Id,string State,Vector3 Position,Vector3 Velocity,float Radius,Quaternion Rotation);

internal sealed partial class RigidWorld
{
    private sealed class Rotor(Component part)
    {
        internal readonly Component Part=part;
        internal readonly MotorType Motor=part.Role=="Flywheel" ? new(12,6000,.115,10,.35,.0000016,1,28) : new(12,6000,.115,10,.35,.0000016,8,224);
        internal double Angle,Speed,Torque,Current,Load;
        internal Input Command=new(part.Id,0,Enabled:false);
        internal bool Gate=>Part.Role=="Gate";
        internal bool Passive=>(Part.Role is "Follower" or "Transfer") && !Part.Bound;
        internal double Inertia=>Part.Inertia+(Passive || Gate ? 0 : Motor.Reflected);
    }
    private readonly Dictionary<string,Rotor> rotors=new();
    private readonly Dictionary<string,string> phase=new();
    private Piece[] pieces=[];
    private readonly Dictionary<string,Vector3> previousBall=new();
    private readonly Dictionary<string,float> exits=new();
    public IReadOnlyDictionary<string,float> Exits=>exits;
    public AxisSample[] Axes => rotors.Values.Select(r=>new AxisSample(r.Part.Id,r.Part.Role!,
        r.Angle,r.Speed*60/Math.Tau,r.Current,r.Torque,r.Load)).ToArray();
    public PieceSample[] Pieces => pieces.Select(p=>{
        var state=Read(p.Id);
        return new PieceSample(p.Id,phase[p.Id],state.Position,state.LinearVelocity,p.Radius,state.Rotation);
    }).ToArray();

    private BodySpec ChassisBody(ChassisSpec chassis)
    {
        var body=chassis.Body();
        if (rig?.Mechanism is not {} spec) return body;
        var fixedParts=spec.Parts.Where(p=>p.Role==null).Select(p=>p.Shape()).ToArray();
        return body with { Collider=new() { Kind=Geometry.Compound,Children=fixedParts },Mask=1|4,Friction=.8f };
    }

    private void InstallMechanisms()
    {
        if (rig?.Mechanism is not {} spec) return;
        var c=rig.Chassis;
        foreach (var p in spec.Parts.Where(p=>p.Role!=null))
        {
            var r=new Rotor(p);
            if (p.Direction is not (1 or -1) || p.Inertia<=0 || (r.Gate ? p.Cylinder : !p.Cylinder) ||
                (!r.Gate && Math.Abs(Transform(UnitZ,p.Rotation).Y-1)>.001f))
                throw new ArgumentException("Invalid BioBuzz spindle "+p.Id);
            rotors.Add(p.Id,r);
            var inertia=(float)r.Inertia;
            var transverse=inertia/2+p.Mass*p.Size.Z*p.Size.Z/12;
            Add(new(p.Id) { Position=c.Position+Transform(p.Position,c.Rotation), Rotation=c.Rotation,
                Mass=p.Mass, Group=2,Mask=1|4,Friction=r.Gate ? .45f : 3,
                Collider=p.Shape() with { Offset=p.Offset },
                Inertia=new(transverse,inertia,transverse) });
        }
        pieces=spec.Pieces??[];
        if (pieces.Length>64) throw new ArgumentException("Too many pieces");
        foreach (var p in pieces)
        {
            if (!(p.Radius>.001f && p.Radius<.3f)) throw new ArgumentException("Invalid game piece");
            Add(new(p.Id) { Position=p.World ? p.Position : c.Position+Transform(p.Position,c.Rotation),
                LinearVelocity=p.World ? p.Velocity : Transform(p.Velocity,c.Rotation),
                Group=4,Mass=p.Mass,Friction=p.Friction,Restitution=p.Restitution,
                Collider=new() { Kind=Geometry.Sphere,Size=new(2*p.Radius) } });
        }
        AttachMechanisms();
    }

    private void AttachMechanisms()
    {
        if (rig?.Mechanism==null) return;
        var c=rig.Chassis;
        Rotor? belt=null;
        foreach (var r in rotors.Values)
        {
            r.Angle=r.Speed=r.Torque=r.Current=r.Load=0;
            r.Command=new(r.Part.Id,0,Enabled:false);
            var handle=objects[r.Part.Id].Body;
            simulation.Solver.Add(objects[c.Id].Body,handle,new Hinge {
                LocalOffsetA=r.Part.Position-c.Center, LocalHingeAxisA=UnitY, LocalHingeAxisB=UnitY,
                SpringSettings=new(120,1) });
            // Equal pulleys, torque-limited belt. A separately wired transfer starts its own belt.
            if (r.Gate || r.Part.Role=="Flywheel") continue;
            if (r.Part.Role=="Intake" || r.Part.Bound) belt=r;
            else if (belt!=null)
                simulation.Solver.Add(objects[belt.Part.Id].Body,handle,new AngularAxisMotor {
                    LocalAxisA=UnitY, TargetVelocity=0,Settings=new MotorSettings(1.8f,.00001f) });
        }
        exits.Clear();
        foreach (var p in pieces) {
            phase[p.Id]="Field";
            previousBall[p.Id]=Read(p.Id).Position;
        }
    }

    public void SetMechanisms(Input[] commands)
    {
        foreach (var u in commands) {
            if (!(Math.Abs(u.Power)<=1) || !rotors.TryGetValue(u.Id,out var r) || r.Passive)
                throw new ArgumentException("Invalid actuator command "+u.Id);
            r.Command=u;
        }
    }

    private void ApplyMechanisms()
    {
        if (rotors.Count==0) return;
        var body=Read(rig!.Chassis.Id);
        var axis=Transform(UnitY,body.Rotation);
        foreach (var r in rotors.Values)
        {
            var u=r.Command;
            var m=r.Motor;
            var duty=u.Power*r.Part.Direction;
            if (u.Rpm is double targetRpm) {
                double request=targetRpm*r.Part.Direction*Math.Tau/60;
                duty=Math.Clamp((request+.7*(request-r.Speed))/m.FreeSpeed,-1,1);
            }
            if (r.Gate)
            {
                var target=u.Enabled ? -Math.Clamp(duty,0,1)*Math.PI/2 : 0;
                r.Torque=Math.Clamp(10*(target-r.Angle)-.14*r.Speed,-2.5,2.5);
            }
            else
            {
                r.Current=u.Enabled && (duty!=0 || u.Brake) ?
                    Math.Clamp((12*duty-m.BackEmf*r.Speed)/m.Resistance,-m.StallCurrent,m.StallCurrent) : 0;
                var drag=(r.Passive ? .0005 : m.FreeCurrent*m.TorquePerAmp)*Math.Tanh(r.Speed/2);
                r.Torque=m.TorquePerAmp*r.Current-drag;
                if (duty==0 || !u.Enabled) {
                    var stop=Math.Abs(r.Speed)*r.Inertia/Dt;
                    r.Torque=Math.Clamp(r.Torque,-stop,stop);
                }
            }
            var moment=axis*(float)r.Torque;
            ApplyTorque(r.Part.Id,moment);
            ApplyTorque(body.Id,-moment);
        }
    }

    private void MeasureMechanisms()
    {
        if (rotors.Count==0) return;
        var body=Read(rig!.Chassis.Id);
        var axis=Transform(UnitY,body.Rotation);
        foreach (var r in rotors.Values)
        {
            var state=Read(r.Part.Id);
            var q=Quaternion.Conjugate(body.Rotation)*state.Rotation;
            r.Angle+=Math.IEEERemainder(2*Math.Atan2(q.Y,q.W)-r.Angle,Math.Tau);
            var omega=Dot(state.AngularVelocity-body.AngularVelocity,axis);
            r.Load=r.Torque-r.Inertia*(omega-r.Speed)/Dt;
            r.Speed=omega;
        }
        foreach (var p in pieces)
        {
            var v=Read(p.Id).LinearVelocity;
            var pos=Read(p.Id).Position;
            var last=previousBall[p.Id];
            previousBall[p.Id]=pos;
            if (phase[p.Id]=="Scored") continue;
            if (rig.Mechanism?.Goal is {} goal && last.Z>goal.Center.Z && pos.Z<=goal.Center.Z &&
                Distance(Vector3.Lerp(last,pos,(last.Z-goal.Center.Z)/(last.Z-pos.Z)),goal.Center)+p.Radius<=goal.Radius) {
                phase[p.Id]="Scored";
                continue;
            }
            bool intake=false,feed=false,gate=false,ground=false,fly=false,supported=false;
            foreach (var c in points) {
                if (c.Depth<0 || c.A!=p.Id && c.B!=p.Id) continue;
                var other=c.A==p.Id ? c.B : c.A;
                ground|=other=="floor";
                supported|=other==body.Id;
                fly|=rotors.TryGetValue(other,out var rotor) && rotor.Part.Role=="Flywheel";
                if (!rotors.TryGetValue(other,out var r)) continue;
                intake|=r.Part.Role=="Intake";
                gate|=r.Gate;
                feed|=r.Part.Role is "Transfer" or "Follower";
            }
            if (fly) { phase[p.Id]="Launching"; continue; }
            if (phase[p.Id]=="Launching" && !supported && !ground && !feed) {
                phase[p.Id]="Airborne";
                exits[p.Id]=v.Length();
                continue;
            }
            phase[p.Id]=gate ? "Stored" : feed ? "In Transfer" : intake ?
                (Dot(v-body.LinearVelocity,Transform(UnitX,body.Rotation))<-.01f ? "Intaking" : "Intake Contact") :
                ground ? "Field" : phase[p.Id]=="Stored" ? "In Transfer" : phase[p.Id];
        }
    }
}
