package studio.diagnostics;

import com.google.gson.JsonObject;
import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.hardware.rev.RevHubOrientationOnRobot;
import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.TeleOp;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.IMU;
import org.firstinspires.ftc.robotcore.external.navigation.AngleUnit;
import org.firstinspires.ftc.robotcore.external.navigation.DistanceUnit;

/** Built-in bench OpMode. Only the wiring is injected. Every reading uses a public FTC API. */
@TeleOp(name = "Studio · 遥测诊断")
public final class TelemetryProbe extends OpMode {
    private final JsonObject profile;
    private DcMotorEx motor;
    private IMU imu;
    private GoBildaPinpointDriver pinpoint;
    private int loops;

    public TelemetryProbe(JsonObject profile) { this.profile = profile; }

    @Override public void init() {
        if (!profile.has("drive") || !profile.has("pinpoints") || profile.getAsJsonArray("pinpoints").isEmpty()
                || profile.getAsJsonArray("imus").isEmpty()) {
            publish("INIT");
            return;
        }
        var wheel = profile.getAsJsonObject("drive").getAsJsonObject("frontLeft");
        motor = hardwareMap.get(DcMotorEx.class, wheel.get("name").getAsString());
        motor.setDirection(wheel.get("reversed").getAsBoolean() ? DcMotorEx.Direction.REVERSE : DcMotorEx.Direction.FORWARD);
        imu = hardwareMap.get(IMU.class, profile.getAsJsonArray("imus").get(0).getAsString());
        if (!imu.initialize(new IMU.Parameters(new RevHubOrientationOnRobot(
                RevHubOrientationOnRobot.LogoFacingDirection.UP, RevHubOrientationOnRobot.UsbFacingDirection.FORWARD))))
            throw new IllegalStateException("IMU initialization failed");
        var pod = profile.getAsJsonArray("pinpoints").get(0).getAsJsonObject();
        pinpoint = hardwareMap.get(GoBildaPinpointDriver.class, pod.get("name").getAsString());
        pinpoint.setOffsets(pod.get("xOffsetMm").getAsDouble(), pod.get("yOffsetMm").getAsDouble(), DistanceUnit.MM);
        pinpoint.setEncoderDirections(direction(pod, "xReversed"), direction(pod, "yReversed"));
        publish("INIT");
    }

    private static GoBildaPinpointDriver.EncoderDirection direction(JsonObject pod, String key) {
        return pod.get(key).getAsBoolean() ? GoBildaPinpointDriver.EncoderDirection.REVERSED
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
