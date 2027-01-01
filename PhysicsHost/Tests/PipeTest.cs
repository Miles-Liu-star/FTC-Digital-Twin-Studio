using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using PhysicsHost.Communication;
using PhysicsHost.Diagnostics;
using PhysicsHost.Physics;
using static PhysicsHost.Tests.PhysicsTests;
using static PhysicsHost.Physics.PhysicsSettings;

namespace PhysicsHost.Tests;

internal static class PipeTest
{
    public static async Task RunAsync()
    {
        string name = "FTCPhysics-" + Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(PipeTest).Assembly.Location);
        start.ArgumentList.Add("serve");
        start.ArgumentList.Add(name);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Cannot start host");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        try
        {
            using (var first = Client(name))
            {
                await first.ConnectAsync(10000, token);
                await Send(first, new(1, "ping"), "pong", token);
                await Send(first, new(2, "ping"), "unsupported_version", token);
                await Send(first, new(1, "unknown"), "unknown_op", token);
                await PhysicsProtocol.WriteAsync(first, "{"u8.ToArray(), token);
                await Receive(first, "bad_request", token);
                await Send(first, new(1, "step", 1, 11), "bad_impulse", token);
                var initial = await Send(first, new(1, "state"), "ok", token);
                Check(initial is { Steps: 0, Position.Z: StartZ, LinearVelocity.Z: 0, Orientation.W: 1 },
                    "Unexpected initial state");
                var changed = await Send(first, new(1, "step", 1, 2), "ok", token);
                Check(changed is { Steps: StepsPerControl, TimeMs: ControlMs, Position.Z: > StartZ } &&
                    Math.Abs(changed.LinearVelocity.Z - (2 / Mass - Gravity * ControlMs / 1000)) < 0.0001,
                    "Impulse not applied once");
                Console.WriteLine($"Control result: {changed}");
                await Send(first, new(1, "step", 1, 2), "wrong_tick", token);
                await Send(first, new(1, "step", 3), "wrong_tick", token);
                Check(await Send(first, new(1, "state"), "ok", token) == changed, "Unexpected mutation");
            }
            using (var broken = Client(name))
            {
                await broken.ConnectAsync(5000, token);
                await broken.WriteAsync(new byte[] { 1, 16, 0, 0 }, token); // 4097 bytes
                try
                {
                    Check(await PhysicsProtocol.ReadAsync(broken, token) == null, "Oversize frame accepted");
                }
                catch (IOException) { /* Windows may signal a broken pipe instead of EOF. */ }
            }
            using (var pipe = Client(name))
            {
                await pipe.ConnectAsync(5000, token);
                Check(await Send(pipe, new(1, "state"), "ok", token) is { Steps: StepsPerControl }, "Reconnect");
                long tick = 1;
                foreach (string op in new[] { "ping", "state", "step" })
                {
                    long[] samples = new long[2000];
                    for (int i = -200; i < samples.Length; ++i)
                    {
                        var request = new Request(1, op, op == "step" ? ++tick : null);
                        long t = Stopwatch.GetTimestamp();
                        var result = await Send(pipe, request, op == "ping" ? "pong" : "ok", token);
                        if (i >= 0) samples[i] = Stopwatch.GetTimestamp() - t;
                        if (op != "ping") Check(result?.Steps == tick * StepsPerControl,
                            "Wrong number of steps");
                    }
                    Console.WriteLine($"{op} RTT {PhysicsDiagnostics.Summary(samples)}");
                }
                using var clock = new FixedStepClock();
                const int cycles = 250;
                int late = 0;
                for (int i = 1; i <= cycles; i++)
                {
                    clock.WaitForStep(i * StepsPerControl);
                    var state = await Send(pipe, new(1, "step", ++tick), "ok", token);
                    if (clock.ElapsedTicks >= FixedStepClock.Deadline((i + 1) * StepsPerControl)) late++;
                    Check(state?.TimeMs == tick * ControlMs && state.Steps == tick * StepsPerControl,
                        "Control cycle drift");
                }
                double seconds = (double)clock.ElapsedTicks / Stopwatch.Frequency;
                Console.WriteLine($"Paced control={cycles / seconds:F4}Hz physics={cycles * StepsPerControl / seconds:F4}Hz " +
                    $"cycles={cycles} missedNextDeadline={late}");
                await Send(pipe, new(1, "shutdown"), "bye", token);
            }
            await child.WaitForExitAsync(token);
            Check(child.ExitCode == 0, "Host failed to exit cleanly");
            Console.WriteLine("PASS external pipe, errors, tick ordering, disconnect, reconnect, shutdown");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
                await child.WaitForExitAsync();
            }
        }
    }

    private static NamedPipeClientStream Client(string name) => new(".", name, PipeDirection.InOut,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static async Task<State?> Send(Stream pipe, Request request, string expected, CancellationToken token)
    {
        await PhysicsProtocol.WriteAsync(pipe, JsonSerializer.SerializeToUtf8Bytes(request, PhysicsProtocol.Json), token);
        return await Receive(pipe, expected, token);
    }

    private static async Task<State?> Receive(Stream pipe, string expected, CancellationToken token)
    {
        byte[] payload = await PhysicsProtocol.ReadAsync(pipe, token) ?? throw new EndOfStreamException();
        var reply = JsonSerializer.Deserialize<Reply>(payload, PhysicsProtocol.Json);
        Check(reply?.Version == PhysicsProtocol.Version && reply.Status == expected, $"Expected {expected}, got {reply}");
        return reply!.State;
    }
}
