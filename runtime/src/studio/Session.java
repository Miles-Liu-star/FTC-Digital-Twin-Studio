package studio;

import com.google.gson.JsonObject;
import com.qualcomm.robotcore.eventloop.opmode.DesktopServices;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.LinearOpMode;
import com.qualcomm.robotcore.eventloop.opmode.OpModeManagerImpl.ForceStopException;
import studio.hardware.VirtualHardware;
import studio.diagnostics.TelemetryProbe;

import java.io.IOException;
import java.nio.file.Path;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** The caller drives the clock by sending step commands. Pausing sends no commands. */
final class Session implements AutoCloseable {
    private enum State { IDLE, INIT, RUNNING, STOPPED }

    private final TeamProject project;
    private final Path config;
    private OpMode mode;
    private VirtualHardware hardware;
    private DesktopServices services;
    private State state = State.IDLE;
    private long tick;

    Session(Path root, Path config) throws IOException {
        this.project = new TeamProject(root);
        this.config = config;
    }

    Map<String, Object> execute(JsonObject request) throws ReflectiveOperationException, IOException {
        String command = required(request, "cmd");
        switch (command) {
            case "list" -> {
                if (state == State.IDLE) {
                    if (hardware != null) hardware.stop();
                    hardware = null;
                    services = null;
                    hardware = new VirtualHardware(config);
                }
                return Map.of("state", state, "opModes", project.modes(), "diagnostics", diagnostics());
            }
            case "init" -> init(required(request, "className"));
            case "start" -> {
                require(state == State.INIT, command);
                if (mode instanceof LinearOpMode linear) {
                    if (services.finished(linear)) { close(); break; }
                    applyInput(request);
                    state = State.RUNNING;
                    services.start(mode);
                } else {
                    services.start(mode);
                    applyInput(request);
                    state = State.RUNNING;
                    callback(mode::start);
                }
            }
            case "step" -> {
                require(active(), command);
                // Evolve the previous command over the elapsed interval, then sample and control.
                hardware.advance(DesktopPlatform.STEP_NS / 1e9);
                DesktopPlatform.advance();
                tick++;
                if (mode instanceof LinearOpMode linear) {
                    services.iterate(linear, Gamepads.sample(request, "gamepad1"), Gamepads.sample(request, "gamepad2"));
                    if (services.finished(linear)) close();
                } else {
                    applyInput(request);
                    callback(state == State.INIT ? mode::init_loop : mode::loop);
                }
            }
            case "stop" -> {
                require(active() || state == State.STOPPED, command);
                close();
            }
            default -> throw new IllegalArgumentException("Unknown command " + command);
        }
        var frame = snapshot();
        if (command.equals("init")) {
            frame.put("profile", hardware.profile());
            frame.put("sdk", "12.0.0");
            frame.put("stepNanos", DesktopPlatform.STEP_NS);
        }
        return frame;
    }

    private static String required(JsonObject request, String key) {
        if (!request.has(key) || !request.get(key).isJsonPrimitive() || !request.getAsJsonPrimitive(key).isString())
            throw new IllegalArgumentException("Missing string " + key);
        return request.get(key).getAsString();
    }

    private boolean active() { return state == State.INIT || state == State.RUNNING; }

    private void require(boolean valid, String cmd) {
        if (!valid) throw new IllegalStateException("Cannot " + cmd + " in " + state);
    }

    private void init(String id) throws IOException, ReflectiveOperationException {
        require(!active(), "init");
        state = State.IDLE;
        tick = 0;
        DesktopPlatform.reset();
        OpMode.blackboard.clear();
        if (hardware != null) hardware.stop();
        services = null;
        hardware = null;
        mode = null;
        hardware = new VirtualHardware(config);
        mode = id.equals(TelemetryProbe.class.getName()) ? new TelemetryProbe(hardware.profile().getAsJsonObject())
                : project.load(id);
        services = new DesktopServices(mode, hardware.hardwareMap());
        state = State.INIT;
        mode.resetRuntime();
        if (mode instanceof LinearOpMode linear) services.initLinear(linear);
        else callback(mode::init);
    }

    private void applyInput(JsonObject request) {
        mode.gamepad1.copy(Gamepads.sample(request, "gamepad1"));
        mode.gamepad2.copy(Gamepads.sample(request, "gamepad2"));
    }

    private void callback(Runnable action) {
        mode.time = mode.getRuntime();
        try {
            var before = services.latest();
            action.run();
            if (services.latest() == before) mode.telemetry.update();
            if (services.stopping()) close();
        } catch (ForceStopException terminated) {
            state = State.STOPPED;
            services.seal();
            hardware.stop();
        }
    }

    Map<String, Object> diagnostics() {
        return diagnostics(services == null ? null : services.latest());
    }

    private Map<String, Object> diagnostics(DesktopServices.Publication publication) {
        return Map.of("controller", state == State.IDLE ? "READY" : state.name(),
                "thread", services == null ? "NOT_APPLICABLE" : services.thread(),
                "config", config.toString(),
                "devices", hardware == null ? List.of() : hardware.reports(),
                "unsupportedCount", hardware == null ? 0 : hardware.unsupportedCount(),
                "telemetrySequence", publication == null ? 0 : publication.sequence(),
                "telemetryTime", publication == null ? 0 : publication.seconds());
    }

    private Map<String, Object> snapshot() {
        var publication = services.latest();
        var data = new LinkedHashMap<String, Object>();
        data.put("state", state);
        data.put("linear", mode instanceof LinearOpMode);
        data.put("diagnostics", diagnostics(publication));
        data.put("tick", tick);
        data.put("time", DesktopPlatform.nanoTime() / 1e9);
        data.put("telemetry", publication.lines());
        data.put("hardware", hardware.snapshot());
        data.put("pose", hardware.pose());
        return data;
    }

    /** Avoid invoking further user callbacks after an exception. */
    void abort() {
        if (active() && mode instanceof LinearOpMode linear) {
            try { services.stopLinear(linear); }
            catch (RuntimeException | LinkageError ignored) { /* already reported by caller */ }
        }
        if (hardware != null) hardware.stop();
        if (services != null) services.seal();
        state = State.IDLE;
        mode = null;
    }

    @Override public void close() {
        if (!active()) {
            if (hardware != null) hardware.stop();
            return;
        }
        state = State.STOPPED;
        try {
            mode.time = mode.getRuntime();
            if (mode instanceof LinearOpMode linear) services.stopLinear(linear);
            else {
                var before = services.latest();
                mode.stop();
                if (services.latest() == before) mode.telemetry.update();
            }
        } finally {
            services.seal();
            hardware.stop();
        }
    }
}
