package studio;

import com.google.gson.JsonObject;
import com.google.gson.JsonPrimitive;
import com.qualcomm.robotcore.hardware.Gamepad;

/** Each packet is a complete input sample. SDK copy() handles aliases and button edges. */
final class Gamepads {
    private Gamepads() {}

    static Gamepad sample(JsonObject request, String key) {
        Gamepad pad = new Gamepad();
        pad.setGamepadId(Gamepad.ID_SYNTHETIC);
        pad.setTimestamp(DesktopPlatform.nanoTime() / 1_000_000L);
        if (!request.has(key)) return pad;
        JsonObject fields = request.getAsJsonObject(key);
        for (var entry : fields.entrySet()) {
            String field = entry.getKey();
            JsonPrimitive value = entry.getValue().getAsJsonPrimitive();
            switch (field) {
                case "a", "b", "x", "y", "start", "back", "guide", "touchpad",
                        "dpad_left", "dpad_right", "dpad_up", "dpad_down", "left_bumper",
                        "right_bumper", "left_stick_button", "right_stick_button" -> {
                    if (!value.isBoolean()) throw new IllegalArgumentException(field + " must be boolean");
                    try {
                        Gamepad.class.getField(field).setBoolean(pad, value.getAsBoolean());
                    } catch (ReflectiveOperationException e) {
                        throw new IllegalStateException("Incompatible SDK field " + field, e);
                    }
                }
                case "left_stick_x" -> pad.left_stick_x = axis(value, -1);
                case "left_stick_y" -> pad.left_stick_y = axis(value, -1);
                case "right_stick_x" -> pad.right_stick_x = axis(value, -1);
                case "right_stick_y" -> pad.right_stick_y = axis(value, -1);
                case "left_trigger" -> pad.left_trigger = axis(value, 0);
                case "right_trigger" -> pad.right_trigger = axis(value, 0);
                default -> throw new IllegalArgumentException("Unknown control " + key + "." + field);
            }
        }
        return pad;
    }

    private static float axis(JsonPrimitive value, int min) {
        if (!value.isNumber() || !(value.getAsDouble() >= min && value.getAsDouble() <= 1))
            throw new IllegalArgumentException("Axis outside [" + min + ", 1]: " + value);
        return value.getAsFloat();
    }
}
