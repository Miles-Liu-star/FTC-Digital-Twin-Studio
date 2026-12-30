package studio.hardware;

import java.util.List;
import studio.hardware.FieldCollision.Solid;

/** Sphere query for FieldCollision, in mm. No integration or live pose changes. */
final class PieceSweep {
    private record V(double x,double y,double z) {
        V(double[] a) { this(a[0],a[1],a[2]); }
        V plus(V d,double t) { return new V(x+d.x*t,y+d.y*t,z+d.z*t); }
        V minus(V p) { return plus(p,-1); }
        double dot(V p) { return x*p.x+y*p.y+z*p.z; }
        double norm() { return Math.sqrt(dot(this)); }
    }
    static final class Prism {
        final Solid solid;
        final double left,right,bottom,top;
        Prism(Solid solid) {
            this.solid=solid;
            double[] xy=solid.xy();
            double l=xy[0], r=l, b=xy[1], t=b;
            for (int i=2;i<xy.length;i+=2) {
                l=Math.min(l,xy[i]); r=Math.max(r,xy[i]);
                b=Math.min(b,xy[i+1]); t=Math.max(t,xy[i+1]);
            }
            left=l; right=r; bottom=b; top=t;
        }

        boolean near(V p,V q,double r) {
            return Math.max(p.z,q.z)+r>=solid.low() && Math.min(p.z,q.z)-r<=solid.high()
                && Math.max(p.x,q.x)+r>=left && Math.min(p.x,q.x)-r<=right
                && Math.max(p.y,q.y)+r>=bottom && Math.min(p.y,q.y)-r<=top;
        }

        // Vector from the nearest point of a CCW convex prism to the center.
        V separation(V p) {
            double dz=p.z-clamp(p.z,solid.low(),solid.high());
            double best=Double.POSITIVE_INFINITY, x=0, y=0;
            boolean inside=true;
            double[] a=solid.xy();
            for (int i=0;i<a.length;i+=2) {
                int j=(i+2)%a.length;
                double u=a[j]-a[i], v=a[j+1]-a[i+1], dx=p.x-a[i], dy=p.y-a[i+1];
                if (u*dy-v*dx<0) inside=false;
                double t=clamp((dx*u+dy*v)/(u*u+v*v),0,1);
                dx-=t*u; dy-=t*v;
                double d=dx*dx+dy*dy;
                if (d<best) { best=d; x=dx; y=dy; }
            }
            return inside ? new V(0,0,dz) : new V(x,y,dz);
        }
    }

    private final double[][] deck,balls;
    private final List<Prism> field,robot;
    private final double c,s,x,y;
    PieceSweep(double[][] deck,List<Prism> field,List<Prism> robot,double[] pose,double[][] balls) {
        this.deck=deck; this.field=field; this.robot=robot; this.balls=balls;
        x=pose[0]; y=pose[1]; c=Math.cos(pose[2]); s=Math.sin(pose[2]);
    }
    private V local(V a) { return new V(c*(a.x-x)+s*(a.y-y),c*(a.y-y)-s*(a.x-x),a.z); }
    private static double clamp(double a,double lo,double hi) { return Math.max(lo,Math.min(hi,a)); }
    // Rows are [x,y,z,r] or [x,y,z,r,sourceX,sourceY,sourceZ,railX,railTop].
    // The last five values come from the verified assembly, never the user file.
    private V source(int i) {
        var b=balls[i];
        return b.length==9 ? new V(b[4],b[5],b[6]) : null;
    }

    private static final double EPS=1e-6;

    // The floor bounds constrain the robot. BIOBUZZ also has two staging
    // locations beyond the X rails. Only pieces authored outside can use
    // their own side, and they must clear the rail to move onto the deck.
    private V limit(int index,V from,V goal,double r) {
        V home=source(index);
        double l=deck[0][0]+r, h=deck[1][0]-r, b=deck[0][1]+r, t=deck[1][1]-r;
        double floor=deck[1][2]+r;
        if (home!=null) {
            if (home.x<deck[0][0] || home.x>deck[1][0]) {
                double sign=Math.signum(home.x);
                double inside=sign>0 ? h : -l;
                double outside=Math.min(Math.abs(home.x), Math.abs(balls[index][7])+r);
                double over=balls[index][8]+r;
                double end=Math.abs(home.x);
                double low=sign>0 ? l : -h;
                if (from.z<over) {
                    if (sign*from.x>=outside) low=outside;
                    else end=inside;
                }
                double u=clamp(sign*goal.x,low,end);
                if (u>=outside) floor=deck[0][2]+r;
                else if (u>inside) floor=over;
                return new V(sign*u,clamp(goal.y,b,t),Math.max(floor,goal.z));
            }
            // The enclosing sphere is slightly larger than the CAD surface.
            // Permit existing edge contact only while moving away from it.
            l=Math.min(l,Math.max(home.x,from.x)); h=Math.max(h,Math.min(home.x,from.x));
            b=Math.min(b,Math.max(home.y,from.y)); t=Math.max(t,Math.min(home.y,from.y));
            floor=Math.min(floor,Math.max(home.z,from.z));
        }
        return new V(clamp(goal.x,l,h),clamp(goal.y,b,t),Math.max(floor,goal.z));
    }

