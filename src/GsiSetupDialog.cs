using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FysZeRewardOverlay;

internal sealed class GsiSetupDialog : Window
{
    internal GsiSetupDialog(GsiSetup setup, Window? owner)
    {
        Title = "首次使用 · CS2 GSI";
        Width = Math.Min(530, SystemParameters.WorkArea.Width);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (owner?.IsVisible == true) Owner = owner;
        ShowInTaskbar = Owner is null;
        Background = OverlayWindow.Brush("#18181B");
        FontFamily = new FontFamily("Microsoft YaHei UI");
        FontSize = 13;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/FysZeRewardOverlay;component/SettingsTheme.xaml")
        });
        var panel = new StackPanel();
        Content = new Border { Background = Background, Padding = new Thickness(24), Child = panel };
        var title = OverlayWindow.Text("CS2 游戏状态集成（GSI）", 20, "#F0F0F2", true);
        panel.Children.Add(title);
        var status = Paragraph(setup.Description, setup.Status == GsiStatus.Current ? "#A4ED86" : "#F4D799");
        status.FontWeight = FontWeights.SemiBold;
        Paragraph($"GSI 让 CS2 向本机 127.0.0.1:{GsiListener.Port} 推送地图和玩家数据，用于竞技战绩、KZ 地图探测和击杀估算。");
        Paragraph("不配置也能使用屏幕准心，并通过直播助手叠层文本查看 ZE 奖励和地图参数。以后可在「设置 → 数据与文件」中配置。");
        if (setup.CanConfigure)
        {
            var note = Paragraph("自动配置会写入下方文件。后续升级会同步更新本工具的标准配置。如果游戏正在运行，请在配置后重启 CS2。", "#ACB4C1");
            note.FontSize = 12;
            var path = Paragraph(System.IO.Path.Combine(setup.DirectoryPath!, GsiListener.ConfigFileName), "#ACB4C1");
            path.FontSize = 12;
            path.Margin = new Thickness(0, 4, 0, 0);
        }
        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        panel.Children.Add(footer);
        var skip = Add(setup.CanConfigure ? "暂不配置" : "继续使用");
        skip.IsCancel = skip.IsDefault = true;
        if (setup.CanConfigure)
        {
            var accept = Add(setup.Status == GsiStatus.Legacy ? "更新配置" : "自动配置");
            accept.Background = OverlayWindow.Brush("#006BD0");
            accept.Click += (_, _) => DialogResult = true;
        }

        TextBlock Paragraph(string text, string color = "#D1D5DC")
        {
            var block = OverlayWindow.Text(text, 13, color);
            block.TextWrapping = TextWrapping.Wrap;
            block.LineHeight = 21;
            block.Margin = new Thickness(0, 13, 0, 0);
            panel.Children.Add(block);
            return block;
        }

        Button Add(string label)
        {
            var button = new Button
            {
                Content = label, Style = (Style)FindResource("SettingsButton"), Margin = new Thickness(8, 0, 0, 0)
            };
            footer.Children.Add(button);
            return button;
        }
    }
}
