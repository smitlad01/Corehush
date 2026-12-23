using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CoreHush.Core;

namespace CoreHush.App
{
    public static class UiControls
    {
        public static void ApplyGlobalControlStyles(ResourceDictionary resources)
        {
            resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = BuildDarkScrollBarStyle();
            resources[typeof(ComboBox)] = BuildDarkComboBoxStyle();
            resources[typeof(ComboBoxItem)] = BuildDarkComboBoxItemStyle();
            resources[typeof(CheckBox)] = BuildDarkCheckBoxStyle();
            resources[typeof(ContextMenu)] = BuildDarkContextMenuStyle();
            resources[typeof(MenuItem)] = BuildDarkMenuItemStyle();
            resources[typeof(Separator)] = BuildDarkSeparatorStyle();
            resources[MenuItem.SeparatorStyleKey] = BuildDarkSeparatorStyle();
        }

        private static Style BuildDarkScrollBarStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "  <Setter Property='Width' Value='8'/>" +
                "  <Setter Property='MinWidth' Value='8'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ScrollBar'>" +
                "        <Grid Background='Transparent' SnapsToDevicePixels='True'>" +
                "          <Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "            <Track.DecreaseRepeatButton>" +
                "              <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>" +
                "            </Track.DecreaseRepeatButton>" +
                "            <Track.IncreaseRepeatButton>" +
                "              <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>" +
                "            </Track.IncreaseRepeatButton>" +
                "            <Track.Thumb>" +
                "              <Thumb>" +
                "                <Thumb.Template>" +
                "                  <ControlTemplate TargetType='Thumb'>" +
                "                    <Border x:Name='bd' CornerRadius='3' Margin='1,2,1,2' Background='{DynamicResource BorderControl}' Opacity='0.95'/>" +
                "                    <ControlTemplate.Triggers>" +
                "                      <Trigger Property='IsMouseOver' Value='True'>" +
                "                        <Setter TargetName='bd' Property='Background' Value='{DynamicResource Accent}'/>" +
                "                        <Setter TargetName='bd' Property='Opacity' Value='0.85'/>" +
                "                      </Trigger>" +
                "                    </ControlTemplate.Triggers>" +
                "                  </ControlTemplate>" +
                "                </Thumb.Template>" +
                "              </Thumb>" +
                "            </Track.Thumb>" +
                "          </Track>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static Style BuildDarkComboBoxStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>" +
                "  <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>" +
                "  <Setter Property='Background' Value='{DynamicResource BgSurface}'/>" +
                "  <Setter Property='BorderBrush' Value='{DynamicResource BorderControl}'/>" +
                "  <Setter Property='BorderThickness' Value='1'/>" +
                "  <Setter Property='MinHeight' Value='28'/>" +
                "  <Setter Property='Padding' Value='10,4,26,4'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ComboBox'>" +
                "        <Grid>" +
                "          <ToggleButton x:Name='ToggleButton' Focusable='False' ClickMode='Press' " +
                "                        IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>" +
                "            <ToggleButton.Template>" +
                "              <ControlTemplate TargetType='ToggleButton'>" +
                "                <Border x:Name='bd' CornerRadius='6' BorderThickness='1' " +
                "                        Background='{DynamicResource BgSurface}' BorderBrush='{DynamicResource BorderControl}'>" +
                "                  <Grid>" +
                "                    <Path Data='M0,0 L4,4 L8,0' Stroke='{DynamicResource TextSecondary}' StrokeThickness='1.5' " +
                "                          HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0'/>" +
                "                  </Grid>" +
                "                </Border>" +
                "                <ControlTemplate.Triggers>" +
                "                  <Trigger Property='IsMouseOver' Value='True'>" +
                "                    <Setter TargetName='bd' Property='Background' Value='{DynamicResource BgHover}'/>" +
                "                  </Trigger>" +
                "                  <Trigger Property='IsChecked' Value='True'>" +
                "                    <Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource Accent}'/>" +
                "                  </Trigger>" +
                "                  <Trigger Property='IsKeyboardFocused' Value='True'>" +
                "                    <Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource Accent}'/>" +
                "                  </Trigger>" +
                "                  <Trigger Property='IsEnabled' Value='False'>" +
                "                    <Setter TargetName='bd' Property='Opacity' Value='0.45'/>" +
                "                  </Trigger>" +
                "                </ControlTemplate.Triggers>" +
                "              </ControlTemplate>" +
                "            </ToggleButton.Template>" +
                "          </ToggleButton>" +
                "          <ContentPresenter x:Name='ContentSite' IsHitTestVisible='False' " +
                "                            Content='{TemplateBinding SelectionBoxItem}' " +
                "                            ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' " +
                "                            Margin='10,0,26,0' VerticalAlignment='Center' HorizontalAlignment='Left'/>" +
                "          <TextBox x:Name='PART_EditableTextBox' Visibility='Hidden' IsReadOnly='{TemplateBinding IsReadOnly}' " +
                "                   Margin='8,0,26,0' VerticalAlignment='Center' Background='Transparent' BorderThickness='0' " +
                "                   Foreground='{DynamicResource TextPrimary}' CaretBrush='{DynamicResource Accent}'/>" +
                "          <Popup x:Name='Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>" +
                "            <Border Margin='0,4,0,0' MinWidth='{TemplateBinding ActualWidth}' MaxHeight='{TemplateBinding MaxDropDownHeight}' " +
                "                    CornerRadius='8' BorderThickness='1' Padding='4' " +
                "                    Background='{DynamicResource BgRaised}' BorderBrush='{DynamicResource BorderControl}'>" +
                "              <ScrollViewer VerticalScrollBarVisibility='Auto'>" +
                "                <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Contained'/>" +
                "              </ScrollViewer>" +
                "            </Border>" +
                "          </Popup>" +
                "        </Grid>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsEditable' Value='True'>" +
                "            <Setter TargetName='PART_EditableTextBox' Property='Visibility' Value='Visible'/>" +
                "            <Setter TargetName='ContentSite' Property='Visibility' Value='Hidden'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static Style BuildDarkComboBoxItemStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBoxItem'>" +
                "  <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Padding' Value='10,6,10,6'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ComboBoxItem'>" +
                "        <Border x:Name='bd' CornerRadius='5' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>" +
                "          <ContentPresenter VerticalAlignment='Center'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsHighlighted' Value='True'>" +
                "            <Setter TargetName='bd' Property='Background' Value='{DynamicResource BgHover}'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsSelected' Value='True'>" +
                "            <Setter TargetName='bd' Property='Background' Value='{DynamicResource BgSelected}'/>" +
                "            <Setter Property='Foreground' Value='{DynamicResource Accent}'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static Style BuildDarkCheckBoxStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
                "  <Setter Property='Foreground' Value='{DynamicResource TextSecondary}'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='CheckBox'>" +
                "        <Grid Background='Transparent'>" +
                "          <Grid.ColumnDefinitions>" +
                "            <ColumnDefinition Width='Auto'/>" +
                "            <ColumnDefinition Width='*'/>" +
                "          </Grid.ColumnDefinitions>" +
                "          <Border x:Name='box' Grid.Column='0' Width='16' Height='16' CornerRadius='4' BorderThickness='1' VerticalAlignment='Center' Margin='0,0,8,0' " +
                "                  Background='{DynamicResource BgSurface}' BorderBrush='{DynamicResource BorderControl}'>" +
                "            <Path x:Name='chk' Data='M3,8 L6.5,11.5 L13,4.5' Stroke='{DynamicResource OnAccent}' StrokeThickness='2' " +
                "                  StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>" +
                "          </Border>" +
                "          <ContentPresenter Grid.Column='1' VerticalAlignment='Center' RecognizesAccessKey='True'/>" +
                "        </Grid>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsMouseOver' Value='True'>" +
                "            <Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource Accent}'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsKeyboardFocused' Value='True'>" +
                "            <Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource Accent}'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsChecked' Value='True'>" +
                "            <Setter TargetName='box' Property='Background' Value='{DynamicResource AccentFill}'/>" +
                "            <Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource AccentFill}'/>" +
                "            <Setter TargetName='chk' Property='Visibility' Value='Visible'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsEnabled' Value='False'>" +
                "            <Setter Property='Opacity' Value='0.45'/>" +
                "            <Setter Property='Cursor' Value='Arrow'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static Style BuildDarkContextMenuStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ContextMenu'>" +
                "  <Setter Property='Background' Value='{DynamicResource BgRaised}'/>" +
                "  <Setter Property='BorderBrush' Value='{DynamicResource BorderControl}'/>" +
                "  <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>" +
                "  <Setter Property='MinWidth' Value='208'/>" +
                "  <Setter Property='HasDropShadow' Value='False'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ContextMenu'>" +
                "        <Border Margin='8' CornerRadius='10' BorderThickness='1' Padding='6' " +
                "                Background='{DynamicResource BgRaised}' BorderBrush='{DynamicResource BorderControl}'>" +
                "          <Border.Effect>" +
                "            <DropShadowEffect BlurRadius='24' ShadowDepth='8' Direction='270' Color='#000000' Opacity='0.40'/>" +
                "          </Border.Effect>" +
                "          <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>" +
                "        </Border>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static Style BuildDarkMenuItemStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='MenuItem'>" +
                "  <Setter Property='Foreground' Value='{DynamicResource TextPrimary}'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Padding' Value='12,7,12,7'/>" +
                "  <Setter Property='Cursor' Value='Hand'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='MenuItem'>" +
                "        <Border x:Name='bd' CornerRadius='6' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>" +
                "          <ContentPresenter ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center' HorizontalAlignment='Stretch'/>" +
                "        </Border>" +
                "        <ControlTemplate.Triggers>" +
                "          <Trigger Property='IsHighlighted' Value='True'>" +
                "            <Setter TargetName='bd' Property='Background' Value='{DynamicResource BgHover}'/>" +
                "          </Trigger>" +
                "          <Trigger Property='IsEnabled' Value='False'>" +
                "            <Setter Property='Opacity' Value='0.45'/>" +
                "            <Setter Property='Cursor' Value='Arrow'/>" +
                "          </Trigger>" +
                "        </ControlTemplate.Triggers>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static Style BuildDarkSeparatorStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Separator'>" +
                "  <Setter Property='Height' Value='1'/>" +
                "  <Setter Property='Margin' Value='10,5,10,5'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='Separator'>" +
                "        <Border Height='1' Background='{DynamicResource BorderControl}' Opacity='0.45'/>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        public static ImageSource LoadBrandIcon(string baseDir)
        {
            string pngPath = WatcherClient.FindFile(baseDir, "icon.png");
            if (!string.IsNullOrEmpty(pngPath) && File.Exists(pngPath))
            {
                try
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(pngPath, UriKind.Absolute);
                    bmp.DecodePixelWidth = 64;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
                catch { }
            }

            string icoPath = WatcherClient.FindFile(baseDir, "app.ico");
            if (!string.IsNullOrEmpty(icoPath) && File.Exists(icoPath))
            {
                try
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(icoPath, UriKind.Absolute);
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
                catch { }
            }

            return null;
        }

