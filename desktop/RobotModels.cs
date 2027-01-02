using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Studio
{
    // One selection for the active profile library, including an empty workspace.
    // Only publish a new ID and visual together after decoding and persistence succeed.
    internal sealed partial class RobotModels
    {
        readonly Window window;
        readonly Grid page;
        readonly DockPanel workspace;
        readonly ItemsControl list;
        readonly Button navigation;
        readonly TextBlock notice;
        readonly ProfileStore profiles;
        readonly RobotModelStore store;
        readonly SimulationViewport viewport;
        readonly ResourceDictionary styles;
        readonly Func<string,bool> confirm;
        readonly Func<SimulationRuntime> runtime;
        double[][] installed;
        Reply installedFrame;
        RobotModel activeModel;
        internal bool UsesGamePieces { get { return activeModel!=null && activeModel.Drivetrain!=null &&
            activeModel.Drivetrain.Enabled && activeModel.Nodes.Any(n=>n.Part!=null && n.Part.Role!=null); } }
        bool legacyLinks;
        WheelVisual moving;
        Registration[] registered=new Registration[0];

        internal void Registered(Registration[] devices)
        {
            registered=devices ?? new Registration[0];
        }

        RobotProfile WiringProfile(string data)
        {
            var profile=RobotProfile.Parse(data);
            if (profile.Legacy || profile.Hubs.Count==0)
                throw new InvalidOperationException(Ui.Pick("请先在机器人配置中确认 Hub 和端口，保存并激活。","Confirm Hub ports in Configure Robot, save and activate."));
            if (profile.Devices.Where(d=>d.Kind=="Motor" || d.Bank=="Servo").Any(d=>!registered.Any(r=>
                r.id==d.Id && r.name==d.Name && r.port==d.Port && r.hub==d.Hub.Name &&
                r.type==(d.Kind=="Motor" ? "DcMotorEx" : d.Kind))))
                throw new InvalidOperationException(Ui.Pick("端口与运行时不一致，请重新激活配置。","Port mismatch. Reactivate the configuration."));
            return profile;
        }

        internal void Update(Reply reply)
        {
            if (moving!=null) moving.Update(reply.outputs,reply.physics==null ? null : reply.physics.axes);
            if (reply.wiringWarnings!=null && reply.wiringWarnings.Length>0)
                reply.telemetry=(reply.telemetry ?? new string[0]).Concat(reply.wiringWarnings).ToArray();
        }
        ModelEntry[] entries=new ModelEntry[0];
        CancellationTokenSource previews;
        bool closed;
        int restoreVersion;
        internal ModelEntry Current { get { return profiles.CurrentModel; } }
        internal bool Open { get { return page.Visibility==Visibility.Visible; } }

        T Get<T>(string name) { return (T)window.FindName(name); }

        internal RobotModels(Window window,ProfileStore profiles,SimulationViewport viewport,
            ResourceDictionary styles,Func<string,bool> confirm,Func<SimulationRuntime> runtime)
        {
            this.window=window;
            this.profiles=profiles;
            this.viewport=viewport;
            this.styles=styles;
            this.runtime=runtime;
            this.confirm=confirm ?? (text=>MessageBox.Show(window,text,Ui.Pick("机器人模型","Robot Models"),
                MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes);
            store=profiles.Models;
            page=Get<Grid>("ModelsHost");
            workspace=Get<DockPanel>("Workspace");
            list=Get<ItemsControl>("ModelsList");
            navigation=Get<Button>("CurrentRobotModel");
            notice=Get<TextBlock>("ModelsNotice");
            navigation.Click+=delegate {
                workspace.Visibility=Visibility.Collapsed;
                page.Visibility=Visibility.Visible;
                page.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.95,1,TimeSpan.FromMilliseconds(120)));
                page.Focus();
                Get<ScrollViewer>("ModelsScroll").ScrollToTop();
                Refresh();
            };
            Get<Button>("ModelsBack").Click+=delegate { Back(); };
            Get<Button>("BioCopy").Click+=async delegate {
                page.IsEnabled=false;
                CancelPreviews();
                try {
                    if (profiles.Active==null || profiles.ActiveChanged || profiles.RegistrationError)
                        throw new InvalidOperationException(Ui.Pick("请先激活 BioBuzz 配置。","Activate a BioBuzz profile first."));
                    var profile=WiringProfile(System.IO.File.ReadAllText(profiles.Active));
                    int i=1;
                    while (entries.Any(e=>e.Name=="BioBuzz S4 "+i)) i++;
                    await Task.Run(()=>store.Save("BioBuzz S4 "+i,BioRig.Wired(profile),null));
                    Refresh();
                } catch (Exception ex) { page.IsEnabled=true; Error(ex); }
            };
            Get<Button>("HardwareWiring").Click+=delegate {
                try {
                    if (profiles.Active==null || profiles.ActiveChanged || profiles.RegistrationError)
                        throw new InvalidOperationException(Ui.Pick("请先激活有效的机器人配置。","Activate a valid robot configuration first."));
                    string data=System.IO.File.ReadAllText(profiles.Active);
                    var profile=WiringProfile(data);
                    var entry=Current;
                    var model=store.Load(entry,CancellationToken.None);
                    int missing=Wiring.Resolve(model,profile);
                    var wiring=new WiringStudio(window,styles,profile,model,runtime());
                    wiring.Commit=async delegate {
                        RobotModel.Require(!profiles.ActiveChanged && data==System.IO.File.ReadAllText(profiles.Active),
                            Ui.Pick("配置已更改，请重新激活。","Configuration changed. Reactivate it."));
                        if (missing>0 && !confirm(Ui.Pick("保存将移除与当前配置不匹配的旧连接。继续？数量 ","Saving removes unmatched links. Continue? Count ")+missing))
                            throw new OperationCanceledException(Ui.Pick("已取消保存。","Save cancelled."));
                        ModelEntry result=null;
                        var scene=RobotScene.Visual(model);
                        await Install(CollisionScene.Runtime(model),()=>result=store.Save(entry.Name,model,entry),model);
                        Publish(result,scene);
                    };
                    if (missing>0) wiring.Unmatched(missing);
                    wiring.ShowDialog();
                    Refresh();
                } catch (Exception error) { Error(error); }
            };
            Get<Button>("ModelEditor").Click+=delegate { Edit(null); };
            page.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key==Key.Escape && page.IsEnabled) { Back(); e.Handled=true; }
            };
            list.AddHandler(Button.ClickEvent,new RoutedEventHandler(Command));
            RefreshLabels();
            navigation.IsEnabled=false;
            window.Closed+=delegate { closed=true; CancelPreviews(); };
        }

        internal void RefreshLabels()
        {
            Get<TextBlock>("ModelCaption").Text=Ui.Pick("当前机器人模型","Current Robot Model");
            Get<TextBlock>("CurrentModelName").Text=Current.Label;
            navigation.ToolTip=Ui.Pick("机器人模型","Robot Models")+" · "+Current.Label;
            Get<TextBlock>("ModelsTitle").Text=Ui.Pick("机器人模型","Robot Models");
            Get<Button>("BioCopy").Content=Ui.Pick("+ BioBuzz 带球副本","+ BioBuzz test copy");
            Get<Button>("BioCopy").ToolTip=Ui.Pick("按当前配置连接 7 路，保存后自行选择。初始化时正前方有一颗来球。",
                "Save a 7-device copy with one incoming ball at INIT. Select it separately.");
            Get<Button>("HardwareWiring").Content=Ui.Pick("硬件接线","Hardware Wiring");
            Get<Button>("ModelEditor").Content=Ui.Pick("模型编辑器 →","Model Editor →");
            Get<Button>("ModelsBack").Content=Ui.Pick("← 返回","← Back");
        }

        void Publish(ModelEntry entry,Model3D visual)
        {
            if (closed) return;
            moving=activeModel==null || activeModel.Drivetrain==null || activeModel.Drivetrain.ChassisId==null ? null : new WheelVisual(activeModel,(Model3DGroup)visual);
            if (installedFrame!=null) Update(installedFrame);
            viewport.ShowRobot(moving==null ? visual : moving.Root);
            profiles.CurrentModel=entry;
            if (legacyLinks)
                viewport.RobotStatus(Ui.Pick("旧绑定已停用，请在硬件接线中重新选择设备。","Legacy bindings disabled. Re-select devices in Hardware Wiring."));
            RefreshLabels();
        }

        sealed class Decoded
        {
            internal Model3D Visual;
            internal double[][] Geometry;
            internal RobotModel Model;
        }

        Decoded Decode(ModelEntry entry,CancellationToken token,bool thumbnail=false)
        {
            if (entry.BuiltIn && !entry.Customized) return new Decoded { Visual=viewport.DefaultRobot,
                Geometry=thumbnail ? null : CollisionScene.Runtime(DefaultRobotTemplate.Create(token)) };
            var model=store.Load(entry,token);
            return new Decoded { Visual=RobotScene.Visual(model),Model=model,
                Geometry=thumbnail ? null : CollisionScene.Runtime(model) };
        }

        async Task Install(double[][] geometry,Action persist,RobotModel model=null)
        {
            var session=runtime();
            if (session==null || !session.Available)
                throw new InvalidOperationException(Ui.Pick("请重新加载 Java Runtime","Reload the Java runtime"));
            bool needsReview=model!=null && model.Bindings.Any(b=>b.HardwareName==null);
            if (model!=null && model.Bindings.Count!=0 && !profiles.ActiveChanged && profiles.Active!=null) {
                var profile=RobotProfile.Parse(System.IO.File.ReadAllText(profiles.Active));
                if (!profile.Legacy) {
                    model=model.Copy();
                    Wiring.Resolve(model,profile);
                }
            }
            var wiringSpec=WiringProtocol.Encode(model);
            installedFrame=await session.ChangeCollision(geometry,persist,wiringSpec);
            installed=geometry;
            legacyLinks=needsReview;
            activeModel=wiringSpec==null ? null : model;
        }

        internal async Task Connect()
        {
            // A new JVM has a default chassis, even if WPF retained a custom
            // model while changing TeamCode projects.
            if (installed!=null || activeModel!=null) await Install(installed,null,activeModel);
            await RestoreAsync();
        }

        internal async void Restore() { await RestoreAsync(); }

        async Task RestoreAsync()
        {
            int version=++restoreVersion;
            string active=profiles.ActiveChanged ? null : profiles.Active;
            navigation.IsEnabled=false;
            try {
                var entry=await Task.Run(()=>store.Resolve(active));
                var decoded=await Task.Run(()=>Decode(entry,CancellationToken.None));
                if (version!=restoreVersion || closed) return;
                await Install(decoded.Geometry,null,decoded.Model);
                if (version==restoreVersion) Publish(entry,decoded.Visual);
            } catch (Exception error) {
                if (version!=restoreVersion || closed) return;
                string text=Ui.Pick("机器人模型加载失败，保留原模型 · ","Robot model failed, keeping previous model · ")+error.Message;
                viewport.RobotStatus(text);
                FieldAsset.Log(text);
            } finally { if (version==restoreVersion) navigation.IsEnabled=true; }
        }

        void CancelPreviews()
        {
            if (previews!=null) previews.Cancel();
        }

        void Back()
        {
            CancelPreviews();
            list.ItemsSource=null;
            entries=new ModelEntry[0];
            page.Visibility=Visibility.Collapsed;
            workspace.Visibility=Visibility.Visible;
            if (window.IsActive) Keyboard.Focus((IInputElement)window.Content);
        }

        void Hint()
        {
            notice.Foreground=Brushes.SlateGray;
            notice.Text=entries.Length==0
                ? Ui.Pick("可直接编辑默认机器人，或在模型编辑器中导入、新建其他模型。","Edit the default robot here, or open Model Editor to import or create another model.")
                : Ui.Pick("选择后同步外观与碰撞体，保留当前位姿。未配置碰撞体时沿用默认小车。","Switch visual and collision geometry at the current pose. Unconfigured models use the built-in chassis.");
        }

        void Error(Exception ex)
        {
            notice.Foreground=Brushes.Firebrick;
            notice.Text=Ui.Pick("操作失败 · ","Operation failed · ")+ex.Message;
        }

        async void Refresh()
        {
            CancelPreviews();
            page.IsEnabled=false;
            entries=new ModelEntry[0];
            var initial=store.Default;
            try {
                entries=await Task.Run(()=>store.Entries());
                try { initial=await Task.Run(()=>store.DefaultEntry()); }
                catch (Exception error) { initial.Error=error.Message; }
                Hint();
            } catch (Exception ex) { Error(ex); }
            finally { page.IsEnabled=true; }
            if (closed || !Open) return;
            var cards=new[]{initial}.Concat(entries).Select(e=>new Card(this,e)).ToArray();
            list.ItemsSource=cards;
            // Keep only the small rendered images. Large CAD assemblies are decoded
            // sequentially and released before advancing to the next card.
            using (var request=new CancellationTokenSource()) {
                previews=request;
                var token=request.Token;
                foreach (var card in cards) {
                    if (token.IsCancellationRequested) break;
                    if (card.Error!=null) continue;
                    try {
                        var scene=await Task.Run(()=>Decode(card.Entry,token,true),token);
                        token.ThrowIfCancellationRequested();
                        card.Complete(Thumbnail(scene.Visual),null);
                    } catch (OperationCanceledException) { break; }
                    catch (Exception ex) { card.Complete(null,ex.Message); }
                }
                if (previews==request) previews=null;
            }
        }

        static BitmapSource Thumbnail(Model3D scene)
        {
            var preview=new RobotPreview(true);
            var size=new Size(520,296);
            preview.Measure(size);
            preview.Arrange(new Rect(size));
            preview.Display(scene,true);
            preview.UpdateLayout();
            var image=new RenderTargetBitmap(520,296,96,96,PixelFormats.Pbgra32);
            image.Render(preview);
            image.Freeze();
            preview.Clear();
            return image;
        }

        void Edit(ModelEntry entry)
        {
            CancelPreviews();
            try {
                var editor=new RobotModelEditor(window,styles,store,Current.Id,entry,entries,(model,save)=>{
                    var geometry=CollisionScene.Runtime(model);
                    return window.Dispatcher.InvokeAsync(()=>Install(geometry,save,model)).Task.Unwrap();
                });
                editor.ShowDialog();
                if (editor.Result!=null && editor.Result.Id==Current.Id)
                    Publish(editor.Result,editor.ResultVisual);
                // Closing without saving may still have imported a resource.
                Refresh();
            } catch (Exception error) { Error(error); }
        }

        async void Command(object sender,RoutedEventArgs args)
        {
            var button=args.OriginalSource as Button;
            var card=button==null ? null : button.DataContext as Card;
            if (card==null || !page.IsEnabled) return;
            var entry=card.Entry;
            string action=button.Tag as string;
            if (entry.Id==null || entry.BuiltIn && action!="Select" && action!="Edit" && action!="RestoreTemplate") return;
            bool current=Current.Id==entry.Id;
            if (action=="Edit" && entry.Editable) { Edit(entry); return; }
            if (action=="RestoreTemplate" && (!entry.Customized || !confirm(Ui.Pick(
                "恢复原始默认机器人？已保存的零件、绑定和底盘修改将被移除。其他模型和场地起点保留。",
                "Restore the factory robot? This removes its saved part, binding and drive edits. Other models and start poses stay unchanged.")))) return;
            if (action=="Rename" || action=="Cancel") {
                card.Rename(action=="Rename");
                return;
            }
            if (action=="Delete" && !confirm(Ui.Pick("确定删除模型“","Delete model “")+entry.Label+"”?" +
                (current ? Ui.Pick(" 将切换回默认机器人。"," This will restore the default robot.") : ""))) return;
            page.IsEnabled=false;
            Hint();
            try {
                if (action=="Select") {
                    var decoded=await Task.Run(()=>Decode(entry,CancellationToken.None));
                    if (closed) return;
                    await Install(decoded.Geometry,()=>store.Select(entry),decoded.Model);
                    Publish(entry,decoded.Visual);
                    foreach (Card item in list.Items) item.Notify();
                    return;
                }
                if (action=="RestoreTemplate") {
                    if (current) {
                        await Install(CollisionScene.Runtime(DefaultRobotTemplate.Create(CancellationToken.None)),()=>store.RestoreTemplate(entry));
                        Publish(store.Default,viewport.DefaultRobot);
                    } else await Task.Run(()=>store.RestoreTemplate(entry));
                } else if (action=="Delete") {
                    if (current) {
                        var fallback=await Task.Run(()=>store.DefaultEntry());
                        var decoded=await Task.Run(()=>Decode(fallback,CancellationToken.None));
                        await Install(decoded.Geometry,()=>store.Delete(entry,true,fallback),decoded.Model);
                        Publish(fallback,decoded.Visual);
                    } else await Task.Run(()=>store.Delete(entry,false));
                } else if (action=="SaveName") {
                    var renamed=await Task.Run(()=>store.Save(card.NewName,store.Load(entry,CancellationToken.None),entry,entry.Imported));
                    if (current) { profiles.CurrentModel=renamed; RefreshLabels(); }
                } else return;
            } catch (Exception ex) { Error(ex); return; }
            finally { page.IsEnabled=true; }
            Refresh();
        }

        internal sealed class Card : INotifyPropertyChanged
        {
            readonly RobotModels owner;
            internal readonly ModelEntry Entry;
            public event PropertyChangedEventHandler PropertyChanged;
            internal Card(RobotModels owner,ModelEntry entry)
            {
                this.owner=owner;
                Entry=entry;
                Error=entry.Error;
                RenameVisibility=Visibility.Collapsed;
            }
            bool Current { get { return Entry.Id==owner.Current.Id; } }
            public string Name { get { return Entry.Label; } }
            public string Kind { get { return Entry.Customized ? Ui.Pick("默认 · 已修改","Default · Modified") : Entry.BuiltIn ? Ui.Pick("默认","Default") :
                Entry.Imported ? Ui.Pick("已导入","Imported") : Ui.Pick("已保存","Saved"); } }
            public Visibility CurrentVisibility { get { return Current ? Visibility.Visible : Visibility.Collapsed; } }
            public string BorderColor { get { return Current ? "#00765D" : "#DCE4EF"; } }
            public string CurrentLabel { get { return Current ? Ui.Pick("当前使用","CURRENT") : ""; } }
            public string SelectLabel { get { return Ui.Pick("选择","SELECT"); } }
            public string EditLabel { get { return Ui.Pick("编辑","Edit"); } }
            public string RenameLabel { get { return Ui.Pick("重命名","Rename"); } }
            public string DeleteLabel { get { return Ui.Pick("删除","Delete"); } }
            public string SaveLabel { get { return Ui.Pick("保存","Save"); } }
            public bool Available { get { return Error==null; } }
            public Visibility SelectVisibility { get { return Current ? Visibility.Collapsed : Visibility.Visible; } }
            public string RestoreLabel { get { return Ui.Pick("恢复默认","Restore default"); } }
            public Visibility RestoreVisibility { get { return Entry.Customized ? Visibility.Visible : Visibility.Collapsed; } }
            public Visibility EditVisibility { get { return Entry.Editable && RenameVisibility==Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed; } }
            public Visibility ManageVisibility { get { return Entry.BuiltIn || Entry.Id==null || RenameVisibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; } }
            public Visibility RenameVisibility { get; private set; }
            public string NewName { get; set; }
            public BitmapSource Preview { get; private set; }
            public string Error { get; private set; }
            public string PreviewStatus { get { return Error!=null ? Ui.Pick("预览不可用","Preview unavailable") :
                Preview==null ? Ui.Pick("正在加载…","Loading…") : ""; } }
            internal void Rename(bool enabled)
            {
                NewName=Name;
                RenameVisibility=enabled ? Visibility.Visible : Visibility.Collapsed;
                Notify();
            }
            internal void Complete(BitmapSource preview,string error)
            {
                Preview=preview;
                Error=error;
                Notify();
            }
            internal void Notify()
            {
                if (PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs(""));
            }
        }
    }
}
