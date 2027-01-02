using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using PhysicsHost.Physics;

namespace PhysicsHost.Communication;

// Lockstep: one input advances exactly four 5 ms steps. With no input the world
// freezes. Sequence and simulation deadline are scoped to this child process.
internal static class DriveStream
{
    private sealed record Init(MecanumRig Rig, Mount[] Mounts, double[] Start);
    private sealed record Batch(long Seq,long AtMs,Command[] Commands, Input[]? Inputs=null);
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static void Run()
    {
        Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
        using var world = new RigidWorld();
        var init = JsonSerializer.Deserialize<Init>(Console.ReadLine()!,Json)!;
        var baseSpec = init.Rig.Chassis;
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ,(float)init.Start[2]);
        var origin = new Vector3((float)init.Start[0]/1000,(float)init.Start[1]/1000,0);
        var rig = init.Rig with { Chassis = baseSpec with {
            Position = origin + Vector3.Transform(baseSpec.Position,q), Rotation = q } };
        world.InstallDrive(rig,init.Mounts,true);
        var mass = baseSpec.Mass+rig.Wheels.Sum(w=>w.Mass)+(rig.Mechanism?.Parts.Where(p=>p.Role!=null).Sum(p=>p.Mass)??0);
        long seq = 0;
        double[] micros = new double[PhysicsSettings.StepsPerControl];
        var hits = new HashSet<string>();
        void Send()
        {
            var b = world.Read(baseSpec.Id);
            var offset = Vector3.Transform(baseSpec.Position,b.Rotation);
            var p = b.Position-offset;
            var v = b.LinearVelocity+Vector3.Cross(b.AngularVelocity,p-b.Center);
            var x = Vector3.Transform(Vector3.UnitX,b.Rotation);
            var y = Vector3.Transform(Vector3.UnitY,b.Rotation);
            var z = Vector3.Transform(Vector3.UnitZ,b.Rotation);
            Console.WriteLine(JsonSerializer.Serialize(new {
                seq, ms = world.Steps*PhysicsSettings.StepMs, mass, statics = world.StaticCount,
                contacts = world.ContactsNow.Count(c=>c.Depth>=0), constraints = world.ConstraintCount,
                hits, position = p, velocity = v, angular = b.AngularVelocity, rotation = b.Rotation,
                yaw = Math.Atan2(-y.X,y.Y), pitch = Math.Asin(Math.Clamp(y.Z,-1,1)), roll = Math.Atan2(-x.Z,z.Z),
                axes=rig.Mechanism==null ? null : world.Axes, exits=rig.Mechanism==null ? null : world.Exits,
                pieces=rig.Mechanism==null ? null : world.Pieces, motors = world.Powertrain.Snapshot(world), micros
            },Json));
        }
        Send();
        while (Console.ReadLine() is string line)
        {
            var next = JsonSerializer.Deserialize<Batch>(line,Json)!;
            if (next.Seq!=++seq || next.AtMs!=world.Steps*PhysicsSettings.StepMs)
                throw new InvalidDataException("Expired or out of order motor command.");
            world.Powertrain.Set(next.Commands);
            if (next.Inputs!=null) world.SetMechanisms(next.Inputs);
            hits.Clear();
            for (int i=0;i<micros.Length;i++)
            {
                long start = Stopwatch.GetTimestamp();
                world.Step();
                micros[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                foreach (var contact in world.ContactsNow)
                    if (contact.Depth>=0 && contact.B!="floor") hits.Add(contact.B);
            }
            Send();
        }
    }
}
