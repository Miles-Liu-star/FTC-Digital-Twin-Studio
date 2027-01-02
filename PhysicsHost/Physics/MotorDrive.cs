using System.Numerics;
using System.Text.Json;

namespace PhysicsHost.Physics;

internal sealed record MotorType(double NominalVoltage, double FreeRpm, double StallTorque, double StallCurrent,
    double FreeCurrent, double Inertia, double GearRatio, double Ticks)
{
    public double Resistance => NominalVoltage/StallCurrent;
    public double FreeSpeed => FreeRpm*Math.Tau/60/GearRatio;
    public double TorquePerAmp => GearRatio*StallTorque/StallCurrent;
    public double BackEmf => (NominalVoltage-FreeCurrent*Resistance)/FreeSpeed;
    public double Reflected => Inertia*GearRatio*GearRatio;
}

internal sealed record MotorCatalog(double Voltage,string Default,Dictionary<string,string> ByName,
    Dictionary<string,MotorType> Types)
{
    public static MotorCatalog Load() => JsonSerializer.Deserialize<MotorCatalog>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"motors.json")))!;
}

internal sealed record Mount(string Name,string Id,int Direction,double? Ticks);
internal sealed record Command(double Power,bool Brake,bool Enabled,double? Speed = null,bool Regulate = false);
internal sealed record Shaft(string Name,string Id,string Model,double Voltage,double Ticks,double FreeRpm,double Command,
    double Duty,double TargetRpm,double Rpm,double Angle,double Torque,double Current,double LoadTorque,
    double Spin,double Load,double Slip,double Friction,bool Brake,bool Enabled);

internal sealed class MotorDrive
{
    private sealed class Axis(Mount link, WheelSpec wheel, MotorType type, string model)
    {
        public readonly Mount Link = link;
        public readonly WheelSpec Wheel = wheel;
        public readonly MotorType Type = type;
        public readonly string Model = model;
        public int Sign => Wheel.Direction * Link.Direction;
        public double Angle, Speed, Duty, Torque, Current, Target, LoadTorque, Integral;
        public Quaternion Previous = Quaternion.Identity;
        public Command Request = new(0,false,false);
    }

    private readonly Axis[] axes;
    private readonly double voltage;
    private readonly string chassis;
    public MotorDrive(MecanumRig rig,Mount[] mounts,MotorCatalog catalog)
    {
        if (mounts.Length!=4 || rig.Wheels.Length!=4 || mounts.Select(m=>m.Name).Distinct().Count()!=4 ||
            mounts.Select(m=>m.Id).Distinct().Count()!=4 || !(catalog.Voltage is > 0 and <= 30))
            throw new ArgumentException("Invalid drive bindings or bus voltage");
        voltage = catalog.Voltage;
        chassis = rig.Chassis.Id;
        axes = mounts.Select(m=>{
            var w = rig.Wheels.Single(w=>w.Id==m.Id);
            string key = catalog.ByName.GetValueOrDefault(m.Name,catalog.Default);
            var t = catalog.Types[key];
            if (m.Direction is not (1 or -1) || !(t.NominalVoltage>0 && t.StallCurrent>t.FreeCurrent &&
                t.FreeCurrent>=0 && t.StallTorque>0 && t.Inertia>0 && t.GearRatio>0 && t.FreeSpeed>0 &&
                t.Ticks>0 && (m.Ticks??t.Ticks)>0)) throw new ArgumentException("Invalid motor parameters: "+key);
            return new Axis(m,w,t,key);
        }).ToArray();
    }

    // A reflected flywheel adds axial inertia and half as much about each transverse axis.
    public float Reflected(string id) => (float)axes.Single(a=>a.Wheel.Id==id).Type.Reflected;
    public void Reset()
    {
        foreach (var a in axes)
        {
            a.Integral = a.Angle = a.Speed = a.Duty = a.Torque = a.Current = a.Target = a.LoadTorque = 0;
            a.Previous = Quaternion.Identity;
            a.Request = new(0,false,false);
        }
    }

    // Test stand inputs are wheel-frame requests, independent of the OpMode protocol.
    public void Test(double[] powers,bool brake) =>
        Set(axes.Select((a,i)=>new Command(.55*powers[i]*a.Link.Direction,brake,true)).ToArray());

    public void Set(Command[] commands)
    {
        if (commands.Length!=axes.Length) throw new ArgumentException("Four ordered commands required");
        for (int i=0;i<axes.Length;i++)
        {
            var cmd = commands[i];
            if (!(Math.Abs(cmd.Power)<=1)) throw new ArgumentException("Invalid duty");
            axes[i].Request = cmd;
        }
    }

