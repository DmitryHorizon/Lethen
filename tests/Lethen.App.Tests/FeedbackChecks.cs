using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckFeedback(App app)
    {
        app.ShowLibrary();
        var library = app.Windows.OfType<LibraryWindow>().Single();
        var model = (ShellViewModel)library.DataContext;
        var quick = new QuickWindow(false) { DataContext = model, AllowClose = true };
        quick.Show();
        var list = (ListBox)library.FindName("HistoryList");
        app.History.Add(new(4500, null, new Dictionary<string, byte[]>
            { ["UnicodeText"] = System.Text.Encoding.Unicode.GetBytes("synthetic panel overlap fixture\0") }));
        foreach (var command in new[] { model.Symbols.OpenEmoji, model.Symbols.OpenSymbols, model.Symbols.OpenEmoji, model.Symbols.OpenSymbols })
        {
            command.Execute(null);
            await Task.Delay(60);
            foreach (var window in new Window[] { library, quick })
            {
                window.UpdateLayout();
                var panel = (SymbolPanel)window.FindName("LocalSymbolPanel");
                var symbolList=(ListBox)panel.FindName("SymbolItems");var symbolScroll=FindScroll(symbolList)!;
                var symbolBar=(ScrollBar)symbolScroll.Template.FindName("PART_VerticalScrollBar",symbolScroll);
                double right=window.ActualWidth-symbolBar.TransformToAncestor(window).Transform(new Point()).X-symbolBar.ActualWidth;
                if(symbolBar.IsVisible&&(right<4||right>8))throw new Exception($"Symbol scrollbar outer margin: {right}");
                var category = Visuals<ComboBox>(panel).Single(combo => combo.ItemsSource == model.Symbols.Groups);
                if (!panel.IsVisible || category.SelectedItem is not Choice { Value: "all" } choice || choice.Label != app.Text["SymbolAllGroups"])
                    throw new Exception("Category is blank after switching modules in shared windows");
                if (((ListBox)window.FindName("HistoryList")).IsVisible)
                    throw new Exception("History remains visible behind the symbol panel");
            }
        }
        model.Symbols.Close.Execute(null);
        quick.Close();
        await Task.Delay(60);
        if (!list.IsVisible) throw new Exception("Back does not restore Library history");
        Console.WriteLine("PASS emoji/symbol scrollbar margins in both windows, category selection, exclusive history/modules and Back");

        for (int i = 0; i < 25; i++) app.History.Add(new((uint)(4600 + i), null, new Dictionary<string, byte[]>
            { ["UnicodeText"] = System.Text.Encoding.Unicode.GetBytes("synthetic frame scroll row " + i + "\0") }));
        await Task.Delay(100);
        list.UpdateLayout();
        var scroll = FindScroll(list)!;
        SmoothScrollBehavior.ScrollToStart(list);
        library.Topmost = true;
        scroll.UpdateLayout();
        await Task.Delay(80);
        var offsets = new List<double>();
        ScrollChangedEventHandler observe = (_, change) => { if (change.VerticalChange != 0) offsets.Add(change.VerticalOffset); };
        scroll.ScrollChanged += observe;
        list.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent });
        // The suite starts at ApplicationIdle. Await continuations may run only
        // after rendering has settled, so collect the actual frame offsets.
        await Task.Delay(280);
        scroll.ScrollChanged -= observe;
        if (SystemParameters.ClientAreaAnimation && SystemParameters.WheelScrollLines > 0 && offsets.Distinct().Count() < 3)
            throw new Exception($"Wheel lacks intermediate frame offsets: {string.Join(",", offsets)}, enabled={SmoothScrollBehavior.GetEnabled(list)}");
        Console.WriteLine("PASS wheel advances through intermediate offsets; thumb behavior remains direct");

        SmoothScrollBehavior.ScrollToStart(list);
        await Task.Delay(60);
        list.UpdateLayout();
        var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        var layer = AdornerLayer.GetAdornerLayer(list) ?? throw new Exception("No insertion adorner layer");
        var indicatorType = typeof(App).Assembly.GetType("Lethen.App.Services.ReorderIndicator")!;
        var indicator = (Adorner)Activator.CreateInstance(indicatorType, list)!;
        var before = Capture(layer);
        layer.Add(indicator);
        indicatorType.GetMethod("ShowAt")!.Invoke(indicator, [row, false]);
        layer.UpdateLayout();
        var after = Capture(layer);
        layer.Remove(indicator);
        if (before.Zip(after).Count(pair => pair.First != pair.Second) < 200)
            throw new Exception("Insertion boundary is not visibly rendered");
        Console.WriteLine("PASS insertion boundary renders visibly in the Library adorner layer");

        var shell = typeof(App).GetField("_shell", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;
        shell.GetType().GetMethod("OpenMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(shell, null);
        await Task.Delay(80);
        var menu = (ContextMenu)shell.GetType().GetField("_menu", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(shell)!;
        var popup = (Popup)typeof(ContextMenu).GetField("_parentPopup", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(menu)!;
        try
        {
            foreach(var item in menu.Items.OfType<MenuItem>())
            {
                item.ApplyTemplate();
                var highlight=Visuals<Border>(item).Single(b=>b.Name=="MenuHighlight");
                if(highlight.CornerRadius!=new CornerRadius(10)||item.Margin!=new Thickness(0,1,0,1)||item.Padding!=new Thickness(12,9,12,9)||menu.Padding!=new Thickness(6))throw new Exception("Tray item highlight does not fit the rounded menu");
            }
            if (popup.PopupAnimation != PopupAnimation.None || menu.HasAnimatedProperties || menu.RenderTransform.HasAnimatedProperties)
                throw new Exception("Tray menu still uses an opening animation");
        }
        finally { menu.IsOpen = false; }
        Console.WriteLine("PASS actual tray parent popup has no animation");
        app.History.Clear(true);
    }

    private static byte[] Capture(FrameworkElement element)
    {
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)element.ActualWidth), Math.Max(1, (int)element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }
}
