// The look of every right-click menu of our own, in the colours of the chosen theme.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace NeatWindows
{
    static class Menus
    {
        // Call after the theme changes.
        public static void Apply()
        {
            if (Application.Current == null) return;
            string xaml = Xaml
                .Replace("{back}", Hex(Theme.Solid)).Replace("{line}", Hex(Theme.Line))
                .Replace("{text}", Hex(Theme.Text)).Replace("{faint}", Hex(Theme.Faint))
                .Replace("{hover}", Hex(Theme.Hover)).Replace("{accent}", Theme.Look.accent);
            var styles = (ResourceDictionary)XamlReader.Parse(xaml);
            var all = Application.Current.Resources;
            all[typeof(ContextMenu)] = styles["menu"];
            all[typeof(MenuItem)] = styles["item"];
            all[MenuItem.SeparatorStyleKey] = styles["line"];
        }

        static string Hex(Brush b) { return ((SolidColorBrush)b).Color.ToString(); }

        // A symbol from Windows' icon font, for the picture column of an entry.
        public static TextBlock Symbol(string glyph)
        {
            return new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15 };
        }

        const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='line' TargetType='Separator'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'>
      <Border Height='1' Margin='10,4' Background='{line}'/>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='item' TargetType='MenuItem'>
    <Setter Property='Foreground' Value='{text}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
      <Grid>
        <Border x:Name='row' CornerRadius='6' Background='Transparent' Padding='8,6,14,6'>
          <Grid>
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width='28'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/><ColumnDefinition Width='Auto'/>
            </Grid.ColumnDefinitions>
            <ContentPresenter ContentSource='Icon' HorizontalAlignment='Left' VerticalAlignment='Center'
                              TextBlock.Foreground='{faint}'/>
            <TextBlock x:Name='tick' Text='&#xE73E;' FontFamily='Segoe MDL2 Assets' FontSize='13' Foreground='{accent}'
                       VerticalAlignment='Center' Visibility='Collapsed'/>
            <ContentPresenter Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
            <TextBlock Grid.Column='2' Text='{TemplateBinding InputGestureText}' Foreground='{faint}' Margin='24,0,0,0'
                       VerticalAlignment='Center'/>
            <TextBlock x:Name='arrow' Grid.Column='3' Text='&#xE76C;' FontFamily='Segoe MDL2 Assets' FontSize='10'
                       Foreground='{faint}' Margin='8,0,-6,0' VerticalAlignment='Center' Visibility='Collapsed'/>
          </Grid>
        </Border>
        <Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='3' VerticalOffset='-6' Focusable='False'
               AllowsTransparency='True' PopupAnimation='Fade'
               IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}'>
          <Border Margin='0,0,12,12' Background='{back}' BorderBrush='{line}' BorderThickness='1' CornerRadius='10' Padding='5'
                  MinWidth='180' SnapsToDevicePixels='True'>
            <Border.Effect><DropShadowEffect BlurRadius='14' ShadowDepth='3' Direction='290' Opacity='0.35'/></Border.Effect>
            <ScrollViewer VerticalScrollBarVisibility='Auto'>
              <ItemsPresenter Grid.IsSharedSizeScope='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
            </ScrollViewer>
          </Border>
        </Popup>
      </Grid>
      <ControlTemplate.Triggers>
        <Trigger Property='Role' Value='SubmenuHeader'><Setter TargetName='arrow' Property='Visibility' Value='Visible'/></Trigger>
        <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='row' Property='Background' Value='{hover}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='tick' Property='Visibility' Value='Visible'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter TargetName='row' Property='Opacity' Value='0.4'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='menu' TargetType='ContextMenu'>
    <Setter Property='HasDropShadow' Value='True'/>
    <Setter Property='Foreground' Value='{text}'/>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
      <Border Margin='0,0,12,12' Background='{back}' BorderBrush='{line}' BorderThickness='1' CornerRadius='10' Padding='5'
              MinWidth='210' SnapsToDevicePixels='True'>
        <Border.Effect><DropShadowEffect BlurRadius='14' ShadowDepth='3' Direction='290' Opacity='0.35'/></Border.Effect>
        <ScrollViewer VerticalScrollBarVisibility='Auto'>
          <ItemsPresenter Grid.IsSharedSizeScope='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
        </ScrollViewer>
      </Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
