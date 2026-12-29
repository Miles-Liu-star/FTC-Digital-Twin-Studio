package studio.hardware;

import com.google.gson.Gson;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import studio.hardware.PlanarDrive.Pose;

/** Kinematic chassis against static BIOBUZZ geometry. All lengths in mm, angles in radians. */
final class FieldCollision {
    private record Layer(double[][] boxes, Map<String, double[]> polygons) {}
    private record Field(double[][] deck, Layer[] layers) {}
    private record Box(double x, double y, double hx, double hy) {}
    private record Plane(double x, double y, double offset) {}
    private record Obstacle(double[] xy, Plane[] faces, Box[] boxes,
                            double minX, double minY, double maxX, double maxY) {}
    private static final double EPS = 1e-9;
    private static final double SKIN = 1e-6;
    static final FieldCollision BIOBUZZ = load();

    private final List<Obstacle> obstacles = new ArrayList<>();
    private double radius;

    private static FieldCollision load() {
        var stream = FieldCollision.class.getResourceAsStream("drive.json");
        if (stream == null) throw new IllegalStateException("Missing BIOBUZZ drive.json");
        try (var reader = new InputStreamReader(stream, StandardCharsets.UTF_8)) {
            return new FieldCollision(new Gson().fromJson(reader, Field.class));
        } catch (IOException e) {
            throw new UncheckedIOException(e);
        }
    }

    private FieldCollision(Field field) {
        var chassis = new ArrayList<Box>();
        for (var layer : field.layers) {
            var boxes = new Box[layer.boxes.length];
            for (int i = 0; i < boxes.length; i++) {
                double[] b = layer.boxes[i];
                boxes[i] = new Box(b[0], b[1], b[2]/2, b[3]/2);
                chassis.add(boxes[i]);
                radius = Math.max(radius, Math.hypot(Math.abs(b[0])+b[2]/2, Math.abs(b[1])+b[3]/2));
            }
            for (double[] polygon : layer.polygons.values()) add(polygon, boxes);
        }
        // Closed perimeter at the tile edges. Extend the exterior faces past the corners.
        double l = field.deck[0][0], r = field.deck[1][0], b = field.deck[0][1], t = field.deck[1][1];
        var all = chassis.toArray(Box[]::new);
        wall(l-radius, b-radius, l, t+radius, all);
        wall(r, b-radius, r+radius, t+radius, all);
        wall(l-radius, b-radius, r+radius, b, all);
        wall(l-radius, t, r+radius, t+radius, all);
    }

    private void wall(double l, double b, double r, double t, Box[] boxes) {
        add(new double[]{l,b, r,b, r,t, l,t}, boxes);
    }

    private void add(double[] xy, Box[] boxes) {
        var faces = new Plane[xy.length/2];
        double l = xy[0], r = l, b = xy[1], t = b;
        for (int i = 0; i < xy.length; i += 2) {
            double x = xy[i], y = xy[i+1];
            int j = (i+2) % xy.length;
            double nx = xy[j+1]-y, ny = x-xy[j], len = Math.hypot(nx, ny);
            faces[i/2] = new Plane(nx/len, ny/len, (x*nx+y*ny)/len);
            l = Math.min(l,x);
            r = Math.max(r,x);
            b = Math.min(b,y);
            t = Math.max(t,y);
        }
        obstacles.add(new Obstacle(xy, faces, boxes, l, b, r, t));
    }

    private record Frame(double x, double y, double c, double s) {
        Frame(Pose p) { this(p.xMm(), p.yMm(), Math.cos(p.headingRad()), Math.sin(p.headingRad())); }

        // Lowest projection of the rotated box onto an outward separating normal.
        double support(Box box, double nx, double ny) {
            double u = nx*c + ny*s, v = ny*c - nx*s;
            return x*nx + y*ny + box.x*u + box.y*v - box.hx*Math.abs(u) - box.hy*Math.abs(v);
        }
    }

    /** Intersect the time intervals where the two bodies overlap on each SAT axis.
     * For translation these are exact. During yaw, interpolate each corner's chord
     * with a bound on arc deviation, then refine potential contacts in time order. */
    private static final class Sweep {
        final Frame start, end;
        final double padding;
        double enter, exit, nx, ny;

        Sweep(Pose from, Pose to, double padding) {
            start = new Frame(from);
            end = new Frame(to);
            this.padding = padding;
        }

