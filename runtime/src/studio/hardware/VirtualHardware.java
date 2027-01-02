package studio.hardware;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonElement;
import com.google.gson.JsonParseException;
import com.google.gson.JsonObject;
import com.google.gson.Strictness;
import com.qualcomm.robotcore.hardware.HardwareDevice;
import com.qualcomm.robotcore.hardware.HardwareMap;

import java.io.IOException;
import java.io.Reader;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Collections;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** One isolated hardware registry per OpMode execution. Only advance() moves simulated time. */
public final class VirtualHardware {
    private record Motor(String name, Double ticksPerRevolution, String direction) {}
    private record Pinpoint(String name, Double xOffsetMm, Double yOffsetMm, Boolean xReversed, Boolean yReversed, Double ticksPerMm) {
        VirtualPinpoint create() {
            if (xOffsetMm == null || yOffsetMm == null || !Double.isFinite(xOffsetMm) || !Double.isFinite(yOffsetMm)
                    || xReversed == null || yReversed == null)
                throw new IllegalArgumentException(name + ": Pinpoint needs finite X/Y offsets and both encoder directions");
            return new VirtualPinpoint(name, xOffsetMm, yOffsetMm, xReversed, yReversed,
                    ticksPerMm == null ? VirtualPinpoint.POD_TICKS_MM : ticksPerMm);
        }
    }
    private record Config(Map<String, Registry.Hub> hubInfo,
                          Bench testBench, List<Motor> motors, List<String> servos, List<String> crServos, List<String> imus,
                          List<String> hubs, Map<String, Registry.Connection> connections, List<Pinpoint> pinpoints,
                          PlanarDrive.Terrain drive, List<SensorSpec> sensors, List<Scene.Target> scene) {}

    record Bench(double maxTicksPerSecond, double responseSeconds, double brakeSeconds, double coastSeconds) {
        void validate() {
            positive("maxTicksPerSecond", maxTicksPerSecond);
            positive("responseSeconds", responseSeconds);
            positive("brakeSeconds", brakeSeconds);
            positive("coastSeconds", coastSeconds);
        }
    }

    private Registry registry;
    private PartWiring wiring;
    private PlanarDrive drive;
    private PhysicsDrive physics;

    public void startPhysics(Model model,com.google.gson.JsonElement groundPieces) {
        if (model.spec == null || model.spec.rig() == null || wiring == null ||
                !"READY".equals(wiring.drivetrain.status())) return;
        physics = new PhysicsDrive(model.spec.rig(), wiring.drivetrain.mounts(), wiring.resolved(), drive.pose(),groundPieces);
    }

    private PlanarDrive.Pose currentPose() { return physics == null ? drive.pose() : physics.pose(); }
    private Scene scene;
    private boolean stopped;
    private JsonElement profile;

    public VirtualHardware(Path jsonFile) throws IOException { reload(jsonFile); }

    /** Build a complete new map before retiring the old one. Only between runs. */
    public void reload(Path jsonFile) throws IOException {
        try { load(jsonFile); }
        catch (IllegalArgumentException error) {
            throw new IllegalArgumentException(jsonFile + ": " + error.getMessage(), error);
        }
    }

    // Gson's tree reader silently truncates decimal numbers and wraps oversized ints.
    // Check the original token before mapping a versioned profile to Java records.
    private static int integer(JsonElement value, String field) {
        if (value.isJsonPrimitive() && value.getAsJsonPrimitive().isNumber()) {
            try { return Integer.parseInt(value.getAsString()); }
            catch (NumberFormatException ignored) { /* report the field below */ }
        }
        throw new IllegalArgumentException(field + " must be a 32-bit integer");
    }

