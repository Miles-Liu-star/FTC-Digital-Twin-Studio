package studio.hardware;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonElement;
import com.google.gson.JsonParseException;
import com.google.gson.Strictness;
import com.qualcomm.robotcore.hardware.HardwareDevice;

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
    private record Motor(String name, Double ticksPerRevolution) {}
    private record Config(Bench testBench, List<Motor> motors, List<String> servos, List<String> imus) {}

    record Bench(double maxTicksPerSecond, double responseSeconds, double brakeSeconds, double coastSeconds) {
        void validate() {
            positive("maxTicksPerSecond", maxTicksPerSecond);
            positive("responseSeconds", responseSeconds);
            positive("brakeSeconds", brakeSeconds);
            positive("coastSeconds", coastSeconds);
        }
    }

    private final Map<String, VirtualDevice> registry = new LinkedHashMap<>();
    private final JsonElement profile;

    public VirtualHardware(Path jsonFile) throws IOException {
        Gson gson = new GsonBuilder().setStrictness(Strictness.STRICT).create();
        Config config;
        try (Reader input = Files.newBufferedReader(jsonFile)) {
            profile = gson.fromJson(input, JsonElement.class);
            config = gson.fromJson(profile, Config.class);
        } catch (JsonParseException error) {
            throw new IllegalArgumentException("Invalid hardware config " + jsonFile + ": " + error.getMessage(), error);
        }
        if (config == null || config.motors == null || config.servos == null || config.imus == null) {
            throw new IllegalArgumentException("Hardware config requires motors, servos and imus arrays");
        }
        if (config.testBench != null) config.testBench.validate();
        for (Motor motor : config.motors) {
            if (motor == null || config.testBench == null) {
                throw new IllegalArgumentException("Each motor requires a name and a shared testBench");
            }
            if (motor.ticksPerRevolution != null) positive("ticksPerRevolution", motor.ticksPerRevolution);
            register(new VirtualMotor(motor.name, config.testBench, motor.ticksPerRevolution));
        }
        for (String name : config.servos) register(new VirtualServo(name));
        for (String name : config.imus) register(new StationaryImu(name));
    }

    private static void positive(String field, double value) {
        if (!Double.isFinite(value) || value <= 0) {
            throw new IllegalArgumentException(field + " must be positive and finite");
        }
    }

    private void register(VirtualDevice device) {
        String name = device.getDeviceName();
        if (name == null || name.isBlank() || !name.equals(name.strip())) {
            throw new IllegalArgumentException("Hardware name must be nonempty without surrounding spaces");
        }
        if (registry.putIfAbsent(name, device) != null) {
            throw new IllegalArgumentException("Duplicate hardware name: " + name);
        }
    }

    public Map<String, HardwareDevice> devices() {
        return Collections.unmodifiableMap(registry);
    }

    /** Exact configuration loaded at init, even if the file is edited during a run. */
    public JsonElement profile() { return profile.deepCopy(); }

    public void advance(double seconds) {
        if (!Double.isFinite(seconds) || seconds < 0) {
            throw new IllegalArgumentException("Step duration must be finite and nonnegative");
        }
        for (VirtualDevice device : registry.values()) device.advance(seconds);
    }

    public void stop() {
        for (VirtualDevice device : registry.values()) device.close();
    }

    public Map<String, Object> snapshot() {
        Map<String, Object> result = new LinkedHashMap<>();
        registry.forEach((name, device) -> result.put(name, device.snapshot()));
        return result;
    }
}
