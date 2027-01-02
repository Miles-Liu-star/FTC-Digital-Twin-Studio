using System;
using System.Linq;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed class ShaftInfo
    {
        public string Id { get; set; }
        public string Role { get; set; }
        public string Name { get; set; }
        public double Angle { get; set; }
        public double Ticks { get; set; }
        public double Command { get; set; }
        public double Rpm { get; set; }
        public double Torque { get; set; }
        public double Current { get; set; }
        public double Spin { get; set; }
        public double Load { get; set; }
        public double Slip { get; set; }
        public double Friction { get; set; }
        public bool Brake { get; set; }
        public bool Enabled { get; set; }

        internal string Describe(int encoder,double power)
        {
            return String.Format("{0}  P {1:F2}  {2}  #{3}\n{4:F0} rpm  {5:F2} Nm  {6:F2} A\nW {7:F0} rpm  {8:F1} rad/s\n{9} {10:F1} N  F {11:F1} N\nSlip {12:F2} m/s",
                Name,power,!Enabled ? "OFF" : Brake ? "BRAKE" : "FLOAT",encoder,Rpm,Torque,Current,
                Spin*30/Math.PI,Spin,Load>0 ? "ON" : "AIR",Load,Friction,Slip);
        }
    }

    internal sealed class PieceInfo
    {
        public string Id { get; set; }
        public Quaternion Rotation { get; set; }
        public string State { get; set; }
        public Vector3D Position { get; set; }
        public Vector3D Velocity { get; set; }
        public double Radius { get; set; }
    }

    internal sealed class DriveInfo
    {
        public PieceInfo[] pieces { get; set; }
        public ShaftInfo[] axes { get; set; }
        public long ms { get; set; }
        public int contacts { get; set; }
        public double mass { get; set; }
        public Vector3D position { get; set; }
        public Vector3D velocity { get; set; }
        public Vector3D angular { get; set; }
        public Quaternion rotation { get; set; }
        public double yaw { get; set; }
        public ShaftInfo[] motors { get; set; }

        internal string Describe(Reply reply)
        {
            return String.Format("Bepu · {0} ms · {1:F2} kg · {2} {3}\nXYZ {4:F3} / {5:F3} / {6:F3} m · {7:F1}°\nv {8:F3} m/s · ωz {9:F2} rad/s\n",
                ms,mass,contacts,Ui.Pick("接触点","contacts"),position.X,position.Y,position.Z,
                yaw*180/Math.PI,velocity.Length,angular.Z) +
                String.Join("\n",motors.Select(m=>m.Describe(reply.hardware[m.Name].encoder,m.Command))) +
                (axes==null ? "" : String.Concat(axes.Where(a=>a.Role!="Follower").Select(a=>
                    String.Format("\n{0}  {1:F0} rpm  {2:F2} A",a.Role,a.Rpm,Math.Abs(a.Current))))) +
                (pieces==null ? "" : String.Concat(pieces.Select(p=>String.Format("\n{0}  {1:F2} m/s",p.State,p.Velocity.Length))));
        }
    }
}
