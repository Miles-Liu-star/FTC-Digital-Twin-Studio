using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Studio
{
    internal sealed partial class WiringStudio
    {
        readonly StackPanel fields=new StackPanel { Margin=new Thickness(14,0,2,0) };
        readonly ScrollViewer sidebar=new ScrollViewer { Name="LinkInspector",Width=268,Visibility=Visibility.Collapsed,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
        readonly Button save=new Button { Name="SaveWiring",Content=T("保存接线","Save wiring"),Margin=new Thickness(4) };
        bool saving,invalid;
        internal Func<Task> Commit;
        SimulationRuntime Session;
        readonly Button probe=new Button { Name="TestLink",Content=T("测试连接","Test link"),Margin=new Thickness(4),Visibility=Visibility.Collapsed };

        internal void Unmatched(int count)
        {
            status.Text=T("当前配置无法匹配的旧连接已隔离。保存前请核对。数量 ","Unmatched links excluded. Review before saving. Count ")+count;
        }

        void SetupInspector(DockPanel bar)
        {
            DockPanel.SetDock(sidebar,Dock.Right);
            sidebar.Content=fields;
            layout.Children.Insert(layout.Children.Count-1,sidebar);
            save.Background=Brushes.Teal;
            DockPanel.SetDock(probe,Dock.Right);
            bar.Children.Insert(0,probe);
            probe.Click+=async delegate {
                if (invalid || Selected==null || Session==null) return;
                try {
                    layout.IsEnabled=false;
                    var frame=await Session.TestBinding(Model,Selected.Id);
                    double value;
                    if (frame.outputs==null || !frame.outputs.TryGetValue(Selected.NodeId,out value))
                        throw new InvalidOperationException(frame.error ?? T("测试失败","Test failed"));
                    status.Text=T("独立测试 0.2 秒   ·   ","Isolated 0.2 s test   ·   ")+Selected.HardwareName+"  →  "+
                        Model.Find(Selected.NodeId).Name+"   "+value.ToString("0.###")+(Selected.Motor ? "°" : Selected.DeviceType=="Servo" ? T(" 位置"," position") : T(" 功率"," power"));
                } catch(Exception error) { status.Text=error.Message; }
                finally { layout.IsEnabled=true; }
            };
            DockPanel.SetDock(save,Dock.Right);
            bar.Children.Insert(0,save);
            save.Click+=async delegate {
                if (saving || invalid || Commit==null) return;
                try {
                    saving=true;
                    layout.IsEnabled=false;
                    Model.Validate();
                    await Commit();
                    Dirty=false;
                    saving=false;
                    Close();
                } catch(Exception error) { status.Text=error.Message; }
                finally { saving=false; layout.IsEnabled=true; }
            };
            Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
                e.Cancel=saving || Dirty && MessageBox.Show(this,T("放弃未保存的接线修改？","Discard unsaved wiring?"),
                    Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes;
            };
        }

        void Label(string text,bool heading=false)
        {
            fields.Children.Add(new TextBlock { Text=text,TextWrapping=TextWrapping.Wrap,
                FontWeight=heading ? FontWeights.SemiBold : FontWeights.Normal,FontSize=heading ? 16 : 14,
                Foreground=heading ? Brushes.DarkSlateGray : Brushes.Black,Margin=new Thickness(1,9,1,4) });
        }

        partial void InspectLink()
        {
            var b=Selected;
            invalid=false;
            save.IsEnabled=true;
            probe.Visibility=b!=null && Session!=null ? Visibility.Visible : Visibility.Collapsed;
            probe.IsEnabled=b!=null && b.Enabled;
            fields.Children.Clear();
            sidebar.Visibility=b==null ? Visibility.Collapsed : Visibility.Visible;
            if (b==null) return;
            var d=configuration.Devices.FirstOrDefault(x=>Wiring.Matches(b,x));
            Label(T("连接属性","Connection"),true);
            Label(d==null ? T("未匹配设备","Missing device") : d.Hub.Name+" / "+d.Bank+" "+d.Port);
            Label((d==null ? b.DeviceType : SensorCatalog.Labels[d.Kind])+"  ·  HardwareMap\n"+(d==null ? b.HardwareName : d.Name));
            Label("→  "+Model.Find(b.NodeId).Name);
            if (!b.Enabled) Label(T("当前连接已停用","Link disabled"));
            if (b.Motor && d!=null) {
                Label(T("电机方向","Motor direction"),true);
                var direction=new ComboBox { Name="LinkDirection",ItemsSource=new[]{"FORWARD","REVERSE"},SelectedIndex=b.Direction==1 ? 0 : 1 };
                fields.Children.Add(direction);
                direction.SelectionChanged+=delegate {
                    b.Direction=direction.SelectedIndex==0 ? 1 : -1;
                    Dirty=true;
                };
                Label(T("编码器每转计数 · 可留空","Encoder ticks / rev · optional"),true);
                var ticks=new TextBox { Name="LinkTicks",Text=b.TicksPerRevolution.HasValue ?
                    b.TicksPerRevolution.Value.ToString("R",CultureInfo.InvariantCulture) : "" };
                fields.Children.Add(ticks);
                ticks.ToolTip=T("留空时沿用测试台映射，未标定物理转速。","Empty uses the bench mapping. Physical speed is uncalibrated.");
                var warning=new TextBlock { Text=T("请输入有限正数或留空。","Enter a positive number or leave blank."),
                    Foreground=Brushes.Firebrick,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed };
                fields.Children.Add(warning);
                ticks.TextChanged+=delegate {
                    double value=0;
                    bool empty=String.IsNullOrWhiteSpace(ticks.Text);
                    invalid=!empty && (!Double.TryParse(ticks.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out value) ||
                        !(value>0 && value<=Double.MaxValue && 360/value>0 && !Double.IsInfinity(360/value)));
                    warning.Visibility=invalid ? Visibility.Visible : Visibility.Collapsed;
                    save.IsEnabled=!invalid;
                    if (invalid) return;
                    b.TicksPerRevolution=empty ? (double?)null : value;
                    Dirty=true;
                };
            }
            var remove=new Button { Name="Disconnect",Content=T("断开连接","Disconnect"),Background=Brushes.Firebrick,
                Foreground=Brushes.White,Margin=new Thickness(0,24,0,0) };
            fields.Children.Add(remove);
            remove.Click+=delegate {
                Model.Bindings.Remove(b);
                Wiring.SyncWheels(Model);
                Dirty=true;
                SelectLink(null);
            };
        }
    }
}
