using GpuBenchRunner.Core.Inventory;

namespace GpuBenchRunner.App;

/// <summary>
/// A browser-style drop-down under the Card ID box: as the operator types, it lists the Card IDs that contain the
/// text anywhere (ignoring case), each with its model and Overall Condition. Picking one (click, or arrow keys and
/// Enter) only fills the box; the card loads with Load or a second Enter, so a wrong pick loads nothing. WinForms'
/// own autocomplete only matches the start of the text, hence this list, laid over the form.
/// </summary>
internal sealed class CardSuggestionList
{
    private const int MaxVisibleRows = 10;
    private const string Separator = "  ·  ";

    private readonly TextBox _box;
    private readonly Form _host;
    private readonly ListBox _list;
    private IReadOnlyList<CardSummary> _cards = [];
    private bool _quiet;

    public CardSuggestionList(TextBox box, Form host)
    {
        _box = box;
        _host = host;
        _list = new ListBox
        {
            Visible = false,
            TabStop = false,
            IntegralHeight = false,
            DrawMode = DrawMode.OwnerDrawFixed,
            BorderStyle = BorderStyle.FixedSingle,
        };
        _list.DrawItem += DrawItem;
        _list.MouseMove += (_, e) =>
        {
            var index = _list.IndexFromPoint(e.Location);
            if (index >= 0 && index != _list.SelectedIndex)
                _list.SelectedIndex = index;
        };
        _list.MouseClick += (_, e) =>
        {
            var index = _list.IndexFromPoint(e.Location);
            if (index >= 0)
                Pick(index);
        };
        _list.Leave += (_, _) => HideUnlessFocused();

        _box.TextChanged += (_, _) =>
        {
            if (!_quiet && _box.Focused)
                ShowMatches();
        };
        _box.Leave += (_, _) => HideUnlessFocused();
        _box.EnabledChanged += (_, _) => Hide();
        _host.Deactivate += (_, _) => Hide();
        _host.LocationChanged += (_, _) => Hide();
        _host.Resize += (_, _) => Hide();

        _host.Controls.Add(_list);
    }

    /// <summary>The cards to suggest from (the sheet's list, or the one saved from it).</summary>
    public IReadOnlyList<CardSummary> Cards
    {
        get => _cards;
        set
        {
            _cards = value;
            if (_list.Visible)
                ShowMatches();
        }
    }

    public bool IsShown => _list.Visible;

    /// <summary>
    /// Handles the box's keys while the list is shown: Up and Down move through it, Enter picks the highlighted card
    /// (only filling the box), Escape closes it. True when the key was used and must not do anything else (Enter must
    /// not load the card).
    /// </summary>
    public bool HandleKey(KeyEventArgs e)
    {
        if (!_list.Visible)
        {
            if (e.KeyCode == Keys.Down && _box.Text.Trim().Length > 0)
            {
                ShowMatches();
                e.Handled = true;
                return _list.Visible;
            }

            return false;
        }

        switch (e.KeyCode)
        {
            case Keys.Down:
                _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 1);
                break;
            case Keys.Up:
                _list.SelectedIndex = Math.Max(-1, _list.SelectedIndex - 1);
                break;
            case Keys.Escape:
                Hide();
                break;
            case Keys.Enter when _list.SelectedIndex >= 0:
                Pick(_list.SelectedIndex);
                break;
            default:
                return false;
        }

        e.Handled = true;
        e.SuppressKeyPress = true;
        return true;
    }

    /// <summary>Sets the box's text without opening the list (the form filling in a loaded card's ID).</summary>
    public void SetTextQuietly(string text)
    {
        _quiet = true;
        try
        {
            _box.Text = text;
        }
        finally
        {
            _quiet = false;
        }
    }

    public void Hide() => _list.Visible = false;

    private void ShowMatches()
    {
        var matches = CardSuggestions.Match(_cards, _box.Text);
        if (matches.Count == 0 || !_box.Enabled)
        {
            Hide();
            return;
        }

        // The box's font, as scaled for the display it is on now.
        if (!_list.Font.Equals(_box.Font))
            _list.Font = _box.Font;
        var itemHeight = TextRenderer.MeasureText("Ag", _list.Font).Height + 6;
        if (_list.ItemHeight != itemHeight)
            _list.ItemHeight = itemHeight;

        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var card in matches)
            _list.Items.Add(card);
        _list.EndUpdate();

        // Under the box, as wide as the widest entry (at least the box's width), kept inside the form.
        var origin = _host.PointToClient(_box.Parent!.PointToScreen(new Point(_box.Left, _box.Bottom)));
        var widest = matches.Max(c => TextRenderer.MeasureText(Describe(c), _list.Font).Width);
        var width = Math.Min(Math.Max(_box.Width, widest + 16 + SystemInformation.VerticalScrollBarWidth), _host.ClientSize.Width - origin.X - 4);
        var rows = Math.Min(MaxVisibleRows, matches.Count);
        _list.SetBounds(origin.X, origin.Y + 1, Math.Max(_box.Width, width), rows * _list.ItemHeight + 2);
        _list.Visible = true;
        _list.BringToFront();
    }

    private void Pick(int index)
    {
        if (_list.Items[index] is not CardSummary card)
            return;
        Hide();
        SetTextQuietly(card.CardId);
        _box.Focus();
        _box.SelectionStart = _box.TextLength;
    }

    /// <summary>Focus moving between the box and the list keeps it open; anywhere else closes it.</summary>
    private void HideUnlessFocused() =>
        _host.BeginInvoke(() =>
        {
            if (!_box.Focused && !_list.Focused)
                Hide();
        });

    private static string Describe(CardSummary card) =>
        string.Join(Separator, new[] { card.CardId, card.Model, card.Condition }.Where(s => s.Length > 0));

    /// <summary>The Card ID in the normal colour, then the model and condition greyed.</summary>
    private void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _list.Items[e.Index] is not CardSummary card)
            return;

        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? SystemColors.Highlight : SystemColors.Window))
            e.Graphics.FillRectangle(back, e.Bounds);

        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var bounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, card.CardId, _list.Font, bounds, selected ? SystemColors.HighlightText : SystemColors.WindowText, flags);

        var rest = Describe(card)[card.CardId.Length..];
        if (rest.Length == 0)
            return;
        var idWidth = TextRenderer.MeasureText(e.Graphics, card.CardId, _list.Font, bounds.Size, flags).Width;
        var restBounds = bounds with { X = bounds.X + idWidth, Width = Math.Max(0, bounds.Width - idWidth) };
        TextRenderer.DrawText(e.Graphics, rest, _list.Font, restBounds, selected ? SystemColors.HighlightText : SystemColors.GrayText,
            flags | TextFormatFlags.EndEllipsis);
    }
}