    private static void validateStudioProfile(JsonElement candidate) {
        if (candidate == null || !candidate.isJsonObject()) return;
        var profile = candidate.getAsJsonObject();
        if (!profile.has("studioVersion")) {
            if (profile.has("sensors") || profile.has("sensorVersion"))
                throw new IllegalArgumentException("P1 sensors require a Studio v2 Hub profile");
            return;
        }
        if (profile.has("sensorVersion") && integer(profile.get("sensorVersion"), "sensorVersion") != 1)
            throw new IllegalArgumentException("Unsupported sensorVersion");
        for (String list : List.of("sensors", "pinpoints", "scene")) {
            if (!profile.has(list)) continue;
            if (!profile.get(list).isJsonArray()) throw new IllegalArgumentException(list + " must be an array");
            for (var item : profile.getAsJsonArray(list)) {
                if (!item.isJsonObject()) throw new IllegalArgumentException(list + ": invalid item");
                var fields = item.getAsJsonObject();
                for (String key : List.of("initial","forwardMm","leftMm","bearingDeg","ticksPerMm","xOffsetMm",
                        "yOffsetMm","xMm","yMm","radiusMm")) {
                    if (fields.has(key) && !(fields.get(key).isJsonPrimitive() && fields.getAsJsonPrimitive(key).isNumber()))
                        throw new IllegalArgumentException(list + ": invalid number " + key);
                }
                for (String key : List.of("xReversed","yReversed")) {
                    if (fields.has(key) && !(fields.get(key).isJsonPrimitive() && fields.getAsJsonPrimitive(key).isBoolean()))
                        throw new IllegalArgumentException(list + ": invalid direction " + key);
                }
            }
        }
        int version = integer(profile.get("studioVersion"), "studioVersion");
        if (version != 2) throw new IllegalArgumentException("Unsupported studioVersion " + version);
        if (!profile.has("hubs") || !profile.get("hubs").isJsonArray()
                || !profile.has("hubInfo") || !profile.get("hubInfo").isJsonObject())
            throw new IllegalArgumentException("Studio v2 requires hubs and hubInfo");
        var connections = profile.get("connections");
        if (connections == null || connections.isJsonNull()) return;
        if (!connections.isJsonObject()) throw new IllegalArgumentException("connections must be an object");
        for (var wire : connections.getAsJsonObject().entrySet()) {
            if (!wire.getValue().isJsonObject()) throw new IllegalArgumentException(wire.getKey() + ": invalid wiring");
            for (String key : List.of("bus","address")) {
                var field = wire.getValue().getAsJsonObject().get(key);
                if (field != null) integer(field, wire.getKey() + ": " + key);
            }
            var port = wire.getValue().getAsJsonObject().get("port");
            if (port != null && !port.isJsonNull()) integer(port, wire.getKey() + ": port");
        }
    }

