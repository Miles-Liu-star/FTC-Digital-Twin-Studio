package studio.hardware;

import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.robotcore.hardware.*;
import java.nio.file.*;
import java.util.List;
import com.google.gson.JsonParser;

/** Resolve fixture names through the SDK and reject a broken odometry configuration. */
public final class LookupTest {
    public static void main(String[] args) throws Exception {
        Path config = Path.of(args[0]);
        var hardware = new VirtualHardware(config);
        HardwareMap map = hardware.hardwareMap();
        for (String name : List.of("lf","lb","rf","rb","benchMotor","brakeTest","coastTest"))
            if (map.get(DcMotorEx.class, name) != map.dcMotor.get(name)) throw new AssertionError(name);
        for (String name : List.of("gripper"))
            if (map.get(Servo.class, name) != map.servo.get(name)) throw new AssertionError(name);
        map.get(IMU.class, "imu");
        var odo = map.get(GoBildaPinpointDriver.class, "odo");
        if (map.size() != 10 || !odo.initialize()) throw new AssertionError("SDK registry/driver init");
        var json = JsonParser.parseString(Files.readString(config)).getAsJsonObject();
        json.getAsJsonArray("pinpoints").get(0).getAsJsonObject().remove("xOffsetMm");
        Path broken = Files.createTempFile("invalid-pinpoint", ".json");
        try {
            Files.writeString(broken, json.toString());
            hardware.reload(broken);
            throw new AssertionError("accepted missing offset");
        } catch (IllegalArgumentException expected) {
            if (!expected.getMessage().contains("odo") || !expected.getMessage().contains("offset")) throw expected;
        } finally {
            Files.deleteIfExists(broken);
            hardware.stop();
        }
        System.out.println("PASS lookup: 10 SDK devices, Pinpoint initialization and invalid sensor configuration");
    }
}
