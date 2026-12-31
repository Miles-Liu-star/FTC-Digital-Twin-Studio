package studio;

import com.google.gson.JsonObject;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;

import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.util.*;

/** Test the same JSON protocol as the WPF app, including real compilation and SDK telemetry. */
public final class RuntimeTest {
    private static final Path BENCH = Path.of("runtime/fixtures/lifecycle");

    private final Session session;
    private JsonObject frame;

    private RuntimeTest(Path project, Path config) throws Exception {
        session = new Session(project, config);
    }

    private void send(String command, String fields, String state) throws Exception {
        String line = "{\"cmd\":\"" + command + "\"" + (fields.isEmpty() ? "" : "," + fields) + "}";
        frame = Main.JSON.fromJson(Main.process(session, line), JsonObject.class);
        check(frame.get("state").getAsString().equals(state), command + ": " + frame);
    }

    private void init(String id) throws Exception {
        send("init", "\"className\":\"" + id + "\"", "INIT");
        near(0, frame.get("time").getAsDouble());
        int extra = frame.getAsJsonObject("profile").has("sensors")
                ? frame.getAsJsonObject("profile").getAsJsonArray("sensors").size() : 0;
        check(devices().size() == 10 + extra, "expected motion fixture and configured sensors");
    }

    private void step(String fields) throws Exception { send("step", fields, "RUNNING"); }
    private JsonObject devices() { return frame.getAsJsonObject("hardware"); }
    private JsonObject device(String name) { return devices().getAsJsonObject(name); }
    private double read(String name, String key) { return device(name).get(key).getAsDouble(); }

    private void telemetry(String fragment) {
        check(frame.get("telemetry").toString().contains(fragment), "missing " + fragment + " in " + frame.get("telemetry"));
    }

    private void stopped() {
        for (var entry : devices().entrySet()) {
            var d = entry.getValue().getAsJsonObject();
            if (!d.get("type").getAsString().equals("motor")) continue;
            near(0, d.get("power").getAsDouble());
            near(0, d.get("velocity").getAsDouble());
            check(!d.get("enabled").getAsBoolean(), entry.getKey() + " still enabled");
        }
    }

    private Session.ErrorCategory reject(String line, String reason) throws Exception {
        try {
            Main.process(session, line);
            throw new AssertionError("Accepted invalid command " + line);
        } catch (IllegalStateException | IllegalArgumentException expected) {
            check(expected.getMessage().contains(reason), expected.toString());
            return session.errorCategory(expected);
        }
    }

    private static void stationErrors(Path config) throws Exception {
        Path root = Files.createTempDirectory("station-errors-");
        Path sources = Files.createDirectories(root.resolve("src/main/java"));
        Path program = sources.resolve("BadTelemetry.java"), profile = root.resolve("robot.json");
        try {
            Files.writeString(program, """
                    @com.qualcomm.robotcore.eventloop.opmode.TeleOp
                    public class BadTelemetry extends com.qualcomm.robotcore.eventloop.opmode.OpMode {
                        public void init() { hardwareMap.get("lf"); }
                        public void loop() { telemetry.addData("invalid", "%d", "text"); telemetry.update(); }
                    }
                    """);
            Files.writeString(profile, "{}");
            var test = new RuntimeTest(root, profile);
            String init = "{\"cmd\":\"init\",\"className\":\"BadTelemetry\"}";
            test.send("list", "", "IDLE");
            check(test.frame.get("opModes").toString().contains("BadTelemetry")
                    && test.frame.get("errorCategory").getAsString().equals("HARDWARE_REGISTRATION")
                    && test.frame.get("error").getAsString().contains("motors"), "profile hid discovery");
            check(test.reject(init, "motors") == Session.ErrorCategory.HARDWARE_REGISTRATION, "profile category");
            Files.writeString(profile, "{\"motors\":[],\"servos\":[],\"imus\":[]}");
            check(test.reject(init, "not configured") == Session.ErrorCategory.HARDWARE_REGISTRATION, "lookup category");
            Files.write(profile, Files.readAllBytes(config));
            test.init("BadTelemetry");
            test.send("start", "", "RUNNING");
            check(test.reject("{\"cmd\":\"step\"}", "java.lang.String") == Session.ErrorCategory.TELEMETRY,
                    "SDK telemetry category");
            test.session.close();
        } finally {
            Files.deleteIfExists(profile);
            Files.deleteIfExists(program);
            Files.deleteIfExists(sources);
            Files.deleteIfExists(root.resolve("src/main"));
            Files.deleteIfExists(root.resolve("src"));
            Files.deleteIfExists(root);
        }
        System.out.println("PASS hardware registration, runtime profile recovery and SDK telemetry errors");
    }

