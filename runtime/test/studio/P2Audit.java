package studio;

import com.google.gson.JsonObject;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import java.nio.file.*;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicIntegerArray;

/** Integration through the same compiler, SDK overlay, JSON commands and hardware as the desktop. */
public final class P2Audit {
    private static final String PREFIX = "fixture.Programs$";
    private static final Map<String,Boolean> A = Map.of("a", true);
    private static final Map<String,Boolean> B = Map.of("b", true);
    private static final Map<String,Boolean> X = Map.of("x", true);
    private static final Map<String,Boolean> Y = Map.of("y", true);
    private final Session session;
    private JsonObject frame;

    private P2Audit(Session session) { this.session = session; }

    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError(message);
    }

    private JsonObject send(String cmd, Object... fields) throws Exception {
        var request = new LinkedHashMap<String,Object>();
        request.put("cmd", cmd);
        for (int i = 0; i < fields.length; i += 2) request.put((String) fields[i], fields[i+1]);
        return frame = Main.JSON.fromJson(Main.process(session, Main.JSON.toJson(request)), JsonObject.class);
    }

    private void reject(String cmd, Object... fields) throws Exception {
        try { send(cmd, fields); throw new AssertionError("accepted " + cmd); }
        catch (Session.Rejected expected) { check(!expected.getMessage().isBlank(), cmd); }
    }

    private void state(String expected) {
        check(expected.equals(frame.get("state").getAsString()), "expected " + expected + ", got " + frame.get("state"));
    }

    private JsonObject data() { return frame.getAsJsonObject("diagnostics"); }
    private String lines() { return frame.get("telemetry").toString(); }
    private JsonObject device(String name) { return frame.getAsJsonObject("hardware").getAsJsonObject(name); }
    private void safe() {
        for (var item : frame.getAsJsonObject("hardware").entrySet()) {
            var d = item.getValue().getAsJsonObject();
            if (d.has("power")) check(d.get("power").getAsDouble() == 0, "live " + item.getKey());
            if (d.has("enabled")) check(!d.get("enabled").getAsBoolean(), "enabled " + item.getKey());
        }
        check(data().get("thread").getAsString().equals("TERMINATED"), "thread still alive");
    }

    private void select(String suffix) throws Exception {
        send("select", "className", PREFIX + suffix);
        state("SELECTED");
        check(data().getAsJsonObject("current").get("className").getAsString().equals(PREFIX + suffix)
                && lines().equals("[]") && data().get("duration").getAsDouble() == 0
                && data().get("lastError").isJsonNull(), "stale selection " + suffix);
    }

    private static void scanner(Path config) throws Exception {
        Path root = Files.createTempDirectory("studio-scan-");
        Path src = Files.createDirectories(root.resolve("TeamCode/src/main/java"));
        String base = "import com.qualcomm.robotcore.eventloop.opmode.*; @TeleOp(name=Title.VALUE,group=Title.G) "
                + "public class %s extends OpMode { public void init(){telemetry.addLine(getClass().getName());} public void loop(){} }";
        Path title = src.resolve("Title.java"), a = src.resolve("One.java"), b = src.resolve("Two.java");
        Path broken = src.resolve("Broken.java"), fake = src.resolve("Other.java");
        try {
            Files.writeString(title, "class Title {static final String VALUE=\"dup\", G=\"g\"+2;}");
            Files.writeString(a, base.formatted("One"));
            Files.writeString(b, base.formatted("Two"));
            Files.writeString(broken, base.formatted("Broken").replace("extends OpMode", "extends Absent"));
            Files.writeString(fake, "class Other { @interface TeleOp {} @TeleOp public static class Fake {} }");
            try (var session = new Session(root, config)) {
                var t = new P2Audit(session);
                t.send("list");
                TeamProject.Mode[] modes = Main.JSON.fromJson(t.frame.get("opModes"), TeamProject.Mode[].class);
                check(modes.length == 4 && !modes[0].supported() && modes[0].reason().contains("Absent")
                        && modes[1].name().equals("dup") && modes[2].name().equals("dup-Two")
                        && modes[2].group().equals("g2"), "registration " + Arrays.toString(modes));
                t.send("select","className","Two");
                t.send("init");
                check(t.lines().contains("Two"), "wrong duplicate");
                t.send("stop");
                Files.writeString(title, Files.readString(title).replace("dup","new"));
                try { t.send("init"); throw new AssertionError("stale registration"); }
                catch (IllegalStateException expected) { check(expected.getMessage().contains("registration changed"), expected.toString()); }
                Files.delete(a);
                Files.writeString(b, base.formatted("Two").replace("@TeleOp","@Autonomous"));
                Files.delete(broken);
                t.send("list");
                check(t.data().get("current").isJsonNull(), "stale current after build");
                modes = Main.JSON.fromJson(t.frame.get("opModes"), TeamProject.Mode[].class);
                check(modes.length == 2 && modes[0].kind().equals("Autonomous") && modes[0].name().equals("new"),
                        "stale classes after rebuild");
                t.send("init", "className", "Two");
                check(t.lines().contains("Two"), "recompiled class did not run");
                t.send("stop");
                Files.delete(b);
                check(t.send("list").getAsJsonArray("opModes").size() == 1, "removed entry survived");
            }
        } finally {
            for (var path : List.of(a,b,broken,title,fake,src,src.getParent(),src.getParent().getParent(),
                    root.resolve("TeamCode"),root)) Files.deleteIfExists(path);
        }
        System.out.println("PASS P2 compiler metadata, duplicate fallback, invalid dependency, annotation identity, rebuild and removal");
    }

    private void iterative() throws Exception {
        var list = send("list").getAsJsonArray("opModes");
        var entries = Arrays.asList(Main.JSON.fromJson(list, TeamProject.Mode[].class));
        check(entries.stream().filter(m -> !m.supported()).count() == 6
                && entries.stream().noneMatch(m -> m.className().endsWith("$Off"))
                && entries.stream().filter(m -> m.kind().equals("Autonomous")).count() == 2
                && entries.stream().anyMatch(m -> m.name().equals("No init") && m.supported())
                && entries.stream().anyMatch(m -> m.name().equals("Test1") && m.group().equals("P2")), list.toString());
        reject("select", "className", PREFIX + "Both");
        select("Service");
        send("init"); send("stop"); safe();
        reject("start");
        for (var name : List.of("First", "Count", "Third")) select(name);
        reject("init", "className", PREFIX + "First");
        send("init", "gamepad1", A, "gamepad2", B);
        state("INIT");
        check(lines().contains("true/true") && data().get("telemetrySequence").getAsInt() == 2, "INIT inputs");
        Thread callback = (Thread) OpMode.blackboard.get("callback");
        var hits = (AtomicIntegerArray) OpMode.blackboard.get("hits");
        var motor = (DcMotorEx) OpMode.blackboard.get("motor");
        for (int i = 0; i < 25; i++) {
            reject("init"); send("step", "gamepad1", A);
            check(lines().contains("true/false") && data().get("duration").getAsDouble() == 0, lines());
        }
        send("start"); state("RUNNING");
        reject("select", "className", PREFIX + "Count");
        for (int i = 0; i < 25; i++) {
            reject("start"); reject("init");
            send("step", "gamepad1", Map.of("left_trigger",0.5), "gamepad2", Map.of("right_trigger",0.75));
        }
        check(motor.getCurrentPosition() != 0 && device("gripper").get("position").getAsDouble() == 0.75
                && data().get("duration").getAsDouble() == 0.5 && frame.get("time").getAsDouble() == 1, "drive or duration");
        var stopped = send("stop");
        safe();
        var pads = (com.qualcomm.robotcore.hardware.Gamepad[]) OpMode.blackboard.get("pads");
        check(pads[0].left_trigger == 0 && pads[1].right_trigger == 0, "SDK pads still bound");
        try {
            ((com.qualcomm.robotcore.hardware.Servo) OpMode.blackboard.get("servo")).setPosition(0.9);
            throw new AssertionError("servo still accepts output");
        } catch (IllegalStateException retired) { check(retired.getMessage().contains("closed"), retired.toString()); }
        for (int i = 0; i < 25; i++) check(send("stop").equals(stopped), "changed after STOP");
        reject("step"); reject("start");
        check(!callback.isAlive() && hits.toString().equals("[1, 25, 1, 25, 1]") &&
                data().get("telemetrySequence").getAsInt() == 106, hits + " " + lines());
        select("Count");
        send("init");
        check(lines().contains("false/false") && data().get("telemetrySequence").getAsInt() == 2
                && device("gripper").get("position").isJsonNull(), "old context");
        send("start"); send("step","gamepad1",Y); state("STOPPED"); safe();
        System.out.println("PASS P2 Utility, invalid registrations, selection lock, 25 repeated INIT/START/STOP, callback counts, two pads and 106 publications");
    }

    private void fault(String which, String action, String stage, String token, String pad, Object buttons) throws Exception {
        select(which);
        try {
            if (!action.equals("init")) send("init");
            if (action.equals("step") || action.equals("stop") || action.equals("background")) send("start");
            if (action.equals("stop") || action.equals("background")) send("step",pad,buttons);
            if (action.equals("background")) {
                ((Thread)OpMode.blackboard.get("child")).join(1000);
                send("status");
            } else if (action.equals("linear")) {
                send("start",pad,buttons);
                for (int i=0; i<100; i++) { Thread.sleep(4); send("step",pad,buttons); }
            } else send(action.equals("init_loop") ? "step" : action,pad,buttons);
        } catch (RuntimeException | Error expected) {
            send("status");
            state("ERROR");
            var detail = data().getAsJsonObject("lastError");
            check(detail.get("stage").getAsString().equals(stage) && detail.get("stackTrace").getAsString().contains(token)
                    && detail.get("opMode").getAsJsonObject().get("className").getAsString().equals(PREFIX+which)
                    && !detail.get("errorType").getAsString().isBlank(), detail.toString());
            safe();
            System.out.println("PASS P2 fault " + stage + " / " + token + " -> ERROR, stack and safe outputs");
            return;
        }
        throw new AssertionError("no exception " + token);
    }

    private void faults() throws Exception {
        fault("Fault","init","init","init fault","gamepad1",A);
        fault("Fault","init","init","type mismatch","gamepad1",B);
        fault("Fault","init","init","not configured","gamepad1",X);
        fault("Fault","init","init","IMU parameters","gamepad1",Y);
        fault("Fault","init","init","uncaught","gamepad2",A);
        fault("Fault","init_loop","init_loop","waiting fault","gamepad1",A);
        fault("Fault","start","start","start fault","gamepad1",A);
        fault("Fault","step","loop","loop fault","gamepad1",A);
        fault("Fault","step","loop","does not simulate","gamepad1",B);
        fault("Fault","step","loop","is closed","gamepad1",X);
        fault("Fault","step","loop","IllegalFormatConversion","gamepad1",Y);
        fault("Fault","stop","stop","stop fault","gamepad2",X);
        fault("Fault","background","background","child fault","gamepad2",A);
        fault("Worker","linear","runOpMode","linear exception","gamepad1",B);
        fault("Worker","linear","runOpMode","linear error","gamepad1",X);
        send("init"); state("INIT");
        check(data().get("lastError").isJsonNull(), "error not cleared on rerun");
        send("stop"); safe();
    }

    private void threads(Path config) throws Exception {
        select("Worker");
        send("init","gamepad1",A,"gamepad2",B);
        for (int i = 0; i < 150; i++) {
            Thread.sleep(3);
            send("status");
            if (data().get("lifecycle").getAsString().equals("WAITING_FOR_START")) break;
        }
        Thread worker = (Thread)OpMode.blackboard.get("worker");
        check(data().get("lifecycle").getAsString().equals("WAITING_FOR_START"), "not in SDK wait");
        // SDK internalInit resets the default transmission interval to 250 ms.
        for (int i = 0; i < 13; i++) send("step", "gamepad1", A, "gamepad2", B);
        check(lines().contains("true/true") && worker != Thread.currentThread()
                && worker.getName().equals("OpModeExecutor"), lines());
        send("start");
        Thread.sleep(180);
        send("step","gamepad2",Y);
        for (int i = 0; i < 100 && frame.get("state").getAsString().equals("RUNNING"); i++) {
            Thread.sleep(4); send("status");
        }
        state("STOPPED");
        safe();
        var match = java.util.regex.Pattern.compile("iterations : ([0-9]+)").matcher(lines());
        check(lines().contains("stop : true") && match.find() && Integer.parseInt(match.group(1)) > 0
                && Integer.parseInt(match.group(1)) < 500 && !worker.isAlive(), lines());
        System.out.println("PASS P2 Linear TeleOp, SDK wait, active idle, requestOpModeStop and interrupted sleep " + lines());

        byte[] before = Files.readAllBytes(config);
        for (int i = 0; i < 20; i++) {
            select("Fault"); send("init"); send("start");
            send("step","gamepad2",B);
            var child = (Thread) OpMode.blackboard.get("child");
            var first = send("reset");
            check(!child.isAlive() && first.equals(send("reset")) && OpMode.blackboard.isEmpty()
                    && data().get("lastError").isJsonNull() && data().get("config").getAsString().equals(config.toString()),
                    "leak on reset " + i);
            select("Worker"); send("init"); send("start"); send("stop"); safe();
        }
        check(Arrays.equals(before, Files.readAllBytes(config)), "config was modified");
        System.out.println("PASS P2 40 resets, child joins, 20 immediate Linear START/STOP, config bytes preserved");

        select("Fault");
        send("init"); send("start"); send("step","gamepad2",Y);
        var pool = Executors.newSingleThreadExecutor();
        try {
            var entered = new CountDownLatch(1);
            OpMode.blackboard.put("cleanup", entered);
            var stop = pool.submit(() -> Main.process(session, "{\"cmd\":\"stop\"}"));
            check(entered.await(1, TimeUnit.SECONDS), "cleanup did not run");
            check(!stop.isDone(), "cleanup not observed");
            reject("init"); reject("start"); reject("reset");
            stop.get(2, TimeUnit.SECONDS);
            send("status"); state("STOPPED"); safe();
        } finally { pool.shutdownNow(); }
        select("Count"); send("init"); send("start"); send("stop"); safe();
        check(Thread.getAllStackTraces().keySet().stream().noneMatch(t -> t.isAlive() &&
                Set.of("OpModeExecutor", "Studio-OpMode", "TeamCode-child").contains(t.getName())), "thread leak");
        System.out.println("PASS P2 commands during cleanup rejected, immediate reselection and restart, no live program threads");
    }

    private void races() throws Exception {
        var pool = Executors.newFixedThreadPool(2);
        try {
            for (int i=0; i<30; i++) {
                select("Count"); send("init");
                var gate = new CyclicBarrier(2);
                var start = pool.submit(() -> {
                    gate.await();
                    try { Main.process(session, "{\"cmd\":\"start\"}"); }
                    catch (Session.Rejected lostRace) { return false; }
                    return true;
                });
                var stop = pool.submit(() -> {
                    gate.await();
                    return Main.process(session, "{\"cmd\":\"stop\"}");
                });
                stop.get(3, TimeUnit.SECONDS);
                boolean ran = start.get(3, TimeUnit.SECONDS);
                send("status"); state("STOPPED"); safe();
                var counts = (AtomicIntegerArray)OpMode.blackboard.get("hits");
                check(counts.get(0)==1 && counts.get(2)==(ran ? 1 : 0) && counts.get(3)==0 && counts.get(4)==1,
                        "race " + counts);
            }
        } finally { pool.shutdownNow(); }
        System.out.println("PASS P2 30 simultaneous START/STOP races, STOP wins, single stop callback");
    }

    private static void isolation(Path config) throws Exception {
        var process = new ProcessBuilder(Path.of(System.getProperty("java.home"),"bin","java.exe").toString(),
                "-Dfile.encoding=UTF-8","-cp",System.getProperty("java.class.path"),"studio.Main",
                "serve","runtime/fixtures/p2",config.toString()).redirectError(ProcessBuilder.Redirect.INHERIT).start();
        try (var input = process.outputWriter(java.nio.charset.StandardCharsets.UTF_8);
             var output = process.inputReader(java.nio.charset.StandardCharsets.UTF_8)) {
            input.write("{\"cmd\":\"init\",\"className\":\"fixture.Programs$Stubborn\"}\n{\"cmd\":\"start\"}\n");
            input.flush();
            check(output.readLine().contains("\"state\":\"INIT\""), "isolated init");
            String line = output.readLine();
            for (int i = 0; i < 50 && !line.contains("ignoring interrupts"); i++) {
                Thread.sleep(10);
                input.write("{\"cmd\":\"step\"}\n"); input.flush();
                line = output.readLine();
            }
            check(line.contains("ignoring interrupts"), "worker never ran");
            input.write("{\"cmd\":\"stop\"}\n"); input.flush();
            var response = CompletableFuture.supplyAsync(() -> {
                try { return output.readLine(); } catch (java.io.IOException e) { throw new CompletionException(e); }
            });
            var error = Main.JSON.fromJson(response.get(3, TimeUnit.SECONDS),JsonObject.class);
            check(error.get("state").getAsString().equals("ERROR") && error.get("stage").getAsString().equals("stop")
                    && error.getAsJsonObject("diagnostics").get("reloadRequired").getAsBoolean()
                    && !error.getAsJsonObject("hardware").getAsJsonObject("lf").get("enabled").getAsBoolean()
                    && process.waitFor(2,TimeUnit.SECONDS) && process.exitValue() == 125, "unsafe worker survived");
        } finally { if (process.isAlive()) process.destroyForcibly(); }
        System.out.println("PASS P2 non-cooperative SDK worker, outputs disabled, stack reported and isolated JVM exited 125");
    }

    private static void originalLinear(Path project, Path config) throws Exception {
        Path profile = Files.createTempFile("pinpoint-xy-", ".json");
        try {
            String json = Files.readString(config);
            var names = List.of("lf","lb","rf","rb","odo");
            for (int i = 0; i < names.size(); i++)
                json = json.replace("\"" + names.get(i) + "\"", "\"" + (i == 4 ? "pinpoint" : i) + "\"");
            Files.writeString(profile, json);
            try (var session = new Session(project, profile)) {
                var t = new P2Audit(session);
                t.send("select","className","org.firstinspires.ftc.teamcode.pinpoint.PinpointXYTeleOp");
                check(t.data().getAsJsonObject("current").get("kind").getAsString().equals("TeleOp"), "wrong kind");
                t.send("init");
                for (int i = 0; i < 60; i++) { Thread.sleep(15); t.send("step"); }
                t.state("INIT");
                check(t.frame.get("linear").getAsBoolean() && t.lines().contains("Pinpoint"), t.lines());
                t.send("start");
                for (int i = 0; i < 35; i++) {
                    Thread.sleep(18); t.send("step","gamepad1",Map.of("left_stick_y",-0.65));
                }
                t.state("RUNNING");
                int encoder = t.device("0").get("encoder").getAsInt();
                check(Math.abs(encoder) > 10 && t.lines().contains("Hub IMU") && t.lines().contains(" X "), t.lines());
                System.out.println("PinpointXYTeleOp encoder=" + encoder + " " + t.lines());
                t.send("stop"); t.safe();
            }
        } finally { Files.deleteIfExists(profile); }
        System.out.println("PASS P2 original PinpointXYTeleOp, virtual drive and changing phase telemetry");
    }

    public static void main(String[] args) throws Exception {
        var config = Path.of(args[0]);
        scanner(config);
        try (var session = new Session(Path.of("runtime/fixtures/p2"),config)) {
            var audit = new P2Audit(session);
            audit.iterative();
            audit.faults();
            audit.threads(config);
            audit.races();
        }
        isolation(config);
        if (args.length > 1) originalLinear(Path.of(args[1]), config);
    }
}
