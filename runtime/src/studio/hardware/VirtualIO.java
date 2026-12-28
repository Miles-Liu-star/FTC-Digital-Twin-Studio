package studio.hardware;

import com.google.gson.JsonElement;
import com.qualcomm.hardware.rev.RevTouchSensor;
import com.qualcomm.robotcore.hardware.*;
import com.qualcomm.robotcore.util.SerialNumber;
import java.util.Map;
import java.util.Objects;

/** One physical signal per registered SDK device. Touch and LED are active low. */
@SuppressWarnings("deprecation")
final class VirtualIO extends VirtualDevice implements DigitalChannelController, AnalogInputController {
    private final SensorSpec spec;
    private final String connection;
    private final DigitalChannel.Mode initialMode;
    private volatile DigitalChannel.Mode mode;
    private volatile double value;
    private volatile Double override;
    private volatile boolean output;

    static SimDevice create(SensorSpec spec, Registry.Connection wire) {
        var signal = new VirtualIO(spec, wire);
        return switch (spec.kind()) {
            case "AnalogInput" -> new Analog(signal);
            case "TouchSensor" -> new Touch(signal);
            case "LED" -> new Lamp(signal);
            default -> new Channel(signal);
        };
    }

    private VirtualIO(SensorSpec spec, Registry.Connection wire) {
        super(spec.name());
        this.spec = spec;
        port = wire.port();
        connection = "virtual/" + wire.hub();
        boolean analog = spec.kind().equals("AnalogInput");
        boolean led = spec.kind().equals("LED");
        boolean touch = spec.kind().equals("TouchSensor");
        if (!("MANUAL".equals(spec.source()) || "SCENE".equals(spec.source())) ||
                led && !"MANUAL".equals(spec.source()))
            throw new IllegalArgumentException(spec.name() + ": invalid signal source");
        if (!("INPUT".equals(spec.mode()) || "OUTPUT".equals(spec.mode())) ||
                (analog || touch) && !"INPUT".equals(spec.mode()) || led && !"OUTPUT".equals(spec.mode()))
            throw new IllegalArgumentException(spec.name() + ": invalid signal mode");
        initialMode = DigitalChannel.Mode.valueOf(spec.mode());
        if (spec.initial() == null || !Double.isFinite(spec.initial()) ||
                (analog ? spec.initial() < 0 || spec.initial() > 3.3 : spec.initial() != 0 && spec.initial() != 1))
            throw new IllegalArgumentException(spec.name() + ": expected 0..3.3 V or binary signal");
        resetDeviceConfigurationForOpMode();
    }

    void sample(Scene.Hit hit) {
        Double manual = override;
        if (manual != null) value = manual;
        else if (spec.source().equals("MANUAL")) value = spec.initial();
        else value = spec.kind().equals("AnalogInput") ? 3.3 * hit.proximity() : hit.touching() ? 1 : 0;
    }

    void input(JsonElement v) {
        requireOpen();
        if (v.isJsonNull()) { override = null; return; }
        if (mode != DigitalChannel.Mode.INPUT) throw new IllegalArgumentException(spec.name() + ": output is driven by Java");
        if (spec.kind().equals("AnalogInput")) {
            if (v.isJsonPrimitive() && v.getAsJsonPrimitive().isNumber() && v.getAsDouble() >= 0 && v.getAsDouble() <= 3.3) {
                override = v.getAsDouble();
                return;
            }
        } else if (v.isJsonPrimitive() && v.getAsJsonPrimitive().isBoolean()) {
            override = v.getAsBoolean() ? 1. : 0.;
            return;
        }
        throw new IllegalArgumentException(spec.name() + ": expected 0..3.3 V or boolean");
    }

