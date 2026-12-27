package fixture;

import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.TeleOp;
import com.qualcomm.robotcore.hardware.DcMotorEx;

import java.util.concurrent.atomic.AtomicBoolean;

/** The original program deliberately keeps requesting its original device name. */
@TeleOp(name = "Original shooter wiring", group = "Test")
public final class ShooterProbe extends OpMode {
    private DcMotorEx shooter;
    private final AtomicBoolean stopped = new AtomicBoolean();

    @Override public void init() {
        shooter = hardwareMap.get(DcMotorEx.class, "shooter0");
        hardwareMap.get(DcMotorEx.class, "shooter1");
        hardwareMap.get(DcMotorEx.class, "shooter2");
        // Retain independent evidence of the callback after APPLY clears the blackboard.
        blackboard.put("original.motor", shooter);
        blackboard.put("original.stopped", stopped);
    }

    @Override public void loop() {
        shooter.setPower(0.25);
        telemetry.addData("shooter0", shooter.getCurrentPosition());
    }

    @Override public void stop() {
        shooter.setPower(0);
        stopped.set(true);
    }
}
