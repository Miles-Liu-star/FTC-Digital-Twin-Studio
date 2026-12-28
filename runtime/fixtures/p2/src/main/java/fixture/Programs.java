package fixture;

import com.qualcomm.robotcore.eventloop.opmode.*;
import com.qualcomm.robotcore.hardware.*;
import java.util.concurrent.atomic.AtomicIntegerArray;
import java.util.concurrent.CountDownLatch;

/** Compiled by the project importer. Report actual callback counts, SDK inputs and thread identities. */
public final class Programs {
    static final String GROUP = "P" + 2;

    @TeleOp(name = "Test" + 1, group = GROUP)
    public static class Count extends OpMode {
        private final AtomicIntegerArray hits = new AtomicIntegerArray(5);
        private DcMotor motor;
        private void publish(int phase) {
            hits.incrementAndGet(phase);
            telemetry.addData("callback", phase);
            telemetry.update();
            telemetry.addData("counts", hits.toString());
            telemetry.addData("pads", gamepad1.a + "/" + gamepad2.b);
            telemetry.update();
        }
        public void init() {
            blackboard.put("hits", hits);
            blackboard.put("callback", Thread.currentThread());
            blackboard.put("pads", new Gamepad[]{gamepad1, gamepad2});
            blackboard.put("servo", hardwareMap.servo.get("gripper"));
            motor = hardwareMap.dcMotor.get("lf");
            blackboard.put("motor", motor);
            publish(0);
        }
        public void init_loop() { publish(1); }
        public void start() { publish(2); }
        public void loop() {
            motor.setPower(gamepad1.left_trigger);
            hardwareMap.servo.get("gripper").setPosition(gamepad2.right_trigger);
            publish(3);
            if (gamepad1.y) requestOpModeStop();
        }
        public void stop() { publish(4); }
    }

    @Autonomous(name = "Auto Pass 1", group = "Red")
    public static class First extends Count {}
    @Autonomous(name = "Auto Pass 3", group = "Blue")
    public static class Third extends Count {}
    @Utility(name = "Service")
    public static class Service extends Count {}
    @Disabled @TeleOp public static class Off extends Count {}
    @TeleOp @Autonomous public static class Both extends Count {}
    @TeleOp public abstract static class Abstract extends Count {}
    @TeleOp public static class PrivateCtor extends Count { private PrivateCtor() {} }
    @TeleOp public class Inner extends Count {}
    @TeleOp public static class Wrong {}
    @TeleOp(name = "$Stop$Robot$") public static class Reserved extends Count {}
    @TeleOp(name = "No init") public static class Lazy extends Count {
        static { if (System.nanoTime() != 0) throw new AssertionError("initialized during scan"); }
    }

    @TeleOp public static class Worker extends LinearOpMode {
        public void runOpMode() {
            blackboard.put("worker", Thread.currentThread());
            telemetry.addData("init pads", gamepad1.a + "/" + gamepad2.b);
            telemetry.update();
            waitForStart();
            if (isStopRequested()) return;
            telemetry.setMsTransmissionInterval(-1);
            if (gamepad1.x) throw new AssertionError("linear error");
            if (gamepad1.b) throw new IllegalArgumentException("linear exception");
            var motor = hardwareMap.dcMotor.get("lf");
            motor.setPower(0.6);
            int iterations = 0;
            while (opModeIsActive()) {
                idle();
                iterations++;
                if (gamepad2.y) { requestOpModeStop(); sleep(30000); }
            }
            telemetry.addData("iterations", iterations);
            telemetry.addData("stop", isStopRequested());
            telemetry.update();
        }
    }

    @TeleOp public static class Fault extends OpMode {
        DcMotor motor;
        public void init() {
            motor = hardwareMap.dcMotor.get("lf");
            motor.setPower(0.8);
            if (gamepad1.a) throw new IllegalStateException("init fault");
            if (gamepad1.b) hardwareMap.get(Servo.class, "lf");
            if (gamepad1.x) hardwareMap.get(DcMotor.class, "missing");
            if (gamepad1.y) hardwareMap.get(IMU.class, "imu").initialize(null);
            if (gamepad2.a) throw new AssertionError("uncaught");
        }
        public void init_loop() { if (gamepad1.a) throw new IllegalStateException("waiting fault"); }
        public void start() { if (gamepad1.a) throw new IllegalStateException("start fault"); }
        public void loop() {
            if (gamepad1.a) throw new IllegalStateException("loop fault");
            if (gamepad1.b) motor.getController();
            if (gamepad1.x) { motor.close(); motor.setPower(1); }
            if (gamepad1.y) telemetry.addData("invalid", "%d", "text");
            if (gamepad2.a || gamepad2.b) {
                boolean fail = gamepad2.a;
                Thread child = new Thread(() -> {
                    try { Thread.sleep(fail ? 30 : 30000); }
                    catch (InterruptedException cancelled) { return; }
                    throw new IllegalStateException("child fault");
                }, "TeamCode-child");
                blackboard.put("child", child);
                child.start();
            }
        }
        public void stop() {
            if (gamepad2.x) throw new IllegalStateException("stop fault");
            if (gamepad2.y) {
                ((CountDownLatch)blackboard.get("cleanup")).countDown();
                try { Thread.sleep(160); }
                catch (InterruptedException e) { Thread.currentThread().interrupt(); }
            }
        }
    }

    /** Only launched by the isolation test, in a disposable serve process. */
    @TeleOp public static class Stubborn extends LinearOpMode {
        public void runOpMode() {
            waitForStart();
            hardwareMap.dcMotor.get("lf").setPower(0.8);
            telemetry.setMsTransmissionInterval(-1);
            telemetry.addLine("ignoring interrupts");
            telemetry.update();
            for (;;) {
                try { Thread.sleep(1000); }
                catch (InterruptedException ignored) { /* deliberately uncooperative */ }
            }
        }
    }
}
