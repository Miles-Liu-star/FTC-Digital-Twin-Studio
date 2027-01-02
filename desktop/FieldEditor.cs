using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using Pose = Studio.SensorView.Pose;

namespace Studio
{
    internal sealed class FieldEditor
    {
        readonly Window window;
        readonly SimulationViewport view;
        readonly ProfileStore profiles;
        readonly Func<SimulationRuntime> runtime;
        readonly Action controls;
        readonly Grid surface;
        readonly Canvas overlay;
        readonly TextBox[] inputs;
        readonly Button save, models;
        readonly string path;
        readonly TextBlock hint;
        readonly List<FieldBall> balls=new List<FieldBall>();
        FieldLayout saved;
        Pose pose;
        bool writing, poseMode, valid, numeric=true, checking;
        int revision;
        string loadError;
        FieldBall selected, hover;
        Point handle, pivot;
        Vector3D grab;
        enum Gesture { None, Move, Place, Turn }
        Gesture drag;
        internal bool Open { get; private set; }
        internal bool Loaded { get; private set; }
        internal IList<FieldBall> Balls { get { return balls.AsReadOnly(); } }
        internal FieldBall Selection { get { return selected; } }
        internal FieldBall Hover { get { return hover; } }
        internal Point Handle { get { return handle; } }
        internal bool Busy { get { return checking || pending.Count!=0; } }
        string ModelId { get { return profiles.CurrentModel.Id; } }
        internal double[] SavedStart { get { return Values(saved.Start(ModelId)); } }
        internal bool HasLayout { get { return saved.objectsMm.Count!=0 || saved.starts.ContainsKey(ModelId); } }
        // Only release grounded pieces. Elevated trays and exterior supply racks have no dynamic supports.
        internal object[] GroundPieces()
        {
            return balls.Where(b=>Math.Abs(b.Center.Z-b.Radius)<1 && Math.Max(Math.Abs(b.Center.X),Math.Abs(b.Center.Y))+b.Radius<=1793)
                .Select(b=>new { Id=b.Key,World=true,Position=new { X=b.Center.X/1000,Y=b.Center.Y/1000,Z=b.Center.Z/1000 },
                    Radius=b.Radius/1000,Mass=b.Radius>40 ? .07 : .045,Friction=1.3,Restitution=.08 }).ToArray();
        }

        internal double[][] Bodies() { return balls.Select(b=>b.Body()).ToArray(); }
        static double[] Values(Pose p) { return new[]{p.xMm,p.yMm,p.headingRad}; }
        T Get<T>(string id) { return (T)window.FindName(id); }
        static Visibility Show(bool yes) { return yes ? Visibility.Visible : Visibility.Collapsed; }

