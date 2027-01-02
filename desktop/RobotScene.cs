using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal static class RobotScene
    {
        static readonly MeshGeometry3D box=Box(), cylinder=Round(false), sphere=Round(true);

        internal static MeshGeometry3D Primitive(string kind)
        {
            switch (kind) {
                case "Box": return box;
                case "Sphere": return sphere;
                case "Cylinder": return cylinder;
                default: throw new ArgumentException("Unknown primitive " + kind);
            }
        }

        internal static Model3D Visual(RobotModel model)
        {
            var visual=Build(model,null);
            RobotModel.Require(!visual.Bounds.IsEmpty,Ui.Pick("此模型没有可见几何体","This model has no visible geometry"));
            return visual;
        }

        internal static Model3DGroup Build(RobotModel model,string selection,Dictionary<Model3D,string> hits=null,
            Dictionary<string,Point3D> centers=null)
        {
            var children=model.Nodes.ToLookup(n=>n.Parent);
            var materials=new Dictionary<string,Material>();
            Func<RobotNode,bool,Model3DGroup> visit=null;
            visit=(n,highlight)=>{
                var group=new Model3DGroup { Transform=new MatrixTransform3D(n.Local()) };
                if (!n.Visible) return group;
                highlight |= n.Id==selection;
                if (n.Kind!="Group" && n.Kind!="Root") {
                    Material material;
                    string key=n.Color+(highlight ? "+" : "");
                    if (!materials.TryGetValue(key,out material)) {
                        var m=new MaterialGroup();
                        var color=(Color)ColorConverter.ConvertFromString(n.Color);
                        if (highlight) {
                            color=Color.FromArgb(color.A,(byte)((color.R+510)/3),(byte)((color.G+370)/3),(byte)((color.B+64)/3));
                            m.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(color.A,75,45,0))));
                        }
                        m.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
                        m.Freeze(); material=m;
                        materials.Add(key,m);
                    }
                    if (n.Kind=="Mecanum") n.Wheel.Cad.Draw(group,material,highlight);
                    else if (n.Kind=="Mesh") {
                        foreach (var mesh in model.Assets[n.Asset].Batches)
                            group.Children.Add(new GeometryModel3D(mesh,material) { BackMaterial=material });
                    } else {
                        double w=n.Size[0]/1000, d=n.Kind=="Box" ? n.Size[1]/1000 : w, h=n.Kind=="Sphere" ? w : n.Size[2]/1000;
                        group.Children.Add(new GeometryModel3D(n.Kind=="Box" ? box : n.Kind=="Sphere" ? sphere : cylinder,material) {
                            Transform=new ScaleTransform3D(w,d,h), BackMaterial=material });
                    }
                }
                if (hits!=null) foreach (var item in group.Children) hits.Add(item,n.Id);
                if (centers!=null && n.Parent!=null && !group.Bounds.IsEmpty) {
                    var bounds=group.Bounds;
                    var center=new Point3D(bounds.X+bounds.SizeX/2,bounds.Y+bounds.SizeY/2,bounds.Z+bounds.SizeZ/2);
                    centers[n.Id]=model.World(n.Parent).Transform(center);
                }
                foreach (var child in children[n.Id]) group.Children.Add(visit(child,highlight));
                return group;
            };
            var scene=visit(model.Root,false);
            scene.Freeze();
            return scene;
        }

        static void Face(MeshGeometry3D mesh,int a,int b,int c)
        {
            mesh.TriangleIndices.Add(a); mesh.TriangleIndices.Add(b); mesh.TriangleIndices.Add(c);
        }

        static MeshGeometry3D Box()
        {
            var mesh=new MeshGeometry3D();
            foreach (int i in new[]{0,2,3,1,4,5,7,6,0,1,5,4,2,6,7,3,0,4,6,2,1,3,7,5})
                mesh.Positions.Add(new Point3D(i%2-.5,(i/2)%2-.5,i/4-.5));
            for (int i=0;i<24;i+=4) { Face(mesh,i,i+1,i+2); Face(mesh,i,i+2,i+3); }
            mesh.Freeze();
            return mesh;
        }

        // Unit diameter and height. Split the cylinder caps for a sharp rim.
        static MeshGeometry3D Round(bool ball)
        {
            const int slices=32;
            int rings=ball ? 16 : 1;
            var mesh=new MeshGeometry3D();
            for (int j=0;j<=rings;j++) {
                double latitude=Math.PI*(j/(double)rings-.5);
                double radius=ball ? .5*Math.Cos(latitude) : .5;
                for (int i=0;i<slices;i++) {
                    double angle=2*Math.PI*i/slices;
                    mesh.Positions.Add(new Point3D(radius*Math.Cos(angle),radius*Math.Sin(angle),.5*Math.Sin(latitude)));
                    if (j==0) continue;
                    int a=(j-1)*slices+i,b=(j-1)*slices+(i+1)%slices;
                    if (!ball || j>1) Face(mesh,a,b,a+slices);
                    if (!ball || j<rings) Face(mesh,b,b+slices,a+slices);
                }
            }
            if (!ball) {
                for (int i=0;i<2*slices;i++) mesh.Positions.Add(mesh.Positions[i]);
                for (int i=1;i<slices-1;i++) {
                    int a=2*slices,b=3*slices;
                    Face(mesh,a,a+i+1,a+i); Face(mesh,b,b+i,b+i+1);
                }
            }
            mesh.Freeze();
            return mesh;
        }

        internal static Model3DGroup Axes()
        {
            var axes=new Model3DGroup();
            var colors=new[]{Colors.IndianRed,Colors.LightGreen,Colors.DeepSkyBlue};
            for (int i=0;i<3;i++) {
                var m=Matrix3D.Identity;
                m.Scale(new Vector3D(i==0 ? 1 : .014,i==1 ? 1 : .014,i==2 ? 1 : .014));
                m.Translate(new Vector3D(i==0 ? .5 : 0,i==1 ? .5 : 0,i==2 ? .5 : 0));
                axes.Children.Add(new GeometryModel3D(box,new DiffuseMaterial(new SolidColorBrush(colors[i]))) { Transform=new MatrixTransform3D(m) });
            }
            axes.Freeze();
            return axes;
        }
    }

    // Only the selected wheels spin. Chassis motion and collision use robot-local geometry.
    internal sealed class WheelVisual
    {
        internal readonly Model3DGroup Root;
        readonly Dictionary<string,AxisAngleRotation3D> spins=new Dictionary<string,AxisAngleRotation3D>();

        internal WheelVisual(RobotModel model,Model3DGroup source)
        {
            var config=model.Drivetrain;
            var children=model.Nodes.ToLookup(n=>n.Parent);
            var wheels=new HashSet<string>(config.Wheels.Where(w=>w.BindingId!=null).Select(w=>w.NodeId));
            var branch=new HashSet<string>();
            for (string id=config.ChassisId;id!=null;id=model.Find(id).Parent) branch.Add(id);
            foreach (var n in model.Nodes.Where(n=>n.Part!=null && n.Part.Role!=null)) {
                wheels.Add(n.Id);
                for (string id=n.Parent;id!=null;id=model.Find(id).Parent) branch.Add(id);
            }
            Func<RobotNode,Model3DGroup,Model3DGroup> visit=null;
            visit=(node,original)=>{
                if (!node.Visible || !branch.Contains(node.Id) && !wheels.Contains(node.Id)) return original;
                var group=new Model3DGroup { Transform=original.Transform };
                if (wheels.Contains(node.Id)) {
                    var spin=new AxisAngleRotation3D(new Vector3D(0,node.Kind=="Mecanum" ? node.Wheel.Direction : 1,0),0);
                    spins.Add(node.Id,spin);
                    var transforms=new Transform3DGroup();
                    transforms.Children.Add(original.Transform);
                    transforms.Children.Add(new RotateTransform3D(spin,original.Transform.Transform(new Point3D())));
                    group.Transform=transforms;
                }
                using (var parts=children[node.Id].GetEnumerator()) {
                    foreach (var child in original.Children)
                        group.Children.Add(child is Model3DGroup && parts.MoveNext() ?
                            visit(parts.Current,(Model3DGroup)child) : child);
                }
                return group;
            };
            Root=visit(model.Root,source);
        }

        internal void Update(Dictionary<string,double> outputs,ShaftInfo[] axes=null)
        {
            if (axes!=null) foreach (var a in axes) {
                AxisAngleRotation3D rotation;
                if (spins.TryGetValue(a.Id,out rotation)) rotation.Angle=a.Angle*180/Math.PI%360;
            }
            foreach (var spin in spins) {
                if (axes!=null && axes.Any(a=>a.Id==spin.Key)) continue;
                double value;
                spin.Value.Angle=outputs!=null && outputs.TryGetValue(spin.Key,out value) ? value%360 : 0;
            }
        }
    }

    internal sealed class RobotPreview : Grid
    {
        readonly PerspectiveCamera camera=new PerspectiveCamera { FieldOfView=46 };
        readonly TextBlock dimensions=new TextBlock { Foreground=Brushes.White, Margin=new Thickness(14,16,115,0),
            VerticalAlignment=VerticalAlignment.Top, TextWrapping=TextWrapping.Wrap, IsHitTestVisible=false };
        readonly ModelVisual3D model=new ModelVisual3D(), axes=new ModelVisual3D { Content=RobotScene.Axes() };
        readonly ModelVisual3D colliders=new ModelVisual3D(), selection=new ModelVisual3D();
        Rect3D visibleBounds=Rect3D.Empty;
        Point last;
        Point3D target;
        Vector3D right,up;
        double azimuth=-.95, elevation=.48, distance=1;
        readonly bool thumbnail,hubView;
        bool pan, fitting=true;

        internal event Action CameraChanged;
        internal readonly Viewport3D View=new Viewport3D { IsHitTestVisible=false };
        internal PerspectiveCamera Lens { get { return camera; } }
        internal RobotPreview(bool thumbnail=false,bool wiring=false,bool hub=false)
        {
            this.thumbnail=thumbnail;
            hubView=hub;
            Background=new SolidColorBrush(Color.FromRgb(20,34,56));
            ClipToBounds=true;
            var viewport=View;
            viewport.Camera=camera;
            if (hub) { azimuth=-Math.PI/2; elevation=1.38; }
            Children.Add(viewport);
            var lights=new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(105,112,127)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(220,224,230),new Vector3D(.28,.55,-1)));
            viewport.Children.Add(new ModelVisual3D { Content=lights });
            if (!thumbnail && !wiring) viewport.Children.Add(axes);
            viewport.Children.Add(model);
            if (thumbnail) return;
            lights.Freeze();
            foreach (var layer in new[]{colliders,selection}) {
                var overlay=new Viewport3D { Camera=camera,IsHitTestVisible=false };
                overlay.Children.Add(new ModelVisual3D { Content=lights });
                overlay.Children.Add(layer);
                Children.Add(overlay);
            }
            if (!wiring) Children.Add(dimensions);
            var fit=new Button { Content=Ui.Pick("适应模型","Fit model"),HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(10) };
            fit.Click+=delegate { Fit(); };
            Children.Add(fit);
            if (!wiring) Children.Add(new TextBlock { Foreground=Brushes.White,Margin=new Thickness(12),VerticalAlignment=VerticalAlignment.Bottom,
                IsHitTestVisible=false,TextWrapping=TextWrapping.Wrap,
                Text=Ui.Pick("X 红 · 前    Y 绿 · 左    Z 蓝 · 上\n左键旋转   右键平移   滚轮缩放   金色高亮选中部分",
                    "X red · forward    Y green · left    Z blue · up\nLeft orbit   Right pan   Wheel zoom   Gold selection") });
            SizeChanged+=delegate { if (fitting) Fit(); };
            MouseDown+=delegate(object sender,MouseButtonEventArgs e) {
                if (e.ChangedButton!=MouseButton.Left && e.ChangedButton!=MouseButton.Right) return;
                pan=e.ChangedButton==MouseButton.Right;
                last=e.GetPosition(this); CaptureMouse();
            };
            MouseUp+=delegate { ReleaseMouseCapture(); };
            MouseMove+=delegate(object sender,MouseEventArgs e) {
                if (!IsMouseCaptured) return;
                var p=e.GetPosition(this);
                var delta=p-last;
                last=p;
                Drag(delta,pan);
            };
            MouseWheel+=delegate(object sender,MouseWheelEventArgs e) {
                fitting=false;
                distance=Math.Max(.0001,Math.Min(1e7,distance*Math.Pow(.86,e.Delta/120.0)));
                Camera();
            };
            Fit();
        }

        internal void Drag(Vector delta,bool panView)
        {
            fitting=false;
            if (panView) target+=(up*delta.Y-right*delta.X)*(distance*.849/Math.Max(1,ActualWidth));
            else {
                azimuth-=delta.X*.007;
                elevation=Math.Max(-Math.PI/2,Math.Min(Math.PI/2,elevation+delta.Y*.007));
            }
            Camera();
        }

        internal Point Project(Point3D anchor)
        {
            var v=anchor-camera.Position;
            double depth=Vector3D.DotProduct(v,camera.LookDirection);
            if (depth<=camera.NearPlaneDistance) return new Point(-1000,-1000);
            double f=ActualWidth/(2*depth*Math.Tan(camera.FieldOfView*Math.PI/360));
            return new Point(ActualWidth/2+f*Vector3D.DotProduct(v,right),ActualHeight/2-f*Vector3D.DotProduct(v,up));
        }

        internal void Display(Model3D scene,bool fit,Model3D solids=null)
        {
            model.Content=scene;
            colliders.Content=solids;
            selection.Content=null;
            Dimensions(scene.Bounds,fit);
        }

        internal void DisplayLayers(Model3DGroup layers,bool fit)
        {
            model.Content=layers.Children[0];
            colliders.Content=layers.Children[1];
            selection.Content=layers.Children[2];
            // Measure the fitted solids independently of display line thickness.
            var bounds=model.Content.Bounds;
            foreach (Model3DGroup overlay in layers.Children.Skip(1))
                foreach (GeometryModel3D item in overlay.Children)
                    if (item.Material is DiffuseMaterial) bounds.Union(item.Bounds);
            Dimensions(bounds,fit);
        }

        void Dimensions(Rect3D b,bool fit)
        {
            visibleBounds=b;
            dimensions.Text=b.IsEmpty ? Ui.Pick("暂无可见几何体","No visible geometry") :
                String.Format("XYZ   {0:0.##} × {1:0.##} × {2:0.##} mm",1000*b.SizeX,1000*b.SizeY,1000*b.SizeZ);
            if (fit || fitting) Fit();
        }

        internal void Clear() { model.Content=colliders.Content=selection.Content=null; visibleBounds=Rect3D.Empty; }

        void Fit()
        {
            fitting=true;
            var bounds=visibleBounds;
            if (bounds.IsEmpty) bounds=new Rect3D(-.2,-.2,0,.4,.4,.25);
            target=new Point3D(bounds.X+bounds.SizeX/2,bounds.Y+bounds.SizeY/2,bounds.Z+bounds.SizeZ/2);
            double diameter=Math.Max(.001,new Vector3D(bounds.SizeX,bounds.SizeY,bounds.SizeZ).Length);
            distance=(hubView ? 1.24 : thumbnail ? 1.34 : 1.55)*diameter*Math.Max(1,ActualWidth/Math.Max(1,ActualHeight));
            double length=.6*diameter;
            axes.Transform=new ScaleTransform3D(length,length,length);
            Camera();
        }

        void Camera()
        {
            var eye=new Vector3D(Math.Cos(azimuth)*Math.Cos(elevation),Math.Sin(azimuth)*Math.Cos(elevation),Math.Sin(elevation));
            right=new Vector3D(-Math.Sin(azimuth),Math.Cos(azimuth),0);
            up=Vector3D.CrossProduct(eye,right);
            camera.NearPlaneDistance=distance/10000;
            camera.FarPlaneDistance=distance*1000;
            camera.Position=target+eye*distance;
            camera.LookDirection=-eye;
            camera.UpDirection=up;
            if (CameraChanged!=null) CameraChanged();
        }
    }
}