    private boolean legal(int index,V p,double r) {
        if (p.minus(limit(index,p,p,r)).norm()>EPS) return false;
        var l=local(p);
        for (var a:robot) if (a.near(l,l,r) && a.separation(l).norm()<r-EPS) return false;
        // Some closed convex proxies span a flower's hollow interior. Trust
        // only the authored seat. New positions still have to clear the solids.
        var home=source(index);
        if (!p.equals(home))
            for (var a:field) if (a.near(p,p,r) && a.separation(p).norm()<r-EPS) return false;
        for (int i=0;i<balls.length;i++) {
            if (i==index) continue;
            double d=p.minus(new V(balls[i])).norm();
            if (d>=r+balls[i][3]-EPS) continue;
            // Adjacent CAD balls touch more closely than their conservative
            // envelopes. Existing contact can separate, never deepen.
            var other=source(i);
            if (home==null || other==null || d<home.minus(other).norm()-EPS) return false;
        }
        return true;
    }

    private record Hit(double time,V normal) {}

    // Advance to the supporting plane of the radius-expanded convex set.
    // A step cannot cross the set. Recompute at rounded edges and corners.
    private static Hit cast(Hit first,V p,V q,double r,Prism prism,V center) {
        if (prism!=null && !prism.near(p,q,r)) return first;
        V d=q.minus(p);
        double t=0;
        for (int i=0;i<48 && t<first.time;i++) {
            V a=p.plus(d,t);
            V n=prism==null ? a.minus(center) : prism.separation(a);
            double closing=-n.dot(d);
            if (closing<=1e-10) return first;
            double len=n.norm();
            if (len-r<=EPS || i==47) return new Hit(t,n);
            t+=(len-r)*len/closing;
        }
        return first;
    }

    private Hit sweep(int index,V p,V q,double r) {
        Hit h=new Hit(1,null);
        V a=local(p), b=local(q);
        for (var part:robot) h=cast(h,a,b,r,part,null);
        if (h.normal!=null) {
            V n=h.normal;
            h=new Hit(h.time,new V(c*n.x-s*n.y,s*n.x+c*n.y,n.z));
        }
        for (var part:field) h=cast(h,p,q,r,part,null);
        for (int i=0;i<balls.length;i++)
            if (i!=index) h=cast(h,p,q,r+balls[i][3],null,new V(balls[i]));
        return h;
    }

    /** -1 validates the entire layout, otherwise sweep one XY or Z gesture. */
    double[] query(int index,double[] target) {
        if (balls==null || balls.length>256 || index < -1 || index>=balls.length) return null;
        for (var b:balls) {
            if (b==null || (b.length!=4 && b.length!=9) || !(b[3]>0 && b[3]<500)) return null;
            for (double v:b) if (!Double.isFinite(v)) return null;
        }
        if (index==-1) {
            for (int i=0;i<balls.length;i++)
                if (!legal(i,new V(balls[i]),balls[i][3])) return null;
            return new double[0];
        }
        if (target==null || target.length!=3 || !Double.isFinite(target[0]+target[1]+target[2])) return null;
        double r=balls[index][3];
        V p=new V(balls[index]), q=limit(index,p,new V(target),r);
        if (!legal(index,p,r)) return null;
        boolean vertical=p.z!=q.z;
        if (vertical && (p.x!=q.x || p.y!=q.y)) return null;
        for (int step=0;step<8 && p.minus(q).norm()>EPS;step++) {
            Hit h=sweep(index,p,q,r);
            V next=p.plus(q.minus(p),h.time);
            if (!legal(index,next,r)) break;
            p=next;
            if (h.normal==null || vertical) break;
            V n=new V(h.normal.x,h.normal.y,0);
            if (n.dot(n)<1e-12) break;
            q=limit(index,p,q.plus(n,-q.minus(p).dot(n)/n.dot(n)),r);
        }
        return new double[]{p.x,p.y,p.z};
    }
}
