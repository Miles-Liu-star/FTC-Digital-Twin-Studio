package example;

import com.qualcomm.robotcore.eventloop.opmode.Autonomous;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.util.ElapsedTime;

/** Desktop example. Exercise a single unloaded virtual motor and read the encoder. */
@Autonomous(name = "Encoder bench")
public final class EncoderBench extends OpMode {
    private DcMotorEx motor;
    private final ElapsedTime timer = new ElapsedTime();

    @Override public void init() {
        motor = hardwareMap.get(DcMotorEx.class, "lf");
        telemetry.addLine("Virtual motor lf · 2 s forward, 2 s reverse, 1 s coast");
    }

    @Override public void init_loop() {
        telemetry.addData("Waiting (s)", "%.2f", getRuntime());
    }

    @Override public void start() {
        timer.reset();
        motor.setPower(0.5);
        if (gamepad1.aWasPressed()) requestOpModeStop();
    }

    @Override public void loop() {
        double seconds = timer.seconds();
        if (seconds >= 4) motor.setPower(0);
        else if (seconds >= 2) motor.setPower(-0.5);
        telemetry.addData("Run time (s)", "%.2f", seconds);
        telemetry.addData("Encoder (ticks)", motor.getCurrentPosition());
        telemetry.addData("Speed (ticks/s)", "%.1f", motor.getVelocity());
        if (seconds >= 5 || gamepad1.aWasPressed()) requestOpModeStop();
    }

    @Override public void stop() {
        motor.setPower(0);
        telemetry.addLine("Bench stopped");
    }
}
