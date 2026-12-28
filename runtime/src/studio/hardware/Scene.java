package studio.hardware;

import java.util.List;

/** Shared top-down scene. Coordinates in mm, +X forward at startup, +Y left.
 * A probe is a point on the robot and an outward ray. No collision response. */
final class Scene {
    record Target(Double xMm, Double yMm, Double radiusMm, String color) {
        Target {
            if (xMm == null || yMm == null || radiusMm == null || !Double.isFinite(xMm + yMm + radiusMm)
                    || radiusMm <= 0 || color == null || !color.matches("#[0-9A-Fa-f]{6}"))
                throw new IllegalArgumentException("Invalid scene target: expected xMm/yMm, positive radiusMm and #RRGGBB");
        }
    }
    record Hit(double mm, int rgb) {
        boolean touching() { return mm == 0; }
        double proximity() { return Math.max(0, 1 - mm / 2000); }
    }
    private final List<Target> targets;
    Scene(List<Target> targets) {
        if (targets != null && targets.contains(null)) throw new IllegalArgumentException("Missing scene target");
        this.targets = targets == null ? List.of(new Target(320., 0., 80., "#F04432"),
                new Target(0., 700., 120., "#2770E8")) : List.copyOf(targets);
    }

    List<Target> targets() { return targets; }

    Hit observe(PlanarDrive.Pose pose, SensorSpec probe) {
        double a = pose.headingRad(), ca = Math.cos(a), sa = Math.sin(a);
        double x = pose.xMm() + probe.forwardMm() * ca - probe.leftMm() * sa;
        double y = pose.yMm() + probe.forwardMm() * sa + probe.leftMm() * ca;
        double angle = a + Math.toRadians(probe.bearingDeg());
        double dx = Math.cos(angle), dy = Math.sin(angle);
        var hit = new Hit(Double.POSITIVE_INFINITY, 0);
        for (var target : targets) {
            double rx = target.xMm - x, ry = target.yMm - y;
            double along = rx * dx + ry * dy, across = rx * dy - ry * dx;
            double delta = target.radiusMm * target.radiusMm - across * across;
            if (delta < 0) continue;
            double half = Math.sqrt(delta);
            if (along + half < 0) continue;
            double distance = Math.max(0, along - half);
            if (distance < hit.mm) hit = new Hit(distance, Integer.parseInt(target.color.substring(1), 16));
        }
        return hit;
    }
}
