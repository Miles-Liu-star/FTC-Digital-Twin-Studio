package studio;

import com.google.gson.*;
import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.hardware.rev.*;
import com.qualcomm.robotcore.hardware.*;
import org.firstinspires.ftc.robotcore.external.navigation.*;
import studio.hardware.VirtualHardware;
import java.nio.file.*;
import java.util.*;
import static org.firstinspires.ftc.robotcore.external.navigation.DistanceUnit.MM;
import static org.firstinspires.ftc.robotcore.external.navigation.AngleUnit.RADIANS;

final class SensorTest {
    private static void check(boolean ok, String reason) {
        if (!ok) throw new AssertionError(reason);
    }
    private static void near(double actual, double expected, double tolerance) {
        check(Math.abs(actual - expected) <= tolerance, actual + " != " + expected);
    }
    private static void reject(Runnable operation, String reason) {
        try { operation.run(); throw new AssertionError("accepted " + reason); }
        catch (IllegalArgumentException error) { check(error.getMessage().contains(reason), error.toString()); }
    }

    private static void wire(JsonObject robot, String name, String hub, int port, int address) {
        var w = new JsonObject();
        w.addProperty("hub", hub);
        w.addProperty("port", port);
        if (address > 0) {
            w.addProperty("bus", port);
            w.addProperty("address", address);
        }
        robot.getAsJsonObject("connections").add(name,w);
    }

    private static void sensor(JsonObject p, String name, String kind, int port, int addr, String mode, String source) {
        var d = Main.JSON.toJsonTree(Map.of("name",name, "kind",kind, "mode",mode, "source",source,
                "initial",0, "forwardMm",180, "leftMm",0, "bearingDeg",0));
        p.getAsJsonArray("sensors").add(d);
        wire(p,name,"Main",port,addr);
    }

    static JsonObject profile(Path base) throws Exception {
        var p = JsonParser.parseString(Files.readString(base)).getAsJsonObject();
        p.addProperty("studioVersion",2);
        p.addProperty("sensorVersion",1);
        p.add("hubs", Main.JSON.toJsonTree(List.of("Main","Aux")));
        p.add("hubInfo", Main.JSON.toJsonTree(Map.of(
            "Main",Map.of("type","ControlHub","id","virtual-control","imuModel","BHI260AP","logo","RIGHT","usb","UP"),
            "Aux",Map.of("type","ExpansionHub","id","virtual-expansion"))));
        int i = 0;
        for (var m : p.getAsJsonArray("motors"))
            wire(p,m.getAsJsonObject().get("name").getAsString(),i<4?"Main":"Aux",i++%4,0);
        i = 0;
        for (var s : p.getAsJsonArray("servos")) wire(p,s.getAsString(),i<6?"Main":"Aux",i++%6,0);
        p.getAsJsonArray("pinpoints").get(0).getAsJsonObject().addProperty("ticksPerMm",19.89436789);
        wire(p,"imu","Main",0,0x28);
        wire(p,"odo","Main",1,0x31);
        p.add("sensors",new JsonArray());
        sensor(p,"limit","TouchSensor",0,0,"INPUT","SCENE");
        sensor(p,"light","LED",1,0,"OUTPUT","MANUAL");
        sensor(p,"switch","DigitalChannel",2,0,"INPUT","MANUAL");
        sensor(p,"out","DigitalChannel",3,0,"OUTPUT","MANUAL");
        sensor(p,"pot","AnalogInput",0,0,"INPUT","MANUAL");
        sensor(p,"color","RevColorSensorV3",1,0x52,"","SCENE");
        sensor(p,"range","LynxColorSensor",1,0x39,"","SCENE");
        sensor(p,"laser","Rev2mDistanceSensor",2,0x29,"","SCENE");
        sensor(p,"near","AnalogInput",1,0,"INPUT","SCENE");
        return p;
    }

    private static void additionalDrivers(Path file, JsonObject p) throws Exception {
        sensor(p,"rgb","AdafruitColorSensor",3,0x29,"","SCENE");
        sensor(p,"vision","HuskyLens",1,0x32,"","SCENE");
        sensor(p,"auxRgb","AdafruitColorSensor",3,0x29,"","SCENE");
        wire(p,"auxRgb","Aux",3,0x29);
        Files.writeString(file,p.toString());
        var robot = new VirtualHardware(file);
        var map = robot.hardwareMap();
        var rgb = map.get(com.qualcomm.hardware.adafruit.AdafruitI2cColorSensor.class,"rgb");
        check(rgb.red() > 0 && map.colorSensor.get("auxRgb") != rgb && map.tryGet(DistanceSensor.class,"rgb") == null,
                "I2C devices leaked capabilities or crossed Hubs");
        reject(() -> map.get("vision"), "configuration only");
        check(map.size() == 21, "configuration-only device registered");
        robot.stop();
        System.out.println("PASS independent address scopes, Adafruit color only and HuskyLens configuration only");
    }

