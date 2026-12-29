package studio.hardware;

import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.robotcore.hardware.I2cAddr;
import com.qualcomm.robotcore.hardware.I2cDeviceSynchSimple;
import org.firstinspires.ftc.robotcore.external.navigation.AngleUnit;
import org.firstinspires.ftc.robotcore.external.navigation.DistanceUnit;
import org.firstinspires.ftc.robotcore.external.navigation.Pose2D;
import org.firstinspires.ftc.robotcore.external.navigation.Quaternion;
import java.lang.reflect.Proxy;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Set;

/** The SDK driver owns its read cache, units, status decoding and bad-read checks.
 * The virtual peripheral owns the physical pod geometry and the independent odometry estimate. */
final class VirtualPinpoint extends GoBildaPinpointDriver implements SimDevice {
    private final String name;
    private final double mountX, mountY;
    private final int polarityX, polarityY;
    private final Set<String> unsupported = new HashSet<>();
    private String fault = "", lastUnsupported = "";
    private boolean closed;
    // Same 4-bar pod as the project profile and Hardware 12.0.0 preset. The installation
    // is fixed. Writing a different driver calibration must not change the physical pods.
    static final double POD_TICKS_MM = 19.89436789f;
    private final double podTicksMm;
    private double ticksMm = POD_TICKS_MM, yawScalar = 1;
    private double offsetX, offsetY, countX, countY;
    private int directionX, directionY;
    private double x, y, heading, vx, vy, omega, calibrating;
    private int loopMicros;
    private boolean sampled;

    VirtualPinpoint(String name, double xOffsetMm, double yOffsetMm, boolean xReversed, boolean yReversed) {
        this(name, xOffsetMm, yOffsetMm, xReversed, yReversed, POD_TICKS_MM);
    }

    VirtualPinpoint(String name, double xOffsetMm, double yOffsetMm, boolean xReversed, boolean yReversed, double resolution) {
        this(new Bus(), name, xOffsetMm, yOffsetMm, xReversed, yReversed, resolution);
    }

    private VirtualPinpoint(Bus bus, String name, double xOffsetMm, double yOffsetMm,
                            boolean xReversed, boolean yReversed, double resolution) {
        super(bus.client(), false);
        bus.sensor = this;
        if (!Double.isFinite(resolution) || resolution <= 0)
            throw new IllegalArgumentException(name + ": invalid encoder resolution (ticks/mm)");
        ticksMm = podTicksMm = resolution;
        this.name = name;
        // The loaded calibration is the power-on calibration. TeamCode may override it.
        offsetX = mountX = xOffsetMm;
        offsetY = mountY = yOffsetMm;
        directionX = polarityX = xReversed ? -1 : 1;
        directionY = polarityY = yReversed ? -1 : 1;
    }

    @Override public String getDeviceName() { return name; }
    String connection;
    @Override public String getConnectionInfo() { return connection == null ? "virtual/" + name : connection; }

    // HardwareMap initializes I2C drivers lazily. No Android I2C warning manager or Lynx bus on desktop.
    @Override protected synchronized void initializeIfNecessary() {
        if (!isInitialized) initialize();
    }

    @Override public synchronized boolean initialize() {
        isInitialized = doInitialize();
        return isInitialized;
    }

    @Override protected synchronized boolean doInitialize() {
        if (closed) throw new IllegalStateException(name + " closed");
        if (!Double.isFinite(mountX) || !Double.isFinite(mountY)) throw invalid("invalid pod offsets");
        fault = "";
        return true;
    }

    @Override public synchronized void resetDeviceConfigurationForOpMode() { isInitialized = false; }
    @Override public synchronized void close() {
        closed = true;
        isInitialized = false;
        vx = vy = omega = 0;
    }

    private IllegalArgumentException invalid(String reason) {
        fault = name + ": " + reason;
        return new IllegalArgumentException(fault);
    }

    private synchronized UnsupportedOperationException unsupported(String api) {
        unsupported.add(api);
        lastUnsupported = name + ": unsupported Pinpoint V2 operation " + api;
        return new UnsupportedOperationException(lastUnsupported);
    }