    private void load(Path jsonFile) throws IOException {
        JsonElement candidate;
        Gson gson = new GsonBuilder().setStrictness(Strictness.STRICT).create();
        Config config;
        try (Reader input = Files.newBufferedReader(jsonFile)) {
            candidate = gson.fromJson(input, JsonElement.class);
            validateStudioProfile(candidate);
            config = gson.fromJson(candidate, Config.class);
        } catch (JsonParseException error) {
            throw new IllegalArgumentException("Invalid hardware config " + jsonFile + ": " + error.getMessage(), error);
        }
        if (config == null || config.motors == null || config.servos == null || config.imus == null) {
            throw new IllegalArgumentException("Hardware config requires motors, servos and imus arrays");
        }
        if (config.testBench != null) config.testBench.validate();
        var next = new Registry(jsonFile, config.hubs, config.hubInfo);
        var wires = config.connections == null ? Collections.<String, Registry.Connection>emptyMap() : config.connections;
        for (Motor motor : config.motors) {
            if (motor == null || config.testBench == null) {
                throw new IllegalArgumentException("Each motor requires a name and a shared testBench");
            }
            if (motor.ticksPerRevolution != null) positive("ticksPerRevolution", motor.ticksPerRevolution);
            var device = new VirtualMotor(motor.name, config.testBench, motor.ticksPerRevolution, motor.direction);
            next.register("DcMotorEx", device, wires.get(motor.name));
        }
        for (String name : config.servos) next.register("Servo", new VirtualServo(name), wires.get(name));
        if (config.crServos != null) for (String name : config.crServos) {
            next.register("CRServo", new VirtualCRServo(name), wires.get(name));
        }
        var nextScene = new Scene(config.scene);
        boolean p1 = candidate.getAsJsonObject().has("sensorVersion") || config.sensors != null;
        String control = config.hubInfo == null || config.hubInfo.isEmpty() ? null : config.hubInfo.entrySet().stream()
                .filter(e -> e.getValue().type().equals("ControlHub")).findFirst().orElseThrow().getKey();
        var installed = new HashSet<String>();
        for (String name : config.imus) {
            var wire = wires.get(name);
            if (control != null && !p1) wire = migrateI2c(wire, control, 0, 0x28);
            var hub = wire == null || config.hubInfo == null ? null : config.hubInfo.get(wire.hub());
            next.register("IMU", new VirtualImu(name, hub), wire);
            if (wire != null) installed.add(wire.hub());
        }
        if (control != null && !installed.contains(control)) {
            if (p1) throw new IllegalArgumentException("Control Hub requires built-in IMU");
            next.register("IMU", new VirtualImu("imu", config.hubInfo.get(control)),
                    migrateI2c(null, control, 0, 0x28));
        }
        if (config.pinpoints != null) for (Pinpoint spec : config.pinpoints) {
            if (spec == null) throw new IllegalArgumentException("Missing Pinpoint definition");
            var wire = wires.get(spec.name);
            if (control != null && !p1) {
                String owner = wire != null && wire.hub() != null ? wire.hub() : control;
                var used = new HashSet<Integer>();
                for (var pod : config.pinpoints) {
                    if (pod == null) continue;
                    var explicit = wires.get(pod.name);
                    if (explicit != null && owner.equals(explicit.hub())) used.add(explicit.port());
                }
                for (var entry : next.entries())
                    if (owner.equals(entry.hub()) && entry.implementation() instanceof VirtualPinpoint) used.add(entry.port());
                int free = 1;
                while (used.contains(free)) free++;
                wire = migrateI2c(wire, owner, free, 0x31);
            }
            if (p1 && spec.ticksPerMm == null) throw new IllegalArgumentException(spec.name + ": missing ticksPerMm");
            next.register("GoBildaPinpointDriver", spec.create(), wire);
        }
        if (config.sensors != null) for (SensorSpec spec : config.sensors) {
            var wire = wires.get(spec.name());
            SimDevice sensor = "HuskyLens".equals(spec.kind()) ? new Registry.ConfigOnly(spec.name()) : spec.create(wire);
            next.register(spec.kind(), sensor, wire);
        }
        var devices = next.devices();
        for (String name : wires.keySet()) {
            if (!devices.containsKey(name)) throw new IllegalArgumentException("Unknown connection " + name);
        }
        var nextDrive = new PlanarDrive(config.drive);
        var initial = nextDrive.stationary();
        for (var entry : next.entries()) {
            if (entry.implementation() instanceof VirtualImu imu) imu.sample(initial, 0);
            if (entry.implementation() instanceof SensorSpec.Probe probe)
                probe.sample(nextScene.observe(nextDrive.pose(), probe.spec()));
        }
        if (registry != null) stop();
        wiring = null;
        scene = nextScene;
        drive = nextDrive;
        physics = null;
        stopped = false;
        registry = next;
        profile = candidate;
    }

    private static Registry.Connection migrateI2c(Registry.Connection old, String hub, int port, int address) {
        if (old == null) return new Registry.Connection(null, hub, port, port, address);
        int index = old.port() == null ? port : old.port();
        return new Registry.Connection(old.id(), old.hub() == null ? hub : old.hub(), index,
                old.bus() == null ? index : old.bus(), old.address() == null ? address : old.address());
    }

