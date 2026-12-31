using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed class WheelMount
    {
        public string NodeId,BindingId=null;
        public double RadiusMm;
        internal WheelMount Copy() { return (WheelMount)MemberwiseClone(); }
    }

    internal sealed class DrivetrainConfig
    {
        // Manifests from the first explicit-drive release only supported Mecanum.
        public string Kind="Mecanum";
        public string ChassisId;
        internal bool Differential { get { return Kind=="Differential"; } }
        internal static DrivetrainConfig Create(string kind)
        {
            var config=new DrivetrainConfig { Kind=kind };
            if (config.Differential) config.Wheels=new[]{new WheelMount(),new WheelMount()};
            return config;
        }
        public bool Enabled;
        public WheelMount[] Wheels=Enumerable.Range(0,4).Select(i=>new WheelMount()).ToArray();

        internal DrivetrainConfig Copy()
        {
            return new DrivetrainConfig { Kind=Kind,ChassisId=ChassisId,Enabled=Enabled,Wheels=Wheels.Select(w=>w.Copy()).ToArray() };
        }

        internal void Validate()
        {
            RobotModel.Require((Differential || Kind=="Mecanum") && Wheels!=null && Wheels.Length==(Differential ? 2 : 4) && Wheels.All(w=>w!=null && w.RadiusMm>=0 && w.RadiusMm<=10000),
                Ui.Pick("轮子半径无效","Invalid wheel radius"));
            var selected=Wheels.Where(w=>w.NodeId!=null).ToList();
            RobotModel.Require(selected.Select(w=>w.NodeId).Distinct().Count()==selected.Count,
                Ui.Pick("同一车轮不能重复选用","Each wheel must be distinct"));
        }
    }

    internal sealed partial class RobotModelEditor
    {
        void DriveEdited()
        {
            dirty=true;
            UpdateTitle();
            if (invalid.Count==0) Status(T("未保存","Unsaved"));
        }

        bool drivePanel;
        static string DriveStatus(string state)
        {
            switch (state) {
                case "READY": return T("已启用","Ready");
                case "INCOMPLETE": return T("配置不完整","Incomplete");
                case "DISABLED": return T("已停用","Disabled");
                default: return T("未配置","Unconfigured");
            }
        }

        string CheckDrive()
        {
            var config=draft.Drivetrain;
            if (config.ChassisId==null || !draft.Nodes.Any(n=>n.Id==config.ChassisId))
                return T("选择底盘节点","Select a chassis");
            var centers=new Point3D[config.Wheels.Length];
            for (int i=0;i<config.Wheels.Length;i++) {
                var w=config.Wheels[i];
                if (!draft.Nodes.Any(n=>n.Id==w.NodeId && n.Parent==config.ChassisId) || w.RadiusMm<=0)
                    return T("检查车轮零件和半径","Check wheel parts and radii");
                centers[i]=draft.World(w.NodeId).Transform(new Point3D());
            }
            if (config.Differential) {
                if (Math.Abs(centers[0].X-centers[1].X)>1e-9 || centers[0].Y-centers[1].Y<=1e-9)
                    return T("左右轮须共轴，+Y 向左","Align both wheels on one axle, +Y left");
                return null;
            }
            if (centers[0].X<=centers[1].X || centers[2].X<=centers[3].X ||
                centers[0].Y<=centers[2].Y || centers[1].Y<=centers[3].Y)
                return T("检查轮心位置，+X 向前，+Y 向左","Check centers, +X forward, +Y left");
            return null;
        }

        void InspectDrivetrain()
        {
            var config=draft.Drivetrain;
            if (config==null) {
                ActionButton(properties,T("+ 麦克纳姆底盘","+ Mecanum Drive"),()=>Change(m=>m.Drivetrain=new DrivetrainConfig())).Name="AddDrive";
                ActionButton(properties,T("+ 双轮差速底盘","+ Differential Drive"),()=>Change(m=>m.Drivetrain=DrivetrainConfig.Create("Differential"))).Name="AddDifferential";
                return;
            }
            var state=Caption("");
            state.Name="DriveState";
            properties.Children.Add(state);
            var enabled=new CheckBox { Name="DriveEnabled",Content=config.Differential ? T("启用双轮差速底盘","Enable Differential Drive") : T("启用麦克纳姆底盘","Enable Mecanum Drive"),
                IsChecked=config.Enabled,Margin=new Thickness(3,6,3,6) };
            properties.Children.Add(enabled);
            Action refresh=delegate {
                string issue=CheckDrive();
                state.Text=issue==null ? DriveStatus(config.Enabled ? "READY" : "DISABLED") : DriveStatus("INCOMPLETE")+" · "+issue;
                state.Foreground=issue==null ? Brushes.Teal : Ink("#995100");
                enabled.IsEnabled=config.Enabled || issue==null;
            };
            enabled.Click+=delegate { config.Enabled=enabled.IsChecked==true; DriveEdited(); refresh(); };
            var chassis=draft.Nodes.ToList();
            var choose=Choice(properties,"DriveChassis","Chassis",new[]{T("选择底盘节点","Choose chassis")}.Concat(
                chassis.Select(n=>n.Name+" · "+n.Id.Substring(0,6))).ToArray());
            choose.SelectedIndex=1+chassis.FindIndex(n=>n.Id==config.ChassisId);
            choose.SelectionChanged+=delegate {
                if (choose.SelectedIndex<0) return;
                Change(m=>{
                    m.Drivetrain=DrivetrainConfig.Create(config.Kind);
                    m.Drivetrain.ChassisId=choose.SelectedIndex==0 ? null : chassis[choose.SelectedIndex-1].Id;
                });
            };
            if (choose.SelectedIndex>0) {
                var names=config.Differential ? new[]{T("左轮","Left"),T("右轮","Right")} : new[]{T("左前","Front left"),T("左后","Rear left"),T("右前","Front right"),T("右后","Rear right")};
                var parts=draft.Nodes.Where(n=>n.Parent==config.ChassisId).ToList();
                for (int i=0;i<config.Wheels.Length;i++) {
                    int slot=i;
                    var wheel=config.Wheels[i];
                    properties.Children.Add(Caption(names[i]+" · "+T("车轮","Wheel")));
                    var select=Choice(properties,"Wheel"+i,names[i],new[]{"—"}.Concat(parts.Select(n=>
                        n.Name+" · "+n.Id.Substring(0,6))).ToArray());
                    select.SelectedIndex=1+parts.FindIndex(n=>n.Id==wheel.NodeId);
                    select.SelectionChanged+=delegate {
                        if (select.SelectedIndex<0) return;
                        var part=select.SelectedIndex==0 ? null : parts[select.SelectedIndex-1];
                        Change(m=>{
                            m.Drivetrain.Enabled=false;
                            m.Drivetrain.Wheels[slot]=part==null ? new WheelMount() : new WheelMount { NodeId=part.Id };
                        });
                    };
                    if (select.SelectedIndex<=0) continue;
                    var node=parts[select.SelectedIndex-1];
                    properties.Children.Add(Caption(T("半径 / 轮心 X / Y · mm","Radius / center X / Y · mm")));
                    var fields=new UniformGrid { Columns=3 };
                    properties.Children.Add(fields);
                    DriveValue(fields,"Radius"+i,wheel.RadiusMm,true,v=>wheel.RadiusMm=v,refresh);
                    for (int k=0;k<2;k++) {
                        int axis=k;
                        DriveValue(fields,(k==0 ? "WheelX" : "WheelY")+i,node.Position[k],false,v=>{
                            node.Position[axis]=v;
                            Render(false);
                        },refresh);
                    }
                }
            }
            ActionButton(properties,T("移除底盘配置","Remove drive"),()=>Change(m=>m.Drivetrain=null)).Name="DeleteDrive";
            refresh();
        }

        void DriveValue(Panel row,string name,double value,bool radius,Action<double> apply,Action refresh)
        {
            var box=new TextBox { Name=name,Text=value.ToString("R",CultureInfo.InvariantCulture),Margin=new Thickness(2),Height=30,MinWidth=0 };
            box.TextChanged+=delegate {
                double v;
                if (!Double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out v) ||
                    !(radius ? v>0 && v<=10000 : Math.Abs(v)<=1e7)) {
                    invalid.Add(box);
                    box.Background=Brushes.MistyRose;
                    return;
                }
                invalid.Remove(box);
                box.ClearValue(TextBox.BackgroundProperty);
                apply(v);
                DriveEdited();
                refresh();
            };
            row.Children.Add(box);
        }
    }
}
