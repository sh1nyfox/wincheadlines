using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace TrayHeadlines;

internal sealed class HeadlinesPopupForm : Form
{
    private const int MarginFromEdge = 12;
    private const int ContentHorizontalInset = 16;
    private const int ScrollBarWidth = 8;

    private static readonly Color BackgroundColor = Color.FromArgb(0x1E, 0x1E, 0x1E);
    private static readonly Color HeaderBackgroundColor = Color.FromArgb(0xCE, 0x0F, 0x5F);
    private static readonly Color HeaderButtonHoverColor = Color.FromArgb(0xB5, 0x0D, 0x53);
    private static readonly Color HeaderButtonDownColor = Color.FromArgb(0x9C, 0x0B, 0x47);
    private static readonly Color HeaderTextColor = Color.FromArgb(0xFF, 0xFF, 0xFF);
    private static readonly Color HoverColor = Color.FromArgb(0x2B, 0x2B, 0x2E);
    private static readonly Color BorderColor = Color.FromArgb(0x3A, 0x3A, 0x3E);
    private static readonly Color ScrollThumbColor = Color.FromArgb(0x4A, 0x4A, 0x4E);
    private static readonly Color ScrollThumbHoverColor = Color.FromArgb(0x68, 0x68, 0x6E);
    private static readonly Color ScrollThumbDragColor = Color.FromArgb(0x82, 0x82, 0x88);
    private static readonly Color PrimaryTextColor = Color.FromArgb(0xF3, 0xF3, 0xF3);
    private static readonly Color SecondaryTextColor = Color.FromArgb(0xA6, 0xA6, 0xA6);
    private static readonly Color ErrorTextColor = Color.FromArgb(0xEB, 0x91, 0x91);

    private readonly Panel _scrollViewport;
    private readonly FlowLayoutPanel _itemsPanel;
    private readonly SlimScrollBar _scrollBar;
    private readonly Button _refreshButton;
    private readonly Label _lastUpdatedLabel;
    private readonly Label _errorBanner;
    private readonly Font _baseFont;
    private readonly Font _headerTitleFont;
    private readonly Font _headerMetaFont;
    private readonly Font _itemTitleFont;
    private readonly Font _itemMetaFont;

    private IReadOnlyList<FeedItem> _currentItems = [];
    private DateTimeOffset? _lastUpdatedAt;
    private int _scrollOffset;

    public event EventHandler? DeactivatedByFocusLoss;
    public event EventHandler? RefreshRequested;

    public HeadlinesPopupForm()
    {
        _baseFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        _headerTitleFont = new Font("Segoe UI Semibold", 10.5f, FontStyle.Regular);
        _headerMetaFont = new Font("Segoe UI", 8f, FontStyle.Regular);
        _itemTitleFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        _itemMetaFont = new Font("Segoe UI", 8f, FontStyle.Regular);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(360, 440);
        BackColor = BackgroundColor;
        ForeColor = PrimaryTextColor;
        Font = _baseFont;
        DoubleBuffered = true;
        Padding = new Padding(1);

        int contentWidth = ClientSize.Width - (ContentHorizontalInset * 2);

        var headerPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = HeaderBackgroundColor,
            Margin = Padding.Empty,
            Padding = new Padding(15, 13, 15, 10)
        };
        headerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        headerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        headerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        headerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var feedNameLabel = new Label
        {
            Text = "Windows Central",
            Font = _headerTitleFont,
            ForeColor = HeaderTextColor,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty
        };