    public void Apply(RigidWorld world)
    {
        var baseRate = world.Read(chassis).AngularVelocity;
        foreach (var a in axes)
        {
            var state = world.Read(a.Wheel.Id);
            double omega = a.Sign*Vector3.Dot(state.AngularVelocity-baseRate,Vector3.Transform(Vector3.UnitY,state.Rotation));
            var m = a.Type;
            var u = a.Request;
            double duty = u.Enabled ? u.Power : 0;
            a.Target = duty*m.FreeSpeed*voltage/m.NominalVoltage;
            if (u.Enabled && (u.Speed != null || u.Regulate))
            {
                double target = u.Speed ?? duty*m.FreeSpeed;
                a.Target = target;
                double error = target-omega;
                double limit = u.Regulate ? 1 : Math.Abs(u.Power);
                if (!u.Regulate || Math.Sign(target)!=Math.Sign(a.Integral) && Math.Abs(omega)<.1)
                    a.Integral = 0;
                double requested = target/m.FreeSpeed*m.NominalVoltage/voltage + .025*error + a.Integral;
                duty = Math.Clamp(requested,-limit,limit);
                // Conditional integration prevents wind-up against a wall or the bus voltage.
                if (u.Regulate && (duty==requested || error*requested<0))
                    a.Integral = Math.Clamp(a.Integral+.32*error*world.Dt,-.4,.4);
            }
            else a.Integral = 0;
            a.Duty = duty;
            bool circuit = u.Enabled && (duty!=0 || u.Brake);
            double drag = m.FreeCurrent*m.TorquePerAmp*Math.Tanh(omega/2);
            // Back EMF opposes applied voltage. Shorted at zero duty in BRAKE,
            // open in FLOAT. Bearing/gear loss acts even with the driver disabled.
            a.Current = circuit ? Math.Clamp((voltage*duty-m.BackEmf*omega)/m.Resistance,
                -m.StallCurrent,m.StallCurrent) : 0;
            a.Torque = m.TorquePerAmp*a.Current-drag;
            if (duty==0)
            {
                double stop = Math.Abs(omega)*(a.Wheel.Inertia+m.Reflected)/world.Dt;
                a.Torque = Math.Clamp(a.Torque,-stop,stop);
            }
            world.ShaftTorque(a.Wheel.Id,(float)(a.Link.Direction*a.Torque));
        }
    }

    public void Measure(RigidWorld world)
    {
        var body = world.Read(chassis);
        foreach (var a in axes)
        {
            var wheel = world.Read(a.Wheel.Id);
            var relative = Quaternion.Conjugate(body.Rotation)*wheel.Rotation;
            var delta = Quaternion.Conjugate(a.Previous)*relative;
            a.Angle += a.Sign*Math.IEEERemainder(2*Math.Atan2(delta.Y,delta.W),Math.Tau);
            a.Previous = relative;
            double speed = a.Sign*Vector3.Dot(wheel.AngularVelocity-body.AngularVelocity,
                Vector3.Transform(Vector3.UnitY,wheel.Rotation));
            a.LoadTorque = a.Torque-(a.Type.Reflected+a.Wheel.Inertia)*(speed-a.Speed)/world.Dt;
            a.Speed = speed;
        }
    }

    public Shaft[] Snapshot(RigidWorld w) => axes.Select(a=>{
        var tire = w.Tires.FirstOrDefault(t=>t.Id==a.Wheel.Id);
        return new Shaft(a.Link.Name,a.Link.Id,a.Model,voltage,a.Link.Ticks??a.Type.Ticks,
            a.Type.FreeSpeed*60/Math.Tau,a.Request.Power,
            a.Duty,a.Target*60/Math.Tau,a.Speed*60/Math.Tau,a.Angle,a.Torque,Math.Abs(a.Current),a.LoadTorque,
            tire.Spin,tire.Load,tire.Slip,tire.Impulse.Length()/w.Dt,a.Request.Brake,a.Request.Enabled);
    }).ToArray();
}

internal sealed partial class RigidWorld
{
    private MotorDrive? drive;
    public MotorDrive Powertrain => drive ?? throw new InvalidOperationException("No drive installed");
    public void InstallDrive(MecanumRig config,Mount[] mounts,bool official)
    {
        drive = new MotorDrive(config,mounts,MotorCatalog.Load());
        Install(config with { Wheels = config.Wheels.Select(w=>w with {
            Inertia = w.Inertia+drive.Reflected(w.Id) }).ToArray() },official);
    }
}