    private static void motion(Path file, JsonObject config) throws Exception {
        Files.writeString(file,config.toString());
        var robot = new VirtualHardware(file);
        var map = robot.hardwareMap();
        robot.installPartWiring(studio.hardware.WheelFixture.model());
        var touch = map.get(TouchSensor.class,"limit");
        var analog = map.get(AnalogInput.class,"near");
        var color = map.get(RevColorSensorV3.class,"color");
        var laser = map.get(Rev2mDistanceSensor.class,"laser");
        var imu = map.get(IMU.class,"imu");
        var odo = map.get(GoBildaPinpointDriver.class,"odo");
        imu.initialize(new IMU.Parameters(new RevHubOrientationOnRobot(
                RevHubOrientationOnRobot.LogoFacingDirection.RIGHT,RevHubOrientationOnRobot.UsbFacingDirection.UP)));
        reject(() -> map.analogInput.get("absent"), "not configured");
        reject(() -> map.get(AnalogInput.class,"light"),"type mismatch");
        reject(() -> map.get(RevColorSensorV3.class,"range"),"type mismatch");
        reject(() -> robot.inputs(JsonParser.parseString("{\"pot\":3.31}").getAsJsonObject()),"0..3.3");
        near(analog.getVoltage(),3.201,1e-6);
        near(laser.getDistance(MM),60,1e-8);
        check(!touch.isPressed() && color.red() > color.green() && color.alpha() > 0, "initial observation");
        check(color.getI2cAddress().get7Bit() == 0x52 && odo.getDeviceClient().getI2cAddress().get7Bit() == 0x31,
                "driver addresses");
        var right = List.of(map.dcMotor.get("rf"),map.dcMotor.get("rb"));
        map.dcMotor.get("lf").setDirection(DcMotorSimple.Direction.REVERSE);
        map.dcMotor.get("rf").setDirection(DcMotorSimple.Direction.REVERSE);
        for (var m : map.getAll(DcMotor.class)) m.setPower(1);
        int first = color.red();
        robot.advance(.04);
        check(color.red() > first && laser.getDistance(MM) < 60 && analog.getVoltage() > 3.201,"stale optics");
        robot.advance(.06);
        odo.update();
        check(touch.isPressed() && analog.getVoltage() == 3.3 && odo.getPosX(MM)>60 && odo.getVelX(MM)>0,
                "contact or odometry");
        robot.advance(.25);
        check(!touch.isPressed() && color.red() == 0 && laser.getDistance(MM) == DistanceSensor.distanceOutOfRange,
                "out of range");
        // The range run now ends against the hive bar. Back clear before testing free yaw.
        for (var m : map.getAll(DcMotor.class)) m.setPower(-1);
        robot.advance(.25);
        for (var m : right) m.setPower(1);
        robot.advance(.2);
        odo.update();
        double heading = imu.getRobotYawPitchRollAngles().getYaw(RADIANS);
        check(heading > 0 && imu.getRobotAngularVelocity(RADIANS).zRotationRate > 0,"mounted gyro");
        near(odo.getHeading(RADIANS),heading,1e-5);
        imu.resetYaw();
        near(imu.getRobotYawPitchRollAngles().getYaw(RADIANS),0,1e-7);
        imu.initialize(new IMU.Parameters(new RevHubOrientationOnRobot(
                RevHubOrientationOnRobot.LogoFacingDirection.UP,RevHubOrientationOnRobot.UsbFacingDirection.FORWARD)));
        robot.advance(.02);
        near(imu.getRobotAngularVelocity(RADIANS).zRotationRate,0,1e-5);
        check(Math.abs(imu.getRobotAngularVelocity(RADIANS).yRotationRate) +
                Math.abs(imu.getRobotAngularVelocity(RADIANS).xRotationRate) > .2, "mount ignored");
        odo.resetPosAndIMU();
        odo.update();
        near(odo.getPosX(MM),0,1e-5);
        robot.stop();
        System.out.println("PASS scene contact, proximity, ARGB, distance, motion, IMU mount/reset, Pinpoint and SDK type isolation");
    }

