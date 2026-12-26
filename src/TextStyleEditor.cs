using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FysZeRewardOverlay;

public sealed partial class SettingsWindow
{
    private sealed class TextStyleEditor<T> where T : struct, Enum
    {
        private readonly ComboBox textTargets = new() { Width = 224, MaxDropDownHeight = 300, SelectedValuePath = nameof(Tag) };
        private readonly TextBox textSize = new();
        private readonly TextBlock textSizePlaceholder = OverlayWindow.Text("", 12, "#A1A1AA");
        private readonly TextBox textColor = new();
        private readonly ComboBox textWeight = new() { Width = 150, MaxDropDownHeight = 300 };
        private readonly Dictionary<T, TextStyleDraft> styleDrafts = new();
        private readonly Dictionary<string, RadioButton> swatches = new();
        private Button resetTextSize = null!;
        private Button resetTextColor = null!;
        internal T Target { get; private set; }
        private bool loadingTextStyle;
        private readonly SettingsWindow owner;
        private readonly Func<T, OverlayTextStyle> defaultStyle;
        private readonly IReadOnlyDictionary<T, string> labels;

        internal void Load(Dictionary<T, OverlayTextStyle> styles, OverlayTextStyle? global = null)
        {
            styleDrafts.Clear();
            foreach (var (field, style) in styles) styleDrafts[field] = TextStyleDraft.FromStyle(style);
            if (global is not null) styleDrafts[default] = TextStyleDraft.FromStyle(global);
            styleDrafts.TryAdd(default, TextStyleDraft.Empty);
            SelectTextTarget(Target);
        }

        internal Dictionary<T, OverlayTextStyle> Read()
        {
            var result = new Dictionary<T, OverlayTextStyle>();
            foreach (var (field, draft) in styleDrafts)
            {
                var style = draft.GetStyle(out _);
                if (style != new OverlayTextStyle()) result[field] = style;
            }
            return result;
        }

        internal bool Validate(Action showEditor)
        {
            foreach (var (field, draft) in styleDrafts)
            {
                draft.GetStyle(out var message);
                if (message is null) continue;
                showEditor();
                SelectTextTarget(field);
                string name = field.Equals(default(T)) ? GlobalTextLabel : labels[field];
                owner.SetError(name + "：" + message);
                textSize.BringIntoView();
                return false;
            }
            return true;
        }

