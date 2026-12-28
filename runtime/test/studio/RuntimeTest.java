package studio;

import com.google.gson.JsonObject;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;

import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.util.*;

/** Test the same JSON protocol as the WPF app, including real compilation and SDK telemetry. */
public final class RuntimeTest {
    private static final String PACKAGE = "org.firstinspires.ftc.teamcode.";
    private static final String GO = PACKAGE + "teleop.go";
    private static final String SHOVEL = PACKAGE + "teleop.ShovelCheck";
    private static final Path BENCH = Path.of("examples/bench");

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
        check(devices().size() == 17 + extra, "expected BioBuzz drivetrain and configured sensors");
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
        init("example.EncoderBench");
        send("step", "", "INIT");
        telemetry("Waiting (s) : 0.02");
        send("start", "\"gamepad1\":{\"a\":true}", "STOPPED");
        stopped();
        init("example.EncoderBench");
        send("step", "", "INIT");
        send("start", "", "RUNNING");
        step("");
        telemetry("Run time (s) : 0.02");
        telemetry("Encoder (ticks) : 3");
        near(3, read("lf", "encoder"));
        for (int i = 2; i <= 249; i++) {
            step("");
            if (i == 100) near(-0.5, read("lf", "power"));
            if (i == 200) near(0, read("lf", "power"));
        }
        send("step", "", "STOPPED");
        telemetry("Bench stopped");
        stopped();
        near(5.02, frame.get("time").getAsDouble());
        reject("{\"cmd\":\"step\"}", "Cannot step");
        init("example.EncoderBench");
        check(reject("{\"cmd\":\"step\",\"gamepad1\":{\"left_trigger\":-1}}", "Axis outside")
                == Session.ErrorCategory.INPUT, "gamepad category");
        reject("{\"cmd\":\"start\"}", "Cannot start");
        System.out.println("PASS iterative Autonomous: init_loop, SDK clock, input edge, 250 ticks, self-stop, errors");
    }

    private void stationReset() throws Exception {
        send("reset", "", "IDLE");
        var baseline = frame;
        check(frame.get("tick").getAsLong() == 0 && frame.get("time").getAsDouble() == 0
                && frame.getAsJsonArray("telemetry").isEmpty() && sequence() == 0
                && diagnostics().get("thread").getAsString().equals("NOT_APPLICABLE"), "invalid initial reset");
        init("studio.diagnostics.TelemetryProbe");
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
        init("example.EncoderBench");
        send("stop", "", "STOPPED");
        send("reset", "", "IDLE");
        check(baseline.equals(frame), "post-stop reset did not restore initial hardware");
        session.close();
        System.out.println("PASS same-session reset from IDLE, RUNNING, error and STOPPED, including hardware and pose");
    }

    private void shovel() throws Exception {
        init(SHOVEL);
        telemetry("virtual/cz2");
        send("start", "", "RUNNING");
        step("");
        telemetry("尚未发送");
        check(device("cz2").get("position").isJsonNull(), "cz2 moved before input");
        step("\"gamepad1\":{\"a\":true}");
        step("\"gamepad1\":{\"a\":true}");
        near(0.30, read("cz2", "position"));
        step("");
        step("\"gamepad1\":{\"a\":true}");
        near(0.65, read("cz2", "position"));
        for (String key : List.of("x", "b", "y")) {
            step("\"gamepad2\":{\"" + key + "\":true}");
            double expected = key.equals("x") ? 0.50 : key.equals("b") ? 0.30 : 0.65;
            near(expected, read("cz2", "position"));
            telemetry("cz2 指令 : " + expected);
        }
        check(device("cz1").get("position").isJsonNull(), "unexpected cz1 output");
        send("stop", "", "STOPPED");
        stopped();
        System.out.println("PASS real BioBuzz ShovelCheck: no init motion, A edge, P2 X/B/Y, implicit telemetry");
    }

    private void go() throws Exception {
        init(GO);
        telemetry("初始化完成");
        telemetry("Pinpoint: 已启用");
        for (var pair : devices().entrySet()) {
            var device = pair.getValue().getAsJsonObject();
            if (device.has("position")) check(device.get("position").isJsonNull(), pair.getKey() + " moved in init");
        }
        send("start", "", "RUNNING");
        near(0.36, read("cz1", "position"));
        near(0.64, read("cz2", "position"));
        String drive = "\"gamepad1\":{\"left_stick_y\":-0.5,\"a\":true,\"right_trigger\":1,\"right_bumper\":true},"
                + "\"gamepad2\":{\"right_bumper\":true}";
        step(drive);
        step(drive);
        telemetry("4650 /");
        telemetry("Pinpoint : READY");
        near(0.8, read("intake", "power"));
        near(0.78, read("bigblocker", "position"));
        near(0.76, read("cz1", "position"));
        near(0.24, read("cz2", "position"));
        for (String name : List.of("lf", "lb", "rf", "rb")) {
            near(0.5, read(name, "power"));
            near(3, read(name, "encoder"));
        }
        near(-3, read("lf", "shaftEncoder"));
        near(3, read("lb", "shaftEncoder"));
        step("\"gamepad1\":{\"left_stick_x\":0.5,\"left_trigger\":0.4}");
        near(10, read("lf", "encoder"));
        near(-0.5, read("lb", "power"));
        near(-0.5, read("rf", "power"));
        near(0.5, read("rb", "power"));
        near(-0.4, read("intake", "power"));
        step("\"gamepad1\":{\"right_bumper\":true}");
        near(1, read("intake", "power"));
        near(0.59, read("bigblocker", "position"));
        near(0.45, read("smallblocker", "position"));
        for (int i = 0; i < 80; i++) step("");
        telemetry("4500 / 4500 RPM");
        check(read("bigshooter2", "velocity") > 0 && read("bigshooter1", "velocity") < 0, "flywheel feedback");
        near(0, read("intake", "power"));
        step("\"gamepad1\":{\"b\":true}");
        for (String name : List.of("smallshooter", "bigshooter1", "bigshooter2")) near(0, read(name, "power"));
        telemetry("Shooter 开关 : 关");
        send("stop", "", "STOPPED");
        stopped();
        System.out.println("PASS real BioBuzz go: drive, encoders, intake priority, servos, shooter feedback, stop");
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
        init("studio.diagnostics.TelemetryProbe");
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

    private void auto(String program) throws Exception {
        init(PACKAGE + program);
        check(frame.get("linear").getAsBoolean(), "wrong lifecycle " + program);
        boolean ready = false;
        for (int i = 0; i < 240; i++) {
            Thread.sleep(15);
            send("step", "", "INIT");
            if (frame.get("telemetry").toString().contains(" ready")) { ready = true; break; }
        }
        check(ready, "no ready telemetry " + program + " " + diagnostics());
        send("start", "", "RUNNING");
        boolean path = program.equals("AutoPath2");
        boolean moved = false;
        long initialSequence = sequence();
        for (int i = 0; i < (path ? 550 : 6); i++) {
            Thread.sleep(12);
            step("");
            if (path && frame.get("telemetry").toString().contains("Current path distance remaining")
                    && Math.abs(measurement("x") - 56) > 1
                    && Math.abs(read("odo","x") / 25.4 - 56) > 1 && Math.abs(read("lf","encoder")) > 5) {
                moved = true;
                System.out.println("AutoPath2 tick=" + frame.get("tick") + " publications=" + sequence()
                        + " x=" + measurement("x") + " y=" + measurement("y")
                        + " lf=" + read("lf", "encoder") + " odo_mm=" + read("odo","x"));
                break;
            }
        }
        if (path) check(moved && sequence() > initialSequence + 1, "no dynamic path telemetry " + frame.get("telemetry"));
        send("stop", "", "STOPPED");
        stopped();
        check(diagnostics().get("thread").getAsString().equals("TERMINATED"), "live worker after stop");
        System.out.println("PASS real BioBuzz " + program + " INIT, ready, START, "
                + (path ? "Pedro movement and changing SDK telemetry, " : "") + "STOP");
    }

    private static void missingSensor(Path root, Path config) throws Exception {
        Path local = Files.createTempFile("missing-odo-", ".json");
        try {
            var profile = Main.JSON.fromJson(Files.readString(config), JsonObject.class);
            profile.remove("pinpoints");
            Files.writeString(local, profile.toString());
            var test = new RuntimeTest(root, local);
            test.send("init", "\"className\":\"" + GO + "\"", "INIT");
            test.telemetry("Pinpoint: 未找到");
            String reports = test.diagnostics().get("devices").toString();
            check(reports.contains("NOT_CONFIGURED") && reports.contains("GoBildaPinpointDriver")
                    && reports.contains("odo") && reports.contains(local.getFileName().toString()),
                    "caught lookup was invisible to the operator");
            test.send("stop", "", "STOPPED");
            System.out.println("PASS missing odo: TeamCode catches error, diagnostics retain lookup and profile");
        } finally { Files.deleteIfExists(local); }
    }

    private List<String> replay() throws Exception {
        var frames = new ArrayList<String>();
        for (String line : Files.readAllLines(Path.of("examples/go.jsonl"))) frames.add(Main.process(session, line));
        return frames;
    }

    private void verifyRecording(List<String> frames) throws Exception {
        List<String> inputs = Files.readAllLines(Path.of("examples/go.jsonl"));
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
        if (Files.isSameFile(root, BENCH)) {
            System.out.println("SKIP BioBuzz: supply the Team 25787 project with -Project");
            return;
        }
        Path src = (Files.isDirectory(root.resolve("TeamCode")) ? root.resolve("TeamCode") : root).resolve("src");
        var before = fingerprint(src);
        RuntimeTest run = new RuntimeTest(root, config);
        run.send("list", "", "IDLE");
        var modes = run.frame.get("opModes").toString();
        check(modes.contains(GO) && modes.contains(SHOVEL) && !modes.contains("testAndroid"), "BioBuzz discovery: " + modes);
        missingSensor(root, config);
        for (String program : List.of("AutoCreep", "AutoPath", "AutoPath3", "AutoPath2")) run.auto(program);
        Path wired = Files.createTempFile("p1-biobuzz-", ".json");
        try {
            Files.writeString(wired,SensorTest.profile(config).toString());
            var configured = new RuntimeTest(root,wired);
            configured.go();
            configured.auto("AutoPath2");
            System.out.println("PASS original BioBuzz go and Pedro AutoPath2 on P1 wiring with extra sensors");
        } finally { Files.deleteIfExists(wired); }
        run.shovel();
        run.go();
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
