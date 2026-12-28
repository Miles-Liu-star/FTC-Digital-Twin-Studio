package studio.hardware;

import com.qualcomm.robotcore.hardware.IMU;
import com.qualcomm.hardware.rev.RevHubOrientationOnRobot;
import org.firstinspires.ftc.robotcore.external.matrices.VectorF;
import org.firstinspires.ftc.robotcore.external.navigation.*;

import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Objects;

/** Robot frame sensor. FTC intrinsic yaw, pitch and roll rotate about Z, X and Y respectively. */
final class VirtualImu extends VirtualDevice implements IMU {
    private long nanos;
    private double heading, zero, pitch, roll, wx, wy, wz;
    private volatile boolean initialized;
    private final String model;
    String connection;
    String model() { return model; }
    @Override public String getConnectionInfo() { return connection == null ? super.getConnectionInfo() : connection; }
    @Override public Manufacturer getManufacturer() { return Manufacturer.Lynx; }
    private final Quaternion mount;
    private Quaternion correction = Quaternion.identityQuaternion();
    private PlanarDrive.Motion last;

    VirtualImu(String name, Registry.Hub hub) {
        super(name);
        model = hub != null && hub.imuModel() != null ? hub.imuModel() :
                hub != null && hub.type().equals("ExpansionHub") ? "BNO055" : "BHI260AP";
        if (!model.equals("BHI260AP") && !model.equals("BNO055"))
            throw new IllegalArgumentException(name + ": unknown Hub IMU " + model);
        if (hub != null && (hub.logo() != null || hub.usb() != null)) {
            try {
                mount = new RevHubOrientationOnRobot(
                        RevHubOrientationOnRobot.LogoFacingDirection.valueOf(hub.logo()),
                        RevHubOrientationOnRobot.UsbFacingDirection.valueOf(hub.usb())).angularVelocityTransform();
            } catch (RuntimeException error) {
                throw new IllegalArgumentException(name + ": invalid Hub logo/USB directions", error);
            }
        } else mount = null; // P0 has no physical orientation. Trust the OpMode's mounting declaration.
    }

    @Override public synchronized boolean initialize(Parameters parameters) {
        requireOpen();
        Objects.requireNonNull(parameters, "IMU parameters");
        var declared = Objects.requireNonNull(parameters.imuOrientationOnRobot, "IMU orientation");
        if (mount != null) {
            // Physical chip -> robot and declared chip -> robot include REV's internal -90 deg.
            correction = mount.multiply(declared.angularVelocityTransform().inverse(), 0).normalized();
            if (last != null) sample(last, 0);
        }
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
            double pitchRate = (motion.pitch() - last.pitch()) / seconds;
            double rollRate = (motion.roll() - last.roll()) / seconds;
            double z = yawRate * Math.cos(motion.pitch());
            wx = pitchRate * Math.cos(motion.roll()) - z * Math.sin(motion.roll());
            wy = rollRate + yawRate * Math.sin(motion.pitch());
            wz = z * Math.cos(motion.roll()) + pitchRate * Math.sin(motion.roll());
        }
        last = motion;
        heading = motion.yaw();
        pitch = motion.pitch();
        roll = motion.roll();
        nanos += Math.round(seconds * 1e9);
        if (Math.abs(correction.x) + Math.abs(correction.y) + Math.abs(correction.z) > 1e-6) {
            Quaternion measured = orientation(heading).multiply(correction, nanos).normalized();
            var angles = measured.toOrientation(AxesReference.INTRINSIC, AxesOrder.ZXY, AngleUnit.RADIANS);
            heading = angles.firstAngle;
            pitch = angles.secondAngle;
            roll = angles.thirdAngle;
            if (seconds > 0) {
                var rates = correction.inverse().applyToVector(new VectorF((float)wx, (float)wy, (float)wz));
                wx = rates.get(0);
                wy = rates.get(1);
                wz = rates.get(2);
            }
        }
    }

    private double yaw() { return AngleUnit.normalizeRadians(heading - zero); }

    @Override public synchronized YawPitchRollAngles getRobotYawPitchRollAngles() {
        return new YawPitchRollAngles(AngleUnit.RADIANS, yaw(), pitch, roll, nanos);
    }

    @Override public synchronized Quaternion getRobotOrientationAsQuaternion() {
        return orientation(yaw());
    }

    private Quaternion orientation(double yaw) {
        double cy = Math.cos(yaw/2), sy = Math.sin(yaw/2);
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
        state.put("model", model);
        state.put("yaw", Math.toDegrees(yaw()));
        state.put("pitch", Math.toDegrees(pitch));
        state.put("roll", Math.toDegrees(roll));
        state.put("yawRate", Math.toDegrees(wz));
        return state;
    }
}
