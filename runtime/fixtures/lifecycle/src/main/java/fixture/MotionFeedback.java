package fixture;

import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.hardware.rev.RevHubOrientationOnRobot;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.TeleOp;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.IMU;
import org.firstinspires.ftc.robotcore.external.navigation.AngleUnit;
import org.firstinspires.ftc.robotcore.external.navigation.DistanceUnit;

/** Regression fixture for runtime/test/motion.json. */
@TeleOp(name = "Motion feedback")
public final class MotionFeedback extends OpMode {
    private DcMotorEx motor;
    private IMU imu;
    private GoBildaPinpointDriver pinpoint;
    private int loops;

    @Override public void init() {
        if (!hardwareMap.dcMotor.contains("lf")) { publish("INIT"); return; }
        motor = hardwareMap.get(DcMotorEx.class, "lf");
        motor.setDirection(DcMotorEx.Direction.REVERSE);
        imu = hardwareMap.get(IMU.class, "imu");
        if (!imu.initialize(new IMU.Parameters(new RevHubOrientationOnRobot(
                RevHubOrientationOnRobot.LogoFacingDirection.UP, RevHubOrientationOnRobot.UsbFacingDirection.FORWARD))))
            throw new IllegalStateException("IMU initialization failed");
        pinpoint = hardwareMap.get(GoBildaPinpointDriver.class, "odo");
        pinpoint.setOffsets(-50, -100, DistanceUnit.MM);
        pinpoint.setEncoderDirections(direction(true), direction(true));
        publish("INIT");
    }

    private static GoBildaPinpointDriver.EncoderDirection direction(boolean reverse) {
        return reverse ? GoBildaPinpointDriver.EncoderDirection.REVERSED
                : GoBildaPinpointDriver.EncoderDirection.FORWARD;
    }

    @Override public void start() { publish("RUNNING"); }

    @Override public void loop() {
        loops++;
        if (motor != null) motor.setPower(0.35 * Math.cos(getRuntime()));
        publish("RUNNING");
    }

    @Override public void stop() {
        if (motor != null) motor.setPower(0);
        publish("STOPPED");
    }

    private void publish(String state) {
        telemetry.addLine("Studio · Telemetry probe");
        telemetry.addData("State", state);
        telemetry.addData("Loop", loops);
        telemetry.addData("Time (s)", "%.3f", getRuntime());
        if (pinpoint == null) {
            telemetry.addData("Hardware", hardwareMap.size());
            telemetry.addLine("Motion probe requires a drive, IMU and Pinpoint.");
            telemetry.update();
            return;
        }
        pinpoint.update();
        telemetry.addData("Power", "%.5f", motor.getPower());
        telemetry.addData("Encoder", motor.getCurrentPosition());
        telemetry.addData("Heading", "%.4f", imu.getRobotYawPitchRollAngles().getYaw(AngleUnit.DEGREES));
        telemetry.addData("Pinpoint", pinpoint.getDeviceStatus());
        if (pinpoint.getDeviceStatus() == GoBildaPinpointDriver.DeviceStatus.READY) {
            telemetry.addData("X (mm)", "%.3f", pinpoint.getPosX(DistanceUnit.MM));
            telemetry.addData("Y (mm)", "%.3f", pinpoint.getPosY(DistanceUnit.MM));
        }
        telemetry.update();
    }
}
