package studio.hardware;

/** Integrates chassis increments in mm and radians. X forward, Y left, CCW positive. */
final class PlanarDrive {
    record Terrain(double gradeX, double gradeY) {}
    record Pose(double xMm, double yMm, double headingRad) {}
    record Motion(double forward, double left, double turn, double yaw, double pitch, double roll) {}

    private final Terrain terrain;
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

    PlanarDrive(Terrain grade) {
        terrain = grade == null ? new Terrain(0,0) : grade;
        if (!Double.isFinite(terrain.gradeX) || !Double.isFinite(terrain.gradeY))
            throw new IllegalArgumentException("Invalid terrain slope");
    }

    Motion stationary() { return measured(0,0,0); }

    Motion integrate(double forward, double left, double turn) {
        if (forward == 0 && left == 0 && turn == 0) return stationary();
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
        return measured(forward,left,turn);
    }

    private Motion measured(double forward, double left, double turn) {
        double heading = pose.headingRad;
        // Project the optional terrain gradient onto the current forward and left axes.
        double pitch = Math.atan(terrain.gradeX * Math.cos(heading) + terrain.gradeY * Math.sin(heading));
        double roll = Math.atan((-terrain.gradeX * Math.sin(heading) + terrain.gradeY * Math.cos(heading)) * Math.cos(pitch));
        return new Motion(forward, left, turn, heading, pitch, roll);
    }

    Pose pose() { return pose; }
}
