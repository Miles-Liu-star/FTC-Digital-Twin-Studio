package studio.hardware;

import com.qualcomm.robotcore.hardware.HardwareDevice;
import java.util.*;

/** Integrates actual shaft travel. World coordinates are forward X, right Y, CCW positive.
 * A unit differential integrates one radian per second on the normalized bench.
 * No wheel diameter, track width or gear ratio is inferred from the robot's name. */
final class PlanarDrive {
    record Wheel(String name, boolean reversed) {}
    record Config(Wheel frontLeft, Wheel backLeft, Wheel frontRight, Wheel backRight,
                  double forwardInchesPerSecond, double strafeInchesPerSecond,
                  double gradeX, double gradeY) {}
    record Pose(double xMm, double yMm, double headingRad) {}
    record Motion(double forward, double right, double turn, double yaw, double pitch, double roll) {}

    private final VirtualMotor[] motors = new VirtualMotor[4];
    private final int[] signs = new int[4];
    private final Config config;
    private double x, y, heading;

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
        if (config == null) return new Motion(0, 0, 0, heading, 0, 0);
        double fl = travel(0), bl = travel(1), fr = travel(2), br = travel(3);
        double forward = (fl + bl + fr + br) / 4 * config.forwardInchesPerSecond * 25.4;
        double right = (fl - bl - fr + br) / 4 * config.strafeInchesPerSecond * 25.4;
        double turn = (-fl - bl + fr + br) / 4;
        var delta = project(forward, right, heading + turn / 2);
        x += delta.x;
        y += delta.y;
        heading += turn;
        // Project the optional terrain gradient onto the current forward and left axes.
        double pitch = Math.atan(config.gradeX * Math.cos(heading) - config.gradeY * Math.sin(heading));
        double roll = Math.atan((-config.gradeX * Math.sin(heading) - config.gradeY * Math.cos(heading)) * Math.cos(pitch));
        return new Motion(forward, right, turn, heading, pitch, roll);
    }

    record Delta(double x, double y) {}

    // Positive yaw turns forward toward world -Y. Both integrators use midpoint yaw.
    static Delta project(double forward, double right, double yaw) {
        double c = Math.cos(yaw), s = Math.sin(yaw);
        return new Delta(forward * c + right * s, right * c - forward * s);
    }

    Pose pose() { return new Pose(x, y, heading); }
}
