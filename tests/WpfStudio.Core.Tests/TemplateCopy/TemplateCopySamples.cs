namespace WpfStudio.Core.Tests.TemplateCopy;

/// <summary>
/// What XamlWriter writes for Aero2's Button template, Button style and ComboBox template, shortened by hand: the namespaces it
/// declares (the core library as System.Private.CoreLib, the theme chrome as Microsoft.Windows.Themes), template bindings,
/// dynamic resources as elements and markup extensions, and prefixes inside values.
/// </summary>
internal static class TemplateCopySamples
{
    public const string ButtonTemplate = """
        <ControlTemplate TargetType="ButtonBase" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:s="clr-namespace:System;assembly=System.Private.CoreLib" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Border BorderThickness="{TemplateBinding Border.BorderThickness}" BorderBrush="{TemplateBinding Border.BorderBrush}" Background="{TemplateBinding Panel.Background}" Name="border" SnapsToDevicePixels="True">
            <ContentPresenter RecognizesAccessKey="True" Content="{TemplateBinding ContentControl.Content}" Name="contentPresenter" Margin="{TemplateBinding Control.Padding}" Focusable="False" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="Button.IsDefaulted">
              <Setter Property="Border.BorderBrush" TargetName="border">
                <Setter.Value>
                  <DynamicResource ResourceKey="{x:Static SystemColors.HighlightBrushKey}" />
                </Setter.Value>
              </Setter>
              <Trigger.Value>
                <s:Boolean>True</s:Boolean>
              </Trigger.Value>
            </Trigger>
            <Trigger Property="UIElement.IsMouseOver">
              <Setter Property="Panel.Background" TargetName="border">
                <Setter.Value>
                  <SolidColorBrush>#FFBEE6FD</SolidColorBrush>
                </Setter.Value>
              </Setter>
              <Trigger.Value>
                <s:Boolean>True</s:Boolean>
              </Trigger.Value>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    public const string ButtonStyle = """
        <Style TargetType="Button" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style.Resources>
            <ResourceDictionary />
          </Style.Resources>
          <Setter Property="Panel.Background">
            <Setter.Value>
              <SolidColorBrush>#FFDDDDDD</SolidColorBrush>
            </Setter.Value>
          </Setter>
          <Setter Property="TextElement.Foreground">
            <Setter.Value>
              <DynamicResource ResourceKey="{x:Static SystemColors.ControlTextBrushKey}" />
            </Setter.Value>
          </Setter>
          <Setter Property="Control.Template">
            <Setter.Value>
              <ControlTemplate TargetType="ButtonBase">
                <Border Background="{TemplateBinding Panel.Background}" Name="border" />
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Style>
        """;

    public const string ComboBoxTemplate = """
        <ControlTemplate TargetType="ComboBox" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:mwt="clr-namespace:Microsoft.Windows.Themes;assembly=PresentationFramework.Aero2" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Grid Name="templateRoot" SnapsToDevicePixels="True">
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width="*" />
              <ColumnDefinition Width="{DynamicResource {x:Static SystemParameters.VerticalScrollBarWidthKey}}" MinWidth="{DynamicResource {x:Static SystemParameters.VerticalScrollBarWidthKey}}" />
            </Grid.ColumnDefinitions>
            <Popup IsOpen="{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource Mode=TemplatedParent}}" Name="PART_Popup" Margin="1,1,1,1" Grid.ColumnSpan="2">
              <mwt:SystemDropShadowChrome Color="#00FFFFFF" Name="shadow" MinWidth="{Binding Path=ActualWidth, ElementName=templateRoot}">
                <Border Name="dropDownBorder" />
              </mwt:SystemDropShadowChrome>
            </Popup>
            <ToggleButton Name="toggleButton" Grid.ColumnSpan="2" />
            <ContentPresenter Content="{TemplateBinding ComboBox.SelectionBoxItem}" Name="contentPresenter" IsHitTestVisible="False" />
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="Popup.HasDropShadow" SourceName="PART_Popup" Value="True">
              <Setter Property="mwt:SystemDropShadowChrome.Color" TargetName="shadow" Value="#71000000" />
            </Trigger>
            <Trigger Property="ItemsControl.HasItems" Value="False">
              <Setter Property="FrameworkElement.Height" TargetName="dropDownBorder" Value="95" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    /// <summary>A template small enough to compare whole.</summary>
    public const string Small = """
        <ControlTemplate TargetType="ButtonBase" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Border Background="{TemplateBinding Panel.Background}" Name="border">
            <ContentPresenter />
          </Border>
        </ControlTemplate>
        """;
}
