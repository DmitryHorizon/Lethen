using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Lethen.App.Services;

namespace Lethen.App.Views;

/// <summary>Stored IDs resolve only to stock glyphs or the bundled color-emoji catalog.</summary>
public sealed class CollectionGlyph:ContentControl
{
    public static readonly DependencyProperty IconProperty=DependencyProperty.Register(nameof(Icon),typeof(string),typeof(CollectionGlyph),new PropertyMetadata("folder",Changed));
    public string Icon{get=>(string)GetValue(IconProperty);set=>SetValue(IconProperty,value);}
    public CollectionGlyph(){HorizontalContentAlignment=HorizontalAlignment.Center;VerticalContentAlignment=VerticalAlignment.Center;Refresh();}
    private static void Changed(DependencyObject sender,DependencyPropertyChangedEventArgs args)=>((CollectionGlyph)sender).Refresh();
    private void Refresh()
    {
        if(Icon is {} id&&id.StartsWith("emoji:",StringComparison.Ordinal)&&CollectionIconAssets.Image(id) is {} source)
            Content=new Image{Source=source,Stretch=Stretch.Uniform};
        else
        {
            var path=new System.Windows.Shapes.Path{Width=16,Height=16};
            path.SetResourceReference(System.Windows.Shapes.Path.DataProperty,"CollectionIcon_"+CollectionIconAssets.BuiltinId(Icon));
            path.SetBinding(System.Windows.Shapes.Path.FillProperty,new Binding(nameof(Foreground)){Source=this});
            var icon=new Viewbox{Child=path,Stretch=Stretch.Uniform};
            icon.SetBinding(WidthProperty,new Binding(nameof(FontSize)){Source=this});
            icon.SetBinding(HeightProperty,new Binding(nameof(FontSize)){Source=this});
            Content=icon;
        }
    }
}
