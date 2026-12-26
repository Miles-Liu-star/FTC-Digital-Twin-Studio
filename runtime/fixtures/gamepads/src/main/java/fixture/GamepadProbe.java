package fixture;

import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.TeleOp;
import com.qualcomm.robotcore.hardware.Gamepad;

/** Plain SDK OpMode. The test driver reads both pads exclusively through FTC telemetry. */
@TeleOp(name = "Gamepad probe")
public final class GamepadProbe extends OpMode {
    private Gamepad first, second;

    @Override public void init() {
        first = gamepad1;
        second = gamepad2;
        second.setTriggerThreshold(0.25f);
        loop();
    }

    @Override public void init_loop() { loop(); }
    @Override public void start() { loop(); }

    @Override public void loop() {
        if (gamepad1 == gamepad2 || gamepad1 != first || gamepad2 != second)
            throw new AssertionError("Expected two distinct, persistent SDK gamepads");
        inspect("gamepad1", gamepad1);
        inspect("gamepad2", gamepad2);
    }

    private void inspect(String name, Gamepad p) {
        if (p.cross != p.a || p.circle != p.b || p.square != p.x || p.triangle != p.y
                || p.options != p.start || p.share != p.back || p.ps != p.guide)
            throw new AssertionError(name + " PlayStation aliases disagree");
        telemetry.addLine(name + " " + p.left_stick_x + " " + p.left_stick_y + " "
                + p.right_stick_x + " " + p.right_stick_y + " " + p.left_trigger + " " + p.right_trigger);
        telemetry.addLine(bits(p.a, p.b, p.x, p.y, p.start, p.back, p.guide, p.touchpad,
                p.dpad_up, p.dpad_down, p.dpad_left, p.dpad_right, p.left_bumper, p.right_bumper,
                p.left_stick_button, p.right_stick_button, p.left_trigger_pressed, p.right_trigger_pressed));
        telemetry.addLine(bits(p.aWasPressed(), p.bWasPressed(), p.xWasPressed(), p.yWasPressed(),
                p.startWasPressed(), p.backWasPressed(), p.guideWasPressed(), p.touchpadWasPressed(),
                p.dpadUpWasPressed(), p.dpadDownWasPressed(), p.dpadLeftWasPressed(), p.dpadRightWasPressed(),
                p.leftBumperWasPressed(), p.rightBumperWasPressed(), p.leftStickButtonWasPressed(),
                p.rightStickButtonWasPressed(), p.leftTriggerWasPressed(), p.rightTriggerWasPressed()));
        telemetry.addLine(bits(p.aWasReleased(), p.bWasReleased(), p.xWasReleased(), p.yWasReleased(),
                p.startWasReleased(), p.backWasReleased(), p.guideWasReleased(), p.touchpadWasReleased(),
                p.dpadUpWasReleased(), p.dpadDownWasReleased(), p.dpadLeftWasReleased(), p.dpadRightWasReleased(),
                p.leftBumperWasReleased(), p.rightBumperWasReleased(), p.leftStickButtonWasReleased(),
                p.rightStickButtonWasReleased(), p.leftTriggerWasReleased(), p.rightTriggerWasReleased()));
        if (p.aWasPressed() || p.aWasReleased())
            throw new AssertionError(name + " reported an edge twice");
    }

    private static String bits(boolean... states) {
        StringBuilder value = new StringBuilder();
        for (boolean state : states) value.append(state ? '1' : '0');
        return value.toString();
    }
}
