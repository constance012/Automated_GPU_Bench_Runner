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

    public void Write(ConsoleEvent e)
    {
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
        ScrollToCaret();
    }
}
