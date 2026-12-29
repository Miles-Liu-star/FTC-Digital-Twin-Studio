package studio.hardware;

import com.google.gson.JsonParser;
import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.hardware.rev.RevHubOrientationOnRobot;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.IMU;
import org.firstinspires.ftc.robotcore.external.navigation.*;

import java.nio.file.Files;
import java.nio.file.Path;

import static com.qualcomm.robotcore.hardware.DcMotorSimple.Direction.*;
import static org.firstinspires.ftc.robotcore.external.navigation.AngleUnit.*;
import static org.firstinspires.ftc.robotcore.external.navigation.DistanceUnit.MM;

/** Cross-check the integrated drive against SDK sensors accessed through HardwareMap. */
public final class MotionTest {
    private final VirtualHardware robot;
    private final DcMotorEx fl, bl, fr, br;
    private final IMU imu;
    private final GoBildaPinpointDriver odo;

    private MotionTest(Path config) throws Exception {
        robot = new VirtualHardware(config);
        var map = robot.hardwareMap();
        fl = map.get(DcMotorEx.class, "lf");
        bl = map.get(DcMotorEx.class, "lb");
        fr = map.get(DcMotorEx.class, "rf");
        br = map.get(DcMotorEx.class, "rb");
        fl.setDirection(REVERSE);
        bl.setDirection(FORWARD);
        fr.setDirection(REVERSE);
        br.setDirection(FORWARD);
        imu = map.get(IMU.class, "imu");
        check(imu.initialize(new IMU.Parameters(new RevHubOrientationOnRobot(
                RevHubOrientationOnRobot.LogoFacingDirection.RIGHT,
                RevHubOrientationOnRobot.UsbFacingDirection.UP))), "IMU initialization failed");
        odo = map.get(GoBildaPinpointDriver.class, "odo");
        odo.setOffsets(-50, -100, MM);
        var reverse = GoBildaPinpointDriver.EncoderDirection.REVERSED;
        odo.setEncoderDirections(reverse, reverse);
        odo.setEncoderResolution(GoBildaPinpointDriver.GoBildaOdometryPods.goBILDA_4_BAR_POD);
    }

    private PlanarDrive.Pose pose() { return (PlanarDrive.Pose) robot.pose(); }

    private void powers(double frontLeft, double backLeft, double frontRight, double backRight) {
        fl.setPower(frontLeft);
        bl.setPower(backLeft);
        fr.setPower(frontRight);
        br.setPower(backRight);
    }

    private void translation(boolean strafe) {
        robot.advance(0.02);
        odo.setPosition(new Pose2D(MM, 120, -50, DEGREES, 90));
        odo.update();
        check(odo.getDeviceStatus() == GoBildaPinpointDriver.DeviceStatus.READY, "Pinpoint not ready");
        check(pose().equals(new PlanarDrive.Pose(0, 0, 0)), "Sensor rebase changed world pose");
        double sign = strafe ? -1 : 1;
        powers(sign, 1, 1, sign);
        robot.advance(0.1);
        // At one response time the shaft travels much less than the target speed times dt.
        var config = robot.profile().getAsJsonObject();
        double speed = config.getAsJsonObject("drive")
                .get(strafe ? "strafeInchesPerSecond" : "forwardInchesPerSecond").getAsDouble() * 25.4;
        double maxTicks = config.getAsJsonObject("testBench").get("maxTicksPerSecond").getAsDouble();
        int ticks = bl.getCurrentPosition();
        check(ticks > 0 && ticks < 0.1 * maxTicks, "wheel travel equals command or zero");
        near(sign * ticks, fl.getCurrentPosition(), 0);
        near(ticks, fr.getCurrentPosition(), 0);
        near(sign * ticks, br.getCurrentPosition(), 0);
        double distance = strafe ? pose().yMm() : pose().xMm();
        near(ticks * speed / maxTicks, distance, speed / maxTicks * 0.501);
        near(0, strafe ? pose().xMm() : pose().yMm(), 1e-8);
        near(0, pose().headingRad(), 1e-8);
        // SDK bulk data is cached until update. Motion rotates into the sensor's own frame.
        near(120, odo.getPosX(MM), 0.001);
        near(-50, odo.getPosY(MM), 0.001);
        odo.update();
        near(120 - (strafe ? distance : 0), odo.getPosX(MM), 0.04);
        near(-50 + (strafe ? 0 : distance), odo.getPosY(MM), 0.04);
        near(90, odo.getHeading(DEGREES), 0.001);
        powers(0, 0, 0, 0);
        robot.advance(0.02);
        check((strafe ? pose().yMm() : pose().xMm()) > distance, "shaft coast ignored");
        robot.stop();
        var stopped = pose();
        var finalSensor = (java.util.Map<?,?>) robot.snapshot().get("odo");
        for (String field : new String[]{"vx", "vy", "headingVelocity"})
            near(0, (double)finalSensor.get(field), 0);
        robot.advance(0.2);
        check(stopped.equals(pose()), "robot moved after STOP");
    }

