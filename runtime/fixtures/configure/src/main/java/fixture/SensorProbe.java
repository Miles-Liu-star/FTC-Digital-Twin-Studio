package fixture;

import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.hardware.lynx.LynxI2cColorRangeSensor;
import com.qualcomm.hardware.rev.*;
import com.qualcomm.robotcore.eventloop.opmode.*;
import com.qualcomm.robotcore.hardware.*;
import org.firstinspires.ftc.robotcore.external.navigation.*;

/** Ordinary FTC OpMode. No studio imports and no access to simulator internals. */
@TeleOp(name = "Sensor probe")
public class SensorProbe extends OpMode {
    private DigitalChannel input, output;
    private LED led;
    private TouchSensor touch;
    private AnalogInput pot;
    private ColorRangeSensor color;
    private DistanceSensor range, laser;
    private GoBildaPinpointDriver odometry;
    private IMU imu;

    @Override public void init() {
        input = hardwareMap.digitalChannel.get("switch");
        output = hardwareMap.get(DigitalChannel.class, "out");
        touch = hardwareMap.get(RevTouchSensor.class, "limit");
        led = hardwareMap.led.get("light");
        pot = hardwareMap.analogInput.get("pot");
        color = hardwareMap.get(RevColorSensorV3.class, "color");
        range = hardwareMap.get(LynxI2cColorRangeSensor.class, "range");
        laser = hardwareMap.get(Rev2mDistanceSensor.class, "laser");
        odometry = hardwareMap.get(GoBildaPinpointDriver.class, "tracking");
        imu = hardwareMap.get(IMU.class, "heading");
        imu.initialize(new IMU.Parameters(new RevHubOrientationOnRobot(
                RevHubOrientationOnRobot.LogoFacingDirection.UP,
                RevHubOrientationOnRobot.UsbFacingDirection.FORWARD)));
        if (input.getMode() != DigitalChannel.Mode.INPUT || output.getMode() != DigitalChannel.Mode.OUTPUT
                || hardwareMap.get(AnalogInput.class,"pot") != pot || pot.getMaxVoltage() != 3.3
                || hardwareMap.get(ColorSensor.class,"color") != color || hardwareMap.colorSensor.get("range") != range
                || hardwareMap.get(DistanceSensor.class,"color") != color || hardwareMap.touchSensor.get("limit") != touch
                || hardwareMap.getAll(DistanceSensor.class).size() != 3)
            throw new IllegalStateException("Wrong driver mapping");
        output.setMode(DigitalChannel.Mode.INPUT);
        output.setMode(DigitalChannel.Mode.OUTPUT);
    }

    @Override public void loop() {
        odometry.update();
        output.setState(input.getState());
        led.enable(touch.isPressed() || pot.getVoltage() > 2);
        telemetry.addData("input", input.getState());
        telemetry.addData("V", pot.getVoltage());
        telemetry.addData("pressed", touch.getValue());
        telemetry.addData("LED", led.isLightOn());
        telemetry.addData("red", color.red());
        telemetry.addData("color", color.getNormalizedColors().toColor());
        publishDistance("range", range.getDistance(DistanceUnit.CM));
        publishDistance("laser", laser.getDistance(DistanceUnit.MM));
        telemetry.addData("yaw", imu.getRobotYawPitchRollAngles().getYaw(AngleUnit.DEGREES));
        telemetry.addData("odo", odometry.getDeviceStatus());
        telemetry.update();
    }

    private void publishDistance(String label, double value) {
        if (value == DistanceSensor.distanceOutOfRange) telemetry.addData(label, "OUT_OF_RANGE");
        else telemetry.addData(label, value);
    }
}
