package studio;

import com.google.gson.JsonObject;

import java.nio.file.Path;
import java.util.concurrent.TimeUnit;

/** Drive the same protocol as the desktop, allowing the SDK executor to run asynchronously. */
public final class LinearTest {
    private static final String INIT = "{\"cmd\":\"init\",\"className\":\"fixture.LinearProbe\"}";
    private static final String STEP = "{\"cmd\":\"step\"}";
    private final Session session;
    private JsonObject frame;

    private LinearTest(Session session) { this.session = session; }

    private void check(boolean ok, String reason) {
        if (!ok) throw new AssertionError(reason + " in " + frame);
    }

    private void send(String line) throws Exception {
        frame = Main.JSON.fromJson(Main.process(session, line), JsonObject.class);
    }

    private void state(String expected) {
        check(frame.get("state").getAsString().equals(expected), "expected " + expected);
        check(frame.get("linear").getAsBoolean(), "missing linear mode");
        check(!frame.getAsJsonObject("diagnostics").get("thread").getAsString().isBlank(), "missing thread status");
    }

    private boolean published(String line) {
        return frame.getAsJsonArray("telemetry").contains(Main.JSON.toJsonTree(line));
    }

    private void await(String line, String input) throws Exception {
        long deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3);
        while (!published(line)) {
            check(System.nanoTime() < deadline, "timeout waiting for " + line);
            Thread.sleep(5);
            send(input);
        }
    }

    private void flags(boolean init, boolean active, boolean stop) {
        check(published("init : " + init) && published("active : " + active)
                && published("stop : " + stop), "incorrect SDK lifecycle flags");
    }

    private JsonObject motor() { return frame.getAsJsonObject("hardware").getAsJsonObject("lf"); }

    private void init() throws Exception {
        send(INIT);
        await("waiting", STEP);
        // INIT event loop notifications must not be mistaken for a START.
        for (int i = 0; i < 4; i++) {
            Thread.sleep(5);
            send(STEP);
            state("INIT");
            check(published("waiting") && motor().get("power").getAsDouble() == 0, "passed waitForStart");
            flags(true, false, false);
        }
    }

    private void start() throws Exception {
        init();
        send("{\"cmd\":\"start\"}");
        await("awake", STEP);
        state("RUNNING");
        flags(false, true, false);
        check(motor().get("power").getAsDouble() == 0.5, "user thread did not command motor");
    }

    private void stopped() {
        state("STOPPED");
        check(!motor().get("enabled").getAsBoolean() && motor().get("power").getAsDouble() == 0,
                "motor not disabled at stop");
    }

    private void cancel(String outcome) throws Exception {
        long begin = System.nanoTime();
        send("{\"cmd\":\"stop\"}");
        check(System.nanoTime() - begin < TimeUnit.SECONDS.toNanos(3), "slow STOP");
        stopped();
        check(published(outcome) && published("interrupted : true"), "missing SDK interruption");
        flags(false, false, true);
        var finalLines = frame.get("telemetry");
        Thread.sleep(30);
        send("{\"cmd\":\"stop\"}");
        stopped();
        check(finalLines.equals(frame.get("telemetry")), "telemetry changed after STOP");
    }

    private void reset() throws Exception {
        Thread worker = Thread.getAllStackTraces().keySet().stream()
                .filter(t -> t.getName().equals("OpModeExecutor") && t.isAlive()).findFirst().orElseThrow();
        send("{\"cmd\":\"reset\"}");
        worker.join(500);
        check(!worker.isAlive(), "LinearOpMode survived reset");
        check(frame.get("state").getAsString().equals("IDLE") && !frame.get("linear").getAsBoolean()
                && frame.get("tick").getAsLong() == 0 && frame.getAsJsonArray("telemetry").isEmpty()
                && motor().get("power").getAsDouble() == 0, "stale session after reset");
    }

    private void exercise() throws Exception {
        init();
        reset();
        start();
        reset();
        init();
        cancel("cancelled before start");
        start();
        await("sleeping", "{\"cmd\":\"step\",\"gamepad1\":{\"a\":true},"
                + "\"gamepad2\":{\"b\":true,\"left_trigger\":0.375}}");
        cancel("woken by stop");

        init();
        try {
            send(INIT);
            throw new AssertionError("duplicate INIT accepted");
        } catch (IllegalStateException expected) {
            check(expected.getMessage().contains("Cannot init"), expected.toString());
        }
        send(STEP);
        state("INIT");
        flags(true, false, false);
        send("{\"cmd\":\"start\"}");
        await("awake", STEP);
        state("RUNNING");
        send("{\"cmd\":\"stop\"}");
        stopped();

        start();
        try {
            await("unreachable", "{\"cmd\":\"step\",\"gamepad1\":{\"x\":true}}");
            throw new AssertionError("worker exception swallowed");
        } catch (RuntimeException expected) {
            check(expected.toString().contains("probe user failure"), expected.toString());
            check(session.errorCategory(expected) == Session.ErrorCategory.OPMODE_EXECUTION, "worker error category");
        }

        start();
        long deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3);
        do {
            check(System.nanoTime() < deadline, "normal return did not stop the session");
            Thread.sleep(5);
            send("{\"cmd\":\"step\",\"gamepad1\":{\"y\":true}}");
        } while (!frame.get("state").getAsString().equals("STOPPED"));
        stopped();
        check(published("returning"), "lost final telemetry");
    }

    public static void main(String[] args) throws Exception {
        try (Session session = new Session(Path.of("runtime/fixtures/linear"), Path.of(args[0]))) {
            new LinearTest(session).exercise();
        }
        System.out.println("PASS SDK LinearOpMode: INIT, waitForStart, START, active, idle, sleep, gamepads,"
                + " early/running STOP and RESET, duplicate INIT, worker failure, restart and normal return");
    }
}
