using System;
using System.Linq;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed class ActuatorBinding
    {
        public string Id,HardwareName;
        public int EncoderDirection=1;
        public string NodeId,DeviceId,DeviceType;
        public int Direction=1;
        // An explicit empty resolution differs from a pre-wiring manifest.
        public bool Wired=false;
        public double? TicksPerRevolution=null;
        public bool Enabled=true;

        internal bool Motor { get { return DeviceType=="DcMotor" || DeviceType=="DcMotorEx"; } }
        internal ActuatorBinding Copy() { return (ActuatorBinding)MemberwiseClone(); }

        internal void Validate()
        {
            RobotModel.Require((!TicksPerRevolution.HasValue || TicksPerRevolution>0 && TicksPerRevolution<=Double.MaxValue) && !String.IsNullOrWhiteSpace(Id) && (!Enabled || !String.IsNullOrWhiteSpace(HardwareName)) &&
                (EncoderDirection==1 || EncoderDirection==-1) && !String.IsNullOrWhiteSpace(DeviceId) && DeviceId.Length<=256 &&
                (Direction==1 || Direction==-1) && (Motor || DeviceType=="Servo" || DeviceType=="CRServo"),
                Ui.Pick("驱动类型或方向无效","Invalid actuator type or direction"));
        }
    }

    internal static class WiringProtocol
    {
        internal static object Encode(RobotModel model)
        {
            if (model==null || model.Bindings.Count==0 && model.Drivetrain==null) return null;
            var bindings=model.Bindings.Select(b=>new { id=b.Id,nodeId=b.NodeId,hardwareName=b.HardwareName,
                deviceId=b.DeviceId,deviceType=b.DeviceType,encoderDirection=b.EncoderDirection,direction=b.Direction,
                wired=b.Wired,ticksPerRevolution=b.TicksPerRevolution,enabled=b.Enabled }).ToArray();
            var config=model.Drivetrain;
            var drivetrain=config==null ? null : new { kind=config.Kind,chassisId=config.ChassisId,enabled=config.Enabled,
                wheels=config.Wheels.Select(w=>{
                    var part=model.Nodes.FirstOrDefault(n=>n.Id==w.NodeId && n.Parent==config.ChassisId);
                    var center=part==null ? new Point3D() : model.World(part.Id).Transform(new Point3D());
                    return new { nodeId=part==null ? null : part.Id,bindingId=w.BindingId,radiusMm=w.RadiusMm,
                        xMm=center.X*1000,yMm=center.Y*1000 };
                }).ToArray() };
            // The validated Stage 2 assembly travels with INIT and replay recordings.
            string rig=null;
            if (config!=null && config.Enabled && config.Kind=="Mecanum" &&
                config.Wheels.Any(w=>model.Nodes.Any(n=>n.Id==w.NodeId && n.Kind=="Mecanum")) &&
                model.Nodes.Any(n=>n.Physics!=null))
                rig=MecanumStand.Build(model,false,0,0).Json;
            return new { bindings,drivetrain,rig };
        }
    }
}
