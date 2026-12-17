using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
namespace Lethen.App.Views;
internal static class ViewInteraction
{
    public static bool IsWithinButton(DependencyObject source)
    {
        for(DependencyObject? current=source;current is not null;)
        {
            if(current is System.Windows.Controls.Primitives.ButtonBase)return true;
            if(current is Visual or Visual3D)current=VisualTreeHelper.GetParent(current);
            else if(current is FrameworkContentElement content)current=content.Parent;
            else current=LogicalTreeHelper.GetParent(current);
        }
        return false;
    }
}

