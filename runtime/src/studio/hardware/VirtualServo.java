package studio.hardware;

import com.qualcomm.robotcore.hardware.Servo;
import com.qualcomm.robotcore.hardware.ServoController;

import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Objects;

/** Commanded position only. NaN means that no PWM position has been requested yet. */
final class VirtualServo extends VirtualDevice implements Servo {
    private Direction direction = Direction.FORWARD;
    private double min;
    private double max = 1;
    private double output = Double.NaN;

    VirtualServo(String name) { super(name); }

    @Override public synchronized void setDirection(Direction direction) { requireOpen(); this.direction = Objects.requireNonNull(direction); }
    @Override public synchronized Direction getDirection() { return direction; }

    @Override public synchronized void scaleRange(double low, double high) {
        requireOpen();
        low = clip(low, 0, 1);
        high = clip(high, 0, 1);
        if (low >= high) throw new IllegalArgumentException("Servo low limit must be less than high");
        min = low;
        max = high;
    }

    @Override public synchronized void setPosition(double position) {
        requireOpen();
        double value = clip(position, 0, 1);
        output = min + (max - min) * (direction == Direction.REVERSE ? 1 - value : value);
    }

    @Override public synchronized double getPosition() {
        if (Double.isNaN(output)) return Double.NaN;
        double value = (output - min) / (max - min);
        return clip(direction == Direction.REVERSE ? 1 - value : value, 0, 1);
    }

    // Physical PWM command after SDK scaleRange and direction. Unwritten is NaN.
    synchronized double output() { return output; }

    @Override public synchronized void resetDeviceConfigurationForOpMode() {
        requireOpen();
        direction = Direction.FORWARD;
        scaleRange(0, 1);
    }

    @Override public synchronized Map<String, Object> snapshot() {
        Map<String, Object> state = new LinkedHashMap<>();
        state.put("type", "servo");
        state.put("position", Double.isNaN(output) ? null : getPosition());
        state.put("output", Double.isNaN(output) ? null : output);
        state.put("direction", direction.name());
        return state;
    }

    @Override public synchronized ServoController getController() { throw unsupported("a servo controller"); }
    @Override public synchronized int getPortNumber() { return portNumber(); }
}
