using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace Studio
{
    internal sealed partial class WiringStudio
    {
        internal sealed class Port
        {
            internal string Bank,Key;
            internal int Index;
            internal Point3D Anchor;
            internal RobotDevice Device;
            internal string Label { get { return Bank+" "+Index; } }
        }

        readonly List<Port> ports=new List<Port>();
        readonly Dictionary<string,Point3D> centers=new Dictionary<string,Point3D>();
        readonly Dictionary<Model3D,string> hits=new Dictionary<Model3D,string>();
        readonly Canvas overlay=new Canvas { IsHitTestVisible=false,ClipToBounds=true };
        readonly Dictionary<ActuatorBinding,Line> lines=new Dictionary<ActuatorBinding,Line>();
        RobotProfile configuration;
        internal IEnumerable<RobotDevice> Devices { get { return configuration.Devices; } }
        Port start,hover;
        string pointed;
        internal ActuatorBinding Selected;
        internal bool Dirty;
        partial void InspectLink();

        void SetupPicking(RobotProfile profile)
        {
            configuration=profile;
            RenderRobot(true);
            Grid.SetColumnSpan(overlay,2);
            views.Children.Add(overlay);
            overlay.Loaded+=delegate { Draw(); };
            overlay.SizeChanged+=delegate { Draw(); };
            LeftView.CameraChanged+=Draw;
            RightView.CameraChanged+=Draw;
            foreach (var view in new[]{LeftView,RightView}) {
                Point down=new Point();
                bool drag=false;
                view.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e) { down=e.GetPosition(view); drag=false; };
                view.MouseMove+=delegate(object sender,MouseEventArgs e) {
                    var p=e.GetPosition(view);
                    if (view.IsMouseCaptured) { if ((p-down).Length>3) drag=true; return; }
                    Pick(view,p,false);
                };
                view.MouseLeave+=delegate { Hover(null,null); };
                view.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e) {
                    var p=e.GetPosition(view);
                    if (!drag && (p-down).Length<=3) Pick(view,p,true);
                };
            }
            KeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key==Key.Escape) SelectLink(null);
            };
        }

        // Coordinates measured on the two STEP assemblies, mm. A paired sensor
        // socket has two distinct channel targets. Encoder + power share a motor.
        void SwitchHub(RobotHub hub)
        {
            ports.Clear();
            hover=null;
            foreach (string bank in new[]{"Motor","Servo","I2C","Digital","AnalogInput"}) {
                for(int i=0;i<SensorCatalog.Count(bank);i++) {
                    double x,y;
                    switch(bank) {
                        case "Motor": x=-64; y=16-14*i; break;
                        case "Servo": x=-39.46+10.16*i; y=-43; break;
                        case "I2C": x=56; y=13.55-5*i; break;
                        case "Digital": x=i%2==0 ? 53.5 : 58.5; y=-7.95-5*(i/2); break;
                        default: x=i%2==0 ? 53.5 : 58.5; y=-29.45-5*(i/2); break;
                    }
                    var device=configuration.Devices.FirstOrDefault(d=>d.Hub==hub && d.Bank==bank && d.Port==i);
                    ports.Add(new Port { Bank=bank,Index=i,Key=hub.Id+"/"+bank+"/"+i,Device=device,
                        Anchor=new Point3D(x/1000,y/1000,bank=="Motor" ? .0185 : bank=="Servo" ? .016 : .0136) });
                }
            }
            SelectLink(null);
        }

        void RenderRobot(bool fit=false)
        {
            centers.Clear();
            hits.Clear();
            RightView.Display(RobotScene.Build(Model,pointed ?? (Selected==null ? null : Selected.NodeId),hits,centers),fit);
        }

        internal Point Anchor(string id)
        {
            Point3D anchor;
            return RightView.Project(centers.TryGetValue(id,out anchor) ? anchor : Model.World(id).Transform(new Point3D()));
        }

        internal string PartAt(Point p)
        {
            var hit=VisualTreeHelper.HitTest(RightView.View,p) as RayMeshGeometry3DHitTestResult;
            string id;
            if (hit==null || !hits.TryGetValue(hit.ModelHit,out id)) return null;
            return id;
        }

        internal Port PortAt(Point p)
        {
            return ports.OrderBy(port=>(p-LeftView.Project(port.Anchor)).LengthSquared)
                .FirstOrDefault(port=>(p-LeftView.Project(port.Anchor)).Length<=11);
        }

        ActuatorBinding Link(Port p)
        {
            return p==null || p.Device==null ? null : Model.Bindings.FirstOrDefault(b=>Wiring.Matches(b,p.Device));
        }

        void Hover(Port port,string id)
        {
            if (hover==port && pointed==id) return;
            hover=port;
            if (pointed!=id) { pointed=id; RenderRobot(); }
            if (port!=null) {
                var b=Link(port);
                status.Text=Hubs.SelectedItem+"  /  "+port.Label+"  ·  "+
                    (port.Device==null ? T("未配置","Unconfigured") : port.Device.Name+"  ·  "+
                    (b==null ? T("未连接","Disconnected") : "→ "+Model.Find(b.NodeId).Name));
            } else if (id!=null) {
                var b=Model.Bindings.FirstOrDefault(v=>v.NodeId==id);
                status.Text=Model.Find(id).Name+"   ·   "+(b==null ? T("未连接","Disconnected") : b.HardwareName);
            }
            Draw();
        }

        internal void Pick(RobotPreview view,Point p,bool click)
        {
            var port=view==LeftView ? PortAt(p) : null;
            string id=view==RightView ? PartAt(p) : null;
            Hover(port,id);
            if (!click) return;
            if (port!=null) {
                SelectLink(Link(port));
                if (Selected!=null) return;
                if (port.Device==null || port.Bank!="Motor" && port.Bank!="Servo") {
                    status.Text=port.Label+" · "+T("请选择已配置电机或舵机的端口。","Select a configured motor or servo port.");
                    return;
                }
                start=port;
                status.Text=port.Label+" · "+port.Device.Name+"  →  "+T("点击右侧零件","Click a part on the right");
                Draw();
                return;
            }
            if (start==null || id==null) {
                var point=view.TranslatePoint(p,overlay);
                foreach (var pair in lines) {
                    var line=pair.Value;
                    var a=new Point(line.X1,line.Y1);
                    var v=new Point(line.X2,line.Y2)-a;
                    double t=Vector.Multiply(point-a,v)/Math.Max(1,v.LengthSquared);
                    if ((point-(a+v*Math.Max(0,Math.Min(1,t)))).Length<=6) { SelectLink(pair.Key); return; }
                }
            }
            if (id==null) { SelectLink(null); return; }
            if (start==null) {
                SelectLink(Model.Bindings.FirstOrDefault(b=>b.NodeId==id));
                return;
            }
            try {
                var b=Wiring.Connect(Model,start.Device,Model.Find(id));
                Dirty=true;
                SelectLink(b);
            } catch(Exception ex) { status.Text=ex.Message; }
        }

        internal void SelectLink(ActuatorBinding b)
        {
            start=null;
            Selected=b;
            status.Text=b==null ? T("选择左侧端口，再点击右侧零件。","Choose a port, then click a part.") :
                b.HardwareName+"   →   "+Model.Find(b.NodeId).Name;
            InspectLink();
            RenderRobot();
            Draw();
        }

        void Dot(Point p,double r,Brush color,string label=null)
        {
            var mark=new Border { Width=2*r,Height=2*r,CornerRadius=new CornerRadius(r),
                BorderThickness=new Thickness(1),BorderBrush=Brushes.White,Background=color };
            if (label!=null) mark.Child=new TextBlock { Text=label,Foreground=Brushes.White,FontSize=11,
                FontWeight=FontWeights.Bold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
            Canvas.SetLeft(mark,p.X-r);
            Canvas.SetTop(mark,p.Y-r);
            overlay.Children.Add(mark);
        }

        static bool Inside(RobotPreview v,Point p)
        {
            return p.X>=0 && p.Y>=0 && p.X<v.ActualWidth && p.Y<v.ActualHeight;
        }

        void Draw()
        {
            if (!overlay.IsLoaded || LeftView.ActualWidth==0) return;
            overlay.Children.Clear();
            lines.Clear();
            foreach(var b in Model.Bindings.OrderBy(x=>x==Selected)) {
                var p=Anchor(b.NodeId);
                if (!Inside(RightView,p)) continue;
                var end=RightView.TranslatePoint(p,overlay);
                var color=Selected==b ? Brushes.DarkOrange : b.Enabled ? Brushes.Turquoise : Brushes.Gray;
                var port=ports.FirstOrDefault(t=>Link(t)==b);
                if (port!=null && Inside(LeftView,LeftView.Project(port.Anchor))) {
                    var a=LeftView.TranslatePoint(LeftView.Project(port.Anchor),overlay);
                    var line=new Line { X1=a.X,Y1=a.Y,X2=end.X,Y2=end.Y,Stroke=color,StrokeThickness=Selected==b ? 3 : 2 };
                    lines.Add(b,line);
                    overlay.Children.Add(line);
                }
                Dot(end,6,color);
            }
            foreach(var port in ports.OrderBy(t=>t==hover)) {
                var p=LeftView.Project(port.Anchor);
                if (!Inside(LeftView,p)) continue;
                var link=Link(port);
                bool hot=hover==port || start==port || link!=null && Selected==link;
                bool actuator=port.Bank=="Motor" || port.Bank=="Servo";
                var ink=hot ? Brushes.DarkOrange : link!=null ? Brushes.Teal : port.Device==null ? Brushes.SlateGray : Brushes.RoyalBlue;
                Dot(LeftView.TranslatePoint(p,overlay),hot ? 11 : actuator ? 9 : 4,ink,actuator ? port.Index.ToString() : null);
            }
        }
    }
}
