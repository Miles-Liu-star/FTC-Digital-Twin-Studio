using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Studio
{
    // Robot-centred display in world axes. Geometry and range returns come from
    // the same runtime as the SDK. The desktop performs no second collision test.
    internal sealed class SensorView
    {
        public sealed class Layout
        {
            public Target[] targets { get; set; }
            public Mount[] probes { get; set; }
        }
        public sealed class Target
        {
            public double xMm { get; set; }
            public double yMm { get; set; }
            public double radiusMm { get; set; }
            public string color { get; set; }
        }
        public sealed class Mount
        {
            public string name { get; set; }
            public double forwardMm { get; set; }
            public double leftMm { get; set; }
            public double bearingDeg { get; set; }
        }
        public sealed class Pose
        {
            public double xMm { get; set; }
            public double yMm { get; set; }
            public double headingRad { get; set; }
        }

        readonly StackPanel host;
        readonly Image image;
        Layout geometry;
        Brush[] colors;
        const double Scale = .1;
        static readonly Point Origin = new Point(84,66);

        public SensorView(Window window)
        {
            host = (StackPanel)window.FindName("ScenePreview");
            image = (Image)window.FindName("SceneImage");
        }

        public void Clear()
        {
            geometry = null;
            image.Source = null;
            host.Visibility = Visibility.Collapsed;
        }

        static Point Project(double forward, double right)
        {
            return new Point(Origin.X + right * Scale, Origin.Y - forward * Scale);
        }

        public void Render(Reply reply)
        {
            if (reply.scene != null) {
                geometry = reply.scene;
                colors = Array.ConvertAll(geometry.targets, t =>
                    (Brush)new SolidColorBrush((Color)ColorConverter.ConvertFromString(t.color)));
                host.Visibility = Visibility.Visible;
            }
            if (geometry == null || reply.pose == null) return;
            var pose = reply.pose;
            var drawing = new DrawingGroup();
            using (var g = drawing.Open()) {
                var bounds = new Rect(0,0,168,132);
                g.PushClip(new RectangleGeometry(bounds,7,7));
                g.DrawRectangle(new SolidColorBrush(Color.FromRgb(237,244,252)),null,bounds);
                var grid = new Pen(new SolidColorBrush(Color.FromRgb(212,225,241)),1);
                var zero = Project(-pose.xMm,-pose.yMm);
                for (double x = zero.X % 20; x < bounds.Width; x += 20)
                    g.DrawLine(grid,new Point(x,0),new Point(x,bounds.Height));
                for (double y = zero.Y % 20; y < bounds.Height; y += 20)
                    g.DrawLine(grid,new Point(0,y),new Point(bounds.Width,y));
                for (int n = 0; n < colors.Length; n++) {
                    var t = geometry.targets[n];
                    g.DrawEllipse(colors[n],new Pen(Brushes.White,1.5),Project(t.xMm-pose.xMm,t.yMm-pose.yMm),
                        t.radiusMm * Scale,t.radiusMm * Scale);
                }
                g.PushTransform(new RotateTransform(-pose.headingRad * 180 / Math.PI,Origin.X,Origin.Y));
                g.DrawEllipse(Brushes.RoyalBlue,new Pen(Brushes.White,2),Origin,12,12);
                var arrow = new Pen(Brushes.White,2.5);
                g.DrawLine(arrow,new Point(78,69),new Point(84,62));
                g.DrawLine(arrow,new Point(84,62),new Point(90,69));
                foreach (var probe in geometry.probes) {
                    Device d;
                    if (!reply.hardware.TryGetValue(probe.name,out d)) continue;
                    var start = Project(probe.forwardMm,-probe.leftMm);
                    if (d.distanceMm.HasValue) {
                        double a = probe.bearingDeg * Math.PI / 180;
                        var end = Project(probe.forwardMm + d.distanceMm.Value * Math.Cos(a),
                            -probe.leftMm - d.distanceMm.Value * Math.Sin(a));
                        g.DrawLine(new Pen(Brushes.DarkCyan,2),start,end);
                        g.DrawEllipse(Brushes.White,new Pen(Brushes.DarkCyan,1),end,2,2);
                    }
                    g.DrawEllipse(d.pressed ? Brushes.Orange : Brushes.MidnightBlue,new Pen(Brushes.White,1),start,2.5,2.5);
                }
                g.Pop();
                g.Pop();
            }
            drawing.Freeze();
            image.Source = new DrawingImage(drawing);
        }
    }
}
