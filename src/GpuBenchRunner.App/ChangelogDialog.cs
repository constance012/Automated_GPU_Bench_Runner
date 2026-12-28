using System.Text.RegularExpressions;
using GpuBenchRunner.Core.Updates;

namespace GpuBenchRunner.App;

/// <summary>A new version's changelog from its GitHub release, and whether to install it (<see cref="DialogResult.Yes"/>).</summary>
internal sealed partial class ChangelogDialog : Form
{
    public ChangelogDialog(UpdateOffer offer, BuildVersion current)
    {
        Text = $"Update the runner to {offer.Release.Name}";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(720, 520);
        MinimumSize = new Size(480, 320);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        Padding = new Padding(12);

        var notes = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BackColor = SystemColors.Window,
            BorderStyle = BorderStyle.FixedSingle,
            DetectUrls = false,
            TabStop = false,
        };
        ShowNotes(notes, offer.Release.Notes);

        var question = new Label
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            Padding = new Padding(0, 10, 0, 6),
            Text = $"Install {offer.Name} in place of {current}?{Environment.NewLine}" +
                   $"It downloads {offer.Release.ZipSize / 1_000_000.0:0} MB, then the runner closes and opens again. Your settings stay, and Roll back returns to this version.",
        };
        var yes = new Button { Text = "Download and install", AutoSize = true, DialogResult = DialogResult.Yes };
        var no = new Button { Text = "Not now", AutoSize = true, DialogResult = DialogResult.No };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([no, yes]);
        // Docked from the last added inwards: the notes take what the question and the buttons leave.
        Controls.AddRange([notes, question, buttons]);
        AcceptButton = yes;
        CancelButton = no;
        Layout += (_, _) => question.MaximumSize = new Size(ClientSize.Width - Padding.Horizontal, 0);
        Shown += (_, _) =>
        {
            notes.Select(0, 0);
            no.Focus();
        };
    }

    /// <summary>The release's Markdown as plain text: bold headings, bullets, and no ** or ` marks.</summary>
    private static void ShowNotes(RichTextBox box, string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            box.Text = "This release has no changelog.";
            return;
        }

        using var bold = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        using var plain = new Font("Segoe UI", 9.5f);
        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var heading = line.StartsWith('#');
            var text = heading ? line.TrimStart('#').Trim() : BulletPattern().Replace(line, "$1•  ");
            text = LinkPattern().Replace(text, "$1").Replace("**", string.Empty).Replace("`", string.Empty);
            box.SelectionStart = box.TextLength;
            box.SelectionFont = heading ? bold : plain;
            box.AppendText(text + "\n");
        }
    }

    [GeneratedRegex(@"^(\s*)[-*]\s+")]
    private static partial Regex BulletPattern();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex LinkPattern();
}
