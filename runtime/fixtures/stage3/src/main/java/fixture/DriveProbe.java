package fixture;

import com.qualcomm.robotcore.eventloop.opmode.OpMode;
import com.qualcomm.robotcore.eventloop.opmode.TeleOp;
import com.qualcomm.robotcore.hardware.DcMotorEx;
import com.qualcomm.robotcore.hardware.DcMotor;
import org.firstinspires.ftc.robotcore.external.navigation.CurrentUnit;

@TeleOp(name="Stage 3 Drive Probe",group="Test")
public final class DriveProbe extends OpMode {
    private final DcMotorEx[] motors = new DcMotorEx[4];
    @Override public void init() {
        int i = 0;
        for (String name : new String[]{"lf","lb","rf","rb"}) {
            var m = hardwareMap.get(DcMotorEx.class,name);
            m.setDirection(i%2==0 ? DcMotor.Direction.REVERSE : DcMotor.Direction.FORWARD);
            m.setZeroPowerBehavior(DcMotor.ZeroPowerBehavior.BRAKE);
            motors[i++] = m;
        }
    }
    @Override public void loop() {
        for (int i=0;i<4;i++) {
            var m = motors[i];
            if (gamepad1.a) m.setMode(DcMotor.RunMode.STOP_AND_RESET_ENCODER);
            else if (gamepad1.b) {
                m.setTargetPosition(150);
                m.setTargetPositionTolerance(4);
                m.setMode(DcMotor.RunMode.RUN_TO_POSITION);
                m.setPower(.4);
            } else if (gamepad1.x) {
                m.setMode(DcMotor.RunMode.RUN_USING_ENCODER);
                m.setVelocity(550);
            }
            else if (gamepad1.y) m.setMotorDisable();
            else {
                m.setMode(DcMotor.RunMode.RUN_WITHOUT_ENCODER);
                boolean coast = gamepad1.left_bumper || (gamepad1.right_bumper && i==0);
                m.setZeroPowerBehavior(coast ? DcMotor.ZeroPowerBehavior.FLOAT : DcMotor.ZeroPowerBehavior.BRAKE);
                m.setPower(gamepad1.dpad_down ? 0 : .38 + (i<2 ? -.13 : .13));
            }
            telemetry.addData(motors[i].getDirection().name()+" "+i,"%d ticks / %.1f tps / %.2f A / busy %s",
                    m.getCurrentPosition(),m.getVelocity(),m.getCurrent(CurrentUnit.AMPS),m.isBusy());
        }
    }
}
