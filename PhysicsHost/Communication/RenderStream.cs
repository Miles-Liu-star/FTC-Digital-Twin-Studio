using System.Numerics;
using System.Text.Json;
using PhysicsHost.Physics;
using PhysicsHost.Diagnostics;

namespace PhysicsHost.Communication;

// Dedicated child process, one JSON snapshot per line. The Stage 0 pipe stays wire compatible.
internal static class RenderStream
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    private static void Send(RigidWorld world, WorldMeter? meter = null)
    {
        Console.WriteLine(JsonSerializer.Serialize(new {
            Version = 1, world.Epoch, world.Steps, world.Dt, world.Paused,
            Bodies = world.States(), Shapes = world.Describe(), Debug = meter?.Snapshot(world)
        }, Json));
    }

    public static void Run()
    {
        using var world = new RigidWorld();
        PlaygroundScene.Install(world);
        using var clock = new FixedStepClock();
        using var meter = new WorldMeter();
        long next = 0;
        while (Console.ReadLine() is string command)
        {
            switch (command)
            {
                case "run":
                    world.Paused = false;
                    long now = clock.ElapsedTicks * PhysicsSettings.Hz / System.Diagnostics.Stopwatch.Frequency;
                    if (next == 0 || now - next > 20) next = now;
                    clock.WaitForStep(next += PhysicsSettings.StepsPerControl);
                    meter.Advance(world, PhysicsSettings.StepsPerControl);
                    break;
                case "pause": world.Paused = true; next = 0; break;
                case "step": world.Paused = false; meter.Advance(world, 1); world.Paused = true; next = 0; break;
                case "reset": world.Reset(); world.Paused = true; next = 0; break;
                default: throw new ArgumentException("Unknown playground command.");
            }
            if (world.Paused) meter.Pause(command == "reset");
            Send(world,meter);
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
