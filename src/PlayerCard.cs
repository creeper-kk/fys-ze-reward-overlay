using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static FysZeRewardOverlay.OverlayWindow;

namespace FysZeRewardOverlay;

public enum PlayerHost { Parameters, Rewards }

public sealed record PlayerAppearance
{
    [JsonConverter(typeof(JsonStringEnumConverter<PlayerHost>))]
    public PlayerHost Host { get; init; }
    public string FontFamily { get; init; } = FontCatalog.DefaultName;
    public double Scale { get; init; } = 1;
    public double BackgroundOpacity { get; init; } = 0.65;
    public int RowSpacing { get; init; } = 4;
    public HashSet<PlayerField> HiddenFields { get; init; } = PlayerItem.All.Where(i => !i.Default).Select(i => i.Field).ToHashSet();
    public Dictionary<PlayerField, OverlayTextStyle> Styles { get; init; } = new();

    internal static readonly Dictionary<PlayerField, string> Labels = new(
        PlayerItem.All.ToDictionary(i => i.Field, i => i.Label)) { [PlayerField.Label] = "项目名称" };

    internal static OverlayTextStyle DefaultFor(PlayerField field) => field switch
    {
        PlayerField.Label => new(14, "#C1CCDA", 400),
        PlayerField.Kills or PlayerField.HeadshotRate => new(17, "#A4ED86", 600),
        PlayerField.Deaths => new(17, "#FF9D91", 600),
        PlayerField.Assists => new(17, "#8FCAFF", 600),
        _ => new(17, "#F6F8FA", 600)
    };

    internal OverlayTextStyle Style(PlayerField field) =>
        Styles.GetValueOrDefault(field, new OverlayTextStyle())
            .WithFallback(Styles.GetValueOrDefault(PlayerField.Global, new OverlayTextStyle()))
            .WithFallback(DefaultFor(field));

    internal PlayerAppearance Validated() => this with
    {
        Host = Enum.IsDefined(Host) ? Host : PlayerHost.Parameters,
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? FontCatalog.DefaultName : FontFamily,
        Scale = Math.Clamp(Scale, Settings.MinScale, Settings.MaxScale),
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0, 1),
        RowSpacing = Math.Clamp(RowSpacing, 0, Settings.MaxRowSpacing),
        HiddenFields = (HiddenFields ?? new()).Where(f => Enum.IsDefined(f) && f > PlayerField.Label).ToHashSet(),
        Styles = (Styles ?? new()).Where(p => Enum.IsDefined(p.Key) && p.Value is not null)
            .ToDictionary(p => p.Key, p => p.Value.Validated())
    };
}

internal sealed class PlayerCard : Grid
{
    private readonly Dictionary<PlayerField, TextBlock> values = new();
    private PlayerAppearance? appearance;
    private bool moving;

    internal void Render(PlayerSnapshot data, PlayerAppearance style, bool move = false)
    {
        if (appearance != style || moving != move)
        {
            appearance = style;
            moving = move;
            Build(style);
        }
        foreach (var (field, block) in values)
            if (block.Text != data[field]) block.Text = data[field];
    }

    private void Build(PlayerAppearance style)
    {
        Children.Clear();
        values.Clear();
        var items = PlayerItem.All.Where(i => !style.HiddenFields.Contains(i.Field)).ToArray();
        if (items.Length == 0 && !moving) return;
        var rows = new Grid();
        rows.ColumnDefinitions.Add(new ColumnDefinition());
        rows.ColumnDefinitions.Add(new ColumnDefinition());
        var labelStyle = style.Style(PlayerField.Label);
        double size = Math.Max(labelStyle.Size!.Value, items.Select(i => style.Style(i.Field).Size!.Value).DefaultIfEmpty(17).Max());
        int col = 0;
        foreach (var item in items)
        {
            bool wide = item.Field is PlayerField.Inventory or PlayerField.SteamId or PlayerField.Name or PlayerField.Paint;
            if (wide) col = 0;
            if (col == 0) rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cell = new Grid { Margin = new Thickness(10, 3 + style.RowSpacing / 2d, 10, 3 + style.RowSpacing / 2d) };
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cell.ColumnDefinitions.Add(new ColumnDefinition());
            var label = Text(item.Label, 14, "#FFFFFF");
            OverlayTypography.Apply(label, labelStyle);
            label.Margin = new Thickness(0, 0, 10, 0);
            cell.Children.Add(label);
            var value = Text("", 17, "#FFFFFF");
            OverlayTypography.Apply(value, style.Style(item.Field));
            value.TextWrapping = TextWrapping.Wrap;
            value.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(value, 1);
            cell.Children.Add(value);
            values.Add(item.Field, value);
            SetRow(cell, rows.RowDefinitions.Count - 1);
            SetColumn(cell, col);
            if (wide) SetColumnSpan(cell, 2);
            rows.Children.Add(cell);
            col = wide ? 0 : 1 - col;
        }
        var bg = Brush("#10161F");
        bg.Opacity = style.BackgroundOpacity;
        var frame = new Border
        {
            Background = bg, Padding = new Thickness(8, 8, 8, 8), CornerRadius = new CornerRadius(10),
            Width = Math.Max(430, size * 26), Child = rows, LayoutTransform = new ScaleTransform(style.Scale, style.Scale)
        };
        TextElement.SetFontFamily(frame, FontCatalog.Resolve(style.FontFamily));
        Children.Add(frame);
        if (moving) Children.Add(new Border
        {
            Background = Brush("#01000000"), BorderBrush = Brush("#A4ED86"),
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10 * style.Scale)
        });
    }
}
