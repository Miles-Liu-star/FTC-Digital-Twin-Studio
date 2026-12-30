package studio.hardware;

import com.qualcomm.robotcore.hardware.HardwareDevice;
import java.util.*;

/** Integrates actual shaft travel. World coordinates are forward X, left Y, CCW positive.
 * A unit differential integrates one radian per second on the normalized bench.
 * No wheel diameter, track width or gear ratio is inferred from the robot's name. */
final class PlanarDrive {
    record Wheel(String name, boolean reversed) {}
    record Config(Wheel frontLeft, Wheel backLeft, Wheel frontRight, Wheel backRight,
                  double forwardInchesPerSecond, double strafeInchesPerSecond,
                  double gradeX, double gradeY) {}
    record Pose(double xMm, double yMm, double headingRad) {}
    record Motion(double forward, double left, double turn, double yaw, double pitch, double roll) {}

    private final VirtualMotor[] motors = new VirtualMotor[4];
    private final int[] signs = new int[4];
    private final Config config;
    private Pose pose = new Pose(0, 0, 0);
    private FieldCollision collision = FieldCollision.BIOBUZZ;

    boolean initialize(FieldCollision candidate, double[] start) {
        if (start == null) return install(candidate);
        if (!candidate.validStart(start)) return false;
        pose = new Pose(start[0], start[1], start[2]);
        collision = candidate;
        return true;
    }

    boolean install(FieldCollision candidate) {
        if (candidate.overlaps(pose)) return false;
        collision = candidate;
        return true;
    }

    PlanarDrive(Config config, Map<String, HardwareDevice> devices) {
        this.config = config;
        if (config == null) return;
        if (!(config.forwardInchesPerSecond > 0 && config.strafeInchesPerSecond > 0)
                || !Double.isFinite(config.forwardInchesPerSecond + config.strafeInchesPerSecond)
                || !Double.isFinite(config.gradeX) || !Double.isFinite(config.gradeY))
            throw new IllegalArgumentException("Invalid drive speeds or slope");
        Wheel[] wheels = {config.frontLeft, config.backLeft, config.frontRight, config.backRight};
        var names = new HashSet<String>();
        for (int i = 0; i < wheels.length; i++) {
            var wheel = wheels[i];
            if (wheel == null || !(devices.get(wheel.name) instanceof VirtualMotor motor) || !names.add(wheel.name))
                throw new IllegalArgumentException("Expected four distinct configured drive motors, check " + wheel);
            motors[i] = motor;
            signs[i] = wheel.reversed ? -1 : 1;
        }
    }

    private double travel(int index) { return signs[index] * motors[index].normalizedTravel(); }

    Motion advance() {
        if (config == null) return new Motion(0, 0, 0, pose.headingRad, 0, 0);
        double fl = travel(0), bl = travel(1), fr = travel(2), br = travel(3);
        double forward = (fl + bl + fr + br) / 4 * config.forwardInchesPerSecond * 25.4;
        double left = (-fl + bl + fr - br) / 4 * config.strafeInchesPerSecond * 25.4;
        double turn = (-fl - bl + fr + br) / 4;
        double mid = pose.headingRad + turn / 2;
        double dx = forward * Math.cos(mid) - left * Math.sin(mid);
        double dy = forward * Math.sin(mid) + left * Math.cos(mid);
        Pose before = pose;
        pose = collision.move(before, dx, dy, turn);
        // Pods and IMU measure chassis motion. Drive encoders still report shaft travel.
        double heading = pose.headingRad;
        turn = heading - before.headingRad;
        mid = before.headingRad + turn / 2;
        dx = pose.xMm - before.xMm;
        dy = pose.yMm - before.yMm;
        forward = dx * Math.cos(mid) + dy * Math.sin(mid);
        left = -dx * Math.sin(mid) + dy * Math.cos(mid);
        // Project the optional terrain gradient onto the current forward and left axes.
        double pitch = Math.atan(config.gradeX * Math.cos(heading) + config.gradeY * Math.sin(heading));
        double roll = Math.atan((-config.gradeX * Math.sin(heading) + config.gradeY * Math.cos(heading)) * Math.cos(pitch));
        return new Motion(forward, left, turn, heading, pitch, roll);
    }

    Pose pose() { return pose; }
}
