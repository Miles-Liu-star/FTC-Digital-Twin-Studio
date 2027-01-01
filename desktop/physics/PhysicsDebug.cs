using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed class DebugFrame
    {
        public int BodyCount { get; set; }
        public int StaticCount { get; set; }
        public int ColliderCount { get; set; }
        public double Hz { get; set; }
        public double StepMs { get; set; }
        public double CpuMsPerSecond { get; set; }
        public Hit[] Contacts { get; set; }
        public Bounds[] Bounds { get; set; }
    }
    internal sealed class Bounds
    {
        public Point3D Min { get; set; }
        public Point3D Max { get; set; }
    }
    internal sealed class Hit
    {
        public Point3D Point { get; set; }
        public Vector3D Normal { get; set; }
    }

    internal sealed partial class PlaygroundView
    {
        readonly CheckBox[] layers = new CheckBox[5];
        readonly DrawingGroup overlay = new DrawingGroup();
        Viewport3D world;
        void InitLayers(Viewport3D viewport)
        {
            world = viewport;
            var panel = (StackPanel)window.FindName("Layers");
            string[] labels = { "碰撞形状","轴对齐包围盒","接触点","接触法向","刚体质心" };
            Brush[] colors = { Brushes.Turquoise,Brushes.LightSkyBlue,Brushes.Gold,Brushes.HotPink,Brushes.White };
            for (int i=0;i<labels.Length;i++)
            {
                var box = new CheckBox { Content="  " + labels[i], Foreground=colors[i] };
                box.Click += delegate { Draw(); };
                layers[i] = box;
                panel.Children.Add(box);
            }
            var image = (Image)window.FindName("Overlay");
            image.Source = new DrawingImage(overlay);
        }

        Point Project(Point3D p)
        {
            var camera = (OrthographicCamera)world.Camera;
            var right = Vector3D.CrossProduct(camera.LookDirection,camera.UpDirection);
            right.Normalize();
            var up = Vector3D.CrossProduct(right,camera.LookDirection);
            up.Normalize();
            double scale = world.ActualWidth/camera.Width;
            return new Point(world.ActualWidth/2+Vector3D.DotProduct(p-camera.Position,right)*scale,
                world.ActualHeight/2-Vector3D.DotProduct(p-camera.Position,up)*scale);
        }

        void Wire(DrawingContext d, Pen pen, Matrix3D matrix, Vector3D size)
        {
            var v = new Point[8];
            for (int i=0;i<8;i++)
            {
                v[i] = Project(matrix.Transform(new Point3D((i%2-.5)*size.X,(i/2%2-.5)*size.Y,(i/4-.5)*size.Z)));
                for (int bit=1;bit<=4;bit*=2)
                    if ((i&bit)!=0) d.DrawLine(pen,v[i],v[i-bit]);
            }
        }

        void Draw()
        {
            if (last == null) return;
            var frame = last.Current;
            overlay.ClipGeometry=new RectangleGeometry(new Rect(0,0,world.ActualWidth,world.ActualHeight));
            using (var d = overlay.Open())
            {
                d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,world.ActualWidth,world.ActualHeight));
                if (layers[0].IsChecked == true)
                {
                    var pen = new Pen(Brushes.Turquoise,1.3);
                    foreach (var s in frame.Shapes)
                    {
                        if (mode>0 && s.Id=="floor") continue;
                        var matrix = transforms[s.Id].Matrix;
                        if (s.Kind=="Wheel") DrawWheel(d,pen,matrix,s.Size);
                        if (s.Kind == "Box") Wire(d,pen,matrix,s.Size);
                        if (s.Kind == "Sphere")
                        {
                            var r = world.ActualWidth/((OrthographicCamera)world.Camera).Width*s.Size.X/2;
                            d.DrawEllipse(null,pen,Project(matrix.Transform(new Point3D())),r,r);
                        }
                    }
                }
                if (mode>0) DrawRig(d,frame);
                if (layers[1].IsChecked == true)
                    foreach (var b in frame.Debug.Bounds)
                    {
                        if (mode>0 && b.Max.X-b.Min.X>30) continue;
                        var m = Matrix3D.Identity;
                        m.Translate((Vector3D)b.Min+(b.Max-b.Min)*.5);
                        Wire(d,new Pen(Brushes.LightSkyBlue,1) { DashStyle=DashStyles.Dash },m,b.Max-b.Min);
                    }
                foreach (var c in frame.Debug.Contacts)
                {
                    var p = Project(c.Point);
                    if (layers[3].IsChecked == true)
                    {
                        var end = Project(c.Point+c.Normal*(mode==0 ? .42 : .045));
                        var arrow = end-p;
                        if (arrow.Length > 1)
                        {
                            arrow.Normalize();
                            var pen = new Pen(Brushes.HotPink,2);
                            d.DrawLine(pen,p,end);
                            var side = new Vector(-arrow.Y,arrow.X)*3;
                            d.DrawLine(pen,end,end-arrow*6+side);
                            d.DrawLine(pen,end,end-arrow*6-side);
                        }
                    }
                    if (layers[2].IsChecked == true) d.DrawEllipse(Brushes.Gold,new Pen(Brushes.Black,1),p,4,4);
                }
                if (layers[4].IsChecked == true)
                    foreach (var body in frame.Bodies) d.DrawEllipse(Brushes.White,new Pen(Brushes.Black,1),Project(body.Center),4,4);
            }
        }
    }
}
