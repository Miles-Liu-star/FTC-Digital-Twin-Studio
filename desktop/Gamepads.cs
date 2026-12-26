using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Studio
{
    // Every frame is a full snapshot. A key release, a lost mouse capture or a
    // window switch must never leave a previous frame's controls latched.
    internal sealed class Gamepads
    {
        readonly Dictionary<Key, Button> buttons = new Dictionary<Key, Button>();
        readonly HashSet<Key> down = new HashSet<Key>();
        Key mouse;

        public Gamepads(Window window)
        {
            var one = (Panel)window.FindName("Pad1");
            var two = (Panel)window.FindName("Pad2");
            Add(one, "前", Key.W); Add(one, "后", Key.S);
            Add(one, "左", Key.A); Add(one, "右", Key.D);
            Add(one, "左转", Key.Q); Add(one, "右转", Key.E);
            Add(one, "慢速", Key.LeftShift, "Shift"); Add(one, "LT", Key.F); Add(one, "RT", Key.R);
            Add(one, "A", Key.Z); Add(one, "B", Key.X); Add(one, "X", Key.C); Add(one, "Y", Key.V);
            Add(one, "Back", Key.U); Add(one, "Guide", Key.J); Add(one, "Start", Key.H);
            Add(one, "LB", Key.G); Add(one, "RB", Key.T);

            Add(two, "上", Key.Up, "↑"); Add(two, "下", Key.Down, "↓");
            Add(two, "左", Key.Left, "←"); Add(two, "右", Key.Right, "→");
            Add(two, "LT", Key.I); Add(two, "RT", Key.O);
            Add(two, "A", Key.D1, "1"); Add(two, "B", Key.D2, "2");
            Add(two, "X", Key.D3, "3"); Add(two, "Y", Key.D4, "4");
            Add(two, "LB", Key.K); Add(two, "RB", Key.L);

            var modes = (ComboBox)window.FindName("Modes");
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (modes.IsDropDownOpen || !buttons.ContainsKey(e.Key) ||
                    (Keyboard.Modifiers & ~ModifierKeys.Shift) != 0) return;
                if (!e.IsRepeat && down.Add(e.Key)) Highlight(e.Key);
                e.Handled = true;
            };
            window.PreviewKeyUp += delegate(object sender, KeyEventArgs e) {
                if (down.Remove(e.Key)) {
                    Highlight(e.Key);
                    e.Handled = true;
                }
            };
            window.Deactivated += delegate { Clear(); };
            modes.DropDownOpened += delegate { Clear(); };
        }

        void Add(Panel parent, string label, Key key, string hint = null)
        {
            var content = new StackPanel { Orientation = Orientation.Vertical };
            content.Children.Add(new TextBlock { Text = label, TextAlignment = TextAlignment.Center,
                FontWeight = FontWeights.SemiBold });
            content.Children.Add(new TextBlock { Text = hint ?? key.ToString(), TextAlignment = TextAlignment.Center,
                FontSize = 12, Opacity = 0.78 });
            var button = new Button { Content = content, Height = 43, Margin = new Thickness(3),
                Padding = new Thickness(0), Focusable = false };
            buttons.Add(key, button);
            parent.Children.Add(button);
            button.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (button.CaptureMouse()) {
                    mouse = key;
                    Highlight(key);
                }
                e.Handled = true;
            };
            button.PreviewMouseLeftButtonUp += delegate { button.ReleaseMouseCapture(); };
            button.LostMouseCapture += delegate { mouse = Key.None; Highlight(key); };
        }

        bool Held(Key key) { return down.Contains(key) || mouse == key; }

        void Highlight(Key key)
        {
            var button = buttons[key];
            if (Held(key)) {
                button.Background = Brushes.RoyalBlue;
                button.Foreground = Brushes.White;
            } else {
                button.ClearValue(Control.BackgroundProperty);
                button.ClearValue(Control.ForegroundProperty);
            }
        }

        public void Clear()
        {
            down.Clear();
            if (mouse != Key.None) buttons[mouse].ReleaseMouseCapture();
            mouse = Key.None;
            foreach (var key in buttons.Keys) Highlight(key);
        }

        double Axis(Key plus, Key minus)
        {
            return ((Held(plus) ? 1 : 0) - (Held(minus) ? 1 : 0)) * (Held(Key.LeftShift) ? 0.4 : 1);
        }

        public object Frame(string command)
        {
            return new {
                cmd = command,
                gamepad1 = new {
                    left_stick_y = Axis(Key.S, Key.W), left_stick_x = Axis(Key.D, Key.A),
                    right_stick_x = Axis(Key.E, Key.Q),
                    a = Held(Key.Z), b = Held(Key.X), x = Held(Key.C), y = Held(Key.V),
                    back = Held(Key.U), guide = Held(Key.J), start = Held(Key.H),
                    left_trigger = Held(Key.F) ? 1 : 0, right_trigger = Held(Key.R) ? 1 : 0,
                    left_bumper = Held(Key.G), right_bumper = Held(Key.T)
                },
                gamepad2 = new {
                    dpad_up = Held(Key.Up), dpad_down = Held(Key.Down),
                    dpad_left = Held(Key.Left), dpad_right = Held(Key.Right),
                    a = Held(Key.D1), b = Held(Key.D2), x = Held(Key.D3), y = Held(Key.D4),
                    left_trigger = Held(Key.I) ? 1 : 0, right_trigger = Held(Key.O) ? 1 : 0,
                    left_bumper = Held(Key.K), right_bumper = Held(Key.L)
                }
            };
        }
    }
}