    private void bench() throws Exception {
        check(reject("{\"cmd\":\"start\"}", "Cannot start") == Session.ErrorCategory.RUNTIME_INITIALIZATION,
                "initialization category");
        init("fixture.MotorCycle");
        send("step", "", "INIT");
        telemetry("Waiting (s) : 0.02");
        send("start", "\"gamepad1\":{\"a\":true}", "STOPPED");
        stopped();
        init("fixture.MotorCycle");
        send("step", "", "INIT");
        send("start", "", "RUNNING");
        step("");
        telemetry("Run time (s) : 0.02");
        telemetry("Encoder (ticks) : 3");
        near(3, read("benchMotor", "encoder"));
        for (int i = 2; i <= 249; i++) {
            step("");
            if (i == 100) near(-0.5, read("benchMotor", "power"));
            if (i == 200) near(0, read("benchMotor", "power"));
        }
        send("step", "", "STOPPED");
        telemetry("Bench stopped");
        stopped();
        near(5.02, frame.get("time").getAsDouble());
        reject("{\"cmd\":\"step\"}", "Cannot step");
        init("fixture.MotorCycle");
        check(reject("{\"cmd\":\"step\",\"gamepad1\":{\"left_trigger\":-1}}", "Axis outside")
                == Session.ErrorCategory.INPUT, "gamepad category");
        reject("{\"cmd\":\"start\"}", "Cannot start");
        System.out.println("PASS iterative Autonomous: init_loop, SDK clock, input edge, 250 ticks, self-stop, errors");
    }

    private void mount() throws Exception {
        send("collisions", "\"bodies\":null,\"wiringSpec\":"+Main.JSON.toJson(studio.hardware.WheelFixture.model()),frame==null ? "IDLE" : frame.get("state").getAsString());
    }

    private void stationReset() throws Exception {
        send("reset", "", "IDLE");
        mount();
        send("reset", "", "IDLE");
        var baseline = frame;
        check(frame.get("tick").getAsLong() == 0 && frame.get("time").getAsDouble() == 0
                && frame.getAsJsonArray("telemetry").isEmpty() && sequence() == 0
                && diagnostics().get("thread").getAsString().equals("NOT_APPLICABLE"), "invalid initial reset");
        init("fixture.MotionFeedback");
        send("start", "", "RUNNING");
        for (int i = 0; i < 15; i++) step("");
        check(sequence() > 0 && read("lf", "encoder") != 0 && !frame.get("pose").equals(baseline.get("pose")),
                "no motion before reset");
        OpMode.blackboard.put("station-reset", true);
        send("reset", "", "IDLE");
        check(baseline.equals(frame) && OpMode.blackboard.isEmpty(), "reset retained run state");
        reject("{\"cmd\":\"start\"}", "Cannot start");
        send("reset", "", "IDLE");
        check(baseline.equals(frame), "failed command poisoned reset");
        init("fixture.MotorCycle");
        send("stop", "", "STOPPED");
        send("reset", "", "IDLE");
        check(baseline.equals(frame), "post-stop reset did not restore initial hardware");
        session.close();
        System.out.println("PASS same-session reset from IDLE, RUNNING, error and STOPPED, including hardware and pose");
    }

    private JsonObject diagnostics() { return frame.getAsJsonObject("diagnostics"); }
    private long sequence() { return diagnostics().get("telemetrySequence").getAsLong(); }

    private double measurement(String key) {
        String prefix = key + " : ";
        for (var line : frame.getAsJsonArray("telemetry")) {
            var text = line.getAsString();
            if (text.startsWith(prefix)) return Double.parseDouble(text.substring(prefix.length()));
        }
        throw new AssertionError("missing " + key + " in " + frame.get("telemetry"));
    }

