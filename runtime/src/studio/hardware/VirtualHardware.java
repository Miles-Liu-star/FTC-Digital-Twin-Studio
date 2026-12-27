package studio.hardware;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonElement;
import com.google.gson.JsonParseException;
import com.google.gson.Strictness;
import com.qualcomm.robotcore.hardware.HardwareDevice;
import com.qualcomm.robotcore.hardware.HardwareMap;

import java.io.IOException;
import java.io.Reader;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** One isolated hardware registry per OpMode execution. Only advance() moves simulated time. */
public final class VirtualHardware {
    private record Motor(String name, Double ticksPerRevolution, String direction) {}
    private record Pinpoint(String name, Double xOffsetMm, Double yOffsetMm, Boolean xReversed, Boolean yReversed) {
        VirtualPinpoint create() {
            if (xOffsetMm == null || yOffsetMm == null || !Double.isFinite(xOffsetMm) || !Double.isFinite(yOffsetMm)
                    || xReversed == null || yReversed == null)
                throw new IllegalArgumentException(name + ": Pinpoint needs finite X/Y offsets and both encoder directions");
            return new VirtualPinpoint(name, xOffsetMm, yOffsetMm, xReversed, yReversed);
        }
    }
    private record Config(Map<String, Registry.Hub> hubInfo,
                          Bench testBench, List<Motor> motors, List<String> servos, List<String> crServos, List<String> imus,
                          List<String> hubs, Map<String, Registry.Connection> connections, List<Pinpoint> pinpoints,
                          PlanarDrive.Config drive) {}

    record Bench(double maxTicksPerSecond, double responseSeconds, double brakeSeconds, double coastSeconds) {
        void validate() {
            positive("maxTicksPerSecond", maxTicksPerSecond);
            positive("responseSeconds", responseSeconds);
            positive("brakeSeconds", brakeSeconds);
            positive("coastSeconds", coastSeconds);
        }
    }

    private Registry registry;
    private PlanarDrive drive;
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
        if (!profile.has("studioVersion")) return;
        int version = integer(profile.get("studioVersion"), "studioVersion");
        if (version != 2) throw new IllegalArgumentException("Unsupported studioVersion " + version);
        if (!profile.has("hubs") || !profile.get("hubs").isJsonArray()
                || !profile.has("hubInfo") || !profile.get("hubInfo").isJsonObject())
            throw new IllegalArgumentException("Studio v2 requires hubs and hubInfo");
        var connections = profile.get("connections");
        if (connections == null || connections.isJsonNull()) return;
        if (!connections.isJsonObject()) throw new IllegalArgumentException("connections must be an object");
        for (var wire : connections.getAsJsonObject().entrySet()) {
            if (!wire.getValue().isJsonObject()) continue;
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
        for (String name : config.imus) next.register("IMU", new VirtualImu(name), wires.get(name));
        if (config.pinpoints != null) for (Pinpoint spec : config.pinpoints) {
            if (spec == null) throw new IllegalArgumentException("Missing Pinpoint definition");
            next.register("GoBildaPinpointDriver", spec.create(), wires.get(spec.name));
        }
        var devices = next.devices();
        for (String name : wires.keySet()) {
            if (!devices.containsKey(name)) throw new IllegalArgumentException("Unknown connection " + name);
        }
        var nextDrive = new PlanarDrive(config.drive, devices);
        if (registry != null) stop();
        drive = nextDrive;
        var initial = drive.advance();
        for (var entry : next.entries()) {
            if (entry.implementation() instanceof VirtualImu imu) imu.sample(initial, 0);
        }
        stopped = false;
        registry = next;
        profile = candidate;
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
    public boolean unregister(String name) { return registry.unregister(name); }
    public Map<String, HardwareDevice> devices() { return registry.devices(); }
    public List<?> reports() { return registry.reports(); }
    public int unsupportedCount() {
        return registry.entries().stream().mapToInt(e -> e.implementation().unsupportedCount()).sum();
    }

    /** Exact configuration loaded at init, even if the file is edited during a run. */
    public JsonElement profile() { return profile.deepCopy(); }

    public void advance(double seconds) {
        if (!Double.isFinite(seconds) || seconds < 0) {
            throw new IllegalArgumentException("Step duration must be finite and nonnegative");
        }
        if (stopped || seconds == 0) return;
        for (var entry : registry.entries()) entry.implementation().advance(seconds);
        var motion = drive.advance();
        for (var entry : registry.entries()) {
            if (entry.implementation() instanceof VirtualImu imu) imu.sample(motion, seconds);
            if (entry.implementation() instanceof VirtualPinpoint odo)
                odo.integrate(motion.forward(), motion.left(), motion.turn(), seconds);
        }
    }

    public Object pose() { return drive.pose(); }

    public void stop() {
        if (stopped) return;
        stopped = true;
        for (var entry : registry.entries()) entry.implementation().close();
    }

    public Map<String, Object> snapshot() {
        Map<String, Object> result = new LinkedHashMap<>();
        registry.entries().forEach(e -> result.put(e.name(), e.implementation().snapshot()));
        return result;
    }
}