    @Override public String getConnectionInfo() { return connection; }
    @Override public SerialNumber getSerialNumber() { throw unsupported("physical serial"); }
    @Override public void resetDeviceConfigurationForOpMode() {
        requireOpen();
        mode = initialMode;
        value = spec.initial();
        override = null;
        output = spec.kind().equals("LED") ? value == 0 : value == 1;
    }
    @Override public DigitalChannel.Mode getDigitalChannelMode(int channel) { return mode; }
    @Override public void setDigitalChannelMode(int channel, DigitalChannelController.Mode m) {
        setDigitalChannelMode(channel, DigitalChannel.Mode.valueOf(m.name()));
    }
    @Override public synchronized void setDigitalChannelMode(int channel, DigitalChannel.Mode m) {
        requireOpen();
        if (m != mode) output = false;
        mode = Objects.requireNonNull(m);
    }
    @Override public boolean getDigitalChannelState(int channel) {
        return mode == DigitalChannel.Mode.OUTPUT ? output :
                spec.kind().equals("TouchSensor") ? value == 0 : value != 0;
    }
    @Override public synchronized void setDigitalChannelState(int channel, boolean high) {
        requireOpen();
        if (mode == DigitalChannel.Mode.OUTPUT) output = high;
    }
    @Override public double getAnalogInputVoltage(int channel) { return value; }
    @Override public double getMaxAnalogInputVoltage() { return 3.3; }
    @Override public synchronized void close() { super.close(); output = spec.kind().equals("LED"); }
    @Override public Map<String,Object> snapshot() {
        boolean high = getDigitalChannelState(port);
        return switch (spec.kind()) {
            case "AnalogInput" -> Map.of("type", "analog", "voltage", value, "source", spec.source());
            case "TouchSensor" -> Map.of("type", "touch", "pressed", !high, "source", spec.source());
            case "LED" -> Map.of("type", "led", "lit", !high, "high", high);
            default -> Map.of("type", "digital", "mode", mode.name(), "high", high, "source", spec.source());
        };
    }

    private interface Pin extends SensorSpec.Probe {
        VirtualIO pin();
        default SensorSpec spec() { return pin().spec; }
        default String status() { return pin().status(); }
        default String reason() { return pin().reason(); }
        default void sample(Scene.Hit hit) { pin().sample(hit); }
        default void input(JsonElement v) { pin().input(v); }
        default Map<String,Object> snapshot() { return pin().snapshot(); }
    }

    private static final class Channel extends DigitalChannelImpl implements Pin {
        private final VirtualIO io;
        Channel(VirtualIO io) { super(io, io.port); this.io = io; }
        public VirtualIO pin() { return io; }
        @Override public String getDeviceName() { return io.spec.name(); }
        @Override public void resetDeviceConfigurationForOpMode() { io.resetDeviceConfigurationForOpMode(); }
        @Override public void close() { io.close(); }
    }

    private static final class Touch extends RevTouchSensor implements Pin {
        private final VirtualIO io;
        Touch(VirtualIO io) { super(io, io.port); this.io = io; }
        public VirtualIO pin() { return io; }
        @Override public String getDeviceName() { return io.spec.name(); }
        @Override public void resetDeviceConfigurationForOpMode() { io.resetDeviceConfigurationForOpMode(); }
        @Override public void close() { io.close(); }
    }

    private static final class Lamp extends LED implements Pin {
        private final VirtualIO io;
        Lamp(VirtualIO io) { super(io, io.port); this.io = io; }
        public VirtualIO pin() { return io; }
        @Override public String getDeviceName() { return io.spec.name(); }
        @Override public void resetDeviceConfigurationForOpMode() { io.resetDeviceConfigurationForOpMode(); }
        @Override public void close() { io.close(); }
        @Override public boolean isLightOn() { return !io.getDigitalChannelState(io.port); }
    }

    private static final class Analog extends AnalogInput implements Pin {
        private final VirtualIO io;
        Analog(VirtualIO io) { super(io, io.port); this.io = io; }
        public VirtualIO pin() { return io; }
        @Override public String getDeviceName() { return io.spec.name(); }
        @Override public void resetDeviceConfigurationForOpMode() { io.resetDeviceConfigurationForOpMode(); }
        @Override public void close() { io.close(); }
    }
}
