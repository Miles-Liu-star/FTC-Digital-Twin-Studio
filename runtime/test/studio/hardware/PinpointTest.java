package studio.hardware;

import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver.DeviceStatus;
import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver.EncoderDirection;
import org.firstinspires.ftc.robotcore.external.navigation.Pose2D;
import static org.firstinspires.ftc.robotcore.external.navigation.AngleUnit.DEGREES;
import static org.firstinspires.ftc.robotcore.external.navigation.DistanceUnit.*;
import static org.firstinspires.ftc.robotcore.external.navigation.UnnormalizedAngleUnit.RADIANS;
import java.nio.file.Path;
import java.util.List;

public final class PinpointTest {
    private static void check(boolean condition, String label) {
        if (!condition) throw new AssertionError(label);
    }

    private static void near(double actual, double target, double tolerance) {
        check(Math.abs(actual - target) <= tolerance, "expected " + target + ", got " + actual);
    }

    public static void main(String[] args) {
        var map = new Registry(Path.of("pinpoint-test.json"), List.of());
        var bad = new VirtualPinpoint("bad", Double.NaN, 0, false, false);
        map.register("GoBildaPinpointDriver", bad, null);
        try {
            map.get(GoBildaPinpointDriver.class, "bad");
            throw new AssertionError("invalid geometry accepted");
        } catch (IllegalStateException expected) {
            check(expected.getMessage().contains("driver initialization failed") &&
                    bad.status().equals("ERROR") && bad.reason().contains("pod offsets"), "initialization diagnostic");
        }

        var sensor = new VirtualPinpoint("tracker", -84, -160.875, true, true);
        map.register("GoBildaPinpointDriver", sensor, null);
        check(sensor.status().equals("REGISTERED"), "lazy initialization");
        var driver = map.get(GoBildaPinpointDriver.class, "tracker");
        check(sensor.status().equals("INITIALIZED") && driver == sensor, "SDK initialized");
        System.out.println("PASS Pinpoint: SDK lookup and initialization diagnostics");
        driver.setOffsets(-84, -160.875, MM);
        driver.setEncoderResolution(GoBildaPinpointDriver.GoBildaOdometryPods.goBILDA_4_BAR_POD);
        driver.setEncoderDirections(EncoderDirection.REVERSED, EncoderDirection.REVERSED);
        driver.update();
        check(driver.getDeviceVersion() == 2 && driver.getDeviceStatus() == DeviceStatus.NOT_READY,
                "waiting for first simulation sample");
        check(driver.getLoopTime() == 0 && driver.getFrequency() == 0, "no timing sample yet");
        near(driver.getXOffset(MM), -84, 0);
        near(driver.getYOffset(MM), -160.875, 0);
        sensor.integrate(25.4, 50.8, 0, .02);
        near(driver.getPosX(INCH), 0, 0); // SDK cache waits for update
        driver.update();
        check(sensor.status().equals("READY") && driver.getEncoderX() != 0, "ready");
        check(driver.getDeviceID() == 1 && driver.getDeviceStatus() == DeviceStatus.READY,
                "scalar reads leave V2 status intact");
        near(driver.getPosX(INCH), 1, .002);
        near(driver.getPosition().getY(INCH), 2, .002);
        near(driver.getVelX(INCH), 50, .1);
        near(driver.getVelY(INCH), 100, .1);
        near(driver.getFrequency(), 50, 0);
        sensor.integrate(0, 0, .2, .02);
        driver.update();
        near(driver.getPosX(MM), 25.4, .1);
        near(driver.getPosY(MM), 50.8, .1);
        near(driver.getHeadingVelocity(RADIANS), 10, .001);
        driver.setPosition(new Pose2D(INCH, 72, 37, DEGREES, 90));
        sensor.integrate(25.4, 0, 0, .02);
        driver.update();
        near(driver.getHeading(DEGREES), 90, .001);
        near(driver.getPosX(INCH), 72, .003);
        near(driver.getPosY(INCH), 38, .003);
        near((double) sensor.snapshot().get("y"), 38 * 25.4, .1);
        driver.setHeading(0, DEGREES);
        driver.update(GoBildaPinpointDriver.ReadData.ONLY_UPDATE_HEADING);
        near(driver.getHeading(DEGREES), 0, 0);
        driver.resetPosAndIMU();
        driver.update();
        check(driver.getDeviceStatus() == DeviceStatus.CALIBRATING, "reset");
        sensor.integrate(0, 0, 0, .25);
        driver.update();
        check(driver.getDeviceStatus() == DeviceStatus.READY, "recalibrated");
        near(driver.getPosX(MM), 0, 0);
        driver.setEncoderDirections(EncoderDirection.FORWARD, EncoderDirection.REVERSED);
        driver.setEncoderResolution(10, MM);
        sensor.integrate(100, 0, 0, .1);
        driver.update();
        near(driver.getPosX(MM), -198.94, .1);
        driver.setPosX(6000, MM);
        driver.update();
        check(driver.getDeviceStatus() == DeviceStatus.FAULT_BAD_READ && sensor.status().equals("ERROR"),
                "SDK detects implausible jumps");
        near(driver.getPosX(MM), -198.94, .1);
        driver.setPosX(0, MM);
        driver.update();
        check(driver.getDeviceStatus() == DeviceStatus.READY, "valid read after fault");
        driver.setOffsets(0, 0, MM);
        driver.setEncoderDirections(EncoderDirection.REVERSED, EncoderDirection.REVERSED);
        driver.setEncoderResolution(GoBildaPinpointDriver.GoBildaOdometryPods.goBILDA_4_BAR_POD);
        sensor.integrate(0, 0, .1, .1);
        driver.update();
        check(Math.hypot(driver.getPosX(MM), driver.getPosY(MM)) > 15,
                "wrong calibration must cause drift during pure rotation");
        try {
            driver.getPitch(DEGREES);
            throw new AssertionError("unavailable data");
        } catch (UnsupportedOperationException expected) {
            check(sensor.unsupportedCount() == 1, "unsupported counted");
        }
        check(map.unregister("tracker"), "unregistered");
        try {
            driver.update();
            throw new AssertionError("closed device readable");
        } catch (IllegalStateException expected) {
            check(expected.getMessage().contains("closed"), "closed");
        }
        var custom = new VirtualPinpoint("custom", 0, 0, false, true, 12.5);
        custom.integrate(80, 40, 0, .1);
        custom.update();
        check(custom.getEncoderX() == 1000 && custom.getEncoderY() == -500, "physical pod resolution and polarity");
        near(custom.getPosX(MM), 80, .001);
        near(custom.getPosY(MM), 40, .001);
        custom.recalibrateIMU();
        custom.integrate(0, 0, 0, .3);
        custom.update();
        near(custom.getPosX(MM), 80, .001);
        near(custom.getVelX(MM), 0, .001);
        check(custom.getDeviceStatus() == DeviceStatus.READY, "recalibrate without rebase");
        custom.close();
        System.out.println("PASS Pinpoint: SDK bulk reads, units, pose, pod geometry, calibration and faults");
    }
}
