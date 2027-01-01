using System.Diagnostics;
using PhysicsHost.Physics;

namespace PhysicsHost.Diagnostics;

internal sealed class WorldMeter : IDisposable
{
    private readonly Process process = Process.GetCurrentProcess();
    private readonly Stopwatch interval = new();
    private TimeSpan cpu;
    private int count;
    private double hz, cpuMs, stepMs;

    public void Advance(RigidWorld world, int steps)
    {
        if (!interval.IsRunning)
        {
            process.Refresh();
            cpu = process.TotalProcessorTime;
            interval.Restart();
        }
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < steps; i++) world.Step();
        stepMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds / steps;
        count += steps;
        if (interval.ElapsedMilliseconds >= 500)
        {
            process.Refresh();
            var end = process.TotalProcessorTime;
            double seconds = interval.Elapsed.TotalSeconds;
            hz = count / seconds;
            cpuMs = (end - cpu).TotalMilliseconds / seconds;
            cpu = end;
            count = 0;
            interval.Restart();
        }
    }

    public void Pause(bool reset)
    {
        count = 0;
        interval.Reset();
        if (reset) hz = cpuMs = stepMs = 0;
    }

    public object Snapshot(RigidWorld w) => new { w.BodyCount, w.StaticCount, w.ColliderCount,
        Hz = hz, StepMs = stepMs, CpuMsPerSecond = cpuMs, Contacts = w.ContactsNow, Bounds = w.Bounds() };
    public void Dispose() => process.Dispose();
}
