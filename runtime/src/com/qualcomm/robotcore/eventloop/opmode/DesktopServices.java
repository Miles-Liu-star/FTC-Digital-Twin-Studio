package com.qualcomm.robotcore.eventloop.opmode;

import com.qualcomm.robotcore.hardware.Gamepad;
import com.qualcomm.robotcore.hardware.HardwareMap;
import com.qualcomm.robotcore.robocol.TelemetryMessage;
import org.firstinspires.ftc.robotcore.internal.opmode.OpModeServices;

import java.util.ArrayList;
import java.util.List;

/** Same package for the SDK's package-private service binding and start hook. */
public final class DesktopServices implements OpModeServices {
    private volatile List<String> lines = List.of();
    private volatile boolean stopping;

    public DesktopServices(OpMode mode, HardwareMap map) {
        mode.internalOpModeServices = this;
        mode.hardwareMap = map;
        mode.gamepad1 = new Gamepad();
        mode.gamepad2 = new Gamepad();
        // SDK tests elapsed time with a strict >. Allow init and start to transmit at time zero.
        mode.telemetry.setMsTransmissionInterval(-1);
    }

    public void start(OpMode mode) { mode.internalStart(); }
    public List<String> telemetry() { return lines; }
    public boolean stopping() { return stopping; }

    @Override public void refreshUserTelemetry(TelemetryMessage message, double interval) {
        var result = new ArrayList<String>();
        message.getDataStrings().forEach((key, value) ->
                result.add(key.startsWith("\0") ? value : key + " : " + value));
        message.getDataNumbers().forEach((key, value) -> result.add(key + " : " + value));
        lines = List.copyOf(result);
    }

    @Override public void requestOpModeStop(OpMode mode) {
        stopping = true;
    }
}
