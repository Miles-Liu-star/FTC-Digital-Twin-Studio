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

    @Override public void setDirection(Direction direction) { this.direction = Objects.requireNonNull(direction); }
    @Override public Direction getDirection() { return direction; }

    @Override public void scaleRange(double low, double high) {
        low = clip(low, 0, 1);
        high = clip(high, 0, 1);
        if (low >= high) throw new IllegalArgumentException("Servo low limit must be less than high");
        min = low;
        max = high;
    }

    @Override public void setPosition(double position) {
        double value = clip(position, 0, 1);
        output = min + (max - min) * (direction == Direction.REVERSE ? 1 - value : value);
    }

    @Override public double getPosition() {
        if (Double.isNaN(output)) return Double.NaN;
        double value = (output - min) / (max - min);
        return clip(direction == Direction.REVERSE ? 1 - value : value, 0, 1);
    }

    @Override public void resetDeviceConfigurationForOpMode() {
        direction = Direction.FORWARD;
        scaleRange(0, 1);
    }

    @Override Map<String, Object> snapshot() {
        Map<String, Object> state = new LinkedHashMap<>();
        state.put("type", "servo");
        state.put("position", Double.isNaN(output) ? null : getPosition());
        state.put("output", Double.isNaN(output) ? null : output);
        state.put("direction", direction.name());
        return state;
    }

    @Override public ServoController getController() { throw unsupported("a servo controller"); }
    @Override public int getPortNumber() { throw unsupported("physical ports"); }
}
