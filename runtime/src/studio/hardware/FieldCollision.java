package studio.hardware;

import com.google.gson.Gson;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import studio.hardware.PlanarDrive.Pose;

/** Kinematic chassis against static BIOBUZZ geometry. All lengths in mm, angles in radians. */
public final class FieldCollision {
    private record Layer(double[] z, double[][] boxes, Map<String, double[]> polygons) {}
    record Solid(double low, double high, double[] xy) {}
    private record Field(double[][] deck, Layer[] layers, Solid[] solids) {}
    private interface Body {
        double minimum(double offset, double u, double v);
    }
    private record Box(double x, double y, double hx, double hy) implements Body {
        public double minimum(double offset, double u, double v) {
            return offset + x*u + y*v - hx*Math.abs(u) - hy*Math.abs(v);
        }
    }
    private record Plane(double x, double y, double offset) {}
    private record Obstacle(double[] xy, Plane[] faces, Body[] bodies,
                            double minX, double minY, double maxX, double maxY) {}
    private static final double EPS = 1e-9;
    private static final double SKIN = 1e-6;
    private static final Field FIELD = load();
    private static final List<PieceSweep.Prism> FIXED =
            Arrays.stream(FIELD.solids).map(PieceSweep.Prism::new).toList();
    private final List<PieceSweep.Prism> robotParts = new ArrayList<>();

    public boolean validStart(double[] start) {
        return start != null && start.length == 3 && Arrays.stream(start).allMatch(Double::isFinite)
                && !overlaps(new Pose(start[0], start[1], start[2]));
    }

    /** Stateless edit query. Shares the exact field, deck and installed body with move(). */
    public double[] edit(double[] start, double[][] pieces, int moving, double[] target) {
        if (!validStart(start)) return null;
        return new PieceSweep(FIELD.deck, FIXED, robotParts, start, pieces).query(moving, target);
    }
    public static final FieldCollision BIOBUZZ = new FieldCollision(FIELD);

    private final List<Obstacle> obstacles = new ArrayList<>();
    private double radius;

