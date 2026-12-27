using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NeonTxt
{
    /// <summary>
    /// Minimalist pure-WPF custom control templates eliminating all Windows 7 Aero chrome:
    /// slim translucent capsule scrollbars, borderless ghost buttons, pill buttons,
    /// clean dark/light popup menus, and indicator-bar list items.
    /// </summary>
    public static class MinimalControls
    {
        public static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI");
        public static readonly FontFamily DisplayFont = new FontFamily("Segoe UI Variable Display, Microsoft YaHei UI, Segoe UI");
        public static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");

        private static readonly System.Collections.Generic.Dictionary<string, ControlTemplate> _btnTemplateCache =
            new System.Collections.Generic.Dictionary<string, ControlTemplate>(StringComparer.Ordinal);

        public static ControlTemplate CreateRoundedButtonTemplate(SolidColorBrush hoverBg, double radius)
        {
            string key = hoverBg.Color.ToString() + "|" + radius.ToString("F1");
            ControlTemplate cached;
            if (_btnTemplateCache.TryGetValue(key, out cached))
            {
                return cached;
            }

            ControlTemplate template = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Button.HorizontalContentAlignmentProperty));
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);

            template.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
            template.Triggers.Add(hover);

            Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "bd"));
            template.Triggers.Add(disabled);

            template.Seal();
            _btnTemplateCache[key] = template;
            return template;
        }

        public static Button CreateGhostIconButton(string glyph, string tooltip, ThemePalette theme)
        {
            TextBlock icon = new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Button b = new Button
            {
                Content = icon,
                ToolTip = tooltip,
                Width = 30,
                Height = 30,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = theme.TextSecondary,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Template = CreateRoundedButtonTemplate(theme.HoverBg, 7)
            };
            return b;
        }

        public static Button CreateGhostLabelButton(string glyph, string text, string tooltip, ThemePalette theme)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(glyph))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = glyph,
                    FontFamily = IconFont,
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 1, 6, 0)
                });
            }
            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = UiFont,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            });

            return new Button
            {
                Content = sp,
                ToolTip = tooltip,
                Height = 30,
                Padding = new Thickness(10, 0, 10, 0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = theme.TextSecondary,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Template = CreateRoundedButtonTemplate(theme.HoverBg, 7)
            };
        }

        public static Button CreateActionButton(string text, ThemePalette theme, bool primary)
        {
            return new Button
            {
                Content = text,
                Height = 32,
                Padding = new Thickness(14, 0, 14, 0),
                Background = primary ? theme.Accent : theme.SurfaceBg,
                Foreground = primary ? theme.AccentText : theme.TextPrimary,
                BorderBrush = primary ? theme.Accent : theme.Hairline,
                BorderThickness = new Thickness(1),
                FontFamily = UiFont,
                FontSize = 12.5,
                FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Template = CreateRoundedButtonTemplate(primary ? theme.AccentHover : theme.HoverBg, 7)
            };
        }

        public static Button CreateSubtleDropdownButton(string initialText, ThemePalette theme)
        {
            DockPanel dp = new DockPanel { LastChildFill = true };
            TextBlock chevron = new TextBlock
            {
                Text = "\uE70D",
                FontFamily = IconFont,
                FontSize = 9.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 1, 0, 0)
            };
            DockPanel.SetDock(chevron, Dock.Right);
            dp.Children.Add(chevron);

            TextBlock label = new TextBlock
            {
                Text = initialText,
                FontFamily = UiFont,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            dp.Children.Add(label);

            Button btn = new Button
            {
                Content = dp,
                Tag = label,
                Height = 28,
                Padding = new Thickness(9, 0, 9, 0),
                Background = theme.SurfaceBg,
                Foreground = theme.TextPrimary,
                BorderBrush = theme.Hairline,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Template = CreateRoundedButtonTemplate(theme.HoverBg, 7)
            };
            return btn;
        }

        public static void SetDropdownButtonText(Button btn, string text)
        {
            TextBlock tb = btn.Tag as TextBlock;
            if (tb != null) tb.Text = text;
        }

        public static ContextMenu CreateThemedContextMenu(ThemePalette theme)
        {
            ContextMenu cm = new ContextMenu
            {
                Background = theme.PopupBg,
                Foreground = theme.TextPrimary,
                BorderBrush = theme.Hairline,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                HasDropShadow = true
            };

            ControlTemplate cmTpl = new ControlTemplate(typeof(ContextMenu));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, theme.PopupBg);
            bd.SetValue(Border.BorderBrushProperty, theme.Hairline);
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.PaddingProperty, new Thickness(4));

            FrameworkElementFactory ip = new FrameworkElementFactory(typeof(ItemsPresenter));
            bd.AppendChild(ip);
            cmTpl.VisualTree = bd;
            cm.Template = cmTpl;
            return cm;
        }

        public static MenuItem CreateThemedMenuItem(string header, bool isChecked, ThemePalette theme, RoutedEventHandler onClick)
        {
            MenuItem mi = new MenuItem
            {
                Header = header,
                Foreground = isChecked ? theme.Accent : theme.TextPrimary,
                FontFamily = UiFont,
                FontSize = 12,
                FontWeight = isChecked ? FontWeights.SemiBold : FontWeights.Normal,
                Cursor = Cursors.Hand
            };

            ControlTemplate tpl = new ControlTemplate(typeof(MenuItem));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "miBd";
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bd.SetValue(Border.PaddingProperty, new Thickness(10, 6, 12, 6));
            bd.SetValue(Border.MinWidthProperty, 148.0);

            FrameworkElementFactory row = new FrameworkElementFactory(typeof(DockPanel));

            if (isChecked)
            {
                FrameworkElementFactory chk = new FrameworkElementFactory(typeof(TextBlock));
                chk.SetValue(TextBlock.TextProperty, "\uE73E");
                chk.SetValue(TextBlock.FontFamilyProperty, IconFont);
                chk.SetValue(TextBlock.FontSizeProperty, 10.5);
                chk.SetValue(TextBlock.ForegroundProperty, theme.Accent);
                chk.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                chk.SetValue(TextBlock.MarginProperty, new Thickness(10, 0, 0, 0));
                chk.SetValue(DockPanel.DockProperty, Dock.Right);
                row.AppendChild(chk);
            }

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            row.AppendChild(cp);

            bd.AppendChild(row);
            tpl.VisualTree = bd;

            Trigger hl = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            hl.Setters.Add(new Setter(Border.BackgroundProperty, theme.HoverBg, "miBd"));
            tpl.Triggers.Add(hl);

            mi.Template = tpl;
            if (onClick != null) mi.Click += onClick;
            return mi;
        }

        public static Separator CreateThemedMenuSeparator(ThemePalette theme)
        {
            Separator sep = new Separator { Margin = new Thickness(6, 4, 6, 4) };
            ControlTemplate tpl = new ControlTemplate(typeof(Separator));
            FrameworkElementFactory line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(Border.HeightProperty, 1.0);
            line.SetValue(Border.BackgroundProperty, theme.Hairline);
            tpl.VisualTree = line;
            sep.Template = tpl;
            return sep;
        }

        private static Style _cachedDarkScrollBarStyle;
        private static Style _cachedLightScrollBarStyle;

        /// <summary>
        /// Installs slim, borderless capsule scrollbars across a window (eliminates grey Aero scrollbars).
        /// Cached statically per theme so XAML is parsed at most once per process lifetime.
        /// </summary>
        public static void ApplyMinimalScrollBars(FrameworkElement host, ThemePalette theme)
        {
            Style cached = theme.IsDark ? _cachedDarkScrollBarStyle : _cachedLightScrollBarStyle;
            if (cached != null)
            {
                host.Resources[typeof(ScrollBar)] = cached;
                return;
            }

            string thumbHex = theme.ScrollThumb.Color.ToString();
            string hoverHex = theme.ScrollThumbHover.Color.ToString();
            string xaml = string.Format(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='ScrollBar'>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Width' Value='8'/>
  <Setter Property='MinWidth' Value='8'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>
            </Track.DecreaseRepeatButton>
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='pill' Background='{0}' CornerRadius='3.5' Margin='1,2,1,2'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='pill' Property='Background' Value='{1}'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>
            </Track.IncreaseRepeatButton>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
  <Style.Triggers>
    <Trigger Property='Orientation' Value='Horizontal'>
      <Setter Property='Width' Value='Auto'/>
      <Setter Property='MinWidth' Value='0'/>
      <Setter Property='Height' Value='8'/>
      <Setter Property='MinHeight' Value='8'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='ScrollBar'>
            <Grid Background='Transparent'>
              <Track x:Name='PART_Track' IsDirectionReversed='False'>
                <Track.DecreaseRepeatButton>
                  <RepeatButton Command='ScrollBar.PageLeftCommand' Opacity='0' Focusable='False'/>
                </Track.DecreaseRepeatButton>
                <Track.Thumb>
                  <Thumb>
                    <Thumb.Template>
                      <ControlTemplate TargetType='Thumb'>
                        <Border x:Name='pill' Background='{0}' CornerRadius='3.5' Margin='2,1,2,1'/>
                        <ControlTemplate.Triggers>
                          <Trigger Property='IsMouseOver' Value='True'>
                            <Setter TargetName='pill' Property='Background' Value='{1}'/>
                          </Trigger>
                        </ControlTemplate.Triggers>
                      </ControlTemplate>
                    </Thumb.Template>
                  </Thumb>
                </Track.Thumb>
                <Track.IncreaseRepeatButton>
                  <RepeatButton Command='ScrollBar.PageRightCommand' Opacity='0' Focusable='False'/>
                </Track.IncreaseRepeatButton>
              </Track>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Trigger>
  </Style.Triggers>
</Style>", thumbHex, hoverHex);

            try
            {
                Style sbStyle = (Style)System.Windows.Markup.XamlReader.Parse(xaml);
                if (theme.IsDark) _cachedDarkScrollBarStyle = sbStyle;
                else _cachedLightScrollBarStyle = sbStyle;
                host.Resources[typeof(ScrollBar)] = sbStyle;
            }
            catch { }
        }

        /// <summary>
        /// Custom borderless ListBoxItem with soft rounded hover/selected fill and a sleek left neon accent indicator bar.
        /// </summary>
        public static Style CreateNoteListItemStyle(ThemePalette theme)
        {
            Style style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 1, 0, 1)));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));

            ControlTemplate tpl = new ControlTemplate(typeof(ListBoxItem));
            FrameworkElementFactory container = new FrameworkElementFactory(typeof(Border));
            container.Name = "rowBd";
            container.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            container.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            container.SetValue(Border.PaddingProperty, new Thickness(0));

            FrameworkElementFactory grid = new FrameworkElementFactory(typeof(Grid));

            // Left active neon indicator pill (3px wide, hidden unless selected)
            FrameworkElementFactory bar = new FrameworkElementFactory(typeof(Border));
            bar.Name = "activeBar";
            bar.SetValue(Border.WidthProperty, 3.0);
            bar.SetValue(Border.HeightProperty, 22.0);
            bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
            bar.SetValue(Border.BackgroundProperty, theme.Accent);
            bar.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            bar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bar.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));
            bar.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(bar);

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(11, 8, 10, 8));
            grid.AppendChild(cp);

            container.AppendChild(grid);
            tpl.VisualTree = container;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, theme.HoverBg, "rowBd"));
            tpl.Triggers.Add(hover);

            Trigger selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Border.BackgroundProperty, theme.SelectedBg, "rowBd"));
            selected.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "activeBar"));
            tpl.Triggers.Add(selected);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }
    }
}
