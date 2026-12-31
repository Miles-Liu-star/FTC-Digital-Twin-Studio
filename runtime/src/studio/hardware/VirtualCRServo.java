package studio.hardware;

import com.qualcomm.robotcore.hardware.CRServo;
import com.qualcomm.robotcore.hardware.ServoController;

import java.util.Map;
import java.util.Objects;

/** Signed servo command, without an assumed speed or shaft-position model. */
final class VirtualCRServo extends VirtualDevice implements CRServo {
    private Direction direction = Direction.FORWARD;
    private double output;

    VirtualCRServo(String name) { super(name); }

    @Override public synchronized void setDirection(Direction direction) {
        requireOpen();
        this.direction = Objects.requireNonNull(direction);
    }
    @Override public synchronized Direction getDirection() { return direction; }

    @Override public synchronized void setPower(double power) {
        requireOpen();
        output = clip(direction == Direction.REVERSE ? -power : power, -1, 1);
    }
    @Override public synchronized double getPower() { return direction == Direction.REVERSE ? -output : output; }

    synchronized double output() { return output; }

    @Override public synchronized void resetDeviceConfigurationForOpMode() {
        requireOpen();
        direction = Direction.FORWARD;
        output = 0;
    }

    @Override public synchronized void close() {
        super.close();
        output = 0;
    }

    @Override public synchronized Map<String, Object> snapshot() {
        return Map.of("type", "crservo", "power", getPower(), "direction", direction.name(), "output", output);
    }

    @Override public ServoController getController() { throw unsupported("a servo controller"); }
    @Override public int getPortNumber() { return portNumber(); }
}
