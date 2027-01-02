using System.Numerics;
using System.Text.Json;
using PhysicsHost.Physics;
using PhysicsHost.Diagnostics;

namespace PhysicsHost.Communication;

// Dedicated child process, one JSON snapshot per line. The Stage 0 pipe stays wire compatible.
internal static class RenderStream
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    private static void Send(RigidWorld world, WorldMeter? meter = null, MotorDrive? drive = null)
    {
        Console.WriteLine(JsonSerializer.Serialize(new {
            Version = 1, world.Epoch, world.Steps, world.Dt, world.Paused,
            Bodies = world.States(), Shapes = world.Describe(), Debug = meter?.Snapshot(world), world.Tires, world.Axes, world.Pieces, world.Exits, Motors = drive?.Snapshot(world)
        }, Json));
    }

    public static void Run(bool mecanum = false,bool probe = false)
    {
        using var world = new RigidWorld();
        MotorDrive? drive = null;
        BioBench? bench=null;
        long stopAt=0;
        if (mecanum)
        {
            var input = Console.ReadLine() ?? throw new EndOfStreamException();
            var rig = JsonSerializer.Deserialize<MecanumRig>(input,Json) ?? throw new InvalidDataException();
            using var document = JsonDocument.Parse(input);
            if (document.RootElement.TryGetProperty("BioTest",out var test)) {
                bench=new BioBench(test.GetInt32(),document.RootElement.GetProperty("Power").GetDouble());
                rig=bench.Prepare(rig);
                stopAt=document.RootElement.GetProperty("CaptureStep").GetInt64();
            }
            if (document.RootElement.TryGetProperty("Mounts",out var mounts))
            {
                world.InstallDrive(rig,mounts.Deserialize<Mount[]>(Json)!,false);
                drive = world.Powertrain;
                if (bench!=null) drive.Test([1,1,1,1],false);
            }
            else world.Install(rig);
            if (probe)
            {
                for (int i=0;i<200;i++) world.Step();
                Console.WriteLine(JsonSerializer.Serialize(world.Tires.ToDictionary(t=>t.Id,t=>t.Load)));
                return;
            }
        }
        else PlaygroundScene.Install(world);
        using var clock = new FixedStepClock();
        using var meter = new WorldMeter();
        long next = 0;
        while (Console.ReadLine() is string command)
        {
            var action = command;
            if (drive!=null && command.StartsWith("drive "))
            {
                double[] powers = command[6..] switch {
                    "forward"=>[1,1,1,1], "back"=>[-1,-1,-1,-1], "left"=>[-1,1,1,-1], "right"=>[1,-1,-1,1],
                    "ccw"=>[-1,-1,1,1], "cw"=>[1,1,-1,-1], "brake" or "float"=>[0,0,0,0],
                    _=>throw new ArgumentException("Unknown direction") };
                drive.Test(powers,command=="drive brake");
                action = world.Paused ? "pause" : "run";
            }
            switch (action)
            {
                case "run":
                    world.Paused = false;
                    long now = clock.ElapsedTicks * PhysicsSettings.Hz / System.Diagnostics.Stopwatch.Frequency;
                    if (next == 0 || now - next > 20) next = now;
                    clock.WaitForStep(next += PhysicsSettings.StepsPerControl);
                    bench?.Update(world);
                    meter.Advance(world, PhysicsSettings.StepsPerControl);
                    if (stopAt>0 && world.Steps>=stopAt) { world.Paused=true; stopAt=0; }
                    break;
                case "pause": world.Paused = true; next = 0; break;
                case "step": world.Paused = false; bench?.Update(world); meter.Advance(world, 1); world.Paused = true; next = 0; break;
                case "reset": world.Reset(); if (bench!=null) drive?.Test([1,1,1,1],false); world.Paused = true; next = 0; break;
                default: throw new ArgumentException("Unknown playground command.");
            }
            if (world.Paused) meter.Pause(command == "reset");
            Send(world,meter,drive);
        }
    }

    public static void Sample()
    {
        using var world = new RigidWorld(Vector3.Zero);
        world.Add(new("sample") { LinearVelocity = new(1,0,0), AngularVelocity = new(0,0,MathF.PI) });
        Send(world);
        for (int i = 0; i < 100; i++) world.Step();
        Send(world);
        world.Reset();
        Send(world);
    }
}
