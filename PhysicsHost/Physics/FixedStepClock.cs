using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static PhysicsHost.Physics.PhysicsSettings;

namespace PhysicsHost.Physics;

// Tick n is always due at origin + n / Hz. A late wakeup leaves overdue steps due;
// it never changes dt or moves the origin. Use integer math even for long runs.
internal sealed class FixedStepClock : IDisposable
{
    private readonly WaitHandle timer = new HighResolutionTimer();
    private readonly long origin = Stopwatch.GetTimestamp();

    public static long Deadline(long step) =>
        checked((long)(((Int128)step * Stopwatch.Frequency + Hz - 1) / Hz));

    public long ElapsedTicks => Stopwatch.GetTimestamp() - origin;

    public void WaitForStep(long step)
    {
        long remaining;
        long deadline = Deadline(step);
        while ((remaining = deadline - ElapsedTicks) > 0)
        {
            long due = -Math.Max(1, remaining * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
            if (!SetWaitableTimer(timer.SafeWaitHandle, in due, 0, 0, 0, false))
                throw new Win32Exception();
            timer.WaitOne();
        }
    }

    public void Dispose() => timer.Dispose();

    private sealed class HighResolutionTimer : WaitHandle
    {
        public HighResolutionTimer()
        {
            const uint highResolution = 2, synchronizeAndModify = 0x100002;
            SafeWaitHandle = CreateWaitableTimerExW(0, null, highResolution, synchronizeAndModify);
            if (SafeWaitHandle.IsInvalid) throw new Win32Exception();
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(SafeWaitHandle handle, in long due, int period,
        nint callback, nint arg, bool resume);
}
