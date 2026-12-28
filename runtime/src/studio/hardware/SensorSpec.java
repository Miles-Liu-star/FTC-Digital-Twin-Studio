package studio.hardware;

import java.util.Map;
import java.util.Set;
import com.google.gson.JsonElement;

record SensorSpec(String name, String kind, String mode, String source, Double initial,
                  Double forwardMm, Double leftMm, Double bearingDeg) {
    static final Map<String,Integer> ADDRESSES = Map.of("IMU", 0x28, "GoBildaPinpointDriver", 0x31,
            "RevColorSensorV3", 0x52, "LynxColorSensor", 0x39, "Rev2mDistanceSensor", 0x29, "HuskyLens", 0x32, "AdafruitColorSensor", 0x29);

    SimDevice create(Registry.Connection wire) {
        if (name == null || kind == null || wire == null || wire.port() == null || wire.hub() == null)
            throw new IllegalArgumentException(name + ": missing sensor type, Hub or port");
        if (forwardMm == null || leftMm == null || bearingDeg == null ||
                !Double.isFinite(forwardMm + leftMm + bearingDeg))
            throw new IllegalArgumentException(name + ": invalid probe mount");
        if (Set.of("DigitalChannel", "TouchSensor", "LED", "AnalogInput").contains(kind))
            return VirtualIO.create(this, wire);
        return OpticalSensor.create(this, wire);
    }

    interface Probe extends SimDevice {
        SensorSpec spec();
        void sample(Scene.Hit hit);
        default void input(JsonElement value) {
            throw new IllegalArgumentException(spec().name + ": not a manual input");
        }
    }
}
