using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Lethen.Windows;

public static class SystemColorPicker
{
    private const uint InitializeRgb = 0x00000001;
    private const uint ShowPaletteExpanded = 0x00000002;

    public static Color? Choose(Window owner, Color initial)
    {
        owner.VerifyAccess();
        const int customColorCount = 16;
        nint customColors = Marshal.AllocHGlobal(customColorCount * sizeof(int));
        try
        {
            for (int i = 0; i < customColorCount; i++)
                Marshal.WriteInt32(customColors, i * sizeof(int), 0x00ffffff);
            var dialog = new ColorDialog
            {
                Size = Marshal.SizeOf<ColorDialog>(),
                Owner = new WindowInteropHelper(owner).Handle,
                Result = (uint)(initial.R | (initial.G << 8) | (initial.B << 16)),
                CustomColors = customColors,
                Flags = InitializeRgb | ShowPaletteExpanded
            };
            if (!ChooseColor(ref dialog)) return null;
            return Color.FromRgb((byte)dialog.Result, (byte)(dialog.Result >> 8), (byte)(dialog.Result >> 16));
        }
        finally { Marshal.FreeHGlobal(customColors); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ColorDialog
    {
        public int Size;
        public nint Owner, Instance;
        public uint Result;
        public nint CustomColors;
        public uint Flags;
        public nint UserData, Hook, Template;
    }

    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChooseColor(ref ColorDialog dialog);
}
