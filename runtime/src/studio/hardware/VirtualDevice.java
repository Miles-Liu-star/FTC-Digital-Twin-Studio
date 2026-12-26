package studio.hardware;

import com.qualcomm.robotcore.hardware.HardwareDevice;

import java.util.Map;

abstract class VirtualDevice implements HardwareDevice {
    private final String name;

    VirtualDevice(String name) { this.name = name; }

    abstract Map<String, Object> snapshot();
    void advance(double seconds) {}

    @Override public Manufacturer getManufacturer() { return Manufacturer.Other; }
    @Override public String getDeviceName() { return name; }
    @Override public String getConnectionInfo() { return "virtual/" + name; }
    @Override public int getVersion() { return 1; }
    @Override public void close() {}

    UnsupportedOperationException unsupported(String operation) {
        return new UnsupportedOperationException(getConnectionInfo() + " does not simulate " + operation);
    }

    static double clip(double value, double min, double max) {
        if (!Double.isFinite(value)) throw new IllegalArgumentException("Non-finite hardware command");
        return Math.max(min, Math.min(max, value));
    }
}
