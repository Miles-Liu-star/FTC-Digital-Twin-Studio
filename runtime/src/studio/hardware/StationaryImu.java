package studio.hardware;

import com.qualcomm.robotcore.hardware.IMU;
import org.firstinspires.ftc.robotcore.external.navigation.*;

import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Objects;

/** Level test fixture at zero heading. No simulated movement or integration of wheel commands. */
final class StationaryImu extends VirtualDevice implements IMU {
    private long nanos;

    StationaryImu(String name) { super(name); }

    @Override public boolean initialize(Parameters parameters) {
        Objects.requireNonNull(parameters);
        return true;
    }

    @Override public void resetYaw() {} // Current and reference heading are always zero.
    @Override public void resetDeviceConfigurationForOpMode() { resetYaw(); }
    @Override void advance(double seconds) { nanos += Math.round(seconds * 1e9); }

    @Override public YawPitchRollAngles getRobotYawPitchRollAngles() {
        return new YawPitchRollAngles(AngleUnit.DEGREES, 0, 0, 0, nanos);
    }

    @Override public Quaternion getRobotOrientationAsQuaternion() {
        return new Quaternion(1, 0, 0, 0, nanos);
    }

    @Override public Orientation getRobotOrientation(AxesReference reference, AxesOrder order, AngleUnit unit) {
        return new Orientation(reference, order, unit, 0, 0, 0, nanos);
    }

    @Override public AngularVelocity getRobotAngularVelocity(AngleUnit unit) {
        return new AngularVelocity(unit.getUnnormalized(), 0, 0, 0, nanos);
    }

    @Override Map<String, Object> snapshot() {
        Map<String, Object> state = new LinkedHashMap<>();
        state.put("type", "imu");
        state.put("yaw", 0.0);
        state.put("stationary", true);
        return state;
    }
}
