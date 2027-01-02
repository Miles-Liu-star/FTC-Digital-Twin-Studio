using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace Studio
{
    internal sealed partial class RobotModelEditor : Window
    {
        readonly RobotModelStore store;
        readonly string currentId;
        readonly Func<RobotModel,Action,Task> activate;
        readonly CadImport.Session imports=new CadImport.Session();
        readonly DockPanel tools=new DockPanel();
        readonly TreeView tree=new TreeView { BorderThickness=new Thickness(0) };
        readonly StackPanel properties=new StackPanel();
        readonly ComboBox library=new ComboBox { MinWidth=130, MaxWidth=180 };
        readonly TextBox filename=new TextBox { Name="ModelName",Width=148 };
        readonly TextBlock message=new TextBlock { TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center };
        readonly RobotPreview preview=new RobotPreview();
        readonly Dictionary<string,TreeViewItem> rows=new Dictionary<string,TreeViewItem>();
        readonly Button replace, delete, cancel;
        RobotModel draft=RobotModel.New();
        ModelEntry saved;
        bool dirty, syncing, closed;
        CancellationTokenSource operation;
        int renderId;
        readonly HashSet<TextBox> invalid=new HashSet<TextBox>();
        internal ModelEntry Result { get; private set; }
        internal System.Windows.Media.Media3D.Model3D ResultVisual { get; private set; }
        RobotNode Current { get { return draft.Find(draft.Selected); } }

        static string T(string zh,string en) { return Ui.Pick(zh,en); }
        static SolidColorBrush Ink(string value) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); }

        static TextBlock Caption(string text)
        {
            return new TextBlock { Text=text, FontSize=13, Foreground=Ink("#46535E"),
                Margin=new Thickness(2,10,2,5), TextWrapping=TextWrapping.Wrap };
        }

        static Button ActionButton(Panel panel,string title,Action action)
        {
            var button=new Button { Content=title, Margin=new Thickness(3), Padding=new Thickness(10,6,10,6), MinHeight=32 };
            button.Click+=delegate { action(); };
            panel.Children.Add(button);
            return button;
        }

        static void DockAt(DockPanel panel,UIElement item,Dock dock)
        {
            DockPanel.SetDock(item,dock);
            panel.Children.Add(item);
        }

        internal RobotModelEditor(Window owner,ResourceDictionary styles,RobotModelStore store,string currentId,
            ModelEntry entry,ModelEntry[] entries,Func<RobotModel,Action,Task> activate=null)
        {
            this.store=store;
            this.currentId=currentId;
            this.activate=activate;
            Owner=owner;
            Title=T("机器人模型编辑器","Robot Model Editor");
            Icon=Brand.Logo;
            Ui.Apply(this);
            foreach (var type in new[]{typeof(Button),typeof(TextBox),typeof(ComboBox),typeof(ComboBoxItem)})
                Resources[type]=styles[type];
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Width=Math.Min(1260,SystemParameters.WorkArea.Width);
            Height=Math.Min(810,SystemParameters.WorkArea.Height);
            MinWidth=920; MinHeight=565;
            FontSize=14;
            Background=Ink("#F4F5F6");
            var frame=new DockPanel { Background=Background };
            Content=frame;
            var footer=new DockPanel { Margin=new Thickness(12,6,12,6) };
            DockAt(frame,footer,Dock.Bottom);
            cancel=ActionButton(footer,T("取消操作","Cancel"),delegate { if (operation!=null) operation.Cancel(); });
            DockPanel.SetDock(cancel,Dock.Right);
            cancel.Visibility=Visibility.Collapsed;
            footer.Children.Add(message);
            frame.Children.Add(tools);
            var heading=new DockPanel { Background=Ink("#810919") };
            DockAt(tools,heading,Dock.Top);
            DockAt(heading,new TextBlock { Foreground=Brushes.White,FontWeight=FontWeights.SemiBold,
                Padding=new Thickness(15,8,15,8),Text=Title },Dock.Left);
            heading.Children.Add(collisionStatus);
            var bar=new WrapPanel { Margin=new Thickness(8,6,8,2) };
            DockAt(tools,bar,Dock.Top);
            ActionButton(bar,T("新建","New"),delegate { if (Discard()) Set(RobotModel.New(),null); });
            bar.Children.Add(library);
            ActionButton(bar,T("打开 / 重载","Open / Reload"),delegate {
                var name=library.SelectedItem as ModelEntry;
                if (name!=null && Discard()) LoadModel(name);
            });
            bar.Children.Add(Caption(T("  模型名 ","  Model name ")));
            bar.Children.Add(filename);
            ActionButton(bar,T("保存","Save"),SaveModel).Background=Ink("#006D85");
            CollisionTools(bar);
            var left=new DockPanel { Width=245, Margin=new Thickness(12,0,10,0) };
            DockAt(tools,left,Dock.Left);
            var treeTitle=Caption(T("模型树  ·  添加到选中节点","Model tree  ·  Add under selection"));
            DockAt(left,treeTitle,Dock.Top);
            var actions=new UniformGrid { Columns=2, Margin=new Thickness(0,0,0,6) };
            DockAt(left,actions,Dock.Top);
            ActionButton(actions,T("导入 CAD","Import CAD"),delegate { Import(false); }).Background=Ink("#006D85");
            replace=ActionButton(actions,T("替换 CAD","Replace CAD"),delegate { Import(true); });
            foreach (var kind in new[]{"Group","Box","Cylinder","Sphere"}) {
                string label=KindName(kind);
                ActionButton(actions,"+ "+label,delegate { Create(kind,label); }).Name="Add"+kind;
            }
            delete=ActionButton(left,T("删除选中节点","Delete selection"),delegate {
                if (selectedBody!=null) {
                    Change(m=>m.Collisions.Bodies.RemoveAll(c=>c.Id==selectedBody.Id));
                    return;
                }
                if (Confirm(T("删除选中节点及全部子节点？","Delete selection and all children?")))
                    Change(m=>m.Remove(m.Selected));
            });
            DockPanel.SetDock(delete,Dock.Bottom);
            left.Children.Add(tree);
            tree.SelectedItemChanged+=delegate {
                if (syncing || tree.SelectedItem==null) return;
                var tag=((TreeViewItem)tree.SelectedItem).Tag;
                selectedBody=tag as Collider;
                draft.Selected=selectedBody==null ? (string)tag : selectedBody.NodeId;
                drivePanel=false;
                if (selectedBody!=null) RevealCollisions();
                Inspect(); Render(false);
            };
            var right=new ScrollViewer { Width=272, Content=properties, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, Padding=new Thickness(8,0,10,10) };
            DockAt(tools,right,Dock.Right);
            ActionButton(bar,T("底盘结构","Drivetrain geometry"),delegate {
                drivePanel=!drivePanel;
                Inspect();
                right.ScrollToTop();
            }).Name="DriveGeometry";
            tools.Children.Add(preview);
            library.ItemsSource=new[]{store.Default}.Concat(entries.Where(e=>e.Error==null && !e.BuiltIn)).ToArray();
            Set(draft,null);
            Loaded+=delegate { if (entry!=null) LoadModel(entry); };
            Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
                if (operation!=null) { operation.Cancel(); e.Cancel=true; }
                else if (!Discard()) e.Cancel=true;
            };
            Closed+=delegate { closed=true; renderId++; preview.Clear(); };
        }

        static string KindName(string kind)
        {
            switch (kind) {
                case "Group": return T("分组","Group");
                case "Box": return T("长方体","Box");
                case "Mecanum": return T("麦克纳姆轮","Mecanum wheel");
                case "Cylinder": return T("圆柱体","Cylinder");
                case "Sphere": return T("球体","Sphere");
                case "Capsule": return T("胶囊体","Capsule");
                case "ConvexHull": return T("凸包","Convex Hull");
                case "Mesh": return T("网格","Mesh");
                default: return T("根节点","Root");
            }
        }

        bool Confirm(string text)
        {
            return MessageBox.Show(this,text,Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }

        bool Discard() { return !dirty || Confirm(T("放弃未保存的模型修改？","Discard unsaved model changes?")); }

        void Status(string text,bool error=false)
        {
            message.Text=text;
            message.Foreground=error ? Brushes.Firebrick : Brushes.Teal;
        }

        void UpdateTitle()
        {
            Title=T("机器人模型编辑器","Robot Model Editor")+(dirty ? " *" : "");
        }

        void Set(RobotModel model,ModelEntry entry)
        {
            drivePanel=false;
            draft=model;
            selectedBody=null;
            mode.SelectedIndex=Array.IndexOf(modes,model.Collisions.Mode);
            SetView(model.Collisions.Bodies.Count==0 ? 0 : 2);
            dirty=false;
            saved=entry;
            filename.Text=entry==null ? "" : entry.Name;
            library.SelectedItem=entry;
            UpdateTitle();
            Rebuild(true);
            Status(entry!=null && entry.Imported
                ? T("保存后，此资源将成为模型库项目。","Save to convert this resource into a saved model.")
                : T("位置和尺寸使用毫米。修改已保存模型的名称可另存副本。","All lengths in mm. Change a saved model’s name to save a copy."));
        }

        async void Work(string label,Func<CancellationToken,RobotModel> work,Action<RobotModel> done,bool cancellable=true)
        {
            if (operation!=null) return;
            tools.IsEnabled=false;
            cancel.Visibility=cancellable ? Visibility.Visible : Visibility.Collapsed;
            Status(label);
            operation=new CancellationTokenSource();
            var token=operation.Token;
            try {
                var result=await Task.Run(()=>work(token));
                if (cancellable) token.ThrowIfCancellationRequested();
                if (!closed) done(result);
            } catch (OperationCanceledException) { Status(T("已取消，原模型未改变","Cancelled. Model unchanged.")); }
            catch (Exception ex) { Status(T("操作失败 · ","Failed · ")+ex.Message,true); }
            finally {
                operation.Dispose(); operation=null;
                tools.IsEnabled=true;
                cancel.Visibility=Visibility.Collapsed;
            }
        }

        void LoadModel(ModelEntry entry)
        {
            ModelEntry latest=null;
            Work(T("正在读取模型与网格…","Reading model and meshes…"),token=>{
                latest=store.Reload(entry,token);
                return store.Load(latest,token);
            },m=>{
                library.ItemsSource=library.Items.Cast<ModelEntry>().Select(e=>e.Id==latest.Id ? latest : e).ToArray();
                Set(m,latest);
            });
        }

        void SaveModel()
        {
            if (invalid.Count!=0) { Status(T("请修正红色输入项","Correct the fields in red"),true); return; }
            string name=filename.Text;
            var copy=draft.Copy();
            // The name field requests Save As for an existing project. The ID
            // and revision of the opened entry are the only overwrite authority.
            var previous=saved!=null && (saved.Imported || ProfileStore.Same(name,saved.Name)) ? saved : null;
            Work(T("正在保存模型…","Saving model…"),token=>{
                copy.Validate();
                bool current=previous!=null && previous.Id==currentId;
                if (current) ResultVisual=RobotScene.Visual(copy);
                ModelEntry result=null;
                Action write=delegate { result=store.Save(name,copy,previous); };
                if (current && activate!=null) activate(copy,write).GetAwaiter().GetResult();
                else write();
                Result=result;
                return copy;
            },m=>{
                dirty=false;
                Dispatcher.BeginInvoke(new Action(Close));
            },false);
        }

        void Import(bool replacing)
        {
            try { ChooseImport(replacing); }
            catch (Exception ex) { Status(T("无法打开模型 · ","Cannot open model · ")+ex.Message,true); }
        }

        void ChooseImport(bool replacing)
        {
            var picker=new OpenFileDialog { Filter="CAD (*.glb, *.gltf, *.stl, *.obj)|*.glb;*.gltf;*.stl;*.obj" };
            if (picker.ShowDialog(this)!=true) return;
            string file=picker.FileName;
            bool gltf=Path.GetExtension(file).StartsWith(".gl",StringComparison.OrdinalIgnoreCase);
            var panel=new StackPanel { Margin=new Thickness(18) };
            var dialog=new Window { Owner=this, Title=Path.GetFileName(file), Content=panel, Width=420,
                SizeToContent=SizeToContent.Height, WindowStartupLocation=WindowStartupLocation.CenterOwner, ResizeMode=ResizeMode.NoResize };
            foreach (var type in new[]{typeof(Button),typeof(ComboBox)}) dialog.Resources[type]=Resources[type];
            panel.Children.Add(Caption(T("源文件单位","Source units")));
            var unit=new ComboBox { ItemsSource=new[]{T("毫米","Millimetres"),T("厘米","Centimetres"),T("米","Metres")}, SelectedIndex=gltf ? 2 : -1 };
            panel.Children.Add(unit);
            panel.Children.Add(Caption(T("源文件向上轴  ·  机器人 +X 向前，+Y 向左，+Z 向上","Source up axis  ·  Robot +X forward, +Y left, +Z up")));
            var axis=new ComboBox { ItemsSource=new[]{"+Z","+Y","+X"}, SelectedIndex=gltf ? 1 : 0 };
            panel.Children.Add(axis);
            var ground=new CheckBox { Content=T("水平居中并落地（默认保留原点）","Center XY and ground (default keeps origin)"),Margin=new Thickness(0,15,0,10) };
            panel.Children.Add(ground);
            panel.Children.Add(Caption(T("仅导入静态三角网格和基础颜色，忽略纹理与动画。","Static triangles and base colors only. Textures and animation are ignored.")));
            if (replacing && Current.Kind=="Group")
                panel.Children.Add(Caption(T("替换分组将移除该分组的全部子节点。","Replacing a group will remove all its children.")));
            var ok=ActionButton(panel,replacing ? T("确认替换","Replace") : T("导入","Import"),delegate { dialog.DialogResult=true; });
            ok.IsEnabled=unit.SelectedIndex>=0;
            unit.SelectionChanged+=delegate { ok.IsEnabled=unit.SelectedIndex>=0; };
            if (dialog.ShowDialog()!=true) return;
            double scale=new[]{.001,.01,1}[unit.SelectedIndex];
            int up=axis.SelectedIndex;
            bool center=ground.IsChecked==true;
            ImportFile(file,scale,up,center,replacing);
        }

        internal void ImportFile(string file,double scale,int up,bool center,bool replacing)
        {
            var original=draft.Copy();
            bool fresh=saved==null && !dirty && original.Nodes.Count==1;
            bool fillAssembly=!fresh && !replacing && original.Collisions.Bodies.Count==0 &&
                original.Nodes.Any(n=>n.Kind!="Root" && n.Kind!="Group");
            string strategy=modes[mode.SelectedIndex],warning=null;
            ModelEntry imported=null;
            Work(T("正在检查文件大小并读取资源…","Checking size and reading assets…"),token=>{
                Action<string> progress=stage=>Dispatcher.BeginInvoke(new Action(delegate {
                    if (!closed && operation!=null && operation.Token==token) Status(stage);
                }));
                var part=imports.Parse(file,scale,token,progress);
                token.ThrowIfCancellationRequested();
                var next=CadImport.Attach(original,part,replacing,up,center);
                progress(T("正在为导入的零件生成碰撞体…","Generating colliders for imported parts…"));
                // Replacing existing geometry must not silently overwrite its fitted or edited bodies.
                try {
                    if (!fresh) part=CollisionModel.Generate(part,"All",strategy,true,token);
                    if (!replacing) next=CollisionModel.Generate(next,fillAssembly ? "All" : "Branch",strategy,true,token);
                } catch (OperationCanceledException) { throw; }
                catch (Exception ex) {
                    warning=T("已导入外观，自动生成碰撞体失败 · ","Visual imported. Collider generation failed · ")+ex.Message;
                }
                token.ThrowIfCancellationRequested();
                // Attach has applied the chosen axis and origin to the source root.
                // Keep that resource independently when importing into an assembly.
                var name=Path.GetFileNameWithoutExtension(file);
                if (name.Length>70) name=name.Substring(0,70);
                name=name.Trim().TrimEnd('.').TrimEnd();
                if (name.Length==0) name=T("导入模型","Imported model");
                imported=store.Save(name,fresh ? next : part,null,true);
                return next;
            },m=>{
                library.ItemsSource=library.Items.Cast<ModelEntry>().Concat(new[]{imported}).ToArray();
                if (fresh) Set(m,imported);
                else {
                    if (m.Collisions.Bodies.Count!=0) RevealCollisions();
                    Commit(m,true);
                }
                if (warning!=null) Status(warning,true);
                else if (replacing) Status(T("已替换外观，请检查关联碰撞体并按需重新生成。","Visual replaced. Review the linked colliders and regenerate as needed."));
                else if (fillAssembly) Status(T("原模型尚未配置碰撞体，已为整车生成。请检查后保存。",
                    "The model had no colliders. Generated fits for the entire robot. Review before saving."));
                else Status(T("已导入模型资源 · 节点数 ","Resource imported · nodes ")+m.Nodes.Count);
            });
        }

        void Create(string kind,string name)
        {
            string warning=null;
            Change(m=>{
                var n=RobotNode.Create(kind,name,m.Selected);
                m.Find(n.Parent).Expanded=true;
                m.Nodes.Add(n);
                m.Selected=n.Id;
                // Keep unconfigured Stage 1 projects on their compatibility chassis.
                // A single primitive has one direct fit and needs no mesh analysis.
                var collision=m.Collisions;
                if (kind=="Group" || (saved!=null && collision.Bodies.Count==0)) return;
                string strategy=modes[mode.SelectedIndex];
                var shape=CollisionGenerator.Generate(n,null,strategy,CancellationToken.None).Single();
                if (collision.Bodies.Count>=CollisionModel.MaxStored || collision.Bodies.Count(c=>c.Enabled)>=CollisionModel.MaxBodies ||
                    collision.Bodies.Sum(c=>CollisionScene.VertexCount(c))+CollisionScene.VertexCount(shape)>CollisionModel.MaxVertices) {
                    warning=T("已创建外观，碰撞体数量或顶点超过上限。","Visual created. Collider or vertex limit exceeded.");
                    return;
                }
                collision.Mode=strategy;
                collision.Parameters=CollisionGenerator.Parameters(strategy);
                shape.Method="Auto";
                shape.Source=CollisionModel.Source(m,n.Id);
                shape.Recipe=strategy+" "+collision.Parameters;
                collision.Bodies.Add(shape);
                RevealCollisions();
            });
            if (warning!=null) Status(warning,true);
        }

        void Change(Action<RobotModel> edit,string select=null)
        {
            try {
                var next=draft.Copy();
                edit(next);
                next.Validate();
                Commit(next,true,select);
            } catch (Exception ex) { Status(ex.Message,true); Inspect(); }
        }

        void Commit(RobotModel next,bool fit,string select=null)
        {
            selectedBody=next.Collisions.Bodies.FirstOrDefault(c=>c.Id==select);
            draft=next; dirty=true; UpdateTitle(); Rebuild(fit);
        }

        void Rebuild(bool fit)
        {
            syncing=true;
            rows.Clear(); tree.Items.Clear();
            tree.Items.Add(Row(draft.Root,draft.Nodes.ToLookup(n=>n.Parent),draft.Collisions.Bodies.ToLookup(c=>c.NodeId)));
            var selected=rows[selectedBody==null ? draft.Selected : selectedBody.Id];
            selected.IsSelected=true;
            syncing=false;
            selected.BringIntoView();
            Inspect(); Render(fit);
        }

        static string Header(RobotNode n) { return (n.Visible ? "" : T("[隐藏] ","[hidden] "))+n.Name; }

        TreeViewItem Row(RobotNode n,ILookup<string,RobotNode> children,ILookup<string,Collider> bodies)
        {
            var item=new TreeViewItem { Tag=n.Id, Header=Header(n), IsExpanded=n.Expanded, Padding=new Thickness(4,5,4,5), ToolTip=n.Id };
            rows.Add(n.Id,item);
            item.Expanded+=delegate { n.Expanded=item.IsExpanded; };
            item.Collapsed+=delegate { n.Expanded=item.IsExpanded; };
            foreach (var body in bodies[n.Id]) {
                var leaf=new TreeViewItem { Tag=body,Header=BodyHeader(body),ToolTip=KindName(body.Type)+" · "+body.Id,
                    Padding=new Thickness(4,4,4,4) };
                rows.Add(body.Id,leaf);
                item.Items.Add(leaf);
            }
            foreach (var child in children[n.Id]) item.Items.Add(Row(child,children,bodies));
            return item;
        }

        void Inspect()
        {
            var node=Current;
            invalid.Clear(); properties.Children.Clear();
            UpdateOverwrite(true);
            replace.IsEnabled=node.Parent!=null && selectedBody==null;
            delete.IsEnabled=node.Parent!=null || selectedBody!=null;
            delete.Content=selectedBody==null ? T("删除选中节点","Delete selection") : T("删除所选碰撞体","Delete collider");
            if (drivePanel) { InspectDrivetrain(); return; }
            if (selectedBody!=null) { InspectBody(selectedBody); return; }
            properties.Children.Add(Caption(T("属性  /  ","Properties  /  ")+KindName(node.Kind)));
            Input(properties,node.Name,v=>node.Name=v,"PartName");
            properties.Children.Add(new TextBlock { Text="ID  "+node.Id, FontSize=11, Foreground=Brushes.SlateGray, TextWrapping=TextWrapping.Wrap });
            if (node.Kind=="Root" && draft.Nodes.Any(n=>n.Part!=null && n.Part.Role=="Intake")) {
                var feed=new CheckBox { Content=T("初始化时添加一颗测试来球","Add incoming test ball at INIT"), IsChecked=draft.FeedTest };
                feed.Click+=delegate { draft.FeedTest=feed.IsChecked==true; Edited(node); };
                properties.Children.Add(feed);
            }
            if (node.Part!=null) {
                var p=node.Part;
                properties.Children.Add(Caption(p.Source+" · "+p.Accuracy+" · "+p.Confidence));
                properties.Children.Add(Caption(p.Material+" · "+p.Key));
                if (p.Role!=null) {
                    Parameter(p.Role+" · kg","PartMass",p.Mass,x=>p.Mass=x);
                    Triple(T("局部惯量 kg·m²","Local inertia kg·m²"),p.Inertia);
                }
            }
            if (node.Kind=="Mecanum") InspectMecanum(node);
            if (node.Physics!=null) InspectChassis(node.Physics);
            if (node.Parent!=null) {
                properties.Children.Add(Caption(T("父节点（保持局部变换）","Parent (keep local transform)")));
                var branch=draft.Branch(node.Id);
                var parents=draft.Nodes.Where(n=>!branch.Contains(n.Id)).ToList();
                var parent=new ComboBox { ItemsSource=parents.Select(n=>n.Name+" · "+n.Id.Substring(0,6)).ToList(),
                    SelectedIndex=parents.FindIndex(n=>n.Id==node.Parent) };
                properties.Children.Add(parent);
                parent.SelectionChanged+=delegate {
                    if (parent.SelectedIndex<0) return;
                    var dest=parents[parent.SelectedIndex].Id;
                    Change(m=>{ m.Find(node.Id).Parent=dest; m.Find(dest).Expanded=true; });
                };
            }
            var visible=new CheckBox { Content=T("可见","Visible"), Margin=new Thickness(2,12,2,2), IsChecked=node.Visible };
            visible.Click+=delegate { node.Visible=visible.IsChecked==true; Edited(node); };
            properties.Children.Add(visible);
            Triple(T("位置  ·  毫米","Position  ·  mm"),node.Position);
            Triple(T("旋转  ·  度  XYZ","Rotation  ·  degrees XYZ"),node.Rotation);
            if (node.Kind!="Mecanum") Triple(T("缩放  ·  倍","Scale  ·  factor"),node.Scale);
            if (node.Kind=="Box") Triple(T("尺寸  ·  毫米","Dimensions  ·  mm"),node.Size);
            if (node.Kind=="Cylinder" || node.Kind=="Sphere") {
                properties.Children.Add(Caption(T("直径  ·  毫米","Diameter  ·  mm")));
                Numeric(properties,node.Size,0);
                if (node.Kind=="Cylinder") {
                    properties.Children.Add(Caption(T("高度 Z  ·  毫米","Height Z  ·  mm")));
                    Numeric(properties,node.Size,2);
                }
            }
            if (node.Kind!="Group" && node.Kind!="Root") {
                properties.Children.Add(Caption(T("基础颜色  #RRGGBB / #AARRGGBB","Base color  #RRGGBB / #AARRGGBB")));
                Input(properties,node.Color,v=>node.Color=v);
            }
        }

        void Triple(string title,double[] vector)
        {
            properties.Children.Add(Caption(title));
            var grid=new UniformGrid { Columns=3 };
            properties.Children.Add(grid);
            for (int i=0;i<3;i++) {
                var column=new StackPanel { Margin=new Thickness(2,0,2,0) };
                column.Children.Add(new TextBlock { Text="XYZ"[i].ToString(),FontSize=11 });
                Numeric(column,vector,i);
                grid.Children.Add(column);
            }
        }

        void Numeric(Panel panel,double[] values,int index)
        {
            string field=values==Current.Position ? "PartPosition" : values==Current.Rotation ? "PartRotation" :
                values==Current.Size ? "PartSize" : values==Current.Scale ? "PartScale" : "MassCenter";
            Input(panel,values[index].ToString("R",CultureInfo.InvariantCulture),v=>
                values[index]=Double.Parse(v,NumberStyles.Float,CultureInfo.InvariantCulture),field+"XYZ"[index]);
        }

        void Input(Panel panel,string text,Action<string> apply,string field="")
        {
            var input=new TextBox { Name=field, Text=text, Height=30, MinWidth=0, HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden };
            string last=text;
            var node=Current;
            var body=selectedBody;
            input.TextChanged+=delegate {
                try {
                    apply(input.Text);
                    if (body==null) node.Validate();
                    else body.Validate();
                    last=input.Text;
                    invalid.Remove(input);
                    input.ClearValue(TextBox.BackgroundProperty);
                    if (body==null) Edited(node);
                    else BodyEdited(body,true);
                } catch (Exception) {
                    apply(last);
                    invalid.Add(input); input.Background=Brushes.MistyRose;
                    Status(T("请检查名称、颜色或数值（小数点用 .）","Check names, colors and numbers (use decimal point)."),true);
                }
            };
            panel.Children.Add(input);
        }

        void Edited(RobotNode node)
        {
            rows[node.Id].Header=Header(node);
            dirty=true; UpdateTitle();
            if (invalid.Count==0) Status(T("未保存","Unsaved"));
            Render(false);
        }

        async void Render(bool fit)
        {
            int id=++renderId;
            try {
                if (!fit) await Task.Delay(45);
                if (closed || id!=renderId) return;
                var copy=draft.Copy();
                string selected=selectedBody==null ? null : selectedBody.Id;
                int display=view.SelectedIndex;
                string summary=null;
                var scene=await Task.Run(()=>{
                    copy.Validate();
                    summary=copy.Collisions.Status(copy);
                    return CollisionScene.Build(copy,selected,display);
                });
                if (!closed && id==renderId) {
                    collisionStatus.Text=summary;
                    preview.DisplayLayers(scene,fit);
                }
            } catch (Exception ex) { if (!closed && id==renderId) Status(ex.Message,true); }
        }
    }
}
