using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Lethen.App;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckPassiveQuick(App app)
    {
        var library = app.Windows.OfType<LibraryWindow>().Single();
        library.Activate();
        var root = new WindowInteropHelper(library).Handle;
        // A disposable native Edit fixture models the field that would otherwise
        // lose its selection when the picker opens. It contains no user data.
        nint edit = CreateWindowEx(0, "EDIT", "synthetic filename.txt", 0x50000000,
            10, 38, 180, 24, root, 0, 0, 0);
        if (edit == 0) throw new Exception("Cannot create synthetic Edit fixture");
        try
        {
            SetFocus(edit);
            NativeMessage(edit, 0x00B1, 3, 8); // EM_SETSEL
            app.ShowQuick();
            await Task.Delay(120);
            var quick = app.Windows.OfType<QuickWindow>().Single();
            if (!quick.IsVisible || quick.IsActive || GetFocus() != edit)
                throw new Exception("Quick stole the original field's native focus");
            long selection = NativeMessage(edit, 0x00B0, 0, 0).ToInt64();
            if ((selection & 0xffff) != 3 || ((selection >> 16) & 0xffff) != 8)
                throw new Exception("Quick changed the original Edit selection");
            var handle = new WindowInteropHelper(quick).Handle;
            if ((GetWindowLongPtr(handle, -20).ToInt64() & 0x08000000) == 0)
                throw new Exception("Quick lacks WS_EX_NOACTIVATE");

            app.History.Add(new Lethen.Core.ClipboardSnapshot(700, null, new Dictionary<string, byte[]>
                { ["UnicodeText"] = System.Text.Encoding.Unicode.GetBytes("synthetic passive row\0") }));
            await Task.Delay(80);
            quick.UpdateLayout();
            var list = (ListBox)quick.FindName("HistoryList");
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            var label = Visuals<TextBlock>(row).First();
            label.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                Environment.TickCount, System.Windows.Input.MouseButton.Left)
                { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseDownEvent, Source = label });
            var action = Visuals<Button>(row).First();
            action.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                Environment.TickCount, System.Windows.Input.MouseButton.Left)
                { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseDownEvent, Source = action });
            if (GetFocus() != edit || quick.IsActive || action.Focusable)
                throw new Exception("Passive row/action click can steal keyboard focus");
            app.History.Clear(true);

            // Track uses a metric resource to enforce its minimum. Thumb.MinHeight
            // alone renders a larger visual into a clipped native arrangement.
            foreach (var style in new[] { "HistoryScrollBar", "native" })
            {
                var bar = new ScrollBar { Orientation = Orientation.Vertical, Height = 240,
                    Maximum = 1_000_000, ViewportSize = 200 };
                if (style != "native") bar.Style = (Style)app.FindResource(style);
                var host = new Window { Content = bar, Width = 100, Height = 300, ShowActivated = false };
                host.Show();
                host.UpdateLayout();
                var thumb = Visuals<Thumb>(bar).FirstOrDefault(t => t.IsVisible);
                if (thumb is null || thumb.ActualHeight < 39 || thumb.RenderSize.Height < 39)
                    throw new Exception($"{style} scrollbar has a clipped/tiny thumb");
                host.Close();
            }
            quick.Hide();
            Console.WriteLine("PASS passive Quick preserves native Edit focus/selection; long-list thumbs >=40 in custom/native styles");
        }
        finally { DestroyWindow(edit); }
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string text, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameters);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern nint SetFocus(nint window);
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint NativeMessage(nint window, uint message, nint wParam, nint lParam);
}
