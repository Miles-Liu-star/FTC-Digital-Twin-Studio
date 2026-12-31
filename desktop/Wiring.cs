using System;
using System.Linq;

namespace Studio
{
    internal static class Wiring
    {
        internal static bool Matches(ActuatorBinding b,RobotDevice device)
        {
            return device!=null && b.DeviceId==device.Id && (b.Motor ? device.Kind=="Motor" : device.Kind==b.DeviceType);
        }

        internal static void Migrate(ActuatorBinding binding,RobotDevice device)
        {
            if (binding.Wired || !Matches(binding,device) || binding.HardwareName==null) return;
            if (binding.Motor) {
                object value;
                if (device.Details.TryGetValue("ticksPerRevolution",out value) && value!=null)
                    binding.TicksPerRevolution=Convert.ToDouble(value);
                if (device.Direction=="REVERSE") binding.Direction*=-1;
            }
            binding.Wired=true;
        }

        internal static int Resolve(RobotModel model,RobotProfile profile)
        {
            // Project a model onto the active profile by stable ID. Merely switching
            // configurations must never erase another configuration's saved data.
            int missing=model.Bindings.RemoveAll(b=>b.HardwareName==null ||
                !profile.Devices.Any(d=>Matches(b,d) && d.Hub!=null && d.Port.HasValue));
            foreach (var b in model.Bindings) {
                var device=profile.Devices.SingleOrDefault(d=>Matches(b,d));
                b.HardwareName=device.Name;
                Migrate(b,device);
            }
            SyncWheels(model);
            return missing;
        }

        internal static void SyncWheels(RobotModel model)
        {
            if (model.Drivetrain==null) return;
            foreach (var wheel in model.Drivetrain.Wheels) {
                var motor=model.Bindings.SingleOrDefault(b=>b.Motor && b.Enabled && b.NodeId==wheel.NodeId);
                wheel.BindingId=motor==null ? null : motor.Id;
            }
        }

        internal static ActuatorBinding Connect(RobotModel model,RobotDevice device,RobotNode part)
        {
            RobotModel.Require(part!=null && part.Parent!=null && model.Nodes.Contains(part),
                Ui.Pick("请选择模型中的零件。","Select a model part."));
            RobotModel.Require(device!=null && device.Hub!=null && device.Port.HasValue &&
                (device.Kind=="Motor" || device.Bank=="Servo"),Ui.Pick("请先选择已配置的驱动端口。","Choose a configured actuator first."));
            RobotModel.Require(!model.Bindings.Any(b=>b.NodeId==part.Id || b.DeviceId==device.Id),
                Ui.Pick("该端口或零件已有连接，请先断开。","Disconnect the existing link first."));
            var link=DefaultBinding(part,device.Kind=="Motor" ? "DcMotorEx" : device.Kind,device.Id,device.Name);
            Migrate(link,device);
            link.Validate();
            model.Bindings.Add(link);
            SyncWheels(model);
            return link;
        }

        internal static ActuatorBinding DefaultBinding(RobotNode part,string type,string deviceId,string hardwareName)
        {
            return new ActuatorBinding {
                Id=Guid.NewGuid().ToString("N"),HardwareName=hardwareName,NodeId=part.Id,DeviceId=deviceId,DeviceType=type
            };
        }
    }
}
