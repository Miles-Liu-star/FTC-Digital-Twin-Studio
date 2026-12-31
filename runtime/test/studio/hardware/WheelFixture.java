package studio.hardware;

/** Independent, explicit four-wheel assembly for SDK and collision regressions.
 * Test dimensions only, never installed by the application. */
public final class WheelFixture {
    public static final double RADIUS=48, TICKS=415;
    public static PartWiring.Spec model() {
        var bindings=new PartWiring.Binding[4];
        var wheels=new WheelDrive.Wheel[4];
        String[] names={"lf","lb","rf","rb"};
        for (int i=0;i<4;i++) {
            var name=names[i];
            double x=i%2==0 ? 160 : -160, y=i<2 ? 160 : -160;
            String wheel="wheel-"+i, id="binding-"+i;
            bindings[i]=new PartWiring.Binding(wheel,"DcMotorEx/"+name,"DcMotor",i%2==0 ? -1 : 1,
                    true,id,name,1,false,TICKS);
            wheels[i]=new WheelDrive.Wheel(wheel,id,RADIUS,x,y);
        }
        return new PartWiring.Spec(bindings,new WheelDrive.Spec("base",wheels,true));
    }
}
