using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhysicsHost.Physics;

internal sealed record SceneFile
{
    public int Version { get; init; } = 1;
    public float Dt { get; init; } = PhysicsSettings.Dt;
    public Vector3 Gravity { get; init; } = -Vector3.UnitZ * PhysicsSettings.Gravity;
    public BodySpec[] Objects { get; init; } = [];

    private static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true, IgnoreReadOnlyProperties = true, WriteIndented = true,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static RigidWorld Load(Stream stream)
    {
        SceneFile data;
        try
        {
            data = JsonSerializer.Deserialize<SceneFile>(stream,Json) ?? throw new InvalidDataException("Empty physics scene.");
        }
        catch (JsonException e) { throw new InvalidDataException("Invalid physics scene: " + e.Message, e); }
        if (data.Version != 1) throw new InvalidDataException($"Unsupported physics scene version {data.Version}. Expected 1.");
        if (data.Objects == null || data.Objects.Any(b => b == null)) throw new InvalidDataException("Invalid object list.");
        var world = new RigidWorld(data.Gravity,data.Dt);
        try
        {
            foreach (var spec in data.Objects) world.Add(spec);
            return world;
        }
        catch { world.Dispose(); throw; }
    }

    public void Save(Stream stream) => JsonSerializer.Serialize(stream,this,Json);

    public static void Export(string path)
    {
        using var world = new RigidWorld();
        PlaygroundScene.Install(world);
        using var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write);
        world.Save(output);
    }

    public static void Run(string path, int steps)
    {
        if (steps < 0) throw new ArgumentOutOfRangeException(nameof(steps));
        using var stream = File.OpenRead(path);
        using var world = Load(stream);
        for (int j = 0; j < steps; ++j) world.Step();
        Console.WriteLine($"steps={world.Steps} dt={world.Dt} bodies={world.BodyCount} statics={world.StaticCount}");
        foreach (var state in world.States()) Console.WriteLine(state);
    }
}

internal sealed partial class RigidWorld
{
    public void Save(Stream stream, bool current = false)
    {
        Ready();
        if (rig != null) throw new InvalidOperationException("Save the versioned robot model including its axle definitions.");
        BodySpec Snapshot(Entry e)
        {
            if (!current) return e.Spec;
            var state = Read(e.Spec.Id);
            return e.Spec with { Position = state.Position, Rotation = state.Rotation,
                LinearVelocity = state.LinearVelocity, AngularVelocity = state.AngularVelocity };
        }
        new SceneFile { Dt = Dt, Gravity = Gravity, Objects = objects.Values.Select(Snapshot).ToArray() }.Save(stream);
    }
}
