package studio;

import com.google.gson.JsonObject;
import com.qualcomm.robotcore.eventloop.opmode.DesktopServices;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.OpModeManagerImpl.ForceStopException;
import com.qualcomm.robotcore.hardware.DcMotor;
import com.qualcomm.robotcore.hardware.HardwareMap;
import com.qualcomm.robotcore.hardware.Servo;
import studio.hardware.VirtualHardware;

import java.io.IOException;
import java.nio.file.Path;
import java.util.LinkedHashMap;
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
            case "list" -> { return Map.of("state", state, "opModes", project.modes()); }
            case "init" -> init(required(request, "className"));
            case "start" -> {
                require(state == State.INIT, command);
                services.start(mode);
                applyInput(request);
                state = State.RUNNING;
                callback(mode::start);
            }
            case "step" -> {
                require(active(), command);
                // Evolve the previous command over the elapsed interval, then sample and control.
                hardware.advance(DesktopPlatform.STEP_NS / 1e9);
                DesktopPlatform.advance();
                tick++;
                applyInput(request);
                callback(state == State.INIT ? mode::init_loop : mode::loop);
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
        mode = project.load(id);
        hardware = new VirtualHardware(config);
        var map = new HardwareMap(null, null);
        hardware.devices().forEach((name, device) -> {
            if (device instanceof DcMotor motor) map.dcMotor.put(name, motor);
            else if (device instanceof Servo servo) map.servo.put(name, servo);
            else map.put(name, device);
        });
        services = new DesktopServices(mode, map);
        state = State.INIT;
        mode.resetRuntime();
        callback(mode::init);
    }

    private void applyInput(JsonObject request) {
        mode.gamepad1.copy(Gamepads.sample(request, "gamepad1"));
        mode.gamepad2.copy(Gamepads.sample(request, "gamepad2"));
    }

    private void callback(Runnable action) {
        mode.time = mode.getRuntime();
        try {
            action.run();
            mode.telemetry.update();
            if (services.stopping()) close();
        } catch (ForceStopException terminated) {
            state = State.STOPPED;
            hardware.stop();
        }
    }

    private Map<String, Object> snapshot() {
        var data = new LinkedHashMap<String, Object>();
        data.put("state", state);
        data.put("tick", tick);
        data.put("time", DesktopPlatform.nanoTime() / 1e9);
        data.put("telemetry", services.telemetry());
        data.put("hardware", hardware.snapshot());
        return data;
    }

    /** Avoid invoking further user callbacks after an exception. */
    void abort() {
        if (hardware != null) hardware.stop();
        state = State.IDLE;
        mode = null;
        services = null;
        hardware = null;
    }

    @Override public void close() {
        if (!active()) return;
        state = State.STOPPED;
        try {
            mode.time = mode.getRuntime();
            mode.stop();
            mode.telemetry.update();
        } finally {
            hardware.stop();
        }
    }
}
