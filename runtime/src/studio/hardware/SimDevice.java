package studio.hardware;

import com.qualcomm.robotcore.hardware.HardwareDevice;
import java.util.Map;

/** Shared by simple devices and virtual drivers that already extend SDK base classes. */
interface SimDevice extends HardwareDevice {
    Map<String, Object> snapshot();
    default void advance(double seconds) {}
    default String status() { return "READY"; }
    default String reason() { return ""; }
    default int unsupportedCount() { return 0; }
}