        public static FrameworkElement BuildBrandMark(string baseDir, double size, ThemePalette palette)
        {
            ImageSource src = LoadBrandIcon(baseDir);
            if (src != null)
            {
                Image img = new Image();
                img.Source = src;
                img.Width = size;
                img.Height = size;
                img.Stretch = Stretch.Uniform;
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                Border wrap = new Border();
                wrap.Width = size;
                wrap.Height = size;
                wrap.CornerRadius = new CornerRadius(8);
                wrap.ClipToBounds = true;
                wrap.Child = img;
                return wrap;
            }

            // Crisp vector fallback matching emerald shield/leaf aesthetic
            Border fallback = new Border();
            fallback.Width = size;
            fallback.Height = size;
            fallback.CornerRadius = new CornerRadius(8);
            fallback.SetResourceReference(Border.BackgroundProperty, "BgSelected");
            fallback.SetResourceReference(Border.BorderBrushProperty, "AccentMuted");
            fallback.BorderThickness = new Thickness(1);
            System.Windows.Shapes.Path glyph = new System.Windows.Shapes.Path();
            glyph.Data = Geometry.Parse("M12,3 C7,3 3,7 3,12 C3,17 7,21 12,21 C17,21 21,17 21,12 C21,9 19,6 16,5 C16,9 13,12 9,12 C9,15 11,17 14,17");
            glyph.StrokeThickness = 1.8;
            glyph.SetResourceReference(Shape.StrokeProperty, "Accent");
            glyph.Stretch = Stretch.Uniform;
            glyph.Margin = new Thickness(6);
            fallback.Child = glyph;
            return fallback;
        }