    private void blocked() {
        powers(1, 1, 1, 1);
        for (int i = 0; i < 60; i++) robot.advance(.02);
        odo.update();
        near(390.85, pose().xMm(), .001);
        near(pose().xMm(), odo.getPosX(MM), .04);
        int ticks = bl.getCurrentPosition();
        for (int i = 0; i < 50; i++) robot.advance(.02);
        odo.update();
        check(bl.getCurrentPosition() > ticks, "contact froze the drive shafts");
        near(0, odo.getVelX(MM), 1e-6);
        near(pose().xMm(), odo.getPosX(MM), .04);
        powers(-1, -1, 1, 1);
        for (int i = 0; i < 50; i++) robot.advance(.02);
        odo.update();
        near(0, pose().headingRad(), 1e-6);
        near(pose().headingRad(), imu.getRobotYawPitchRollAngles().getYaw(RADIANS), 1e-6);
        near(pose().headingRad(), odo.getHeading(RADIANS), 1e-6);
        near(0, imu.getRobotAngularVelocity(RADIANS).zRotationRate, 1e-6);
        powers(-1, -1, -1, -1);
        for (int i = 0; i < 12; i++) robot.advance(.02);
        odo.update();
        check(pose().xMm() < 200, "could not back off bar");
        near(pose().xMm(), odo.getPosX(MM), .15);
        near(pose().headingRad(), odo.getHeading(RADIANS), 1e-6);
        robot.stop();
        System.out.println("PASS contact through drive shafts, world pose, SDK Pinpoint and IMU, reverse release");
    }

    private void turn(boolean slope) {
        powers(-1, -1, 1, 1);
        robot.advance(0.1);
        var angles = imu.getRobotYawPitchRollAngles();
        double yaw = angles.getYaw(RADIANS), pitch = angles.getPitch(RADIANS), roll = angles.getRoll(RADIANS);
        check(yaw > 0 && yaw < 0.1, "expected partial counterclockwise turn");
        near(yaw, pose().headingRad(), 1e-7);
        near(0, pose().xMm(), 1e-7);
        near(0, pose().yMm(), 1e-7);
        if (slope) {
            check(pitch > 0 && roll < 0, "slope not projected onto the robot");
        } else {
            near(0, pitch, 1e-8);
            near(0, roll, 1e-8);
        }
        var rate = imu.getRobotAngularVelocity(RADIANS);
        var orientation = imu.getRobotOrientation(AxesReference.INTRINSIC, AxesOrder.ZXY, RADIANS);
        var q = imu.getRobotOrientationAsQuaternion();
        check(angles.getAcquisitionTime() == 100_000_000L && rate.acquisitionTime == angles.getAcquisitionTime()
                && orientation.acquisitionTime == rate.acquisitionTime && q.acquisitionTime == rate.acquisitionTime,
                "inconsistent sample times");
        near(1, q.w*q.w + q.x*q.x + q.y*q.y + q.z*q.z, 1e-6);
        near(yaw, orientation.firstAngle, 1e-6);
        near(pitch, orientation.secondAngle, 1e-6);
        near(roll, orientation.thirdAngle, 1e-6);
        if (!slope) {
            near(0, rate.xRotationRate, 1e-6);
            near(0, rate.yRotationRate, 1e-6);
            near(yaw / 0.1, rate.zRotationRate, 1e-6);
            near(Math.toDegrees(yaw / 0.1), imu.getRobotAngularVelocity(DEGREES).zRotationRate, 1e-5);
        }
        odo.update();
        near(0, odo.getPosX(MM), 0.04);
        near(0, odo.getPosY(MM), 0.04);
        near(yaw, odo.getHeading(RADIANS), 1e-6);
        imu.resetYaw();
        near(0, imu.getRobotYawPitchRollAngles().getYaw(RADIANS), 1e-8);
        near(yaw, pose().headingRad(), 1e-7);
        robot.advance(0.1);
        odo.update();
        near(pose().headingRad() - yaw, imu.getRobotYawPitchRollAngles().getYaw(RADIANS), 1e-6);
        near(pose().headingRad(), odo.getHeading(RADIANS), 1e-6);
        if (slope) check(Math.abs(imu.getRobotYawPitchRollAngles().getPitch(RADIANS) - pitch) > 0.001,
                "pitch failed to change with heading");
        robot.stop();
        near(0, imu.getRobotAngularVelocity(DEGREES).zRotationRate, 1e-8);
    }

    public static void main(String[] args) throws Exception {
        Path config = Path.of(args[0]);
        new MotionTest(config).translation(false);
        new MotionTest(config).translation(true);
        new MotionTest(config).turn(false);
        new MotionTest(config).blocked();
        var profile = JsonParser.parseString(Files.readString(config)).getAsJsonObject();
        var drive = profile.getAsJsonObject("drive");
        drive.addProperty("gradeX", 0.15);
        drive.addProperty("gradeY", -0.08);
        Path slope = Files.createTempFile("drive-grade-", ".json");
        try {
            Files.writeString(slope, profile.toString());
            new MotionTest(slope).turn(true);
        } finally {
            Files.deleteIfExists(slope);
        }
        System.out.println("PASS motion: shaft travel, forward, strafe, coast, turn, IMU orientation, rates,"
                + " yaw reset, slope, independent Pinpoint frame and STOP");
    }

    private static void check(boolean ok, String reason) { if (!ok) throw new AssertionError(reason); }
    private static void near(double expected, double actual, double tolerance) {
        check(Math.abs(expected - actual) <= tolerance, expected + " != " + actual);
    }
}
