using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal static partial class Smoke
    {
        static void AssertField(bool condition,string message)
        {
            if (!condition) throw new Exception("Field editor: "+message+" · "+Get<TextBlock>("EditHint").Text);
        }

        static Point Pixel(Point3D point)
        {
            Point p; double scale;
            AssertField(studio.dashboard.Viewport.Project(point,out p,out scale),"not in front of camera");
            return p;
        }

        sealed class OriginalField {
            public OriginalPiece[] structures { get; set; }
        }
        sealed class OriginalPiece {
            public int node { get; set; }
            public double[] centerMm { get; set; }
        }

        // Independent of FieldBall.Default/Move: read the source coordinates
        // and inspect the actual per-window scene transforms.
        static void CheckOriginal(FieldEditor editor,string except=null)
        {
            var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\assets\fields\biobuzz_2026_2027\config\field_config.json");
            var data=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<OriginalField>(File.ReadAllText(path));
            int outside=0, flowers=0, hive=0, ground=0;
            foreach (var b in editor.Balls) {
                var a=data.structures.Single(p=>"node-"+p.node==b.Key).centerMm;
                if (Math.Abs(a[0])>1792.854) outside++;
                else if (a[2]>1000) hive++;
                else if (Math.Abs(a[1])>1750) ground++;
                else flowers++;
                if (b.Key==except) continue;
                AssertField((b.Center-new Point3D(a[0],a[1],a[2])).Length<1e-8 &&
                    b.Visual.Transform.Value.IsIdentity,"changed CAD placement "+b.Key);
            }
            AssertField(outside==26 && flowers==16 && hive==6 && ground==8,"CAD groups");
        }

        static void CheckV1(FieldEditor editor,string dir)
        {
            var old=FieldLayout.Empty();
            old.version=1;
            old.starts[ModelEntry.DefaultId]=new SensorView.Pose { xMm=100, yMm=200, headingRad=1 };
            foreach (var b in editor.Balls) old.objectsMm[b.Key]=new[]{b.Center.X,b.Center.Y,b.Center.Z};
            // Samples from the old writer plus one real override.
            old.objectsMm["node-4"]=new[]{1690,-1221.215215,35.7};
            old.objectsMm["node-7"]=new[]{445.144896,241.4287,1268.4569};
            old.objectsMm["node-14"]=new[]{1510d,480,35.7};
            old.objectsMm["node-12"]=new[]{-1672.1536,-1745,35.7};
            old.objectsMm["node-10"]=new[]{-1000d,-800,190};
            var file=Path.Combine(dir,"legacy.json");
            string bytes=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(old);
            File.WriteAllText(file,bytes);
            var data=FieldLayout.Read(file);
            data.Bind(editor.Balls);
            AssertField(data.version==2 && data.objectsMm.Keys.Single()=="node-10" && data.objectsMm["node-10"][2]==190 &&
                data.Start(ModelEntry.DefaultId).headingRad==1 && File.ReadAllText(file)==bytes,"legacy overlay migration");
        }

        static void CleanEditor(bool pose)
        {
            var hint=Get<TextBlock>("EditHint");
            AssertField(hint.Text=="" && hint.Visibility==Visibility.Collapsed,"persistent editor hint");
            if (!pose) AssertField(Get<TextBlock>("EditObject").Text=="","empty selection prompt");
            else foreach (var key in new[]{"StartX","StartY","StartHeading"})
                AssertField(Get<TextBox>(key).IsVisible && Get<TextBox>(key).IsEnabled,"missing "+key);
        }

        static async Task FieldScenario(string[] args,bool reopen)
        {
            var dir=Path.GetDirectoryName(args[3]);
            if (!reopen) {
                dir=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop-check","field-"+Guid.NewGuid().ToString("N"))).FullName;
                File.Copy(args[3],Path.Combine(dir,"motion.json"));
                args[3]=Path.Combine(dir,"motion.json");
            }
            var file=Path.Combine(dir,@"robots\motion\fields\biobuzz.json");
            studio=new StudioWindow(args,workspace:new WorkspaceHistory(".",Path.Combine(dir,"workspace.txt")));
            window=studio.Window;
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Left=SystemParameters.VirtualScreenLeft-2500;
            window.ShowInTaskbar=window.ShowActivated=false;
            window.Width=1100;
            window.Height=740;
            window.Show();
            try {
                var editor=studio.Editor;
                await WaitFor(()=>Get<Button>("EditField").IsEnabled && Get<Button>("Action").IsEnabled);
                var runtime=studio.client;
                var robot=(ModelVisual3D)Get<Viewport3D>("World").Children[1];
                var live=robot.Transform.Value;
                var ball=editor.Balls.Single(b=>b.Key=="node-4");
                if (reopen) {
                    CheckOriginal(editor,ball.Key);
                    AssertField(Math.Abs(ball.Center.Z-ball.Original.Z-320)<.01 && Math.Abs(ball.Center.X-ball.Original.X+400)<.01 && Math.Abs(studio.Editor.SavedStart[0]+1050)<1e-6,"restart restore");
                    Click("Action");
                    await WaitFor(()=>Get<Button>("StationStart").IsEnabled);
                    CheckChassis(robot,new SensorView.Pose { xMm=-1050,yMm=300,headingRad=Math.PI/2 });
                    AssertField(!Get<Button>("EditField").IsEnabled,"edit during INIT");
                    var activeQuery=await runtime.FieldQuery(editor.SavedStart,editor.Bodies(),-1,null);
                    AssertField(activeQuery.rejected && !activeQuery.legal,"JVM accepted active edit");
                    Click("StationStart");
                    await WaitFor(()=>Get<TextBlock>("ModeState").Text=="RUNNING" && Get<Button>("StationReset").IsEnabled && Tick!="0 ticks");
                    AssertField(!Get<Button>("EditField").IsEnabled,"edit during RUNNING");
                    Click("StationReset");
                    await WaitFor(()=>Get<Button>("EditField").IsEnabled);
                    CheckChassis(robot,new SensorView.Pose { xMm=-1050,yMm=300,headingRad=Math.PI/2 });
                    AssertField(runtime==studio.client && Tick=="0 ticks","reset");
                    Click("EditField");
                    Click("EditDefaults");
                    await WaitFor(()=>!editor.Busy);
                    CheckOriginal(editor);
                    Click("EditSave");
                    Click("EditExit");
                    var cleared=FieldLayout.Read(file);
                    AssertField(cleared.objectsMm.Count==0 && Math.Abs(cleared.Start(ModelEntry.DefaultId).xMm+1050)<1e-6,"persist defaults");
                    CheckOriginal(editor);
                    return;
                }
                CheckOriginal(editor);
                CheckV1(editor,dir);
                AssertField(!File.Exists(file),"implicit layout before entry");
                Click("EditField");
                await WaitFor(()=>!editor.Busy);
                window.UpdateLayout();
                CheckOriginal(editor);
                CleanEditor(false);
                AssertField(!File.Exists(file),"implicit save on entry");
                Snapshot(dir,"default.png");
                editor.Pointer(Pixel(ball.Center));
                AssertField(editor.Hover==ball,"oblique camera");
                Click("CameraTop");
                window.UpdateLayout();
                await WaitFor(()=>!editor.Busy);
                AssertField(editor.Open && !Get<Button>("Action").IsEnabled && !studio.HandleTab(window,false) &&
                    !Get<Button>("CurrentRobotModel").IsEnabled && Get<Button>("EditSave").IsEnabled,"isolation/defaults");
                AssertField(editor.Balls.Count==56 && editor.Balls.Select(b=>b.Key).Distinct().Count()==56,"IDs");
                Click("EditSave");
                AssertField(FieldLayout.Read(file).objectsMm.Count==0,"untouched layout serialized defaults");
                foreach (var b in editor.Balls) {
                    editor.Pointer(Pixel(b.Center));
                    // In a flower several originals share XY. The visible
                    // front sphere can occlude a lower one's center.
                    AssertField(editor.Hover==b || (editor.Hover!=null && editor.Hover.Center.Z>b.Center.Z &&
                        editor.Hover.Center.X==b.Center.X && editor.Hover.Center.Y==b.Center.Y),"ray "+b.Key);
                }
                editor.Pointer(new Point(0,0));
                AssertField(editor.Hover==null,"hover leave");
                var initial=ball.Center;
                var before=Pixel(initial);
                AssertField(editor.Press(before),"select external row");
                editor.Pointer(Pixel(initial+new Vector3D(-500,0,0)));
                await WaitFor(()=>!editor.Busy);
                AssertField(ball.Center==initial,"dragged through rail");
                editor.Wheel(1920,false);
                await WaitFor(()=>!editor.Busy);
                editor.Release();
                var lifted=ball.Center;
                AssertField(Math.Abs(lifted.Z-initial.Z-320)<.01 && lifted.X==initial.X,"lift outside deck");
                var start=Pixel(lifted+new Vector3D(22,0,0));
                AssertField(editor.Press(start) && editor.Selection==ball,"off-center press");
                for (int i=1;i<=4;i++) {
                    editor.Pointer(Pixel(lifted+new Vector3D(22-100*i,0,0)));
                    await WaitFor(()=>!editor.Busy);
                    AssertField(Math.Abs(ball.Center.X-initial.X+100*i)<.01,"drag sample "+i);
                }
                var surface=Get<Grid>("OrbitSurface");
                var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,120) { RoutedEvent=Mouse.PreviewMouseWheelEvent };
                surface.RaiseEvent(wheel);
                AssertField(wheel.Handled,"wheel leaked to camera");
                await WaitFor(()=>!editor.Busy);
                AssertField(Math.Abs(ball.Center.Z-lifted.Z-20)<.01,"routed wheel lift");
                editor.Wheel(-120,false);
                await WaitFor(()=>!editor.Busy);
                var release=new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left) { RoutedEvent=Mouse.PreviewMouseUpEvent };
                surface.RaiseEvent(release);
                AssertField(release.Handled,"release leaked to camera");
                var placed=ball.Center;
                editor.Pointer(new Point(10,10));
                AssertField(placed==ball.Center && Math.Abs(placed.Z-lifted.Z)<.01,"release/lift");
                AssertField(editor.Press(Pixel(placed)),"re-grab");
                surface.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0) { RoutedEvent=Mouse.LostMouseCaptureEvent });
                editor.Pointer(new Point(20,20));
                await WaitFor(()=>!editor.Busy);
                AssertField(placed==ball.Center && Get<Button>("EditSave").IsEnabled,"capture loss");
                Snapshot(dir,"balls.png");
                Click("EditSave");
                AssertField(FieldLayout.Read(file).objectsMm.Keys.Single()==ball.Key,"sparse save");
                CheckOriginal(editor,ball.Key);
                string good=File.ReadAllText(file);
                Click("EditDefaults");
                await WaitFor(()=>!editor.Busy);
                AssertField(ball.Center==initial,"reset balls");
                CheckOriginal(editor);
                using (File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    Click("EditSave");
                    AssertField(Get<TextBlock>("EditHint").Text.Contains("失败"),"expected atomic save failure");
                }
                AssertField(File.ReadAllText(file)==good,"lost valid file");
                Click("EditCancel");
                await WaitFor(()=>!editor.Busy);
                AssertField(ball.Center==placed,"rollback");
                Click("EditPose");
                window.UpdateLayout();
                Get<TextBox>("StartX").Text="1700";
                await WaitFor(()=>!editor.Busy);
                AssertField(!Get<Button>("EditSave").IsEnabled && Get<TextBlock>("EditHint").IsVisible,"partial perimeter overlap");
                Get<TextBox>("StartX").Text="605";
                await WaitFor(()=>!editor.Busy);
                AssertField(!Get<Button>("EditSave").IsEnabled,"foot bar overlap");
                Get<TextBox>("StartX").Text="-1100";
                Get<TextBox>("StartY").Text="250";
                Get<TextBox>("StartHeading").Text="45";
                await WaitFor(()=>!editor.Busy);
                CheckChassis(robot,new SensorView.Pose { xMm=-1100,yMm=250,headingRad=Math.PI/4 });
                editor.Press(Pixel(new Point3D(-1000,200,0)));
                editor.Pointer(Pixel(new Point3D(-1050,300,0)));
                editor.Release();
                editor.Press(editor.Handle);
                editor.Pointer(Pixel(new Point3D(-1050,650,0)));
                editor.Release();
                await WaitFor(()=>!editor.Busy);
                CheckChassis(robot,new SensorView.Pose { xMm=-1050,yMm=300,headingRad=Math.PI/2 });

                CleanEditor(true);
                Snapshot(dir,"pose.png");
                Click("EditSave");
                var layout=FieldLayout.Read(file);
                AssertField(Math.Abs(layout.Start(ModelEntry.DefaultId).headingRad-Math.PI/2)<.0001 &&
                    layout.Start("other-model").xMm==0,"model key");
                Click("EditDefaults");
                await WaitFor(()=>!editor.Busy);
                AssertField(robot.Transform.Value==live,"zero pose");
                Click("EditField");
                AssertField(!editor.Open && runtime==studio.client && robot.Transform.Value==live && ball.Center==placed,"live state changed");
                Click("EditField");
                Click("EditPose");
                Get<TextBox>("StartX").Text="NaN";
                AssertField(!Get<Button>("EditSave").IsEnabled,"nonfinite pose");
                Click("EditCancel");
                await WaitFor(()=>!editor.Busy);
                Click("EditExit");
                Console.WriteLine("PASS 26 exterior, 16 flower, 6 hive, 8 floor originals, zero transforms, v1 migration, sparse saves, clean UI");
                Console.WriteLine("PASS 56 CAD IDs, default collisions, projection, off-center drag, wheel, release, WPF pose, rotation, cancel and save rollback "+dir);
            } finally { window.Close(); }
            string command=String.Join(" ",args.Select(a=>"\""+a+"\""))+" --field-reopen";
            using (var child=Process.Start(new ProcessStartInfo(typeof(Smoke).Assembly.Location,command)
                    { UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true })) {
                var errors=child.StandardError.ReadToEndAsync();
                if (!await Task.Run(()=>child.WaitForExit(30000))) { child.Kill(); throw new Exception("Field restart timeout"); }
                if (child.ExitCode!=0) throw new Exception("Field restart failed "+await errors);
            }
            Console.WriteLine("PASS WPF new process restores ball XYZ and model start, Java INIT and RESET, active OpMode isolation");
        }
    }
}
