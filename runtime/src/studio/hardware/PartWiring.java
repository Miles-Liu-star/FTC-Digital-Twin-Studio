package studio.hardware;

import com.qualcomm.robotcore.hardware.HardwareDevice;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** One link per part and registered actuator. Outputs use shaft degrees,
 * normalized servo position or signed continuous-servo power. */
public final class PartWiring {
    public record Spec(Binding[] bindings, WheelDrive.Spec drivetrain, String rig) {
        public Spec(Binding[] bindings, WheelDrive.Spec drivetrain) { this(bindings,drivetrain,null); }
    }
    public record Binding(String nodeId, String deviceId, String deviceType, int direction,
                          boolean enabled, String id, String hardwareName, int encoderDirection,
                          boolean wired, Double ticksPerRevolution) {}

    record Link(Binding binding, SimDevice device) {
        double output() {
            if (device instanceof VirtualMotor motor) {
                if (motor.physical()) return binding.direction * Math.toDegrees(motor.angle());
                Double resolution=binding.ticksPerRevolution;
                return binding.direction * motor.displacement() * (resolution==null ? 1 : 360/resolution);
            }
            if (device instanceof VirtualServo servo) return servo.output();
            return ((VirtualCRServo)device).output();
        }

        void release() {
            if (device instanceof VirtualMotor motor) motor.release();
        }
    }

    final WheelDrive drivetrain;
    private final List<Link> links = new ArrayList<>();
    private final List<String> warnings = new ArrayList<>();

    public static void validate(Spec spec) {
        if (spec!=null && (spec.bindings==null || spec.bindings.length>1024))
            throw new IllegalArgumentException("Invalid wiring list");
    }

    PartWiring(Spec spec, Registry registry) {
        validate(spec);
        var bindings=spec.bindings;
        var devices = new HashMap<String,Registry.Entry>();
        for (var entry : registry.entries()) devices.put(entry.id(), entry);
        var bindingUses = new HashMap<String,Integer>();
        var nameUses = new HashMap<String,Integer>();
        var partUses = new HashMap<String,Integer>();
        var deviceUses = new HashMap<String,Integer>();
        for (var b : bindings) {
            if (b == null || !b.enabled) continue;
            bindingUses.merge(b.id, 1, Integer::sum);
            nameUses.merge(b.hardwareName, 1, Integer::sum);
            partUses.merge(b.nodeId, 1, Integer::sum);
            deviceUses.merge(b.deviceId, 1, Integer::sum);
        }
        for (var b : bindings) {
            if (b == null) { warnings.add("Empty binding"); continue; }
            if (b.id == null || b.id.isBlank() || b.hardwareName == null || b.hardwareName.isBlank()) {
                warnings.add("Re-select device to confirm legacy binding (" + b.nodeId + ")");
                continue;
            }
            if (!b.enabled) continue;
            var entry = devices.get(b.deviceId);
            String error = null;
            if (b.nodeId==null || b.nodeId.isBlank()) error="Missing part ID";
            else if (entry == null) error = "Missing device";
            else if (b.wired && (!entry.persistentId() || entry.hub()==null || entry.port()==null)) error = "Missing configured port";
            else if (!entry.name().equals(b.hardwareName)) error = "HardwareMap name mismatch";
            else if (!entry.type().equals(b.deviceType) && !("DcMotor".equals(b.deviceType) && entry.implementation() instanceof VirtualMotor)) error = "Device type mismatch";
            else if (bindingUses.get(b.id) > 1 || nameUses.get(b.hardwareName) > 1 || partUses.get(b.nodeId) > 1 || deviceUses.get(b.deviceId) > 1) error = "Conflicting bindings";
            else if (!valid(b)) error = "Invalid actuator or calibration";
            if (error != null) {
                warnings.add(error + " (" + b.hardwareName + " → " + b.nodeId + ")");
                continue;
            }
            links.add(new Link(b,entry.implementation()));
        }
        var motors = new HashMap<String,Link>();
        for (var link : links) if (link.device instanceof VirtualMotor) motors.put(link.binding.id,link);
        drivetrain = new WheelDrive(spec.drivetrain,motors);
    }

    private static boolean valid(Binding b) {
        if (b.ticksPerRevolution!=null && (!(b.ticksPerRevolution>0) || !Double.isFinite(b.ticksPerRevolution)
                || !Double.isFinite(360/b.ticksPerRevolution))) return false;
        return Math.abs(b.encoderDirection)==1 && Math.abs(b.direction)==1 &&
                ("Servo".equals(b.deviceType) || "CRServo".equals(b.deviceType) ||
                 "DcMotor".equals(b.deviceType) || "DcMotorEx".equals(b.deviceType));
    }

    List<Link> resolved() { return List.copyOf(links); }

    void attach() {
        for (var link : links) {
            if (link.device instanceof VirtualMotor motor) {
                if (link.binding.wired) motor.wiring(link.binding.ticksPerRevolution);
                motor.attach(link.binding.encoderDirection);
            }
        }
    }

    void detach() {
        for (var link : links) link.release();
    }

    void removed(HardwareDevice device) {
        links.removeIf(link -> {
            if (link.device != device) return false;
            link.release();
            drivetrain.removed(link);
            warnings.add("Device removed (" + link.binding.deviceId + ")");
            return true;
        });
    }

    Map<String,String> targets() {
        var result = new LinkedHashMap<String,String>();
        for (var link : links) result.put(link.binding.hardwareName, link.binding.nodeId);
        return result;
    }

    void report(Map<String,Object> frame) {
        var outputs=new LinkedHashMap<String,Double>();
        for (var link:links) {
            double value=link.output();
            if (Double.isFinite(value)) outputs.put(link.binding.nodeId,value);
        }
        frame.put("outputs",outputs);
        frame.put("wiringWarnings",List.copyOf(warnings));
    }
}
