using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        internal int CaptureBio(string directory)
        {
            Directory.CreateDirectory(directory);
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(60) };
            var elapsed=Stopwatch.StartNew();
            int test=0;
            Action next=delegate {
                captureStep=new[]{80,40,120,740,360,376}[test];
                selector.SelectedIndex=6+test;
            };
            next();
            timer.Tick+=delegate {
                try {
                    if (client.Error!=null || elapsed.Elapsed.TotalSeconds>180) throw new Exception(client.Error ?? "Stage 4 timeout");
                    if (last==null || !last.Current.Paused) return;
                    var f=last.Current;
                    VerifyFrame(f);
                    RobotModel.Require(f.Steps==captureStep && f.Tires.All(t=>t.Load>0),"Stage 4 load/clock "+f.Steps+" "+String.Join(",",f.Tires.Select(t=>t.Load)));
                    if (test==0) RobotModel.Require(f.Motors.All(m=>m.Spin>0) && f.Bodies.Single(b=>b.Id==chassis.Id).Position.X>.03,"Chassis");
                    if (test==1) RobotModel.Require(f.Pieces.Single().Position.X<.27,"Intake");
                    if (test==2) RobotModel.Require(f.Pieces.Length==2 && f.Pieces.Any(p=>p.State=="Stored"),"Transfer");
                    if (test==3) RobotModel.Require(f.Axes.Single(a=>a.Role=="Flywheel").Rpm>2500,"Flywheel");
                    if (test>=4) RobotModel.Require(f.Exits.Count==test-3 && f.Exits.Values.All(x=>x>1),"Launch");
                    Save(Path.Combine(directory,"playground-"+(char)('A'+test)+".png"));
                    if (++test<6) next();
                    else { timer.Stop(); Console.WriteLine("PASS BioBuzz Playground A–F"); window.Close(); }
                } catch (Exception e) { timer.Stop(); Console.Error.WriteLine(e); Application.Current.Shutdown(1); }
            };
            timer.Start();
            return Run();
        }

        internal int CaptureDrive(string directory)
        {
            Directory.CreateDirectory(directory);
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(40) };
            var elapsed=Stopwatch.StartNew();
            selector.SelectedIndex=5;
            bool sent=false, pausing=false;
            timer.Tick+=delegate {
                try {
                    if (client.Error!=null || elapsed.Elapsed.TotalSeconds>45)
                        throw new Exception(client.Error ?? "Drive timeout");
                    if (last==null) return;
                    if (!sent) { client.Post("drive forward"); sent=true; }
                    var f=last.Current;
                    if (!pausing && f.Motors.All(m=>Math.Abs(m.Rpm)>125)) { Click("Play"); pausing=true; }
                    if (!pausing || !f.Paused) return;
                    VerifyFrame(f);
                    if (f.Motors.Any(m=>m.Load<=0 || m.Spin<=0)) throw new Exception("Missing powered contact");
                    Save(Path.Combine(directory,"playground.png"));
                    timer.Stop();
                    Console.WriteLine("PASS powered Playground step "+f.Steps);
                    window.Close();
                } catch (Exception e) { timer.Stop(); Console.Error.WriteLine(e); Application.Current.Shutdown(1); }
            };
            timer.Start();
            return Run();
        }

        internal int CaptureRig(string directory)
        {
            Directory.CreateDirectory(directory);
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(40) };
            var elapsed=Stopwatch.StartNew();
            int state=0;
            long paused=0;
            selector.SelectedIndex=1;
            timer.Tick+=delegate {
                try {
                    if (client.Error!=null || elapsed.Elapsed.TotalSeconds>60)
                        throw new Exception(client.Error ?? ("Rig timeout "+mode+" "+state+" "+status.ToolTip));
                    if (last==null) return;
                    var f=last.Current;
                    if (state==0 && f.Steps>=132) { Click("Play"); state++; }
                    else if (state==1 && f.Paused) {
                        VerifyFrame(f);
                        if (f.Tires.Length!=wheels.Length || f.Tires.Any(t=>t.Load<=0))
                            throw new Exception("Missing wheel loads in mode "+mode);
                        Draw();
                        Save(Path.Combine(directory,new[]{"","single","robot","contact","top"}[mode]+".png"));
                        paused=f.Steps;
                        Click("Step"); state++;
                    } else if (state==2 && f.Steps>paused) {
                        if (f.Steps!=paused+1 || !f.Paused) throw new Exception("Rig step");
                        Click("Play"); state++;
                    } else if (state==3 && f.Steps>paused+5) {
                        Click("Reset"); state++;
                    } else if (state==4 && f.Epoch>0) {
                        VerifyFrame(f);
                        if (!f.Paused || f.Steps!=0 || f.Tires.Length!=0) throw new Exception("Rig reset");
                        if (mode<4) { selector.SelectedIndex=mode+1; state=0; }
                        else {
                            Control<TextBox>("Lift").Text="60";
                            Control<TextBox>("Spin").Text="12";
                            Click("Apply"); Click("Reset"); state++;
                        }
                    } else if (state==5 && f.Paused && f.Epoch>0) {
                        var wheel=f.Bodies.Single(b=>b.Id==wheels[0].Id);
                        if (Math.Abs(wheel.Position.Z-.108)>.00001 || Math.Abs(wheel.AngularVelocity.Y-12)>.001)
                            throw new Exception("Rig initial conditions");
                        timer.Stop();
                        Console.WriteLine("PASS WPF A–E, live poses, loads, pause/step/resume/reset, changed lift and spin");
                        window.Close();
                    }
                } catch (Exception e) { timer.Stop(); Console.Error.WriteLine(e); Application.Current.Shutdown(1); }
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
