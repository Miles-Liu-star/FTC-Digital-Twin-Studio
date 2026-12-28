package com.qualcomm.robotcore.eventloop.opmode;

import com.qualcomm.robotcore.hardware.Gamepad;
import com.qualcomm.robotcore.hardware.HardwareMap;
import com.qualcomm.robotcore.robocol.TelemetryMessage;
import org.firstinspires.ftc.robotcore.internal.opmode.OpModeServices;

import java.util.ArrayList;
import java.util.List;
import studio.DesktopPlatform;
import java.util.concurrent.TimeUnit;

/** Same package for the SDK's package-private service binding and start hook. */
public final class DesktopServices implements OpModeServices {
    public record Publication(long sequence, double seconds, List<String> lines) {}
    private volatile Publication latest = new Publication(0, 0, List.of());
    private boolean sealed;
    private volatile boolean stopping;

    public DesktopServices(OpMode mode, HardwareMap map) {
        mode.internalOpModeServices = this;
        mode.hardwareMap = map;
        mode.gamepad1 = new Gamepad();
        mode.gamepad2 = new Gamepad();
        // SDK tests elapsed time with a strict >. Allow init and start to transmit at time zero.
        mode.telemetry.setMsTransmissionInterval(-1);
    }

    private DesktopPlatform.Worker worker;

    public void initLinear(LinearOpMode mode) {
        mode.internalInit();
        worker = (DesktopPlatform.Worker) mode.executorService;
    }

    public void iterate(LinearOpMode mode, Gamepad one, Gamepad two) {
        mode.newGamepadDataAvailable(one, two);
        mode.internalOnEventLoopIteration();
    }

    public boolean finished(LinearOpMode mode) {
        worker.check();
        mode.internalThrowOpModeExceptionIfPresent();
        return mode.opModeThreadFinished || stopping;
    }

    public String thread() { return worker == null ? "NOT_APPLICABLE" : worker.status(); }
    public boolean waitingForStart() { return worker != null && worker.waitingForStart(); }

    public void stopLinear(LinearOpMode mode) {
        if (worker == null) return;
        mode.internalStop();
        try {
            if (!worker.awaitTermination(500, TimeUnit.MILLISECONDS))
                throw new IllegalStateException("OpMode executor did not terminate");
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            throw new IllegalStateException("Interrupted while stopping OpMode", e);
        }
        worker.check();
        // Pedro wraps interrupted initialization sleeps when STOP arrives before START.
        if (mode.exception != null && mode.exception.getCause() instanceof InterruptedException
                && !mode.isStarted && java.util.Arrays.stream(mode.exception.getStackTrace())
                .anyMatch(frame -> frame.getClassName().startsWith("com.pedropathing."))) return;
        mode.internalThrowOpModeExceptionIfPresent();
    }

    public void start(OpMode mode) { mode.internalStart(); }
    public Publication latest() { return latest; }
    public synchronized void seal() { sealed = true; }
    public boolean stopping() { return stopping; }

    @Override public synchronized void refreshUserTelemetry(TelemetryMessage message, double interval) {
        if (sealed) return;
        var result = new ArrayList<String>();
        message.getDataStrings().forEach((key, value) ->
                result.add(key.startsWith("\0") ? value : key + " : " + value));
        message.getDataNumbers().forEach((key, value) -> result.add(key + " : " + value));
        latest = new Publication(latest.sequence() + 1, DesktopPlatform.nanoTime() / 1e9, List.copyOf(result));
    }

    @Override public void requestOpModeStop(OpMode mode) {
        stopping = true;
    }
}
