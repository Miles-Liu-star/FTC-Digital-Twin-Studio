package studio.hardware;

import com.qualcomm.robotcore.hardware.DcMotorController;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.PIDCoefficients;
import com.qualcomm.robotcore.hardware.PIDFCoefficients;
import com.qualcomm.robotcore.hardware.configuration.typecontainers.MotorConfigurationType;
import org.firstinspires.ftc.robotcore.external.navigation.AngleUnit;
import org.firstinspires.ftc.robotcore.external.navigation.CurrentUnit;

import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Objects;

/** Shaft coordinates are independent of SDK direction. Apply direction at the API boundary. */
@SuppressWarnings("deprecation")
final class VirtualMotor extends VirtualDevice implements DcMotorEx {
    private final VirtualHardware.Bench bench;
    private final Double profileTicks;
    private Double ticksPerRevolution;
    private boolean directionSet, wired;
    private final Direction initialDirection;
    private Direction direction;
    private RunMode mode = RunMode.RUN_WITHOUT_ENCODER;
    private ZeroPowerBehavior zero = ZeroPowerBehavior.FLOAT;
    private boolean enabled = true;
    private double shaftPower, velocity, ticks;
    private int target, tolerance, encoderDirection = 1;
    // Encoder zero and physical shaft travel are independent.
    private double displacement;

    synchronized void attach(int encoderDirection) {
        this.encoderDirection = encoderDirection;
        displacement = 0;
    }

    synchronized void wiring(Double resolution) {
        wired = true;
        ticksPerRevolution = resolution;
        // Wiring has absorbed the old configuration direction. SDK overrides
        // remain relative to the physical installation, including on remount.
        if (!directionSet) direction = Direction.FORWARD;
    }

    synchronized void release() {
        encoderDirection = 1;
        ticksPerRevolution = profileTicks;
        wired = false;
        if (!directionSet) direction = initialDirection;
    }
    synchronized double displacement() { return displacement; }
    Double configuredTicks() { return ticksPerRevolution; }
    VirtualMotor(String name, VirtualHardware.Bench bench, Double ticksPerRevolution, String configuredDirection) {
        super(name);
        this.bench = bench;
        this.ticksPerRevolution = profileTicks = ticksPerRevolution;
        try {
            initialDirection = configuredDirection == null ? Direction.FORWARD : Direction.valueOf(configuredDirection);
        } catch (IllegalArgumentException error) {
            throw new IllegalArgumentException(name + ": motor direction must be FORWARD or REVERSE", error);
        }
        direction = initialDirection;
    }

    @Override public synchronized void advance(double seconds) {
        double before = ticks;
        if (seconds == 0 || mode == RunMode.STOP_AND_RESET_ENCODER) return;
        double desired = enabled ? shaftPower * bench.maxTicksPerSecond() : 0;
        double remaining = target - ticks;
        if (mode == RunMode.RUN_TO_POSITION) desired = Math.signum(remaining) * Math.abs(desired);
        double tau = desired != 0 ? bench.responseSeconds()
                : enabled && zero == ZeroPowerBehavior.BRAKE ? bench.brakeSeconds() : bench.coastSeconds();

        // Exact integral of dv/dt = (desired - v) / tau for a constant command over this step.
        double delta = (desired - velocity) * -Math.expm1(-seconds / tau);
        ticks += desired * seconds - tau * delta;
        velocity += delta;
        if (mode == RunMode.RUN_TO_POSITION && enabled && shaftPower != 0 && remaining * (target - ticks) <= 0) {
            ticks = target;
            velocity = 0;
        }
        displacement += ticks - before;
    }

    private int sign() { return direction == Direction.REVERSE ? -1 : 1; }

    @Override public synchronized void setDirection(Direction direction) { requireOpen(); this.direction = Objects.requireNonNull(direction); directionSet = true; }
    @Override public synchronized Direction getDirection() { return direction; }

    @Override public synchronized void setPower(double power) {
        requireOpen();
        power = clip(power, -1, 1);
        shaftPower = switch (mode) {
            case STOP_AND_RESET_ENCODER -> 0;
            case RUN_TO_POSITION -> Math.abs(power);
            default -> sign() * power;
        };
    }

    @Override public synchronized double getPower() {
        return mode == RunMode.RUN_TO_POSITION ? Math.abs(shaftPower) : sign() * shaftPower;
    }

    @Override public synchronized void setVelocity(double ticksPerSecond) {
        requireOpen();
        double speed = bench.maxTicksPerSecond();
        double power = clip(ticksPerSecond, -speed, speed) / speed;
        if (mode != RunMode.RUN_TO_POSITION) setMode(RunMode.RUN_USING_ENCODER);
        setPower(power);
    }

    @Override public synchronized double getVelocity() { return encoderDirection * sign() * velocity; }
    @Override public synchronized int getCurrentPosition() { return encoderDirection * sign() * (int) Math.round(ticks); }