    public void inputs(JsonObject signals) {
        if (stopped || signals == null) throw new IllegalArgumentException("Invalid sensor input frame");
        var devices = registry.devices();
        for (var item : signals.entrySet()) {
            if (!(devices.get(item.getKey()) instanceof SensorSpec.Probe probe))
                throw new IllegalArgumentException(item.getKey() + ": no such sensor input");
            probe.input(item.getValue());
            probe.sample(scene.observe(currentPose(), probe.spec()));
        }
    }

    private static void positive(String field, double value) {
        if (!Double.isFinite(value) || value <= 0) {
            throw new IllegalArgumentException(field + " must be positive and finite");
        }
    }

    public HardwareMap hardwareMap() { return registry; }
    public int hubCount() {
        var hubs = profile.getAsJsonObject().get("hubs");
        return hubs == null || hubs.isJsonNull() ? 0 : hubs.getAsJsonArray().size();
    }
    public boolean unregister(String name) {
        var device = wiring == null ? null : registry.devices().get(name);
        if (!registry.unregister(name)) return false;
        if (device != null) wiring.removed(device);
        return true;
    }
    public Map<String, HardwareDevice> devices() { return registry.devices(); }
    public List<?> reports() { return registry.reports(); }
    private record Actuator(String id, String name, String type, Double ticksPerRevolution) {}
    public List<?> actuators() {
        return registry.entries().stream().filter(e ->
                (e.implementation() instanceof VirtualMotor || e.implementation() instanceof VirtualServo ||
                 e.implementation() instanceof VirtualCRServo))
                .map(e -> new Actuator(e.id(),e.name(),e.type(),
                        e.implementation() instanceof VirtualMotor motor ? motor.configuredTicks() : null)).toList();
    }
    public int unsupportedCount() {
        return registry.entries().stream().mapToInt(e -> e.implementation().unsupportedCount()).sum();
    }

    /** Exact configuration loaded at init, even if the file is edited during a run. */
    public JsonElement profile() { return profile.deepCopy(); }

    public void installPartWiring(PartWiring.Spec spec) {
        var next = spec == null ? null : new PartWiring(spec, registry);
        attach(next);
    }

    private void attach(PartWiring next) {
        if (wiring != null) wiring.detach();
        wiring = next;
        if (next != null && !stopped) next.attach();
    }

    // Collider points already include the full part hierarchy, in robot millimetres.
    public record Model(PartWiring.Spec spec, double[][] bodies) {
        public FieldCollision install(VirtualHardware hw, double[] start, boolean probe) {
            PartWiring next = spec == null || hw == null ? null : new PartWiring(spec, hw.registry);
            FieldCollision field;
            if (bodies == null) field = FieldCollision.BIOBUZZ;
            else if (bodies.length == 0) throw new IllegalArgumentException("No enabled colliders");
            else field = FieldCollision.custom(bodies);
            if (field.overlapsOrigin()) throw new IllegalArgumentException("Collider overlaps the field at the reset pose");
            if (hw == null) return field;
            if (probe) {
                if (field.overlaps(hw.currentPose())) throw new IllegalArgumentException("Collider overlaps the field at the current pose");
            } else {
                if (!hw.initializeDrive(field, start))
                    throw new IllegalArgumentException("Collider overlaps the field at the current or selected pose");
                hw.attach(next);
            }
            return field;
        }
    }

    public void reportPartWiring(Map<String, Object> frame) {
        if (physics != null) frame.put("physics", physics.frame());
        if (wiring != null) wiring.report(frame);
        frame.put("drivetrain", wiring == null ? "UNCONFIGURED" : wiring.drivetrain.status());
        var targets = wiring == null ? Map.<String,String>of() : wiring.targets();
        frame.put("bindingTargets", targets);
        frame.put("unbound", registry.entries().stream().filter(e -> e.implementation() instanceof VirtualMotor ||
                e.implementation() instanceof VirtualServo || e.implementation() instanceof VirtualCRServo)
                .map(Registry.Entry::name).filter(name -> !targets.containsKey(name)).toList());
    }