        public static FrameworkElement BuildIconPath(string geometryData, double size, string brushKey, double strokeThickness)
        {
            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
            p.Data = Geometry.Parse(geometryData);
            p.Width = size;
            p.Height = size;
            p.Stretch = Stretch.Uniform;
            p.StrokeThickness = strokeThickness;
            p.StrokeStartLineCap = PenLineCap.Round;
            p.StrokeEndLineCap = PenLineCap.Round;
            p.StrokeLineJoin = PenLineJoin.Round;
            p.SetResourceReference(Shape.StrokeProperty, brushKey);
            return p;
        }

        public static Button MakeButton(string text, string automationName, bool isPrimary, bool isDanger, RoutedEventHandler onClick)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.FontFamily = Theme.UiFont;
            btn.FontSize = 13;
            btn.FontWeight = isPrimary ? FontWeights.SemiBold : FontWeights.Normal;
            btn.MinHeight = 28;
            btn.Padding = new Thickness(12, 4, 12, 4);
            btn.Cursor = Cursors.Hand;
            btn.FocusVisualStyle = null;
            AutomationProperties.SetName(btn, string.IsNullOrEmpty(automationName) ? text : automationName);

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            if (isPrimary)
            {
                border.SetValue(Border.BackgroundProperty, new DynamicResourceExtension("AccentFill"));
                border.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension("AccentFill"));
                btn.SetResourceReference(Control.ForegroundProperty, "OnAccent");
            }
            else if (isDanger)
            {
                border.SetValue(Border.BackgroundProperty, new DynamicResourceExtension("DangerFill"));
                border.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension("DangerFill"));
                btn.Foreground = Brushes.White;
            }
            else
            {
                border.SetValue(Border.BackgroundProperty, new DynamicResourceExtension("BgSurface"));
                border.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension("BorderControl"));
                btn.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            }

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            if (!isPrimary && !isDanger)
            {
                Trigger hover = new Trigger();
                hover.Property = UIElement.IsMouseOverProperty;
                hover.Value = true;
                hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgHover"), "bd"));
                tpl.Triggers.Add(hover);

                Trigger press = new Trigger();
                press.Property = Button.IsPressedProperty;
                press.Value = true;
                press.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgPressed"), "bd"));
                tpl.Triggers.Add(press);
            }
            else
            {
                Trigger hover = new Trigger();
                hover.Property = UIElement.IsMouseOverProperty;
                hover.Value = true;
                hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.9, "bd"));
                tpl.Triggers.Add(hover);
            }

            Trigger disabled = new Trigger();
            disabled.Property = UIElement.IsEnabledProperty;
            disabled.Value = false;
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "bd"));
            disabled.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Arrow));
            tpl.Triggers.Add(disabled);

            Trigger focused = new Trigger();
            focused.Property = UIElement.IsKeyboardFocusedProperty;
            focused.Value = true;
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "bd"));
            tpl.Triggers.Add(focused);

            btn.Template = tpl;
            if (onClick != null) btn.Click += onClick;
            return btn;
        }

        public static Button MakeGhostButton(string text, string automationName, RoutedEventHandler onClick)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.FontFamily = Theme.UiFont;
            btn.FontSize = 13;
            btn.MinWidth = 28;
            btn.MinHeight = 28;
            btn.Padding = new Thickness(6, 2, 6, 2);
            btn.Cursor = Cursors.Hand;
            btn.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
            AutomationProperties.SetName(btn, automationName);

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgHover"), "bd"));
            hover.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextPrimary")));
            tpl.Triggers.Add(hover);

            Trigger press = new Trigger();
            press.Property = Button.IsPressedProperty;
            press.Value = true;
            press.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgPressed"), "bd"));
            tpl.Triggers.Add(press);

            Trigger focused = new Trigger();
            focused.Property = UIElement.IsKeyboardFocusedProperty;
            focused.Value = true;
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "bd"));
            tpl.Triggers.Add(focused);

            Trigger disabled = new Trigger();
            disabled.Property = UIElement.IsEnabledProperty;
            disabled.Value = false;
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "bd"));
            disabled.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Arrow));
            tpl.Triggers.Add(disabled);

            btn.Template = tpl;
            if (onClick != null) btn.Click += onClick;
            return btn;
        }

        public static Border BuildSwitchCard(
            string title,
            string subtitle,
            string automationName,
            out Border trackOut,
            out Ellipse knobOut,
            Action onToggle)
        {
            Border card = new Border();
            card.CornerRadius = new CornerRadius(6);
            card.BorderThickness = new Thickness(1);
            card.Padding = new Thickness(12, 10, 12, 10);
            card.Margin = new Thickness(0, 0, 0, 8);
            card.Cursor = Cursors.Hand;
            card.Focusable = true;
            card.FocusVisualStyle = null;
            card.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            card.SetResourceReference(Border.BorderBrushProperty, "Separator");
            AutomationProperties.SetName(card, automationName);
            AutomationProperties.SetHelpText(card, "Press Space or Enter to toggle");
            AutomationProperties.SetItemStatus(card, "Off");

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel textCol = new StackPanel();
            textCol.Margin = new Thickness(0, 0, 8, 0);
            TextBlock t = new TextBlock();
            t.Text = title;
            t.FontSize = 13;
            t.FontWeight = FontWeights.SemiBold;
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            TextBlock sub = new TextBlock();
            sub.Text = subtitle;
            sub.FontSize = 12;
            sub.TextWrapping = TextWrapping.Wrap;
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            textCol.Children.Add(t);
            textCol.Children.Add(sub);
            Grid.SetColumn(textCol, 0);
            g.Children.Add(textCol);

            Border track = new Border();
            track.Width = 36;
            track.Height = 20;
            track.CornerRadius = new CornerRadius(10);
            track.VerticalAlignment = VerticalAlignment.Center;
            track.SetResourceReference(Border.BackgroundProperty, "BorderControl");

            Ellipse knob = new Ellipse();
            knob.Width = 14;
            knob.Height = 14;
            knob.HorizontalAlignment = HorizontalAlignment.Left;
            knob.VerticalAlignment = VerticalAlignment.Center;
            knob.Margin = new Thickness(3, 0, 0, 0);
            knob.Fill = Brushes.White;
            track.Child = knob;

            Grid.SetColumn(track, 1);
            g.Children.Add(track);
            card.Child = g;

            bool pressedInside = false;
            card.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                if (card.IsEnabled) card.SetResourceReference(Border.BackgroundProperty, "BgHover");
            };
            card.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                pressedInside = false;
                card.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            };
            card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (card.IsEnabled)
                {
                    pressedInside = true;
                    card.SetResourceReference(Border.BackgroundProperty, "BgPressed");
                }
            };
            card.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                bool shouldToggle = card.IsEnabled && pressedInside;
                pressedInside = false;
                card.SetResourceReference(Border.BackgroundProperty, card.IsMouseOver && card.IsEnabled ? "BgHover" : "BgSurface");
                if (shouldToggle && onToggle != null)
                {
                    e.Handled = true;
                    onToggle();
                }
            };
            card.GotKeyboardFocus += delegate(object s, KeyboardFocusChangedEventArgs e)
            {
                card.SetResourceReference(Border.BorderBrushProperty, "Accent");
            };
            card.LostKeyboardFocus += delegate(object s, KeyboardFocusChangedEventArgs e)
            {
                card.SetResourceReference(Border.BorderBrushProperty, "Separator");
            };
            card.IsEnabledChanged += delegate(object s, DependencyPropertyChangedEventArgs e)
            {
                pressedInside = false;
                card.Cursor = card.IsEnabled ? Cursors.Hand : Cursors.Arrow;
                if (!card.IsEnabled) card.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            };
            card.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (card.IsEnabled && !e.IsRepeat && (e.Key == Key.Space || e.Key == Key.Enter))
                {
                    e.Handled = true;
                    if (onToggle != null) onToggle();
                }
            };

            trackOut = track;
            knobOut = knob;
            return card;
        }

        public static void SetSwitchState(Border track, Ellipse knob, bool isOn)
        {
            if (track == null || knob == null) return;
            track.SetResourceReference(Border.BackgroundProperty, isOn ? "AccentFill" : "BorderControl");
            knob.SetResourceReference(Shape.FillProperty, isOn ? "OnAccent" : "TextPrimary");
            knob.HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            knob.Margin = isOn ? new Thickness(0, 0, 3, 0) : new Thickness(3, 0, 0, 0);
            FrameworkElement card = track.Parent is FrameworkElement ? ((FrameworkElement)track.Parent).Parent as FrameworkElement : null;
            if (card != null) AutomationProperties.SetItemStatus(card, isOn ? "On" : "Off");
        }

        public static void RenderSparkline(Canvas canvas, double[] samples, ThemePalette palette)
        {
            if (canvas == null || palette == null) return;
            canvas.Children.Clear();
            double w = canvas.ActualWidth > 0 ? canvas.ActualWidth : 96;
            double h = canvas.ActualHeight > 0 ? canvas.ActualHeight : 28;
            if (samples == null || samples.Length < 2) return;

            Polyline line = new Polyline();
            line.Stroke = palette.Accent;
            line.StrokeThickness = 1.5;
            line.StrokeLineJoin = PenLineJoin.Round;

            PointCollection pts = new PointCollection(samples.Length);
            double stepX = w / (samples.Length - 1);
            for (int i = 0; i < samples.Length; i++)
            {
                double raw = (double.IsNaN(samples[i]) || double.IsInfinity(samples[i])) ? 0.0 : samples[i];
                double val = Math.Max(0.0, Math.Min(100.0, raw));
                double x = i * stepX;
                double y = h - 2.0 - ((val / 100.0) * (h - 4.0));
                pts.Add(new Point(x, y));
            }
            line.Points = pts;
            canvas.Children.Add(line);
        }
    }
}
