// Slate: theme, small UI helpers and the glass sidebar window.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Slate
{
    public static class Glyph
    {
        public const string Search = "", Settings = "", Add = "", Close = "", Delete = "",
            Eye = "", EyeOff = "", Folder = "", Undo = "", Chevron = "", Grip = "",
            Apps = "", Info = "", Shield = "", Page = "", Broom = "", Sliders = "",
            Tag = "", Desktop = "", Check = "", Open = "", Keyboard = "";
    }

    public static class Theme
    {
        const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:shell=\"clr-namespace:System.Windows.Shell;assembly=PresentationFramework\"";

        public static T Parse<T>(string xaml) where T : class
        {
            return XamlReader.Parse(xaml.Replace("%NS%", Ns)) as T;
        }

        // One pill template, stamped out with different corner radii (a "split button" is a pill cut in two).
        static string Pill(string key, string radius, string extra)
        {
            return @"
  <Style x:Key=""" + key + @""" TargetType=""Button"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink}""/>
    <Setter Property=""Background"" Value=""{StaticResource Fill}""/>
    <Setter Property=""BorderBrush"" Value=""{StaticResource Line}""/>
    <Setter Property=""FontWeight"" Value=""SemiBold""/>
    <Setter Property=""Height"" Value=""36""/>
    <Setter Property=""Padding"" Value=""16,0""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    " + extra + @"
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Grid x:Name=""root"" RenderTransformOrigin=""0.5,0.5"">
            <Grid.RenderTransform><ScaleTransform/></Grid.RenderTransform>
            <Border CornerRadius=""" + radius + @""" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1""/>
            <Border x:Name=""hov"" CornerRadius=""" + radius + @""" Background=""White"" Opacity=""0""/>
            <ContentPresenter Margin=""{TemplateBinding Padding}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""hov"" Property=""Opacity"" Value=""0.09""/></Trigger>
            <Trigger Property=""IsKeyboardFocused"" Value=""True""><Setter TargetName=""hov"" Property=""Opacity"" Value=""0.12""/></Trigger>
            <Trigger Property=""IsPressed"" Value=""True"">
              <Setter TargetName=""hov"" Property=""Opacity"" Value=""0.18""/>
              <Setter TargetName=""root"" Property=""RenderTransform""><Setter.Value><ScaleTransform ScaleX=""0.97"" ScaleY=""0.97""/></Setter.Value></Setter>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Opacity"" Value=""0.4""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>";
        }

        const string Primary = @"<Setter Property=""Background"" Value=""{DynamicResource Accent}""/><Setter Property=""Foreground"" Value=""#FF08121C""/><Setter Property=""BorderBrush"" Value=""#66FFFFFF""/>";
        const string Quiet = @"<Setter Property=""Background"" Value=""Transparent""/><Setter Property=""BorderBrush"" Value=""Transparent""/><Setter Property=""Foreground"" Value=""{StaticResource Ink2}""/><Setter Property=""Padding"" Value=""12,0""/>";
        const string Round = @"<Setter Property=""Background"" Value=""Transparent""/><Setter Property=""BorderBrush"" Value=""Transparent""/><Setter Property=""Foreground"" Value=""{StaticResource Ink3}""/><Setter Property=""Padding"" Value=""0""/><Setter Property=""Width"" Value=""34""/><Setter Property=""Height"" Value=""34""/>";

        public static ResourceDictionary Load()
        {
            string xaml = @"<ResourceDictionary %NS%>
  <SolidColorBrush x:Key=""Ink"" Color=""#FFF4F6FB""/>
  <SolidColorBrush x:Key=""Ink2"" Color=""#B8F4F6FB""/>
  <SolidColorBrush x:Key=""Ink3"" Color=""#75F4F6FB""/>
  <SolidColorBrush x:Key=""Line"" Color=""#24FFFFFF""/>
  <SolidColorBrush x:Key=""LineStrong"" Color=""#42FFFFFF""/>
  <SolidColorBrush x:Key=""Fill"" Color=""#12FFFFFF""/>
  <SolidColorBrush x:Key=""FillHover"" Color=""#21FFFFFF""/>
  <SolidColorBrush x:Key=""Sunk"" Color=""#3D000000""/>
  <SolidColorBrush x:Key=""Accent"" Color=""#FF7CC4FF""/>
  <SolidColorBrush x:Key=""Danger"" Color=""#FFFF8D8D""/>
  <FontFamily x:Key=""Body"">Segoe UI Variable Text, Segoe UI</FontFamily>
  <FontFamily x:Key=""Display"">Segoe UI Variable Display, Segoe UI</FontFamily>
  <FontFamily x:Key=""Glyphs"">Segoe Fluent Icons, Segoe MDL2 Assets</FontFamily>

  <!-- Where the keyboard is (feature 15). WPF draws a focus visual only when focus arrived from the keyboard, so a click
       never leaves one behind. Focus: a ring around pills, switches and choices. RowFocus: the rounded shape of a row. -->
  <Style x:Key=""Focus"">
    <Setter Property=""Control.Template"">
      <Setter.Value>
        <ControlTemplate><Border CornerRadius=""18"" Margin=""-3"" BorderThickness=""2"" BorderBrush=""{DynamicResource Accent}"" SnapsToDevicePixels=""True""/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key=""RowFocus"">
    <Setter Property=""Control.Template"">
      <Setter.Value>
        <ControlTemplate><Border CornerRadius=""16"" Margin=""8,-1"" BorderThickness=""2"" BorderBrush=""{DynamicResource Accent}"" SnapsToDevicePixels=""True""/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""Slider""><Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/></Style>
" + Pill("Pill", "18", "") + Pill("PillPrimary", "18", Primary) + Pill("PillLeft", "18,7,7,18", Primary + @"<Setter Property=""Padding"" Value=""16,0,14,0""/>")
  + Pill("PillRight", "7,18,18,7", Primary + @"<Setter Property=""Padding"" Value=""0""/><Setter Property=""Width"" Value=""36""/>")
  + Pill("PillQuiet", "18", Quiet) + Pill("IconButton", "17", Round) + Pill("Tile", "13", @"<Setter Property=""Padding"" Value=""0""/><Setter Property=""Width"" Value=""44""/><Setter Property=""Height"" Value=""44""/><Setter Property=""Background"" Value=""Transparent""/><Setter Property=""BorderBrush"" Value=""Transparent""/>") + @"

  <!-- A tile in a folder's pop-out cluster: a large icon with its name underneath -->
  <Style x:Key=""Cell"" TargetType=""Button"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink}""/>
    <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
    <Setter Property=""Focusable"" Value=""False""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Grid Width=""100"" Height=""104"" Background=""Transparent"">
            <Border x:Name=""bg"" CornerRadius=""18"" Margin=""3"" Background=""#26FFFFFF"" BorderBrush=""#38FFFFFF"" BorderThickness=""1"" Opacity=""0""/>
            <ContentPresenter x:Name=""cp"" HorizontalAlignment=""Center"" VerticalAlignment=""Top"" Margin=""0,10,0,0"" RenderTransformOrigin=""0.5,0.4"">
              <ContentPresenter.RenderTransform><ScaleTransform/></ContentPresenter.RenderTransform>
            </ContentPresenter>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bg"" Property=""Opacity"" Value=""1""/>
            </Trigger>
            <Trigger Property=""Tag"" Value=""kb"">
              <Setter TargetName=""bg"" Property=""Opacity"" Value=""1""/>
            </Trigger>
            <Trigger Property=""IsPressed"" Value=""True"">
              <Setter TargetName=""cp"" Property=""RenderTransform""><Setter.Value><ScaleTransform ScaleX=""0.92"" ScaleY=""0.92""/></Setter.Value></Setter>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- A row in the sidebar: tile + label, with the small indicator bar from the left edge -->
  <Style x:Key=""Row"" TargetType=""Button"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink}""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RowFocus}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Grid Height=""48"" Background=""Transparent"">
            <Border x:Name=""wide"" CornerRadius=""15"" Margin=""10,0"" Background=""#26FFFFFF"" BorderBrush=""#38FFFFFF"" BorderThickness=""1"" Opacity=""0""/>
            <Border x:Name=""tile"" CornerRadius=""14"" Width=""46"" Height=""46"" Margin=""9,0,0,0"" HorizontalAlignment=""Left"" Background=""#2EFFFFFF"" BorderBrush=""#40FFFFFF"" BorderThickness=""1"" Opacity=""0""/>
            <Border x:Name=""bar"" Width=""3"" Height=""18"" CornerRadius=""0,2,2,0"" Background=""{StaticResource Ink}"" HorizontalAlignment=""Left"" VerticalAlignment=""Center"" Opacity=""0""/>
            <ContentPresenter x:Name=""cp"" Margin=""10,0"" VerticalAlignment=""Center"" RenderTransformOrigin=""0.075,0.5"">
              <ContentPresenter.RenderTransform><ScaleTransform/></ContentPresenter.RenderTransform>
            </ContentPresenter>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""tile"" Property=""Opacity"" Value=""1""/>
              <Setter TargetName=""bar"" Property=""Opacity"" Value=""1""/>
            </Trigger>
            <Trigger Property=""Tag"" Value=""kb"">
              <Setter TargetName=""tile"" Property=""Opacity"" Value=""1""/>
              <Setter TargetName=""bar"" Property=""Opacity"" Value=""1""/>
            </Trigger>
            <MultiDataTrigger>
              <MultiDataTrigger.Conditions>
                <Condition Binding=""{Binding IsMouseOver, RelativeSource={RelativeSource Self}}"" Value=""True""/>
                <Condition Binding=""{Binding Tag, RelativeSource={RelativeSource AncestorType=Window}}"" Value=""open""/>
              </MultiDataTrigger.Conditions>
              <Setter TargetName=""wide"" Property=""Opacity"" Value=""1""/>
              <Setter TargetName=""tile"" Property=""Opacity"" Value=""0""/>
            </MultiDataTrigger>
            <MultiDataTrigger>
              <MultiDataTrigger.Conditions>
                <Condition Binding=""{Binding Tag, RelativeSource={RelativeSource Self}}"" Value=""kb""/>
                <Condition Binding=""{Binding Tag, RelativeSource={RelativeSource AncestorType=Window}}"" Value=""open""/>
              </MultiDataTrigger.Conditions>
              <Setter TargetName=""wide"" Property=""Opacity"" Value=""1""/>
              <Setter TargetName=""tile"" Property=""Opacity"" Value=""0""/>
            </MultiDataTrigger>
            <Trigger Property=""IsPressed"" Value=""True"">
              <Setter TargetName=""cp"" Property=""RenderTransform""><Setter.Value><ScaleTransform ScaleX=""0.9"" ScaleY=""0.9""/></Setter.Value></Setter>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""Box"" TargetType=""TextBox"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink}""/>
    <Setter Property=""CaretBrush"" Value=""{StaticResource Ink}""/>
    <Setter Property=""SelectionBrush"" Value=""{DynamicResource Accent}""/>
    <Setter Property=""Background"" Value=""{StaticResource Sunk}""/>
    <Setter Property=""BorderBrush"" Value=""{StaticResource Line}""/>
    <Setter Property=""Padding"" Value=""12,0""/>
    <Setter Property=""Height"" Value=""36""/>
    <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
    <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""TextBox"">
          <Border x:Name=""b"" CornerRadius=""18"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1.5"">
            <Grid>
              <TextBlock x:Name=""hint"" Text=""{TemplateBinding Tag}"" Foreground=""{StaticResource Ink3}"" Margin=""14,0"" VerticalAlignment=""Center"" Visibility=""Collapsed"" IsHitTestVisible=""False""/>
              <ScrollViewer x:Name=""PART_ContentHost"" Margin=""{TemplateBinding Padding}"" VerticalAlignment=""Center""/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""Text"" Value=""""><Setter TargetName=""hint"" Property=""Visibility"" Value=""Visible""/></Trigger>
            <Trigger Property=""IsKeyboardFocused"" Value=""True""><Setter TargetName=""b"" Property=""BorderBrush"" Value=""{DynamicResource Accent}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key=""InlineBox"" TargetType=""TextBox"" BasedOn=""{StaticResource Box}"">
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""BorderBrush"" Value=""Transparent""/>
    <Setter Property=""FontWeight"" Value=""SemiBold""/>
    <Setter Property=""Height"" Value=""34""/>
  </Style>

  <Style x:Key=""Switch"" TargetType=""CheckBox"">
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""CheckBox"">
          <Grid Width=""46"" Height=""28"" Background=""Transparent"">
            <Border x:Name=""track"" CornerRadius=""14"" Background=""#4D000000"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1""/>
            <Ellipse x:Name=""knob"" Width=""22"" Height=""22"" Fill=""White"" HorizontalAlignment=""Left"" Margin=""3,0,0,0"">
              <Ellipse.RenderTransform><TranslateTransform X=""0""/></Ellipse.RenderTransform>
            </Ellipse>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""track"" Property=""Background"" Value=""{DynamicResource Accent}""/>
              <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName=""knob"" Storyboard.TargetProperty=""(UIElement.RenderTransform).(TranslateTransform.X)"" To=""18"" Duration=""0:0:0.28""><DoubleAnimation.EasingFunction><BackEase Amplitude=""0.5"" EasingMode=""EaseOut""/></DoubleAnimation.EasingFunction></DoubleAnimation></Storyboard></BeginStoryboard></Trigger.EnterActions>
              <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName=""knob"" Storyboard.TargetProperty=""(UIElement.RenderTransform).(TranslateTransform.X)"" To=""0"" Duration=""0:0:0.28""><DoubleAnimation.EasingFunction><BackEase Amplitude=""0.5"" EasingMode=""EaseOut""/></DoubleAnimation.EasingFunction></DoubleAnimation></Storyboard></BeginStoryboard></Trigger.ExitActions>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Radio buttons drawn as glass pills: used for nav tabs and segmented controls -->
  <Style x:Key=""Seg"" TargetType=""RadioButton"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink2}""/>
    <Setter Property=""FontWeight"" Value=""SemiBold""/>
    <Setter Property=""Height"" Value=""30""/>
    <Setter Property=""Padding"" Value=""16,0""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""RadioButton"">
          <Grid Background=""Transparent"">
            <Border x:Name=""b"" CornerRadius=""15"" Background=""#33FFFFFF"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1"" Opacity=""0""/>
            <ContentPresenter Margin=""{TemplateBinding Padding}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter Property=""Foreground"" Value=""{StaticResource Ink}""/></Trigger>
            <Trigger Property=""IsChecked"" Value=""True""><Setter TargetName=""b"" Property=""Opacity"" Value=""1""/><Setter Property=""Foreground"" Value=""{StaticResource Ink}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key=""Tab"" TargetType=""RadioButton"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink2}""/>
    <Setter Property=""FontWeight"" Value=""SemiBold""/>
    <Setter Property=""Height"" Value=""44""/>
    <Setter Property=""Margin"" Value=""0,0,0,4""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""RadioButton"">
          <Grid Background=""Transparent"">
            <Border x:Name=""b"" CornerRadius=""14"" Background=""{StaticResource FillHover}"" BorderBrush=""{StaticResource Line}"" BorderThickness=""1"" Opacity=""0""/>
            <Border x:Name=""bar"" Width=""3"" Height=""18"" CornerRadius=""0,2,2,0"" Background=""{StaticResource Ink}"" HorizontalAlignment=""Left"" Margin=""-12,0,0,0"" Opacity=""0""/>
            <ContentPresenter Margin=""14,0"" VerticalAlignment=""Center""/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter Property=""Foreground"" Value=""{StaticResource Ink}""/></Trigger>
            <Trigger Property=""IsChecked"" Value=""True""><Setter TargetName=""b"" Property=""Opacity"" Value=""1""/><Setter TargetName=""bar"" Property=""Opacity"" Value=""1""/><Setter Property=""Foreground"" Value=""{StaticResource Ink}""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- An accent colour in Preferences: a dot, ringed in white when it is the one chosen. A radio button, so the arrow
       keys, Space and a screen reader all know it as one choice of several. -->
  <Style x:Key=""Swatch"" TargetType=""RadioButton"">
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""Width"" Value=""24""/>
    <Setter Property=""Height"" Value=""24""/>
    <Setter Property=""Margin"" Value=""4,0""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""RadioButton"">
          <Border x:Name=""dot"" CornerRadius=""12"" Background=""{TemplateBinding Background}"" BorderBrush=""White"" BorderThickness=""0""/>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsChecked"" Value=""True""><Setter TargetName=""dot"" Property=""BorderThickness"" Value=""2.5""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""Pick"" TargetType=""ToggleButton"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink}""/>
    <Setter Property=""FocusVisualStyle"" Value=""{StaticResource Focus}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ToggleButton"">
          <Grid Height=""48"" Background=""Transparent"">
            <Border x:Name=""b"" CornerRadius=""14"" Background=""{StaticResource Fill}"" Opacity=""0""/>
            <Border x:Name=""on"" CornerRadius=""14"" Background=""{DynamicResource Accent}"" Opacity=""0""/>
            <ContentPresenter Margin=""2,0,40,0"" VerticalAlignment=""Center""/>
            <Border x:Name=""tick"" Width=""20"" Height=""20"" CornerRadius=""10"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1.5"" HorizontalAlignment=""Right"" Margin=""0,0,12,0"">
              <TextBlock x:Name=""tg"" Text=""&#xE73E;"" FontFamily=""{StaticResource Glyphs}"" FontSize=""11"" Foreground=""#FF08121C"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"" Visibility=""Collapsed""/>
            </Border>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""b"" Property=""Opacity"" Value=""1""/></Trigger>
            <Trigger Property=""IsChecked"" Value=""True"">
              <Setter TargetName=""on"" Property=""Opacity"" Value=""0.16""/>
              <Setter TargetName=""tick"" Property=""Background"" Value=""{DynamicResource Accent}""/>
              <Setter TargetName=""tick"" Property=""BorderBrush"" Value=""Transparent""/>
              <Setter TargetName=""tg"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Opacity"" Value=""0.38""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ScrollBar"">
    <Setter Property=""Width"" Value=""6""/>
    <Setter Property=""MinWidth"" Value=""6""/>
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ScrollBar"">
          <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
            <Track.Thumb>
              <Thumb>
                <Thumb.Template><ControlTemplate TargetType=""Thumb""><Border CornerRadius=""3"" Background=""#40FFFFFF""/></ControlTemplate></Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType=""ContextMenu"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink}""/>
    <Setter Property=""FontFamily"" Value=""{StaticResource Body}""/>
    <Setter Property=""FontSize"" Value=""13.5""/>
    <Setter Property=""HasDropShadow"" Value=""False""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ContextMenu"">
          <Border CornerRadius=""16"" Background=""#FA181C28"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1"" Padding=""6"" Margin=""4"">
            <StackPanel IsItemsHost=""True""/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""MenuItem"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink}""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <!-- Submenus (0.4: New group presets, Move to display) need the PART_Popup and an items host; without them
             WPF shows a MenuItem with children as a dead row. -->
        <ControlTemplate TargetType=""MenuItem"">
          <Grid>
            <Border x:Name=""b"" CornerRadius=""10"" Height=""34"" MinWidth=""180"" Padding=""10,0"" Background=""Transparent"">
              <DockPanel VerticalAlignment=""Center"">
                <TextBlock x:Name=""chev"" DockPanel.Dock=""Right"" Text=""&#xE76C;"" FontFamily=""Segoe Fluent Icons, Segoe MDL2 Assets"" FontSize=""10"" Margin=""12,0,0,0"" VerticalAlignment=""Center"" Foreground=""{StaticResource Ink2}"" Visibility=""Collapsed""/>
                <ContentPresenter ContentSource=""Icon"" Width=""26"" VerticalAlignment=""Center""/>
                <ContentPresenter ContentSource=""Header"" VerticalAlignment=""Center"" RecognizesAccessKey=""False""/>
              </DockPanel>
            </Border>
            <Popup x:Name=""PART_Popup"" Placement=""Right"" HorizontalOffset=""4"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""None""
                   IsOpen=""{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}"">
              <Border CornerRadius=""16"" Background=""#FA181C28"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1"" Padding=""6"" Margin=""4"">
                <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsHighlighted"" Value=""True""><Setter TargetName=""b"" Property=""Background"" Value=""{StaticResource FillHover}""/></Trigger>
            <Trigger Property=""HasItems"" Value=""True""><Setter TargetName=""chev"" Property=""Visibility"" Value=""Visible""/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""ToolTip"">
    <Setter Property=""Foreground"" Value=""{StaticResource Ink}""/>
    <Setter Property=""FontFamily"" Value=""{StaticResource Body}""/>
    <Setter Property=""HasDropShadow"" Value=""False""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ToolTip"">
          <Border CornerRadius=""9"" Background=""#FA181C28"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1"" Padding=""10,6"" Margin=""4"">
            <ContentPresenter/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
            return Parse<ResourceDictionary>(xaml);
        }
    }

    public static class Ui
    {
        public static object Res(string key) { return Application.Current.FindResource(key); }
        public static Brush Brush(string key) { return (Brush)Res(key); }
        public static Style Style(string key) { return (Style)Res(key); }

        public static TextBlock Icon(string glyph, double size = 18, string brush = null)
        {
            var t = new TextBlock { Text = glyph, FontFamily = (FontFamily)Res("Glyphs"), FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (brush != null) t.Foreground = Brush(brush);
            return t;
        }

        public static TextBlock Text(string text, double size = 13.5, string brush = "Ink", FontWeight? weight = null)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = Brush(brush), FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        }

        // 44px tile holding an app icon, or its initial when there is no icon.
        public static Grid AppTile(ImageSource icon, string name, double box = 44, double img = 30)
        {
            var g = new Grid { Width = box, Height = box };
            // One uniform backing tile, so square, round and odd-shaped icons line up as a tidy column.
            double side = Math.Round(box * 0.91);
            g.Children.Add(new Border { Width = side, Height = side, CornerRadius = new CornerRadius(side * 0.3), Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1) });
            img = Math.Round(img * 0.87);
            if (icon != null)
            {
                var im = new Image { Source = icon, Width = img, Height = img };
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                g.Children.Add(im);
            }
            else
            {
                var b = new Border { Width = img, Height = img, CornerRadius = new CornerRadius(9), Background = Brush("FillHover") };
                b.Child = new TextBlock { Text = string.IsNullOrWhiteSpace(name) ? "?" : name.Trim().Substring(0, 1).ToUpper(), FontFamily = (FontFamily)Res("Display"), FontWeight = FontWeights.Bold, FontSize = img * 0.5, Foreground = Brush("Ink2"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                g.Children.Add(b);
            }
            return g;
        }

        public static StackPanel Labelled(UIElement left, string label, double gap = 12)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(left);
            // On glass, text needs help: a soft dark copy sits one pixel below it, which reads as a shadow at almost no cost.
            var under = Text(label, 14, "Ink", FontWeights.Medium);
            under.Foreground = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0));
            under.RenderTransform = new TranslateTransform(0, 0.8);
            var t = Text(label, 14, "Ink", FontWeights.Medium);
            t.ClearValue(TextBlock.ForegroundProperty);
            var both = new Grid { Margin = new Thickness(gap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            both.Children.Add(under);
            both.Children.Add(t);
            sp.Children.Add(both);
            return sp;
        }

        public static MenuItem MenuItem(string glyph, string text, Action onClick, bool danger = false)
        {
            var mi = new MenuItem { Header = text, Icon = Icon(glyph, 15, danger ? "Danger" : "Ink2") };
            if (danger) mi.Foreground = Brush("Danger");
            mi.Click += (s, e) => onClick();
            return mi;
        }

        public static Color ParseColor(string hex, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
        }

        public static void ApplyAccent(string hex)
        {
            var b = new SolidColorBrush(ParseColor(hex, Color.FromRgb(0x7C, 0xC4, 0xFF)));
            b.Freeze();
            Application.Current.Resources["Accent"] = b;
        }

        public static ImageBrush WallBrush(ImageSource src)
        {
            return new ImageBrush(src) { Stretch = Stretch.Fill, TileMode = TileMode.None, ViewportUnits = BrushMappingMode.Absolute, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        }
    }

    public class SidebarWindow : Window
    {
        const double Rail = 64, Open = 300, WinWidth = 420;

        readonly Grid host, content;
        readonly Border glass, rim, edge, toast, markBar, tint, veil, bevel;
        readonly Grid shadow;
        FrameworkElement emptyBox;
        readonly TextBlock toastText, clock;
        readonly TextBox search;
        readonly StackPanel list;
        readonly ScrollViewer scroll;
        readonly Button mark;
        readonly DispatcherTimer openTimer = new DispatcherTimer(), closeTimer = new DispatcherTimer(), toastTimer = new DispatcherTimer();
        readonly List<Button> rows = new List<Button>();
        ImageBrush glassBrush, rimBrush;
        bool isOpen, pinned, pinnedByHotkey, menuOpen, tipOpen, suppressed;
        int kb = -1;
        readonly TextBlock announcer; // the live region: what the arrow keys land on in a pop-out, which never takes focus itself

        public SidebarWindow()
        {
            var root = Theme.Parse<Grid>(@"
<Grid %NS%>
  <Border x:Name=""Edge"" Width=""3"" Background=""#01000000"" HorizontalAlignment=""Left"" Margin=""0,90"" Visibility=""Collapsed""/>
  <Grid x:Name=""Host"" Width=""64"" HorizontalAlignment=""Left"" VerticalAlignment=""Center"" Margin=""10,14"">
    <Grid x:Name=""Shadow"">
      <Border CornerRadius=""32"" Margin=""-9,-4,-9,-13"" Background=""#0A000000""/>
      <Border CornerRadius=""30"" Margin=""-6,-2,-6,-9"" Background=""#10000000""/>
      <Border CornerRadius=""27"" Margin=""-3,-1,-3,-5"" Background=""#18000000""/>
      <Border CornerRadius=""25"" Margin=""-1,0,-1,-2"" Background=""#24000000""/>
    </Grid>
    <Border x:Name=""Glass"" CornerRadius=""24"" Background=""#FF1A2032""/>
    <Border x:Name=""Rim"" CornerRadius=""24"" BorderThickness=""6""/>
    <Border x:Name=""Tint"" CornerRadius=""24""/>
    <Border x:Name=""Veil"" CornerRadius=""24"" Background=""#1AB9C6E0""/>
    <Border CornerRadius=""24"">
      <Border.Background>
        <RadialGradientBrush Center=""0,0"" GradientOrigin=""0,0"" RadiusX=""1.3"" RadiusY=""0.55"">
          <GradientStop Color=""#30FFFFFF"" Offset=""0""/><GradientStop Color=""#00FFFFFF"" Offset=""1""/>
        </RadialGradientBrush>
      </Border.Background>
    </Border>
    <Border x:Name=""Bevel"" CornerRadius=""19"" Margin=""5"" BorderThickness=""1"" Visibility=""Collapsed"">
      <Border.BorderBrush>
        <LinearGradientBrush StartPoint=""0,0"" EndPoint=""0,1"">
          <GradientStop Color=""#66FFFFFF"" Offset=""0""/><GradientStop Color=""#17FFFFFF"" Offset=""0.35""/><GradientStop Color=""#2EFFFFFF"" Offset=""1""/>
        </LinearGradientBrush>
      </Border.BorderBrush>
    </Border>
    <Border CornerRadius=""24"" BorderThickness=""1.3"">
      <Border.BorderBrush>
        <LinearGradientBrush StartPoint=""0,0"" EndPoint=""1,1"">
          <GradientStop Color=""#F0FFFFFF"" Offset=""0""/><GradientStop Color=""#73FFFFFF"" Offset=""0.18""/><GradientStop Color=""#24FFFFFF"" Offset=""0.6""/><GradientStop Color=""#80FFFFFF"" Offset=""1""/>
        </LinearGradientBrush>
      </Border.BorderBrush>
    </Border>
    <Grid ClipToBounds=""True"">
      <Grid x:Name=""Content"" Width=""300"" HorizontalAlignment=""Left"" Margin=""0,10"">
        <Grid.RowDefinitions><RowDefinition Height=""Auto""/><RowDefinition Height=""Auto""/><RowDefinition Height=""*""/><RowDefinition Height=""Auto""/></Grid.RowDefinitions>
        <Grid Height=""48"" Margin=""10,0,10,4"">
          <Button x:Name=""Mark"" Style=""{StaticResource Tile}"" HorizontalAlignment=""Left"" Background=""#1FFFFFFF"" BorderBrush=""{StaticResource LineStrong}"" ToolTip=""Pin the panel open"">
            <Border Width=""20"" Height=""20"" CornerRadius=""6"" BorderBrush=""{StaticResource Ink}"" BorderThickness=""1.6"">
              <Border x:Name=""MarkBar"" Width=""3.5"" CornerRadius=""1.5"" Margin=""2.4"" HorizontalAlignment=""Left"" Background=""{DynamicResource Accent}""/>
            </Border>
          </Button>
          <TextBlock Text=""Slate"" FontFamily=""{StaticResource Display}"" FontSize=""25"" FontWeight=""Bold"" Margin=""57,0,0,2"" VerticalAlignment=""Center""/>
          <TextBlock x:Name=""Clock"" FontSize=""11.5"" Foreground=""{StaticResource Ink3}"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,4,8,0""/>
        </Grid>
        <Grid Grid.Row=""1"" Height=""48"" Margin=""10,0,10,4"">
          <Button x:Name=""SearchTile"" Style=""{StaticResource Tile}"" HorizontalAlignment=""Left"" ToolTip=""Search apps"">
            <TextBlock Text=""&#xE721;"" FontFamily=""{StaticResource Glyphs}"" FontSize=""17"" Foreground=""{StaticResource Ink2}""/>
          </Button>
          <TextBox x:Name=""Search"" Style=""{StaticResource Box}"" Tag=""Search apps"" Margin=""56,0,6,0""/>
        </Grid>
        <ScrollViewer x:Name=""Scroll"" Grid.Row=""2"" VerticalScrollBarVisibility=""Hidden"" HorizontalScrollBarVisibility=""Disabled"" Focusable=""False"">
          <StackPanel x:Name=""List""/>
        </ScrollViewer>
        <StackPanel Grid.Row=""3"" Margin=""0,6,0,0"">
          <Border Height=""1"" Margin=""14,0,14,6"" Background=""{StaticResource Line}""/>
          <StackPanel x:Name=""StatusBox"" Visibility=""Collapsed""/>
          <Button x:Name=""StartBtn"" Style=""{StaticResource Row}"" ToolTip=""Start menu"" Visibility=""Collapsed""/>
          <Button x:Name=""TidyBtn"" Style=""{StaticResource Row}"" ToolTip=""Tidy desktop""/>
          <Button x:Name=""SettingsBtn"" Style=""{StaticResource Row}"" ToolTip=""Settings""/>
        </StackPanel>
        <Border x:Name=""Toast"" Grid.Row=""2"" Grid.RowSpan=""2"" VerticalAlignment=""Bottom"" Margin=""12,0,12,4"" Padding=""14,10"" CornerRadius=""14"" Background=""#F2141722"" BorderBrush=""{StaticResource LineStrong}"" BorderThickness=""1"" Visibility=""Collapsed"">
          <TextBlock x:Name=""ToastText"" TextWrapping=""Wrap"" FontSize=""12.5""/>
        </Border>
      </Grid>
    </Grid>
  </Grid>
</Grid>");
            Title = "Slate";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            Width = WinWidth;
            FontFamily = (FontFamily)Ui.Res("Body");
            FontSize = 13.5;
            Foreground = Ui.Brush("Ink");
            UseLayoutRounding = true;
            Content = root;

            host = (Grid)root.FindName("Host");
            content = (Grid)root.FindName("Content");
            glass = (Border)root.FindName("Glass");
            rim = (Border)root.FindName("Rim");
            tint = (Border)root.FindName("Tint");
            veil = (Border)root.FindName("Veil");
            bevel = (Border)root.FindName("Bevel");
            shadow = (Grid)root.FindName("Shadow");
            edge = (Border)root.FindName("Edge");
            toast = (Border)root.FindName("Toast");
            toastText = (TextBlock)root.FindName("ToastText");
            clock = (TextBlock)root.FindName("Clock");
            clock.Background = Brushes.Transparent; // so the whole line takes the click, not only the glyphs
            clock.Cursor = Cursors.Hand;
            clock.ToolTip = "Calendar and notifications";
            clock.MouseLeftButtonUp += (s, e) => { e.Handled = true; Ext.Safely("clock click", () => Ext.ClockClick(clock)); };
            search = (TextBox)root.FindName("Search");
            list = (StackPanel)root.FindName("List");
            scroll = (ScrollViewer)root.FindName("Scroll");
            mark = (Button)root.FindName("Mark");
            markBar = (Border)root.FindName("MarkBar");
            var tidyBtn = (Button)root.FindName("TidyBtn");
            var settingsBtn = (Button)root.FindName("SettingsBtn");
            var searchTile = (Button)root.FindName("SearchTile");

            tidyBtn.Content = Ui.Labelled(TileGlyph(Glyph.Broom), "Tidy desktop");
            settingsBtn.Content = Ui.Labelled(TileGlyph(Glyph.Settings), "Settings");
            tidyBtn.Click += (s, e) => SlateApp.ShowSettings("tidy");
            startBtn = (Button)root.FindName("StartBtn");
            startBtn.Content = Ui.Labelled(TileGlyph("\uE8FC"), "Start menu");
            startBtn.Click += (s, e) => { TaskbarControl.OpenStartMenu(); closeTimer.Interval = TimeSpan.FromMilliseconds(200); closeTimer.Start(); };
            statusBox = (StackPanel)root.FindName("StatusBox");
            BuildStatus();
            windowsTimer.Tick += (s, e) => PollWindows();
            windowsTimer.Start();
            list.MouseMove += GroupDragMove;
            list.MouseLeftButtonUp += (s, e) => EndGroupDrag();
            list.PreviewMouseLeftButtonUp += (s, e) => { if (groupDrag == null) groupPress = null; }; // a plain click on a group is over
            list.LostMouseCapture += (s, e) => { if (e.OriginalSource == list) EndGroupDrag(); }; // not when a row hands the mouse over to the list
            settingsBtn.Click += (s, e) => SlateApp.ShowSettings("apps");
            mark.Click += (s, e) => { if (Widget && !unrolled) Unroll(true); else SetPinned(!pinned); };
            searchTile.Click += (s, e) => { SetOpen(true); Activate(); search.Focus(); };
            search.TextChanged += (s, e) => { kb = -1; Render(); }; // a new search starts from its top hit

            // Keyboard and screen reader (feature 15). Tab goes round the panel (mark, search, the list as one stop, then the
            // status rows and the footer); inside the list the arrow keys move (OnKey). Names say what icon-only buttons are.
            A11y.NameFromTip(mark);
            A11y.Name(searchTile, "Search apps");
            KeyboardNavigation.SetIsTabStop(searchTile, false); // the box beside it is the stop; the tile is for the pointer
            A11y.Name(search, "Search apps");
            A11y.Help(search, "Type to find an app, then Enter opens it. The down arrow moves into the list.");
            KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Once);
            A11y.Name(tidyBtn, "Tidy desktop");
            A11y.Name(settingsBtn, "Settings");
            A11y.Name(startBtn, "Start menu");
            A11y.MakeLive(toastText);
            announcer = A11y.LiveText();
            Grid.SetRow(announcer, 2);
            content.Children.Add(announcer);
            // The header clock is text the pointer can click; from the keyboard it is a stop of its own and Enter opens the calendar.
            clock.Focusable = true;
            clock.FocusVisualStyle = (Style)Ui.Res("Focus");
            A11y.Help(clock, "Press Enter for the calendar.");
            clock.KeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; Ext.Safely("clock click", () => Ext.ClockClick(clock)); } };
            list.GotKeyboardFocus += OnListFocus;
            // Tabbing into a folded panel spreads it open: a row's focus mark would otherwise hang off the slim rail. Only Tab
            // itself: a background redraw handing focus back to a rebuilt row, just after Escape folded the panel, must not.
            content.GotKeyboardFocus += (s, e) => { if (!isOpen && A11y.FromKeyboard && Keyboard.IsKeyDown(Key.Tab)) SetOpen(true); };

            host.AllowDrop = true;
            host.DragOver += DragOverPanel;
            host.DragLeave += (s, e) => { EndDropLight(); PointerInside(false); }; // DragOver straight after stops the close again while still inside
            host.Drop += DropOnPanel;
            host.MouseEnter += (s, e) => PointerInside(true);
            host.MouseLeave += (s, e) => PointerInside(false);
            // Opened from the edge strip: close again shortly unless the pointer actually comes onto the panel.
            edge.MouseEnter += (s, e) => { SetOpen(true); closeTimer.Interval = TimeSpan.FromMilliseconds(900); closeTimer.Start(); };
            // Tips name the icons in the slim rail. Once the panel is open the labels are visible, so tips only get in the way.
            AddHandler(ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler((s, e) => { if (isOpen) e.Handled = true; else tipOpen = true; }));
            ToolTipClosing += (s, e) => tipOpen = false;
            host.SizeChanged += (s, e) => { AlignGlass(); UpdateRegion(); };
            host.LayoutUpdated += (s, e) => { AlignGlass(); UpdateRegion(); };

            // In widget mode the first hover unrolls the rail from the icon; moving down onto the rail spreads it open.
            openTimer.Tick += (s, e) => { openTimer.Stop(); if (dragging) return; if (Widget && !unrolled) Unroll(true); else SetOpen(true); };
            closeTimer.Tick += (s, e) => { closeTimer.Stop(); if (!pinned && !menuOpen && !dragging && groupDrag == null && !host.IsMouseOver && !FlyHot) { SetOpen(false); Unroll(false); } };
            host.MouseEnter += (s, e) => flyLeave.Stop();
            host.MouseLeave += (s, e) => { if (flyId != null) { flyLeave.Stop(); flyLeave.Start(); } };
            flyHover.Tick += (s, e) =>
            {
                flyHover.Stop();
                Button row;
                if (DateTime.UtcNow < noFlyHoverUntil) return; // the pointer was left there by a drag or a menu, not brought there
                if (Store.Current.Settings.GroupOpen == "click") return; // groups open only when clicked
                if (flyHoverId != null && !menuOpen && !dragging && groupDrag == null && groupPress == null && folderRows.TryGetValue(flyHoverId, out row) && row.IsMouseOver) { OpenFlyout(flyHoverId, false); flyByHover = flyId != null; }
            };
            flyLeave.Tick += (s, e) => { flyLeave.Stop(); if (!menuOpen && !host.IsMouseOver && !FlyHot) CloseFlyout(); };
            flyDone.Tick += (s, e) => { flyDone.Stop(); CloseFlyout(); };
            scroll.ScrollChanged += (s, e) => { if (flyId != null && !rendering) PositionFlyout(); };
            host.MouseMove += (s, e) => { if (Widget && unrolled && !isOpen && !dragging && e.GetPosition(host).Y > OrbHeight + 6) SetOpen(true); };
            LocationChanged += (s, e) => { if (blurOn) { PlaceCarrier(); lastRegion = Rect.Empty; UpdateRegion(); } if (flyId != null) PositionFlyout(); };
            mark.PreviewMouseLeftButtonDown += MarkDown;
            mark.PreviewMouseMove += MarkMove;
            mark.PreviewMouseLeftButtonUp += MarkUp;
            mark.LostMouseCapture += (s, e) => { if (dragging) EndDrag(); };
            toastTimer.Tick += (s, e) => { toastTimer.Stop(); toast.Visibility = Visibility.Collapsed; };

            var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            tick.Tick += (s, e) => UpdateClock();
            tick.Start();
            UpdateClock();

            var place = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            place.Tick += (s, e) => Housekeeping();
            place.Start();

            readDelay.Tick += (s, e) => FinishRead();
            readEvery.Tick += (s, e) => ReadBackdrop();
            Loaded += (s, e) => { ApplyGlass(); ReadBackdrop(); ScheduleReads(); };
            scroll.OpacityMask = new LinearGradientBrush(new GradientStopCollection {
                new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 0.015), new GradientStop(Colors.Black, 0.965), new GradientStop(Colors.Transparent, 1) }, 90);

            PreviewKeyDown += OnKey;
            // A panel opened from the keyboard closes when you click away. One pinned with the mark stays put.
            Deactivated += (s, e) => { if (pinnedByHotkey && !menuOpen) SetPinned(false); if (!pinned && !host.IsMouseOver && !FlyHot && !menuOpen && !dragging) { SetOpen(false); Unroll(false); } };
            SourceInitialized += (s, e) => HideFromAltTab();
            Activated += (s, e) => { if (blurOn) { PlaceCarrier(); lastRegion = Rect.Empty; UpdateRegion(); } }; // being activated lifts this window; bring the glass along
            lensTimer.Tick += (s, e) =>
            {
                if (lens != null && !menuOpen && !lensHold) lens.Repaint();
                var pace = TimeSpan.FromMilliseconds(isOpen || host.IsMouseOver ? 66 : 250);
                if (lensTimer.Interval != pace) lensTimer.Interval = pace;
            };
            lensReveal.Tick += (s, e) => { lensReveal.Stop(); lensHold = false; lastRegion = Rect.Empty; UpdateRegion(); };
            Closed += (s, e) => { if (fly != null) { fly.CloseForGood(); fly = null; } lensTimer.Stop(); if (lens != null) { lens.Destroy(); lens = null; } if (carrier != IntPtr.Zero) { GlassNative.DestroyWindow(carrier); carrier = IntPtr.Zero; sheet = null; blurOn = false; } };
            Store.Changed += OnState;
            // A smart group's members changed (an app was launched, say). May come from any thread; redraw now if the
            // list can be seen, otherwise when the panel next opens, as for open windows.
            GroupMembers.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!Store.Current.Groups.Any(GroupMembers.IsSmart)) return;
                if ((Widget && !unrolled && !isOpen) || (AutoHide && !isOpen)) listStale = true; else Render();
            }));

            Place();
            ApplyWallpaper();
            OnState();
        }

        static Grid TileGlyph(string glyph)
        {
            var g = new Grid { Width = 44, Height = 44 };
            g.Children.Add(Ui.Icon(glyph, 18, "Ink2"));
            return g;
        }

        /* ---- window placement ---- */
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        void HideFromAltTab()
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // WS_EX_TOOLWINDOW
        }

        bool Right { get { return Store.Current.Settings.Side == "right"; } }
        bool AutoHide { get { return Store.Current.Settings.Mode == "autohide"; } }

        /* ---- stage two: clock, volume, network, battery, and a way to the system tray ----
           Two rows above Start, Tidy and Settings, shown while the Windows taskbar is hidden (or always, by choice).
           In the slim rail you see the time and the speaker; opened out, the date, a volume slider and the rest. */
        StackPanel statusBox;
        Button clockBtn;
        TextBlock statusTime, statusDate, volumeGlyph, networkGlyph, batteryText;
        Slider volumeSlider;
        Button networkBtn;
        bool settingVolume, networkBusy;
        int soundSkip; // ticks to wait before asking the sound service again after it failed to answer
        int statusTick;

        void BuildStatus()
        {
            // row one: the time (always visible) and the date. Click for Windows' calendar and notifications.
            statusTime = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var timeTile = new Grid { Width = 44, Height = 44 };
            timeTile.Children.Add(statusTime);
            statusDate = new TextBlock { FontSize = 14, FontWeight = FontWeights.Medium, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var clockRow = new StackPanel { Orientation = Orientation.Horizontal };
            clockRow.Children.Add(timeTile);
            clockRow.Children.Add(statusDate);
            clockBtn = new Button { Style = Ui.Style("Row"), Content = clockRow, ToolTip = "Calendar and notifications" };
            clockBtn.Click += (s, e) => Ext.Safely("clock click", () => Ext.ClockClick(clockBtn)); // the calendar unit swaps in its own flyout
            A11y.Help(clockBtn, "Opens the calendar.");
            statusBox.Children.Add(clockBtn);

            // row two: speaker (click to mute), volume slider, then network, battery and the tray
            volumeGlyph = Ui.Icon("\uE767", 17, "Ink2");
            var mute = new Button { Style = Ui.Style("Tile"), Content = volumeGlyph, ToolTip = "Mute or unmute" };
            mute.Click += (s, e) => { int level; bool muted; if (Audio.Get(out level, out muted)) { Audio.SetMuted(!muted); soundSkip = 0; UpdateVolume(); } };
            volumeSlider = new Slider { Minimum = 0, Maximum = 100, Width = 104, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0), ToolTip = "Volume" };
            volumeSlider.ValueChanged += (s, e) => { if (!settingVolume) { Audio.SetLevel((int)Math.Round(volumeSlider.Value)); volumeSlider.ToolTip = "Volume " + (int)Math.Round(volumeSlider.Value); } };
            networkGlyph = Ui.Icon("\uE701", 15, "Ink2");
            networkBtn = new Button { Style = Ui.Style("IconButton"), Content = networkGlyph, ToolTip = "Network" };
            networkBtn.Click += (s, e) => Keys.QuickSettings();
            batteryText = new TextBlock { FontSize = 11.5, Foreground = Ui.Brush("Ink2"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 4, 0), Visibility = Visibility.Collapsed };
            var tray = new Button { Style = Ui.Style("IconButton"), Content = Ui.Icon("\uE70E", 13, "Ink2"), ToolTip = "Show the system tray for a few seconds" };
            tray.Click += (s, e) => TaskbarControl.Peek();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 48, Margin = new Thickness(10, 0, 10, 0), Background = Brushes.Transparent };
            A11y.NameFromTip(mute);
            A11y.Name(volumeSlider, "Volume");
            A11y.NameFromTip(networkBtn);
            A11y.Help(networkBtn, "Opens Windows quick settings.");
            A11y.NameFromTip(tray);
            row.Children.Add(mute);
            row.Children.Add(volumeSlider);
            row.Children.Add(networkBtn);
            row.Children.Add(batteryText);
            row.Children.Add(tray);
            // the mouse wheel anywhere on this row turns the volume up and down
            row.MouseWheel += (s, e) => { int level; bool muted; if (Audio.Get(out level, out muted)) { Audio.SetLevel(level + (e.Delta > 0 ? 4 : -4)); soundSkip = 0; UpdateVolume(); } e.Handled = true; };
            statusBox.Children.Add(row);
            // Empty until the media and tray units fill them; they sit inside the status area so they show and hide with it.
            MediaSlot = new StackPanel();
            TraySlot = new StackPanel();
            statusBox.Children.Add(MediaSlot);
            statusBox.Children.Add(TraySlot);
            statusBox.Children.Add(new Border { Height = 1, Margin = new Thickness(14, 4, 14, 6), Background = Ui.Brush("Line") });
        }

        /* ---- 0.4 surface for the feature files ---- */
        public Panel MediaSlot { get; private set; }  // media controls (feature 9)
        public Panel TraySlot { get; private set; }   // other apps' tray icons (feature 10)
        public bool IsPanelOpen { get { return isOpen; } }
        public event Action<bool> OpenChanged;        // after the panel spreads open (true) or folds back (false)
        public bool StatusShown { get { return statusBox != null && statusBox.Visibility == Visibility.Visible; } }
        public event Action<bool> StatusShownChanged; // the status rows (and so both slots) came into view or left it
        // A menu a feature opens over the panel: while it is up the panel stays open, exactly as for Slate's own menus.
        public void TrackContextMenu(ContextMenu menu) { TrackMenu(menu); }
        // A full redraw, as after a change to the saved list. Features.Init calls it once every feature is in: the first
        // drawing came before the smart groups had resolvers and before the user's icon packs were loaded.
        public void Refresh() { OnState(); }
        // Opens the panel with one group popped out (used by the launcher and the group launch feature).
        public void OpenGroup(string id)
        {
            if (string.IsNullOrEmpty(id) || !Store.Current.Groups.Any(g => g.Id == id)) return;
            if (Widget && !unrolled) Unroll(true);
            SetOpen(true);
            Dispatcher.BeginInvoke(new Action(() => OpenFlyout(id, false)), DispatcherPriority.Loaded); // after the list has laid out its rows
        }

        void UpdateVolume()
        {
            int level; bool muted;
            if (soundSkip > 0) { soundSkip--; return; }
            if (!Audio.Get(out level, out muted)) { volumeGlyph.Text = "\uE74F"; volumeSlider.IsEnabled = false; soundSkip = 5; return; }
            volumeSlider.IsEnabled = true;
            volumeGlyph.Text = muted || level == 0 ? "\uE74F" : "\uE767";
            if (!volumeSlider.IsMouseCaptureWithin && Math.Abs(volumeSlider.Value - level) >= 1)
            {
                settingVolume = true;
                volumeSlider.Value = level;
                settingVolume = false;
            }
        }

        // Called once a second with the window poll.
        void UpdateStatus()
        {
            var st = Store.Current.Settings;
            var want = st.HideTaskbar || st.ShowStatusAlways ? Visibility.Visible : Visibility.Collapsed;
            if (statusBox.Visibility != want)
            {
                statusBox.Visibility = want;
                clock.Visibility = want == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; // the header clock would say the same thing twice
                statusTick = 0;
                ApplyMirror(statusBox);
                var h = StatusShownChanged;
                if (h != null) Ext.Safely("status shown handler", () => h(want == Visibility.Visible));
            }
            if (want != Visibility.Visible || !IsVisible) return;
            var now = DateTime.Now;
            var time = now.ToString("h:mm");
            if (statusTime.Text != time) { statusTime.Text = time; statusDate.Text = now.ToString("dddd d MMMM"); A11y.Name(clockBtn, "Calendar, " + statusDate.Text + ", " + now.ToString("h:mm tt")); }
            UpdateVolume();
            if (statusTick % 5 == 0)
            {
                if (!networkBusy)
                {
                    networkBusy = true; // the reading can stall while the network is changing, so it is taken off the screen thread
                    System.Threading.Tasks.Task.Run(() => Network.Read()).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        networkBusy = false;
                        if (t.IsFaulted || t.Result == null) return;
                        var net = t.Result;
                        networkGlyph.Text = !net.Connected ? "\uF384" : net.Wireless ? "\uE701" : "\uE839";
                        networkGlyph.Opacity = net.Online ? 1 : 0.5;
                        networkBtn.ToolTip = !net.Connected ? "Not connected" : (net.Name.Length > 0 ? net.Name : "Connected") + (net.Online ? "" : " (no internet)");
                    })));
                }
                int percent; bool charging;
                if (Power.Battery(out percent, out charging)) { batteryText.Text = percent + "%" + (charging ? " +" : ""); batteryText.ToolTip = charging ? "Battery, plugged in" : "Battery"; A11y.Name(batteryText, "Battery " + percent + "%" + (charging ? ", plugged in" : "")); batteryText.Visibility = Visibility.Visible; }
                else batteryText.Visibility = Visibility.Collapsed;
            }
            statusTick++;
        }

        /* ---- stage two: open windows ---- */
        Button startBtn;
        readonly StackPanel openPanel = new StackPanel();
        readonly DispatcherTimer windowsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        List<OpenWindow> windows = new List<OpenWindow>();   // what the Open folder holds (see Settings.OpenShowsAll)
        Dictionary<string, List<OpenWindow>> runningByApp = new Dictionary<string, List<OpenWindow>>(); // panel entry id -> its open windows
        string windowsKey = "", runningKey = "";
        IntPtr lastOther = IntPtr.Zero; // the window that had focus before the pointer came to Slate

        // Diagnostics (SLATE_DIAG=1): where the once-a-second poll spends its time, and how often it redraws.
        static readonly bool Diag = Environment.GetEnvironmentVariable("SLATE_DIAG") == "1";
        bool listStale; // the open-window information changed while the list was out of sight
        int diagTicks, diagRenders, diagOpenRenders, diagRegion, diagLayout;
        double diagPollMs;
        TimeSpan diagCpu;

        void PollWindows()
        {
            if (!Diag) { PollWindowsCore(); return; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            PollWindowsCore();
            diagPollMs += sw.Elapsed.TotalMilliseconds;
            if (++diagTicks % 10 == 0)
            {
                var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
                Log.Write("diag 10 ticks: poll " + diagPollMs.ToString("0") + " ms, full renders " + diagRenders + ", open renders " + diagOpenRenders + ", region updates " + diagRegion + ", layout passes " + diagLayout + ", cpu " + (cpu - diagCpu).TotalMilliseconds.ToString("0") + " ms, lens " + (lens != null) + " timer " + lensTimer.IsEnabled);
                diagPollMs = 0; diagRenders = 0; diagOpenRenders = 0; diagRegion = 0; diagLayout = 0; diagCpu = cpu;
            }
        }

        void PollWindowsCore()
        {
            var st = Store.Current.Settings;
            TaskbarControl.Enforce(st.HideTaskbar);
            UpdateStatus();
            var wantStart = st.HideTaskbar ? Visibility.Visible : Visibility.Collapsed;
            if (startBtn.Visibility != wantStart) startBtn.Visibility = wantStart;
            if (!IsVisible || suppressed) return;
            if (!st.ShowOpenWindows)
            {
                if (windows.Count > 0 || runningByApp.Count > 0) { windows.Clear(); runningByApp.Clear(); windowsKey = ""; runningKey = ""; Render(); }
                return;
            }
            var front = OpenWindows.Foreground();
            if (front != IntPtr.Zero && !OpenWindows.IsOurs(front)) lastOther = front;
            if (menuOpen || groupDrag != null) return;
            // Each window goes to the panel entry it belongs to. An app that lives in a group stays in its group and
            // just gets a running marker there. Only windows of apps that are not in the panel at all are listed under "Open".
            var now = OpenWindows.Snapshot();
            var byApp = new Dictionary<string, List<OpenWindow>>();
            var others = new List<OpenWindow>();
            var apps = Store.Current.Apps.Where(a => !a.Hidden).ToList(); // a hidden entry cannot show its windows, so it does not claim them
            foreach (var w in now)
            {
                var owner = AppIdentity.BestOwner(apps, w);
                if (owner == null) { others.Add(w); continue; }
                List<OpenWindow> mine;
                if (!byApp.TryGetValue(owner.Id, out mine)) byApp[owner.Id] = mine = new List<OpenWindow>();
                mine.Add(w);
            }
            Func<OpenWindow, string> state = w => (w.Minimized ? "m" : "") + (w.Hwnd == lastOther ? "a" : "");
            var pinnedKey = string.Join("|", byApp.OrderBy(p => p.Key).Select(p => p.Key + "=" + string.Join(",", p.Value.Select(w => w.Hwnd + state(w)))));
            var shown = st.OpenShowsAll ? now : others;
            var otherKey = (st.OpenShowsAll ? "all|" : "") + string.Join("|", shown.Select(w => w.Hwnd + ":" + w.Title + ":" + state(w)));
            bool pinnedChanged = pinnedKey != runningKey, otherChanged = otherKey != windowsKey;
            if (!pinnedChanged && !otherChanged) return;
            runningByApp = byApp;
            windows = shown;
            runningKey = pinnedKey;
            windowsKey = otherKey;
            // While the list cannot be seen (folded to the widget icon, or hidden at the edge) there is nothing to redraw:
            // note that it is out of date and catch up the moment the panel is opened.
            if ((Widget && !unrolled && !isOpen) || (AutoHide && !isOpen)) { listStale = true; return; }
            if (pinnedChanged) { diagRenders++; Render(); } else { diagOpenRenders++; RenderOpen(); }
        }

        // The little bar under an icon that says "this is running": wider and lit when it is the window you were last using.
        Border RunningMark(bool active)
        {
            return new Border { Width = active ? 16 : 6, Height = 3, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -1),
                Background = active ? (Brush)Ui.Res("Accent") : new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)) };
        }

        // Clicking a panel entry that is already running behaves like its taskbar button would.
        void SwitchTo(List<OpenWindow> wins)
        {
            int current = wins.FindIndex(w => w.Hwnd == lastOther);
            if (current < 0) { OpenWindows.Activate(wins[0].Hwnd); lastOther = wins[0].Hwnd; }             // not in front: bring it forward
            else if (wins.Count == 1) { OpenWindows.Minimize(wins[0].Hwnd); lastOther = IntPtr.Zero; }    // already in front: tuck it away
            else { var next = wins[(current + 1) % wins.Count]; OpenWindows.Activate(next.Hwnd); lastOther = next.Hwnd; } // several windows: step to the next
            windowsKey = ""; runningKey = "";
            if (!pinned) { closeTimer.Interval = TimeSpan.FromMilliseconds(350); closeTimer.Start(); }
        }

        // The "Open" folder: what you have open, kept in a group of its own at the top of the panel. It behaves like any
        // other group (a tile, a name, a count; click to open or close its tray) and is redrawn on its own, so the rest
        // of the list stays put while windows come and go.
        void RenderOpen()
        {
            RenderOpenCore();
            if (!rendering && flyId == OpenFolder) SyncFlyout(); // its pop-out follows what is open
        }

        void RenderOpenCore()
        {
            folderRows.Remove(OpenFolder);
            folderEdges.Remove(OpenFolder);
            folderNames.Remove(OpenFolder);
            var place = KbPlace();
            bool hadFocus = RowHasFocus();
            openPanel.Children.Clear();
            openRows.Clear();
            tipOpen = false; // a tip over a row that is being rebuilt never reports that it closed
            var st = Store.Current.Settings;
            if (windows.Count == 0 || !st.ShowOpenWindows) { RestoreKb(place, hadFocus); return; }
            bool open = flyId == OpenFolder;
            bool anyActive = windows.Any(w => w.Hwnd == lastOther && !w.Minimized);

            // the tile: a mosaic of the first four things that are open
            var mosaic = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(5) };
            foreach (var w in windows.Take(4))
            {
                var icon = OpenWindows.IconFor(w);
                FrameworkElement cell;
                if (icon != null)
                {
                    var im = new Image { Source = icon, Width = 13, Height = 13 };
                    RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                    cell = im;
                }
                else cell = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(4), Background = Ui.Brush("FillHover") };
                mosaic.Children.Add(cell);
            }
            var tileGrid = new Grid { Width = 44, Height = 44 };
            var tileEdge = new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Child = mosaic,
                Background = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
                BorderBrush = (Brush)Ui.Res("Accent"), BorderThickness = new Thickness(open ? 1.5 : 1), // always accent-edged: this is the live folder
            };
            tileGrid.Children.Add(tileEdge);
            tileGrid.Children.Add(RunningMark(anyActive));

            var grid = new Grid { Width = 280 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(tileGrid);
            var labelUnder = new TextBlock { Text = "Open", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), RenderTransform = new TranslateTransform(0, 0.8) };
            var label = new TextBlock { Text = "Open", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(labelUnder, 1); grid.Children.Add(labelUnder);
            Grid.SetColumn(label, 1); grid.Children.Add(label);
            var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(new TextBlock { Text = windows.Count.ToString(), Foreground = Ui.Brush("Ink3"), FontSize = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            var chev = Ui.Icon(Glyph.Chevron, 10, "Ink3");
            chev.RenderTransformOrigin = new Point(0.5, 0.5);
            chev.RenderTransform = new RotateTransform(PopsLeft ? 90 : -90); // points to where its windows pop out
            right.Children.Add(chev);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            var folder = new Button { Style = Ui.Style("Row"), Content = grid, ToolTip = "Open (" + windows.Count + ")" };
            folder.Click += (s, e) => ToggleFlyout(OpenFolder);
            var folderMenu = new ContextMenu();
            var openToggle = Ui.MenuItem(Glyph.Open, "Open folder", () => { if (flyId == OpenFolder) CloseFlyout(); else OpenFlyout(OpenFolder, false); });
            folderMenu.Items.Add(openToggle);
            folderMenu.Opened += (s, e) => openToggle.Header = flyId == OpenFolder ? "Close folder" : "Open folder";
            folderMenu.Items.Add(Ui.MenuItem(Glyph.Sliders, "Open windows settings", () => SlateApp.ShowSettings("prefs")));
            TrackMenu(folderMenu);
            folder.ContextMenu = folderMenu;
            WireFolder(folder, OpenFolder, tileEdge);
            int openCount = windows.Count;
            folderNames[OpenFolder] = o => A11y.OpenFolderName(openCount, o);
            A11y.Name(folder, A11y.OpenFolderName(openCount, open));
            A11y.Help(folder, FolderHelp);
            openPanel.Children.Add(folder);
            openRows.Add(folder);
            // a clear line between what is open and your own groups
            openPanel.Children.Add(new Border { Height = 1, Margin = new Thickness(14, 6, 14, 8), Background = Ui.Brush("LineStrong") });
            ApplyMirror(openPanel);
            RestoreKb(place, hadFocus); // keep the keyboard's place across a redraw
        }

        /* ---- dragging a group to a new place in the panel ---- */
        class Block { public Group Group; public FrameworkElement First, Last; }
        readonly List<Block> blocks = new List<Block>();
        Group groupDrag, groupPress;
        Point groupPressAt;

        void GroupDragMove(object sender, MouseEventArgs e)
        {
            if (groupDrag == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndGroupDrag(); return; }
            double y = e.GetPosition(list).Y;
            int from = blocks.FindIndex(b => b.Group == groupDrag);
            if (from < 0) return;
            for (int i = 0; i < blocks.Count; i++)
            {
                if (i == from) continue;
                double top = blocks[i].First.TranslatePoint(new Point(0, 0), list).Y;
                double bottom = blocks[i].Last.TranslatePoint(new Point(0, blocks[i].Last.ActualHeight), list).Y;
                if (y < top || y > bottom) continue;
                // swap only once the pointer is past the middle of the neighbour, so tall and short blocks do not flip back and forth
                double middle = (top + bottom) / 2;
                if (i > from ? y < middle : y > middle) break;
                var groups = Store.Current.Groups;
                var target = blocks[i].Group;
                groups.Remove(groupDrag);
                int at = groups.IndexOf(target);
                groups.Insert(i > from ? at + 1 : at, groupDrag);
                Render();
                list.UpdateLayout();
                break;
            }
        }

        void EndGroupDrag()
        {
            groupPress = null;
            if (groupDrag == null) return;
            groupDrag = null;
            if (list.IsMouseCaptured) list.ReleaseMouseCapture();
            Store.Commit(); // saves the new order and redraws
            noFlyHoverUntil = DateTime.UtcNow.AddMilliseconds(500);
            if (!host.IsMouseOver && !pinned) { closeTimer.Interval = TimeSpan.FromMilliseconds(400); closeTimer.Start(); }
        }

        /* ---- mirrored layout ----
           When the panel sits against the right (docked right, or the widget near the right edge) everything is laid
           out right to left, so the icon column stays under the pointer and the labels spread out to the left. Text,
           pictures and glyphs themselves are kept the normal way round. */
        bool mirrored;
        void ApplyMirror(DependencyObject scope = null)
        {
            bool want = host.HorizontalAlignment == HorizontalAlignment.Right;
            if (scope == null)
            {
                mirrored = want;
                content.FlowDirection = want ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                content.HorizontalAlignment = want ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                scope = content;
            }
            foreach (var child in LogicalTreeHelper.GetChildren(scope))
            {
                var d = child as DependencyObject;
                if (d == null) continue;
                var text = d as TextBlock;
                if (text != null) { text.FlowDirection = FlowDirection.LeftToRight; text.TextAlignment = want ? TextAlignment.Right : TextAlignment.Left; continue; }
                var picture = d as Image;
                if (picture != null) { picture.FlowDirection = FlowDirection.LeftToRight; continue; }
                var box = d as TextBox;
                if (box != null) { box.FlowDirection = FlowDirection.LeftToRight; continue; }
                ApplyMirror(d);
            }
        }

        bool Widget { get { return Store.Current.Settings.Mode == "widget"; } }
        const double OrbHeight = 68;   // the panel folded down to just the Slate mark
        const double MinUnroll = 360;  // the icon is never parked so low that the rail has less room than this to open
        bool unrolled;                 // widget mode: false = just the icon, true = the rail is showing
        bool dragging, wasWidget;

        public void Place()
        {
            var wa = Screens.WorkArea;
            if (Widget)
            {
                if (dragging) return;
                var st = Store.Current.Settings;
                if (st.WidgetX < 0 || st.WidgetY < 0) { st.WidgetX = wa.Left + 28; st.WidgetY = wa.Top + 120; }
                // Kept on the main display, with room for the icon itself.
                double x = Math.Max(wa.Left + 4, Math.Min(st.WidgetX, wa.Right - Rail - 4));
                double y = Math.Max(wa.Top + 4, Math.Min(st.WidgetY, wa.Bottom - MinUnroll - 8));
                bool flip = x + Open + 12 > wa.Right; // close to the right edge: spread to the left instead
                var side = flip ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                if (host.HorizontalAlignment != side) { host.HorizontalAlignment = side; ApplyMirror(); }
                if (host.VerticalAlignment != VerticalAlignment.Top) host.VerticalAlignment = VerticalAlignment.Top;
                double wl = flip ? x + Rail + 10 - WinWidth : x - 10, wt = y - 14;
                if (Math.Abs(Left - wl) > 0.5 || double.IsNaN(Left)) Left = wl;
                if (Math.Abs(Top - wt) > 0.5 || double.IsNaN(Top)) Top = wt;
                double wh = wa.Bottom - wt;
                if (Math.Abs(Height - wh) > 0.5 || double.IsNaN(Height)) Height = wh;
                host.MaxHeight = Math.Max(OrbHeight, wa.Bottom - y - 8); // the rail unrolls downward and never runs off the screen
                if (!wasWidget)
                {
                    // Entering widget mode: fold to the icon, unless the panel is open right now (then it stays unrolled).
                    wasWidget = true;
                    unrolled = isOpen;
                    host.BeginAnimation(HeightProperty, null);
                    host.Height = isOpen ? double.NaN : OrbHeight;
                }
                return;
            }
            if (wasWidget)
            {
                wasWidget = false; unrolled = false;
                host.BeginAnimation(HeightProperty, null);
                host.Height = double.NaN;
                host.MaxHeight = double.PositiveInfinity;
                host.VerticalAlignment = VerticalAlignment.Center;
                dragging = false; pressed = false;
            }
            double left = Right ? wa.Right - WinWidth : wa.Left;
            if (Math.Abs(Left - left) > 0.5 || double.IsNaN(Left)) Left = left;
            if (Math.Abs(Top - wa.Top) > 0.5 || double.IsNaN(Top)) Top = wa.Top;
            if (Math.Abs(Height - wa.Height) > 0.5 || double.IsNaN(Height)) Height = wa.Height;
            var align = Right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            if (host.HorizontalAlignment != align) { host.HorizontalAlignment = align; edge.HorizontalAlignment = align; ApplyMirror(); }
        }

        void Housekeeping()
        {
            Place();
            bool busy = Shell.FullScreenBusy(new WindowInteropHelper(this).Handle);
            if (busy != suppressed)
            {
                suppressed = busy;
                if (busy) { CloseFlyout(); Hide(); } else { Show(); }
                if (IsLoaded) ApplyGlass();
            }
            if (blurOn)
            {
                PlaceCarrier(); // keep the glass directly under the panel
                RECT at;
                bool moved = GetWindowRect(new WindowInteropHelper(this).Handle, out at) && (at.L != keptAt.L || at.T != keptAt.T || at.R != keptAt.R || at.B != keptAt.B);
                if (moved || ++keptTicks >= 10) { keptAt = at; keptTicks = 0; lastRegion = Rect.Empty; UpdateRegion(); } // moved, DPI change, or the occasional safety pass
            }
            if (Wallpaper.ChangedOnDisk()) { Wallpaper.Refresh(); ApplyWallpaper(); SlateApp.WallpaperChanged(); }
        }

        /* ---- glass ----
           Real glass: a bare native window (the "carrier") sits directly beneath this one and hosts a sheet drawn by
           Windows' composition layer. The sheet is a host backdrop brush (a live, blurred view of whatever is behind
           the window: apps as well as the wallpaper) plus a tint, clipped to the panel's rounded shape. Unlike the
           acrylic materials it keeps working while the window is not the active one, and it costs no CPU here:
           Windows draws it. This window, on top, only draws the rim, icons and text.
           How frosted and how tinted it is comes from Preferences (GlassBlur, GlassTint).
           If the sheet cannot be created, fall back to a blurred picture: a periodic read of the screen strip under
           the window, or failing that the Windows wallpaper file pinned to the monitor. */
        bool blurWanted = true;   // false once the composition sheet could not be created
        bool blurOn;
        string glassMode = "";
        IntPtr carrier;
        GlassNative.Sheet sheet;
        GlassLens lens;          // the clear, bent ring at the edge (optional)
        bool lensFailed;
        readonly DispatcherTimer lensTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        const double Ring = 5, Squeeze = 9; // DIPs: width of the clear ring, and how far the lens bends the picture inward

        static string GlassKey()
        {
            var st = Store.Current.Settings;
            return st.GlassStyle + ":" + st.EdgeLens + ":" + st.GlassBlur + ":" + st.GlassTint;
        }

        static Brush TintBrush(byte top, byte bottom)
        {
            var b = new LinearGradientBrush(Color.FromArgb(top, 0x10, 0x13, 0x1C), Color.FromArgb(bottom, 0x10, 0x13, 0x1C), 90);
            b.Freeze();
            return b;
        }

        bool EnsureSheet()
        {
            if (sheet != null) return true;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                // Layered as well: this is lab sample "G", the variant chosen on the real screen.
                carrier = GlassNative.CreateCarrier(GlassNative.ExToolWindow | GlassNative.ExNoActivate | GlassNative.ExTransparent | GlassNative.ExTopmost | GlassNative.ExNoRedirection | GlassNative.ExLayered);
                if (carrier == IntPtr.Zero) throw new InvalidOperationException("the carrier window could not be created");
                GlassNative.SetLayeredWindowAttributes(carrier, 0, 255, 2);
                sheet = GlassNative.CreateHostBackdropSheet(carrier, 8, 8, 24);
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("real glass not available, using the picture fallback: " + ex.Message);
                blurWanted = false;
                sheet = null;
                if (carrier != IntPtr.Zero) { GlassNative.DestroyWindow(carrier); carrier = IntPtr.Zero; }
                return false;
            }
        }

        // Keep the carrier exactly under this window: same rectangle, next below it in the stacking order.
        void PlaceCarrier()
        {
            if (carrier == IntPtr.Zero) return;
            var hwnd = new WindowInteropHelper(this).Handle;
            RECT rc;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out rc)) return;
            bool show = IsVisible && !suppressed;
            GlassNative.SetWindowPos(carrier, hwnd, rc.L, rc.T, rc.R - rc.L, rc.B - rc.T, 0x10 | (show ? 0x40 : 0x80)); // no activate, show or hide
        }

        // Everything of Slate's own that the edge lens must never show.
        IntPtr[] LensSkips()
        {
            var skip = new List<IntPtr> { lens.Host, carrier, new WindowInteropHelper(this).Handle };
            if (fly != null) skip.AddRange(fly.Handles.Where(h => h != IntPtr.Zero));
            return skip.ToArray();
        }

        public void RefreshGlass() { if (IsLoaded) ApplyGlass(); if (fly != null) fly.RefreshGlass(); }

        void ApplyGlass()
        {
            var st = Store.Current.Settings;
            bool panelShown = !(AutoHide && !isOpen) && !suppressed && IsVisible;
            blurOn = blurWanted && IsLoaded && EnsureSheet();
            glassMode = GlassKey();

            if (blurOn)
            {
                glass.Background = Brushes.Transparent;
                rim.BorderBrush = null;
                glassBrush = null; rimBrush = null;
                shadow.Visibility = Visibility.Collapsed;
                // The real tint lives in the sheet. A few steps of alpha here keep every pixel of the panel clickable, even mid-fade.
                tint.Background = new SolidColorBrush(Color.FromArgb(0x04, 0, 0, 0));
                veil.Background = new LinearGradientBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90);
                sheet.SetLook(st.GlassBlur / 100f, (byte)Math.Round(st.GlassTint * 2.3), 0x0B, 0x0D, 0x13);
                sheet.SetShown(panelShown);
                bool wantLens = st.EdgeLens && !lensFailed;
                if (wantLens && lens == null)
                {
                    try
                    {
                        lens = GlassLens.Create();
                        // never show Slate itself; if Windows refuses, the lens would show a copy of the panel inside the panel
                        if (!lens.Exclude(LensSkips())) throw new InvalidOperationException("the lens filter list was refused");
                    }
                    catch (Exception ex) { DropLens("edge lens not available: " + ex.Message); }
                }
                if (!wantLens && lens != null) { lens.Destroy(); lens = null; }
                bevel.Visibility = lens != null ? Visibility.Visible : Visibility.Collapsed;
                if (lens != null && panelShown) lensTimer.Start();
                else { lensTimer.Stop(); if (lens != null) lens.Hide(); }
                PlaceCarrier();
                lastRegion = Rect.Empty;
                UpdateRegion();
            }
            else
            {
                lensTimer.Stop();
                if (lens != null) { lens.Destroy(); lens = null; }
                bevel.Visibility = Visibility.Collapsed;
                shadow.Visibility = Visibility.Visible;
                byte a = (byte)Math.Round(60 + st.GlassTint * 1.4);
                tint.Background = TintBrush((byte)(a * 0.6), a);
                veil.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xB9, 0xC6, 0xE0));
                if (glassBrush == null) { live = false; ApplyWallpaper(); ReadBackdrop(); }
            }
        }

        // Move the sheet's rounded shape to where the panel is right now (device pixels inside this window).
        void UpdateRegion()
        {
            if (!blurOn || sheet == null) return;
            var src = PresentationSource.FromVisual(this);
            if (src == null || src.CompositionTarget == null || host.ActualWidth < 1) return;
            double sx = src.CompositionTarget.TransformToDevice.M11, sy = src.CompositionTarget.TransformToDevice.M22;
            Point p;
            try { p = host.TranslatePoint(new Point(0, 0), this); } catch { return; }
            var key = new Rect(p.X * sx, p.Y * sy, host.ActualWidth * sx, host.ActualHeight * sy);
            diagLayout++;
            if (key == lastRegion) return;
            diagRegion++;
            lastRegion = key;
            // With the lens on, the frosted sheet is pulled in so a clear ring of the bent picture shows around it.
            double ring = lens != null ? Ring * sx : 0;
            sheet.SetShape((float)(key.X + ring), (float)(key.Y + ring), (float)Math.Max(1, key.Width - 2 * ring), (float)Math.Max(1, key.Height - 2 * ring), (float)Math.Max(1, 24 * sx - ring));
            if (lens != null)
            {
                RECT rc;
                if (GetWindowRect(new WindowInteropHelper(this).Handle, out rc))
                {
                    bool show = !(AutoHide && !isOpen) && !suppressed && IsVisible && !menuOpen && !lensHold;
                    if (!lens.Update(new GlassNative.RECT { L = rc.L, T = rc.T, R = rc.R, B = rc.B }, key, Squeeze * sx, 24 * sx, carrier, show))
                    {
                        DropLens("edge lens transform was refused");
                        Dispatcher.BeginInvoke(new Action(ApplyGlass)); // redraw without the ring
                    }
                }
            }
        }
        Rect lastRegion = Rect.Empty;
        RECT keptAt;
        int keptTicks;

        bool lensHold; // true while the panel is fading in from auto-hide: the sharp lens waits for the frost
        readonly DispatcherTimer lensReveal = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(170) };

        void DropLens(string why)
        {
            Log.Write(why);
            bool first = !lensFailed;
            lensFailed = true;
            lensTimer.Stop();
            if (lens != null) { lens.Destroy(); lens = null; }
            if (first) ShowToast("Edge refraction is not available on this PC, so the glass is shown without it.", false);
        }

        bool live;              // true once a screen read has succeeded
        bool reading;
        readonly DispatcherTimer readDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        readonly DispatcherTimer readEvery = new DispatcherTimer();

        public void ApplyWallpaper()
        {
            if (blurOn) return; // real blur needs no picture
            if (live) return; // the live picture is better than the file
            if (Wallpaper.Blurred == null) { glassBrush = null; rimBrush = null; glass.Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x20, 0x32)); rim.BorderBrush = null; return; }
            SetGlass(Wallpaper.Blurred, Wallpaper.Rim);
        }

        void SetGlass(ImageSource blurred, ImageSource sharp)
        {
            glassBrush = Ui.WallBrush(blurred);
            rimBrush = Ui.WallBrush(sharp);
            glass.Background = glassBrush;
            rim.BorderBrush = rimBrush;
            rim.Opacity = 0.85;
            lastAlign = Rect.Empty;
            AlignGlass();
        }

        Rect lastAlign = Rect.Empty;
        void AlignGlass()
        {
            if (glassBrush == null || !IsLoaded) return;
            Point p;
            try { p = host.TranslatePoint(new Point(0, 0), this); } catch { return; }
            Rect r;
            if (live)
            {
                // The picture covers exactly this window.
                double w = ActualWidth, h = ActualHeight;
                r = new Rect(-p.X, -p.Y, w, h);
                if (r == lastAlign) return;
                rimBrush.Viewport = new Rect(-p.X - w * 0.03, -p.Y - h * 0.012, w * 1.06, h * 1.024);
            }
            else
            {
                // The picture covers the whole of the panel's display (critique 9: not always the primary one).
                var mon = Screens.Bounds;
                double x = Left + p.X - mon.Left, y = Top + p.Y - mon.Top;
                double mw = mon.Width, mh = mon.Height;
                r = new Rect(-x, -y, mw, mh);
                if (r == lastAlign) return;
                rimBrush.Viewport = new Rect(-x - mw * 0.02, -y - mh * 0.03, mw * 1.05, mh * 1.05);
            }
            lastAlign = r;
            glassBrush.Viewport = r;
        }

        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

        // Step 1: ask Windows to leave this window out of screen reads for a moment (nothing changes on screen).
        void ReadBackdrop()
        {
            if (blurOn) return;
            if (reading || suppressed || menuOpen || tipOpen || !IsVisible) return; // menus and tips are separate windows and would be read into the glass
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !SetWindowDisplayAffinity(hwnd, 0x11)) return; // not supported: keep the wallpaper file
            reading = true;
            readDelay.Start();
        }

        // Step 2: copy the strip of screen under the window at quarter size, then let the window be captured again.
        void FinishRead()
        {
            readDelay.Stop();
            var hwnd = new WindowInteropHelper(this).Handle;
            System.Windows.Media.Imaging.BitmapSource shot = null;
            try
            {
                RECT rc;
                if (GetWindowRect(hwnd, out rc) && rc.R > rc.L && rc.B > rc.T)
                {
                    int sw = rc.R - rc.L, sh = rc.B - rc.T, w = Math.Max(1, sw / 4), h = Math.Max(1, sh / 4);
                    IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h), old = SelectObject(mem, bmp);
                    try
                    {
                        SetStretchBltMode(mem, 4); // HALFTONE
                        if (StretchBlt(mem, 0, 0, w, h, screen, rc.L, rc.T, sw, sh, 0x00CC0020))
                        {
                            SelectObject(mem, old);
                            shot = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                            shot.Freeze();
                        }
                    }
                    finally { SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
                }
            }
            catch (Exception ex) { Log.Write("backdrop read failed: " + ex.Message); }
            finally { SetWindowDisplayAffinity(hwnd, 0); reading = false; }
            if (shot == null || blurOn) return;
            try
            {
                // A completely black read means Windows gave us nothing useful (protected content, locked screen).
                var probe = new System.Windows.Media.Imaging.FormatConvertedBitmap(shot, PixelFormats.Bgr32, null, 0);
                var px = new byte[probe.PixelWidth * probe.PixelHeight * 4];
                probe.CopyPixels(px, probe.PixelWidth * 4, 0);
                int peak = 0;
                for (int i = 0; i < px.Length; i += 16) { if (px[i] > peak) peak = px[i]; if (px[i + 1] > peak) peak = px[i + 1]; if (px[i + 2] > peak) peak = px[i + 2]; }
                if (peak < 6) { if (!live) ApplyWallpaper(); return; }
                var blurred = Wallpaper.Blur(shot, 16, 1.06);
                var sharp = Wallpaper.Blur(shot, 1.6, 1.0);
                live = true;
                SetGlass(blurred, sharp);
            }
            catch (Exception ex) { Log.Write("backdrop blur failed: " + ex.Message); }
        }

        void ScheduleReads()
        {
            readEvery.Stop();
            readEvery.Interval = TimeSpan.FromSeconds(isOpen ? 2.5 : 12);
            readEvery.Start();
        }

        /* ---- open / close ---- */
        void PointerInside(bool inside)
        {
            if (inside) { closeTimer.Stop(); if (!isOpen && !(Widget && unrolled)) { openTimer.Interval = TimeSpan.FromMilliseconds(90); openTimer.Start(); } }
            else { openTimer.Stop(); closeTimer.Interval = TimeSpan.FromMilliseconds(280); closeTimer.Start(); }
        }

        void SetOpen(bool open)
        {
            if (isOpen == open) return;
            if (open && Widget && !unrolled) Unroll(true);
            isOpen = open;
            if (open && listStale) { listStale = false; Render(); }
            Tag = open ? "open" : null;
            if (!open)
            {
                CloseFlyout();
                if (search.Text.Length > 0) search.Text = "";
                SetKb(-1);
                Keyboard.ClearFocus();
            }
            if (emptyBox != null) emptyBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            markBar.Width = open ? 9 : 3.5;
            ApplyMode(true);
            if (open) ReadBackdrop();
            ScheduleReads();
            var h = OpenChanged;
            if (h != null) Ext.Safely("panel open handler", () => h(open));
        }

        void ApplyMode(bool animate)
        {
            double to = isOpen ? Open : Rail;
            bool hidden = AutoHide && !isOpen;
            edge.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
            if (hidden)
            {
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
                fade.Completed += (s, e) => { if (AutoHide && !isOpen) { host.Visibility = Visibility.Collapsed; ApplyGlass(); } };
                host.BeginAnimation(OpacityProperty, fade);
                if (blurOn && sheet != null) sheet.Fade(0f, 180);
                if (lens != null) lens.Hide();
                host.BeginAnimation(WidthProperty, new DoubleAnimation(Rail, TimeSpan.FromMilliseconds(180)));
                return;
            }
            host.Visibility = Visibility.Visible;
            if (lens != null && (animate || AutoHide)) HoldLens(isOpen ? 360 : 300);
            if (IsLoaded) ApplyGlass(); // also brings the glass sheet back after auto-hide
            if (blurOn && sheet != null) sheet.Fade(1f, 160);
            host.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
            if (!animate) { host.BeginAnimation(WidthProperty, null); host.Width = to; return; }
            // One smooth glide to the final width: no overshoot, so nothing has to settle back at the end.
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(isOpen ? 300 : 240)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } };
            host.BeginAnimation(WidthProperty, anim);
        }

        // Re-shaping the lens on every frame of an animation is what made the spread hitch. It steps aside while the
        // panel moves and returns, already in its final shape, once the movement is over.
        void HoldLens(int milliseconds)
        {
            if (lens == null) return;
            lensHold = true;
            lens.Hide();
            lensReveal.Stop();
            lensReveal.Interval = TimeSpan.FromMilliseconds(milliseconds);
            lensReveal.Start();
        }

        /* ---- widget mode: the panel folds down to a floating icon ---- */
        void Unroll(bool on)
        {
            if (!Widget || unrolled == on) return;
            unrolled = on;
            if (on && listStale) { listStale = false; Render(); }
            HoldLens(340);
            double from = host.ActualHeight > 0 ? host.ActualHeight : OrbHeight;
            host.BeginAnimation(HeightProperty, null);
            if (on)
            {
                // Find the rail's natural height (it may be shorter than the room available), then glide to it.
                host.Height = double.NaN;
                host.Measure(new Size(host.Width + 20, host.MaxHeight + 28));
                double target = Math.Max(OrbHeight, Math.Min(host.MaxHeight, host.DesiredSize.Height - 28));
                var a = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(300)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } };
                a.Completed += (s, e) => { if (unrolled && Widget) { host.BeginAnimation(HeightProperty, null); host.Height = double.NaN; } }; // then let it follow its content
                host.BeginAnimation(HeightProperty, a);
            }
            else
            {
                var a = new DoubleAnimation(from, OrbHeight, TimeSpan.FromMilliseconds(240)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } };
                a.Completed += (s, e) => { if (!unrolled && Widget) { host.BeginAnimation(HeightProperty, null); host.Height = OrbHeight; } };
                host.BeginAnimation(HeightProperty, a);
            }
            mark.ToolTip = on ? "Pin the panel open" : "Slate: hover to open, drag to move";
        }

        // Dragging the icon. A press that does not move is still an ordinary click.
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        POINT dragFrom;
        double dragX, dragY;
        bool pressed;

        double DeviceScale()
        {
            var src = PresentationSource.FromVisual(this);
            return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformToDevice.M11 : 1.0;
        }

        void MarkDown(object sender, MouseButtonEventArgs e)
        {
            if (!Widget || isOpen) return; // only the folded icon and the slim rail can be dragged
            pressed = GetCursorPos(out dragFrom);
            dragX = Store.Current.Settings.WidgetX;
            dragY = Store.Current.Settings.WidgetY;
        }

        void MarkMove(object sender, MouseEventArgs e)
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed) { pressed = false; if (dragging) EndDrag(); return; }
            POINT now;
            if (!GetCursorPos(out now)) return;
            double scale = DeviceScale(), dx = (now.X - dragFrom.X) / scale, dy = (now.Y - dragFrom.Y) / scale;
            if (!dragging)
            {
                if (Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
                dragging = true;
                CloseFlyout();
                openTimer.Stop(); closeTimer.Stop();
                if (lens != null) { lensHold = true; lensReveal.Stop(); lens.Hide(); }
                mark.CaptureMouse();
            }
            var wa = Screens.WorkArea;
            var st = Store.Current.Settings;
            st.WidgetX = Math.Max(wa.Left + 4, Math.Min(dragX + dx, wa.Right - Rail - 4));
            st.WidgetY = Math.Max(wa.Top + 4, Math.Min(dragY + dy, wa.Bottom - MinUnroll - 8));
            dragging = false; Place(); dragging = true; // Place ignores calls mid-drag from the housekeeping timer, not ours
        }

        void MarkUp(object sender, MouseButtonEventArgs e)
        {
            pressed = false;
            if (!dragging) return;
            e.Handled = true; // this was a move, not a click
            EndDrag();
        }

        // Every way a drag can end comes through here: button released, or the mouse taken away (Alt+Tab, Start, a prompt).
        void EndDrag()
        {
            pressed = false;
            if (!dragging) return;
            dragging = false;
            if (mark.IsMouseCaptured) mark.ReleaseMouseCapture();
            try { Store.Save(); } catch (Exception ex) { Log.Write("save failed: " + ex.Message); }
            Place();
            if (lens != null) HoldLens(120); else lensHold = false;
            if (!host.IsMouseOver) { closeTimer.Interval = TimeSpan.FromMilliseconds(600); closeTimer.Start(); }
        }

        void SetPinned(bool pin)
        {
            pinned = pin;
            pinnedByHotkey = false;
            mark.BorderBrush = pin ? (Brush)Ui.Res("Accent") : Ui.Brush("LineStrong");
            mark.ToolTip = pin ? "Unpin the panel" : "Pin the panel open";
            if (pin) SetOpen(true);
            else if (!host.IsMouseOver) { closeTimer.Interval = TimeSpan.FromMilliseconds(150); closeTimer.Start(); }
        }

        public void DebugOpen(bool open) { SetPinned(open); SetOpen(open); }

        public void ToggleFromHotkey()
        {
            if (suppressed) return;
            if (pinned) { SetPinned(false); SetOpen(false); return; }
            SetPinned(true);
            pinnedByHotkey = true;
            Activate();
            Dispatcher.BeginInvoke(new Action(() => search.Focus()), DispatcherPriority.Input);
        }

        /* ---- content ---- */
        void OnState()
        {
            Ui.ApplyAccent(Store.Current.Settings.Accent);
            if (pinned) mark.BorderBrush = (Brush)Ui.Res("Accent");
            Place();
            ApplyMode(false);
            if (IsLoaded && glassMode != GlassKey()) ApplyGlass();
            Render();
        }

        void UpdateClock() { clock.Text = DateTime.Now.ToString("ddd d MMM   h:mm tt"); }

        bool rendering;
        void Render()
        {
            rendering = true;
            try { RenderCore(); } finally { rendering = false; }
            SyncFlyout(); // an open pop-out follows the list: new contents, new place, or gone with its folder
        }

        void RenderCore()
        {
            int keep = kb; // where the keyboard selection was, so a background redraw does not throw it away
            var keepPlace = KbPlace();
            bool hadFocus = RowHasFocus(); // a row had the keyboard: its replacement gets it back
            folderRows.Clear();
            folderEdges.Clear();
            folderNames.Clear();
            openRows.Clear();
            list.Children.Clear();
            rows.Clear();
            kb = -1;
            emptyBox = null;
            tipOpen = false; // a tip whose row is being rebuilt never reports that it closed
            var apps = Store.Current.Apps.Where(a => !a.Hidden).ToList();
            var term = search.Text.Trim();

            if (apps.Count == 0)
            {
                list.Children.Add(openPanel); // open windows show even before any app has been added
                RenderOpen();
                var add = new Button { Style = Ui.Style("Row"), Content = Ui.Labelled(TileGlyph(Glyph.Add), "Add apps"), ToolTip = "Add apps" };
                add.Click += (s, e) => SlateApp.ShowSettings("apps");
                A11y.Name(add, "Add apps");
                list.Children.Add(add);
                var box = new StackPanel { Margin = new Thickness(20, 16, 20, 10) };
                box.Children.Add(new TextBlock { Text = "A clear desktop starts here.", FontFamily = (FontFamily)Ui.Res("Display"), FontSize = 22, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, LineHeight = 25 });
                box.Children.Add(new TextBlock { Text = "Slate can sweep your desktop shortcuts into this panel and file everything else away. Nothing is deleted, and it can all be put back.", Foreground = Ui.Brush("Ink2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 14) });
                var go = new Button { Style = Ui.Style("PillPrimary"), Content = "Tidy my desktop", HorizontalAlignment = HorizontalAlignment.Left };
                go.Click += (s, e) => SlateApp.ShowSettings("tidy");
                box.Children.Add(go);
                box.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed; // words have no place in the slim rail
                emptyBox = box;
                list.Children.Add(box);
                ApplyMirror();
                return;
            }

            if (term.Length > 0)
            {
                var hits = apps.Where(a => a.Name.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0)
                               .OrderBy(a => a.Name.IndexOf(term, StringComparison.CurrentCultureIgnoreCase)).ToList();
                foreach (var a in hits) AddRow(a, list);
                if (hits.Count == 0) list.Children.Add(new TextBlock { Text = "No app matches that.", Foreground = Ui.Brush("Ink3"), Margin = new Thickness(22, 14, 0, 0) });
                else if (keep >= 0) RestoreKb(keepPlace, hadFocus); else SetKb(0, true, false);
                ApplyMirror();
                return;
            }

            blocks.Clear();
            list.Children.Add(openPanel);
            RenderOpen();
            // The "apps" group is the loose items. Every other group is a folder: one icon that opens to show its members.
            foreach (var g in Store.Current.Groups)
            {
                var members = GroupMembers.For(g, apps); // a smart group's members are worked out, not stored
                if (members.Count == 0) continue;
                int firstAt = list.Children.Count;
                if (g.Id == "apps")
                {
                    foreach (var a in members) AddRow(a, list);
                    blocks.Add(new Block { Group = g, First = (FrameworkElement)list.Children[firstAt], Last = (FrameworkElement)list.Children[list.Children.Count - 1] });
                    continue;
                }
                list.Children.Add(FolderRow(g, members));
                blocks.Add(new Block { Group = g, First = (FrameworkElement)list.Children[firstAt], Last = (FrameworkElement)list.Children[firstAt] });
                // A folder's members are not listed here: they pop out beside the panel as a cluster (see the flyout section).
            }
            if (keep >= 0) RestoreKb(keepPlace, hadFocus);
            ApplyMirror();
        }

        // A folder's tile is a little mosaic of the first four things inside it.
        // ...unless the group has an animated icon, which then takes the tile (it plays while the pointer is on the group).
        static Grid FolderTile(List<AppEntry> members, bool open, AnimatedIcon animated = null)
        {
            var mosaic = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(5) };
            foreach (var a in animated != null ? Enumerable.Empty<AppEntry>() : members.Take(4))
            {
                var icon = Shell.LoadIcon(a);
                FrameworkElement cell;
                if (icon != null)
                {
                    var im = new Image { Source = icon, Width = 13, Height = 13 };
                    RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                    cell = im;
                }
                else cell = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(4), Background = Ui.Brush("FillHover") };
                mosaic.Children.Add(cell);
            }
            var g = new Grid { Width = 44, Height = 44 };
            g.Children.Add(new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Child = mosaic,
                Background = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
                BorderBrush = open ? (Brush)Ui.Res("Accent") : Ui.Brush("LineStrong"), BorderThickness = new Thickness(open ? 1.5 : 1),
            });
            if (animated != null)
            {
                // the same icon is carried from the old row into the new one, so a redraw never restarts its loop
                var was = animated.Parent as Panel;
                if (was != null) was.Children.Remove(animated);
                g.Children.Add(animated);
            }
            return g;
        }

        readonly Dictionary<string, AnimatedIcon> groupIcons = new Dictionary<string, AnimatedIcon>();

        // The animated icon for a group, or null when it has none (or this build does not carry its picture).
        AnimatedIcon GroupIcon(Group g)
        {
            var name = GroupIcons.For(g);
            if (name == null || GroupIcons.Sheet(name) == null) { groupIcons.Remove(g.Id); return null; }
            AnimatedIcon icon;
            if (!groupIcons.TryGetValue(g.Id, out icon) || icon.IconName != name) groupIcons[g.Id] = icon = new AnimatedIcon(name, 44);
            return icon;
        }

        UIElement FolderRow(Group g, List<AppEntry> members)
        {
            bool open = flyId == g.Id;
            var grid = new Grid { Width = 280 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var animated = GroupIcon(g);
            var groupTile = FolderTile(members, open, animated);
            // the group's tile shows when something inside it is running (lit when it is the window you were last using)
            var runningInside = members.Where(m => runningByApp.ContainsKey(m.Id)).SelectMany(m => runningByApp[m.Id]).ToList();
            if (runningInside.Count > 0) groupTile.Children.Add(RunningMark(runningInside.Any(w => w.Hwnd == lastOther && !w.Minimized)));
            grid.Children.Add(groupTile);
            var label = new TextBlock { Text = g.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            // the same soft shadow the app rows have, so both kinds of row read alike on glass
            var labelUnder = new TextBlock { Text = g.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = label.Margin, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), RenderTransform = new TranslateTransform(0, 0.8) };
            Grid.SetColumn(labelUnder, 1);
            grid.Children.Add(labelUnder);
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(new TextBlock { Text = members.Count.ToString(), Foreground = Ui.Brush("Ink3"), FontSize = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            var chev = Ui.Icon(Glyph.Chevron, 10, "Ink3");
            chev.RenderTransformOrigin = new Point(0.5, 0.5);
            chev.RenderTransform = new RotateTransform(PopsLeft ? 90 : -90); // points to where its apps pop out
            right.Children.Add(chev);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            var b = new Button { Style = Ui.Style("Row"), Content = grid, ToolTip = g.Name + " (" + members.Count + ")" };
            b.Click += (s, e) => ToggleFlyout(g.Id);
            WireFolder(b, g.Id, (Border)groupTile.Children[0]);
            int count = members.Count;
            folderNames[g.Id] = o => A11y.GroupName(g, count, o) + (runningInside.Count > 0 ? ", something inside is running" : "");
            A11y.Name(b, folderNames[g.Id](open));
            A11y.Help(b, FolderHelp);
            if (animated != null)
            {
                b.MouseEnter += (s, e) => animated.Play();
                b.MouseLeave += (s, e) =>
                {
                    Button current;
                    if (folderRows.TryGetValue(g.Id, out current) && current != b)
                    {
                        // Replaced by a redraw. Usually the pointer has not gone anywhere, but it may have left while
                        // the rows were being rebuilt, and then the new row never hears about it: look once things settle.
                        Dispatcher.BeginInvoke(new Action(() => { Button now; if (!folderRows.TryGetValue(g.Id, out now) || !now.IsMouseOver) animated.Rest(); }), DispatcherPriority.Background);
                        return;
                    }
                    animated.Rest();
                };
            }
            if (g == groupDrag) b.Opacity = 0.55; // the one being carried
            // Press and drag a group up or down to change the order. A press that does not move is still a click.
            b.PreviewMouseLeftButtonDown += (s, e) => { groupPress = g; groupPressAt = e.GetPosition(list); };
            b.PreviewMouseMove += (s, e) =>
            {
                if (groupPress != g || groupDrag != null || e.LeftButton != MouseButtonState.Pressed) return;
                if (Math.Abs(e.GetPosition(list).Y - groupPressAt.Y) < 7) return;
                groupDrag = g;
                CloseFlyout();
                closeTimer.Stop();
                list.CaptureMouse(); // the row itself is rebuilt as groups swap, so the list holds the mouse
                Render();
                list.UpdateLayout();
            };
            // The menu is built as it opens (critique 1): nothing is made for rows nobody right-clicks, and the
            // members a feature sees are the ones in the group now, not at the last redraw.
            var menu = new ContextMenu();
            Action fill = () =>
            {
                menu.Items.Clear();
                menu.Items.Add(Ui.MenuItem(Glyph.Open, flyId == g.Id ? "Close group" : "Open group", () => { if (flyId == g.Id) CloseFlyout(); else OpenFlyout(g.Id, false); }));
                // which icon the group's tile shows: an animated one, or the little mosaic of the apps inside
                var iconMenu = new MenuItem { Header = "Icon", Icon = Ui.Icon(Glyph.Tag, 15, "Ink2") };
                var shown = GroupIcons.For(g);
                Action<string, string, bool> iconChoice = (text, value, ticked) =>
                    iconMenu.Items.Add(Ui.MenuItem(ticked ? Glyph.Check : "", text, () => { g.Icon = value; Store.Commit(); }));
                for (int i = 0; i < GroupIcons.Names.Length; i++) iconChoice(GroupIcons.Labels[i], GroupIcons.Names[i], shown == GroupIcons.Names[i]);
                iconChoice("Apps inside", GroupIcons.None, shown == null);
                menu.Items.Add(iconMenu);
                var now = GroupMembers.For(g, Store.Current.Apps.Where(x => !x.Hidden).ToList());
                foreach (var h in Ext.GroupMenu.ToList()) Ext.Safely("group menu handler", () => h(menu, g, now));
                menu.Items.Add(Ui.MenuItem(Glyph.Sliders, "Rename or edit in Settings", () => SlateApp.ShowSettings("apps")));
            };
            LazyMenu(b, menu, fill);
            rows.Add(b); // reachable with the arrow keys; Enter opens or closes the group
            return b;
        }

        // A row's menu, filled as it opens: by a right-click (ContextMenuOpening) or from the keyboard (OpenMenu), which
        // finds the filler on the menu's Tag. Both get exactly the same entries.
        void LazyMenu(Button b, ContextMenu menu, Action fill)
        {
            b.ContextMenuOpening += (s, e) => fill();
            menu.Tag = fill;
            TrackMenu(menu);
            b.ContextMenu = menu;
        }

        // The menu key or Shift+F10 on the row or tile the keyboard is on: the menu a right-click gives, placed under it.
        void OpenMenu(Button b)
        {
            var m = b == null ? null : b.ContextMenu;
            if (m == null || m.IsOpen) return;
            var fill = m.Tag as Action;
            if (fill != null) fill();
            if (m.Items.Count == 0) return;
            m.PlacementTarget = b;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            RoutedEventHandler reset = null;
            reset = (s, e) => { m.Closed -= reset; m.ClearValue(ContextMenu.PlacementProperty); m.ClearValue(ContextMenu.PlacementTargetProperty); }; // a later right-click opens at the pointer again
            m.Closed += reset;
            m.IsOpen = true;
        }

        void TrackMenu(ContextMenu menu)
        {
            menu.FlowDirection = FlowDirection.LeftToRight; // menus read the normal way round even when the panel is mirrored
            menu.Opened += (s, e) => { menuOpen = true; closeTimer.Stop(); if (lens != null) lens.Hide(); };
            menu.Closed += (s, e) =>
            {
                menuOpen = false; lastRegion = Rect.Empty; UpdateRegion();
                noFlyHoverUntil = DateTime.UtcNow.AddMilliseconds(500);
                // Opened from the shortcut, then a menu (or the calendar) was up when you clicked away: Deactivated skipped the
                // unpin because of the menu, and the panel is not deactivated again. Fold it as if the menu had not been there.
                // Checked once activation has settled, so closing the calendar with Escape (focus back on the panel) keeps it open.
                if (pinnedByHotkey) Dispatcher.BeginInvoke(new Action(() => { if (pinnedByHotkey && !IsActive && !menuOpen && !host.IsMouseOver && !FlyHot) SetPinned(false); }), DispatcherPriority.ContextIdle);
                if (host.IsMouseOver || FlyHot) return;
                if (!pinned) { closeTimer.Interval = TimeSpan.FromMilliseconds(280); closeTimer.Start(); }
                if (flyId != null) { flyLeave.Stop(); flyLeave.Start(); }
            };
        }

        void MoveTo(AppEntry app, Group target)
        {
            if (target == null || GroupMembers.IsSmart(target)) return; // a smart group fills itself; nothing is put in one
            app.GroupId = target.Id;
            if (target.Id != "apps") target.Collapsed = false; // show where it went
            Store.Commit();
        }

        void AddRow(AppEntry app, Panel into)
        {
            var tile = Ui.AppTile(Shell.LoadIcon(app), app.Name);
            var b = new Button { Style = Ui.Style("Row"), Content = Ui.Labelled(tile, app.Name) };
            WireApp(b, app, tile);
            rows.Add(b);
            into.Children.Add(b);
        }

        // What an app's button does, whether it is a row in the panel or a tile in a folder's pop-out:
        // its running marker, its tip, click to launch or switch, and its right-click menu.
        void WireApp(Button b, AppEntry app, Grid tile)
        {
            List<OpenWindow> wins;
            runningByApp.TryGetValue(app.Id, out wins);
            bool running = wins != null && wins.Count > 0;
            if (running) tile.Children.Add(RunningMark(wins.Any(w => w.Hwnd == lastOther && !w.Minimized)));
            b.ToolTip = running && wins.Count > 1 ? app.Name + " (" + wins.Count + " windows)" : app.Name;
            b.Click += (s, e) => { if (running) SwitchTo(wins); else Launch(app, tile); };
            A11y.Name(b, A11y.RowName(app, running ? wins.Count : 0));
            A11y.Help(b, running ? "Enter switches to it. The menu key or Shift+F10 shows more." : "Enter opens it. The menu key or Shift+F10 shows more.");
            // Built as it opens (critique 1), from the windows the app has now rather than at the last redraw.
            var menu = new ContextMenu();
            Action fill = () =>
            {
                menu.Items.Clear();
                List<OpenWindow> now;
                runningByApp.TryGetValue(app.Id, out now);
                if (now != null && now.Count == 0) now = null;
                if (now != null)
                {
                    var those = now;
                    menu.Items.Add(Ui.MenuItem(Glyph.Open, "Switch to it", () => SwitchTo(those)));
                    menu.Items.Add(Ui.MenuItem(Glyph.Add, "Open another window", () => Launch(app, tile)));
                    menu.Items.Add(Ui.MenuItem(Glyph.Close, those.Count > 1 ? "Close its " + those.Count + " windows" : "Close window", () => { foreach (var w in those) OpenWindows.Close(w.Hwnd); windowsKey = ""; runningKey = ""; }, true));
                }
                else menu.Items.Add(Ui.MenuItem(Glyph.Open, "Open", () => Launch(app, tile)));
                foreach (var h in Ext.AppMenu.ToList()) Ext.Safely("app menu handler", () => h(menu, app, now)); // now is null when not running
                foreach (var g in Store.Current.Groups.Where(x => x.Id != app.GroupId && !GroupMembers.IsSmart(x)))
                {
                    var target = g;
                    menu.Items.Add(Ui.MenuItem(Glyph.Tag, target.Id == "apps" ? "Take out of group" : "Move to " + target.Name, () => MoveTo(app, target)));
                }
                var fresh = new MenuItem { Header = "New group with this", Icon = Ui.Icon(Glyph.Add, 15, "Ink2") };
                foreach (var mi in GroupPresets.Items(true, (g, custom) => { MoveTo(app, g); if (custom) SlateApp.ShowSettings("apps"); /* name it there */ }, ordinaryOnly: true)) fresh.Items.Add(mi);
                menu.Items.Add(fresh);
                menu.Items.Add(Ui.MenuItem(Glyph.EyeOff, "Hide from panel", () => { app.Hidden = true; Store.Commit(); ShowToast("Hidden. Bring it back in Settings.", false); }));
                menu.Items.Add(Ui.MenuItem(Glyph.Sliders, "Edit in Settings", () => SlateApp.ShowSettings("apps")));
                menu.Items.Add(Ui.MenuItem(Glyph.Delete, "Remove", () => Organiser.RemoveApp(app), true));
            };
            LazyMenu(b, menu, fill);
        }

        // The same for one open window (a tile in the Open folder's pop-out).
        void WireWindow(Button b, OpenWindow win)
        {
            b.ToolTip = win.Title;
            A11y.Name(b, A11y.WindowName(win.Title, win.Minimized, win.Hwnd == lastOther));
            A11y.Help(b, "Enter brings it to the front, or minimises it when it is already there. The menu key or Shift+F10 shows more.");
            b.Click += (s, e) =>
            {
                // Like a taskbar button: bring it forward, or tuck it away if it is already the one in front.
                if (win.Hwnd == lastOther) { OpenWindows.Minimize(win.Hwnd); lastOther = IntPtr.Zero; }
                else { OpenWindows.Activate(win.Hwnd); lastOther = win.Hwnd; }
                windowsKey = "";
                if (!pinned) { closeTimer.Interval = TimeSpan.FromMilliseconds(350); closeTimer.Start(); }
            };
            var menu = new ContextMenu();
            Action fill = () =>
            {
                menu.Items.Clear();
                menu.Items.Add(Ui.MenuItem(Glyph.Open, "Bring to front", () => { OpenWindows.Activate(win.Hwnd); windowsKey = ""; }));
                menu.Items.Add(Ui.MenuItem(Glyph.Chevron, "Minimise", () => { OpenWindows.Minimize(win.Hwnd); windowsKey = ""; }));
                foreach (var h in Ext.WindowMenu.ToList()) Ext.Safely("window menu handler", () => h(menu, win)); // e.g. move to another display
                menu.Items.Add(Ui.MenuItem(Glyph.Close, "Close window", () => { OpenWindows.Close(win.Hwnd); windowsKey = ""; }, true));
            };
            LazyMenu(b, menu, fill);
        }

        /* ---- folders pop out ----
           A folder (one of your groups, or "Open") does not unfold down the list. Clicking it, or resting the pointer
           on it, pops a second glass panel out beside the sidebar with what is inside as a cluster of large tiles.
           One pop-out at a time. It goes away when you pick something, open another folder, click its folder again,
           press Escape, or move the pointer away from both panels. */
        const string OpenFolder = "*open";          // the pop-out id of the Open folder; any other id is a group's
        const double FlyGap = 2;                    // DIPs between the sidebar and the pop-out
        FlyoutWindow fly;
        string flyId, flyHoverId;                   // which folder is popped out (null: none), and which one the pointer is resting on
        DateTime flyOpenedAt;
        int flySel = -1;                            // the tile the arrow keys are on
        readonly List<Button> flyCells = new List<Button>();
        readonly Dictionary<string, Button> folderRows = new Dictionary<string, Button>();
        readonly Dictionary<string, Border> folderEdges = new Dictionary<string, Border>();
        readonly Dictionary<string, Func<bool, string>> folderNames = new Dictionary<string, Func<bool, string>>(); // a folder row's spoken name, open or closed
        string flyName = "";                        // what the pop-out is called (the group's name, or "Open")
        const string FolderHelp = "Enter or the right arrow opens it, then the arrow keys walk its tiles. Escape closes it.";

        // Keeps a folder row's spoken name in step with its pop-out.
        void NameFolder(string id, bool open)
        {
            Button row; Func<bool, string> name;
            if (id != null && folderRows.TryGetValue(id, out row) && folderNames.TryGetValue(id, out name)) A11y.Name(row, name(open));
        }

        void Announce(string text) { A11y.Announce(announcer, text); }
        readonly DispatcherTimer flyHover = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        readonly DispatcherTimer flyLeave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(520) };
        readonly DispatcherTimer flyDone = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(430) };
        bool flyByHover, flyOnLeft;                 // opened by resting the pointer (so the click that follows keeps it); which side of the sidebar it is on
        string flyFilledId;
        DateTime noFlyHoverUntil;

        bool FlyHot { get { return fly != null && fly.IsVisible && fly.IsMouseOver; } }
        bool PopsLeft { get { return host.HorizontalAlignment == HorizontalAlignment.Right; } } // the sidebar is against the right: pop out to the left

        void WireFolder(Button row, string id, Border tileEdge)
        {
            folderRows[id] = row;
            folderEdges[id] = tileEdge;
            row.MouseEnter += (s, e) => { if (flyHoverId == id) return; flyHoverId = id; flyHover.Stop(); if (flyId != id) flyHover.Start(); };
            row.MouseLeave += (s, e) =>
            {
                Button current;
                if (folderRows.TryGetValue(id, out current) && current != row) return; // this row was replaced by a redraw; the pointer has not gone anywhere
                if (flyHoverId == id) { flyHoverId = null; flyHover.Stop(); }
            };
        }

        /* ---- dropping things on the panel (0.4) ----
           Files, shortcuts and links dragged onto the panel join it: onto a group's row they go into that group,
           anywhere else they become loose items. Links are the Drops unit's business; the stub takes files only. */
        string dropLit; // the group row lit up under a drag

        static bool CanTake(IDataObject data)
        {
            try { return Drops.CanAccept(data) || data.GetDataPresent(DataFormats.FileDrop); } catch { return false; }
        }

        // The group whose row is under the pointer, or "apps".
        string DropTarget(DragEventArgs e)
        {
            foreach (var p in folderRows)
            {
                if (p.Key == OpenFolder || !p.Value.IsVisible) continue;
                var at = e.GetPosition(p.Value);
                if (at.X >= 0 && at.Y >= 0 && at.X < p.Value.ActualWidth && at.Y < p.Value.ActualHeight) return p.Key;
            }
            return "apps";
        }

        void DragOverPanel(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (!CanTake(e.Data)) { e.Effects = DragDropEffects.None; return; }
            e.Effects = DragDropEffects.Copy;
            closeTimer.Stop();
            if (!isOpen) SetOpen(true);
            var id = DropTarget(e);
            var g = Store.Current.Groups.FirstOrDefault(x => x.Id == id);
            if (g != null && GroupMembers.IsSmart(g)) id = "apps"; // nothing can be put in a smart group
            if (id == dropLit) return;
            if (dropLit != null && dropLit != flyId) LightFolder(dropLit, false);
            dropLit = id == "apps" ? null : id;
            if (dropLit != null) LightFolder(dropLit, true);
        }

        void EndDropLight()
        {
            if (dropLit != null && dropLit != flyId) LightFolder(dropLit, false);
            dropLit = null;
        }

        void DropOnPanel(object sender, DragEventArgs e)
        {
            e.Handled = true;
            var id = DropTarget(e);
            EndDropLight();
            DropGroupAt(id, e.Data);
        }

        void DropGroupAt(string groupId, IDataObject data)
        {
            var g = Store.Current.Groups.FirstOrDefault(x => x.Id == groupId);
            if (g == null || GroupMembers.IsSmart(g)) groupId = "apps"; // a smart group fills itself
            int n = 0;
            try
            {
                if (Drops.CanAccept(data)) n = Drops.Accept(data, groupId);
                else
                {
                    var files = data.GetData(DataFormats.FileDrop) as string[];
                    if (files == null || files.Length == 0) return;
                    var items = files.Where(p => System.IO.File.Exists(p) || System.IO.Directory.Exists(p))
                                     .Select(p => Tuple.Create(Shell.IsShortcut(p) ? "lnk" : "file", p, (string)null)).ToList();
                    n = Organiser.AddApps(items, "manual", groupId);
                }
            }
            catch (Exception ex) { Log.Write("drop on panel failed: " + ex.Message); }
            ShowToast(n > 0 ? "Added " + n + (n == 1 ? " item" : " items") : "Already in your panel", false);
        }

        // The accent edge on a folder's own tile says which one is popped out.
        void LightFolder(string id, bool on)
        {
            Border edgeOf;
            if (id == null || !folderEdges.TryGetValue(id, out edgeOf)) return;
            edgeOf.BorderThickness = new Thickness(on ? 1.5 : 1);
            if (id != OpenFolder) edgeOf.BorderBrush = on ? (Brush)Ui.Res("Accent") : Ui.Brush("LineStrong");
        }

        void ToggleFlyout(string id)
        {
            flyHover.Stop();
            // A click on the folder that is already out puts it away, unless it only just opened by itself under the pointer.
            if (flyId == id)
            {
                if (flyByHover) { flyByHover = false; return; }
                if ((DateTime.UtcNow - flyOpenedAt).TotalMilliseconds > 450) CloseFlyout();
                return;
            }
            OpenFlyout(id, false);
        }

        void OpenFlyout(string id, bool fromKeyboard)
        {
            if (suppressed || !IsVisible) return;
            if (!isOpen) SetOpen(true);
            flyDone.Stop(); flyLeave.Stop();
            flyByHover = false;
            if (flyId != id) { LightFolder(flyId, false); NameFolder(flyId, false); flyOpenedAt = DateTime.UtcNow; }
            flyId = id;
            flySel = fromKeyboard ? 0 : -1;
            LightFolder(id, true);
            NameFolder(id, true);
            SyncFlyout();
            // From the keyboard the focus stays on the folder's row (the pop-out never takes it), so say what opened and where the arrows are.
            if (fromKeyboard && flyId == id && flyCells.Count > 0)
                Announce(flyName + " open, " + flyCells.Count + (flyCells.Count == 1 ? " item. " : " items. ") + AutomationProperties.GetName(flyCells[0]) + ", " + A11y.Of(0, flyCells.Count));
        }

        void CloseFlyout()
        {
            flyHover.Stop(); flyLeave.Stop(); flyDone.Stop();
            if (flyId == null) return;
            LightFolder(flyId, false);
            NameFolder(flyId, false);
            flyId = null;
            flyByHover = false;
            flyFilledId = null;
            flySel = -1;
            flyCells.Clear();
            if (fly != null) fly.Dismiss();
        }

        // One tile of the cluster: a large icon with its name underneath, on two lines at most.
        static Button Cell(Grid tile, string label)
        {
            Func<TextBlock> line = () => new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center, LineHeight = 15, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 30 };
            var under = line(); // the soft shadow that keeps text readable on glass
            under.Foreground = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0));
            under.RenderTransform = new TranslateTransform(0, 0.8);
            var both = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            both.Children.Add(under);
            both.Children.Add(line());
            tile.HorizontalAlignment = HorizontalAlignment.Center;
            var sp = new StackPanel { Width = 90 };
            sp.Children.Add(tile);
            sp.Children.Add(both);
            return new Button { Style = Ui.Style("Cell"), Content = sp };
        }

        // The tiles for a folder as things stand right now, or null if that folder is gone or empty.
        List<Button> BuildCells(string id, out string name)
        {
            var cells = new List<Button>();
            name = "Open";
            if (id == OpenFolder)
            {
                if (!Store.Current.Settings.ShowOpenWindows) return null;
                foreach (var w in windows)
                {
                    var tile = Ui.AppTile(OpenWindows.IconFor(w), w.Title, 56, 44);
                    if (w.Minimized) tile.Opacity = 0.55;
                    tile.Children.Add(RunningMark(w.Hwnd == lastOther && !w.Minimized));
                    var b = Cell(tile, w.Title);
                    WireWindow(b, w);
                    foreach (var h in Ext.WindowCell.ToList()) { var hb = b; var hw = w; Ext.Safely("window cell handler", () => h(hb, hw)); } // e.g. live previews
                    cells.Add(b);
                }
            }
            else
            {
                var g = Store.Current.Groups.FirstOrDefault(x => x.Id == id);
                if (g == null || g.Id == "apps") return null;
                name = g.Name;
                foreach (var a in GroupMembers.For(g, Store.Current.Apps.Where(x => !x.Hidden).ToList()))
                {
                    var tile = Ui.AppTile(Shell.LoadIcon(a), a.Name, 56, 44);
                    var b = Cell(tile, a.Name);
                    WireApp(b, a, tile);
                    cells.Add(b);
                }
            }
            // Picking something is the end of the errand: the pop-out goes away a moment later (after the tile's little hop).
            foreach (var c in cells) c.Click += (s, e) => { flyDone.Stop(); flyDone.Start(); };
            return cells.Count == 0 ? null : cells;
        }

        // Bring the pop-out in line with the folder it belongs to: fresh tiles, right place. Closes it when the folder
        // has gone, emptied, or cannot be seen (a search is showing, or the sidebar is shut).
        void SyncFlyout()
        {
            if (flyId == null) return;
            string name = null;
            List<Button> cells = null;
            if (isOpen && !suppressed && IsVisible && search.Text.Trim().Length == 0 && folderRows.ContainsKey(flyId)) cells = BuildCells(flyId, out name);
            if (cells == null) { CloseFlyout(); return; }
            if (fly == null)
            {
                fly = new FlyoutWindow();
                fly.PreviewMouseRightButtonDown += (s, e) => Activate();
                // Dropped on a group's pop-out: it goes into that group (the Open folder's pop-out takes it as a loose item).
                fly.AllowDrop = true;
                fly.DragOver += (s, e) => { e.Effects = CanTake(e.Data) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; closeTimer.Stop(); flyLeave.Stop(); };
                fly.Drop += (s, e) => { e.Handled = true; DropGroupAt(flyId == null || flyId == OpenFolder ? "apps" : flyId, e.Data); };
                fly.MouseEnter += (s, e) => { closeTimer.Stop(); flyLeave.Stop(); };
                fly.MouseLeave += (s, e) =>
                {
                    if (menuOpen) return;
                    if (!pinned) { closeTimer.Interval = TimeSpan.FromMilliseconds(320); closeTimer.Start(); }
                    flyLeave.Stop(); flyLeave.Start();
                };
            }
            LightFolder(flyId, true);
            flyName = flyId == OpenFolder ? "Open windows" : name;
            AutomationProperties.SetName(fly, flyName);
            flyCells.Clear();
            flyCells.AddRange(cells);
            if (flySel >= flyCells.Count) flySel = flyCells.Count - 1;
            if (flySel >= 0) flyCells[flySel].Tag = "kb";
            flySize = fly.Fill(name, cells, flyFilledId == flyId);
            flyFilledId = flyId;
            PositionFlyout();
            if (lens != null && !lens.Exclude(LensSkips())) DropLens("the lens filter list was refused"); // the edge lens must not picture the pop-out
        }
        Size flySize;

        // Beside the sidebar, level with its folder, and always wholly on the screen.
        void PositionFlyout()
        {
            Button row;
            if (flyId == null || fly == null || !folderRows.TryGetValue(flyId, out row)) return;
            try
            {
                if (PresentationSource.FromVisual(row) == null) return;
                list.UpdateLayout();
                double scale = DeviceScale();
                var hostAt = host.PointToScreen(new Point(0, 0));
                var rowAt = row.PointToScreen(new Point(0, 0));
                double hostLeft = hostAt.X / scale, rowTop = rowAt.Y / scale;
                // Where the sidebar's edges will be once it has finished spreading open, not where they are mid-glide.
                double left = PopsLeft ? hostLeft + host.ActualWidth - Open : hostLeft, right = left + Open;
                var wa = Screens.WorkArea;
                double w = flySize.Width, h = flySize.Height;
                // The window carries a clear margin (FlyoutWindow.Edge) around the panel it draws.
                double toRight = right + FlyGap - FlyoutWindow.Edge, toLeft = left - FlyGap + FlyoutWindow.Edge - w;
                bool goLeft = PopsLeft;
                if (!goLeft && toRight + w > wa.Right && toLeft >= wa.Left) goLeft = true;
                if (goLeft && toLeft < wa.Left && toRight + w <= wa.Right) goLeft = false;
                flyOnLeft = goLeft;
                double x = goLeft ? toLeft : toRight;
                x = Math.Max(wa.Left + 4 - FlyoutWindow.Edge, Math.Min(x, wa.Right - 4 + FlyoutWindow.Edge - w));
                double y = rowTop - FlyoutWindow.Edge - 6;
                y = Math.Max(wa.Top + 4 - FlyoutWindow.Edge, Math.Min(y, wa.Bottom - 4 + FlyoutWindow.Edge - h));
                fly.ShowAt(x, y);
            }
            catch (Exception ex) { Log.Write("folder pop-out placement: " + ex.Message); }
        }

        // Arrow keys inside the pop-out. Stepping off its sidebar-facing edge goes back to the list.
        // The tiles cannot take focus (the pop-out never activates), so each step is spoken through the panel's live region.
        void MoveFly(Key key)
        {
            int n = flyCells.Count;
            if (n == 0) return;
            bool leave;
            int i = A11y.GridStep(flySel, n, fly.Columns, key, flyOnLeft, out leave);
            if (leave) { var name = flyName; CloseFlyout(); Announce(name + " closed"); return; }
            foreach (var c in flyCells) c.Tag = null;
            flySel = i;
            flyCells[i].Tag = "kb";
            flyCells[i].BringIntoView();
            Announce(AutomationProperties.GetName(flyCells[i]) + ", " + A11y.Of(i, n));
        }

        // For pictures taken in test mode.
        public FlyoutWindow DebugFlyout(string id)
        {
            OpenFlyout(id, false);
            if (fly != null) fly.DebugSolid();
            return flyId == null ? null : fly;
        }

        void Launch(AppEntry app, FrameworkElement tile)
        {
            try
            {
                var st = new ScaleTransform(1, 1);
                tile.RenderTransformOrigin = new Point(0.5, 0.5);
                tile.RenderTransform = st;
                var hop = new DoubleAnimation(0.78, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 5, EasingMode = EasingMode.EaseOut } };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, hop);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, hop);
                Shell.Launch(app);
                if (pinned) SetPinned(false);
                closeTimer.Interval = TimeSpan.FromMilliseconds(600);
                closeTimer.Start();
                if (search.Text.Length > 0) search.Text = "";
            }
            catch (Exception ex) { ShowToast(ex.Message, true); }
        }

        public void ShowToast(string message, bool error)
        {
            toastText.Text = message;
            toast.BorderBrush = Ui.Brush(error ? "Danger" : "LineStrong");
            toast.Visibility = Visibility.Visible;
            A11y.MakeLive(toastText, error); // an error interrupts the screen reader; a note waits its turn
            A11y.Raise(toastText);
            toastTimer.Stop();
            toastTimer.Interval = TimeSpan.FromSeconds(error ? 5.5 : 2.8);
            toastTimer.Start();
            if (!isOpen)
            {
                SetOpen(true);
                closeTimer.Interval = TimeSpan.FromSeconds(error ? 5.5 : 3);
                closeTimer.Start();
            }
        }

        /* ---- keyboard ---- */
        // Everything the arrow keys can land on, top to bottom: the Open folder and its windows, then your own list.
        readonly List<Button> openRows = new List<Button>();
        List<Button> Nav()
        {
            if (openPanel.Parent == null || openRows.Count == 0) return rows;
            var all = new List<Button>(openRows);
            all.AddRange(rows);
            return all;
        }

        // Where the selection sits, relative to its own section (the Open folder, or your list).
        Tuple<bool, int> KbPlace()
        {
            if (kb < 0) return null;
            int openCount = openPanel.Parent != null ? openRows.Count : 0;
            return kb < openCount ? Tuple.Create(true, kb) : Tuple.Create(false, kb - openCount);
        }

        void RestoreKb(Tuple<bool, int> place, bool focus = false)
        {
            if (place == null) return;
            int openCount = openPanel.Parent != null ? openRows.Count : 0;
            int total = Nav().Count;
            if (total == 0) { kb = -1; return; }
            int target = place.Item1 ? Math.Min(place.Item2, Math.Max(0, openCount - 1)) : openCount + Math.Min(place.Item2, Math.Max(0, rows.Count - 1));
            SetKb(Math.Min(target, total - 1), false, focus); // a background redraw must not scroll the list
        }

        // The keyboard's place: highlighted (Tag "kb"), and with focus also given the real keyboard focus, so a screen reader
        // follows it and the menu key works. Focus moves only in a panel that already has the keyboard (opened with the
        // shortcut, or clicked into), and only when asked: a highlight that follows typing in the search box leaves the
        // focus in the box.
        void SetKb(int i, bool reveal = true, bool focus = false)
        {
            var nav = Nav();
            foreach (var r in nav) r.Tag = null;
            if (nav.Count == 0 || i < 0) { kb = -1; return; }
            kb = (i + nav.Count) % nav.Count;
            nav[kb].Tag = "kb";
            if (reveal) nav[kb].BringIntoView();
            if (focus && IsActive && !nav[kb].IsKeyboardFocused) nav[kb].Focus();
        }

        // True when one of the list's rows has the keyboard (checked before a redraw throws the rows away).
        bool RowHasFocus()
        {
            var b = Keyboard.FocusedElement as Button;
            return b != null && IsActive && isOpen && (rows.Contains(b) || openRows.Contains(b)); // a folded panel gives no row the focus back
        }

        // Tab (or a click) landed on a row: from the keyboard, that row becomes the keyboard's place.
        void OnListFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!A11y.FromKeyboard) return;
            int i = Nav().IndexOf(e.NewFocus as Button);
            if (i >= 0 && i != kb) SetKb(i, true, false);
        }

        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);

        void OnKey(object sender, KeyEventArgs e)
        {
            var nav = Nav();
            var focused = Keyboard.FocusedElement;
            bool inSearch = search.IsKeyboardFocused;
            bool onRow = focused is Button && nav.Contains((Button)focused);
            // The list's keys work from the search box, a row, or nowhere in particular. The status rows and the footer keep
            // their own (the volume slider's arrows, Enter on a footer button).
            bool listKeys = inSearch || onRow || focused == null || focused == this;
            bool menuKey = A11y.IsMenuKey(e.Key, e.SystemKey, Keyboard.Modifiers);

            // While a folder is popped out the arrow keys belong to its tiles; Escape puts it away and returns to the list.
            if (flyId != null && fly != null && fly.IsVisible)
            {
                if (e.Key == Key.Escape) { var name = flyName; CloseFlyout(); Announce(name + " closed"); e.Handled = true; return; }
                if (listKeys)
                {
                    bool arrow = e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.Up || e.Key == Key.Down;
                    // Up and Down keep walking the list until you step into the pop-out with the arrow that points at it.
                    if (arrow && (flySel >= 0 || e.Key == (flyOnLeft ? Key.Left : Key.Right))) { MoveFly(e.Key); e.Handled = true; return; }
                    if ((e.Key == Key.Home || e.Key == Key.End) && flySel >= 0) { MoveFly(e.Key); e.Handled = true; return; }
                    if ((e.Key == Key.Enter || (e.Key == Key.Space && !inSearch)) && flySel >= 0 && flySel < flyCells.Count)
                    {
                        flyCells[flySel].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        e.Handled = true;
                        return;
                    }
                    if (menuKey && flySel >= 0 && flySel < flyCells.Count) { OpenMenu(flyCells[flySel]); e.Handled = true; return; }
                }
            }
            if (menuKey)
            {
                // The menu a right-click gives, for the row the keyboard is on (also while the focus is still in the search box).
                if (listKeys && kb >= 0 && kb < nav.Count) { nav[kb].Focus(); OpenMenu(nav[kb]); e.Handled = true; }
                return;
            }
            if (e.Key == Key.Escape)
            {
                if (search.Text.Length > 0) search.Text = "";
                else
                {
                    bool hadKeyboard = IsActive;
                    SetPinned(false); SetOpen(false); Unroll(false);
                    // Hand the keyboard back to the window you were in, rather than leaving it with a folded panel.
                    if (hadKeyboard && lastOther != IntPtr.Zero && IsWindow(lastOther) && !IsIconic(lastOther)) OpenWindows.Activate(lastOther);
                    else if (hadKeyboard) Keyboard.ClearFocus(); // nowhere to go back to: at least no row in the folded rail keeps the keyboard
                }
                e.Handled = true;
            }
            else if (listKeys && (e.Key == Key.Down || e.Key == Key.Up)) { SetKb(A11y.ListStep(kb, nav.Count, e.Key), true, true); e.Handled = true; }
            else if (onRow && (e.Key == Key.Home || e.Key == Key.End)) { SetKb(A11y.ListStep(kb, nav.Count, e.Key), true, true); e.Handled = true; }
            else if (onRow && e.Key == (PopsLeft ? Key.Left : Key.Right) && folderRows.ContainsValue((Button)focused))
            {
                // The arrow that points at the pop-out opens a folder, like Enter.
                var folderId = folderRows.First(p => p.Value == focused).Key;
                if (flyId != folderId) OpenFlyout(folderId, true);
                e.Handled = true;
            }
            else if (listKeys && (e.Key == Key.Enter || (e.Key == Key.Space && onRow)) && kb >= 0 && kb < nav.Count)
            {
                var target = nav[kb];
                var folderId = folderRows.Where(p => p.Value == target).Select(p => p.Key).FirstOrDefault();
                // Enter on a folder pops it out with the first tile already selected, ready for the arrow keys.
                if (folderId != null) { if (flyId == folderId) { CloseFlyout(); Announce(flyName + " closed"); } else OpenFlyout(folderId, true); }
                else target.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                e.Handled = true;
            }
            else if (onRow && e.Key == Key.Back && search.Text.Length > 0)
            {
                // Back to the search box, taking the last letter with it, as if the typing had never left it.
                search.Focus();
                search.Text = search.Text.Substring(0, search.Text.Length - 1);
                search.CaretIndex = search.Text.Length;
                e.Handled = true;
            }
            else if (isOpen && !search.IsKeyboardFocused && Keyboard.Modifiers == ModifierKeys.None
                     && ((e.Key >= Key.A && e.Key <= Key.Z) || (e.Key >= Key.D0 && e.Key <= Key.D9) || (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9)))
            {
                search.Focus(); // the key press itself then lands in the box
            }
        }
    }
}
