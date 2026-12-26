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
    private final Double ticksPerRevolution;
    private Direction direction = Direction.FORWARD;
    private RunMode mode = RunMode.RUN_WITHOUT_ENCODER;
    private ZeroPowerBehavior zero = ZeroPowerBehavior.FLOAT;
    private boolean enabled = true;
    private double shaftPower, velocity, ticks;
    private int target, tolerance;

    VirtualMotor(String name, VirtualHardware.Bench bench, Double ticksPerRevolution) {
        super(name);
        this.bench = bench;
        this.ticksPerRevolution = ticksPerRevolution;
    }

    @Override void advance(double seconds) {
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
    }

    private int sign() { return direction == Direction.REVERSE ? -1 : 1; }

    @Override public void setDirection(Direction direction) { this.direction = Objects.requireNonNull(direction); }
    @Override public Direction getDirection() { return direction; }

    @Override public void setPower(double power) {
        power = clip(power, -1, 1);
        shaftPower = switch (mode) {
            case STOP_AND_RESET_ENCODER -> 0;
            case RUN_TO_POSITION -> Math.abs(power);
            default -> sign() * power;
        };
    }

    @Override public double getPower() {
        return mode == RunMode.RUN_TO_POSITION ? Math.abs(shaftPower) : sign() * shaftPower;
    }

    @Override public void setVelocity(double ticksPerSecond) {
        double speed = bench.maxTicksPerSecond();
        double power = clip(ticksPerSecond, -speed, speed) / speed;
        if (mode != RunMode.RUN_TO_POSITION) setMode(RunMode.RUN_USING_ENCODER);
        setPower(power);
    }

    @Override public double getVelocity() { return sign() * velocity; }
    @Override public int getCurrentPosition() { return sign() * (int) Math.round(ticks); }

    private double ticksPerTurn() {
        if (ticksPerRevolution == null) throw unsupported("angular speed without configured ticksPerRevolution");
        return ticksPerRevolution;
    }

    @Override public void setVelocity(double speed, AngleUnit unit) {
        setVelocity(unit.getUnnormalized().toDegrees(speed) / 360 * ticksPerTurn());
    }

    @Override public double getVelocity(AngleUnit unit) {
        return unit.getUnnormalized().fromDegrees(getVelocity() / ticksPerTurn() * 360);
    }

    @Override public void setMode(RunMode mode) {
        this.mode = mode.migrate();
        if (this.mode == RunMode.STOP_AND_RESET_ENCODER) {
            shaftPower = velocity = ticks = target = 0;
        }
    }

    @Override public RunMode getMode() { return mode; }
    @Override public void setTargetPosition(int position) { target = sign() * position; }
    @Override public int getTargetPosition() { return sign() * target; }
    @Override public void setTargetPositionTolerance(int tolerance) {
        if (tolerance < 0) throw new IllegalArgumentException("Negative target tolerance");
        this.tolerance = tolerance;
    }
    @Override public int getTargetPositionTolerance() { return tolerance; }
    @Override public boolean isBusy() {
        return mode == RunMode.RUN_TO_POSITION && Math.abs(target - Math.round(ticks)) > tolerance;
    }

    @Override public void setZeroPowerBehavior(ZeroPowerBehavior behavior) {
        if (behavior == ZeroPowerBehavior.UNKNOWN) throw new IllegalArgumentException("Unknown zero power behavior");
        zero = Objects.requireNonNull(behavior);
    }
    @Override public ZeroPowerBehavior getZeroPowerBehavior() { return zero; }
    @Override public void setPowerFloat() { zero = ZeroPowerBehavior.FLOAT; setPower(0); }
    @Override public boolean getPowerFloat() { return zero == ZeroPowerBehavior.FLOAT && shaftPower == 0; }
    @Override public void setMotorEnable() { enabled = true; }
    @Override public void setMotorDisable() { enabled = false; }
    @Override public boolean isMotorEnabled() { return enabled; }

    @Override public void resetDeviceConfigurationForOpMode() {
        mode = RunMode.RUN_WITHOUT_ENCODER;
        direction = Direction.FORWARD;
        zero = ZeroPowerBehavior.FLOAT;
        target = tolerance = 0;
        enabled = true;
        shaftPower = 0;
    }

    @Override public void close() {
        enabled = false;
        shaftPower = velocity = 0;
    }

    @Override Map<String, Object> snapshot() {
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

    @Override public DcMotorController getController() { throw unsupported("a motor controller"); }
    @Override public int getPortNumber() { throw unsupported("physical ports"); }
    @Override public MotorConfigurationType getMotorType() { throw unsupported("motor metadata"); }
    @Override public void setMotorType(MotorConfigurationType type) { throw unsupported("motor metadata"); }
    @Override public void setPIDCoefficients(RunMode mode, PIDCoefficients gains) { throw unsupported("PID"); }
    @Override public PIDCoefficients getPIDCoefficients(RunMode mode) { throw unsupported("PID"); }
    @Override public void setPIDFCoefficients(RunMode mode, PIDFCoefficients gains) { throw unsupported("PIDF"); }
    @Override public PIDFCoefficients getPIDFCoefficients(RunMode mode) { throw unsupported("PIDF"); }
    @Override public void setVelocityPIDFCoefficients(double p, double i, double d, double f) { throw unsupported("PIDF"); }
    @Override public void setPositionPIDFCoefficients(double p) { throw unsupported("PIDF"); }
    @Override public double getCurrent(CurrentUnit unit) { throw unsupported("current"); }
    @Override public double getCurrentAlert(CurrentUnit unit) { throw unsupported("current alerts"); }
    @Override public void setCurrentAlert(double current, CurrentUnit unit) { throw unsupported("current alerts"); }
    @Override public boolean isOverCurrent() { throw unsupported("current alerts"); }
}
