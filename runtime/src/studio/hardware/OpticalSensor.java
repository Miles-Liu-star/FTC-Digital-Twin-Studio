package studio.hardware;

import com.qualcomm.hardware.adafruit.AdafruitI2cColorSensor;
import com.qualcomm.hardware.lynx.LynxI2cColorRangeSensor;
import com.qualcomm.hardware.rev.Rev2mDistanceSensor;
import com.qualcomm.hardware.rev.RevColorSensorV3;
import com.qualcomm.robotcore.hardware.*;
import org.firstinspires.ftc.robotcore.external.navigation.DistanceUnit;
import java.lang.reflect.Proxy;
import java.util.LinkedHashMap;
import java.util.Map;

/** API-level optics. No fabricated register replies or Android arming callbacks. */
final class OpticalSensor {
    private final SensorSpec spec;
    private final Registry.Connection wire;
    private final int range;
    private volatile Scene.Hit hit = new Scene.Hit(Double.POSITIVE_INFINITY, 0);
    private volatile boolean closed;

    static SimDevice create(SensorSpec spec, Registry.Connection wire) {
        return switch (spec.kind()) {
            case "AdafruitColorSensor" -> new Adafruit(new OpticalSensor(spec, wire, 100));
            case "RevColorSensorV3" -> new V3(new OpticalSensor(spec, wire, 150));
            case "LynxColorSensor" -> new ColorRange(new OpticalSensor(spec, wire, 100));
            case "Rev2mDistanceSensor" -> new Laser(new OpticalSensor(spec, wire, 2000));
            default -> throw new IllegalArgumentException(spec.name() + ": unsupported sensor or missing driver " + spec.kind());
        };
    }

    private OpticalSensor(SensorSpec spec, Registry.Connection wire, int range) {
        this.spec = spec;
        this.wire = wire;
        this.range = range;
    }

    private I2cDeviceSynch client() {
        var addr = I2cAddr.create7bit(SensorSpec.ADDRESSES.get(spec.kind()));
        var type = I2cDeviceSynch.class;
        return (I2cDeviceSynch) Proxy.newProxyInstance(type.getClassLoader(), new Class<?>[]{type},
            (proxy, method, args) -> switch (method.getName()) {
                case "hashCode" -> System.identityHashCode(proxy);
                case "equals" -> proxy == args[0];
                case "toString", "getConnectionInfo" -> "virtual/" + wire.hub() + "/I2C " + wire.bus() + "/" + addr.get7Bit();
                case "getI2cAddress" -> addr;
                case "setI2cAddress" -> {
                    if (((I2cAddr) args[0]).get7Bit() != addr.get7Bit())
                        throw new IllegalArgumentException(spec.name() + ": fixed I2C address");
                    yield null;
                }
                case "setLogging", "setLoggingTag", "enableWriteCoalescing", "engage", "resetDeviceConfigurationForOpMode" -> null;
                default -> throw new UnsupportedOperationException(spec.name() + ": no raw I2C " + method.getName());
            });
    }

    private double distance(DistanceUnit unit) {
        double mm = hit.mm();
        return mm > range || range == 2000 && mm < 30 ? DistanceSensor.distanceOutOfRange : unit.fromMm(mm);
    }

    private int channel(int shift) {
        var sample = hit;
        if (sample.mm() > range) return 0;
        return (int)Math.round(((sample.rgb() >> shift) & 255) / (1 + Math.pow(sample.mm() / 80, 2)));
    }

    private int alpha() { return (channel(16) + channel(8) + channel(0)) / 3; }

    private NormalizedRGBA colors(float gain) {
        var rgba = new NormalizedRGBA() {
            @Override public int toColor() {
                return Math.round(255*alpha)<<24 | Math.round(255*red)<<16 | Math.round(255*green)<<8 | Math.round(255*blue);
            }
        };
        rgba.red = Math.min(1, channel(16)*gain/255);
        rgba.green = Math.min(1, channel(8)*gain/255);
        rgba.blue = Math.min(1, channel(0)*gain/255);
        rgba.alpha = Math.min(1, alpha()*gain/255);
        return rgba;
    }

    private Map<String,Object> snapshot() {
        var state = new LinkedHashMap<String,Object>();
        double mm = distance(DistanceUnit.MM);
        state.put("type", range == 2000 ? "distance" : "color");
        state.put("hasRange", !spec.kind().equals("AdafruitColorSensor"));
        if (!spec.kind().equals("AdafruitColorSensor"))
            state.put("distanceMm", mm == DistanceSensor.distanceOutOfRange ? null : mm);
        if (range != 2000) {
            int r = channel(16), g = channel(8), b = channel(0);
            state.put("red", r);
            state.put("green", g);
            state.put("blue", b);
            state.put("alpha", alpha());
            // REV ColorSensor exposes no colorNumber API. Studio classifies the dominant channel.
            state.put("colorNumber", r > g && r > b ? 1 : g > r && g > b ? 2 : b > r && b > g ? 3 : 0);
        }
        return state;
    }

