package studio.hardware;

import com.google.gson.Gson;
import java.awt.geom.AffineTransform;
import java.awt.geom.Path2D;
import java.io.InputStreamReader;
import java.util.*;
import studio.hardware.PlanarDrive.Pose;

/** Exercise the production sweep and cross-check resolved poses with Java2D polygon intersections. */
public final class CollisionTest {
    private static final FieldCollision FIELD = FieldCollision.BIOBUZZ;
    private static final double EDGE = 1792.8539;
    private static final Pose ORIGIN = new Pose(0,0,0);

    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError(message);
    }

    private static void near(double want, double actual) {
        check(Math.abs(want-actual) < .001, want + " != " + actual);
    }

    private static void walls() {
        for (int sign : new int[]{-1,1}) {
            Pose wall = FIELD.move(ORIGIN,0,sign*5000,0);
            near(sign*(EDGE-213), wall.yMm());
            Pose slide = FIELD.move(wall,200,sign*100,0);
            near(200,slide.xMm());
            near(wall.yMm(),slide.yMm());
            for (int step=1; step<=400; step++) {
                slide = FIELD.move(slide,-1,sign*10,0);
                near(200-step,slide.xMm());
                near(wall.yMm(),slide.yMm());
            }
            // From center, clear the two foot bars before crossing to the X walls.
            Pose lane = FIELD.move(ORIGIN,0,1000,0);
            wall = FIELD.move(lane,sign*5000,0,0);
            near(sign*(EDGE-187),wall.xMm());
            Pose corner = FIELD.move(wall,sign*500,1000,0);
            near(wall.xMm(),corner.xMm());
            near(EDGE-213,corner.yMm());
            Pose held = corner;
            for (int i=0; i<1000; i++) held = FIELD.move(held,sign*40,40,0);
            near(corner.xMm(),held.xMm());
            near(corner.yMm(),held.yMm());
            near(held.yMm()-150,FIELD.move(held,0,-150,0).yMm());
            double angle = sign*.6;
            Pose rotated = FIELD.move(new Pose(0,1000,angle),sign*5000,0,0);
            near(EDGE,sign*rotated.xMm()+187*Math.cos(angle)+213*Math.abs(Math.sin(angle)));
        }
        System.out.println("PASS four walls, rotated wheel corners, diagonal slide, 2000 corner holds and release");
    }

    private static void flowers() {
        for (int k=0; k<4; k++) {
            double yaw = k*Math.PI/2, c = Math.cos(yaw), s = Math.sin(yaw);
            Pose approach = new Pose(1100*c-594*s,1100*s+594*c,yaw);
            Pose hit = FIELD.move(approach,4000*c,4000*s,0);
            // At this alignment the central body, not either wheel, hits Flower Layer B.
            near(1667.00327-185, hit.xMm()*c+hit.yMm()*s);
            for (int d : new int[]{-1,1}) {
                Pose slide = FIELD.move(hit,20*c-d*30*s,20*s+d*30*c,0);
                near(hit.xMm()-d*30*s,slide.xMm());
                near(hit.yMm()+d*30*c,slide.yMm());
                near(yaw,FIELD.move(hit,0,0,d*Math.PI).headingRad());
                Pose diagonal = FIELD.move(approach,800*c-d*40*s,800*s+d*40*c,0);
                near(1482.00327,diagonal.xMm()*c+diagonal.yMm()*s);
                near(594+d*40,diagonal.yMm()*c-diagonal.xMm()*s);
            }
        }
        System.out.println("PASS four flower assemblies, both tangents, oblique approaches and rotation");
    }

    private static void frames() {
        for (int side : new int[]{-1,1}) {
            Pose bar = FIELD.move(ORIGIN,side*10000,0,0);
            near(577.84998-187,side*bar.xMm());
            Pose slide = bar;
            for (int i=1; i<=100; i++) {
                slide = FIELD.move(slide,side*25,1,0);
                near(bar.xMm(),slide.xMm());
                near(i,slide.yMm());
            }
            Pose outside = FIELD.move(new Pose(side*1200,0,0),-side*4000,0,0);
            near(815.226,side*outside.xMm());
            for (int end : new int[]{-1,1}) {
                Pose foot = FIELD.move(new Pose(side*480,end*1100,0),0,-end*4000,0);
                near(707.68967,end*foot.yMm());
                // Wheel top (144 mm) and body top (156 mm) hit different cuts of each inclined leg.
                Pose wheel = FIELD.move(new Pose(0,end*200,0),side*5000,0,0);
                near((side>0 ? 554.67164 : 554.295)-187,side*wheel.xMm());
                Pose body = FIELD.move(new Pose(0,end*300,0),side*5000,0,0);
                near((side>0 ? 551.39656 : 551.01992)-185,side*body.xMm());
                Pose turn = FIELD.move(new Pose(side*360,end*300,0),0,0,2*Math.PI);
                check(turn.headingRad()>0 && turn.headingRad()<.2,"spun through leg " + turn);
            }
        }
        Pose tunnel = FIELD.move(new Pose(0,-1000,0),0,2000,0);
        near(1000,tunnel.yMm());
        near(0,tunnel.xMm());
        System.out.println("PASS both frame bars from inside/outside, four feet, eight inclined cuts, clear center lane");
    }

    private static void rotation() {
        Pose open = FIELD.move(ORIGIN,100,80,.35);
        near(100,open.xMm());
        near(80,open.yMm());
        near(.35,open.headingRad());
        Pose spun = FIELD.move(new Pose(0,1550,0),0,0,2*Math.PI);
        double angle = spun.headingRad();
        check(angle>0 && angle<.2,"missed intermediate corner");
        near(EDGE,1550+187*Math.sin(angle)+213*Math.cos(angle));
        near(angle-.1, FIELD.move(spun,0,0,-.1).headingRad());
        Pose combined = FIELD.move(ORIGIN,4000,0,2);
        check(combined.xMm()>300 && combined.xMm()<390 && combined.headingRad()<.3,"combined sweep " + combined);
        System.out.println("PASS open motion, full-turn sweep with clear endpoints, reverse rotation and combined CCD");
    }

    private record Layer(double[][] boxes, Map<String,double[]> polygons) {}
    private record Geometry(Layer[] layers) {}

    private static void stress() throws Exception {
        Geometry field;
        try (var reader = new InputStreamReader(CollisionTest.class.getResourceAsStream("drive.json"))) {
            field = new Gson().fromJson(reader, Geometry.class);
        }
        var random = new Random(25787);
        Pose pose = ORIGIN;
        for (int i=0; i<5000; i++) {
            double scale = i%10 == 0 ? 5000 : 80;
            double dx = (random.nextDouble()-.5)*scale, dy = (random.nextDouble()-.5)*scale;
            double turn = i%3 == 0 ? 0 : (random.nextDouble()-.5)*.2;
            Pose next = FIELD.move(pose,dx,dy,turn);
            check(Math.hypot(next.xMm()-pose.xMm(),next.yMm()-pose.yMm())<=Math.hypot(dx,dy)+1e-6,
                    "gained displacement " + next);
            pose = next;
            var local = AffineTransform.getRotateInstance(-pose.headingRad());
            local.translate(-pose.xMm(),-pose.yMm());
            for (var layer : field.layers) {
                for (double[] xy : layer.polygons.values()) {
                    var path = new Path2D.Double();
                    path.moveTo(xy[0],xy[1]);
                    for (int j=2; j<xy.length; j+=2) path.lineTo(xy[j],xy[j+1]);
                    path.closePath();
                    path.transform(local);
                    for (double[] box : layer.boxes) {
                        double w = box[2]-1e-5, h = box[3]-1e-5;
                        if (path.intersects(box[0]-w/2,box[1]-h/2,w,h))
                            throw new AssertionError("overlap at step " + i + " " + pose);
                    }
                }
            }
            double c = Math.abs(Math.cos(pose.headingRad())), s = Math.abs(Math.sin(pose.headingRad()));
            check(Math.abs(pose.xMm())+187*c+213*s <= EDGE+1e-6 &&
                    Math.abs(pose.yMm())+213*c+187*s <= EDGE+1e-6, "escaped field " + pose);
        }
        System.out.println("PASS 5000 deterministic combined moves, independent Java2D overlap and perimeter checks");
    }

    private static void pieces() {
        double[] pose={0,0,0};
        double[][] balls={{1000,0,35.7,35.7}};
        double[] slide=FIELD.edit(pose,balls,0,new double[]{-1000,200,35.7});
        check(slide[0]>640 && slide[0]<700,"passed through foot bar "+Arrays.toString(slide));
        check(Math.abs(slide[1]-200)<.1,"did not slide along CAD face");
        near(35.7,slide[2]);
        double[] lifted=FIELD.edit(pose,balls,0,new double[]{1000,0,400});
        near(400,lifted[2]);
        balls[0][2]=400;
        near(-1000,FIELD.edit(pose,balls,0,new double[]{-1000,0,400})[0]);
        balls[0][0]=600;
        double[] down=FIELD.edit(pose,balls,0,new double[]{600,0,-500});
        check(down[2]>35.7 && down[2]<150,"bar failed to stop drop");
        balls[0][0]=1000;
        near(35.7,FIELD.edit(pose,balls,0,new double[]{1000,0,-500})[2]);
        near(EDGE-35.7,FIELD.edit(pose,balls,0,new double[]{5000,0,400})[0]);
        double[][] pair={{-1000,1100,40,40},{0,1100,40,40}};
        near(-80,FIELD.edit(pose,pair,0,new double[]{1000,1100,40})[0]);
        pair[0][0]=0; pair[0][2]=1400;
        near(120,FIELD.edit(pose,pair,0,new double[]{0,1100,40})[2]);
        pair[0][2]=70;
        check(FIELD.edit(pose,pair,-1,null)==null,"invalid pair accepted");
        check(FIELD.edit(pose,new double[][]{{0,0,80,36}},-1,null)==null,"robot overlap");
        check(!FIELD.validStart(new double[]{1540,0,Math.PI/4}) && FIELD.validStart(new double[]{1540,0,0}),
                "rotated footprint");
        check(!FIELD.validStart(new double[]{Double.NaN,0,0}),"NaN pose");
        System.out.println("PASS field editor swept sphere, bar slide, lift, drop, deck, fast ball contacts, rotated start");
    }

    public static void main(String[] args) throws Exception {
        pieces();
        walls();
        flowers();
        frames();
        rotation();
        stress();
    }
}