        internal TextStyleEditor(SettingsWindow owner, StackPanel panel, IReadOnlyDictionary<T, string> labels, Func<T, OverlayTextStyle> defaultStyle)
        {
            this.owner = owner;
            this.defaultStyle = defaultStyle;
            this.labels = labels;
            Section(panel, "文字样式");
            textTargets.MinHeight = 34;
            textTargets.Items.Add(new ComboBoxItem { Tag = default(T), Content = GlobalTextLabel });
            foreach (var (field, name) in labels)
                textTargets.Items.Add(new ComboBoxItem { Tag = field, Content = name });
            AutomationProperties.SetName(textTargets, "应用到");
            textTargets.SelectionChanged += (_, _) =>
            {
                if (textTargets.SelectedValue is T field) SelectTextTarget(field);
            };
            AddTextStyleRow(panel, "应用到", textTargets);

            var decrease = owner.Button("A−", () => AdjustSize(-1), false);
            var increase = owner.Button("A＋", () => AdjustSize(1), false);
            decrease.Padding = increase.Padding = new Thickness(6, 4, 6, 4);
            AutomationProperties.SetName(decrease, "减小字号");
            AutomationProperties.SetName(increase, "增大字号");
            StyleTextBox(textSize);
            textSize.Width = 58;
            textSize.ToolTip = $"字号 {OverlayTextStyle.MinSize}～{OverlayTextStyle.MaxSize}";
            textSize.HorizontalContentAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetName(textSize, "字号");
            textSize.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Up or Key.Down)) return;
                AdjustSize(e.Key == Key.Up ? 1 : -1);
                e.Handled = true;
            };
            var sizeInput = new Grid { Margin = new Thickness(0, 0, 8, 0) };
            textSizePlaceholder.HorizontalAlignment = HorizontalAlignment.Center;
            textSizePlaceholder.IsHitTestVisible = false;
            sizeInput.Children.Add(textSize);
            sizeInput.Children.Add(textSizePlaceholder);
            resetTextSize = owner.Button(UseGlobalTextLabel, () => textSize.Text = "", false);
            resetTextSize.Margin = new Thickness(0);
            resetTextSize.Padding = new Thickness(8, 6, 8, 6);
            AddTextStyleRow(panel, "字号", decrease, sizeInput, increase, resetTextSize);

            StyleTextBox(textColor);
            textColor.Width = 80;
            textColor.ToolTip = "#RRGGBB";
            AutomationProperties.SetName(textColor, "自定义十六进制颜色");
            var colorInput = new Grid { Margin = new Thickness(0, 0, 8, 0) };
            var colorPlaceholder = OverlayWindow.Text("#RRGGBB", 11, "#A1A1AA");
            colorPlaceholder.HorizontalAlignment = HorizontalAlignment.Center;
            colorPlaceholder.IsHitTestVisible = false;
            colorInput.Children.Add(textColor);
            colorInput.Children.Add(colorPlaceholder);
            resetTextColor = owner.Button(UseGlobalTextLabel, () => textColor.Text = "", false);
            resetTextColor.Margin = new Thickness(0);
            resetTextColor.Padding = resetTextSize.Padding;
            var pickColor = owner.Button("选色…", () => owner.PickTextColor(textColor, EffectiveTextStyle().Color!), false);
            pickColor.Padding = resetTextColor.Padding;
            AddTextStyleRow(panel, "文字颜色", colorInput, pickColor, resetTextColor);
            panel.Children.Add(owner.BuildColorPalette(textColor, swatches, typeof(T).Name + "Color"));

            textWeight.MinHeight = 34;
            AutomationProperties.SetName(textWeight, "字重");
            foreach (var (value, name) in OverlayTextStyle.Weights)
            {
                textWeight.Items.Add(new ComboBoxItem
                {
                    Content = name, FontWeight = FontWeight.FromOpenTypeWeight(value ?? 400)
                });
            }
            AddTextStyleRow(panel, "字重", textWeight);
            var resetStyle = owner.Button("清除所选项样式", () => LoadTextStyle(TextStyleDraft.Empty), false);
            resetStyle.HorizontalAlignment = HorizontalAlignment.Right;
            resetStyle.Margin = new Thickness(0);
            panel.Children.Add(resetStyle);

            textSize.TextChanged += (_, _) => StoreTextDraft();
            textColor.TextChanged += (_, _) =>
            {
                colorPlaceholder.Visibility = string.IsNullOrWhiteSpace(textColor.Text) ? Visibility.Visible : Visibility.Collapsed;
                StoreTextDraft();
            };
            textWeight.SelectionChanged += (_, _) => StoreTextDraft();
        }

        private void SelectTextTarget(T field)
        {
            if (!Equals(textTargets.SelectedValue, field))
            {
                textTargets.SelectedValue = field;
                return;
            }
            Target = field;
            LoadTextStyle(styleDrafts.GetValueOrDefault(field, TextStyleDraft.Empty));
        }

        private void LoadTextStyle(TextStyleDraft draft)
        {
            loadingTextStyle = true;
            string fallback = Target.Equals(default(T)) ? UseDefaultTextLabel : UseGlobalTextLabel;
            resetTextSize.Content = resetTextColor.Content = fallback;
            AutomationProperties.SetName(resetTextSize, "字号 · " + fallback);
            AutomationProperties.SetName(resetTextColor, "文字颜色 · " + fallback);
            textWeight.SelectedIndex = -1;
            ((ComboBoxItem)textWeight.Items[0]).Content = fallback;
            textWeight.SelectedIndex = draft.WeightIndex;
            textSize.Text = draft.Size;
            textColor.Text = draft.Color;
            loadingTextStyle = false;
            StoreTextDraft();
        }

        private void StoreTextDraft()
        {
            if (loadingTextStyle) return;
            var draft = new TextStyleDraft(textSize.Text, textColor.Text, Math.Max(0, textWeight.SelectedIndex));
            styleDrafts[Target] = draft;
            textSizePlaceholder.Visibility = string.IsNullOrWhiteSpace(draft.Size) ? Visibility.Visible : Visibility.Collapsed;
            textSizePlaceholder.Text = Target.Equals(default(T)) ? "默认" : EffectiveTextStyle().Size?.ToString(CultureInfo.CurrentCulture);
            string selected = draft.Color.Trim().ToUpperInvariant();
            foreach (var entry in swatches) entry.Value.IsChecked = entry.Key == selected;
            owner.UpdatePreview();
        }

        private OverlayTextStyle EffectiveTextStyle()
        {
            var global = styleDrafts[default].GetStyle(out _);
            return styleDrafts[Target].GetStyle(out _).WithFallback(global).WithFallback(defaultStyle(Target));
        }

        private void AdjustSize(int step)
        {
            double size = Math.Clamp(EffectiveTextStyle().Size!.Value + step, OverlayTextStyle.MinSize, OverlayTextStyle.MaxSize);
            textSize.Text = size.ToString(CultureInfo.CurrentCulture);
        }

        private sealed record TextStyleDraft(string Size, string Color, int WeightIndex)
        {
            internal static TextStyleDraft Empty { get; } = new("", "", 0);

            internal static TextStyleDraft FromStyle(OverlayTextStyle style) => new(
                style.Size?.ToString(CultureInfo.CurrentCulture) ?? "", style.Color ?? "",
                Math.Max(0, Array.FindIndex(OverlayTextStyle.Weights, option => option.Value == style.Weight)));

            internal OverlayTextStyle GetStyle(out string? error)
            {
                double? size = null;
                string? color = null;
                error = null;
                if (!string.IsNullOrWhiteSpace(Size))
                {
                    if (double.TryParse(Size, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) && OverlayTextStyle.IsValidSize(value))
                        size = value;
                    else error = "字号请输入 8～64 之间的数字，或留空。";
                }
                if (!string.IsNullOrWhiteSpace(Color))
                {
                    var hex = Color.Trim();
                    if (OverlayTextStyle.IsValidColor(hex)) color = hex.ToUpperInvariant();
                    else error ??= "颜色请输入 #RRGGBB 或通过选色按钮设置。";
                }
                return new(size, color, OverlayTextStyle.Weights[WeightIndex].Value);
            }
        }
    }
}
