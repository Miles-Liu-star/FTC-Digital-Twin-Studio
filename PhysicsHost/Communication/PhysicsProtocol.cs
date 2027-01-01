using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using PhysicsHost.Physics;

namespace PhysicsHost.Communication;

internal sealed record Request(int Version, string Op, long? Tick = null, float? ImpulseZ = null);
internal sealed record State(long Steps, long TimeMs, Vector3 Position, Quaternion Orientation,
    Vector3 LinearVelocity, Vector3 AngularVelocity);
internal sealed record Reply(string Status, State? State = null, int Version = PhysicsProtocol.Version);

internal static class PhysicsProtocol
{
    public const int Version = 1;
    public const int MaxBytes = 4096;
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IncludeFields = true,
        IgnoreReadOnlyProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        MaxDepth = 8
    };

    public static async Task<byte[]?> ReadAsync(Stream stream, CancellationToken token)
    {
        byte[] header = new byte[4];
        if (await stream.ReadAsync(header.AsMemory(0, 1), token) == 0) return null;
        await stream.ReadExactlyAsync(header.AsMemory(1), token);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid frame size");
        byte[] payload = new byte[size];
        await stream.ReadExactlyAsync(payload, token);
        return payload;
    }

    public static async Task WriteAsync(Stream stream, byte[] payload, CancellationToken token)
    {
        if (payload.Length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid frame size");
        byte[] frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payload.Length);
        payload.CopyTo(frame, 4);
        await stream.WriteAsync(frame, token);
    }

    public static Reply Dispatch(byte[] payload, PhysicsWorld world)
    {
        Request? command;
        try { command = JsonSerializer.Deserialize<Request>(payload, Json); }
        catch (JsonException) { return new("bad_request"); }
        if (command == null || string.IsNullOrEmpty(command.Op)) return new("bad_request");
        if (command.Version != Version) return new("unsupported_version");
        if (command.Op != "step" && (command.Tick != null || command.ImpulseZ != null)) return new("bad_request");

        switch (command.Op)
        {
            case "ping": return new("pong");
            case "shutdown": return new("bye");
            case "state": break;
            case "step":
                if (command.Tick != world.Steps / PhysicsSettings.StepsPerControl + 1) return new("wrong_tick");
                float impulse = command.ImpulseZ ?? 0;
                if (!float.IsFinite(impulse) || Math.Abs(impulse) > 10) return new("bad_impulse");
                world.AdvanceControl(impulse);
                break;
            default: return new("unknown_op");
        }
        var box = world.BoxAt();
        return new("ok", new State(world.Steps, world.Steps * PhysicsSettings.StepMs,
            box.Pose.Position, box.Pose.Orientation, box.Velocity.Linear, box.Velocity.Angular));
    }
}
