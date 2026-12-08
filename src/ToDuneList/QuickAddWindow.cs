using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ToDuneList;

/// <summary>
/// The quick-add box: pops up from the quick-add hotkey, takes one item, and hands the
/// keyboard straight back to whatever had it (the game). Enter adds, Esc or clicking away cancels.
/// </summary>
public sealed class QuickAddWindow : Window
{
    private readonly TextBox _box = new() { MaxLength = 200, Padding = new Thickness(6, 3, 6, 3) };
    private readonly ScaleTransform _scale = new(1, 1);
    private IntPtr _prevForeground;

    public event Action<string>? Submitted;

    public QuickAddWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        Foreground = (Brush)FindResource("Ink");
        Title = "To-Dune List: quick add";

        var hint = new TextBlock
        {
            Text = "Add to the list… (Enter adds, Esc cancels)",
            Foreground = (Brush)FindResource("Done"),
            IsHitTestVisible = false,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _box.TextChanged += (_, _) => hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var field = new Grid();
        field.Children.Add(_box);
        field.Children.Add(hint);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Quick add", Foreground = (Brush)FindResource("Soft"), FontSize = 12, Margin = new Thickness(2, 0, 0, 6) });
        panel.Children.Add(field);

        Content = new Border
        {
            Background = (Brush)FindResource("Panel"),
            BorderBrush = (Brush)FindResource("Accent"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10),
            Child = panel,
            LayoutTransform = _scale,
        };

        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                var text = _box.Text.Trim();
                Dismiss(restoreFocus: true);
                if (text.Length > 0) Submitted?.Invoke(text);
            }
            else if (e.Key == Key.Escape) { e.Handled = true; Dismiss(restoreFocus: true); }
        };
        // Clicking somewhere else cancels; that click already chose where focus goes.
        // Windows can send a stray deactivate while the box is taking focus from the game, so only
        // cancel once another window really is in front.
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible && Native.GetForegroundWindow() != new WindowInteropHelper(this).Handle) Dismiss(restoreFocus: false);
        }, DispatcherPriority.Background);
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetExStyle(hwnd, Native.GetExStyle(hwnd) | Native.WS_EX_TOOLWINDOW);
        };
    }

    public void Open(double left, double top, double width, double scale)
    {
        var fg = Native.GetForegroundWindow();
        var self = new WindowInteropHelper(this).Handle;
        if (fg != IntPtr.Zero && fg != self) _prevForeground = fg;
        _scale.ScaleX = _scale.ScaleY = scale;
        Left = left; Top = top; Width = width;
        _box.Text = "";
        Show();
        // The hotkey press lets this app take the foreground; only fall back to the forceful way if Windows refuses.
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!Native.SetForegroundWindow(hwnd)) Native.ForceForeground(hwnd);
        Activate();
        Dispatcher.BeginInvoke(() => { Activate(); _box.Focus(); Keyboard.Focus(_box); }, DispatcherPriority.Input);
    }

    private void Dismiss(bool restoreFocus)
    {
        Hide();
        if (restoreFocus && _prevForeground != IntPtr.Zero && Native.IsWindow(_prevForeground))
            Native.SetForegroundWindow(_prevForeground);
    }
}
