package studio.hardware;

import com.qualcomm.robotcore.hardware.CRServo;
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

    private static final String STUDIO = """
            {
              "studioVersion":2,
              "hubs":["Main","Extra"],
              "hubInfo":{"Main":{"id":"virtual-1","type":"ControlHub"},
                         "Extra":{"id":"virtual-2","type":"ExpansionHub"}},
              "testBench":{"maxTicksPerSecond":1000,"responseSeconds":0.1,"brakeSeconds":0.02,"coastSeconds":0.3},
              "motors":[{"name":"shooter0","direction":"REVERSE"},{"name":"shooter1"},{"name":"shooter2"}],
              "servos":["Grip"],"crServos":["Roller"],"imus":[],
              "connections":{
                "shooter0":{"id":"motor/0","hub":"Main","port":0},
                "shooter1":{"hub":"Extra","port":0},
                "shooter2":{"hub":"Main","port":3},
                "Grip":{"hub":"Main","port":0},
                "Roller":{"hub":"Main","port":5}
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
        invalidReload(robot, other, STUDIO.replace("\"studioVersion\":2", "\"studioVersion\":3"), "Unsupported studioVersion");
        // All these values would otherwise coerce to 2, a valid version and a free port.
        for (String token : new String[] { "\"2\"", "2.9", "2.0", "2e0", "4294967298", "-4294967294" }) {
            invalidReload(robot, other, STUDIO.replace("\"studioVersion\":2", "\"studioVersion\":" + token),
                    "studioVersion must be a 32-bit integer");
            invalidReload(robot, other, STUDIO.replace("\"port\":3", "\"port\":" + token),
                    "shooter2: port must be a 32-bit integer");
            invalidReload(robot, other, STUDIO.replace("\"port\":5", "\"port\":" + token),
                    "Roller: port must be a 32-bit integer");
        }
        invalidReload(robot, other, STUDIO.replace("\"studioVersion\":2", "\"studioVersion\":null"),
                "studioVersion must be a 32-bit integer");
        invalidReload(robot, other, STUDIO.replace("hubInfo", "unknown"), "requires hubs and hubInfo");
        invalidReload(robot, other, STUDIO.replace("virtual-2", "virtual-1"), "Duplicate hub ID");
        invalidReload(robot, other, STUDIO.replace("virtual-2", "physical"), "virtual- hub ID");
        invalidReload(robot, other, STUDIO.replace("ExpansionHub", "ControlHub"), "exactly one ControlHub");
        invalidReload(robot, other, STUDIO.replace("ControlHub", "ExpansionHub"), "exactly one ControlHub");
        invalidReload(robot, other, STUDIO.replace("ExpansionHub", "Unknown"), "unknown hub type");
        invalidReload(robot, other, STUDIO.replace("REVERSE", "BACKWARD"), "motor direction");
        invalidReload(robot, other, STUDIO.replace("shooter0", "bad/name"), "Invalid hardware");
        invalidReload(robot, other, STUDIO.replace("shooter0", "__type"), "Invalid hardware");
        invalidReload(robot, other, STUDIO.replace("shooter0", " "), "Invalid name");
        invalidReload(robot, other, STUDIO.replace("Roller", "Grip"), "Duplicate hardware name");
        invalidReload(robot, other, STUDIO.replace("\"port\":3", "\"port\":4"), "0..3");
        invalidReload(robot, other, STUDIO.replace("\"port\":5", "\"port\":6"), "0..5");
        invalidReload(robot, other, STUDIO.replace(",\"port\":5", ""), "missing hub or port");
        invalidReload(robot, other, STUDIO.replace("\"port\":3", "\"port\":0"), "port Main/0");
        invalidReload(robot, other, STUDIO.replace("\"port\":5", "\"port\":0"), "port Main/0");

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

    private static void configuredRobot(Path config, Path other) throws IOException {
        Files.writeString(config, STUDIO);
        VirtualHardware robot = new VirtualHardware(config);
        DcMotorEx previous = robot.hardwareMap().get(DcMotorEx.class, "shooter0");
        previous.setPower(0.5);
        Files.writeString(other, STUDIO.replace("shooter0", "Flywheel"));
        robot.reload(other);
        HardwareMap map = robot.hardwareMap();
        DcMotorEx flywheel = map.get(DcMotorEx.class, "Flywheel");
        check(!previous.isMotorEnabled() && previous.getPower() == 0 && map.dcMotor.get("Flywheel") == flywheel,
                "Stale motor after rename");
        lookupError(() -> map.get(DcMotor.class, "shooter0"), "not configured", "shooter0", "Flywheel");
        lookupError(() -> map.get(Servo.class, "Flywheel"), "type mismatch", "DcMotorEx");
        check(flywheel.getPortNumber() == 0 && map.dcMotor.get("shooter1").getPortNumber() == 0
                && map.dcMotor.get("shooter2").getPortNumber() == 3, "Independent Hub motor ports");
        check(flywheel.getDirection() == DcMotor.Direction.REVERSE, "Initial motor direction lost");
        flywheel.setPower(0.6);
        robot.advance(0.2);
        check(flywheel.getCurrentPosition() > 0 && flywheel.getVelocity() > 0, "Motor did not move");
        flywheel.setDirection(DcMotor.Direction.FORWARD);
        check(flywheel.getCurrentPosition() < 0, "Physical shaft was not reversed");
        flywheel.resetDeviceConfigurationForOpMode();
        check(flywheel.getDirection() == DcMotor.Direction.REVERSE, "Configured motor direction lost on reset");

        CRServo roller = map.get(CRServo.class, "Roller");
        check(map.crservo.get("Roller") == roller && roller.getPortNumber() == 5 && roller.getPower() == 0,
                "Missing or incorrect CRServo mapping");
        lookupError(() -> map.servo.get("Roller"), "type mismatch", "CRServo");
        roller.setPower(1.2);
        check(roller.getPower() == 1, "CRServo power not clipped");
        roller.setDirection(CRServo.Direction.REVERSE);
        check(roller.getPower() == -1, "CRServo direction ignored");
        roller.setPower(0.5);
        var frame = (java.util.Map<?, ?>) robot.snapshot().get("Roller");
        check(frame.get("type").equals("crservo") && frame.get("power").equals(0.5)
                && frame.get("output").equals(-0.5) && frame.get("direction").equals("REVERSE"), "CRServo snapshot");
        robot.stop();
        check(roller.getPower() == 0, "CRServo output survived STOP");
        check(robot.unregister("Roller") && !map.crservo.contains("Roller") && map.tryGet(CRServo.class, "Roller") == null,
                "Retired CRServo still mapped");
    }

    public static void main(String[] args) throws IOException {
        Path folder = Files.createTempDirectory("studio-registry-");
        Path config = folder.resolve("bench.json"), other = folder.resolve("changed.json");
        try {
            exercise(config, other);
            configuredRobot(config, other);
        } finally {
            Files.deleteIfExists(other);
            Files.deleteIfExists(config);
            Files.deleteIfExists(folder);
        }
        System.out.println("PASS registry: SDK typed and legacy maps, lookup errors, two Hubs, duplicate"
                + " names and IDs, port conflicts, unregister and atomic reload");
        System.out.println("PASS Configure Robot: Hub identities, motor rename, direction and motion, CRServo and shared PWM ports");
    }
}
