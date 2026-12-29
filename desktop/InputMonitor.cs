using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Studio
{
    // Display the exact two output snapshots. Ownership decisions live in the input router.
    internal sealed class InputMonitor
    {
        readonly ComboBox modes;
        readonly TextBlock count, hint, status, deviceA, deviceB, keyboardMap;
        readonly PadPanel one, two;
        bool updating;

        public InputMonitor(Window window, Action<InputMode> change)
        {
            modes = (ComboBox)window.FindName("InputModes");
            count = (TextBlock)window.FindName("ControllerCount");
            hint = (TextBlock)window.FindName("InputHint");
            status = (TextBlock)window.FindName("InputStatus");
            deviceA = (TextBlock)window.FindName("DeviceA");
            deviceB = (TextBlock)window.FindName("DeviceB");
            keyboardMap = (TextBlock)window.FindName("KeyboardMap");
            one = new PadPanel((Control)window.FindName("Gamepad1"));
            two = new PadPanel((Control)window.FindName("Gamepad2"));
            modes.SelectionChanged += delegate {
                if (!updating && modes.SelectedIndex >= 0) change((InputMode)modes.SelectedIndex);
            };
        }

        public void Render(InputView view)
        {
            if (modes.SelectedIndex != (int)view.Mode) {
                updating = true;
                try { modes.SelectedIndex = (int)view.Mode; }
                finally { updating = false; }
            }
            count.Text = Ui.Pick("已连接 ", "Connected · ") + view.Count + Ui.Pick(" 个手柄", " controllers");
            hint.Text = view.Hint;
            status.Text = view.Status;
            deviceA.Text = view.DeviceA;
            deviceB.Text = view.DeviceB;
            keyboardMap.Text = view.KeyboardMap;
            keyboardMap.Visibility = String.IsNullOrEmpty(view.KeyboardMap) ? Visibility.Collapsed : Visibility.Visible;
            one.Render(view.Source1, view.One);
            two.Render(view.Source2, view.Two);
        }

        static T Part<T>(Control root, string name) where T : FrameworkElement
        {
            root.ApplyTemplate();
            return (T)root.Template.FindName(name, root);
        }

        sealed class Stick
        {
            readonly TextBlock x, y;
            readonly TranslateTransform dot = new TranslateTransform();
            readonly string side;

            public Stick(Control root, string side)
            {
                this.side = side;
                x = Part<TextBlock>(root, "AxisX");
                y = Part<TextBlock>(root, "AxisY");
                Part<Ellipse>(root, "Dot").RenderTransform = dot;
            }

            public void Render(double axisX, double axisY, bool upPositive)
            {
                const string signed = "+0.00;-0.00; 0.00";
                x.Text = side + "X " + axisX.ToString(signed, CultureInfo.InvariantCulture);
                y.Text = side + "Y " + axisY.ToString(signed, CultureInfo.InvariantCulture);
                // Only the marker is clamped to the circle. Diagonal keyboard values stay ±1.
                double scale = 16 / Math.Max(1, Math.Sqrt(axisX * axisX + axisY * axisY));
                dot.X = axisX * scale;
                dot.Y = (upPositive ? -axisY : axisY) * scale;
            }
        }

        sealed class Trigger
        {
            readonly TextBlock value;
            readonly ScaleTransform scale = new ScaleTransform();

            public Trigger(Control root)
            {
                value = Part<TextBlock>(root, "Value");
                Part<Border>(root, "Fill").RenderTransform = scale;
            }

            public void Render(double level)
            {
                value.Text = level.ToString("0.00", CultureInfo.InvariantCulture);
                scale.ScaleX = level;
            }
        }

        sealed class PadPanel
        {
            static readonly string[] Labels = { "A", "B", "X", "Y", "LB", "RB", "LS", "RS",
                                               "↑", "↓", "←", "→", "Start", "Back", "Guide" };
            static readonly Brush Released = new SolidColorBrush(Color.FromRgb(238, 242, 248));
            static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(79, 100, 129));
            readonly Brush accent;
            readonly TextBlock source;
            readonly Stick left, right;
            readonly Trigger lt, rt;
            readonly Border[] buttons = new Border[Labels.Length];

            public PadPanel(Control root)
            {
                accent = root.Foreground;
                source = Part<TextBlock>(root, "Source");
                left = new Stick(Part<Control>(root, "Left"), "L");
                right = new Stick(Part<Control>(root, "Right"), "R");
                lt = new Trigger(Part<Control>(root, "LT"));
                rt = new Trigger(Part<Control>(root, "RT"));
                var grid = Part<Grid>(root, "Buttons");
                for (int i = 0; i < Labels.Length; i++) {
                    var label = new TextBlock { Text = Labels[i], FontWeight = FontWeights.SemiBold,
                        FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center };
                    var badge = new Border { CornerRadius = new CornerRadius(4), Child = label,
                        Margin = new Thickness(0, 0, i == Labels.Length - 1 ? 0 : 3, 0) };
                    double width = Labels[i].Length > 2 ? 1.75 : 1;
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
                    Grid.SetColumn(badge, i);
                    grid.Children.Add(badge);
                    buttons[i] = badge;
                }
                Render("—", new PadState());
            }

            public void Render(string owner, PadState p)
            {
                source.Text = owner;
                // Keyboard up is +1 in this layout, while SDL stick up is negative.
                bool upPositive = owner == Ui.Pick("键盘", "Keyboard");
                left.Render(p.left_stick_x, p.left_stick_y, upPositive);
                right.Render(p.right_stick_x, p.right_stick_y, upPositive);
                lt.Render(p.left_trigger);
                rt.Render(p.right_trigger);
                var down = new[] { p.a, p.b, p.x, p.y, p.left_bumper, p.right_bumper,
                    p.left_stick_button, p.right_stick_button, p.dpad_up, p.dpad_down,
                    p.dpad_left, p.dpad_right, p.start, p.back, p.guide };
                for (int i = 0; i < buttons.Length; i++) {
                    buttons[i].Background = down[i] ? accent : Released;
                    ((TextBlock)buttons[i].Child).Foreground = down[i] ? Brushes.White : Muted;
                }
            }
        }
    }
}
