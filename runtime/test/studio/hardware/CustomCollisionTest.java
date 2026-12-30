package studio.hardware;

import java.util.*;
import studio.hardware.PlanarDrive.Pose;

/** Deterministic tests of the actual production movement solver, independent of OpMode timing. */
public final class CustomCollisionTest {
    private static final double EDGE = 1792.8539;
    private static final Pose ORIGIN = new Pose(0,0,0);

    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError(message);
    }

    private static void near(double want, double actual) {
        check(Math.abs(want-actual) < .001, want + " != " + actual);
    }

    private static double[] box(double x, double y, double hx, double hy, double low, double high) {
        double[] p = new double[24];
        for (int i=0; i<8; i++) {
            p[3*i] = x + ((i&1) == 0 ? -hx : hx);
            p[3*i+1] = y + ((i&2) == 0 ? -hy : hy);
            p[3*i+2] = i < 4 ? low : high;
        }
        return p;
    }

    private static FieldCollision field(double[]... shapes) {
        return FieldCollision.custom(shapes);
    }

    private static void wallsAndSwitch() {
        var small = field(box(0,0,60,35,0,120));
        var large = field(box(0,0,125,160,0,150));
        for (int sign : new int[]{-1,1}) {
            var lane = new Pose(0,1000,0);
            var wall = small.move(lane,sign*8000,0,0);
            near(sign*(EDGE-60),wall.xMm());
            near(sign*(EDGE-125),large.move(lane,sign*8000,0,0).xMm());
            near(sign*(EDGE-35),small.move(ORIGIN,0,sign*8000,0).yMm());
            near(sign*(EDGE-160),large.move(ORIGIN,0,sign*8000,0).yMm());
            check(!small.overlaps(wall) && large.overlaps(wall) && FieldCollision.BIOBUZZ.overlaps(wall),
                    "changing geometry at wall");
            var corner = small.move(wall,sign*500,1000,0);
            for (int i=0; i<200; i++) corner = small.move(corner,sign*25,25,0);
            near(sign*(EDGE-60),corner.xMm());
            near(EDGE-35,corner.yMm());
            near(corner.yMm()-100,small.move(corner,0,-100,0).yMm());
        }
        check(!large.overlapsOrigin() && small.overlaps(new Pose(9000,0,0)), "exterior overlap");
        check(field(box(601,0,5,5,10,30)).overlapsOrigin(), "bar overlap");
        check(field(box(0,0,2000,5,500,600)).overlapsOrigin(), "oversize at origin");
        System.out.println("PASS custom extents, four boundaries, 400 corner holds, switch overlap and release");
    }

    private static void heights() {
        var mid = field(box(0,0,40,28,110,122));
        var above = field(box(0,0,40,28,600,650));
        for (int k=0; k<4; k++) {
            double yaw = k*Math.PI/2, c = Math.cos(yaw), s = Math.sin(yaw);
            var pose = new Pose(1100*c-594*s,1100*s+594*c,yaw);
            var stopped = mid.move(pose,5000*c,5000*s,0);
            near(1667.00327-40,stopped.xMm()*c+stopped.yMm()*s);
            var clear = above.move(pose,5000*c,5000*s,0);
            near(EDGE-40,clear.xMm()*c+clear.yMm()*s);
        }
        var low = field(box(0,0,30,30,0,50));
        for (int sign : new int[]{-1,1}) {
            near(577.84998-30,sign*low.move(ORIGIN,sign*10000,0,0).xMm());
            near(EDGE-40,sign*mid.move(ORIGIN,sign*10000,0,0).xMm());
            for (int end : new int[]{-1,1}) {
                var incline = mid.move(new Pose(0,end*420,0),sign*3000,0,0);
                near((sign > 0 ? 558.49257 : 558.11593)-40,sign*incline.xMm());
                var upper = field(box(0,0,40,28,502,508));
                near((sign > 0 ? 454.78163 : 454.40499)-40,
                        sign*upper.move(new Pose(0,end*250,0),sign*3000,0,0).xMm());
            }
        }
        var high = field(box(0,0,40,40,1042,1050));
        var start = new Pose(0,-1000,0);
        near(1000,low.move(start,0,2000,0).yMm());
        near(-52.7,high.move(start,0,2000,0).yMm());
        // XY projection of the full slanted prism extends to +210. Only the
        // bottom 54.55387 mm can reach the bar at this Y.
        double[] slanted = box(0,0,10,30,0,200);
        for (int i=12; i<24; i+=3) slanted[i]+=200;
        near(577.84998-10-54.55387, field(slanted).move(ORIGIN,6000,0,0).xMm());
        System.out.println("PASS flower layers x4, both bars, slopes at 2 heights x4, overhead and slanted hull cuts");
    }

    private static void gapsAndMotion() {
        // The flower fits inside the U. Its two arms extend past the
        // front of layer B until the perimeter stops them.
        var frame = field(box(0,-110,90,10,100,120), box(0,110,90,10,100,120),
                          box(-80,0,10,100,100,120));
        var approach = new Pose(1100,594,0);
        near(EDGE-90,frame.move(approach,4000,0,0).xMm());
        check(!frame.overlaps(new Pose(1690,594,0)), "U gap filled");
        var longBox = field(box(0,0,260,24,0,120));
        var spun = longBox.move(new Pose(0,1650,0),0,0,2*Math.PI);
        double angle = spun.headingRad();
        check(angle > .3 && angle < .7, "missed full rotation");
        near(EDGE,1650+260*Math.sin(angle)+24*Math.cos(angle));
        near(angle-.1,longBox.move(spun,0,0,-.1).headingRad());
        var combined = longBox.move(ORIGIN,6500,0,3);
        check(combined.xMm()>300 && combined.xMm()<335 && !longBox.overlaps(combined), "combined " + combined);
        var random = new Random(25787);
        var pose = ORIGIN;
        for (int i=0; i<800; i++) {
            double speed = i%7 == 0 ? 8000 : 90;
            double dx = speed*(random.nextDouble()-.5), dy = speed*(random.nextDouble()-.5);
            var next = frame.move(pose,dx,dy,random.nextDouble()-.5);
            check(!frame.overlaps(next) && Math.hypot(next.xMm()-pose.xMm(),next.yMm()-pose.yMm()) <=
                    Math.hypot(dx,dy)+1e-6, "bad pose " + i + " " + next);
            pose = next;
        }
        System.out.println("PASS U aperture, full-turn CCD, reverse and combined motion, 800 compound moves");
    }

    private static void curvedAndIrregular() {
        // Same angular sampling as CollisionScene. Rotating half a facet
        // distinguishes the polygon from a circle and from its enclosing box.
        for (int rings : new int[]{2,7,8}) {
            int sides = rings == 2 ? 24 : 16;
            int count = sides*rings;
            double[] p = new double[3*(count+(rings==2 ? 0 : 2))];
            double half = rings == 7 ? 0 : 40;
            for (int i=0; i<count; i++) {
                int ring = i/sides;
                double latitude = rings == 2 ? 0 : (ring-3-(rings==8 && ring>=4 ? 1 : 0))*Math.PI/8;
                double theta = 2*Math.PI*(i%sides)/sides;
                p[3*i] = 50*Math.cos(latitude)*Math.cos(theta);
                p[3*i+1] = 50*Math.cos(latitude)*Math.sin(theta);
                p[3*i+2] = 100 + 50*Math.sin(latitude) + (ring<rings/2 ? -half : half);
            }
            if (rings > 2) {
                p[3*count+2] = 50-half;
                p[3*count+5] = 150+half;
            }
            var f = field(p);
            var start = new Pose(0,1000,Math.PI/sides);
            near(EDGE-50*Math.cos(Math.PI/sides),f.move(start,5000,0,0).xMm());
            // Cylinder above bar, sphere touches at bottom cap, capsule on lower hemisphere.
            double x = f.move(ORIGIN,5000,0,0).xMm();
            if (rings == 2) near(EDGE-50,x);
            else if (rings == 7) check(x>555 && x<559, "sphere/bar " + x);
            else check(x>527 && x<530, "capsule/bar " + x);
        }
        double[] wedge = {-40,-50,100, 120,-50,100, -40,50,100, -40,-50,150};
        var f = field(wedge);
        // Only the thin tip of the wedge is below the southern edge of the flower.
        check(!f.overlaps(new Pose(1560,505,0)) && f.overlaps(new Pose(1560,630,0)), "triangle vs AABB");
        System.out.println("PASS tilted facet contacts, cylinder, sphere, capsule and tetrahedral aperture");
    }

    private static void slices() {
        // Cross-check dense clipping against every chord, including the ones
        // discarded during interior-edge pruning.
        var random = new Random(1024);
        double[] p = new double[3*114];
        for (int i=0; i<p.length; i++) p[i] = random.nextDouble()*100;
        var solid = new ConvexBody(p);
        for (int z=10; z<=90; z+=10) {
            double[] xy = solid.slice(z,z+1);
            for (int i=0; i<p.length; i+=3) for (int j=0; j<p.length; j+=3) {
                if (p[i+2] >= z || p[j+2] <= z) continue;
                double f = (z-p[i+2])/(p[j+2]-p[i+2]);
                double x = p[i]+f*(p[j]-p[i]), y = p[i+1]+f*(p[j+1]-p[i+1]);
                for (int k=0; k<xy.length; k+=2) {
                    int m = (k+2)%xy.length;
                    check((xy[m]-xy[k])*(y-xy[k+1]) - (xy[m+1]-xy[k+1])*(x-xy[k]) > -1e-8,
                            "dropped support vertex");
                }
            }
        }
        for (var bad : new double[][]{null, new double[0], new double[12], new double[489],
                box(0,0,1,1,5,5), box(0,0,Double.NaN,1,1,5)}) {
            try { field(bad); throw new AssertionError("accepted invalid geometry"); }
            catch (IllegalArgumentException expected) { /* rejected */ }
        }
        System.out.println("PASS dense convex cross-sections and invalid input rejection");
    }

    private static void benchmark() {
        double[][] model = new double[12][];
        for (int i=0; i<12; i++) model[i] = box((i%4-1.5)*85,(i/4-1)*110,40,50,0,130);
        long started = System.nanoTime();
        var field = field(model);
        double bind = (System.nanoTime()-started)/1e6;
        long[] ns = new long[2000];
        var pose = ORIGIN;
        for (int i=-500; i<ns.length; i++) {
            long before = System.nanoTime();
            pose = field.move(pose,Math.sin(.005*i)*10,6*Math.cos(i*.003),.008);
            if (i>=0) ns[i] = System.nanoTime()-before;
        }
        check(!field.overlaps(pose), "benchmark overlap");
        Arrays.sort(ns);
        System.out.printf(Locale.ROOT,
                "PASS solver benchmark 12 boxes / 96 vertices, bind %.3f ms, 2000 moves mean %.4f ms p95 %.4f ms%n",
                bind, Arrays.stream(ns).average().orElseThrow()/1e6, ns[1900]/1e6);
    }

    public static void main(String[] args) {
        wallsAndSwitch();
        heights();
        gapsAndMotion();
        curvedAndIrregular();
        slices();
        benchmark();
    }
}
