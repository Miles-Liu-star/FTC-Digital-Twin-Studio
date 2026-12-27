package studio.hardware;

import com.qualcomm.robotcore.hardware.DcMotor;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.HardwareMap;
import com.qualcomm.robotcore.hardware.IMU;
import com.qualcomm.robotcore.hardware.Servo;

import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;

/** Synthetic wiring only. No assumptions about the team's physical Hub layout. */
public final class RegistryTest {
    private static final String PROFILE = """
            {
              "testBench": {"maxTicksPerSecond": 1000, "responseSeconds": 0.1,
                            "brakeSeconds": 0.02, "coastSeconds": 0.3},
              "motors": [{"name":"LeftFront"}, {"name":"RightFront"}],
              "servos": ["Grip"],
              "imus": ["Orientation"],
              "hubs": ["alpha","beta"],
              "connections": {
                "LeftFront":  {"id":"motor-a","hub":"alpha","port":0},
                "RightFront": {"id":"motor-b","hub":"beta","port":0},
                "Grip":       {"id":"servo-a","hub":"alpha","port":0}
              }
            }
            """;

    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }

    private static void lookupError(Runnable lookup, String... details) {
        try {
            lookup.run();
            throw new AssertionError("Invalid lookup unexpectedly succeeded");
        } catch (IllegalArgumentException error) {
            for (String detail : details)
                check(error.getMessage().contains(detail), "Missing " + detail + " in " + error);
        }
    }

    private static void invalidReload(VirtualHardware robot, Path other, String json,
                                      String reason) throws IOException {
        HardwareMap original = robot.hardwareMap();
        DcMotorEx left = original.get(DcMotorEx.class, "LeftFront");
        Files.writeString(other, json);
        try {
            robot.reload(other);
            throw new AssertionError("Accepted " + reason);
        } catch (IllegalArgumentException error) {
            check(error.getMessage().contains(reason), "Expected " + reason + ", got " + error);
        }
        check(robot.hardwareMap().get(DcMotorEx.class, "LeftFront") == left
                && left.isMotorEnabled() && left.getPower() == 0.25
                && robot.devices().size() == 4, "Rejected reload damaged active devices: " + reason);
    }

    private static void exercise(Path config, Path other) throws IOException {
        Files.writeString(config, PROFILE);
        VirtualHardware robot = new VirtualHardware(config);
        HardwareMap map = robot.hardwareMap();
        DcMotorEx left = map.get(DcMotorEx.class, "LeftFront");
        DcMotorEx right = map.tryGet(DcMotorEx.class, "RightFront");
        check(right != null && right != left && map.getAll(DcMotorEx.class).size() == 2,
                "Same motor port on different Hubs must resolve independently");
        check(left.getPortNumber() == 0 && right.getPortNumber() == 0, "Lost configured motor ports");
        check(left == robot.devices().get("LeftFront") && left == map.dcMotor.get("LeftFront")
                && left == map.get(DcMotor.class, "LeftFront"), "Different motor objects for the same name");
        check(map.servo.get("Grip") == map.get(Servo.class, "Grip"), "Missing legacy servo mapping");
        check(map.get(IMU.class, "Orientation") == robot.devices().get("Orientation"), "IMU mapping");
        check(map.tryGet(DcMotorEx.class, "missing") == null && map.tryGet(Servo.class, "LeftFront") == null,
                "SDK tryGet must return null on a miss or type mismatch");
        lookupError(() -> map.get(DcMotorEx.class, "missing"), "not configured", "missing", "DcMotorEx",
                "LeftFront", "RightFront", "Grip", "Orientation", config.toString());
        lookupError(() -> map.get(DcMotorEx.class, "Grip"), "type mismatch", "Grip", "DcMotorEx", config.toString());
        check(robot.devices().size() == 4, "Lookup must not create new devices");

        lookupError(() -> map.dcMotor.get("Grip"), "type mismatch", "DcMotor", "Grip", config.toString());
        lookupError(() -> map.servo.get("absent"), "not configured", "Servo", "absent", config.toString());
        left.setPower(0.25);
        invalidReload(robot, other, PROFILE.replace("[\"Orientation\"]", "[\"LeftFront\"]"), "Duplicate hardware name");
        invalidReload(robot, other, PROFILE.replace("motor-b", "motor-a"), "Duplicate device ID");
        invalidReload(robot, other, PROFILE.replace("\"hub\":\"beta\"", "\"hub\":\"alpha\""), "port alpha/0");
        invalidReload(robot, other, PROFILE.replace("\"hub\":\"beta\"", "\"hub\":\"unknown\""), "unknown hub");

        check(robot.unregister("RightFront") && !robot.unregister("RightFront"), "unregister result");
        check(!robot.devices().containsKey("RightFront") && !robot.hardwareMap().dcMotor.contains("RightFront")
                && robot.hardwareMap().tryGet(DcMotor.class, "RightFront") == null && !right.isMotorEnabled(),
                "Removed device still connected");
        check(robot.hardwareMap().get(DcMotorEx.class, "LeftFront") == left, "unregister affected another Hub");
        Files.writeString(other, PROFILE.replace("LeftFront", "Replacement"));
        robot.reload(other);
        HardwareMap current = robot.hardwareMap();
        try {
            left.setMotorEnable();
            throw new AssertionError("old motor was re-enabled after reload");
        } catch (IllegalStateException expected) {
            check(expected.getMessage().contains("closed"), "wrong stop reason");
        }
        check(!left.isMotorEnabled() && current.tryGet(DcMotor.class, "LeftFront") == null
                && current.get(DcMotorEx.class, "Replacement") != left
                && current.dcMotor.get("RightFront") != right, "Reload retained stale hardware");
        lookupError(() -> current.get(Servo.class, "missing"), "Replacement", other.toString());
        robot.stop();
    }

    public static void main(String[] args) throws IOException {
        Path folder = Files.createTempDirectory("studio-registry-");
        Path config = folder.resolve("bench.json"), other = folder.resolve("changed.json");
        try {
            exercise(config, other);
        } finally {
            Files.deleteIfExists(other);
            Files.deleteIfExists(config);
            Files.deleteIfExists(folder);
        }
        System.out.println("PASS registry: SDK typed and legacy maps, lookup errors, two Hubs, duplicate"
                + " names and IDs, port conflicts, unregister and atomic reload");
    }
}