    private void probe() throws Exception {
        mount();
        init("fixture.MotionFeedback");
        telemetry("Studio · Telemetry probe");
        telemetry("State : INIT");
        send("start", "", "RUNNING");
        for (int i = 1; i <= 60; i++) {
            long previous = sequence();
            step("");
            check(sequence() == previous + 1, "duplicate or missing publication");
            near(0.02 * i, diagnostics().get("telemetryTime").getAsDouble());
            telemetry("State : RUNNING");
            telemetry("Pinpoint : READY");
            near(i, measurement("Loop"));
            near(0.02 * i, measurement("Time (s)"));
            near(read("lf", "encoder"), measurement("Encoder"));
            for (String[] field : List.of(new String[]{"lf","power","Power"}, new String[]{"imu","yaw","Heading"},
                    new String[]{"odo","x","X (mm)"}, new String[]{"odo","y","Y (mm)"})) {
                check(Math.abs(read(field[0], field[1]) - measurement(field[2])) < .001,
                        "telemetry and hardware disagree " + Arrays.toString(field));
            }
            if (i == 1 || i == 60) System.out.println("Probe " + frame.get("telemetry").toString().replace("·", "-"));
        }
        check(measurement("Encoder") > 10 && Math.abs(measurement("Heading")) > 0.1
                && Math.abs(measurement("X (mm)")) > 1, "frozen readings");
        send("stop", "", "STOPPED");
        telemetry("State : STOPPED");
        var last = frame;
        send("stop", "", "STOPPED");
        check(frame.equals(last), "publication changed after STOP");
        System.out.println("PASS telemetry: SDK addLine, addData, update, 60 live samples, STOP");
    }

    private List<String> replay() throws Exception {
        var frames = new ArrayList<String>();
        for (String line : Files.readAllLines(Path.of("runtime/fixtures/lifecycle.jsonl"))) frames.add(Main.process(session, line));
        return frames;
    }

    private void verifyRecording(List<String> frames) throws Exception {
        List<String> inputs = Files.readAllLines(Path.of("runtime/fixtures/lifecycle.jsonl"));
        for (int i = 0; i < inputs.size(); i++) {
            var input = Main.JSON.fromJson(inputs.get(i), JsonObject.class);
            input.add("expected", Main.JSON.fromJson(frames.get(i), JsonObject.class));
            Main.process(session, input.toString());
        }
        var init = Main.JSON.fromJson(inputs.get(0), JsonObject.class);
        var changed = Main.JSON.fromJson(frames.get(0), JsonObject.class);
        changed.getAsJsonObject("profile").getAsJsonObject("testBench").addProperty("maxTicksPerSecond", 123);
        init.add("expected", changed);
        reject(init.toString(), "Replay mismatch");
    }

    private static Map<Path, String> fingerprint(Path root) throws Exception {
        var hashes = new HashMap<Path, String>();
        var sha = MessageDigest.getInstance("SHA-256");
        try (var walk = Files.walk(root)) {
            for (Path p : walk.filter(Files::isRegularFile).toList())
                hashes.put(root.relativize(p), HexFormat.of().formatHex(sha.digest(Files.readAllBytes(p))));
        }
        return hashes;
    }

    public static void main(String[] args) throws Exception {
        Locale.setDefault(Locale.ROOT);
        Path root = Path.of(args[0]), config = Path.of(args[1]);
        stationErrors(config);
        new RuntimeTest(BENCH, config).stationReset();
        new RuntimeTest(BENCH, config).bench();
        new RuntimeTest(BENCH, config).probe();
        var empty = new RuntimeTest(null, null);
        empty.send("list", "\"autoSelect\":true", "IDLE");
        check(empty.frame.getAsJsonArray("opModes").isEmpty() && empty.diagnostics().get("config").isJsonNull()
                && empty.diagnostics().get("current").isJsonNull() && empty.diagnostics().getAsJsonArray("devices").isEmpty(),
                "implicit project, OpMode or configuration");
        empty.session.close();
        var noConfig = new RuntimeTest(BENCH, null);
        noConfig.send("list", "", "IDLE");
        check(noConfig.frame.getAsJsonArray("opModes").size() == 2 && !noConfig.frame.has("error"), "project-only discovery");
        noConfig.session.close();
        System.out.println("PASS no project, no config and project-only registration");
        Path src = (Files.isDirectory(root.resolve("TeamCode")) ? root.resolve("TeamCode") : root).resolve("src");
        var before = fingerprint(src);
        var project = new RuntimeTest(root, config);
        project.send("list", "", "IDLE");
        project.session.close();
        RuntimeTest run = new RuntimeTest(BENCH, config);
        var frames = run.replay();
        check(frames.equals(run.replay()), "replays differ");
        run.verifyRecording(frames);
        check(before.equals(fingerprint(src)), "TeamCode source files changed");
        System.out.println("PASS identical replays and unchanged TeamCode/src (" + before.size() + " files)");
    }

    private static void check(boolean ok, String reason) { if (!ok) throw new AssertionError(reason); }
    private static void near(double expected, double actual) {
        check(Math.abs(expected - actual) < 1e-6, expected + " != " + actual);
    }
}
