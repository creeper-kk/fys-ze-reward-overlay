using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace FysZeRewardOverlay;

internal static class WindowFrame
{
    private const double Radius = 12;

    internal static void LoadTheme(Window window) =>
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/FysZeRewardOverlay;component/SettingsTheme.xaml")
        });

    internal static void Apply(Window window, FrameworkElement root)
    {
        window.WindowStyle = WindowStyle.None;
        window.UseLayoutRounding = true;
        bool resizable = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = resizable ? 29 : 34, ResizeBorderThickness = new Thickness(resizable ? 5 : 0),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(Radius),
            UseAeroCaptionButtons = false
        });
        window.Content = root;
        root.SizeChanged += (_, _) => UpdateClip();
        window.StateChanged += (_, _) => UpdateClip();
        void UpdateClip() => root.Clip = window.WindowState == WindowState.Maximized ? null :
            new RectangleGeometry(new Rect(root.RenderSize), Radius, Radius);
    }

    internal static void Dialog(Window window, FrameworkElement content)
    {
        LoadTheme(window);
        var root = new DockPanel { Background = window.Background };
        var header = new DockPanel { Height = 34 };
        var buttons = CaptionButtons(window);
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        var title = OverlayWindow.Text(window.Title, 12, "#B9BCC4");
        title.Margin = new Thickness(16, 0, 0, 0);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(content);
        Apply(window, root);
    }

    internal static StackPanel CaptionButtons(Window window)
    {
        var caption = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 5, 0)
        };
        WindowChrome.SetIsHitTestVisibleInChrome(caption, true);
        if (window.ResizeMode != ResizeMode.NoResize)
        {
            AddButton("最小化", "\uE921", () => SystemCommands.MinimizeWindow(window));
            var maximize = AddButton("最大化", "\uE922", () =>
            {
                if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
                else SystemCommands.MaximizeWindow(window);
            });
            window.StateChanged += (_, _) =>
            {
                bool maximized = window.WindowState == WindowState.Maximized;
                maximize.Content = maximized ? "\uE923" : "\uE922";
                maximize.ToolTip = maximized ? "还原" : "最大化";
                AutomationProperties.SetName(maximize, (string)maximize.ToolTip);
            };
        }
        AddButton("关闭", "\uE8BB", window.Close).Style = (Style)window.FindResource("CloseCaptionButton");
        return caption;

        Button AddButton(string label, string glyph, Action action)
        {
            var button = new Button
            {
                Style = (Style)window.FindResource("CaptionButton"), Content = glyph, ToolTip = label
            };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => action();
            caption.Children.Add(button);
            return button;
        }
    }
}
