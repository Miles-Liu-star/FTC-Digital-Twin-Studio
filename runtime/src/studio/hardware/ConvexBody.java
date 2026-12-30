package studio.hardware;

import java.util.*;

/** Clip one robot-local convex point set to field heights once, on model change.
 * A clipped convex polytope has only original vertices and plane/edge crossings.
 * Extra interior chords are harmless because we hull their projections. */
final class ConvexBody {
    private record Point(double x, double y) {}
    private static final Comparator<Point> ORDER =
            Comparator.comparingDouble(Point::x).thenComparingDouble(Point::y);
    private final double[] xyz;
    final double low, high;
    private int[] chords;

    ConvexBody(double[] xyz) {
        this.xyz = xyz;
        for (double value : xyz)
            if (!Double.isFinite(value) || Math.abs(value) > 1e7)
                throw new IllegalArgumentException("Invalid collider coordinate");
        double min = xyz[2], max = min;
        for (int i = 2; i < xyz.length; i += 3) {
            min = Math.min(min, xyz[i]);
            max = Math.max(max, xyz[i]);
        }
        low = min;
        high = max;
        if (high - low < 1e-9 || !hasVolume())
            throw new IllegalArgumentException("Flat or degenerate collider");
    }

    private boolean hasVolume() {
        int a = 3;
        while (a < xyz.length && xyz[a] == xyz[0] && xyz[a+1] == xyz[1] && xyz[a+2] == xyz[2]) a += 3;
        if (a == xyz.length) return false;
        double x = xyz[a]-xyz[0], y = xyz[a+1]-xyz[1], z = xyz[a+2]-xyz[2];
        for (int b = a+3; b < xyz.length; b += 3) {
            double dx = xyz[b]-xyz[0], dy = xyz[b+1]-xyz[1], dz = xyz[b+2]-xyz[2];
            double u = y*dz-z*dy, v = z*dx-x*dz, w = x*dy-y*dx;
            double length = Math.sqrt(u*u+v*v+w*w);
            if (length == 0) continue;
            for (int i = 3; i < xyz.length; i += 3) {
                double distance = u*(xyz[i]-xyz[0]) + v*(xyz[i+1]-xyz[1]) + w*(xyz[i+2]-xyz[2]);
                if (Math.abs(distance) > 1e-9*length) return true;
            }
            return false;
        }
        return false;
    }

    double[] footprint() { return slice(low, high); }

    double[] slice(double bottom, double top) {
        var points = new ArrayList<Point>();
        for (int i = 0; i < xyz.length; i += 3)
            if (xyz[i+2] >= bottom && xyz[i+2] <= top) points.add(new Point(xyz[i], xyz[i+1]));
        if (bottom > low) section(points, bottom);
        if (top < high) section(points, top);
        return hull(points);
    }

    private void section(List<Point> points, double z) {
        if (chords == null) chords = edges();
        for (int i = 0; i < chords.length; i += 2) {
            int a = chords[i], b = chords[i+1];
            if (xyz[a+2] < z && xyz[b+2] > z) {
                double f = (z-xyz[a+2])/(xyz[b+2]-xyz[a+2]);
                points.add(new Point(xyz[a]+f*(xyz[b]-xyz[a]), xyz[a+1]+f*(xyz[b+1]-xyz[a+1])));
            }
        }
    }

    private int[] edges() {
        int count = 0, n = xyz.length/3;
        int[] pairs = new int[n*(n-1)];
        for (int i = 0; i < xyz.length; i += 3) {
            for (int j = 0; j < xyz.length; j += 3) {
                if (xyz[i+2] >= xyz[j+2]) continue;
                if (n > 16 && interior(i,j)) continue;
                pairs[count++] = i;
                pairs[count++] = j;
            }
        }
        return Arrays.copyOf(pairs, count);
    }

    // Cull interior chords of dense polytopes. A hull edge must admit a
    // supporting plane through the chord. Project onto two perpendicular
    // vectors U,V normal to the chord. Test both signs of t*U + V >= 0
    // as intervals of t. Ignore near-zero U rather than discarding an edge.
    private boolean interior(int i, int j) {
        double dx = xyz[j]-xyz[i], dy = xyz[j+1]-xyz[i+1], dz = xyz[j+2]-xyz[i+2];
        double length = Math.sqrt(dx*dx + dy*dy + dz*dz);
        dx /= length; dy /= length; dz /= length;
        double ux = 0, uy = dz, uz = -dy;
        if (Math.abs(dx) > .8) { ux = -dz; uy = 0; uz = dx; }
        double vx = dy*uz-dz*uy, vy = dz*ux-dx*uz, vz = dx*uy-dy*ux;
        double lower = Double.NEGATIVE_INFINITY, upper = Double.POSITIVE_INFINITY;
        double oppositeLower = lower, oppositeUpper = upper;
        for (int k = 0; k < xyz.length; k += 3) {
            if (k == i || k == j) continue;
            double x = xyz[k]-xyz[i], y = xyz[k+1]-xyz[i+1], z = xyz[k+2]-xyz[i+2];
            double u = ux*x + uy*y + uz*z;
            if (Math.abs(u) < 1e-9) continue;
            double v = vx*x + vy*y + vz*z;
            if (u > 0) {
                lower = Math.max(lower, (-v-1e-9)/u);
                oppositeLower = Math.max(oppositeLower, (v-1e-9)/u);
            } else {
                upper = Math.min(upper, (-v-1e-9)/u);
                oppositeUpper = Math.min(oppositeUpper, (v-1e-9)/u);
            }
            if (lower > upper && oppositeLower > oppositeUpper) return true;
        }
        return false;
    }

    // Andrew's monotone chain, CCW to match the baked field faces.
    private static double[] hull(List<Point> points) {
        points.sort(ORDER);
        var chain = new Point[2*points.size()];
        int n = 0;
        for (int pass = 0; pass < 2; pass++) {
            int start = n;
            for (int i = 0; i < points.size(); i++) {
                var p = points.get(pass == 0 ? i : points.size()-1-i);
                while (n >= start+2) {
                    var a = chain[n-2];
                    var b = chain[n-1];
                    if ((b.x-a.x)*(p.y-a.y) > (b.y-a.y)*(p.x-a.x)) break;
                    n--;
                }
                chain[n++] = p;
            }
            n--;
        }
        if (n < 3) throw new IllegalArgumentException("Degenerate collision footprint");
        double[] xy = new double[2*n];
        for (int i = 0; i < n; i++) {
            xy[2*i] = chain[i].x;
            xy[2*i+1] = chain[i].y;
        }
        return xy;
    }
}
