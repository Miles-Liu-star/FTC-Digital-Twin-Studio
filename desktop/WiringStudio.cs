using System;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Studio
{
    internal static class HubCad
    {
        // Meshes from REV-31-1595 and REV-31-1153. STEP mm -> world metres, ports face +Z.
        static Model3DGroup Read(string name)
        {
            var result=new Model3DGroup();
            using (var stream=typeof(HubCad).Assembly.GetManifestResourceStream(name+".gz"))
            using (var reader=new BinaryReader(new GZipStream(stream,CompressionMode.Decompress))) {
                int count=reader.ReadInt32();
                for(int i=0;i<count;i++) {
                    int color=reader.ReadInt32(),n=reader.ReadInt32(),k=reader.ReadInt32();
                    var mesh=new MeshGeometry3D();
                    for(int a=0;a<n;a++) {
                        double x=reader.ReadSingle(),y=reader.ReadSingle(),z=reader.ReadSingle();
                        mesh.Positions.Add(new Point3D(-z/1000,-x/1000,y/1000));
                    }
                    for(int a=0;a<k;a++) mesh.TriangleIndices.Add(reader.ReadInt32());
                    var m=new DiffuseMaterial(new SolidColorBrush(Color.FromRgb((byte)(color>>16),(byte)(color>>8),(byte)color)));
                    result.Children.Add(new GeometryModel3D(mesh,m) { BackMaterial=m });
                }
            }
            result.Freeze();
            return result;
        }

        static readonly Lazy<Model3DGroup> control=new Lazy<Model3DGroup>(()=>Read("1595"));
        static readonly Lazy<Model3DGroup> expansion=new Lazy<Model3DGroup>(()=>Read("1153"));
        internal static Model3DGroup Load(RobotHub hub)
        {
            return hub.Type=="ControlHub" ? control.Value : expansion.Value;
        }
    }

    internal sealed partial class WiringStudio : Window
    {
        internal readonly RobotPreview LeftView=new RobotPreview(false,true,true), RightView=new RobotPreview(false,true);
        internal readonly ComboBox Hubs=new ComboBox { Name="WiringHub",MinWidth=165,Margin=new Thickness(4) };
        internal readonly RobotModel Model;
        readonly Grid views=new Grid();
        readonly DockPanel layout=new DockPanel { Margin=new Thickness(14) };
        readonly TextBlock status=new TextBlock { Margin=new Thickness(3,10,3,2),TextWrapping=TextWrapping.Wrap };
        static string T(string zh,string en) { return Ui.Pick(zh,en); }

        readonly TextBlock partNumber=new TextBlock();
        void ViewCaption(RobotPreview view,TextBlock label)
        {
            label.Margin=new Thickness(14,18,120,0);
            label.IsHitTestVisible=false;
            label.VerticalAlignment=VerticalAlignment.Top;
            label.Foreground=Brushes.White;
            label.FontWeight=FontWeights.SemiBold;
            label.TextTrimming=TextTrimming.CharacterEllipsis;
            view.Children.Add(label);
        }

        internal WiringStudio(Window owner,ResourceDictionary styles,RobotProfile profile,RobotModel model,SimulationRuntime session=null)
        {
            Owner=owner;
            Title=T("硬件接线","Hardware Wiring")+"  ·  "+model.DisplayName;
            Icon=Brand.Logo;
            Ui.Apply(this);
            foreach (var type in new[]{typeof(Button),typeof(TextBox),typeof(ComboBox),typeof(ComboBoxItem)})
                if (styles.Contains(type)) Resources[type]=styles[type];
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Width=Math.Min(1390,SystemParameters.WorkArea.Width);
            Height=Math.Min(800,SystemParameters.WorkArea.Height);
            MinWidth=900; MinHeight=540;
            FontSize=14;
            Background=Brushes.WhiteSmoke;
            layout.Background=Background;
            Model=model;
            Session=session;
            ViewCaption(LeftView,partNumber);
            ViewCaption(RightView,new TextBlock { Text=model.DisplayName });
            Content=layout;
            var bar=new DockPanel { Margin=new Thickness(0,0,0,8) };
            DockPanel.SetDock(bar,Dock.Top);
            layout.Children.Add(bar);
            bar.Children.Add(Hubs);
            bar.Children.Add(new TextBlock { Text=T("硬件接线","Hardware Wiring"),FontWeight=FontWeights.SemiBold,FontSize=17,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16,0,4,0) });
            var hint=new TextBlock { Text=T("左键旋转   ·   右键平移   ·   滚轮缩放     /     蓝色可用    青色已连接    灰色未配置    Esc 取消选择",
                "Left drag to orbit   ·   Right drag to pan   ·   Wheel to zoom     /     Blue available    Teal connected    Gray unconfigured    Esc clears selection"),
                Foreground=Brushes.SlateGray,FontSize=12,Margin=new Thickness(3,3,3,1),TextWrapping=TextWrapping.Wrap };
            DockPanel.SetDock(hint,Dock.Bottom);
            layout.Children.Add(hint);
            DockPanel.SetDock(status,Dock.Bottom);
            layout.Children.Add(status);
            layout.Children.Add(views);
            views.ColumnDefinitions.Add(new ColumnDefinition());
            views.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(RightView,1);
            LeftView.Margin=new Thickness(0,0,4,0);
            RightView.Margin=new Thickness(4,0,0,0);
            views.Children.Add(LeftView);
            views.Children.Add(RightView);
            SetupInspector(bar);
            SetupPicking(profile);
            Hubs.ItemsSource=profile.Hubs;
            Hubs.SelectionChanged+=delegate {
                var hub=Hubs.SelectedItem as RobotHub;
                if (hub==null) return;
                partNumber.Text=hub.Type=="ControlHub" ? "Control Hub   /   REV-31-1595" : "Expansion Hub   /   REV-31-1153";
                LeftView.Display(HubCad.Load(hub),true);
                SwitchHub(hub);
            };
            Hubs.SelectedIndex=0;
        }
    }
}
