using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;

namespace WindowsGSM
{
    public static class NexusUI
    {
        public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
            "Icon", typeof(Geometry), typeof(NexusUI), new FrameworkPropertyMetadata(null));
        public static Geometry GetIcon(DependencyObject target) => (Geometry)target.GetValue(IconProperty);
        public static void SetIcon(DependencyObject target, Geometry value) => target.SetValue(IconProperty, value);

        public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached(
            "IsActive", typeof(bool), typeof(NexusUI), new FrameworkPropertyMetadata(false));
        public static bool GetIsActive(DependencyObject target) => (bool)target.GetValue(IsActiveProperty);
        public static void SetIsActive(DependencyObject target, bool value) => target.SetValue(IsActiveProperty, value);

        public static void StyleFlyoutCloseButtons(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var button = child as Button;
                if (button != null && button.Name == "PART_BackButton")
                {
                    button.Style = (Style)Application.Current.FindResource("Nexus.Quiet");
                    button.Content = null;
                    SetIcon(button, (Geometry)Application.Current.FindResource("Nexus.Icon.Close"));
                    button.Width = 32;
                    button.Height = 32;
                    button.Padding = new Thickness(7);
                    button.Background = Brushes.Transparent;
                    button.Foreground = new SolidColorBrush(Color.FromRgb(190, 201, 222));
                    button.ToolTip = "Fechar painel";
                    System.Windows.Automation.AutomationProperties.SetName(button, "Fechar painel");
                }
                StyleFlyoutCloseButtons(child);
            }
        }
    }
}
