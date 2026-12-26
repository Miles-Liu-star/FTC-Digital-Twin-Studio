package studio;

import com.google.gson.JsonObject;

import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;

/** Compare the original desktop packets with observations made by an imported FTC OpMode. */
public final class GamepadTest {
    private static final String[] AXES = {"left_stick_x", "left_stick_y", "right_stick_x",
            "right_stick_y", "left_trigger", "right_trigger"};
    private static final String[] BUTTONS = {"a", "b", "x", "y", "start", "back", "guide", "touchpad",
            "dpad_up", "dpad_down", "dpad_left", "dpad_right", "left_bumper", "right_bumper",
            "left_stick_button", "right_stick_button", "left_trigger", "right_trigger"};

    private static boolean down(JsonObject pad, String field, float threshold) {
        if (pad == null || !pad.has(field)) return false;
        return field.endsWith("_trigger") ? pad.get(field).getAsFloat() >= threshold : pad.get(field).getAsBoolean();
    }

    private static List<String> expected(JsonObject frame, JsonObject previous) {
        List<String> lines = new ArrayList<>();
        for (String name : List.of("gamepad1", "gamepad2")) {
            JsonObject pad = frame.getAsJsonObject(name), last = previous.getAsJsonObject(name);
            float threshold = name.equals("gamepad1") ? 0.5f : 0.25f;
            StringBuilder analog = new StringBuilder(name);
            for (String field : AXES) analog.append(' ').append(pad != null && pad.has(field)
                    ? pad.get(field).getAsFloat() : 0f);
            lines.add(analog.toString());
            StringBuilder held = new StringBuilder(), rising = new StringBuilder(), falling = new StringBuilder();
            for (String field : BUTTONS) {
                boolean now = down(pad, field, threshold), then = down(last, field, threshold);
                held.append(now ? '1' : '0');
                rising.append(now && !then ? '1' : '0');
                falling.append(!now && then ? '1' : '0');
            }
            lines.add(held.toString());
            lines.add(rising.toString());
            lines.add(falling.toString());
        }
        return lines;
    }

    private static void verify(Path config, List<JsonObject> frames) throws Exception {
        try (Session session = new Session(Path.of("runtime/fixtures/gamepads"), config)) {
            JsonObject previous = new JsonObject();
            int index = 0;
            for (JsonObject frame : frames) {
                // FTC resets the edge monitors at START.
                if (frame.get("cmd").getAsString().equals("start")) previous = new JsonObject();
                var reply = Main.JSON.fromJson(Main.process(session, frame.toString()), JsonObject.class);
                var lines = reply.getAsJsonArray("telemetry");
                var wanted = Main.JSON.toJsonTree(expected(frame, previous));
                if (!wanted.equals(lines)) throw new AssertionError("Frame " + index + " " + frame
                        + "\nexpected " + wanted + "\nobserved " + lines);
                previous = frame;
                index++;
            }
        }
    }

    private static JsonObject packet(String command, JsonObject one, JsonObject two) {
        JsonObject frame = new JsonObject();
        frame.addProperty("cmd", command);
        if (one != null) frame.add("gamepad1", one);
        if (two != null) frame.add("gamepad2", two);
        return frame;
    }

    private static List<JsonObject> sessionStart() {
        JsonObject init = packet("init", null, null);
        init.addProperty("className", "fixture.GamepadProbe");
        List<JsonObject> frames = new ArrayList<>();
        frames.add(init);
        return frames;
    }

    public static void main(String[] args) throws Exception {
        Path config = Path.of(args[0]);
        var frames = sessionStart();
        JsonObject combo = new JsonObject();
        for (String key : List.of("a", "y", "back", "left_bumper", "dpad_left")) combo.addProperty(key, true);
        double[] axes = {-0.3724, 0.82, 1, -1, 0.25, 0.5};
        for (int i = 0; i < AXES.length; i++) combo.addProperty(AXES[i], axes[i]);
        frames.add(packet("step", combo, null));
        frames.add(packet("start", combo, combo));
        frames.add(packet("step", combo, combo));
        frames.add(packet("step", null, combo));
        frames.add(packet("step", null, null));
        for (String key : BUTTONS) {
            JsonObject single = new JsonObject();
            if (key.endsWith("_trigger")) single.addProperty(key, 1);
            else single.addProperty(key, true);
            frames.add(packet("step", single, null));
            frames.add(packet("step", single, single));
            frames.add(packet("step", null, single));
            frames.add(packet("step", null, null));
        }
        verify(config, frames);
        System.out.println("PASS SDK Gamepad1/2: " + frames.size()
                + " frames, independent analog values, thresholds, aliases, hold, press and release");

        if (args.length > 1) {
            var desktop = sessionStart();
            desktop.add(packet("start", null, null));
            for (String line : Files.readAllLines(Path.of(args[1]))) {
                if (line.isBlank()) continue;
                var frame = Main.JSON.fromJson(line, JsonObject.class);
                if (!List.of("start", "step").contains(frame.get("cmd").getAsString())) continue;
                frame.remove("expected");
                frame.addProperty("cmd", "step");
                desktop.add(frame);
            }
            if (desktop.size() == 2) throw new AssertionError("No C# gamepad samples");
            verify(config, desktop);
            System.out.println("PASS desktop to SDK Gamepad1/2: " + (desktop.size() - 2) + " samples");
        }
    }
}
