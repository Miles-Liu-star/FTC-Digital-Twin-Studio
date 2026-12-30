using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Studio
{
    // The same draft, tree, preview and cancellable operation as the visual editor.
    internal sealed partial class RobotModelEditor
    {
        static readonly string[] scopes={"All","Selected","Group","Missing"};
        static readonly string[] modes={"Fast","Balanced","Accurate"};
        static readonly string[] shapes={"Box","Sphere","Cylinder","Capsule","ConvexHull"};
        readonly TextBlock collisionStatus=new TextBlock { Name="CollisionStatus",Foreground=Brushes.White,
            Padding=new Thickness(10,8,15,8), TextWrapping=TextWrapping.Wrap, TextAlignment=TextAlignment.Right };
        readonly CheckBox overwrite=new CheckBox { Name="OverwriteAuto", IsChecked=true,
            Content=T("替换未调整的自动项","Replace unedited fits"), Margin=new Thickness(8,1,6,1),
            VerticalAlignment=VerticalAlignment.Center, FontSize=13 };
        readonly CheckBox overwriteEdited=new CheckBox { Name="OverwriteEdited", IsChecked=false,
            Content=T("也替换已调整的自动项","Also replace edited fits"), Margin=new Thickness(8,1,6,1),
            VerticalAlignment=VerticalAlignment.Center, FontSize=13 };
        ComboBox view,mode,scope,shape;
        Collider selectedBody;

        static ComboBox Choice(Panel bar,string name,string label,string[] values)
        {
            var box=new ComboBox { Name=name,ItemsSource=values,SelectedIndex=0,Margin=new Thickness(3),
                Height=32,VerticalAlignment=VerticalAlignment.Center,ToolTip=label };
            AutomationProperties.SetName(box,label);
            bar.Children.Add(box);
            return box;
        }

        void CollisionTools(Panel bar)
        {
            var display=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(12,0,0,0) };
            bar.Children.Add(display);
            display.Children.Add(Caption(T("碰撞视图","Collision View")));
            view=Choice(display,"CollisionView",T("碰撞视图","Collision View"),
                new[]{T("视觉模型","Visual Model"),T("碰撞模型","Collision Model"),T("组合视图","Combined View")});
            view.SelectionChanged+=delegate { if (!syncing) Render(true); };

            var row=new WrapPanel { Margin=new Thickness(8,0,8,6) };
            DockAt(tools,row,Dock.Top);
            scope=Choice(row,"GenerateScope",T("生成范围","Generation scope"),
                new[]{T("整辆机器人","Whole robot"),T("选中节点","Selected node"),
                    T("当前分组","Selected group"),T("未配置节点","Missing only")});
            mode=Choice(row,"GenerateMode",T("拟合精度","Fitting quality"),
                new[]{T("快速 · Fast","Fast"),T("均衡 · Balanced","Balanced"),T("精细 · Accurate","Accurate")});
            overwrite.ToolTip=T("默认保留手动碰撞体及调整过的自动组合。取消勾选时只补充空节点。",
                "Manual colliders and edited sets are kept by default. Uncheck to fill empty nodes only.");
            overwriteEdited.ToolTip=T("仅本次生成会丢弃所选范围的自动项调整。手动创建的碰撞体仍会保留。",
                "Discard edits to automatic sets in this scope for this run only. Manually created colliders are kept.");
            var options=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            options.Children.Add(overwrite);
            options.Children.Add(overwriteEdited);
            row.Children.Add(options);
            ActionButton(row,T("生成碰撞体","Generate Colliders"),Generate).Background=Ink("#006D85");
            scope.SelectionChanged+=delegate { UpdateOverwrite(true); };
            overwrite.Click+=delegate { UpdateOverwrite(true); };
            var add=new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(14,0,0,0) };
            row.Children.Add(add);
            shape=Choice(add,"ColliderType",T("手动碰撞体类型","New collider type"),shapes.Select(KindName).ToArray());
            ActionButton(add,T("添加碰撞体","Add Collider"),AddBody);
        }

        void UpdateOverwrite(bool reset)
        {
            // Rebuild runs while the parent toolbar is still disabled by Work.
            bool canReplace=scope.SelectedIndex>=0 && scopes[scope.SelectedIndex]!="Missing";
            overwrite.IsEnabled=canReplace;
            overwriteEdited.IsEnabled=canReplace && overwrite.IsChecked==true &&
                draft.Collisions.Bodies.Any(c=>c.Method=="Auto" && c.Edited);
            if (reset || !overwriteEdited.IsEnabled) overwriteEdited.IsChecked=false;
        }

        void RevealCollisions()
        {
            if (view.SelectedIndex==0) SetView(2);
        }

        void SetView(int index)
        {
            syncing=true;
            view.SelectedIndex=index;
            syncing=false;
        }

        void Generate()
        {
            if (invalid.Count!=0) { Status(T("请修正红色输入项","Correct the fields in red"),true); return; }
            var original=draft.Copy();
            var selection=selectedBody==null ? null : selectedBody.Id;
            string range=scopes[scope.SelectedIndex],strategy=modes[mode.SelectedIndex];
            bool replaceAuto=overwrite.IsEnabled && overwrite.IsChecked==true;
            bool replaceEdited=overwriteEdited.IsEnabled && overwriteEdited.IsChecked==true;
            overwriteEdited.IsChecked=false;
            Work(T("正在生成碰撞体…","Generating colliders…"),token=>
                CollisionModel.Generate(original,range,strategy,replaceAuto,token,replaceEdited),m=>{
                RevealCollisions();
                Commit(m,true,selection);
                Status(replaceEdited
                    ? T("已重新生成所选范围内的自动项，手动碰撞体已保留。","Regenerated automatic fits in scope. Manual colliders retained.")
                    : T("生成完成，已保留手动碰撞体和调整过的自动组合。","Generation complete. Manual colliders and edited sets retained."));
            });
        }

        void AddBody()
        {
            string type=shapes[shape.SelectedIndex];
            var body=Collider.Create(Current.Id,type,KindName(type)+" "+(draft.Collisions.Bodies.Count+1));
            if (Current.Kind==type) {
                if (type=="Box") body.Size=Current.Size.ToArray();
                else { body.Size[0]=Current.Size[0]/2; body.Size[2]=Current.Size[2]; }
            }
            Change(m=>{
                body.Source=CollisionModel.Source(m,body.NodeId);
                m.Collisions.Bodies.Add(body);
                m.Find(body.NodeId).Expanded=true;
                RevealCollisions();
            },body.Id);
        }

        static string BodyHeader(Collider body)
        {
            return "◇ "+(body.Enabled ? "" : T("[停用] ","[off] "))+(body.Visible ? "" : T("[隐藏] ","[hidden] "))+
                (body.Approximate ? T("[近似] ","[approx.] ") : "")+body.Name;
        }

        void BodyEdited(Collider body,bool edited)
        {
            if (edited && body.Method=="Auto") body.Edited=true;
            UpdateOverwrite(false);
            rows[body.Id].Header=BodyHeader(body);
            dirty=true; UpdateTitle();
            if (invalid.Count==0) Status(T("未保存","Unsaved"));
            Render(false);
        }

        void InspectBody(Collider body)
        {
            properties.Children.Add(Caption(T("碰撞体类型  /  ","Collider Type  /  ")+KindName(body.Type)));
            Input(properties,body.Name,v=>body.Name=v);
            string method=body.Method=="Manual" ? T("手动","Manual") : T("自动","Auto");
            var origin=Caption(T("生成方式  ·  ","Generation Method  ·  ")+method+
                (body.Approximate ? T("  /  近似","  /  Approximation") : ""));
            origin.ToolTip=body.Recipe;
            properties.Children.Add(origin);
            if (body.Type=="Sphere" || body.Type=="Cylinder" || body.Type=="Capsule")
                properties.Children.Add(Caption(T("曲面按凸多面体计算，顶点数 ","Curved surface approximated by a convex polyhedron, vertices ")+
                    CollisionScene.VertexCount(body)));
            var enabled=new CheckBox { Content=T("启用碰撞","Enabled"), Name="ColliderEnabled", IsChecked=body.Enabled, Margin=new Thickness(2,5,2,4) };
            enabled.Click+=delegate { body.Enabled=enabled.IsChecked==true; BodyEdited(body,true); };
            properties.Children.Add(enabled);
            var visible=new CheckBox { Content=T("显示预览（不影响碰撞）","Show preview (display only)"), Name="ColliderVisible",
                IsChecked=body.Visible,Margin=new Thickness(2,5,2,4) };
            visible.Click+=delegate { body.Visible=visible.IsChecked==true; BodyEdited(body,false); };
            properties.Children.Add(visible);
            Triple(T("局部位置  ·  毫米","Local position  ·  mm"),body.Position);
            Triple(T("局部旋转  ·  度 XYZ","Local rotation  ·  degrees XYZ"),body.Rotation);
            if (body.Type=="Box") Triple(T("尺寸  ·  毫米","Dimensions  ·  mm"),body.Size);
            else if (body.Type=="ConvexHull") {
                Triple(T("凸包缩放  ·  倍","Hull scale  ·  factor"),body.Size);
                EditHull(body);
            }
            else {
                properties.Children.Add(Caption(T("半径  ·  毫米","Radius  ·  mm")));
                Numeric(properties,body.Size,0);
                if (body.Type!="Sphere") {
                    properties.Children.Add(Caption(body.Type=="Capsule"
                        ? T("直段高度 Z  ·  毫米（不含两端）","Straight length Z  ·  mm (excludes caps)")
                        : T("高度 Z  ·  毫米","Height Z  ·  mm")));
                    Numeric(properties,body.Size,2);
                }
            }
            string stamp=CollisionModel.Source(draft,body.NodeId);
            if (stamp!=body.Source) {
                properties.Children.Add(Caption(T("关联几何已变更，请检查拟合。","Linked geometry changed. Check the fit.")));
                ActionButton(properties,T("确认此碰撞体仍适用","Confirm fit"),delegate {
                    body.Source=stamp;
                    BodyEdited(body,false);
                    Inspect();
                });
            }
            properties.Children.Add(Caption("ID  "+body.Id));
        }

        void EditHull(Collider body)
        {
            var panel=new StackPanel();
            var section=new Expander { Content=panel,Margin=new Thickness(2,10,2,0) };
            string label=T("凸包顶点  ·  ","Hull vertices  ·  ");
            section.Header=label+body.Hull.Length/3;
            properties.Children.Add(section);
            string hint=T("每行 X Y Z（毫米），输入 4 至 64 个不共面的点。","Enter X Y Z in mm per line, 4 to 64 non-coplanar points.");
            panel.Children.Add(Caption(hint));
            var editor=new TextBox { Name="HullVertices",Height=120,AcceptsReturn=true,MaxLength=8192,
                VerticalContentAlignment=VerticalAlignment.Top, HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Text=String.Join(Environment.NewLine,
                    Enumerable.Range(0,body.Hull.Length/3).Select(i=>String.Join(" ",body.Hull.Skip(i*3).Take(3)
                        .Select(n=>n.ToString("R",CultureInfo.InvariantCulture))))) };
            panel.Children.Add(editor);
            editor.TextChanged+=delegate {
                try {
                    var candidate=body.Copy();
                    candidate.Hull=editor.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).SelectMany(line=>{
                        var xyz=line.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                        if (xyz.Length!=3) throw new FormatException();
                        return xyz.Select(value=>Double.Parse(value,NumberStyles.Float,CultureInfo.InvariantCulture));
                    }).ToArray();
                    candidate.Validate();
                    CollisionScene.ValidateGeometry(draft,CancellationToken.None,candidate);
                    RobotModel.Require(draft.Collisions.Bodies.Sum(c=>CollisionScene.VertexCount(c))
                        +(candidate.Hull.Length-body.Hull.Length)/3<=CollisionModel.MaxVertices,
                        T("碰撞顶点超过上限","Collider vertex limit exceeded"));
                    body.Hull=candidate.Hull;
                    section.Header=label+body.Hull.Length/3;
                    invalid.Remove(editor);
                    editor.ClearValue(TextBox.BackgroundProperty);
                    BodyEdited(body,true);
                } catch (Exception ex) {
                    invalid.Add(editor);
                    editor.Background=Brushes.MistyRose;
                    Status(ex is InvalidDataException ? ex.Message+" · "+hint : hint,true);
                }
            };
        }
    }
}
