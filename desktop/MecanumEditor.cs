using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Controls;
using System.Windows.Media;

namespace Studio
{
    internal sealed partial class RobotModelEditor
    {
        internal static Dictionary<string,double> ProbeLoads(string json)
        {
            var host=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                @"..\PhysicsHost\bin\Release\net10.0\win-x64\PhysicsHost.exe"));
            using (var p=Process.Start(new ProcessStartInfo(host,"contact-probe") {
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true })) {
                p.StandardInput.WriteLine(json);
                p.StandardInput.Close();
                if (!p.WaitForExit(8000)) { p.Kill(); throw new TimeoutException("PhysicsHost"); }
                if (p.ExitCode!=0) throw new InvalidDataException("PhysicsHost · "+p.ExitCode);
                return new JavaScriptSerializer().Deserialize<Dictionary<string,double>>(p.StandardOutput.ReadLine());
            }
        }

        void Parameter(string label,string id,double value,Action<double> set)
        {
            properties.Children.Add(Caption(label));
            Input(properties,value.ToString("R",CultureInfo.InvariantCulture),
                text=>set(Double.Parse(text,NumberStyles.Float,CultureInfo.InvariantCulture)),id);
        }

        void InspectMecanum(RobotNode n)
        {
            var w=n.Wheel;
            var select=Choice(properties,"WheelVariant","goBILDA",new[]{WheelCad.Left+"   Left-Slant",WheelCad.Right+"   Right-Slant"});
            select.SelectedIndex=w.Variant==WheelCad.Left ? 0 : 1;
            select.SelectionChanged+=delegate {
                if (select.SelectedIndex<0) return;
                Change(m=>{
                    var node=m.Find(n.Id);
                    node.Wheel.Set(node,select.SelectedIndex==0 ? WheelCad.Left : WheelCad.Right);
                    foreach (var c in m.Collisions.Bodies.Where(c=>c.NodeId==node.Id && c.Type=="Cylinder" && c.Method=="Auto" && !c.Edited)) {
                        c.Size[2]=node.Wheel.Width;
                        c.Source=CollisionModel.Source(m,node.Id);
                    }
                });
            };
            var checkedAxis=MecanumInstall.Correct(draft,n);
            var check=Caption(checkedAxis ? T("俯视滚子方向正确","Top roller aligned") : T("安装方向错误，请检查型号及旋转","Check variant and rotation"));
            check.Foreground=checkedAxis ? Brushes.Teal : Brushes.Firebrick;
            properties.Children.Add(check);
            properties.Children.Add(Caption(String.Format("{0}\n{1}\n{2} × {3:+0.000;-0.000}°    R {4} mm   W {5:F3} mm\n{6}",
                w.Assembly,w.Source,w.Count,w.Angle,w.Radius,w.Width,
                T("轮轴 Y · 圆柱包络 + 方向摩擦","Axle Y · cylinder envelope + anisotropic friction"))));
            var direction=Choice(properties,"SpinDirection","Rotation",new[]{T("正向  +Y","Forward  +Y"),T("反向  −Y","Reverse  −Y")});
            direction.SelectedIndex=w.Direction==1 ? 0 : 1;
            direction.SelectionChanged+=delegate { w.Direction=direction.SelectedIndex==0 ? 1 : -1; Edited(n); };
            var result=Caption(T("轮地接触 · 未采样","Ground contact · no sample"));
            properties.Children.Add(result);
            ActionButton(properties,T("测量草稿 · 静置 1 秒","Probe draft after 1 s"),async delegate {
                try {
                    var stand=MecanumStand.Build(draft,false,0,0);
                    result.Text="PhysicsHost…";
                    var loads=await Task.Run(()=>ProbeLoads(stand.Json));
                    double load=loads[n.Id];
                    result.Text=(load>0 ? T("采样时接地","Contact at sample") : T("采样时未承载","Unloaded at sample"))+
                        "   "+load.ToString("F2")+" N";
                } catch (Exception e) { result.Text=e.Message; }
            }).Name="ProbeContact";
            properties.Children.Add(Caption(T("标称单轮 207 g · 惯量估算 · 摩擦未标定","Rated 207 g · inertia estimated · uncalibrated friction")));
            Parameter(T("质量 kg","Mass kg"),"WheelMass",w.Mass,x=>w.Mass=x);
            Parameter(T("轮轴惯量 kg·m²","Axial inertia kg·m²"),"WheelInertia",w.Inertia,x=>w.Inertia=x);
            Parameter(T("沿滚子轴摩擦","Axial grip"),"Grip",w.Grip,x=>w.Grip=x);
            Parameter(T("自由滚动方向摩擦","Free rolling friction"),"Free",w.Free,x=>w.Free=x);
            Parameter(T("滚动阻力系数","Rolling resistance"),"Resistance",w.Resistance,x=>w.Resistance=x);
        }

        void InspectChassis(ChassisPhysics p)
        {
            properties.Children.Add(Caption(T("动态盒体 · 尺寸跟随车身，默认质量和惯量为估算值",
                "Dynamic box follows body dimensions. Default mass and inertia estimated.")));
            Parameter(T("底盘质量 kg","Chassis mass kg"),"ChassisMass",p.Mass,x=>p.Mass=x);
            Triple(T("质心偏移 mm","Center of mass mm"),p.Center);
            properties.Children.Add(Caption(T("主惯量 kg·m² · 三项全零时自动估算","Principal inertia kg·m² · all zeros for automatic")));
            Input(properties,String.Join(", ",p.Inertia.Select(x=>x.ToString("R",CultureInfo.InvariantCulture))),
                v=>p.Inertia=v.Split(',').Select(x=>Double.Parse(x,NumberStyles.Float,CultureInfo.InvariantCulture)).ToArray(),"PrincipalInertia");
        }
    }
}
