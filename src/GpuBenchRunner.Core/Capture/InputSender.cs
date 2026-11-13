using System.Drawing;
using System.Runtime.InteropServices;

namespace GpuBenchRunner.Core.Capture;

/// <summary>
/// Real mouse and keyboard input (SendInput) aimed at a window, for tools that have no command line (OCCT) or only
/// react to keys in their own window (Heaven's F9). The window is brought to the front first, because SendInput goes
/// to whatever has focus. Positions are relative to the window's visible frame, in physical pixels.
/// </summary>
public static class InputSender
{
    private const int InputMouse = 0;
    private const int InputKeyboard = 1;
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint MouseHWheel = 0x01000;
    private const uint MouseWheel = 0x0800;
    private const uint KeyUp = 0x0002;
    private const int WheelDelta = 120;

    public const ushort VkF9 = 0x78;

    /// <summary>Left-clicks at (<paramref name="x"/>, <paramref name="y"/>) inside the window's visible frame.</summary>
    public static void Click(IntPtr hWnd, int x, int y)
    {
        var point = ToScreen(hWnd, x, y);
        WindowCapture.BringToFront(hWnd);
        SetCursorPos(point.X, point.Y);
        Thread.Sleep(50);
        Send(Mouse(MouseLeftDown), Mouse(MouseLeftUp));
    }

    /// <summary>Presses and releases a key while the window has focus.</summary>
    public static void PressKey(IntPtr hWnd, ushort virtualKey)
    {
        WindowCapture.BringToFront(hWnd);
        Thread.Sleep(100);
        Send(Key(virtualKey, 0), Key(virtualKey, KeyUp));
    }

    /// <summary>
    /// Scrolls at a point inside the window: <paramref name="notches"/> wheel clicks, positive = right/down.
    /// <paramref name="horizontal"/> sends a tilt-wheel scroll (used for OCCT's hardware bar).
    /// </summary>
    public static void Scroll(IntPtr hWnd, int x, int y, int notches, bool horizontal)
    {
        var point = ToScreen(hWnd, x, y);
        WindowCapture.BringToFront(hWnd);
        SetCursorPos(point.X, point.Y);
        Thread.Sleep(50);
        for (var i = 0; i < Math.Abs(notches); i++)
        {
            // Vertical wheel: positive data scrolls up, so flip it to make positive mean down.
            var delta = horizontal ? Math.Sign(notches) * WheelDelta : -Math.Sign(notches) * WheelDelta;
            Send(Mouse(horizontal ? MouseHWheel : MouseWheel, delta));
            Thread.Sleep(30);
        }
    }

    /// <summary>Moves the mouse to a position inside the window without clicking (e.g. away from a tooltip).</summary>
    public static void MoveTo(IntPtr hWnd, int x, int y)
    {
        var point = ToScreen(hWnd, x, y);
        SetCursorPos(point.X, point.Y);
    }

    /// <summary>The screen point for a position inside the window's visible frame.</summary>
    public static Point ToScreen(IntPtr hWnd, int x, int y)
    {
        var bounds = WindowCapture.GetVisibleBounds(hWnd);
        return new Point(bounds.Left + x, bounds.Top + y);
    }

    private static void Send(params INPUT[] inputs)
    {
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            throw new InvalidOperationException($"SendInput failed (error {Marshal.GetLastWin32Error()}). Is the window owned by a process with higher rights?");
    }

    private static INPUT Mouse(uint flags, int data = 0) => new()
    {
        type = InputMouse,
        U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data } },
    };

    private static INPUT Key(ushort vk, uint flags) => new()
    {
        type = InputKeyboard,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } },
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public int mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);
}
