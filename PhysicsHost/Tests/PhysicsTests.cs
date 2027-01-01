using System.Numerics;
using PhysicsHost.Physics;
using static PhysicsHost.Physics.PhysicsSettings;

namespace PhysicsHost.Tests;

internal static class PhysicsTests
{
    public static void Clock()
    {
        long frequency = System.Diagnostics.Stopwatch.Frequency;
        const long seconds = 365L * 86400;
        Check(StepsPerControl * StepMs == ControlMs && Hz * StepMs == 1000 &&
            FixedStepClock.Deadline(Hz * seconds) == frequency * seconds, "Clock drift");
        Console.WriteLine("PASS clock: 20 ms = 4 steps, exact deadline at 365 days (arithmetic only)");
    }

    public static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void FallingBody()
    {
        using var world = new PhysicsWorld();
        for (int i = 1; i <= 100; ++i)
        {
            world.Step();
            float t = i * Dt;
            var box = world.BoxAt();
            float z = box.Pose.Position.Z, vz = box.Velocity.Linear.Z;
            float error = Math.Abs(z - (StartZ - Gravity * t * t / 2));
            // Semi-implicit Euler adds g*t*dt/2 to the distance fallen.
            Check(error <= Gravity * t * Dt / 2 + 0.0001f && Math.Abs(vz + Gravity * t) < 0.0001f,
                $"Free fall mismatch at {i}, z={z}, vz={vz}");
            if (i % 20 == 0) Console.WriteLine($"A t={t:F3}s z={z:F6}m vz={vz:F6}m/s error={error:F6}m");
        }
        Console.WriteLine("PASS A free fall");
    }

    public static void Collision()
    {
        var probe = new ContactProbe();
        using var world = new PhysicsWorld(probe: probe);
        float maxPenetration = 0, maxRestError = 0, minVelocity = 0;
        long impact = 0;
        for (int i = 1; i <= 2000; ++i)
        {
            probe.BeginStep();
            world.Step();
            var box = world.BoxAt();
            float vz = box.Velocity.Linear.Z;
            minVelocity = Math.Min(minVelocity, vz);
            if (probe.Count > 0 && impact == 0 && vz - minVelocity > 1)
                impact = world.Steps;

            var pose = box.Pose;
            // Vertical support radius of a rotated box, including tilted corners.
            var up = Vector3.Transform(Vector3.UnitZ, Quaternion.Conjugate(pose.Orientation));
            float bottom = pose.Position.Z - Side / 2 * Vector3.Dot(Vector3.Abs(up), Vector3.One);
            maxPenetration = Math.Max(maxPenetration, -bottom);
            if (i > 1000)
            {
                maxRestError = Math.Max(maxRestError, Math.Abs(bottom));
                Check(Math.Abs(vz) < 0.001f, "Residual vertical velocity");
            }
        }
        Console.WriteLine($"B impactStep={impact} minVz={minVelocity:F6} maxPenetration={maxPenetration:G6}m " +
            $"restError={maxRestError:G6}m z={world.BoxAt().Pose.Position.Z:F7} vz={world.BoxAt().Velocity.Linear.Z:G6}");
        Check(impact is >= 115 and <= 125 && minVelocity < -5 && maxPenetration < 0.01f &&
            maxRestError < 0.001f, "Collision timing, penetration or rest error");
        Console.WriteLine("PASS B collision");
    }

    public static void ContactData()
    {
        var probe = new ContactProbe();
        using var world = new PhysicsWorld(probe: probe);
        float peak = 0, maxResidual = 0;
        double support = 0;
        for (int i = 1; i <= 601; i++)
        {
            if (i == 601) world.BoxAt().ApplyLinearImpulse(new Vector3(1, 0, 0));
            var before = world.BoxAt().Velocity.Linear;
            probe.BeginStep();
            world.Step();
            if (probe.Count == 0)
            {
                Check(i < 401, "No manifold during support test");
                continue;
            }
            var j = world.ReadBoxContact();
            Check(probe.Body.Value == world.BoxAt().Handle.Value && j.Body.Value == probe.Body.Value &&
                probe.Floor.Value == world.Ground.Value && probe.Count == j.Count &&
                Vector3.Distance(probe.Normal, Vector3.UnitZ) < 0.001f, "Contact identity or normal");
            var deltaP = Mass * (world.BoxAt().Velocity.Linear - before);
            float expected = deltaP.Z + Mass * Gravity * Dt;
            maxResidual = Math.Max(maxResidual, Math.Abs(j.NormalSum - expected));
            if (j.NormalSum > peak)
            {
                peak = j.NormalSum;
                Console.WriteLine($"C step={i} normalImpulse={peak:F6} momentumCheck={expected:F6} N*s");
            }
            if (i is >= 401 and <= 600)
            {
                Check(Math.Abs(probe.Point.Z) < 0.001f, "Contact not on ground");
                support += j.NormalSum;
            }
            if (i == 600)
                Console.WriteLine($"C Dynamic:{probe.Body.Value} Static:{probe.Floor.Value} count={j.Count} " +
                    $"point={probe.Point} normal={probe.Normal} depth={probe.Depth:G6}m Jn={j.NormalSum:F7} N*s");
            if (i == 601)
            {
                float horizontal = new Vector2(deltaP.X, deltaP.Y).Length();
                Console.WriteLine($"C |Jt|={j.TangentMagnitude:F7} horizontalDeltaP={horizontal:F7} N*s");
                Check(j.TangentMagnitude > 0.001f && Math.Abs(horizontal - j.TangentMagnitude) < 0.0001f &&
                    deltaP.X < 0, "Tangential impulse mismatch");
            }
        }
        double force = support / (200 * Dt);
        Console.WriteLine($"C support={force:F6}N maxResidual={maxResidual:G6} N*s");
        Check(peak > 1 && maxResidual < 0.001f && Math.Abs(force - Mass * Gravity) < 0.02, "Normal impulse mismatch");
        Console.WriteLine("PASS C contact data");
    }
}
