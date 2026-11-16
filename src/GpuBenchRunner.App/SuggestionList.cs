using GpuBenchRunner.Core.Inventory;

namespace GpuBenchRunner.App;

/// <summary>
/// A browser-style drop-down under a card field: as the operator types, it lists the items whose text contains what
/// was typed anywhere, ignoring case (<see cref="CardSuggestions.Match{T}"/>), each with optional grey details beside
/// it (the Card ID's model and Overall Condition). Picking one (click, or arrow keys and Enter) only fills the box;
/// a Card ID loads with Load or a second Enter, so a wrong pick loads nothing. WinForms' own autocomplete only matches
/// the start of the text, hence this list, laid over the form.
/// </summary>
internal sealed class SuggestionList<T>
{
    private const int MaxVisibleRows = 10;
    private const string Separator = "  ·  ";

    private readonly Control _box;
    private readonly Form _host;
    private readonly ListBox _list;
    private readonly Func<T, string> _text;
    private readonly Func<T, IEnumerable<string>> _details;
    private IReadOnlyList<T> _items = [];
    private bool _quiet;

    /// <param name="box">A TextBox, or a ComboBox (its own autocomplete must be off).</param>
    /// <param name="text">The text matched and put in the box.</param>
    /// <param name="details">Shown greyed beside the text; blank ones are left out.</param>
    public SuggestionList(Control box, Form host, Func<T, string> text, Func<T, IEnumerable<string>>? details = null)
    {
        _box = box;
        _host = host;
        _text = text;
        _details = details ?? (_ => []);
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
            if (!_quiet && _box.ContainsFocus)
                ShowMatches();
        };
        _box.Leave += (_, _) => HideUnlessFocused();
        _box.EnabledChanged += (_, _) => Hide();
        if (_box is ComboBox combo)
            combo.DropDown += (_, _) => Hide(); // its own full list replaces ours
        _host.Deactivate += (_, _) => Hide();
        _host.LocationChanged += (_, _) => Hide();
        _host.Resize += (_, _) => Hide();

        _host.Controls.Add(_list);
    }

    /// <summary>The items to suggest from (the sheet's cards, or the values typed before).</summary>
    public IReadOnlyList<T> Items
    {
        get => _items;
        set
        {
            _items = value;
            if (_list.Visible)
                ShowMatches();
        }
    }

    public bool IsShown => _list.Visible;

    /// <summary>
    /// Handles the box's keys while the list is shown: Up and Down move through it, Enter picks the highlighted item
    /// (only filling the box), Escape closes it. True when the key was used and must not do anything else (Enter must
    /// not load the card).
    /// </summary>
    public bool HandleKey(KeyEventArgs e)
    {
        if (!_list.Visible)
        {
            if (e.KeyCode == Keys.Down && !e.Alt && _box.Text.Trim().Length > 0)
            {
                ShowMatches();
                if (!_list.Visible)
                    return false; // nothing matches: a ComboBox keeps its own Down
                e.Handled = true;
                e.SuppressKeyPress = true;
                return true;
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

    /// <summary>Sets the box's text without opening the list (the form filling in a loaded card's values).</summary>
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
        var matches = CardSuggestions.Match(_items, _text, _box.Text);
        if (matches.Count == 0 || !_box.Enabled || _box is ComboBox { DroppedDown: true })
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
        foreach (var item in matches)
            _list.Items.Add(item!);
        _list.EndUpdate();

        // Under the box, as wide as the widest entry (at least the box's width), kept inside the form.
        var origin = _host.PointToClient(_box.Parent!.PointToScreen(new Point(_box.Left, _box.Bottom)));
        var widest = matches.Max(item => TextRenderer.MeasureText(Describe(item), _list.Font).Width);
        var width = Math.Min(Math.Max(_box.Width, widest + 16 + SystemInformation.VerticalScrollBarWidth), _host.ClientSize.Width - origin.X - 4);
        var rows = Math.Min(MaxVisibleRows, matches.Count);
        _list.SetBounds(origin.X, origin.Y + 1, Math.Max(_box.Width, width), rows * _list.ItemHeight + 2);
        _list.Visible = true;
        _list.BringToFront();
    }

    private void Pick(int index)
    {
        if (_list.Items[index] is not T item)
            return;
        Hide();
        SetTextQuietly(_text(item));
        _box.Focus();
        switch (_box)
        {
            case TextBoxBase textBox:
                textBox.SelectionStart = textBox.TextLength;
                break;
            case ComboBox combo:
                combo.SelectionStart = combo.Text.Length;
                break;
        }
    }

    /// <summary>Focus moving between the box and the list keeps it open; anywhere else closes it.</summary>
    private void HideUnlessFocused() =>
        _host.BeginInvoke(() =>
        {
            if (!_box.ContainsFocus && !_list.Focused)
                Hide();
        });

    private string Details(T item) => string.Concat(_details(item).Where(s => s.Length > 0).Select(s => Separator + s));

    private string Describe(T item) => _text(item) + Details(item);

    /// <summary>The text in the normal colour, then the details greyed.</summary>
    private void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _list.Items[e.Index] is not T item)
            return;

        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? SystemColors.Highlight : SystemColors.Window))
            e.Graphics.FillRectangle(back, e.Bounds);

        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var bounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height);
        var text = _text(item);
        TextRenderer.DrawText(e.Graphics, text, _list.Font, bounds, selected ? SystemColors.HighlightText : SystemColors.WindowText, flags);

        var rest = Details(item);
        if (rest.Length == 0)
            return;
        var textWidth = TextRenderer.MeasureText(e.Graphics, text, _list.Font, bounds.Size, flags).Width;
        var restBounds = bounds with { X = bounds.X + textWidth, Width = Math.Max(0, bounds.Width - textWidth) };
        TextRenderer.DrawText(e.Graphics, rest, _list.Font, restBounds, selected ? SystemColors.HighlightText : SystemColors.GrayText,
            flags | TextFormatFlags.EndEllipsis);
    }
}
