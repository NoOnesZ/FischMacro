using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfBrush = System.Windows.Media.SolidColorBrush;
using WpfColor = System.Windows.Media.Color;

namespace FischMacro
{
    public sealed class MacroTheme
    {
        public bool IsDark { get; set; }
        public WpfBrush BgCanvas { get; set; }
        public WpfBrush BgSurface { get; set; }
        public WpfBrush BgElevated { get; set; }
        public WpfBrush BgHover { get; set; }
        public WpfBrush BgInput { get; set; }
        public WpfBrush BorderSubtle { get; set; }
        public WpfBrush BorderStrong { get; set; }
        public WpfBrush TextPrimary { get; set; }
        public WpfBrush TextSecondary { get; set; }
        public WpfBrush TextMuted { get; set; }
        public WpfBrush Accent { get; set; }
        public WpfBrush AccentBg { get; set; }
        public WpfBrush Green { get; set; }
        public WpfBrush GreenBg { get; set; }
        public WpfBrush Amber { get; set; }
        public WpfBrush AmberBg { get; set; }
        public WpfBrush Red { get; set; }
        public WpfBrush RedBg { get; set; }

        public static MacroTheme CreateDark()
        {
            return new MacroTheme
            {
                IsDark = true,
                BgCanvas = B(11, 15, 25),
                BgSurface = B(18, 24, 38),
                BgElevated = B(27, 36, 54),
                BgHover = B(38, 49, 72),
                BgInput = B(13, 18, 29),
                BorderSubtle = B(40, 52, 74),
                BorderStrong = B(64, 82, 114),
                TextPrimary = B(244, 247, 252),
                TextSecondary = B(156, 172, 196),
                TextMuted = B(106, 122, 148),
                Accent = B(56, 189, 248),
                AccentBg = B(17, 46, 68),
                Green = B(52, 211, 153),
                GreenBg = B(16, 54, 42),
                Amber = B(251, 191, 36),
                AmberBg = B(58, 43, 16),
                Red = B(248, 113, 113),
                RedBg = B(64, 24, 28)
            };
        }

        public static MacroTheme CreateLight()
        {
            return new MacroTheme
            {
                IsDark = false,
                BgCanvas = B(241, 245, 249),
                BgSurface = B(255, 255, 255),
                BgElevated = B(241, 245, 249),
                BgHover = B(226, 232, 240),
                BgInput = B(255, 255, 255),
                BorderSubtle = B(214, 222, 234),
                BorderStrong = B(148, 163, 184),
                TextPrimary = B(15, 23, 42),
                TextSecondary = B(71, 85, 105),
                TextMuted = B(100, 116, 139),
                Accent = B(2, 132, 199),
                AccentBg = B(224, 242, 254),
                Green = B(21, 128, 61),
                GreenBg = B(220, 252, 231),
                Amber = B(180, 83, 9),
                AmberBg = B(254, 243, 199),
                Red = B(220, 38, 38),
                RedBg = B(254, 226, 226)
            };
        }