    @Override public synchronized int unsupportedCount() { return unsupported.size(); }
    @Override public synchronized String status() {
        if (!fault.isEmpty()) return "ERROR";
        if (!isInitialized) return "REGISTERED";
        if (calibrating > 0) return "INITIALIZED";
        return switch (getDeviceStatus()) {
            case READY -> "READY";
            case NOT_READY, CALIBRATING -> "INITIALIZED";
            default -> "ERROR";
        };
    }

    @Override public synchronized String reason() {
        if (!fault.isEmpty()) return fault;
        if (closed) return "Closed";
        if (!isInitialized) return "Waiting for HardwareMap lookup";
        if (calibrating > 0) return "Calibrating Pinpoint IMU";
        return switch (getDeviceStatus()) {
            case READY -> lastUnsupported;
            case NOT_READY -> loopMicros == 0 ? "Waiting for first motion sample" : "Waiting for first update()";
            case CALIBRATING -> "Calibrating Pinpoint IMU";
            default -> getDeviceStatus().name();
        };
    }

    @Override public synchronized Map<String, Object> snapshot() {
        var data = new LinkedHashMap<String, Object>();
        data.put("type", "pinpoint");
        data.put("x", x);
        data.put("y", y);
        data.put("heading", Math.toDegrees(heading));
        data.put("vx", vx);
        data.put("vy", vy);
        data.put("headingVelocity", Math.toDegrees(omega));
        data.put("status", status());
        return data;
    }

    /** Body-frame travel is sampled through displaced, quantized pods (+X forward, +Y right).
     * The estimate has its own origin and orientation. No world pose is supplied here. */
    synchronized void integrate(double forwardMm, double rightMm, double turnRadians, double seconds) {
        if (closed || seconds == 0) return;
        if (!Double.isFinite(seconds) || seconds < 0 || !Double.isFinite(forwardMm)
                || !Double.isFinite(rightMm) || !Double.isFinite(turnRadians)) throw invalid("invalid motion sample");
        loopMicros = Math.max(1, (int) Math.round(seconds * 1e6));
        calibrating = Math.max(0, calibrating - seconds);
        long oldX = Math.round(countX), oldY = Math.round(countY);
        countX += (forwardMm - mountX * turnRadians) * polarityX * podTicksMm;
        // Physical transverse pod measures left travel, including the sweep at its
        // forward offset. Keep raw encoder polarity independent of driver calibration.
        countY += (-rightMm + mountY * turnRadians) * polarityY * podTicksMm;
        double turn = turnRadians * yawScalar;
        double f = (Math.round(countX) - oldX) * directionX / ticksMm + offsetX * turn;
        double right = offsetY * turn - (Math.round(countY) - oldY) * directionY / ticksMm;
        var delta = PlanarDrive.project(f, right, heading + turn / 2);
        x += delta.x();
        y += delta.y();
        heading += turn;
        vx = delta.x() / seconds;
        vy = delta.y() / seconds;
        omega = turn / seconds;
    }

    @Override public synchronized void update() {
        super.update();
        sampled = loopMicros != 0;
    }
    // The transport's NOT_READY sentinel is not a real measurement interval.
    @Override public synchronized int getLoopTime() { return sampled ? super.getLoopTime() : 0; }
    @Override public synchronized double getFrequency() { return sampled ? super.getFrequency() : 0; }
    @Override public synchronized void update(ReadData data) { super.update(data); }
    @Override public synchronized void setPosition(Pose2D position) { super.setPosition(position); }
    @Override public synchronized void setOffsets(double x, double y, DistanceUnit unit) {
        super.setOffsets(x, y, unit);
    }
    @Override public synchronized void setEncoderDirections(EncoderDirection x, EncoderDirection y) {
        super.setEncoderDirections(x, y);
    }

    // The modeled V2 protocol supports fixed bulk reads only.
    @Override public void setBulkReadScope(Register... registers) { throw unsupported("setBulkReadScope"); }
    @Override public synchronized void setErrorDetectionType(ErrorDetectionType type) {
        if (type == ErrorDetectionType.CRC) throw unsupported("CRC");
        super.setErrorDetectionType(type);
    }
    @Override public Quaternion getQuaternion() { throw unsupported("getQuaternion"); }
    @Override public double getPitch(AngleUnit unit) { throw unsupported("getPitch"); }
    @Override public double getRoll(AngleUnit unit) { throw unsupported("getRoll"); }

