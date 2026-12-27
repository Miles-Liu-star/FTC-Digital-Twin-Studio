package fixture;

import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.TeleOp;
import com.qualcomm.robotcore.hardware.CRServo;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.Servo;

@TeleOp(name = "Flywheel wiring", group = "Test")
public final class FlywheelProbe extends OpMode {
    private DcMotorEx flywheel;
    private Servo grip;
    private CRServo roller;

    @Override public void init() {
        flywheel = hardwareMap.get(DcMotorEx.class, "Flywheel");
        hardwareMap.get(DcMotorEx.class, "shooter1");
        DcMotorEx otherHub = hardwareMap.get(DcMotorEx.class, "shooter2");
        grip = hardwareMap.get(Servo.class, "grip");
        roller = hardwareMap.get(CRServo.class, "roller");
        if (flywheel == otherHub || hardwareMap.dcMotor.get("Flywheel") != flywheel ||
                hardwareMap.servo.get("grip") != grip || hardwareMap.crservo.get("roller") != roller)
            throw new IllegalStateException("Inconsistent SDK mappings");
        telemetry.addData("Motor ports", "%d / %d", flywheel.getPortNumber(), otherHub.getPortNumber());
        telemetry.addData("Servo ports", "%d / %d", grip.getPortNumber(), roller.getPortNumber());
        telemetry.addData("Direction", flywheel.getDirection());
        telemetry.update();
    }

    @Override public void loop() {
        if (gamepad1.a) hardwareMap.get(DcMotorEx.class, "missing");
        if (gamepad1.b) hardwareMap.get(Servo.class, "Flywheel");
        flywheel.setPower(0.5);
        grip.setPosition(0.75);
        roller.setPower(-0.25);
        telemetry.addData("Flywheel", flywheel.getCurrentPosition());
        telemetry.update();
    }
}
