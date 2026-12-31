package fixture;

import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.TeleOp;
import com.qualcomm.robotcore.hardware.CRServo;
import com.qualcomm.robotcore.hardware.DcMotor;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.Servo;

/** Connect devices to model parts in Hardware Wiring. All three channels use gamepad 1. */
@TeleOp(name = "Stage 3 Bench", group = "Test")
public final class Stage3Bench extends OpMode {
    private Servo servo;
    private DcMotorEx motor;
    private CRServo roller;

    @Override public void init() {
        servo = hardwareMap.get(Servo.class, "testServo");
        motor = hardwareMap.get(DcMotorEx.class, "testMotor");
        roller = hardwareMap.get(CRServo.class, "testCRServo");
        motor.setZeroPowerBehavior(DcMotor.ZeroPowerBehavior.BRAKE);
        telemetry.addLine("Gamepad 1 | Servo LX | Motor LY | CRServo RY");
    }

    @Override public void loop() {
        servo.setPosition((gamepad1.left_stick_x + 1.0) / 2);
        motor.setPower(-gamepad1.left_stick_y);
        roller.setPower(-gamepad1.right_stick_y);

        telemetry.addData("testServo (LX)", "%.3f", servo.getPosition());
        telemetry.addData("testMotor (LY)", "%.2f | %d ticks | %.1f ticks/s",
                motor.getPower(), motor.getCurrentPosition(), motor.getVelocity());
        telemetry.addData("testCRServo (RY)", "%.2f", roller.getPower());
    }

    @Override public void stop() {
        motor.setPower(0);
        roller.setPower(0);
    }
}
