using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PCDynamicIsland.Views;

/// <summary>The look of the island's own windows (league lab, ask your PC, the doctor, the dashboard): black stone, warm gold, white
/// text, round buttons; the title bar dark too.</summary>
public static class DarkUi
{
    public static readonly Color Gold = Color.FromRgb(0xF2, 0xCE, 0x6B);
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Text = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static SolidColorBrush Brush(uint argb)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        b.Freeze();
        return b;
    }

    public static readonly SolidColorBrush Back = Brush(0xFF0E0E12), Card = Brush(0xFF17171D), Line = Brush(0x22FFFFFF), Ink = Brush(0xFFFFFFFF),
        Soft = Brush(0xB3FFFFFF), Faint = Brush(0x73FFFFFF), GoldInk = Brush(0xFFF2CE6B), Good = Brush(0xFF6EE7B7), Bad = Brush(0xFFFF6B7A);

    public static TextBlock T(string s, double size = 12.5, Brush? ink = null, FontWeight? weight = null, bool display = false) => new()
    {
        Text = s, FontSize = size, Foreground = ink ?? Ink, FontWeight = weight ?? FontWeights.Normal, FontFamily = display ? Display : Text,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A round button: filled gold for the main one, a quiet glass capsule otherwise.</summary>
    public static Button Button(string label, Action click, bool primary = false, double minWidth = 56)
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        template.VisualTree = border;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.82, "Bd"));
        template.Triggers.Add(hover);
        var b = new Button
        {
            Content = label, Template = template, Height = 28, MinWidth = minWidth, Padding = new Thickness(12, 0, 12, 0), Cursor = Cursors.Hand,
            Background = primary ? GoldInk : Brush(0x1FFFFFFF), Foreground = primary ? Brush(0xFF14110A) : Ink, FontFamily = Text, FontSize = 12, FontWeight = FontWeights.SemiBold,
        };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Marks the chosen button of a group (gold), the others quiet.</summary>
    public static void Choose(Button b, bool chosen)
    {
        b.Background = chosen ? GoldInk : Brush(0x1FFFFFFF);
        b.Foreground = chosen ? Brush(0xFF14110A) : Ink;
    }

    public static Rectangle Hairline(Thickness margin) => new() { Height = 1, Fill = Line, Margin = margin };

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>The window's frame in dark with round corners.</summary>
    public static void Dress(Window w)
    {
        w.Background = Back;
        w.Foreground = Ink;
        w.FontFamily = Text;
        w.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(w, TextFormattingMode.Ideal);
        w.SourceInitialized += (_, _) =>
        {
            try
            {
                var h = new WindowInteropHelper(w).Handle;
                int dark = 1; DwmSetWindowAttribute(h, 20, ref dark, 4);
                int corner = 2; DwmSetWindowAttribute(h, 33, ref corner, 4);
            }
            catch { }
        };
    }
}
