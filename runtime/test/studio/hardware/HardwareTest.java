package studio.hardware;

import com.google.gson.GsonBuilder;
import com.qualcomm.robotcore.hardware.DcMotor;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.IMU;
import com.qualcomm.robotcore.hardware.Servo;
import org.firstinspires.ftc.robotcore.external.navigation.AngleUnit;

import java.nio.file.Path;
import java.util.Map;

/** Standalone regression for the bundled synthetic bench. No assertion flags or test libraries required. */
public final class HardwareTest {
    public static void main(String[] args) throws Exception {
        Path config = Path.of(args.length == 0 ? "runtime/test/motion.json" : args[0]);
        VirtualHardware robot = new VirtualHardware(config);
        var devices = robot.devices();
        check(devices.size() == 10 && devices.containsKey("odo"), "unexpected devices");

        Servo servo = (Servo) devices.get("gripper");
        check(Double.isNaN(servo.getPosition()), "servo moved before first write");
        String initial = new GsonBuilder().serializeNulls().create().toJson(robot.snapshot());
        check(initial.contains("\"position\":null"), "unwritten servo must serialize as null");
        servo.scaleRange(0.2, 0.8);
        servo.setDirection(Servo.Direction.REVERSE);
        servo.setPosition(1.2);
        near(1, servo.getPosition());
        near(0.2, (double) ((Map<?, ?>) robot.snapshot().get("gripper")).get("output"));

        DcMotorEx motor = (DcMotorEx) devices.get("lf");
        motor.setDirection(DcMotor.Direction.REVERSE);
        motor.setPower(2);
        near(1, motor.getPower());
        robot.advance(0.1);
        near(2800 * (1 - Math.exp(-1)), motor.getVelocity());
        near(103, motor.getCurrentPosition());
        near(-103, (int) ((Map<?, ?>) robot.snapshot().get("lf")).get("shaftEncoder"));
        motor.setDirection(DcMotor.Direction.FORWARD);
        near(-103, motor.getCurrentPosition());
        expectUnsupported(() -> motor.getVelocity(AngleUnit.RADIANS));
        expectUnsupported(() -> motor.getPortNumber());
        expectUnsupported(() -> motor.getPortNumber());
        expectUnsupported(() -> motor.getCurrent(org.firstinspires.ftc.robotcore.external.navigation.CurrentUnit.AMPS));
        check(robot.unsupportedCount() == 3, "unsupported device/operation pairs not counted");

        motor.setMode(DcMotor.RunMode.STOP_AND_RESET_ENCODER);
        near(0, motor.getCurrentPosition());
        near(0, motor.getVelocity());
        motor.setTargetPosition(-200);
        motor.setMode(DcMotor.RunMode.RUN_TO_POSITION);
        motor.setPower(0.5);
        check(motor.isBusy(), "motor should be seeking target");
        robot.advance(1);
        near(-200, motor.getCurrentPosition());
        check(!motor.isBusy(), "motor overshot target");

        DcMotorEx a = (DcMotorEx) devices.get("brakeTest");
        DcMotorEx b = (DcMotorEx) devices.get("coastTest");
        a.setVelocity(2000);
        b.setVelocity(50 * 360, AngleUnit.DEGREES);
        robot.advance(2);
        near(2000, a.getVelocity());
        near(50 * 360, b.getVelocity(AngleUnit.DEGREES));
        near(a.getCurrentPosition(), b.getCurrentPosition());
        a.setZeroPowerBehavior(DcMotor.ZeroPowerBehavior.BRAKE);
        a.setVelocity(0);
        b.setZeroPowerBehavior(DcMotor.ZeroPowerBehavior.FLOAT);
        b.setPower(0);
        robot.advance(0.1);
        check(a.getVelocity() < b.getVelocity(), "brake should decelerate faster than coast");
        var ypr = ((IMU) devices.get("imu")).getRobotYawPitchRollAngles();
        check(ypr.getYaw(AngleUnit.RADIANS) != 0, "single shaft displacement must change yaw");
        near(3_200_000_000L, ypr.getAcquisitionTime());

        int ticks = b.getCurrentPosition();
        robot.stop();
        robot.advance(1);
        near(ticks, b.getCurrentPosition());
        for (var device : devices.values()) {
            if (device instanceof DcMotorEx m) {
                near(0, m.getPower());
                near(0, m.getVelocity());
                check(!m.isMotorEnabled(), "motor stayed enabled after stop");
            }
        }
        System.out.println("PASS hardware: registry, servo, direction, dynamics, encoder, IMU, stop");
    }

    private static void expectUnsupported(Runnable action) {
        try {
            action.run();
            throw new AssertionError("missing configuration should not return a fabricated value");
        } catch (UnsupportedOperationException expected) { }
    }

    private static void near(double expected, double actual) {
        check(Math.abs(expected - actual) <= 1e-7 * Math.max(1, Math.abs(expected)), expected + " != " + actual);
    }

    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }
}