    // Register numbers and control bitmasks from Hardware 12 GoBildaPinpointDriver.
    private synchronized byte[] read(int register, int size) {
        initializeIfNecessary();
        if (register == 18 ? size != 40 : size != 4 && size != 5) throw unsupported("read size " + size);
        // readRegister() invokes checkCRC() even with LOCAL_TEST selected. A V2
        // peripheral has four-byte scalar registers, without the V3 CRC trailer.
        ByteBuffer b = ByteBuffer.allocate(register == 18 ? 40 : 4).order(ByteOrder.LITTLE_ENDIAN);
        if (register == 18) {
            // LOCAL_TEST rejects loopTime < 1 for position and <= 1 for velocity.
            // No sample yet: use its minimum packet interval with status NOT_READY.
            int state = calibrating > 0 ? 2 : loopMicros == 0 ? 0 : 1;
            b.putInt(state).putInt(loopMicros == 0 ? 2 : loopMicros);
            b.putInt((int) Math.round(countX)).putInt((int) Math.round(countY));
            b.putFloat((float) x).putFloat((float) y).putFloat((float) heading);
            b.putFloat((float) vx).putFloat((float) vy).putFloat((float) omega);
        } else switch (register) {
            case 1 -> b.putInt(1); // Device ID
            case 2 -> b.putInt(2); // Fixed bulk read protocol
            case 10 -> b.putFloat((float) heading);
            case 14 -> b.putFloat((float) ticksMm);
            case 15 -> b.putFloat((float) offsetX);
            case 16 -> b.putFloat((float) offsetY);
            case 17 -> b.putFloat((float) yawScalar);
            default -> throw unsupported("read register " + register);
        }
        return b.array();
    }

    private synchronized void write(int register, byte[] bytes) {
        initializeIfNecessary();
        if (bytes.length != 4) throw unsupported("write size " + bytes.length);
        ByteBuffer b = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN);
        if (register == 4) {
            switch (b.getInt()) {
                case 1 -> calibrating = 0.25;
                case 2 -> {
                    x = y = heading = vx = vy = omega = countX = countY = 0;
                    calibrating = 0.25;
                }
                case 4 -> directionY = -1;
                case 8 -> directionY = 1;
                case 16 -> directionX = -1;
                case 32 -> directionX = 1;
                default -> throw unsupported("control command");
            }
            return;
        }
        double value = b.getFloat();
        if (!Double.isFinite(value)) throw invalid("non-finite value for register " + register);
        switch (register) {
            case 8 -> x = value;
            case 9 -> y = value;
            case 10 -> heading = value;
            case 14 -> {
                if (value <= 0) throw invalid("encoder resolution must be positive");
                ticksMm = value;
            }
            case 15 -> offsetX = value;
            case 16 -> offsetY = value;
            case 17 -> yawScalar = value;
            default -> throw unsupported("write register " + register);
        }
    }

    /** Only the subset of I2cDeviceSynchSimple used by the FTC 12 driver. */
    private static final class Bus {
        private VirtualPinpoint sensor;
        private I2cAddr address;

        I2cDeviceSynchSimple client() {
            var type = I2cDeviceSynchSimple.class;
            return (I2cDeviceSynchSimple) Proxy.newProxyInstance(type.getClassLoader(), new Class<?>[]{type},
                    (proxy, method, args) -> switch (method.getName()) {
                        case "hashCode" -> System.identityHashCode(proxy);
                        case "equals" -> proxy == args[0];
                        case "toString", "getConnectionInfo" -> sensor.getConnectionInfo();
                        case "enableWriteCoalescing" -> {
                            if ((boolean) args[0]) throw sensor.unsupported(method.getName());
                            yield null;
                        }
                        case "setI2cAddress" -> {
                            I2cAddr next = (I2cAddr) args[0];
                            if (next.get7Bit() != 0x31) throw new IllegalArgumentException("Pinpoint address is fixed");
                            address = next;
                            yield null;
                        }
                        case "getI2cAddress" -> address;
                        case "read" -> {
                            if (args.length != 2) throw sensor.unsupported(method.toString());
                            yield sensor.read((int) args[0], (int) args[1]);
                        }
                        case "write" -> {
                            if (args.length != 2 || !(args[0] instanceof Integer))
                                throw sensor.unsupported(method.toString());
                            sensor.write((int) args[0], (byte[]) args[1]);
                            yield null;
                        }
                        default -> throw sensor.unsupported(method.toString());
                    });
        }
    }
}