    private double ticksPerTurn() {
        if (ticksPerRevolution == null) throw unsupported("angular speed without configured ticksPerRevolution");
        return ticksPerRevolution;
    }

    @Override public synchronized void setVelocity(double speed, AngleUnit unit) {
        requireOpen();
        setVelocity(unit.getUnnormalized().toDegrees(speed) / 360 * ticksPerTurn());
    }

    @Override public synchronized double getVelocity(AngleUnit unit) {
        return unit.getUnnormalized().fromDegrees(getVelocity() / ticksPerTurn() * 360);
    }

    @Override public synchronized void setMode(RunMode mode) {
        requireOpen();
        this.mode = mode.migrate();
        if (this.mode == RunMode.STOP_AND_RESET_ENCODER) {
            shaftPower = velocity = ticks = target = 0;
        }
    }

    @Override public synchronized RunMode getMode() { return mode; }
    @Override public synchronized void setTargetPosition(int position) { requireOpen(); target = encoderDirection * sign() * position; }
    @Override public synchronized int getTargetPosition() { return encoderDirection * sign() * target; }
    @Override public synchronized void setTargetPositionTolerance(int tolerance) {
        requireOpen();
        if (tolerance < 0) throw new IllegalArgumentException("Negative target tolerance");
        this.tolerance = tolerance;
    }
    @Override public synchronized int getTargetPositionTolerance() { return tolerance; }
    @Override public synchronized boolean isBusy() {
        return mode == RunMode.RUN_TO_POSITION && Math.abs(target - Math.round(ticks)) > tolerance;
    }

    @Override public synchronized void setZeroPowerBehavior(ZeroPowerBehavior behavior) {
        requireOpen();
        if (behavior == ZeroPowerBehavior.UNKNOWN) throw new IllegalArgumentException("Unknown zero power behavior");
        zero = Objects.requireNonNull(behavior);
    }
    @Override public synchronized ZeroPowerBehavior getZeroPowerBehavior() { return zero; }
    @Override public synchronized void setPowerFloat() { requireOpen(); zero = ZeroPowerBehavior.FLOAT; setPower(0); }
    @Override public synchronized boolean getPowerFloat() { return zero == ZeroPowerBehavior.FLOAT && shaftPower == 0; }
    @Override public synchronized void setMotorEnable() { requireOpen(); enabled = true; }
    @Override public synchronized void setMotorDisable() { requireOpen(); enabled = false; }
    @Override public synchronized boolean isMotorEnabled() { return enabled; }

    @Override public synchronized void resetDeviceConfigurationForOpMode() {
        requireOpen();
        mode = RunMode.RUN_WITHOUT_ENCODER;
        directionSet = false;
        direction = wired ? Direction.FORWARD : initialDirection;
        zero = ZeroPowerBehavior.FLOAT;
        target = tolerance = 0;
        enabled = true;
        shaftPower = 0;
    }

    @Override public synchronized void close() {
        super.close();
        enabled = false;
        shaftPower = velocity = 0;
    }

    @Override public synchronized Map<String, Object> snapshot() {
        Map<String, Object> state = new LinkedHashMap<>();
        state.put("type", "motor");
        state.put("power", getPower());
        state.put("velocity", getVelocity());
        state.put("encoder", getCurrentPosition());
        state.put("direction", direction.name());
        state.put("mode", mode.name());
        state.put("enabled", enabled);
        state.put("shaftVelocity", velocity);
        state.put("shaftEncoder", (int) Math.round(ticks));
        return state;
    }

    @Override public synchronized DcMotorController getController() { throw unsupported("a motor controller"); }
    @Override public synchronized int getPortNumber() { return portNumber(); }
    @Override public synchronized MotorConfigurationType getMotorType() { throw unsupported("motor metadata"); }
    @Override public synchronized void setMotorType(MotorConfigurationType type) { throw unsupported("motor metadata"); }
    @Override public synchronized void setPIDCoefficients(RunMode mode, PIDCoefficients gains) { throw unsupported("PID"); }
    @Override public synchronized PIDCoefficients getPIDCoefficients(RunMode mode) { throw unsupported("PID"); }
    @Override public synchronized void setPIDFCoefficients(RunMode mode, PIDFCoefficients gains) { throw unsupported("PIDF"); }
    @Override public synchronized PIDFCoefficients getPIDFCoefficients(RunMode mode) { throw unsupported("PIDF"); }
    @Override public synchronized void setVelocityPIDFCoefficients(double p, double i, double d, double f) { throw unsupported("PIDF"); }
    @Override public synchronized void setPositionPIDFCoefficients(double p) { throw unsupported("PIDF"); }
    @Override public synchronized double getCurrent(CurrentUnit unit) { throw unsupported("current"); }
    @Override public synchronized double getCurrentAlert(CurrentUnit unit) { throw unsupported("current alerts"); }
    @Override public synchronized void setCurrentAlert(double current, CurrentUnit unit) { throw unsupported("current alerts"); }
    @Override public synchronized boolean isOverCurrent() { throw unsupported("current alerts"); }
}
