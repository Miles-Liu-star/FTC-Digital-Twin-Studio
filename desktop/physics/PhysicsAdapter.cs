using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal sealed class BodyFrame
    {
        public string Id { get; set; }
        public Point3D Position { get; set; }
        public Point3D Center { get; set; }
        public Quaternion Rotation { get; set; }
        public Vector3D LinearVelocity { get; set; }
        public Vector3D AngularVelocity { get; set; }
    }

    internal sealed class ShapeFrame
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        public Vector3D Size { get; set; }
    }

    internal sealed class TireFrame
    {
        public string Id { get; set; }
        public double Spin { get; set; }
        public double Load { get; set; }
        public double Slip { get; set; }
        public Point3D Point { get; set; }
        public Vector3D Normal { get; set; }
        public Vector3D GripAxis { get; set; }
        public Vector3D FreeAxis { get; set; }
    }

    internal sealed class PhysicsFrame
    {
        public int Version { get; set; }
        public long Epoch { get; set; }
        public long Steps { get; set; }
        public double Dt { get; set; }
        public bool Paused { get; set; }
        public BodyFrame[] Bodies { get; set; }
        public ShapeFrame[] Shapes { get; set; }
        public PieceInfo[] Pieces { get; set; }
        public ShaftInfo[] Axes { get; set; }
        public Dictionary<string,double> Exits { get; set; }
        public ShaftInfo[] Motors { get; set; }
        public TireFrame[] Tires { get; set; }
        public DebugFrame Debug { get; set; }
    }

    // One producer publishes immutable snapshots. Only the UI thread touches Media3D transforms.
    internal sealed class PhysicsAdapter
    {
        internal sealed class Sample
        {
            internal PhysicsFrame Current;
            internal Dictionary<string,BodyFrame> Previous;
            internal long Received;
            internal double Duration;
        }
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        Sample latest;
        public Sample Latest { get { return Volatile.Read(ref latest); } }

        public Sample Publish(string line)
        {
            var frame = json.Deserialize<PhysicsFrame>(line);
            if (frame.Version != 1 || frame.Bodies == null || !(frame.Dt > 0))
                throw new InvalidOperationException("Incompatible physics frame.");
            var old = Latest;
            var sample = new Sample { Current = frame, Received = Stopwatch.GetTimestamp() };
            if (old != null && frame.Epoch < old.Current.Epoch)
                throw new InvalidOperationException("Stale world frame.");
            if (old != null && old.Current.Epoch == frame.Epoch && !frame.Paused && !old.Current.Paused)
            {
                if (frame.Steps <= old.Current.Steps) throw new InvalidOperationException("Out of order physics frame.");
                sample.Duration = (frame.Steps - old.Current.Steps) * frame.Dt;
                sample.Previous = new Dictionary<string,BodyFrame>();
                foreach (var b in old.Current.Bodies) sample.Previous.Add(b.Id,b);
            }
            Interlocked.Exchange(ref latest,sample);
            return sample;
        }

        internal static void Apply(Sample sample, IDictionary<string,MatrixTransform3D> targets, double fraction)
        {
            double t = Math.Min(1,Math.Max(0,fraction));
            foreach (var b in sample.Current.Bodies)
            {
                MatrixTransform3D target;
                if (!targets.TryGetValue(b.Id,out target)) continue;
                target.Dispatcher.VerifyAccess();
                Point3D p = b.Position;
                Quaternion q = b.Rotation;
                BodyFrame from;
                if (sample.Previous != null && sample.Previous.TryGetValue(b.Id,out from))
                {
                    p = from.Position + (p-from.Position)*t;
                    q = Quaternion.Slerp(from.Rotation,q,t,true);
                }
                Matrix3D m = Matrix3D.Identity;
                m.Rotate(q);
                m.Translate((Vector3D)p);
                if (target.Matrix != m) target.Matrix = m;
            }
        }

        internal static void Test(string host)
        {
            var adapter = new PhysicsAdapter();
            var transform = new MatrixTransform3D();
            var map = new Dictionary<string,MatrixTransform3D> { { "sample",transform } };
            using (var child = Process.Start(new ProcessStartInfo(host,"render-sample") {
                CreateNoWindow=true, UseShellExecute=false, RedirectStandardOutput=true }))
            {
                adapter.Publish(child.StandardOutput.ReadLine());
                var sample = adapter.Publish(child.StandardOutput.ReadLine());
                Apply(sample,map,.5);
                var p = transform.Transform(new Point3D(1,0,0));
                if (Math.Abs(p.X-.95711) > .001 || Math.Abs(p.Y-.70711) > .001)
                    throw new Exception("Incorrect midpoint " + p);
                Apply(sample,map,1);
                var end = transform.Transform(new Point3D(1,0,0));
                if (Math.Abs(end.X-.5) > .001 || Math.Abs(end.Y-1) > .001 ||
                    sample.Current.Bodies[0].AngularVelocity.Z < 3 || sample.Current.Bodies[0].LinearVelocity.X != 1)
                    throw new Exception("Incorrect endpoint " + end);
                Apply(adapter.Publish(child.StandardOutput.ReadLine()),map,0);
                if (!transform.Matrix.IsIdentity || !child.WaitForExit(5000) || child.ExitCode != 0)
                    throw new Exception("Reset or child exit failed");
                Console.WriteLine("PASS E Media3D midpoint {0}, endpoint {1}, velocities and reset",p,end);
            }
        }
    }
}