        internal FieldEditor(Window window,SimulationViewport view,ProfileStore profiles,Func<SimulationRuntime> runtime,Action controls)
        {
            this.window=window; this.view=view; this.profiles=profiles;
            this.runtime=runtime; this.controls=controls;
            view.Editor=this;
            path=System.IO.Path.Combine(profiles.LibraryDirectory,"fields","biobuzz.json");
            try { saved=FieldLayout.Read(path); }
            catch (Exception e) { saved=FieldLayout.Empty(); loadError=e.Message; }
            overlay=Get<Canvas>("EditorOverlay");
            surface=Get<Grid>("OrbitSurface");
            models=Get<Button>("CurrentRobotModel");
            hint=Get<TextBlock>("EditHint");
            save=Get<Button>("EditSave");
            inputs=new[]{Get<TextBox>("StartX"),Get<TextBox>("StartY"),Get<TextBox>("StartHeading")};
            foreach (var box in inputs) box.TextChanged+=delegate { if (Open && !writing) Typed(); };
            models.IsEnabledChanged+=delegate { if (Loaded) controls(); };
            Get<Button>("EditMove").Click+=delegate { Mode(false); };
            Get<Button>("EditPose").Click+=delegate { Mode(true); };
            Get<Button>("EditDefaults").Click+=delegate { Restore(true); };
            Get<Button>("EditCancel").Click+=delegate { Restore(false); };
            Get<Button>("EditExit").Click+=delegate { Exit(); };
            save.Click+=delegate { Save(); };
            surface.PreviewMouseDown+=delegate(object sender,MouseButtonEventArgs e) {
                if (!Open) return;
                if (drag!=Gesture.None || surface.IsMouseCaptured) { e.Handled=true; return; }
                if (e.ChangedButton==MouseButton.Left && Press(e.GetPosition(surface))) {
                    e.Handled=true;
                    surface.Focus();
                    if (!surface.CaptureMouse()) Release();
                }
            };
            surface.PreviewMouseMove+=delegate(object sender,MouseEventArgs e) {
                if (!Open || (surface.IsMouseCaptured && drag==Gesture.None)) return;
                if (drag!=Gesture.None && e.LeftButton==MouseButtonState.Released) Release();
                else Pointer(e.GetPosition(surface));
                e.Handled=drag!=Gesture.None;
            };
            surface.PreviewMouseUp+=delegate(object sender,MouseButtonEventArgs e) {
                if (drag==Gesture.None) return;
                e.Handled=true;
                if (e.ChangedButton==MouseButton.Left) Release();
            };
            surface.LostMouseCapture+=delegate { if (drag!=Gesture.None) Release(); };
            surface.MouseLeave+=delegate { if (Open && drag==Gesture.None) { hover=null; Draw(); } };
            surface.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e) {
                if (!Open) return;
                if (drag!=Gesture.None && (poseMode || (Keyboard.Modifiers&ModifierKeys.Control)!=0)) {
                    e.Handled=true;
                    return;
                }
                if (!poseMode && (selected!=null || hover!=null) && (Keyboard.Modifiers&ModifierKeys.Control)==0) {
                    Wheel(e.Delta,(Keyboard.Modifiers&ModifierKeys.Shift)!=0);
                    e.Handled=true;
                }
            };
            window.Deactivated+=delegate { if (Open) Release(); };
            window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if (Open && e.Key==Key.Escape) { e.Handled=true; Exit(); }
            };
            window.Closed+=delegate { Open=false; Invalidate(); };
        }

        internal bool Attach(int index,ModelVisual3D module)
        {
            if (index==0) balls.Clear();
            foreach (var asset in FieldAsset.Pieces.Where(p=>p.Module==index)) {
                var ball=new FieldBall(asset);
                balls.Add(ball);
                module.Children.Add(ball.Visual);
            }
            return module.Children.Count!=0;
        }

        internal void Ready()
        {
            try { saved.Bind(balls); }
            catch (InvalidDataException ex) {
                saved.objectsMm.Clear();
                loadError=ex.Message;
            }
            RestoreBalls(false);
            if (loadError!=null) Get<TextBlock>("FieldError").Text=Ui.Pick("布局读取失败 · ","Layout load failed · ")+loadError;
            Loaded=true;
            controls();
        }

        void RestoreBalls(bool defaults)
        {
            foreach (var b in balls) {
                double[] xyz;
                b.Move(!defaults && saved.objectsMm.TryGetValue(b.Key,out xyz) ?
                    new Point3D(xyz[0],xyz[1],xyz[2]) : b.Original);
            }
        }

        internal void Enter()
        {
            if (Open || !Loaded || !models.IsEnabled) return;
            Open=true;
            models.IsEnabled=false;
            Get<StackPanel>("EditorTools").Visibility=Get<StackPanel>("EditorInfo").Visibility=Visibility.Visible;
            Get<TextBlock>("WorldPose").Visibility=Visibility.Collapsed;
            poseMode=false;
            Restore(false);
            controls();
            surface.Focus();
        }

        internal void Exit()
        {
            if (!Open) return;
            Release();
            Invalidate();
            Open=false;
            RestoreBalls(false);
            view.Preview(null);
            overlay.Children.Clear();
            surface.Cursor=null;
            Get<StackPanel>("EditorTools").Visibility=Get<StackPanel>("EditorInfo").Visibility=Visibility.Collapsed;
            Get<TextBlock>("WorldPose").Visibility=Visibility.Visible;
            models.IsEnabled=true;
            controls();
        }

        void Restore(bool defaults)
        {
            Release();
            Invalidate();
            selected=hover=null;
            if (!defaults || !poseMode) RestoreBalls(defaults);
            if (!defaults || poseMode) pose=defaults ? new Pose() : saved.Start(ModelId);
            numeric=true;
            Preview(true);
            Query(null,null);
            RefreshLabels();
        }

        void Mode(bool start)
        {
            if (!numeric && !start) {
                numeric=true;
                pose=saved.Start(ModelId);
                Preview(true);
                Query(null,null);
            }
            poseMode=start;
            selected=hover=null;
            RefreshLabels();
        }

        internal void RefreshLabels()
        {
            if (!Open) return;
            Get<StackPanel>("PoseInput").Visibility=Show(poseMode);
            Get<TextBlock>("EditCoordinates").Visibility=Show(!poseMode);
            Get<Button>("EditPose").Background=poseMode ? Brushes.LightSkyBlue : Brushes.WhiteSmoke;
            Get<Button>("EditMove").Background=!poseMode ? Brushes.LightSkyBlue : Brushes.WhiteSmoke;
            save.Content=poseMode ? Ui.Pick("保存初始位姿","Save Start Pose") : Ui.Pick("保存布局","Save Layout");
            Get<Button>("EditDefaults").ToolTip=poseMode ? Ui.Pick("初始位姿归零","Zero the start pose") :
                Ui.Pick("恢复所有球的默认位置","Restore all default ball positions");
            Get<Button>("EditExit").ToolTip=Ui.Pick("退出并放弃未保存的更改","Exit and discard unsaved changes");
            Get<Button>("EditCancel").ToolTip=Ui.Pick("撤销所有未保存的场地更改","Revert all unsaved field edits");
            save.ToolTip=Ui.Pick("一起保存球体布局和当前模型的初始位姿","Save both the layout and the current model’s start pose");
            Status();
            Draw();
        }

        void Error(string text)
        {
            hint.Text=text;
            hint.Visibility=Show(text.Length!=0);
        }

        void Status()
        {
            save.IsEnabled=numeric && valid && !Busy && drag==Gesture.None;
            if (!numeric) Error(Ui.Pick("请输入有效的 X、Y 和朝向。","Enter finite X, Y and heading values."));
            else if (!Busy && !valid) Error(Ui.Pick("位置无效 · 请检查整车边界、场地障碍和球体重叠。","Invalid placement · Check the complete robot, field boundaries, obstacles and balls."));
            else Error("");
        }

        void Save()
        {
            if (!Open || !save.IsEnabled || !valid || Busy) return;
            try {
                saved=saved.Save(path,ModelId,pose,balls);
                Get<TextBlock>("FieldError").Text="";
                Error("");
            } catch (Exception e) { Error(Ui.Pick("保存失败 · ","Save failed · ")+e.Message); }
        }

        void Typed()
        {
            double[] a=new double[3];
            for (int i=0;i<3;i++) {
                if (!Double.TryParse(inputs[i].Text,NumberStyles.Float,CultureInfo.InvariantCulture,out a[i]) ||
                    !(Math.Abs(a[i])<=1000000)) {
                    Invalidate(); numeric=false; Status(); Draw(); return;
                }
            }
            numeric=true;
            pose=new Pose { xMm=a[0],yMm=a[1],headingRad=a[2]*Math.PI/180 };
            Preview(false);
            Query(null,null);
        }

        void Preview(bool update)
        {
            if (update) {
                writing=true;
                var v=Values(pose);
                v[2]*=180/Math.PI;
                for (int i=0;i<3;i++) inputs[i].Text=v[i].ToString("0.###",CultureInfo.InvariantCulture);
                writing=false;
            }
            view.Preview(pose);
            Draw();
        }

        // One in-flight read-only JVM query. Replace intermediate pointer
        // positions, but preserve ordering across XY / wheel / selection changes.
        sealed class Request {
            internal FieldBall Ball;
            internal Point? Mouse;
            internal Vector3D Offset;
            internal double Lift;
            internal int GestureId;
        }
        readonly List<Request> pending=new List<Request>();
        int gestureId;

        void Invalidate() { revision++; pending.Clear(); valid=false; }
        void Query(FieldBall ball,Point? mouse,double lift=0)
        {
            var last=pending.LastOrDefault();
            if (last!=null && last.Ball==ball && last.Mouse.HasValue==mouse.HasValue && last.GestureId==gestureId) {
                last.Mouse=mouse;
                last.Lift+=lift;
            } else pending.Add(new Request { Ball=ball,Mouse=mouse,Offset=grab,Lift=lift,GestureId=gestureId });
            Status();
            if (!checking) Drain();
        }

        async void Drain()
        {
            checking=true;
            while (Open && pending.Count!=0) {
                var request=pending[0];
                pending.RemoveAt(0);
                int token=revision;
                var ball=request.Ball;
                double[] goal=null;
                if (ball!=null) {
                    var center=ball.Center;
                    if (request.Mouse.HasValue) {
                        Point3D p;
                        if (!Plane(request.Mouse.Value,center.Z,out p)) continue;
                        goal=new[]{p.X+request.Offset.X,p.Y+request.Offset.Y,center.Z};
                    } else goal=new[]{center.X,center.Y,Math.Min(5000,center.Z+request.Lift)};
                }
                try {
                    var session=runtime();
                    if (session==null) throw new IOException("Runtime offline");
                    var reply=await session.FieldQuery(Values(pose),Bodies(),balls.IndexOf(ball),goal);
                    if (token!=revision || !Open) continue;
                    if (reply.error!=null) throw new IOException(reply.error);
                    if (ball==null) valid=reply.legal;
                    else if (!reply.legal) valid=false;
                    else {
                        var a=reply.position;
                        ball.Move(new Point3D(a[0],a[1],a[2]));
                    }
                    Draw();
                } catch (Exception e) {
                    if (token!=revision || !Open) continue;
                    Invalidate(); checking=false; Status();
                    Error(Ui.Pick("碰撞检查失败 · ","Collision check failed · ")+e.Message);
                    return;
                }
            }
            checking=false;
            if (Open) { Status(); Draw(); }
        }

        bool Plane(Point screen,double height,out Point3D p)
        {
            var ray=view.Ray(screen);
            double t=(height-view.Eye.Z)/ray.Z;
            p=view.Eye+ray*t;
            return t>0 && t<90000;
        }

        // Compare the front intersections, not projected center distances.
        FieldBall Pick(Point screen)
        {
            var ray=view.Ray(screen);
            double best=Double.PositiveInfinity;
            FieldBall hit=null;
            foreach (var b in balls) {
                var delta=b.Center-view.Eye;
                double t=Vector3D.DotProduct(delta,ray);
                double h=b.Radius*b.Radius-(delta-ray*t).LengthSquared;
                if (t<=0 || h<0 || t-Math.Sqrt(h)>=best) continue;
                best=t-Math.Sqrt(h);
                hit=b;
            }
            return hit;
        }

        internal bool Press(Point screen)
        {
            if (!Open || drag!=Gesture.None) return false;
            gestureId++;
            if (poseMode) {
                drag=(screen-handle).Length<=14 ? Gesture.Turn : Gesture.Place;
                if (drag==Gesture.Place) Pointer(screen);
            } else {
                selected=hover=Pick(screen);
                Point3D p;
                if (selected==null || !Plane(screen,selected.Center.Z,out p)) { Draw(); return false; }
                grab=selected.Center-p;
                grab.Z=0;
                drag=Gesture.Move;
            }
            Status(); Draw();
            return true;
        }

        internal void Pointer(Point screen)
        {
            if (!Open) return;
            if (drag==Gesture.None) {
                var hit=poseMode ? null : Pick(screen);
                if (hover!=hit) { hover=hit; Draw(); }
                if (poseMode) surface.Cursor=(screen-handle).Length<=14 ? Cursors.Hand : Cursors.Cross;
                return;
            }
            if (drag==Gesture.Move) { Query(selected,screen); return; }
            var next=new Pose { xMm=pose.xMm,yMm=pose.yMm,headingRad=pose.headingRad };
            Point3D p;
            if (drag==Gesture.Place) {
                if (!Plane(screen,0,out p)) return;
                next.xMm=p.X; next.yMm=p.Y;
            } else {
                if ((screen-pivot).Length<4 || !Plane(screen,0,out p)) return;
                next.headingRad=Math.Atan2(p.Y-pose.yMm,p.X-pose.xMm);
            }
            numeric=true;
            pose=next;
            Preview(true);
            Query(null,null);
        }

        internal void Wheel(int delta,bool fine)
        {
            if (!Open || poseMode) return;
            if (selected==null && hover!=null) selected=hover;
            if (selected!=null) Query(selected,null,delta/120.0*(fine ? 2 : 20));
        }

        internal void Release()
        {
            drag=Gesture.None;
            if (surface.IsMouseCaptured) surface.ReleaseMouseCapture();
            hover=null;
            if (Open) { Status(); Draw(); }
        }

        void Circle(Point p,double radius,Brush color,bool fill=false)
        {
            var ring=new Ellipse { Width=2*radius,Height=2*radius,Stroke=color,StrokeThickness=2.5,
                Fill=fill ? Brushes.MidnightBlue : Brushes.Transparent };
            Canvas.SetLeft(ring,p.X-radius);
            Canvas.SetTop(ring,p.Y-radius);
            overlay.Children.Add(ring);
        }

        void Ring(FieldBall b,Brush color)
        {
            Point p; double scale;
            if (b!=null && view.Project(b.Center,out p,out scale)) {
                double r=Math.Max(7,b.Radius*scale+3);
                Circle(p,r+1.5,Brushes.MidnightBlue);
                Circle(p,r,color);
            }
        }

        internal void Draw()
        {
            if (!Open || pose==null) return;
            overlay.Children.Clear();
            var label=Get<TextBlock>("EditObject");
            if (poseMode) {
                label.Text=profiles.CurrentModel.Label;
                surface.Cursor=drag==Gesture.Turn ? Cursors.Hand : Cursors.Cross;
                double scale;
                var origin=new Point3D(pose.xMm,pose.yMm,0);
                handle=new Point(-1000,-1000);
                if (!view.Project(origin,out pivot,out scale)) return;
                Point front;
                if (!view.Project(origin+new Vector3D(Math.Cos(pose.headingRad),Math.Sin(pose.headingRad),0)*10,out front,out scale)) return;
                var dir=front-pivot;
                if (dir.Length<1e-8) return;
                dir.Normalize();
                // Keep the heading grip reachable near the viewport edge.
                double arm=80;
                if (dir.X!=0) arm=Math.Min(arm,((dir.X>0 ? surface.ActualWidth-13 : 13)-pivot.X)/dir.X);
                if (dir.Y!=0) arm=Math.Min(arm,((dir.Y>0 ? surface.ActualHeight-13 : 13)-pivot.Y)/dir.Y);
                handle=pivot+dir*Math.Max(20,arm);
                var color=numeric && (valid || Busy) ? Brushes.Cyan : Brushes.OrangeRed;
                Circle(pivot,5,color,true);
                overlay.Children.Add(new Line { X1=pivot.X,Y1=pivot.Y,X2=handle.X,Y2=handle.Y,Stroke=color,StrokeThickness=3 });
                Circle(handle,10,color,true);
                return;
            }
            surface.Cursor=drag==Gesture.Move ? Cursors.SizeAll : hover!=null ? Cursors.Hand : null;
            Ring(selected,drag==Gesture.Move ? Brushes.Lime : hover==selected ? Brushes.Gold : Brushes.Orange);
            if (hover!=selected) Ring(hover,Brushes.Cyan);
            var current=selected ?? hover;
            label.Text=current==null ? "" :
                (current.Radius>40 ? Ui.Pick("花蜜","Nectar") : Ui.Pick("花粉","Pollen"))+"  ·  "+current.Key;
            Get<TextBlock>("EditCoordinates").Text=current==null ? "" :
                String.Format("X  {0:F1} mm    Y  {1:F1} mm    Z  {2:F1} mm",current.Center.X,current.Center.Y,current.Center.Z);
        }
    }
}