    private static Field load() {
        var stream = FieldCollision.class.getResourceAsStream("drive.json");
        if (stream == null) throw new IllegalStateException("Missing BIOBUZZ drive.json");
        try (var reader = new InputStreamReader(stream, StandardCharsets.UTF_8)) {
            return new Gson().fromJson(reader, Field.class);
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
                var box = boxes[i];
                double l=box.x-box.hx, r=box.x+box.hx, btm=box.y-box.hy, top=box.y+box.hy;
                robotParts.add(new PieceSweep.Prism(new Solid(layer.z[0], layer.z[1],
                        new double[]{l,btm, r,btm, r,top, l,top})));
                radius = Math.max(radius, Math.hypot(Math.abs(b[0])+b[2]/2, Math.abs(b[1])+b[3]/2));
            }
            for (double[] polygon : layer.polygons.values()) add(polygon, boxes);
        }
        perimeter(chassis.toArray(Box[]::new));
    }

    /** Coordinates already include the node hierarchy and collider-local transforms.
     * Bind only the shapes sharing a vertical interval with each static CAD prism. */
    public static FieldCollision custom(double[][] bodies) {
        if (bodies == null || bodies.length > 512) throw new IllegalArgumentException("Invalid collider count");
        return new FieldCollision(bodies);
    }

    private FieldCollision(double[][] bodies) {
        var candidates = new ArrayList<List<Body>>();
        for (int i = 0; i < FIELD.solids.length; i++) candidates.add(new ArrayList<>());
        var entire = new ArrayList<Body>();
        int vertices = 0;
        for (var xyz : bodies) {
            if (xyz == null || xyz.length < 12 || xyz.length > 3*162 || xyz.length%3 != 0 ||
                    (vertices += xyz.length/3) > 32768)
                throw new IllegalArgumentException("Invalid collider vertex count");
            var convex = new ConvexBody(xyz);
            var footprint = new Hull(convex.footprint());
            entire.add(footprint);
            robotParts.add(new PieceSweep.Prism(new Solid(convex.low, convex.high, footprint.xy)));
            radius = Math.max(radius, footprint.radiusFromOrigin);
            record Band(double bottom, double top) {}
            var cache = new HashMap<Band, Hull>();
            cache.put(new Band(convex.low, convex.high), footprint);
            for (int i = 0; i < FIELD.solids.length; i++) {
                var solid = FIELD.solids[i];
                double bottom = Math.max(convex.low, solid.low), top = Math.min(convex.high, solid.high);
                if (top <= bottom + EPS) continue;
                var projection = cache.computeIfAbsent(new Band(bottom, top),
                        band -> new Hull(convex.slice(band.bottom, band.top)));
                candidates.get(i).add(projection);
            }
        }
        for (int i = 0; i < FIELD.solids.length; i++) {
            var matched = candidates.get(i);
            if (!matched.isEmpty()) add(FIELD.solids[i].xy, matched.toArray(Body[]::new));
        }
        if (!entire.isEmpty()) perimeter(entire.toArray(Body[]::new));
    }

    // Four closed tile edges are independent of height. The outside of these
    // rectangles is extended for CCD. Check the actual half-spaces on swaps.
    private Body[] chassis;

    private void perimeter(Body[] all) {
        chassis = all;
        double l = FIELD.deck[0][0], r = FIELD.deck[1][0], b = FIELD.deck[0][1], t = FIELD.deck[1][1];
        wall(l-radius, b-radius, l, t+radius, all);
        wall(r, b-radius, r+radius, t+radius, all);
        wall(l-radius, b-radius, r+radius, b, all);
        wall(l-radius, t, r+radius, t+radius, all);
    }

    public boolean overlapsOrigin() {
        return overlaps(new Pose(0, 0, 0));
    }

    boolean overlaps(Pose pose) {
        var frame = new Frame(pose);
        if (chassis == null) return false;
        for (var body : chassis) {
            if (frame.support(body, 1, 0) < FIELD.deck[0][0] - EPS ||
                    frame.support(body, 0, 1) < FIELD.deck[0][1] - EPS ||
                   -frame.support(body,-1, 0) > FIELD.deck[1][0] + EPS ||
                   -frame.support(body, 0,-1) > FIELD.deck[1][1] + EPS) return true;
        }
        return sweep(pose, pose) != null;
    }

    private void wall(double l, double b, double r, double t, Body[] boxes) {
        add(new double[]{l,b, r,b, r,t, l,t}, boxes);
    }

    private void add(double[] xy, Body[] boxes) {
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

    private static final class Hull implements Body {
        final double[] xy, normals;
        final double cx, cy, extent, radiusFromOrigin;

        Hull(double[] xy) {
            this.xy = xy;
            normals = new double[xy.length];
            double l = xy[0], r = l, b = xy[1], t = b, farthest = 0;
            for (int i = 0; i < xy.length; i += 2) {
                int j = (i + 2) % xy.length;
                double dx = xy[j] - xy[i], dy = xy[j+1] - xy[i+1];
                double length = Math.hypot(dx, dy);
                normals[i] = -dy/length;
                normals[i+1] = dx/length;
                l = Math.min(l, xy[i]); r = Math.max(r, xy[i]);
                b = Math.min(b, xy[i+1]); t = Math.max(t, xy[i+1]);
                farthest = Math.max(farthest, Math.hypot(xy[i], xy[i+1]));
            }
            cx = .5*(l+r);
            cy = .5*(b+t);
            extent = .5*Math.hypot(r-l, t-b);
            radiusFromOrigin = farthest;
        }

        public double minimum(double offset, double u, double v) {
            double value = Double.POSITIVE_INFINITY;
            for (int i = 0; i < xy.length; i += 2)
                value = Math.min(value, u*xy[i] + v*xy[i+1]);
            return offset + value;
        }

        // Swept bounding circle per part. A single far-away arm should not
        // trigger narrow-phase SAT for every other part of an assembly.
        boolean near(Obstacle obstacle, Sweep sweep) {
            var a = sweep.start;
            var b = sweep.end;
            double p = extent + sweep.padding;
            double x0 = a.x + a.c*cx - a.s*cy, x1 = b.x + b.c*cx - b.s*cy;
            if (Math.max(x0,x1)+p < obstacle.minX || Math.min(x0,x1)-p > obstacle.maxX) return false;
            double y0 = a.y + a.s*cx + a.c*cy, y1 = b.y + b.s*cx + b.c*cy;
            return Math.max(y0,y1)+p >= obstacle.minY && Math.min(y0,y1)-p <= obstacle.maxY;
        }
    }

    private record Frame(double x, double y, double c, double s) {
        Frame(Pose p) { this(p.xMm(), p.yMm(), Math.cos(p.headingRad()), Math.sin(p.headingRad())); }

        // Lowest projection of the rotated body onto an outward separating normal.
        double support(Body box, double nx, double ny) {
            double u = nx*c + ny*s, v = ny*c - nx*s;
            return box.minimum(x*nx + y*ny, u, v);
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

        boolean axis(Body box, double x, double y, double offset) {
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

        boolean boxAxis(Obstacle obstacle, Body box, double x, double y) {
            double low = Double.POSITIVE_INFINITY, high = Double.NEGATIVE_INFINITY;
            for (int i = 0; i < obstacle.xy.length; i += 2) {
                double d = x*obstacle.xy[i] + y*obstacle.xy[i+1];
                low = Math.min(low, d);
                high = Math.max(high, d);
            }
            return axis(box,x,y,high) && axis(box,-x,-y,-low);
        }

        boolean intersects(Obstacle obstacle, Body box) {
            enter = 0;
            exit = 1;
            nx = ny = 0;
            for (var face : obstacle.faces)
                if (!axis(box, face.x, face.y, face.offset)) return false;
            if (box instanceof Hull h) {
                // Additional SAT directions are the negatives of the moving hull's
                // outward normals. Keep them fixed during this conservative sweep.
                for (int i = 0; i < h.normals.length; i += 2) {
                    double x = start.c*h.normals[i] - start.s*h.normals[i+1];
                    double y = start.s*h.normals[i] + start.c*h.normals[i+1];
                    double high = Double.NEGATIVE_INFINITY;
                    for (int j = 0; j < obstacle.xy.length; j += 2)
                        high = Math.max(high, x*obstacle.xy[j] + y*obstacle.xy[j+1]);
                    if (!axis(h, x, y, high)) return false;
                }
                return true;
            }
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
            for (var box : obstacle.bodies) {
                if (box instanceof Hull h && !h.near(obstacle, test)) continue;
                if (test.intersects(obstacle,box) && (first == null || test.enter < first.time)) {
                    first = new Contact(test.enter, test.nx, test.ny);
                    // Rotation only needs a conservative yes/no before subdivision.
                    if (turn != 0) return first;
                }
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