        boolean axis(Box box, double x, double y, double offset) {
            double a = start.support(box,x,y) - offset - padding;
            double b = end.support(box,x,y) - offset - padding;
            if (a >= -EPS && b >= -EPS) return false;
            if (a > b && a >= -EPS) {
                double time = Math.max(0, a/(a-b));
                if (time >= enter) {
                    enter = time;
                    nx = x;
                    ny = y;
                }
            } else if (b > 0) {
                exit = Math.min(exit, a/(a-b));
            }
            return enter < exit;
        }

        boolean boxAxis(Obstacle obstacle, Box box, double x, double y) {
            double low = Double.POSITIVE_INFINITY, high = Double.NEGATIVE_INFINITY;
            for (int i = 0; i < obstacle.xy.length; i += 2) {
                double d = x*obstacle.xy[i] + y*obstacle.xy[i+1];
                low = Math.min(low, d);
                high = Math.max(high, d);
            }
            return axis(box,x,y,high) && axis(box,-x,-y,-low);
        }

        boolean intersects(Obstacle obstacle, Box box) {
            enter = 0;
            exit = 1;
            nx = ny = 0;
            for (var face : obstacle.faces)
                if (!axis(box, face.x, face.y, face.offset)) return false;
            return boxAxis(obstacle,box,start.c,start.s) && boxAxis(obstacle,box,-start.s,start.c);
        }
    }

    private record Contact(double time, double nx, double ny) {}

    private Contact sweep(Pose a, Pose b) {
        double turn = b.headingRad()-a.headingRad();
        // Linear interpolation error <= max |corner''(t)| / 8 for t in [0,1].
        double pad = radius*turn*turn/8;
        var test = new Sweep(a,b,pad);
        Contact first = null;
        double left = Math.min(a.xMm(),b.xMm())-radius, right = Math.max(a.xMm(),b.xMm())+radius;
        double bottom = Math.min(a.yMm(),b.yMm())-radius, top = Math.max(a.yMm(),b.yMm())+radius;
        for (var obstacle : obstacles) {
            if (right < obstacle.minX || left > obstacle.maxX ||
                    top < obstacle.minY || bottom > obstacle.maxY) continue;
            for (var box : obstacle.boxes) {
                if (test.intersects(obstacle,box) && (first == null || test.enter < first.time))
                    first = new Contact(test.enter, test.nx, test.ny);
            }
        }
        return first;
    }

    private static Pose between(Pose a, Pose b, double t) {
        return new Pose(a.xMm()+(b.xMm()-a.xMm())*t, a.yMm()+(b.yMm()-a.yMm())*t,
                a.headingRad()+(b.headingRad()-a.headingRad())*t);
    }

    private Pose turnUntilContact(Pose a, Pose b) {
        if (sweep(a,b) == null) return b;
        if (Math.abs(b.headingRad()-a.headingRad())*radius < SKIN) return a;
        Pose mid = between(a,b,.5);
        Pose reached = turnUntilContact(a,mid);
        return reached == mid ? turnUntilContact(mid,b) : reached;
    }

    private Pose slide(Pose pose, double dx, double dy) {
        // Resolve a second surface at a corner without reintroducing inward motion
        // on the first one. Never push the chassis back out or store rebound energy.
        Contact previous = null;
        for (int i = 0; i < 8 && Math.hypot(dx,dy) > EPS; i++) {
            Pose target = new Pose(pose.xMm()+dx, pose.yMm()+dy, pose.headingRad());
            Contact hit = sweep(pose,target);
            if (hit == null) return target;
            double inward = -(dx*hit.nx + dy*hit.ny);
            if (inward <= EPS) break;
            double time = Math.max(0, hit.time-SKIN/inward);
            pose = between(pose,target,time);
            dx = (dx+inward*hit.nx)*(1-time);
            dy = (dy+inward*hit.ny)*(1-time);
            if (previous != null && dx*previous.nx+dy*previous.ny < -EPS) break;
            previous = hit;
        }
        return pose;
    }

    Pose move(Pose from, double dx, double dy, double turn) {
        if (turn == 0) return slide(from,dx,dy);
        Pose target = new Pose(from.xMm()+dx, from.yMm()+dy, from.headingRad()+turn);
        Pose reached = turnUntilContact(from,target);
        if (reached == target || (dx == 0 && dy == 0)) return reached;
        Pose slid = slide(reached,target.xMm()-reached.xMm(),target.yMm()-reached.yMm());
        return turnUntilContact(slid,new Pose(slid.xMm(),slid.yMm(),target.headingRad()));
    }
}
