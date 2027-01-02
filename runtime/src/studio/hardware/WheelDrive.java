package studio.hardware;

import java.util.HashSet;
import java.util.Map;

/** Mecanum in FL, BL, FR, BR order or differential in left, right order. Wheel travel is measured
 * directly from motor shafts in the robot frame. */
public final class WheelDrive {
    public record Wheel(String nodeId, String bindingId, double radiusMm, double xMm, double yMm) {}
    public record Spec(String chassisId, Wheel[] wheels, boolean enabled, String kind) {
        public Spec(String chassisId, Wheel[] wheels, boolean enabled) {
            this(chassisId, wheels, enabled, "Mecanum");
        }
    }
    private static final int[] LATERAL = {-1,1,1,-1};
    private final double[] previous=new double[4], scale=new double[4], residual=new double[4];
    private final PartWiring.Link[] motors=new PartWiring.Link[4];
    private boolean differential;
    private double axleX, axleY, track;
    private double mean, lateralMean, norm;
    private String status="INCOMPLETE";

    WheelDrive(Spec spec, Map<String,PartWiring.Link> links) {
        if (spec==null) { status="UNCONFIGURED"; return; }
        differential="Differential".equals(spec.kind);
        // The original explicit four-slot wire format predates the kind field.
        if (!differential && spec.kind!=null && !"Mecanum".equals(spec.kind)) return;
        if (spec.wheels==null || spec.wheels.length!=(differential ? 2 : 4)) return;
        if (spec.chassisId==null || spec.chassisId.isBlank()) return;
        var used=new HashSet<String>();
        var x=new double[4];
        var y=new double[4];
        for (int i=0;i<spec.wheels.length;i++) {
            var wheel=spec.wheels[i];
            if (wheel==null || !(wheel.radiusMm>0 && wheel.radiusMm<=10000) || !used.add(wheel.nodeId)) return;
            var motor=links.get(wheel.bindingId);
            if (motor==null || !motor.binding().nodeId().equals(wheel.nodeId) ||
                    !Double.isFinite(wheel.xMm) || !Double.isFinite(wheel.yMm)) return;
            motors[i]=motor;
            scale[i]=Math.toRadians(wheel.radiusMm);
            x[i]=wheel.xMm;
            y[i]=wheel.yMm;
            if (differential) continue;
            residual[i]=LATERAL[i]*x[i]-y[i];
            mean+=residual[i]/4;
            lateralMean+=LATERAL[i]*residual[i]/4;
        }
        if (differential) {
            track=y[0]-y[1];
            if (track<=1e-6 || Math.abs(x[0]-x[1])>1e-6) return;
            axleX=x[0];
            axleY=(y[0]+y[1])/2;
            status=spec.enabled ? "READY" : "DISABLED";
            return;
        }
        if (!(x[0]>x[1] && x[2]>x[3] && y[0]>y[2] && y[1]>y[3])) return;
        // Least squares for distance[i] = forward + s[i]*left + (s[i]*x[i]-y[i])*turn.
        // Remove the two orthogonal translation columns from the turn column.
        for (int i=0;i<4;i++) {
            residual[i]-=mean+LATERAL[i]*lateralMean;
            norm+=residual[i]*residual[i];
        }
        if (norm>1e-6) status=spec.enabled ? "READY" : "DISABLED";
    }

    PartWiring.Link[] mounts() { return motors.clone(); }
    String status() { return status; }
    void removed(PartWiring.Link link) {
        for (var motor:motors) if (motor==link) status="INCOMPLETE";
    }

    private double travel(int slot) {
        double angle=motors[slot].output();
        double distance=(angle-previous[slot])*scale[slot];
        previous[slot]=angle;
        return distance;
    }

    PlanarDrive.Motion advance(PlanarDrive drive) {
        if (!"READY".equals(status)) return drive.stationary();
        if (differential) {
            double l=travel(0), r=travel(1);
            double turn=(r-l)/track;
            // No lateral slip at the axle. Express motion at the model origin.
            return drive.integrate((l+r)/2+axleY*turn,-axleX*turn,turn);
        }
        double longitudinal=0, lateral=0, moment=0;
        for (int i=0;i<4;i++) {
            double distance=travel(i);
            longitudinal+=distance;
            lateral+=LATERAL[i]*distance;
            moment+=residual[i]*distance;
        }
        double turn=moment/norm;
        return drive.integrate(longitudinal/4-mean*turn,lateral/4-lateralMean*turn,turn);
    }
}
