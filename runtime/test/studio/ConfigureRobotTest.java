package studio;

import com.google.gson.JsonObject;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.hardware.DcMotorEx;

import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Map;
import java.util.concurrent.atomic.AtomicBoolean;

/** Apply saved wiring through the desktop protocol, then run ordinary SDK OpModes. */
public final class ConfigureRobotTest {
    private static final Path PROJECT = Path.of("runtime/fixtures/configure");
    private static final Map<String, String> OLD = Map.of("cmd", "init", "className", "fixture.ShooterProbe");
    private static final Map<String, String> NEW = Map.of("cmd", "init", "className", "fixture.FlywheelProbe");

    private static JsonObject profile(Path source) throws Exception {
        var robot = Main.JSON.fromJson("""
                {
                  "studioVersion": 2,
                  "hubs": ["Control", "Expansion"],
                  "hubInfo": {
                    "Control": {"id":"virtual-control", "type":"ControlHub"},
                    "Expansion": {"id":"virtual-expansion", "type":"ExpansionHub"}
                  },
                  "motors": [{"name":"shooter0","direction":"REVERSE"},
                             {"name":"shooter1","direction":"FORWARD"},
                             {"name":"shooter2","direction":"FORWARD"}],
                  "servos": ["grip"], "crServos": ["roller"], "imus": [],
                  "connections": {
                    "shooter0": {"id":"motor-0","hub":"Control","port":0},
                    "shooter1": {"id":"motor-1","hub":"Control","port":1},
                    "shooter2": {"id":"motor-2","hub":"Expansion","port":0},
                    "grip":     {"id":"servo-0","hub":"Control","port":0},
                    "roller":   {"id":"servo-1","hub":"Control","port":1}
                  }
                }
                """, JsonObject.class);
        robot.add("testBench", Main.JSON.fromJson(Files.readString(source), JsonObject.class).get("testBench"));
        return robot;
    }

    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }

    private static JsonObject send(Session session, Map<String, ?> request, String state) throws Exception {
        var frame = Main.JSON.fromJson(Main.process(session, Main.JSON.toJson(request)), JsonObject.class);
        check(frame.get("state").getAsString().equals(state), request + " returned " + frame);
        return frame;
    }

    private static void reject(Session session, Map<String, ?> request, String... details) throws Exception {
        try {
            Main.process(session, Main.JSON.toJson(request));
            throw new AssertionError("Unexpected success: " + request);
        } catch (IllegalArgumentException | IllegalStateException error) {
            for (String detail : details)
                check(error.getMessage().contains(detail), "Expected " + detail + " in " + error);
            check(session.errorCategory(error) == Session.ErrorCategory.HARDWARE_REGISTRATION,
                    "Wrong category for " + error);
        }
    }

    private static void runFlywheel(Session session) throws Exception {
        var init = send(session, NEW, "INIT");
        var lines = init.getAsJsonArray("telemetry").toString();
        check(lines.contains("Motor ports : 0 / 0") && lines.contains("Servo ports : 0 / 1")
                && lines.contains("Direction : REVERSE"), "SDK wiring mismatch: " + lines);
        send(session, Map.of("cmd", "start"), "RUNNING");
        send(session, Map.of("cmd", "step"), "RUNNING");
        var frame = send(session, Map.of("cmd", "step"), "RUNNING");
        var devices = frame.getAsJsonObject("hardware");
        var motor = devices.getAsJsonObject("Flywheel");
        int ticks = motor.get("encoder").getAsInt();
        check(ticks > 0 && motor.get("shaftEncoder").getAsInt() == -ticks && motor.get("power").getAsDouble() == 0.5,
                "Flywheel direction or movement: " + motor);
        check(frame.getAsJsonArray("telemetry").contains(Main.JSON.toJsonTree("Flywheel : " + ticks)),
                "Encoder reading and program telemetry disagree");
        check(devices.getAsJsonObject("shooter2").get("power").getAsDouble() == 0,
                "Control Hub output affected Expansion Hub port 0");
        check(devices.getAsJsonObject("grip").get("position").getAsDouble() == 0.75
                && devices.getAsJsonObject("roller").get("power").getAsDouble() == -0.25, "Wrong servo outputs");
    }

    public static void main(String[] args) throws Exception {
        Path root = Files.createTempDirectory("studio-configure-");
        Path before = root.resolve("original.json"), after = root.resolve("renamed profile.json");
        Path conflict = root.resolve("conflict.json");
        try {
            var robot = profile(Path.of(args[0]));
            Files.writeString(before, robot.toString());
            var wires = robot.getAsJsonObject("connections");
            robot.getAsJsonArray("motors").get(0).getAsJsonObject().addProperty("name", "Flywheel");
            wires.add("Flywheel", wires.remove("shooter0"));
            Files.writeString(after, robot.toString());
            try (Session session = new Session(PROJECT, before)) {
                send(session, OLD, "INIT");
                send(session, Map.of("cmd", "start"), "RUNNING");
                send(session, Map.of("cmd", "step"), "RUNNING");
                var original = (DcMotorEx) OpMode.blackboard.get("original.motor");
                var stopped = (AtomicBoolean) OpMode.blackboard.get("original.stopped");
                check(original.getPower() == 0.25 && !stopped.get(), "Old OpMode did not run");
                var applied = send(session, Map.of("cmd", "apply", "config", after.toString()), "IDLE");
                check(stopped.get() && !original.isMotorEnabled() && original.getPower() == 0,
                        "Apply did not stop the previous OpMode and retire its devices");
                var devices = applied.getAsJsonObject("hardware");
                check(devices.size() == 6 && devices.has("imu") && devices.has("Flywheel") && !devices.has("shooter0")
                        && applied.get("hubCount").getAsInt() == 2
                        && applied.getAsJsonObject("diagnostics").getAsJsonArray("devices").size() == 6
                        && applied.get("tick").getAsLong() == 0 && applied.getAsJsonArray("telemetry").isEmpty()
                        && applied.getAsJsonObject("diagnostics").get("config").getAsString().equals(after.toString()),
                        "Stale profile after apply: " + applied);
                reject(session, OLD, "shooter0", "not configured");
                runFlywheel(session);
                reject(session, Map.of("cmd", "step", "gamepad1", Map.of("a", true)), "missing", "not configured");
                runFlywheel(session);
                reject(session, Map.of("cmd", "step", "gamepad1", Map.of("b", true)), "Flywheel", "type mismatch");
                for (String device : new String[] {"shooter1", "roller"}) {
                    var invalid = robot.deepCopy();
                    invalid.getAsJsonObject("connections").getAsJsonObject(device).addProperty("port", 0);
                    Files.writeString(conflict, invalid.toString());
                    reject(session, Map.of("cmd", "apply", "config", conflict.toString()), "port");
                }
                runFlywheel(session);
                var reset = send(session, Map.of("cmd","reset"), "IDLE");
                check(reset.equals(applied) && Files.readString(after).equals(robot.toString()),
                        "RESET changed applied Hub, port, device name or saved profile");
                runFlywheel(session);
                System.out.println("PASS P2 RESET matches applied two-Hub snapshot, saved bytes and SDK ports after restart");
                var finalDevices = send(session, Map.of("cmd", "stop"), "STOPPED").getAsJsonObject("hardware");
                check(finalDevices.getAsJsonObject("roller").get("power").getAsDouble() == 0, "CRServo did not stop");
                Files.writeString(after, "{}");
                reject(session, NEW, "motors");
                var failed = send(session, Map.of("cmd","status"), "ERROR");
                check(!failed.has("hardware") && failed.getAsJsonObject("diagnostics").getAsJsonArray("devices").isEmpty(),
                        "Failed profile retained stale registry");
                Files.writeString(after, robot.toString());
                runFlywheel(session);
                System.out.println("PASS P2 failed profile invalidates stale devices, same-session repair and rerun");
            }
            // A fresh SDK session must work with the saved file alone.
            try (Session reopened = new Session(PROJECT, after)) { runFlywheel(reopened); }
        } finally {
            Files.deleteIfExists(before);
            Files.deleteIfExists(after);
            Files.deleteIfExists(conflict);
            Files.deleteIfExists(root);
        }
        System.out.println("PASS Configure Robot: live apply, restart, renamed SDK mappings, lookup errors, "
                + "independent Hub ports, conflicts, motor direction, encoder, Servo and CRServo");
    }
}
