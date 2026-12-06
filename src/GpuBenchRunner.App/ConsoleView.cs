using System.Runtime.InteropServices;
using GpuBenchRunner.Core.Jobs;

namespace GpuBenchRunner.App;

/// <summary>Read-only, colour-coded console: one timestamped line per event, newest at the bottom.</summary>
internal sealed class ConsoleView : RichTextBox
{
    private const int MaxLines = 5000;

    public ConsoleView()
    {
        ReadOnly = true;
        BackColor = Color.FromArgb(18, 18, 18);
        ForeColor = Color.Gainsboro;
        Font = new Font("Consolas", 9.5f);
        BorderStyle = BorderStyle.None;
        // Long lines wrap so every message is readable without horizontal scrolling (RichTextBox's horizontal
        // scroll bar does not track unwrapped text reliably).
        WordWrap = true;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        DetectUrls = false;
        HideSelection = false;
    }

    public void Write(ConsoleLevel level, string source, string message) =>
        Write(new ConsoleEvent(DateTime.Now, level, source, message));

    /// <summary>Raised for every line written (the job log copies them while a job runs).</summary>
    public event Action<ConsoleEvent>? LineWritten;

    public void Write(ConsoleEvent e)
    {
        LineWritten?.Invoke(e);
        if (Lines.Length > MaxLines)
        {
            Select(0, GetFirstCharIndexFromLine(Lines.Length - MaxLines));
            ReadOnly = false;
            SelectedText = string.Empty;
            ReadOnly = true;
        }

        SelectionStart = TextLength;
        SelectionLength = 0;
        SelectionColor = Color.Gray;
        AppendText($"[{e.Time:HH:mm:ss}] ");
        SelectionColor = Color.SteelBlue;
        AppendText($"{e.Source,-8} ");
        SelectionColor = e.Level switch
        {
            ConsoleLevel.Success => Color.LightGreen,
            ConsoleLevel.Warning => Color.Gold,
            ConsoleLevel.Error => Color.FromArgb(255, 95, 95),
            _ => Color.Gainsboro,
        };
        AppendText(e.Message + Environment.NewLine);
        SelectionColor = ForeColor;
        ScrollToBottom();
    }

    /// <summary>
    /// Scrolls to the newest line. Not <c>ScrollToCaret</c>: it goes through the rich edit's text object model, which
    /// throws E_PENDING (0x8000000A) when a line is written while focus moves into the console (e.g. a Leave handler).
    /// </summary>
    private void ScrollToBottom()
    {
        if (IsHandleCreated)
            SendMessage(Handle, WM_VSCROLL, SB_BOTTOM, IntPtr.Zero);
    }

    private const int WM_VSCROLL = 0x0115;
    private static readonly IntPtr SB_BOTTOM = 7;

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
