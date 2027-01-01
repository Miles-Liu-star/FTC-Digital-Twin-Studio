using System.Diagnostics;
using PhysicsHost.Physics;
using static PhysicsHost.Physics.PhysicsSettings;

namespace PhysicsHost.Diagnostics;

internal static class PhysicsDiagnostics
{
    public static string Summary(long[] ticks)
    {
        Array.Sort(ticks);
        double us = 1e6 / Stopwatch.Frequency;
        double Percentile(double p) => ticks[(int)Math.Ceiling(p * ticks.Length) - 1] * us;
        return $"n={ticks.Length} mean={ticks.Average() * us:F3} p95={Percentile(.95):F3} " +
            $"p99={Percentile(.99):F3} max={ticks[^1] * us:F3} us";
    }

    private static RigidWorld ActiveBoxes(int count)
    {
        var w = new RigidWorld();
        w.Add(new("floor") { Type = Motion.Static, Position = new(0,0,-.5f), Collider = new() { Size = new(32,32,1) } });
        for (int i = 0; i < count; i++)
            w.Add(new(i.ToString()) { Position = new(i%10,i/10,StartZ), Mass = Mass, Collider = new() { Size = new(Side) } });
        return w;
    }

    public static void Benchmark(int seconds, bool stage1 = false)
    {
        if (seconds is < 1 or > 7200) throw new ArgumentOutOfRangeException(nameof(seconds));
        Console.WriteLine($"Runtime={Environment.Version} cpuCount={Environment.ProcessorCount} " +
            $"stopwatchHz={Stopwatch.Frequency} dt={StepMs}ms control={ControlMs}ms");
        foreach (int count in stage1 ? new[] { 10, 50, 100 } : new[] { 1, 10, 50, 100 })
        {
            using var world = stage1 ? null : new PhysicsWorld(count);
            using var scene = stage1 ? ActiveBoxes(count) : null;
            Action step = scene != null ? scene.Step : world!.Step;
            using var process = Process.GetCurrentProcess();
            var compute = new long[seconds * Hz];
            var late = new long[compute.Length];
            for (int i = 0; i < 600; i++) step();
            using (var warmup = new FixedStepClock())
                for (int i = 1; i <= Hz; ++i)
                {
                    warmup.WaitForStep(i);
                    step();
                }

            var cpuStart = process.TotalProcessorTime;
            using var clock = new FixedStepClock();
            for (int i = 0; i < compute.Length; i++)
            {
                clock.WaitForStep(i + 1);
                long start = Stopwatch.GetTimestamp();
                step();
                compute[i] = Stopwatch.GetTimestamp() - start;
                late[i] = clock.ElapsedTicks - FixedStepClock.Deadline(i + 1);
            }
            double elapsed = (double)clock.ElapsedTicks / Stopwatch.Frequency;
            process.Refresh();
            double cpu = (process.TotalProcessorTime - cpuStart).TotalSeconds / elapsed * 100;
            for (int i = 0; i < count; ++i)
            {
                if (scene != null)
                {
                    string id = i.ToString();
                    if (!scene.ContactsNow.Any(c => c.A == id && c.B == "floor") ||
                        !(Math.Abs(scene.Read(id).Position.Z - Side/2) < .001f))
                        throw new InvalidOperationException($"Invalid Stage 1 contact at {id}.");
                    continue;
                }
                var box = world!.BoxAt(i);
                if (!box.Awake || box.Constraints.Count == 0 || !(Math.Abs(box.Pose.Position.Z - Side / 2) < 0.001f))
                    throw new InvalidOperationException($"Invalid active contact at box {i}");
            }
            Console.WriteLine($"boxes={count} Hz={compute.Length / elapsed:F4} elapsed={elapsed:F6}s " +
                $"cpuOneCore={cpu:F3}% cpuMachine={cpu / Environment.ProcessorCount:F3}% " +
                $"workingSet={process.WorkingSet64 / 1048576.0:F2}MiB private={process.PrivateMemorySize64 / 1048576.0:F2}MiB");
            Console.WriteLine($"  physics {Summary(compute)}");
            Console.WriteLine($"  finishLag {Summary(late)} missedNextDeadline={late.Count(t => t >= FixedStepClock.Deadline(1))}");
        }
    }
}
