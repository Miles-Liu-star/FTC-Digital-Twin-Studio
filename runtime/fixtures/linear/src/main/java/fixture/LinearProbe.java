package fixture;

import com.qualcomm.robotcore.eventloop.opmode.Autonomous;
import com.qualcomm.robotcore.eventloop.opmode.LinearOpMode;
import com.qualcomm.robotcore.hardware.DcMotorEx;

/** Compiled as TeamCode. Every observation comes from the SDK user thread. */
@Autonomous(name = "Linear lifecycle probe")
public final class LinearProbe extends LinearOpMode {
    private void publish(String phase) {
        telemetry.addLine(phase);
        telemetry.addData("init", opModeInInit());
        telemetry.addData("active", opModeIsActive());
        telemetry.addData("stop", isStopRequested());
        telemetry.addData("interrupted", Thread.currentThread().isInterrupted());
        telemetry.update();
    }

    @Override public void runOpMode() {
        telemetry.setMsTransmissionInterval(-1);
        DcMotorEx motor = hardwareMap.get(DcMotorEx.class, "lf");
        publish("waiting");
        waitForStart();
        if (isStopRequested()) {
            publish("cancelled before start");
            return;
        }

        motor.setPower(0.5);
        long begin = System.nanoTime();
        sleep(60);
        if (System.nanoTime() - begin < 55_000_000L)
            throw new IllegalStateException("sleep returned early");
        idle();
        publish("awake");
        while (opModeIsActive()) {
            if (gamepad1.x) throw new IllegalStateException("probe user failure");
            if (gamepad1.y) {
                publish("returning");
                return;
            }
            if (gamepad1.a && !gamepad1.b && gamepad2.b && !gamepad2.a
                    && gamepad2.left_trigger == 0.375f) {
                publish("sleeping");
                sleep(30_000);
                publish("woken by stop");
                return;
            }
            sleep(2);
        }
    }
}