        _refreshButton = new Button
        {
            Text = "Refresh",
            Font = _headerMetaFont,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(8, 0, 0, 0),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FlatStyle = FlatStyle.Flat,
            BackColor = HeaderBackgroundColor,
            ForeColor = HeaderTextColor,
            Cursor = Cursors.Hand,
            TabStop = false
        };
        _refreshButton.FlatAppearance.BorderColor = HeaderTextColor;
        _refreshButton.FlatAppearance.BorderSize = 1;
        _refreshButton.FlatAppearance.MouseOverBackColor = HeaderButtonHoverColor;
        _refreshButton.FlatAppearance.MouseDownBackColor = HeaderButtonDownColor;
        _refreshButton.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);

        _lastUpdatedLabel = new Label
        {
            Text = "Last updated: --",
            Font = _headerMetaFont,
            ForeColor = PrimaryTextColor,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 2, 0, 0)
        };

        headerPanel.Controls.Add(feedNameLabel, 0, 0);
        headerPanel.Controls.Add(_refreshButton, 1, 0);
        headerPanel.SetRowSpan(_refreshButton, 2);
        headerPanel.Controls.Add(_lastUpdatedLabel, 0, 1);

        var divider = new Panel
        {
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = BorderColor
        };

        var bodyPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = BackgroundColor,
            Padding = new Padding(15, 0, 6, 13)
        };

        _errorBanner = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            MaximumSize = new Size(contentWidth, 0),
            Font = _headerMetaFont,
            ForeColor = ErrorTextColor,
            Padding = new Padding(0, 6, 9, 2),
            Visible = false
        };

        _scrollViewport = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = BackgroundColor,
            Margin = Padding.Empty
        };

        _itemsPanel = new FlowLayoutPanel
        {
            Location = Point.Empty,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            AutoScroll = false,
            BackColor = BackgroundColor,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 0)
        };

        _scrollBar = new SlimScrollBar(ScrollThumbColor, ScrollThumbHoverColor, ScrollThumbDragColor)
        {
            Dock = DockStyle.Right,
            Width = ScrollBarWidth,
            BackColor = BackgroundColor
        };
        _scrollBar.ValueChanged += (_, _) => SetScrollOffset(_scrollBar.Value);

        _scrollViewport.Controls.Add(_itemsPanel);
        _scrollViewport.SizeChanged += (_, _) => UpdateScrollBar();
        _itemsPanel.SizeChanged += (_, _) => UpdateScrollBar();

        bodyPanel.Controls.Add(_scrollViewport);
        bodyPanel.Controls.Add(_scrollBar);
        bodyPanel.Controls.Add(_errorBanner);

        Controls.Add(bodyPanel);
        Controls.Add(divider);
        Controls.Add(headerPanel);

        ShowStatusMessage("Loading headlines...", SecondaryTextColor);

        // Ensure the Win32 handle is created on the UI thread before any background refresh completes.
        _ = Handle;
    }

    public void SetLoading(bool isLoading)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => SetLoading(isLoading));
            return;
        }

        _refreshButton.Enabled = !isLoading;

        if (isLoading)
        {
            _errorBanner.Visible = false;

            if (_currentItems.Count == 0)
            {
                _lastUpdatedLabel.Text = "Loading...";
                ShowStatusMessage("Loading headlines...", SecondaryTextColor);
            }
            else
            {
                _lastUpdatedLabel.Text = "Refreshing...";
            }
        }
        else
        {
            UpdateLastUpdatedLabel();
        }
    }

    public void UpdateHeadlines(IReadOnlyList<FeedItem> items, DateTimeOffset fetchedAt)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateHeadlines(items, fetchedAt));
            return;
        }

        _refreshButton.Enabled = true;

        if (items.Count == 0)
        {
            if (_currentItems.Count == 0)
            {
                _errorBanner.Visible = false;
                _lastUpdatedLabel.Text = "Last updated: unavailable";
                ShowStatusMessage(
                    "Couldn't load headlines right now. Check your connection and click Refresh.",
                    ErrorTextColor);
            }
            else
            {
                _errorBanner.Text = "Couldn't refresh feed right now. Showing previous headlines.";
                _errorBanner.Visible = true;
                UpdateLastUpdatedLabel();
            }

            return;
        }

        _currentItems = items;
        _lastUpdatedAt = fetchedAt;
        _errorBanner.Visible = false;
        UpdateLastUpdatedLabel();
        RenderItems(items);
    }

    private void UpdateLastUpdatedLabel()
    {
        _lastUpdatedLabel.Text = _lastUpdatedAt.HasValue
            ? $"Last updated: {_lastUpdatedAt.Value.ToLocalTime():h:mm tt}"
            : "Last updated: --";
    }

    private void RenderItems(IReadOnlyList<FeedItem> items)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        _itemsPanel.SuspendLayout();
        try
        {
            ClearItems();

            int availableWidth = _scrollViewport.ClientSize.Width > 0
                ? _scrollViewport.ClientSize.Width
                : ClientSize.Width - (ContentHorizontalInset * 2) - ScrollBarWidth;
            int itemWidth = Math.Max(100, availableWidth - 6);
            foreach (FeedItem item in items)
            {
                _itemsPanel.Controls.Add(CreateItemControl(item, itemWidth, now));
            }
        }
        finally
        {
            _itemsPanel.ResumeLayout(true);
        }

        SetScrollOffset(0);
        UpdateScrollBar();
    }

    private void ShowStatusMessage(string message, Color textColor)
    {
        _itemsPanel.SuspendLayout();
        try
        {
            ClearItems();

            int maxWidth = ClientSize.Width - (ContentHorizontalInset * 2) - 4;
            var statusLabel = new Label
            {
                Text = message,
                ForeColor = textColor,
                AutoSize = true,
                MaximumSize = new Size(maxWidth, 0),
                Margin = new Padding(0, 6, 0, 0)
            };

            _itemsPanel.Controls.Add(statusLabel);
        }
        finally
        {
            _itemsPanel.ResumeLayout(true);
        }

        SetScrollOffset(0);
        UpdateScrollBar();
    }

    private void UpdateScrollBar()
    {
        int viewportHeight = _scrollViewport.ClientSize.Height;
        int contentHeight = _itemsPanel.Height;
        int maxScroll = Math.Max(0, contentHeight - viewportHeight);

        if (_scrollOffset > maxScroll)
        {
            _scrollOffset = maxScroll;
            _itemsPanel.Top = -_scrollOffset;
        }

        _scrollBar.UpdateMetrics(viewportHeight, contentHeight, _scrollOffset);
    }

    private void SetScrollOffset(int offset)
    {
        int maxScroll = Math.Max(0, _itemsPanel.Height - _scrollViewport.ClientSize.Height);
        int clamped = Math.Clamp(offset, 0, maxScroll);
        if (_scrollOffset == clamped && _itemsPanel.Top == -clamped)
        {
            return;
        }

        _scrollOffset = clamped;
        _itemsPanel.Top = -_scrollOffset;
        _scrollBar.UpdateMetrics(_scrollViewport.ClientSize.Height, _itemsPanel.Height, _scrollOffset);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);

        if (_itemsPanel.Height <= _scrollViewport.ClientSize.Height)
        {
            return;
        }

        int scrollLines = SystemInformation.MouseWheelScrollLines > 0
            ? SystemInformation.MouseWheelScrollLines
            : 3;
        int deltaPixels = (int)Math.Round(-e.Delta / 120.0 * scrollLines * 16);
        SetScrollOffset(_scrollOffset + deltaPixels);
    }

    private Panel CreateItemControl(FeedItem item, int width, DateTimeOffset now)
    {
        const int horizontalPadding = 10;
        const int verticalPadding = 8;
        int textMaxWidth = width - (horizontalPadding * 2);

        var itemPanel = new Panel
        {
            MinimumSize = new Size(width, 0),
            MaximumSize = new Size(width, 0),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = BackgroundColor,
            Padding = new Padding(horizontalPadding, verticalPadding, horizontalPadding, verticalPadding),
            Margin = new Padding(0, 0, 0, 4),
            Cursor = string.IsNullOrEmpty(item.Url) ? Cursors.Default : Cursors.Hand
        };

        var titleLabel = new Label
        {
            Text = item.Title,
            Font = _itemTitleFont,
            ForeColor = PrimaryTextColor,
            BackColor = Color.Transparent,
            UseMnemonic = false,
            AutoSize = true,
            MaximumSize = new Size(textMaxWidth, 0),
            Location = new Point(horizontalPadding, verticalPadding),
            Cursor = itemPanel.Cursor
        };

        itemPanel.Controls.Add(titleLabel);

        Label? metaLabel = null;
        if (item.PublishedDate.HasValue)
        {
            int titleHeight = titleLabel.GetPreferredSize(new Size(textMaxWidth, 0)).Height;
            metaLabel = new Label
            {
                Text = FormatRelativeTime(item.PublishedDate.Value, now),
                Font = _itemMetaFont,
                ForeColor = SecondaryTextColor,
                BackColor = Color.Transparent,
                AutoSize = true,
                MaximumSize = new Size(textMaxWidth, 0),
                Location = new Point(horizontalPadding, verticalPadding + titleHeight + 3),
                Cursor = itemPanel.Cursor
            };
            itemPanel.Controls.Add(metaLabel);
        }

        void OnMouseEnter(object? s, EventArgs e) => itemPanel.BackColor = HoverColor;
        void OnMouseLeave(object? s, EventArgs e)
        {
            if (!itemPanel.ClientRectangle.Contains(itemPanel.PointToClient(Cursor.Position)))
            {
                itemPanel.BackColor = BackgroundColor;
            }
        }
        void OnClick(object? s, EventArgs e) => OpenUrl(item.Url);

        itemPanel.MouseEnter += OnMouseEnter;
        itemPanel.MouseLeave += OnMouseLeave;
        itemPanel.Click += OnClick;

        titleLabel.MouseEnter += OnMouseEnter;
        titleLabel.MouseLeave += OnMouseLeave;
        titleLabel.Click += OnClick;

        if (metaLabel is not null)
        {
            metaLabel.MouseEnter += OnMouseEnter;
            metaLabel.MouseLeave += OnMouseLeave;
            metaLabel.Click += OnClick;
        }

        return itemPanel;
    }

    private static string FormatRelativeTime(DateTimeOffset publishedDate, DateTimeOffset nowUtc)
    {
        TimeSpan elapsed = nowUtc - publishedDate.ToUniversalTime();
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            return $"{(int)elapsed.TotalMinutes}m ago";
        }

        if (elapsed < TimeSpan.FromDays(1))
        {
            return $"{(int)elapsed.TotalHours}h ago";
        }

        if (elapsed < TimeSpan.FromDays(30))
        {
            return $"{(int)elapsed.TotalDays}d ago";
        }

        return publishedDate.ToLocalTime().ToString("MMM d");
    }

    private void ClearItems()
    {
        while (_itemsPanel.Controls.Count > 0)
        {
            Control control = _itemsPanel.Controls[0];
            _itemsPanel.Controls.RemoveAt(0);
            control.Dispose();
        }
    }

    private void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            Hide();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[HeadlinesPopupForm] Failed to open URL '{url}': {ex.Message}");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _baseFont.Dispose();
            _headerTitleFont.Dispose();
            _headerMetaFont.Dispose();
            _itemTitleFont.Dispose();
            _itemMetaFont.Dispose();
        }

        base.Dispose(disposing);
    }

    public void ShowAtBottomRight()
    {
        if (_currentItems.Count > 0)
        {
            RenderItems(_currentItems);
        }

        Rectangle workingArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        int x = workingArea.Right - Width - MarginFromEdge;
        int y = workingArea.Bottom - Height - MarginFromEdge;
        Location = new Point(x, y);

        Show();
        Activate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (Visible)
        {
            Hide();
            DeactivatedByFocusLoss?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var borderPen = new Pen(BorderColor, 1);
        e.Graphics.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
    }

    private sealed class SlimScrollBar : Control
    {
        private const int TrackTopPadding = 8;
        private const int TrackBottomPadding = 2;
        private const int ThumbWidth = 6;
        private const int MinThumbHeight = 28;

        private readonly Color _thumbColor;
        private readonly Color _thumbHoverColor;
        private readonly Color _thumbDragColor;
        private int _viewportHeight;
        private int _contentHeight;
        private int _value;
        private bool _isHovered;
        private bool _isDragging;
        private int _dragStartY;
        private int _dragStartValue;

        public int Value => _value;

        public event EventHandler? ValueChanged;

        public SlimScrollBar(Color thumbColor, Color thumbHoverColor, Color thumbDragColor)
        {
            _thumbColor = thumbColor;
            _thumbHoverColor = thumbHoverColor;
            _thumbDragColor = thumbDragColor;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);
            TabStop = false;
        }

        private int MaxValue => Math.Max(0, _contentHeight - _viewportHeight);
        private bool CanScroll => _contentHeight > _viewportHeight && _viewportHeight > 0;

        public void UpdateMetrics(int viewportHeight, int contentHeight, int value)
        {
            int newViewport = Math.Max(0, viewportHeight);
            int newContent = Math.Max(0, contentHeight);
            int max = Math.Max(0, newContent - newViewport);
            int newValue = Math.Clamp(value, 0, max);

            if (_viewportHeight == newViewport && _contentHeight == newContent && _value == newValue)
            {
                return;
            }

            _viewportHeight = newViewport;
            _contentHeight = newContent;
            _value = newValue;
            Cursor = CanScroll ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        private Rectangle GetThumbRectangle()
        {
            if (!CanScroll)
            {
                return Rectangle.Empty;
            }

            int trackHeight = Height - TrackTopPadding - TrackBottomPadding;
            if (trackHeight <= 0)
            {
                return Rectangle.Empty;
            }

            int thumbHeight = Math.Clamp(
                (int)Math.Round((double)_viewportHeight / _contentHeight * trackHeight),
                Math.Min(MinThumbHeight, trackHeight),
                trackHeight);

            int scrollableTrack = trackHeight - thumbHeight;
            int thumbTop = TrackTopPadding + (scrollableTrack > 0
                ? (int)Math.Round((double)_value / MaxValue * scrollableTrack)
                : 0);

            int thumbLeft = Math.Max(0, (Width - ThumbWidth) / 2);
            return new Rectangle(thumbLeft, thumbTop, ThumbWidth, thumbHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Rectangle thumb = GetThumbRectangle();
            if (thumb.IsEmpty)
            {
                return;
            }

            Color color = _isDragging
                ? _thumbDragColor
                : _isHovered
                    ? _thumbHoverColor
                    : _thumbColor;

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using GraphicsPath path = CreatePillPath(thumb);
            using var brush = new SolidBrush(color);
            e.Graphics.FillPath(brush, path);
        }

        private static GraphicsPath CreatePillPath(Rectangle rect)
        {
            var path = new GraphicsPath();
            int diameter = Math.Min(rect.Width, rect.Height);
            if (diameter <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }

            var topArc = new Rectangle(rect.X, rect.Y, diameter, diameter);
            var bottomArc = new Rectangle(rect.X, rect.Bottom - diameter, diameter, diameter);
            path.AddArc(topArc, 180, 180);
            path.AddArc(bottomArc, 0, 180);
            path.CloseFigure();
            return path;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (CanScroll && !_isHovered)
            {
                _isHovered = true;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_isHovered)
            {
                _isHovered = false;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !CanScroll)
            {
                return;
            }

            Rectangle thumb = GetThumbRectangle();
            int trackHeight = Height - TrackTopPadding - TrackBottomPadding;
            int scrollableTrack = trackHeight - thumb.Height;

            if (!thumb.Contains(e.Location) && scrollableTrack > 0)
            {
                int targetTop = Math.Clamp(e.Y - TrackTopPadding - (thumb.Height / 2), 0, scrollableTrack);
                int targetValue = (int)Math.Round((double)targetTop / scrollableTrack * MaxValue);
                SetValueFromUser(targetValue);
            }

            _isDragging = true;
            _dragStartY = e.Y;
            _dragStartValue = _value;
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_isDragging || !CanScroll)
            {
                return;
            }

            Rectangle thumb = GetThumbRectangle();
            int trackHeight = Height - TrackTopPadding - TrackBottomPadding;
            int scrollableTrack = trackHeight - thumb.Height;
            if (scrollableTrack <= 0)
            {
                return;
            }

            int deltaY = e.Y - _dragStartY;
            int deltaValue = (int)Math.Round((double)deltaY / scrollableTrack * MaxValue);
            SetValueFromUser(_dragStartValue + deltaValue);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_isDragging)
            {
                _isDragging = false;
                Capture = false;
                Invalidate();
            }
        }

        private void SetValueFromUser(int newValue)
        {
            int clamped = Math.Clamp(newValue, 0, MaxValue);
            if (_value == clamped)
            {
                return;
            }

            _value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