        public static WpfBrush B(byte r, byte g, byte b)
        {
            var br = new WpfBrush(WpfColor.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        public static WpfBrush FromRgbInt(int rgb)
        {
            if (rgb <= 0) return B(48, 58, 76);
            byte r, g, b;
            RodProfile.SplitRgb(rgb, out r, out g, out b);
            return B(r, g, b);
        }
    }

    internal static class UiFactory
    {
        private static readonly FontFamily UiFont = new FontFamily("Segoe UI");

        public static Style CreateButtonStyle(MacroTheme t, double radius = 7)
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));

            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            border.SetValue(Border.SnapsToDevicePixelsProperty, true);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, t.Accent, "bd"));
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.94, "bd"));
            tpl.Triggers.Add(hoverTrigger);

            var pressTrigger = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.80, "bd"));
            tpl.Triggers.Add(pressTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "bd"));
            tpl.Triggers.Add(disabledTrigger);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        public static Style CreateTextBoxStyle(MacroTheme t)
        {
            var style = new Style(typeof(TextBox));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
            style.Setters.Add(new Setter(Control.BackgroundProperty, t.BgInput));
            style.Setters.Add(new Setter(Control.ForegroundProperty, t.TextPrimary));
            style.Setters.Add(new Setter(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, t.Accent));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, t.BorderSubtle));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));

            var tpl = new ControlTemplate(typeof(TextBox));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.SnapsToDevicePixelsProperty, true);

            var sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
            sv.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(sv);
            tpl.VisualTree = border;

            var focusTr = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focusTr.Setters.Add(new Setter(Border.BorderBrushProperty, t.Accent, "bd"));
            tpl.Triggers.Add(focusTr);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        public static Style CreateToggleCheckBoxStyle(MacroTheme t)
        {
            var style = new Style(typeof(CheckBox));
            style.Setters.Add(new Setter(Control.ForegroundProperty, t.TextPrimary));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));

            var tpl = new ControlTemplate(typeof(CheckBox));
            var root = new FrameworkElementFactory(typeof(StackPanel));
            root.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            root.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            // Modern pill switch track
            var track = new FrameworkElementFactory(typeof(Border));
            track.Name = "track";
            track.SetValue(FrameworkElement.WidthProperty, 38.0);
            track.SetValue(FrameworkElement.HeightProperty, 20.0);
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            track.SetValue(Border.BackgroundProperty, t.BgElevated);
            track.SetValue(Border.BorderBrushProperty, t.BorderStrong);
            track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            track.SetValue(Border.PaddingProperty, new Thickness(2));

            var thumb = new FrameworkElementFactory(typeof(Border));
            thumb.Name = "thumb";
            thumb.SetValue(FrameworkElement.WidthProperty, 14.0);
            thumb.SetValue(FrameworkElement.HeightProperty, 14.0);
            thumb.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            thumb.SetValue(Border.BackgroundProperty, t.TextSecondary);
            thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            track.AppendChild(thumb);
            root.AppendChild(track);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            root.AppendChild(cp);

            tpl.VisualTree = root;

            var checkedTr = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            checkedTr.Setters.Add(new Setter(Border.BackgroundProperty, t.AccentBg, "track"));
            checkedTr.Setters.Add(new Setter(Border.BorderBrushProperty, t.Accent, "track"));
            checkedTr.Setters.Add(new Setter(Border.BackgroundProperty, t.Accent, "thumb"));
            checkedTr.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "thumb"));
            tpl.Triggers.Add(checkedTr);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        public static Style CreateListBoxItemStyle(MacroTheme t)
        {
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, t.TextPrimary));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(9, 6, 9, 6)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));

            var tpl = new ControlTemplate(typeof(ListBoxItem));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            bd.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 1, 2, 1));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var hoverTr = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTr.Setters.Add(new Setter(Border.BackgroundProperty, t.BgHover, "bd"));
            tpl.Triggers.Add(hoverTr);

            var selTr = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selTr.Setters.Add(new Setter(Border.BackgroundProperty, t.AccentBg, "bd"));
            selTr.Setters.Add(new Setter(Control.ForegroundProperty, t.Accent));
            selTr.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            tpl.Triggers.Add(selTr);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        /// <summary>
        /// Sleek 6px rounded scrollbar matching Dark/Light theme (eliminates harsh default Win32 white scrollbars).
        /// </summary>
        public static Style CreateScrollBarStyle(MacroTheme t)
        {
            string thumbHex = BrushToHex(t.BorderStrong);
            string hoverHex = BrushToHex(t.TextMuted);
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'" +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'" +
                "       TargetType='{x:Type ScrollBar}'>" +
                "  <Setter Property='OverridesDefaultStyle' Value='True'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Style.Resources>" +
                "    <Style x:Key='SlimThumb' TargetType='{x:Type Thumb}'>" +
                "      <Setter Property='OverridesDefaultStyle' Value='True'/>" +
                "      <Setter Property='Template'>" +
                "        <Setter.Value>" +
                "          <ControlTemplate TargetType='{x:Type Thumb}'>" +
                "            <Border x:Name='bd' CornerRadius='3.5' Margin='1,2,1,2' Background='" + thumbHex + "' Opacity='0.75'/>" +
                "            <ControlTemplate.Triggers>" +
                "              <Trigger Property='IsMouseOver' Value='True'>" +
                "                <Setter TargetName='bd' Property='Background' Value='" + hoverHex + "'/>" +
                "                <Setter TargetName='bd' Property='Opacity' Value='1.0'/>" +
                "              </Trigger>" +
                "            </ControlTemplate.Triggers>" +
                "          </ControlTemplate>" +
                "        </Setter.Value>" +
                "      </Setter>" +
                "    </Style>" +
                "    <Style x:Key='InvisibleRepeat' TargetType='{x:Type RepeatButton}'>" +
                "      <Setter Property='OverridesDefaultStyle' Value='True'/>" +
                "      <Setter Property='Focusable' Value='False'/>" +
                "      <Setter Property='Template'>" +
                "        <Setter.Value>" +
                "          <ControlTemplate TargetType='{x:Type RepeatButton}'><Border Background='Transparent'/></ControlTemplate>" +
                "        </Setter.Value>" +
                "      </Setter>" +
                "    </Style>" +
                "  </Style.Resources>" +
                "  <Style.Triggers>" +
                "    <Trigger Property='Orientation' Value='Vertical'>" +
                "      <Setter Property='Width' Value='8'/>" +
                "      <Setter Property='MinWidth' Value='8'/>" +
                "      <Setter Property='Template'>" +
                "        <Setter.Value>" +
                "          <ControlTemplate TargetType='{x:Type ScrollBar}'>" +
                "            <Grid Background='Transparent'>" +
                "              <Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "                <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource InvisibleRepeat}' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>" +
                "                <Track.Thumb><Thumb Style='{StaticResource SlimThumb}'/></Track.Thumb>" +
                "                <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource InvisibleRepeat}' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>" +
                "              </Track>" +
                "            </Grid>" +
                "          </ControlTemplate>" +
                "        </Setter.Value>" +
                "      </Setter>" +
                "    </Trigger>" +
                "    <Trigger Property='Orientation' Value='Horizontal'>" +
                "      <Setter Property='Height' Value='8'/>" +
                "      <Setter Property='MinHeight' Value='8'/>" +
                "      <Setter Property='Template'>" +
                "        <Setter.Value>" +
                "          <ControlTemplate TargetType='{x:Type ScrollBar}'>" +
                "            <Grid Background='Transparent'>" +
                "              <Track x:Name='PART_Track' IsDirectionReversed='False'>" +
                "                <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource InvisibleRepeat}' Command='ScrollBar.PageLeftCommand'/></Track.DecreaseRepeatButton>" +
                "                <Track.Thumb><Thumb Style='{StaticResource SlimThumb}'/></Track.Thumb>" +
                "                <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource InvisibleRepeat}' Command='ScrollBar.PageRightCommand'/></Track.IncreaseRepeatButton>" +
                "              </Track>" +
                "            </Grid>" +
                "          </ControlTemplate>" +
                "        </Setter.Value>" +
                "      </Setter>" +
                "    </Trigger>" +
                "  </Style.Triggers>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static string BrushToHex(WpfBrush br)
        {
            if (br == null) return "#64748B";
            WpfColor c = br.Color;
            return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        /// <summary>
        /// Dark/Light themed ComboBox (eliminates blinding default white Win32 dropdown).
        /// </summary>
        public static Style CreateComboBoxStyle(MacroTheme t)
        {
            var style = new Style(typeof(ComboBox));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            style.Setters.Add(new Setter(Control.ForegroundProperty, t.TextPrimary));
            style.Setters.Add(new Setter(Control.BackgroundProperty, t.BgInput));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, t.BorderSubtle));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));

            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, t.TextPrimary));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            itemStyle.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            var itTpl = new ControlTemplate(typeof(ComboBoxItem));
            var itBd = new FrameworkElementFactory(typeof(Border));
            itBd.Name = "ibd";
            itBd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            itBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            itBd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            itBd.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 1, 3, 1));
            var itCp = new FrameworkElementFactory(typeof(ContentPresenter));
            itBd.AppendChild(itCp);
            itTpl.VisualTree = itBd;
            var itHover = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
            itHover.Setters.Add(new Setter(Border.BackgroundProperty, t.BgHover, "ibd"));
            itTpl.Triggers.Add(itHover);
            var itSel = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
            itSel.Setters.Add(new Setter(Border.BackgroundProperty, t.AccentBg, "ibd"));
            itSel.Setters.Add(new Setter(Control.ForegroundProperty, t.Accent));
            itTpl.Triggers.Add(itSel);
            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itTpl));
            style.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty, itemStyle));

            var tpl = new ControlTemplate(typeof(ComboBox));
            var root = new FrameworkElementFactory(typeof(Grid));

            var toggleStyle = new Style(typeof(System.Windows.Controls.Primitives.ToggleButton));
            var tgTpl = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton));
            var tgBd = new FrameworkElementFactory(typeof(Border));
            tgBd.Name = "tbd";
            tgBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            tgBd.SetValue(Border.BackgroundProperty, t.BgInput);
            tgBd.SetValue(Border.BorderBrushProperty, t.BorderSubtle);
            tgBd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            var tgGrid = new FrameworkElementFactory(typeof(Grid));
            var tgArrow = new FrameworkElementFactory(typeof(TextBlock));
            tgArrow.SetValue(TextBlock.TextProperty, "▾");
            tgArrow.SetValue(TextBlock.ForegroundProperty, t.TextSecondary);
            tgArrow.SetValue(TextBlock.FontSizeProperty, 11.0);
            tgArrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            tgArrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            tgArrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 9, 0));
            tgGrid.AppendChild(tgArrow);
            tgBd.AppendChild(tgGrid);
            tgTpl.VisualTree = tgBd;
            var tgHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            tgHover.Setters.Add(new Setter(Border.BorderBrushProperty, t.Accent, "tbd"));
            tgTpl.Triggers.Add(tgHover);
            var tgChecked = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            tgChecked.Setters.Add(new Setter(Border.BorderBrushProperty, t.Accent, "tbd"));
            tgTpl.Triggers.Add(tgChecked);
            toggleStyle.Setters.Add(new Setter(Control.TemplateProperty, tgTpl));

            var toggle = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.ToggleButton));
            toggle.Name = "ToggleButton";
            toggle.SetValue(FrameworkElement.StyleProperty, toggleStyle);
            toggle.SetValue(FrameworkElement.FocusableProperty, false);
            toggle.SetValue(System.Windows.Controls.Primitives.ToggleButton.ClickModeProperty, ClickMode.Press);
            toggle.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
                new System.Windows.Data.Binding("IsDropDownOpen") { Mode = System.Windows.Data.BindingMode.TwoWay, RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            root.AppendChild(toggle);

            var contentSite = new FrameworkElementFactory(typeof(ContentPresenter));
            contentSite.Name = "ContentSite";
            contentSite.SetValue(UIElement.IsHitTestVisibleProperty, false);
            contentSite.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
            contentSite.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
            contentSite.SetValue(FrameworkElement.MarginProperty, new Thickness(9, 0, 26, 0));
            contentSite.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            contentSite.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            root.AppendChild(contentSite);

            var popup = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.Popup));
            popup.Name = "Popup";
            popup.SetValue(System.Windows.Controls.Primitives.Popup.PlacementProperty, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            popup.SetValue(System.Windows.Controls.Primitives.Popup.AllowsTransparencyProperty, true);
            popup.SetValue(FrameworkElement.FocusableProperty, false);
            popup.SetValue(System.Windows.Controls.Primitives.Popup.PopupAnimationProperty, System.Windows.Controls.Primitives.PopupAnimation.Fade);
            popup.SetBinding(System.Windows.Controls.Primitives.Popup.IsOpenProperty,
                new System.Windows.Data.Binding("IsDropDownOpen") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });

            var dropBorder = new FrameworkElementFactory(typeof(Border));
            dropBorder.SetValue(Border.BackgroundProperty, t.BgSurface);
            dropBorder.SetValue(Border.BorderBrushProperty, t.BorderStrong);
            dropBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            dropBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            dropBorder.SetValue(Border.PaddingProperty, new Thickness(0, 3, 0, 3));
            dropBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 3, 0, 0));
            dropBorder.SetBinding(FrameworkElement.MinWidthProperty,
                new System.Windows.Data.Binding("ActualWidth") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            dropBorder.SetValue(FrameworkElement.MaxHeightProperty, 240.0);

            var sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            var ip = new FrameworkElementFactory(typeof(StackPanel));
            ip.SetValue(Panel.IsItemsHostProperty, true);
            sv.AppendChild(ip);
            dropBorder.AppendChild(sv);
            popup.AppendChild(dropBorder);
            root.AppendChild(popup);

            tpl.VisualTree = root;
            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        /// <summary>
        /// Sleek Dark/Light themed Expander (no harsh white default Win32 circle arrow).
        /// </summary>
        public static Style CreateExpanderStyle(MacroTheme t)
        {
            var style = new Style(typeof(Expander));
            style.Setters.Add(new Setter(Control.ForegroundProperty, t.TextPrimary));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));

            var tpl = new ControlTemplate(typeof(Expander));
            var outer = new FrameworkElementFactory(typeof(DockPanel));

            var hdrToggleStyle = new Style(typeof(System.Windows.Controls.Primitives.ToggleButton));
            hdrToggleStyle.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            var htTpl = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton));
            var htBd = new FrameworkElementFactory(typeof(Border));
            htBd.Name = "hbd";
            htBd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            htBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            htBd.SetValue(Border.PaddingProperty, new Thickness(2, 2, 4, 2));

            var htGrid = new FrameworkElementFactory(typeof(Grid));
            var c0 = new FrameworkElementFactory(typeof(ColumnDefinition));
            c0.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            var c1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            htGrid.AppendChild(c0);
            htGrid.AppendChild(c1);

            var pill = new FrameworkElementFactory(typeof(Border));
            pill.Name = "chevPill";
            pill.SetValue(FrameworkElement.WidthProperty, 22.0);
            pill.SetValue(FrameworkElement.HeightProperty, 22.0);
            pill.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            pill.SetValue(Border.BackgroundProperty, t.BgElevated);
            pill.SetValue(Border.BorderBrushProperty, t.BorderSubtle);
            pill.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            pill.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
            pill.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            pill.SetValue(Grid.ColumnProperty, 0);

            var chev = new FrameworkElementFactory(typeof(TextBlock));
            chev.Name = "chevTxt";
            chev.SetValue(TextBlock.TextProperty, "▸");
            chev.SetValue(TextBlock.ForegroundProperty, t.TextSecondary);
            chev.SetValue(TextBlock.FontSizeProperty, 11.0);
            chev.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            chev.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            pill.AppendChild(chev);
            htGrid.AppendChild(pill);

            var hcp = new FrameworkElementFactory(typeof(ContentPresenter));
            hcp.SetValue(Grid.ColumnProperty, 1);
            hcp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            htGrid.AppendChild(hcp);
            htBd.AppendChild(htGrid);
            htTpl.VisualTree = htBd;

            var hHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hHover.Setters.Add(new Setter(Border.BorderBrushProperty, t.Accent, "chevPill"));
            hHover.Setters.Add(new Setter(TextBlock.ForegroundProperty, t.Accent, "chevTxt"));
            htTpl.Triggers.Add(hHover);

            var hOpen = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            hOpen.Setters.Add(new Setter(TextBlock.TextProperty, "▾", "chevTxt"));
            hOpen.Setters.Add(new Setter(Border.BackgroundProperty, t.AccentBg, "chevPill"));
            hOpen.Setters.Add(new Setter(Border.BorderBrushProperty, t.Accent, "chevPill"));
            hOpen.Setters.Add(new Setter(TextBlock.ForegroundProperty, t.Accent, "chevTxt"));
            htTpl.Triggers.Add(hOpen);

            hdrToggleStyle.Setters.Add(new Setter(Control.TemplateProperty, htTpl));

            var hdrBtn = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.ToggleButton));
            hdrBtn.SetValue(DockPanel.DockProperty, Dock.Top);
            hdrBtn.SetValue(FrameworkElement.StyleProperty, hdrToggleStyle);
            hdrBtn.SetValue(ContentControl.ContentProperty, new TemplateBindingExtension(HeaderedContentControl.HeaderProperty));
            hdrBtn.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
                new System.Windows.Data.Binding("IsExpanded") { Mode = System.Windows.Data.BindingMode.TwoWay, RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            outer.AppendChild(hdrBtn);

            var contentSite = new FrameworkElementFactory(typeof(ContentPresenter));
            contentSite.Name = "ExpandSite";
            contentSite.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            outer.AppendChild(contentSite);

            tpl.VisualTree = outer;

            var expTr = new Trigger { Property = Expander.IsExpandedProperty, Value = true };
            expTr.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "ExpandSite"));
            tpl.Triggers.Add(expTr);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        public static TextBlock MakeSectionEyebrow(MacroTheme t, string text, Thickness? margin = null)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = t.Accent,
                FontFamily = UiFont,
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Margin = margin ?? new Thickness(0, 0, 0, 6)
            };
        }

        /// <summary>
        /// Search TextBox with visible watermark placeholder & clear contrast border.
        /// </summary>
        public static Grid MakeSearchInput(MacroTheme t, string placeholder, out TextBox box)
        {
            var grid = new Grid { Height = 30 };
            var tb = new TextBox
            {
                Text = "",
                Height = 30,
                Padding = new Thickness(24, 0, 8, 0),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Style = CreateTextBoxStyle(t)
            };

            var icon = new TextBlock
            {
                Text = "⌕",
                Foreground = t.TextMuted,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(8, 0, 0, 1),
                IsHitTestVisible = false
            };

            var hint = new TextBlock
            {
                Text = placeholder,
                Foreground = t.TextMuted,
                FontFamily = UiFont,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(26, 0, 8, 0),
                IsHitTestVisible = false
            };

            tb.TextChanged += (s, e) =>
            {
                hint.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
            };

            grid.Children.Add(tb);
            grid.Children.Add(icon);
            grid.Children.Add(hint);
            box = tb;
            return grid;
        }

        public static Border MakeCard(MacroTheme t, UIElement child, Thickness? margin = null)
        {
            return new Border
            {
                Background = t.BgSurface,
                BorderBrush = t.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = margin ?? new Thickness(0, 0, 0, 12),
                Child = child
            };
        }

        public static Border MakeSubCard(MacroTheme t, UIElement child, Thickness? margin = null)
        {
            return new Border
            {
                Background = t.BgElevated,
                BorderBrush = t.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = margin ?? new Thickness(0, 0, 0, 8),
                Child = child
            };
        }

        public static StackPanel MakeHeaderBlock(MacroTheme t, string title, string subtitle)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            sp.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = t.TextPrimary,
                FontFamily = UiFont,
                FontSize = 14,
                FontWeight = FontWeights.Bold
            });
            if (!string.IsNullOrEmpty(subtitle))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = subtitle,
                    Foreground = t.TextSecondary,
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                });
            }
            return sp;
        }

        public static Button MakeButton(MacroTheme t, string text, WpfBrush bg, WpfBrush fg, RoutedEventHandler onClick, double minWidth = 0, double radius = 7)
        {
            var btn = new Button
            {
                Content = text,
                Background = bg,
                Foreground = fg,
                BorderBrush = t.BorderSubtle,
                Padding = new Thickness(13, 7, 13, 7),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Style = CreateButtonStyle(t, radius)
            };
            if (minWidth > 0) btn.MinWidth = minWidth;
            if (onClick != null) btn.Click += onClick;
            return btn;
        }

        public static TextBox MakeTextBox(MacroTheme t, string value, double width = 82)
        {
            var tb = new TextBox
            {
                Text = value ?? "",
                Height = 30,
                Padding = new Thickness(6, 0, 6, 0),
                FontSize = 12,
                Style = CreateTextBoxStyle(t)
            };
            if (!double.IsNaN(width)) tb.Width = width;
            return tb;
        }

        public static CheckBox MakeToggle(MacroTheme t, string label, bool isChecked)
        {
            return new CheckBox
            {
                Content = label,
                IsChecked = isChecked,
                Style = CreateToggleCheckBoxStyle(t)
            };
        }

        public static ComboBox MakeComboBox(MacroTheme t, double width = 180)
        {
            var cb = new ComboBox
            {
                Height = 30,
                FontFamily = UiFont,
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center,
                Style = CreateComboBoxStyle(t)
            };
            if (!double.IsNaN(width) && width > 0) cb.Width = width;
            return cb;
        }

        public static Border MakeDivider(MacroTheme t)
        {
            return new Border
            {
                Height = 1,
                Background = t.BorderSubtle,
                Opacity = 0.65,
                Margin = new Thickness(0, 8, 0, 10)
            };
        }

        /// <summary>
        /// Clean 2-column setting row: left side = Title + plain-Indonesian explanation of what the option
        /// and its numbers do; right side = modern control.
        /// </summary>
        public static Grid MakeSettingRow(MacroTheme t, string title, string explanation, UIElement control)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 11) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = t.TextPrimary,
                FontFamily = UiFont,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold
            });
            left.Children.Add(new TextBlock
            {
                Text = explanation,
                Foreground = t.TextSecondary,
                FontFamily = UiFont,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });

            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            if (control != null)
            {
                var fe = control as FrameworkElement;
                if (fe != null) fe.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(control, 1);
                g.Children.Add(control);
            }
            return g;
        }
    }
}