    private static void invalid(Path file, JsonObject config) throws Exception {
        for (String issue : List.of("mode","address","conflict","port 0","bus","voltage","direction","resolution","unknown","analog","hub","driver")) {
            var p = config.deepCopy();
            var sensors = p.getAsJsonArray("sensors");
            var pod = p.getAsJsonArray("pinpoints").get(0).getAsJsonObject();
            var wires = p.getAsJsonObject("connections");
            switch (issue) {
                case "mode" -> sensors.get(0).getAsJsonObject().addProperty("mode","OUTPUT");
                case "address" -> wires.getAsJsonObject("laser").addProperty("address",33);
                case "conflict" -> sensor(p,"other","RevColorSensorV3",1,0x52,"","SCENE");
                case "port 0" -> wire(p,"odo","Main",0,0x31);
                case "bus" -> wires.getAsJsonObject("odo").addProperty("bus",2);
                case "voltage" -> sensors.get(4).getAsJsonObject().addProperty("initial",3.4);
                case "direction" -> pod.addProperty("xReversed","maybe");
                case "resolution" -> pod.addProperty("ticksPerMm",0);
                case "unknown" -> wires.getAsJsonObject("limit").addProperty("hub","Absent");
                case "analog" -> wire(p,"near","Main",0,0);
                case "hub" -> wires.getAsJsonObject("pot").addProperty("port",4);
                case "driver" -> sensors.get(5).getAsJsonObject().addProperty("kind","Missing");
            }
            Files.writeString(file,p.toString());
            try { new VirtualHardware(file); throw new AssertionError("accepted " + issue); }
            catch (IllegalArgumentException expected) { check(expected.getMessage().contains(file.toString()),issue); }
        }
        System.out.println("PASS 12 rejected sensor profiles including reserved port, same-bus collision, invalid mode/voltage and missing driver");
    }

    private static void probe(Path file, JsonObject p) throws Exception {
        var wires = p.getAsJsonObject("connections");
        p.add("imus",Main.JSON.toJsonTree(List.of("heading")));
        var hub = p.getAsJsonObject("hubInfo").getAsJsonObject("Main");
        hub.addProperty("imuModel","BNO055");
        hub.addProperty("logo","UP");
        hub.addProperty("usb","FORWARD");
        wires.add("heading",wires.remove("imu"));
        p.getAsJsonArray("pinpoints").get(0).getAsJsonObject().addProperty("name","tracking");
        wires.add("tracking",wires.remove("odo"));
        Files.writeString(file,p.toString());
        var commands = List.of("{\"cmd\":\"init\",\"className\":\"fixture.SensorProbe\"}",
                "{\"cmd\":\"start\"}", "{\"cmd\":\"step\"}",
                "{\"cmd\":\"step\",\"inputs\":{\"switch\":true,\"limit\":true,\"pot\":1.25}}",
                "{\"cmd\":\"step\",\"inputs\":{\"limit\":null,\"pot\":3.3}}", "{\"cmd\":\"stop\"}");
        var hardware = new VirtualHardware(file);
        var map = hardware.hardwareMap();
        check(map.tryGet(ColorSensor.class,"laser") == null && map.tryGet(IMU.class,"imu") == null &&
                map.tryGet(GoBildaPinpointDriver.class,"pinpoint") == null, "wrong or stale mapping");
        reject(() -> hardware.unregister("heading"),"built-in");
        hardware.stop();
        var recorded = new ArrayList<JsonObject>();
        try (var session = new Session(Path.of("runtime/fixtures/configure"),file)) {
            for (var cmd : commands) recorded.add(JsonParser.parseString(Main.process(session,cmd)).getAsJsonObject());
        }
        var on = recorded.get(3);
        String telemetry = on.get("telemetry").toString();
        for (String part : List.of("V : 1.25","pressed : 1","LED : true","laser : 60","range : 6","input : true"))
            check(telemetry.contains(part),telemetry);
        check(recorded.get(4).get("telemetry").toString().contains("pressed : 0") &&
              recorded.get(4).get("telemetry").toString().contains("V : 3.3"),"override release");
        check(on.getAsJsonObject("hardware").getAsJsonObject("out").get("high").getAsBoolean(),"digital output");
        check(!recorded.get(5).getAsJsonObject("hardware").getAsJsonObject("light").get("lit").getAsBoolean(),"STOP LED");
        try (var reopened = new Session(Path.of("runtime/fixtures/configure"),file)) {
            for (int i=0; i<commands.size(); ++i) {
                var cmd = JsonParser.parseString(commands.get(i)).getAsJsonObject();
                cmd.add("expected",recorded.get(i));
                Main.process(reopened,cmd.toString());
            }
        }
        System.out.println("PASS FTC SensorProbe, renamed IMU/Pinpoint, digital and analog input replay, LED and SDK optical drivers");
    }

    public static void main(String[] args) throws Exception {
        Path path = Files.createTempFile("studio-p1-", ".json");
        try {
            var p = profile(Path.of(args[0]));
            motion(path,p);
            invalid(path,p);
            additionalDrivers(path,p.deepCopy());
            probe(path,p);
        } finally { Files.deleteIfExists(path); }
    }
}
