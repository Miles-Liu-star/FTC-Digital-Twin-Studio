package studio.hardware;

import com.qualcomm.robotcore.hardware.IMU;
import org.firstinspires.ftc.robotcore.external.navigation.*;

import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Objects;

/** Robot frame sensor. FTC intrinsic yaw, pitch and roll rotate about Z, X and Y respectively. */
final class VirtualImu extends VirtualDevice implements IMU {
    private long nanos;
    private double heading, zero, pitch, roll, wx, wy, wz;
    private volatile boolean initialized;

    VirtualImu(String name) { super(name); }

    @Override public synchronized boolean initialize(Parameters parameters) {
        requireOpen();
        Objects.requireNonNull(parameters, "IMU parameters");
        initialized = true;
        return true;
    }

    @Override public String status() { return initialized ? super.status() : "REGISTERED"; }
    @Override public String reason() { return initialized ? super.reason() : "Waiting for imu.initialize()"; }
    @Override public synchronized void resetYaw() { requireOpen(); zero = heading; }
    @Override public void resetDeviceConfigurationForOpMode() { requireOpen(); resetYaw(); }

    synchronized void sample(PlanarDrive.Motion motion, double seconds) {
        if (seconds > 0) {
            double yawRate = motion.turn() / seconds;
            double pitchRate = (motion.pitch() - pitch) / seconds;
            double rollRate = (motion.roll() - roll) / seconds;
            double z = yawRate * Math.cos(motion.pitch());
            wx = pitchRate * Math.cos(motion.roll()) - z * Math.sin(motion.roll());
            wy = rollRate + yawRate * Math.sin(motion.pitch());
            wz = z * Math.cos(motion.roll()) + pitchRate * Math.sin(motion.roll());
        }
        heading = motion.yaw();
        pitch = motion.pitch();
        roll = motion.roll();
        nanos += Math.round(seconds * 1e9);
    }

    private double yaw() { return AngleUnit.normalizeRadians(heading - zero); }

    @Override public synchronized YawPitchRollAngles getRobotYawPitchRollAngles() {
        return new YawPitchRollAngles(AngleUnit.RADIANS, yaw(), pitch, roll, nanos);
    }

    @Override public synchronized Quaternion getRobotOrientationAsQuaternion() {
        double cy = Math.cos(yaw()/2), sy = Math.sin(yaw()/2);
        double cp = Math.cos(pitch/2), sp = Math.sin(pitch/2);
        double cr = Math.cos(roll/2), sr = Math.sin(roll/2);
        return new Quaternion((float)(cy*cp*cr - sy*sp*sr), (float)(cy*sp*cr - sy*cp*sr),
                (float)(cy*cp*sr + sy*sp*cr), (float)(sy*cp*cr + cy*sp*sr), nanos);
    }

    @Override public synchronized Orientation getRobotOrientation(AxesReference reference, AxesOrder order, AngleUnit unit) {
        Orientation result = getRobotOrientationAsQuaternion().toOrientation(reference, order, unit);
        result.acquisitionTime = nanos;
        return result;
    }

    @Override public synchronized AngularVelocity getRobotAngularVelocity(AngleUnit unit) {
        return new AngularVelocity(UnnormalizedAngleUnit.RADIANS, (float)wx, (float)wy, (float)wz, nanos)
                .toAngleUnit(unit);
    }

    @Override public synchronized void close() { super.close(); wx = wy = wz = 0; }

    @Override public synchronized Map<String, Object> snapshot() {
        Map<String, Object> state = new LinkedHashMap<>();
        state.put("type", "imu");
        state.put("yaw", Math.toDegrees(yaw()));
        state.put("pitch", Math.toDegrees(pitch));
        state.put("roll", Math.toDegrees(roll));
        state.put("yawRate", Math.toDegrees(wz));
        return state;
    }
}
