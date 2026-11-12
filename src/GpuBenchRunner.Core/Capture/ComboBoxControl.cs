using System.Text;

namespace GpuBenchRunner.Core.Capture;

/// <summary>Reads and changes a native Win32 combo box in another process (e.g. GPU-Z's card selector).</summary>
public sealed class ComboBoxControl(IntPtr handle)
{
    public IntPtr Handle { get; } = handle;

    /// <summary>All combo boxes inside <paramref name="window"/>, in creation order.</summary>
    public static IReadOnlyList<ComboBoxControl> FindAll(IntPtr window)
    {
        var result = new List<ComboBoxControl>();
        NativeMethods.EnumChildWindows(window, (child, _) =>
        {
            var className = new StringBuilder(64);
            NativeMethods.GetClassName(child, className, className.Capacity);
            if (className.ToString().Equals("ComboBox", StringComparison.OrdinalIgnoreCase))
                result.Add(new ComboBoxControl(child));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public IReadOnlyList<string> Items
    {
        get
        {
            var count = (int)NativeMethods.SendMessage(Handle, NativeMethods.CB_GETCOUNT, IntPtr.Zero, IntPtr.Zero);
            var items = new List<string>(Math.Max(count, 0));
            for (var i = 0; i < count; i++)
            {
                var length = (int)NativeMethods.SendMessage(Handle, NativeMethods.CB_GETLBTEXTLEN, i, IntPtr.Zero);
                var text = new StringBuilder(Math.Max(length, 0) + 1);
                NativeMethods.SendMessageText(Handle, NativeMethods.CB_GETLBTEXT, i, text);
                items.Add(text.ToString());
            }

            return items;
        }
    }

    public int SelectedIndex => (int)NativeMethods.SendMessage(Handle, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Selects <paramref name="index"/> and notifies the owner as if the user had picked it.</summary>
    public void Select(int index)
    {
        NativeMethods.SendMessage(Handle, NativeMethods.CB_SETCURSEL, index, IntPtr.Zero);
        var id = NativeMethods.GetDlgCtrlID(Handle);
        var wParam = (IntPtr)((NativeMethods.CBN_SELCHANGE << 16) | (id & 0xFFFF));
        NativeMethods.SendMessage(NativeMethods.GetParent(Handle), NativeMethods.WM_COMMAND, wParam, Handle);
    }
}
