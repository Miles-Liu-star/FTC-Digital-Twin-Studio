using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace Studio
{
    internal sealed partial class PlaygroundView
    {
        internal int Capture(string directory)
        {
            Directory.CreateDirectory(directory);
            var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(25) };
            var watch = Stopwatch.StartNew();
            int stage = 0;
            long pausedAt = 0;
            int frames = 0, rollingSamples = 0;
            double previousX = double.NegativeInfinity;
            timer.Tick += delegate {
                try
                {
                    if (client.Error != null || watch.Elapsed.TotalSeconds > 25)
                        throw new Exception(client.Error ?? "Window timeout at stage " + stage);
                    if (last == null) return;
                    var f = last.Current;
                    frames++;
                    if (stage == 3 && !f.Paused && f.Steps >= 100 && f.Steps <= 300)
                    {
                        var x = transforms["ball"].Matrix.OffsetX;
                        if (x < previousX - 1e-5) throw new Exception("Rendered ball reversed on ramp.");
                        previousX = x;
                        rollingSamples++;
                    }
                    if (stage == 0 && f.Steps >= 48) { Click("Play"); stage++; }
                    else if (stage == 1 && f.Paused)
                    {
                        VerifyFrame(f);
                        Save(Path.Combine(directory,"playground.png"));
                        pausedAt = f.Steps;
                        Click("Step"); stage++;
                    }
                    else if (stage == 2 && f.Steps > pausedAt)
                    {
                        if (f.Steps != pausedAt+1 || !f.Paused) throw new Exception("Single step failed.");
                        Click("Play"); stage++;
                    }
                    else if (stage == 3 && f.Steps >= 300) { Click("Play"); stage++; }
                    else if (stage == 4 && f.Paused)
                    {
                        VerifyFrame(f);
                        if (f.Debug.Contacts.Length == 0 || f.Debug.BodyCount != 7 || f.Debug.StaticCount != 3 ||
                            f.Debug.ColliderCount != 10 || f.Debug.Bounds.Length != 10 || !(f.Debug.Hz > 0 && f.Debug.StepMs > 0))
                            throw new Exception("Invalid debug data");
                        foreach (var box in layers) box.IsChecked = true;
                        Draw();
                        Save(Path.Combine(directory,"contacts.png"));
                        foreach (var box in layers) box.IsChecked = false;
                        Draw();
                        Click("Play"); stage++;
                    }
                    else if (stage == 5 && f.Steps >= 435) { Click("Play"); stage++; }
                    else if (stage == 6 && f.Paused)
                    {
                        VerifyFrame(f);
                        Save(Path.Combine(directory,"impact.png"));
                        Click("Reset"); stage++;
                    }
                    else if (stage == 7 && f.Epoch > 0)
                    {
                        VerifyFrame(f);
                        if (!f.Paused || f.Steps != 0) throw new Exception("Reset failed.");
                        if (rollingSamples < 3) throw new Exception("Insufficient live rendering samples.");
                        Console.WriteLine("PASS monotone ball motion during ramp descent, samples=" + rollingSamples);
                        timer.Stop();
                        Console.WriteLine("PASS WPF playground snapshots, pause, step, resume, reset. Polls=" + frames);
                        window.Close();
                    }
                }
                catch (Exception e) { timer.Stop(); Console.Error.WriteLine(e.Message); Application.Current.Shutdown(1); }
            };
            timer.Start();
            return Run();
        }

        void Click(string name)
        {
            ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        void VerifyFrame(PhysicsFrame frame)
        {
            foreach (var b in frame.Bodies)
            {
                var m = transforms[b.Id].Matrix;
                if ((m.Transform(new Point3D())-b.Position).Length > 1e-5)
                    throw new Exception("Position mismatch " + b.Id);
                var expected = Matrix3D.Identity;
                expected.Rotate(b.Rotation);
                var x = new Vector3D(1,0,0);
                if ((m.Transform(x)-expected.Transform(x)).Length > 1e-5) throw new Exception("Rotation mismatch " + b.Id);
            }
        }

        void Save(string path)
        {
            var root = (Grid)window.FindName("Root");
            root.UpdateLayout();
            var image = new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(path)) encoder.Save(file);
            Console.WriteLine("WPF step " + last.Current.Steps + " " + path);
        }
    }
}