    /** Called only on an isolated registration. Exercise the same SDK and step path as an OpMode. */
    public void testBinding(String id, PartWiring.Spec spec, Map<String,Object> result) {
        for (var binding : spec.bindings()) {
            if (!id.equals(binding.id()) || !binding.enabled() ||
                    !binding.nodeId().equals(wiring.targets().get(binding.hardwareName()))) continue;
            var device = hardwareMap().get(binding.hardwareName());
            if (device instanceof VirtualServo servo) servo.setPosition(.75);
            else if (device instanceof VirtualCRServo cr) cr.setPower(.5);
            else ((VirtualMotor)device).setPower(.5);
            for (int i=0; i<10; i++) advance(.02);
            reportPartWiring(result);
            result.put("hardware", snapshot());
            return;
        }
        throw new IllegalArgumentException("Missing, disabled or conflicting binding");
    }

    public void advance(double seconds) {
        if (!Double.isFinite(seconds) || seconds < 0) {
            throw new IllegalArgumentException("Step duration must be finite and nonnegative");
        }
        if (stopped || seconds == 0) return;
        for (var entry : registry.entries()) entry.implementation().advance(seconds);
        if (physics != null && !"READY".equals(wiring.drivetrain.status()))
            throw new IllegalStateException("Drive binding lost during physics session");
        var motion = physics != null ? physics.advance(seconds)
                : wiring == null ? drive.stationary() : wiring.drivetrain.advance(drive);
        for (var entry : registry.entries()) {
            if (entry.implementation() instanceof VirtualImu imu) imu.sample(motion, seconds);
            if (entry.implementation() instanceof SensorSpec.Probe probe)
                probe.sample(scene.observe(currentPose(), probe.spec()));
            if (entry.implementation() instanceof VirtualPinpoint odo)
                odo.integrate(motion.forward(), motion.left(), motion.turn(), seconds);
        }
    }

    // Only called on a newly registered replacement, before user code sees its devices.
    public boolean initializeDrive(FieldCollision candidate, double[] start) {
        if (!drive.initialize(candidate, start)) return false;
        if (start != null) {
            var initial = drive.stationary();
            for (var entry : registry.entries()) {
                if (entry.implementation() instanceof VirtualImu imu) imu.sample(initial, 0);
                if (entry.implementation() instanceof SensorSpec.Probe probe)
                    probe.sample(scene.observe(currentPose(), probe.spec()));
            }
        }
        return true;
    }

    public Object pose() { return currentPose(); }

    /** Static geometry is sent once per registration, never as a source of SDK readings. */
    public Object sceneLayout() {
        var probes = registry.entries().stream().map(Registry.Entry::implementation)
                .filter(SensorSpec.Probe.class::isInstance).map(SensorSpec.Probe.class::cast)
                .map(SensorSpec.Probe::spec)
                .filter(s -> !s.kind().equals("LED") &&
                        (SensorSpec.ADDRESSES.containsKey(s.kind()) || "SCENE".equals(s.source())))
                .toList();
        return probes.isEmpty() ? null : Map.of("targets", scene.targets(), "probes", probes);
    }

    public void stop() {
        if (stopped) return;
        stopped = true;
        if (physics != null) physics.close();
        if (wiring != null) wiring.detach();
        for (var entry : registry.entries()) entry.implementation().close();
    }

    public Map<String, Object> snapshot() {
        Map<String, Object> result = new LinkedHashMap<>();
        registry.entries().forEach(e -> result.put(e.name(), e.implementation().snapshot()));
        return result;
    }
}
