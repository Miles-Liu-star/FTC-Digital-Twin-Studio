package example;

import com.qualcomm.robotcore.eventloop.opmode.Autonomous;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.util.ElapsedTime;

/** Desktop example. Run with no hardware. Only drive a motor explicitly named for this example. */
@Autonomous(name = "Encoder bench")
public final class EncoderBench extends OpMode {
    private DcMotorEx motor;
    private final ElapsedTime timer = new ElapsedTime();

    @Override public void init() {
        motor = hardwareMap.dcMotor.contains("benchMotor")
                ? hardwareMap.get(DcMotorEx.class, "benchMotor") : null;
        telemetry.addLine(motor == null ? "Timer only · Configure Robot to add an optional benchMotor"
                : "benchMotor · 2 s forward, 2 s reverse, 1 s coast");
    }

    @Override public void init_loop() {
        telemetry.addData("Waiting (s)", "%.2f", getRuntime());
    }

    @Override public void start() {
        timer.reset();
        if (motor != null) motor.setPower(0.5);
        if (gamepad1.aWasPressed()) requestOpModeStop();
    }

    @Override public void loop() {
        double seconds = timer.seconds();
        telemetry.addData("Run time (s)", "%.2f", seconds);
        if (motor != null) {
            if (seconds >= 4) motor.setPower(0);
            else if (seconds >= 2) motor.setPower(-0.5);
            telemetry.addData("Encoder (ticks)", motor.getCurrentPosition());
            telemetry.addData("Speed (ticks/s)", "%.1f", motor.getVelocity());
        }
        if (seconds >= 5 || gamepad1.aWasPressed()) requestOpModeStop();
    }

    @Override public void stop() {
        if (motor != null) motor.setPower(0);
        telemetry.addLine("Bench stopped");
    }
}
