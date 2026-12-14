using System.Windows;

namespace Sonus;

/// Theme brushes from code: a reference by name, like DynamicResource in XAML, so the element follows a theme change
/// (Ui/ThemeManager replaces the brushes; a brush taken with FindResource would keep the old colour).
public static class ThemeRefs
{
    public static T Themed<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }
}