    private static final class V3 extends RevColorSensorV3 implements SensorSpec.Probe {
        private final OpticalSensor eye;
        V3(OpticalSensor eye) { super(eye.client(), false); this.eye = eye; }
        public SensorSpec spec() { return eye.spec; }
        public void sample(Scene.Hit hit) { eye.hit = hit; }
        public Map<String,Object> snapshot() { return eye.snapshot(); }
        @Override public String getDeviceName() { return eye.spec.name(); }
        @Override protected synchronized void initializeIfNecessary() { if (!isInitialized) initialize(); }
        @Override public synchronized boolean initialize() {
            if (eye.closed) throw new IllegalStateException(getDeviceName() + " closed");
            return isInitialized = true;
        }
        @Override public synchronized void close() { eye.closed = true; isInitialized = false; }
        @Override public double getDistance(DistanceUnit unit) { return eye.distance(unit); }
        @Override public boolean initialize(Parameters p) {
            if (p != parameters) throw new UnsupportedOperationException("Custom optical registers");
            return initialize();
        }
        @Override public String status() { return eye.closed ? "REGISTERED" : "READY"; }
        @Override public int red() { return eye.channel(16); }
        @Override public int green() { return eye.channel(8); }
        @Override public int blue() { return eye.channel(0); }
        @Override public int alpha() { return eye.alpha(); }
        @Override public int argb() { return getNormalizedColors().toColor(); }
        @Override public NormalizedRGBA getNormalizedColors() { return eye.colors(getGain()); }
        @Override public int rawOptical() {
            return (int)Math.round(getRawLightDetectedMax() * Math.max(0, 1 - eye.hit.mm()/eye.range));
        }
    }

    private static final class ColorRange extends LynxI2cColorRangeSensor implements SensorSpec.Probe {
        private final OpticalSensor eye;
        ColorRange(OpticalSensor eye) { super(eye.client(), false); this.eye = eye; }
        public SensorSpec spec() { return eye.spec; }
        public void sample(Scene.Hit hit) { eye.hit = hit; }
        public Map<String,Object> snapshot() { return eye.snapshot(); }
        @Override public String getDeviceName() { return eye.spec.name(); }
        @Override protected synchronized void initializeIfNecessary() { if (!isInitialized) initialize(); }
        @Override public synchronized boolean initialize() {
            if (eye.closed) throw new IllegalStateException(getDeviceName() + " closed");
            return isInitialized = true;
        }
        @Override public synchronized void close() { eye.closed = true; isInitialized = false; }
        @Override public double getDistance(DistanceUnit unit) { return eye.distance(unit); }
        @Override public boolean initialize(Parameters p) {
            if (p != parameters) throw new UnsupportedOperationException("Custom optical registers");
            return initialize();
        }
        @Override public String status() { return eye.closed ? "REGISTERED" : "READY"; }
        @Override public int red() { return eye.channel(16); }
        @Override public int green() { return eye.channel(8); }
        @Override public int blue() { return eye.channel(0); }
        @Override public int alpha() { return eye.alpha(); }
        @Override public int argb() { return getNormalizedColors().toColor(); }
        @Override public NormalizedRGBA getNormalizedColors() { return eye.colors(getGain()); }
        @Override public int rawOptical() {
            return (int)Math.round(getRawLightDetectedMax() * Math.max(0, 1 - eye.hit.mm()/eye.range));
        }
    }

    private static final class Adafruit extends AdafruitI2cColorSensor implements SensorSpec.Probe {
        private final OpticalSensor eye;
        Adafruit(OpticalSensor eye) { super(eye.client(), false); this.eye = eye; }
        @Override public String status() { return eye.closed ? "REGISTERED" : "READY"; }
        public SensorSpec spec() { return eye.spec; }
        public void sample(Scene.Hit hit) { eye.hit = hit; }
        public Map<String,Object> snapshot() { return eye.snapshot(); }
        @Override public String getDeviceName() { return eye.spec.name(); }
        @Override protected synchronized void initializeIfNecessary() { if (!isInitialized) initialize(); }
        @Override public synchronized boolean initialize() {
            if (eye.closed) throw new IllegalStateException(getDeviceName() + " closed");
            return isInitialized = true;
        }
        @Override public synchronized void close() { eye.closed = true; isInitialized = false; }
        @Override public boolean initialize(Parameters p) {
            if (p != parameters) throw new UnsupportedOperationException("Custom optical registers");
            return initialize();
        }
        @Override public int red() { return eye.channel(16); }
        @Override public int green() { return eye.channel(8); }
        @Override public int blue() { return eye.channel(0); }
        @Override public int alpha() { return eye.alpha(); }
        @Override public int argb() { return getNormalizedColors().toColor(); }
        @Override public NormalizedRGBA getNormalizedColors() { return eye.colors(getGain()); }
    }

    private static final class Laser extends Rev2mDistanceSensor implements SensorSpec.Probe {
        private final OpticalSensor eye;
        Laser(OpticalSensor eye) { super(eye.client(), false); this.eye = eye; }
        public SensorSpec spec() { return eye.spec; }
        public void sample(Scene.Hit hit) { eye.hit = hit; }
        public Map<String,Object> snapshot() { return eye.snapshot(); }
        @Override public String getDeviceName() { return eye.spec.name(); }
        @Override protected synchronized void initializeIfNecessary() { if (!isInitialized) initialize(); }
        @Override public synchronized boolean initialize() {
            if (eye.closed) throw new IllegalStateException(getDeviceName() + " closed");
            return isInitialized = true;
        }
        @Override public synchronized void close() { eye.closed = true; isInitialized = false; }
        @Override public double getDistance(DistanceUnit unit) { return eye.distance(unit); }
        @Override public String status() { return eye.closed ? "REGISTERED" : "READY"; }
    }
}
