using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NiuMa
{
    public sealed class MainWindow : Window
    {
        internal const string ShowKey = "Ctrl+Shift+F9", MaskKey = "Ctrl+Shift+F10", ThroughKey = "Ctrl+Shift+F11";
        readonly Stopwatch _clock = Stopwatch.StartNew();
        DateTime _base = DateTime.Now;
        readonly DispatcherTimer _tick, _dockWatch, _gripWatch, _trayClick;
        readonly Func<AppSettings, bool> _saveSettings;
        readonly AttendanceBook _book;
        AppSettings _s;
        WorkSchedule _schedule;
        DayPlan _today;
        MonthPlan _month;
        Snapshot _snapshot;
        DateTime _snapshotTime, _lastSample, _outsideSince, _renderedAt;
        bool _exiting, _gripped, _trayHidden, _edgeOpen, _renderSubscribed, _dragPending, _dragging, _initialized, _hotkeyFailure, _placementPending;
        Point _dragStart;
        ResizeSides _resizeSides;
        System.Drawing.Rectangle _resizeStart, _resizeArea, _resizeBounds;
        System.Drawing.Point _resizePointer;
        System.Drawing.Size _resizeMinimum;
        Forms.Screen _resizeScreen;
        System.Drawing.Rectangle _wakeGrip;
        int? _safeGripBottom;
        Forms.NotifyIcon _tray;
        ContextMenu _menu;
        SettingsWindow _settingsWindow;
        AttendanceWindow _calendarWindow;
        Border _root, _grip, _fullFrame, _miniFrame, _background;
        Grid _fullLayers;
        const double CompactFullWidth = 312;
        TextBlock _gripText, _appLabel, _status, _countdown, _fullMask, _miniMask, _miniStatus, _speedText, _detailText, _quote, _monthText;
        TextBlock _dayWish, _monthWish, _monthWishValue, _nextWish, _miniDayWish, _miniMonthWish;
        TextBlock _hoursText;
        Button _maskButton, _monthLink, _quoteButton;
        Odometer _fullNumber, _miniNumber;
        readonly ScaleTransform _barScale = new ScaleTransform(0, 1);
        FrameworkElement _progress, _extras, _rewardCard, _miniRewards;
        string _imageKey;
        ImageBrush _backgroundImage;
        string[] _quotes;
        IList<WishItem> _wishes;
        int _quoteIndex;

        public AppSettings Current { get { return _s; } }
        public WorkSchedule Schedule { get { return _schedule; } }
        public AttendanceBook Attendance { get { return _book; } }

        public MainWindow(AppSettings settings) : this(settings, new AttendanceBook(Path.Combine(AppSettings.Dir, "attendance.db")), s => s.Save()) { }

        internal MainWindow(AppSettings settings, AttendanceBook attendance, Func<AppSettings, bool> saveSettings)
        {
            _s = settings; _book = attendance; _saveSettings = saveSettings;
            _schedule = new WorkSchedule(settings);
            _quotes = _s.QuoteList(); _wishes = _s.WishItems();
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            UseLayoutRounding = true;
            Icon = Ui.AppIconImage();
            _tick = new DispatcherTimer(DispatcherPriority.Background);
            _tick.Tick += (s, e) => Tick(true);
            _trayClick = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(Forms.SystemInformation.DoubleClickTime + 25)
            };
            _trayClick.Tick += (s, e) => { _trayClick.Stop(); ToggleVisible(); };
            _dockWatch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(180) };
            _dockWatch.Tick += (s, e) => WatchEdge();
            _gripWatch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _gripWatch.Tick += (s, e) =>
            {
                if (!IsVisible || !WatchPhysicalGrip) return;
                CheckBottomGrip(Placement.TaskbarCoveringGrip(Placement.Bounds(this)));
            };
            _root = new Border { Background = Ui.B("#01000000") };
            Content = _root;
            _root.PreviewMouseLeftButtonDown += OnMouseDown;
            _root.PreviewMouseLeftButtonUp += OnMouseUp;
            _root.PreviewMouseMove += OnMouseMove;
            _root.MouseLeave += (s, e) => { if (_resizeSides == ResizeSides.None) _root.Cursor = null; };
            _root.LostMouseCapture += (s, e) =>
            {
                if (_resizeSides != ResizeSides.None && !_root.IsMouseCaptured) EndResize();
                if (!_dragging) _dragPending = false;
            };
            BuildTray();
            ApplyMode(false);
            SourceInitialized += OnSourceInitialized;
            Loaded += (s, e) => { _initialized = true; RestorePlacement(); Tick(false); };
            DpiChanged += (s, e) => QueuePlacement();
            SizeChanged += (s, e) => { if (_initialized && !_dragging && IsVisible) QueuePlacement(); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
            Microsoft.Win32.SystemEvents.TimeChanged += TimeChanged;
            Closing += (s, e) => { if (!_exiting) { e.Cancel = true; HideToTray(); } };
        }

        public DateTime Now()
        {
            var value = _base + _clock.Elapsed;
            var wall = DateTime.Now;
            if (Math.Abs((wall - value).TotalSeconds) > 0.5) { _base = wall; _clock.Restart(); return wall; }
            return value;
        }

        void DisplayChanged(object s, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_exiting) return;
                _safeGripBottom = null;
                UpdateGripWatch();
                QueuePlacement();
            }));
        }
        void TimeChanged(object s, EventArgs e)
        {
            if (!_exiting) Dispatcher.BeginInvoke(new Action(() => { if (!_exiting) { _lastSample = default(DateTime); Tick(false); } }));
        }
        void QueuePlacement()
        {
            if (_exiting || _placementPending || _resizeSides != ResizeSides.None) return;
            _placementPending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _placementPending = false;
                if (_initialized && !_dragging && !_exiting) RestorePlacement();
            }), DispatcherPriority.Loaded);
        }

        void OnSourceInitialized(object s, EventArgs e)
        {
            var h = Placement.Handle(this);
            HwndSource.FromHwnd(h).AddHook(WndProc);
            uint modifiers = Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_NOREPEAT;
            bool a = Native.RegisterHotKey(h, 1, modifiers, 0x78);
            bool b = Native.RegisterHotKey(h, 2, modifiers, 0x79);
            bool c = Native.RegisterHotKey(h, 3, modifiers, 0x7a);
            _hotkeyFailure = !a || !b || !c;
            _tray.Text = TrayTitle();
            Native.SetExStyle(this, Native.WS_EX_TOOLWINDOW, true);
            ApplyClickThrough();
        }

        IntPtr WndProc(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message == 0x0021 && _gripped) { handled = true; return new IntPtr(3); } // WM_MOUSEACTIVATE / MA_NOACTIVATE
            if (message == Native.WM_HOTKEY)
            {
                handled = true;
                if (w.ToInt32() == 1) ToggleVisible();
                else if (w.ToInt32() == 2) ToggleMask();
                else if (w.ToInt32() == 3) ToggleClickThrough();
            }
            else if (message == Native.ShowMeMessage) { handled = true; ShowFromTray(); }
            return IntPtr.Zero;
        }

        Edge Dock { get { return _s.EdgeMode == 0 || _s.DockEdge < 1 || _s.DockEdge > 4 ? Edge.None : (Edge)_s.DockEdge; } }
        bool ContentVisible { get { return IsVisible && !_trayHidden && !_gripped; } }
        bool WatchPhysicalGrip { get { return _gripped && !_trayHidden && Dock == Edge.Bottom && _s.SnapToScreenBottom && !_safeGripBottom.HasValue; } }

        void UpdateGripWatch()
        {
            if (WatchPhysicalGrip) _gripWatch.Start(); else _gripWatch.Stop();
        }

        void CheckBottomGrip(System.Drawing.Rectangle taskbar)
        {
            if (!WatchPhysicalGrip || taskbar.IsEmpty) return;
            var screen = Forms.Screen.FromHandle(Placement.Handle(this));
            var bottom = Placement.UncoveredBottom(screen.WorkingArea, screen.Bounds, Placement.Bounds(this), taskbar);
            if (!bottom.HasValue) return;
            _safeGripBottom = bottom;
            MoveToScreen(screen);
            UpdateGripWatch();
        }

        void RestorePlacement()
        {
            if (!IsVisible || _dragging || _resizeSides != ResizeSides.None) return;
            var screen = Placement.Monitor(_s.DisplayDevice);
            if (screen == null)
            {
                screen = Forms.Screen.PrimaryScreen;
                if (!string.IsNullOrEmpty(_s.DisplayDevice))
                {
                    _s.DockEdge = 0; _s.NormalX = .95; _s.NormalY = .08; _s.DisplayDevice = screen.DeviceName;
                    _edgeOpen = false; ApplyMode(false); Persist();
                }
            }
            MoveToScreen(screen);
        }

        void MoveToScreen(Forms.Screen screen)
        {
            UpdateLayout();
            var work = screen.WorkingArea;
            var docking = Placement.DockArea(work, screen.Bounds, Dock, _s.SnapToScreenBottom && (_gripped || _s.EdgeMode == 1));
            if (_gripped && Dock == Edge.Bottom && _safeGripBottom.HasValue)
                docking = System.Drawing.Rectangle.FromLTRB(work.Left, work.Top, work.Right, _safeGripBottom.Value);
            PlaceIn(docking);
            ResizeFor(work);
            UpdateLayout();
            PlaceIn(docking);
        }

        void PlaceIn(System.Drawing.Rectangle area)
        {
            Placement.Move(this, Placement.Position(area, Placement.Size(this), Dock, _s.EdgeAnchor, _s.NormalX, _s.NormalY));
        }

        void ResizeFor(System.Drawing.Rectangle area)
        {
            if (_gripped) { AutoSize(); return; }
            var dpi = VisualTreeHelper.GetDpi(this);
            double width = area.Width / dpi.DpiScaleX, height = area.Height / dpi.DpiScaleY;
            var view = _s.Mini ? _miniFrame : _fullFrame;
            if (view == null) return;
            double savedWidth = _s.Mini ? _s.MiniWidth : _s.FullWidth;
            double savedHeight = _s.Mini ? _s.MiniHeight : _s.FullHeight;
            if (savedWidth > 0 && savedHeight > 0)
            {
                double zoom = Finite(_s.UiZoom, 1, .5, 2);
                var basis = ContentSize(view);
                SizePanel(view, FitSize(savedWidth * zoom, basis.Width, width),
                    FitSize(savedHeight * zoom, basis.Height, height), basis);
                return;
            }
            AutoSize();
            double natural = Math.Min(1.6, Math.Max(.7, height / 920)) * Finite(_s.UiZoom, 1, .5, 2);
            var scale = (ScaleTransform)view.LayoutTransform;
            double baseWidth = view.DesiredSize.Width / Math.Max(.3, scale.ScaleX);
            double baseHeight = view.DesiredSize.Height / Math.Max(.3, scale.ScaleY);
            if (baseWidth > 0) natural = Math.Min(natural, (width - 6) / baseWidth);
            if (baseHeight > 0) natural = Math.Min(natural, (height - 6) / baseHeight);
            natural = Math.Round(Math.Max(.3, natural), 3);
            if (Math.Abs(natural - scale.ScaleX) > .001) { scale.ScaleX = natural; scale.ScaleY = natural; }
        }

        static double FitSize(double requested, double content, double limit)
        {
            return Math.Min(limit, Math.Max(content * .64 + 8, requested));
        }

        void AutoSize()
        {
            if (!double.IsNaN(_root.Width)) _root.ClearValue(WidthProperty);
            if (!double.IsNaN(_root.Height)) _root.ClearValue(HeightProperty);
            if (_fullLayers != null) _fullLayers.Width = CompactFullWidth;
        }

        Size ContentSize(Border view)
        {
            view.Child.Measure(new Size(view == _fullFrame ? CompactFullWidth : double.PositiveInfinity, double.PositiveInfinity));
            return new Size(Math.Max(1, view.Child.DesiredSize.Width + 2), Math.Max(1, view.Child.DesiredSize.Height + 2));
        }

        void SizePanel(Border view, double width, double height, Size basis)
        {
            if (view == _fullFrame) _fullLayers.ClearValue(WidthProperty);
            _root.Width = width;
            _root.Height = height;
            var scale = (ScaleTransform)view.LayoutTransform;
            double factor = Math.Max(.15, Math.Min(2.8, Math.Min((width - view.Margin.Left - view.Margin.Right) / basis.Width,
                (height - view.Margin.Top - view.Margin.Bottom) / basis.Height)));
            if (Math.Abs(factor - scale.ScaleX) > .001) scale.ScaleX = scale.ScaleY = factor;
        }

        ResizeSides ResizeHit(Point p)
        {
            return _gripped || _s.ClickThrough ? ResizeSides.None : Placement.ResizeHit(p, _root.ActualWidth, _root.ActualHeight, 8, Dock);
        }

        static Cursor ResizeCursor(ResizeSides sides)
        {
            switch (sides)
            {
                case ResizeSides.Left:
                case ResizeSides.Right: return Cursors.SizeWE;
                case ResizeSides.Top:
                case ResizeSides.Bottom: return Cursors.SizeNS;
                case ResizeSides.Left | ResizeSides.Top:
                case ResizeSides.Right | ResizeSides.Bottom: return Cursors.SizeNWSE;
                case ResizeSides.Right | ResizeSides.Top:
                case ResizeSides.Left | ResizeSides.Bottom: return Cursors.SizeNESW;
                default: return null;
            }
        }

        void BeginResize(ResizeSides sides, System.Drawing.Point pointer)
        {
            if (!_root.CaptureMouse()) return;
            _resizeSides = sides;
            _resizeScreen = Forms.Screen.FromHandle(Placement.Handle(this));
            _resizeStart = _resizeBounds = Placement.Bounds(this);
            _resizeArea = Placement.DockArea(_resizeScreen.WorkingArea, _resizeScreen.Bounds, Dock, _s.EdgeMode == 1 && _s.SnapToScreenBottom);
            _resizePointer = pointer;
            var dpi = VisualTreeHelper.GetDpi(this);
            var basis = ContentSize(_s.Mini ? _miniFrame : _fullFrame);
            _resizeMinimum = new System.Drawing.Size(
                Math.Min(_resizeStart.Width, (int)Math.Ceiling((basis.Width * .64 + 8) * dpi.DpiScaleX)),
                Math.Min(_resizeStart.Height, (int)Math.Ceiling((basis.Height * .64 + 8) * dpi.DpiScaleY)));
            _root.Cursor = ResizeCursor(sides);
        }

        void DragResize(System.Drawing.Point pointer)
        {
            var delta = new System.Drawing.Point(pointer.X - _resizePointer.X, pointer.Y - _resizePointer.Y);
            var bounds = Placement.ResizeFrom(_resizeStart, _resizeArea, _resizeSides, delta, _resizeMinimum);
            if (bounds == _resizeBounds) return;
            _resizeBounds = bounds;
            var view = _s.Mini ? _miniFrame : _fullFrame;
            var dpi = VisualTreeHelper.GetDpi(this);
            SizePanel(view, bounds.Width / dpi.DpiScaleX, bounds.Height / dpi.DpiScaleY, ContentSize(view));
            UpdateLayout();
            Placement.Move(this, bounds.Location);
        }

        void EndResize()
        {
            if (_resizeSides == ResizeSides.None) return;
            _resizeSides = ResizeSides.None;
            if (_root.IsMouseCaptured) _root.ReleaseMouseCapture();
            _root.Cursor = null;
            if (_resizeBounds == _resizeStart) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            double zoom = Finite(_s.UiZoom, 1, .5, 2);
            double width = _resizeBounds.Width / (dpi.DpiScaleX * zoom), height = _resizeBounds.Height / (dpi.DpiScaleY * zoom);
            if (_s.Mini) { _s.MiniWidth = width; _s.MiniHeight = height; }
            else { _s.FullWidth = width; _s.FullHeight = height; }
            Remember(_resizeBounds, _resizeScreen, Dock);
            RestorePlacement();
            Persist();
        }

        void Remember(System.Drawing.Rectangle rect, Forms.Screen screen, Edge edge)
        {
            var area = screen.WorkingArea;
            _s.DisplayDevice = screen.DeviceName; _s.DockEdge = (int)edge;
            _s.NormalX = Placement.Fraction(rect.Left - area.Left, area.Width - rect.Width);
            _s.NormalY = Placement.Fraction(rect.Top - area.Top, area.Height - rect.Height);
            _s.EdgeAnchor = Placement.Vertical(edge) ? Placement.Fraction(rect.Top + rect.Height / 2 - area.Top, area.Height)
                : Placement.Fraction(rect.Left + rect.Width / 2 - area.Left, area.Width);
        }

        static bool OverButton(DependencyObject obj)
        {
            for (; obj != null; obj = obj is Visual ? VisualTreeHelper.GetParent(obj) : LogicalTreeHelper.GetParent(obj))
                if (obj is ButtonBase) return true;
            return false;
        }

        void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            var sides = ResizeHit(e.GetPosition(_root));
            if (sides != ResizeSides.None)
            {
                BeginResize(sides, Forms.Cursor.Position);
                e.Handled = true;
                return;
            }
            if (OverButton(e.OriginalSource as DependencyObject)) return;
            if (!_gripped && e.ClickCount == 2) { ToggleMini(); e.Handled = true; return; }
            _dragStart = e.GetPosition(_root);
            _dragPending = _root.CaptureMouse();
            e.Handled = true;
        }

        void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_resizeSides != ResizeSides.None) { EndResize(); e.Handled = true; return; }
            if (!_dragPending) return;
            _dragPending = false; _root.ReleaseMouseCapture();
            if (_gripped) OpenGrip();
            e.Handled = true;
        }

        void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_resizeSides != ResizeSides.None)
            {
                if (e.LeftButton == MouseButtonState.Pressed) DragResize(Forms.Cursor.Position); else EndResize();
                e.Handled = true;
                return;
            }
            if (!_dragPending) _root.Cursor = ResizeCursor(ResizeHit(e.GetPosition(_root)));
            if (!_dragPending || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(_root);
            if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragPending = false; _dragging = true; _root.ReleaseMouseCapture();
            bool fromGrip = _gripped;
            var previousDock = Dock;
            try { DragMove(); }
            catch (InvalidOperationException) { return; }
            finally { _dragging = false; }
            var cursor = Forms.Cursor.Position;
            var screen = Forms.Screen.FromPoint(cursor);
            var rect = Placement.Bounds(this);
            var edge = _s.EdgeMode == 0 ? Edge.None
                : Placement.SnapEdge(rect, screen.WorkingArea, screen.Bounds, cursor,
                    18 * VisualTreeHelper.GetDpi(this).DpiScaleX, _s.SnapToScreenBottom, previousDock);
            if (fromGrip && edge == Edge.None)
            {
                _s.DockEdge = 0; _edgeOpen = false;
                ApplyMode(false);
                ResizeFor(screen.WorkingArea); UpdateLayout();
                var size = Placement.Size(this);
                rect = new System.Drawing.Rectangle(cursor.X - size.Width / 2, cursor.Y - 22, size.Width, size.Height);
            }
            Remember(rect, screen, edge);
            _edgeOpen = false; _wakeGrip = System.Drawing.Rectangle.Empty;
            _safeGripBottom = null;
            ApplyMode(false); MoveToScreen(screen);
            Persist(); Tick(false);
        }

        void OpenGrip()
        {
            if (!_gripped) return;
            _wakeGrip = Placement.Bounds(this);
            _safeGripBottom = null;
            _edgeOpen = true;
            _outsideSince = default(DateTime);
            ApplyMode(true);
        }

        void WatchEdge()
        {
            if (_dragPending && Mouse.LeftButton != MouseButtonState.Pressed)
            {
                _dragPending = false;
                if (_root.IsMouseCaptured) _root.ReleaseMouseCapture();
            }
            WatchEdgeAt(Forms.Cursor.Position, Now());
        }

        System.Drawing.Rectangle OpenPanelBounds()
        {
            var frame = _s.Mini ? _miniFrame : _fullFrame;
            return frame == null ? Placement.Bounds(this) : Placement.VisibleBounds(frame, this);
        }

        void WatchEdgeAt(System.Drawing.Point cursor, DateTime now)
        {
            if (!_edgeOpen || Dock == Edge.None || _s.EdgeMode != 2 || _trayHidden) { _dockWatch.Stop(); return; }
            var panel = OpenPanelBounds();
            if (panel.Contains(cursor)) _wakeGrip = System.Drawing.Rectangle.Empty;
            if (_dragging || _dragPending || _resizeSides != ResizeSides.None || (_menu != null && _menu.IsOpen) ||
                Placement.WithinOpenDock(panel, _wakeGrip, cursor, Dock))
            { _outsideSince = default(DateTime); return; }
            if (_outsideSince == default(DateTime) || now < _outsideSince) _outsideSince = now;
            if ((now - _outsideSince).TotalMilliseconds < 550) return;
            _edgeOpen = false; _wakeGrip = System.Drawing.Rectangle.Empty; ApplyMode(true);
        }

        static double Finite(double value, double fallback, double minimum, double maximum)
        {
            return double.IsNaN(value) ? fallback : Math.Max(minimum, Math.Min(maximum, value));
        }

        void ApplyMode(bool refresh)
        {
            _gripped = Dock != Edge.None && _s.EdgeMode == 2 && !_edgeOpen;
            if (_gripped)
            {
                AutoSize();
                if (_grip == null)
                {
                    _gripText = Ui.T("", 16, Brushes.White, FontWeights.Bold);
                    _gripText.TextAlignment = TextAlignment.Center;
                    _gripText.VerticalAlignment = VerticalAlignment.Center;
                    _grip = new Border { Child = _gripText, CornerRadius = new CornerRadius(5), Background = Ui.B("#35543E"),
                        Cursor = Cursors.Hand, ToolTip = "单击展开，或拖离边缘" };
                    System.Windows.Automation.AutomationProperties.SetName(_grip, "贴边把手：单击展开，拖动解除");
                }
                var edge = Dock;
                bool upright = Placement.Vertical(edge);
                _grip.Width = upright ? 18 : 64; _grip.Height = upright ? 64 : 18;
                _gripText.Text = edge == Edge.Left ? "›" : edge == Edge.Right ? "‹" : edge == Edge.Top ? "⌄" : "⌃";
                _root.Child = _grip;
            }
            else if (_s.Mini)
            {
                if (_miniFrame == null) BuildMini();
                _root.Child = _miniFrame;
            }
            else
            {
                if (_fullFrame == null) BuildFull();
                _root.Child = _fullFrame;
                if (!_trayHidden) ApplyBackground();
            }

            if (_fullNumber != null) _fullNumber.Configure(_s.Currency, _s.Odometer);
            if (_miniNumber != null) _miniNumber.Configure(_s.Currency, _s.Odometer);
            var paper = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * Finite(_s.PanelOpacity, .85, 0, 1)), 255, 252, 241));
            paper.Freeze();
            if (_fullFrame != null) _fullFrame.Background = paper;
            if (_miniFrame != null) _miniFrame.Background = paper;
            var margin = new Thickness(4, 4, 4, Dock == Edge.Bottom && _s.EdgeMode == 1 && _s.SnapToScreenBottom ? 0 : 4);
            if (_fullFrame != null) _fullFrame.Margin = margin;
            if (_miniFrame != null) _miniFrame.Margin = margin;
            Topmost = _gripped || (_edgeOpen && _s.EdgeMode == 2) || _s.Topmost;
            Opacity = _gripped ? 1 : Finite(_s.WindowOpacity, 1, .2, 1);
            Title = AppTitle();
            if (_appLabel != null) _appLabel.Text = Title;
            if (_tray != null) _tray.Text = TrayTitle();
            ApplyClickThrough();
            if (_edgeOpen && _s.EdgeMode == 2 && !_trayHidden) _dockWatch.Start(); else _dockWatch.Stop();
            UpdateGripWatch();
            _root.ContextMenu = _menu;
            if (refresh && _initialized)
            {
                Tick(false);
                if (!_trayHidden) RestorePlacement();
            }
        }

        string AppTitle() { return _s.DisplayName; }

        string TrayTitle()
        {
            string note = _hotkeyFailure ? "（快捷键有冲突）" : "";
            string name = AppTitle();
            int limit = 60 - note.Length;
            return (name.Length > limit ? name.Substring(0, limit) : name) + note;
        }

        void ApplyClickThrough() { Native.SetExStyle(this, Native.WS_EX_TRANSPARENT, _s.ClickThrough && !_gripped); }

        void ApplyBackground()
        {
            if (_background == null) return;
            double opacity = Finite(_s.BgOpacity, 1, 0, 1);
            if (opacity == 0) { _background.Background = null; _imageKey = null; _backgroundImage = null; return; }
            string image = _s.BgPath ?? "";
            if (_imageKey != image)
            {
                var bitmap = Ui.LoadBackground(image);
                _backgroundImage = bitmap == null ? null : new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                if (_backgroundImage != null) _backgroundImage.Freeze();
                _imageKey = image;
            }
            _background.Background = _backgroundImage;
            _background.Opacity = opacity * .32;
        }

        static Border Plate(UIElement child)
        {
            return new Border { Child = child, BorderThickness = new Thickness(1), BorderBrush = Ui.B("#D8CDB2"),
                CornerRadius = new CornerRadius(13), LayoutTransform = new ScaleTransform(), Margin = new Thickness(4) };
        }

        void BuildFull()
        {
            var layers = _fullLayers = new Grid { Width = CompactFullWidth, ClipToBounds = true };
            _background = new Border { IsHitTestVisible = false };
            layers.Children.Add(_background);
            var panel = new StackPanel { Margin = new Thickness(14, 9, 14, 12) };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            _maskButton = Ui.IconButton(((char)0xE890).ToString(), "防窥 (" + MaskKey + ")", ToggleMask);
            actions.Children.Add(_maskButton);
            actions.Children.Add(Ui.IconButton(((char)0xE73F).ToString(), "迷你模式", ToggleMini));
            actions.Children.Add(Ui.IconButton(((char)0xE713).ToString(), "设置", OpenSettings));
            actions.Children.Add(Ui.IconButton(((char)0xE921).ToString(), "隐藏到托盘 (" + ShowKey + ")", HideToTray));
            DockPanel.SetDock(actions, System.Windows.Controls.Dock.Right);
            header.Children.Add(actions);
            _appLabel = Ui.T("", 13, Ui.Ink, FontWeights.Bold);
            _appLabel.VerticalAlignment = VerticalAlignment.Center;
            _appLabel.TextTrimming = TextTrimming.CharacterEllipsis; _appLabel.TextWrapping = TextWrapping.NoWrap;
            header.Children.Add(_appLabel);
            panel.Children.Add(header);

            var status = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            _status = Ui.T("", 24, Ui.Leaf, FontWeights.Bold);
            _countdown = Ui.T("", 12, Ui.Sub);
            status.Children.Add(_status); status.Children.Add(_countdown);
            panel.Children.Add(status);

            panel.Children.Add(Ui.T("今日已赚", 12, Ui.Sub, FontWeights.SemiBold));
            var counter = new Grid { Height = 48, ClipToBounds = true };
            _fullNumber = new Odometer(Ui.Num, 35, Ui.Carrot) { VerticalAlignment = VerticalAlignment.Center };
            _fullMask = Ui.T("****", 35, Ui.Carrot, FontWeights.Bold, Ui.Num);
            _fullMask.VerticalAlignment = VerticalAlignment.Center;
            counter.Children.Add(_fullNumber); counter.Children.Add(_fullMask);
            panel.Children.Add(counter);

            var progress = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
            _hoursText = Ui.T("", 12, Ui.Ink, FontWeights.SemiBold, Ui.Num);
            _hoursText.Margin = new Thickness(0, 0, 0, 3);
            progress.Children.Add(_hoursText);
            var track = new Grid { Height = 4 };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Ui.B("#29A48E56") });
            track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Ui.B("#61805D"), RenderTransform = _barScale });
            progress.Children.Add(track);
            _progress = progress; panel.Children.Add(progress);
            var wishes = new StackPanel();
            _dayWish = WishLine(12, Ui.Ink);
            _monthWish = WishLine(12, Ui.Leaf);
            _monthWish.FontWeight = FontWeights.SemiBold;
            _monthWishValue = WishLine(12, Ui.Leaf);
            _monthWishValue.FontWeight = FontWeights.Bold;
            _monthWishValue.Margin = new Thickness(6, 0, 0, 0);
            var monthWishRow = new DockPanel();
            DockPanel.SetDock(_monthWishValue, System.Windows.Controls.Dock.Right);
            monthWishRow.Children.Add(_monthWishValue);
            monthWishRow.Children.Add(_monthWish);
            _nextWish = WishLine(11, Ui.Sub);
            wishes.Children.Add(_dayWish); wishes.Children.Add(monthWishRow); wishes.Children.Add(_nextWish);
            _rewardCard = new Border
            {
                Child = wishes, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(8, 4, 7, 5),
                Background = Ui.B("#DDF5F2E3"), BorderBrush = Ui.B("#9BA580"), BorderThickness = new Thickness(2, 0, 0, 0),
                CornerRadius = new CornerRadius(3), Visibility = Visibility.Collapsed
            };
            panel.Children.Add(_rewardCard);
            var calendarRow = new DockPanel();
            var arrow = Ui.T("›", 14, Ui.Leaf, FontWeights.Bold);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(arrow, System.Windows.Controls.Dock.Right);
            calendarRow.Children.Add(arrow);
            _monthText = WishLine(11, Ui.Sub);
            _monthText.VerticalAlignment = VerticalAlignment.Center;
            _monthText.Margin = new Thickness(8, 0, 8, 0);
            DockPanel.SetDock(_monthText, System.Windows.Controls.Dock.Right);
            calendarRow.Children.Add(_monthText);
            calendarRow.Children.Add(Ui.T("出勤月历", 12, Ui.Ink, FontWeights.SemiBold));
            _monthLink = new Button { Content = calendarRow, ToolTip = "查看工时明细，编辑请假和补班", Padding = new Thickness(8, 4, 8, 4),
                Background = Ui.B("#83FFF9E7"), BorderBrush = Ui.B("#CFC4A8"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand };
            System.Windows.Automation.AutomationProperties.SetName(_monthLink, "打开出勤月历");
            _monthLink.Click += (s, e) => OpenCalendar();
            panel.Children.Add(_monthLink);

            var extras = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
            _speedText = Ui.T("", 11, Ui.Sub);
            _detailText = WishLine(11, Ui.Sub); _quote = WishLine(11, Ui.Leaf);
            _quote.FontStyle = FontStyles.Italic;
            _quoteButton = new Button { Content = _quote, ToolTip = "换一句", Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            _quoteButton.Click += (s, e) => { _quoteIndex++; Tick(false); };
            extras.Children.Add(_speedText); extras.Children.Add(_detailText); extras.Children.Add(_quoteButton);
            _extras = extras; panel.Children.Add(extras);
            layers.Children.Add(panel);
            _fullFrame = Plate(layers);
            layers.SizeChanged += (s, e) => layers.Clip = new RectangleGeometry(new Rect(layers.RenderSize), 12, 12);
        }

        void BuildMini()
        {
            var block = new StackPanel { Margin = new Thickness(11, 6, 11, 6), VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel();
            var counter = new Grid();
            _miniNumber = new Odometer(Ui.Num, 22, Ui.Carrot) { VerticalAlignment = VerticalAlignment.Center };
            _miniMask = Ui.T("****", 22, Ui.Carrot, FontWeights.Bold, Ui.Num);
            _miniMask.VerticalAlignment = VerticalAlignment.Center;
            counter.Children.Add(_miniNumber); counter.Children.Add(_miniMask);
            DockPanel.SetDock(counter, System.Windows.Controls.Dock.Left);
            row.Children.Add(counter);
            _miniStatus = WishLine(12, Ui.Sub);
            _miniStatus.Margin = new Thickness(9, 0, 0, 0); _miniStatus.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(_miniStatus);
            block.Children.Add(row);
            var chips = new WishPairPanel
            {
                Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed
            };
            _miniDayWish = WishLine(11, Ui.Ink);
            _miniMonthWish = WishLine(11, Ui.Leaf);
            chips.Children.Add(_miniDayWish); chips.Children.Add(_miniMonthWish);
            _miniRewards = chips;
            block.Children.Add(chips);
            _miniFrame = Plate(block);
        }

        static TextBlock WishLine(double size, Brush ink)
        {
            var text = Ui.T("", size, ink);
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            return text;
        }

        static bool SetLine(TextBlock line, string value)
        {
            bool shown = !string.IsNullOrEmpty(value);
            if (line.Text != value)
            {
                line.Text = value;
                line.ToolTip = shown ? value : null;
            }
            line.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            return shown;
        }

        static string WishLabel(WishProgress value, bool monthly, bool compact)
        {
            if (value.Item == null) return "";
            string name = "「" + value.Item.Name + "」";
            if (value.Count > 0)
            {
                if (!monthly) return (compact ? "今日 " : "今天赚到了") + name;
                string count = value.Count.ToString("0");
                return compact ? "本月 ×" + count + " " + name : "本月赚够了" + name;
            }
            return compact
                ? (monthly ? "本月 " : "今日 ") + value.Percent + "% " + name
                : monthly ? "月度目标 " + name : "今日目标 " + name + " · " + value.Percent + "%";
        }

        void ClearRewards()
        {
            if (_rewardCard != null)
            {
                SetLine(_dayWish, ""); SetLine(_monthWish, ""); SetLine(_monthWishValue, ""); SetLine(_nextWish, "");
                _rewardCard.Visibility = Visibility.Collapsed;
            }
            if (_miniRewards != null)
            {
                SetLine(_miniDayWish, ""); SetLine(_miniMonthWish, "");
                _miniRewards.Visibility = Visibility.Collapsed;
            }
        }

        void RenderRewards(double earned, decimal monthly)
        {
            if (_s.Masked || (!_s.ShowDailyWish && !_s.ShowMonthlyWish) || _wishes.Count == 0)
            {
                ClearRewards();
                return;
            }
            var goals = new RewardSnapshot(_wishes, (decimal)earned, monthly, _s.MonthlyWish);
            string todayLabel = _s.ShowDailyWish ? WishLabel(goals.Today, false, _s.Mini) : "";
            string monthLabel = _s.ShowMonthlyWish ? WishLabel(goals.Month, true, _s.Mini) : "";
            if (_s.Mini)
            {
                bool daily = SetLine(_miniDayWish, todayLabel), month = SetLine(_miniMonthWish, monthLabel);
                _miniRewards.Visibility = daily || month ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            bool showToday = SetLine(_dayWish, todayLabel), showMonth = SetLine(_monthWish, monthLabel);
            SetLine(_monthWishValue, !showMonth ? "" :
                (goals.Month.Count > 0 ? "×" + goals.Month.Count.ToString("0") : goals.Month.Percent + "%"));
            var next = goals.NextMonth;
            SetLine(_nextWish, !_s.ShowMonthlyWish || next.Item == null ? "" : "下一目标 " + next.Percent + "% · 「" + next.Item.Name + "」");
            _rewardCard.Visibility = showToday || showMonth ? Visibility.Visible : Visibility.Collapsed;
        }

        static string StateLabel(WorkState state)
        {
            switch (state)
            {
                case WorkState.BeforeWork: return "未上班";
                case WorkState.Working: return "上班中";
                case WorkState.Lunch: return "午休";
                case WorkState.Leave: return "请假中";
                case WorkState.AfterWork: return "已下班";
                case WorkState.Overtime: return "加班中";
                default: return "休息日";
            }
        }

        void Tick(bool notify)
        {
            if (_exiting) return;
            bool visible = ContentVisible;
            if (!visible && !_s.OffWorkNotify) { _tick.Stop(); SetRendering(false); return; }
            var now = Now();
            if (_today == null || _today.Date != now.Date)
            {
                _today = _schedule.Plan(now.Date, _book.Read(now.Date)); _month = null;
            }
            var r = _today.At(now);
            if (notify && _s.OffWorkNotify && _lastSample != default(DateTime) && _lastSample <= now &&
                (now - _lastSample).TotalMinutes <= 2 && _today.IsWorkDay && !_today.AllOnLeave)
            {
                var start = now.Date.AddMinutes(_schedule.Start);
                var end = now.Date.AddMinutes(_schedule.End);
                if (start > _lastSample && start <= now && r.State == WorkState.Working) Notify("开始计薪", "新的一天，开始计薪。");
                if (end > _lastSample && end <= now)
                    Notify("下班啦", _s.Masked ? "今日班次已结束。" : "今日已赚 " + _s.Currency + r.Earned.ToString("N2"));
            }
            _lastSample = now;
            if (visible)
            {
                _snapshot = r; _snapshotTime = now;
                RenderText(now, r);
                if (!_s.Masked) SetCounter(r.Earned, _s.Odometer ? r.Speed : 0);
            }
            SetRendering(visible && _s.Odometer && !_s.Masked && r.Speed > 0);
            var interval = TimeSpan.FromMilliseconds(Math.Ceiling(1000 * Math.Max(.05,
                Math.Min(visible ? 1.0 : 30.0, _today.SecondsUntilSwitch(now) + .025))));
            if (_tick.Interval != interval) _tick.Interval = interval;
            if (!_tick.IsEnabled) _tick.Start();
        }

        void RenderText(DateTime now, Snapshot r)
        {
            string state = _today.AllOnLeave ? "全天请假" : StateLabel(r.State);
            decimal accrued = 0;
            if (!_s.Masked && ((!_s.Mini && _s.ShowMonthSummary) || (_s.ShowMonthlyWish && _wishes.Count > 0)))
            {
                if (_month == null) _month = new MonthPlan(_schedule, _book, now.Date, now.Date);
                accrued = _month.ToDate(r);
            }
            RenderRewards(r.Earned, accrued);
            if (_s.Mini)
            {
                _miniStatus.Text = r.State == WorkState.Working ? Engine.Duration(r.SecondsToNext, false) + "后下班" : state;
                _miniMask.Visibility = _s.Masked ? Visibility.Visible : Visibility.Collapsed;
                _miniNumber.Visibility = _s.Masked ? Visibility.Collapsed : Visibility.Visible;
                return;
            }
            _status.Text = state;
            _status.Foreground = r.State == WorkState.Working || r.State == WorkState.Overtime ? Ui.Blue :
                r.State == WorkState.RestDay || r.State == WorkState.BeforeWork ? Ui.Sub : Ui.Leaf;
            switch (r.State)
            {
                case WorkState.BeforeWork: _countdown.Text = "上班还有 " + Engine.Duration(r.SecondsToNext, true); break;
                case WorkState.Working: _countdown.Text = "下班还有 " + Engine.Duration(r.SecondsToNext, true); break;
                case WorkState.Lunch: _countdown.Text = "午休还剩 " + Engine.Duration(r.SecondsToNext, true) + " · " + ShiftEndText(now); break;
                case WorkState.Leave: _countdown.Text = _today.AllOnLeave ? "已按月历记录计算" :
                    "请假还剩 " + Engine.Duration(r.SecondsToNext, true) + " · " + ShiftEndText(now); break;
                case WorkState.Overtime: _countdown.Text = "已加班 " + Engine.Duration(r.OvertimeSeconds, false); break;
                default: _countdown.Text = r.State == WorkState.RestDay ? "今天不计薪" : "今日班次已结束"; break;
            }
            _fullMask.Visibility = _s.Masked ? Visibility.Visible : Visibility.Collapsed;
            _fullNumber.Visibility = _s.Masked ? Visibility.Collapsed : Visibility.Visible;
            ((TextBlock)_maskButton.Content).Text = _s.Masked ? ((char)0xED1A).ToString() : ((char)0xE890).ToString();
            _barScale.ScaleX = r.Progress;
            _progress.Visibility = _s.ShowProgress && r.PaidSeconds > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_progress.Visibility == Visibility.Visible) _hoursText.Text = Engine.PaidProgressText(r);
            SetLine(_monthText, !_s.ShowMonthSummary ? "" :
                "本月累计 " + (_s.Masked ? "****" : _s.Currency + accrued.ToString("N2")));
            bool speedShown = SetLine(_speedText, _s.ShowEarningRate && !_s.Masked ? Engine.EarningRateText(r, _s.Currency) : "");
            string payday = "";
            if (_s.ShowPayday)
            {
                int days = Engine.DaysToPayDay(_s, now);
                payday = days == 0 ? "今天是发薪日" : "距离发薪日 " + days + " 天";
            }
            bool paydayShown = SetLine(_detailText, payday);
            string quote = _s.Masked || !_s.ShowQuote || _quotes.Length == 0 ? "" :
                _quotes[(int)((now.Ticks / TimeSpan.FromMinutes(10).Ticks + _quoteIndex) % _quotes.Length)];
            bool saying = SetLine(_quote, quote);
            _quoteButton.Visibility = saying ? Visibility.Visible : Visibility.Collapsed;
            _quoteButton.ToolTip = saying ? quote + "\n单击换一句" : null;
            _extras.Visibility = speedShown || paydayShown || saying ? Visibility.Visible : Visibility.Collapsed;
        }

        string ShiftEndText(DateTime now)
        {
            return "下班还有 " + Engine.Duration(_schedule.End * 60 - now.TimeOfDay.TotalSeconds, true);
        }

        void SetCounter(double value, double speed)
        {
            var number = _s.Mini ? _miniNumber : _fullNumber;
            if (number != null) number.SetValue(value, Math.Max(2, Math.Min(6, _s.Decimals)), speed);
        }

        void SetRendering(bool enable)
        {
            if (_renderSubscribed == enable) return;
            _renderSubscribed = enable;
            if (enable) CompositionTarget.Rendering += OnRender;
            else CompositionTarget.Rendering -= OnRender;
        }

        void OnRender(object sender, EventArgs e)
        {
            if (!ContentVisible || _s.Masked || _snapshot == null) return;
            var now = _base + _clock.Elapsed;
            if ((now - _renderedAt).TotalMilliseconds < 31 && now >= _renderedAt) return;
            _renderedAt = now;
            double elapsed = Math.Max(0, Math.Min(1.1, Math.Min(_snapshot.AnimationSeconds, (now - _snapshotTime).TotalSeconds)));
            SetCounter(_snapshot.Earned + elapsed * _snapshot.Speed, _snapshot.Speed);
        }

        void BuildTray()
        {
            _tray = new Forms.NotifyIcon { Icon = Ui.AppIcon(), Visible = true };
            var trayMenu = new Forms.ContextMenuStrip();
            trayMenu.Items.Add("显示 / 隐藏", null, (s, e) => ToggleVisible());
            trayMenu.Items.Add("出勤月历", null, (s, e) => OpenCalendar());
            trayMenu.Items.Add("设置", null, (s, e) => OpenSettings());
            trayMenu.Items.Add("鼠标穿透 开 / 关", null, (s, e) => ToggleClickThrough());
            trayMenu.Items.Add("防窥 开 / 关", null, (s, e) => ToggleMask());
            trayMenu.Items.Add("重新放到主屏（也可双击托盘图标）", null, (s, e) => RecoverPlacement());
            trayMenu.Items.Add("复制今日战报", null, (s, e) => CopyReport());
            trayMenu.Items.Add("开源许可证", null, (s, e) => ShowLicense());
            trayMenu.Items.Add("-");
            trayMenu.Items.Add("退出努力搬砖", null, (s, e) => ExitApp());
            _tray.ContextMenuStrip = trayMenu;
            _tray.MouseClick += TrayClick;
            _tray.MouseDoubleClick += TrayDoubleClick;

            _menu = new ContextMenu();
            _menu.Opened += (s, e) =>
            {
                _menu.Items.Clear();
                AddMenu("出勤月历…", OpenCalendar);
                var date = Now().Date;
                var saved = _book.Edit(date);
                if (!saved.IsEmpty) AddMenu("编辑今天的记录…", OpenCalendar);
                else if (_schedule.IsScheduled(date)) AddMenu("今天请假（全天不计薪）", () => QuickToday(date, false));
                else AddMenu("今天补班", () => QuickToday(date, true));
                _menu.Items.Add(new Separator());
                AddMenu(_s.Mini ? "展开" : "迷你模式", ToggleMini);
                AddMenu(_s.Masked ? "显示金额" : "防窥：隐藏金额", ToggleMask);
                AddMenu(_s.Topmost ? "取消置顶" : "窗口置顶", () => { _s.Topmost = !_s.Topmost; ApplyMode(false); Persist(); });
                AddMenu(_s.ClickThrough ? "取消鼠标穿透" : "开启鼠标穿透", ToggleClickThrough);
                AddMenu("复制今日战报", CopyReport);
                _menu.Items.Add(new Separator());
                AddMenu("设置…", OpenSettings);
                AddMenu("隐藏到托盘", HideToTray);
                AddMenu("退出努力搬砖", ExitApp);
            };
            AddMenu("出勤月历", OpenCalendar);
        }

        void AddMenu(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (s, e) => action();
            _menu.Items.Add(item);
        }

        void QuickToday(DateTime date, bool work)
        {
            if (_book.Has(date)) { OpenCalendar(); return; }
            var record = new DayRecord { Kind = work ? DayOverride.Work : DayOverride.Schedule };
            if (!work) record.Leaves.Add(new LeavePeriod { Start = 0, End = 1440, Pay = LeavePay.Unpaid });
            try { SaveAttendance(new[] { date }, record); }
            catch (Exception e)
            {
                if (!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)) throw;
                Notify("未保存出勤记录", e.Message);
            }
        }

        public void SaveAttendance(IEnumerable<DateTime> dates, DayRecord record)
        {
            _book.Apply(dates, record); _today = null; _month = null;
            Tick(false);
            if (_calendarWindow != null) _calendarWindow.RefreshDisplay();
        }

        public bool ApplySettings(AppSettings settings, bool save)
        {
            if (settings.EdgeMode == 0 && settings.DockEdge != 0)
            {
                settings = settings.Clone();
                settings.DockEdge = 0;
            }
            if (save && !_saveSettings(settings)) return false;
            var previous = _s;
            _s = settings;
            if (_s.EdgeMode != previous.EdgeMode || _s.SnapToScreenBottom != previous.SnapToScreenBottom)
            {
                _edgeOpen = false;
                _wakeGrip = System.Drawing.Rectangle.Empty;
                _safeGripBottom = null;
            }
            _schedule = new WorkSchedule(_s);
            if (_s.Quotes != previous.Quotes) _quotes = _s.QuoteList();
            if (_s.Wishlist != previous.Wishlist) _wishes = _s.WishItems();
            _today = null; _month = null;
            ApplyMode(true);
            if (_calendarWindow != null) _calendarWindow.RefreshDisplay();
            return true;
        }

        void ToggleMini() { EndResize(); _s.Mini = !_s.Mini; ApplyMode(true); Persist(); }

        void ToggleMask()
        {
            _s.Masked = !_s.Masked;
            if (_s.Masked)
            {
                ClearRewards();
                if (_fullNumber != null)
                {
                    _fullNumber.Visibility = Visibility.Collapsed;
                    SetLine(_monthText, _s.ShowMonthSummary ? "本月累计 ****" : ""); SetLine(_speedText, ""); SetLine(_quote, "");
                    _quoteButton.ToolTip = null;
                }
                if (_miniNumber != null) _miniNumber.Visibility = Visibility.Collapsed;
            }
            Tick(false);
            if (_calendarWindow != null) _calendarWindow.RefreshPrivacy();
            if (_settingsWindow != null) _settingsWindow.RefreshPrivacy();
            QueuePlacement();
            Persist();
        }

        void ToggleClickThrough()
        {
            _s.ClickThrough = !_s.ClickThrough;
            ApplyClickThrough(); Persist();
            Notify(_s.ClickThrough ? "鼠标穿透已开启" : "鼠标穿透已关闭", _s.ClickThrough ?
                "按 " + ThroughKey + " 或通过努力搬砖的托盘菜单关闭；贴边把手仍可用。" : "可以拖动和点击窗口了。");
        }

        void RecoverPlacement()
        {
            EndResize();
            _s.ClickThrough = false; _s.DockEdge = 0; _s.DisplayDevice = Forms.Screen.PrimaryScreen.DeviceName;
            _s.NormalX = .94; _s.NormalY = .08;
            ShowFromTray(); Persist();
        }

        void TrayClick(object sender, Forms.MouseEventArgs e)
        {
            if (e.Button == Forms.MouseButtons.Left && e.Clicks == 1) { _trayClick.Stop(); _trayClick.Start(); }
        }

        void TrayDoubleClick(object sender, Forms.MouseEventArgs e)
        {
            if (e.Button != Forms.MouseButtons.Left) return;
            _trayClick.Stop();
            RecoverPlacement();
        }

        void ToggleVisible() { if (_trayHidden || !IsVisible || _gripped) ShowFromTray(); else HideToTray(); }

        void HideToTray()
        {
            EndResize();
            _trayHidden = true; _edgeOpen = false; _wakeGrip = System.Drawing.Rectangle.Empty;
            _safeGripBottom = null;
            SetRendering(false); _dockWatch.Stop(); _gripWatch.Stop();
            Hide(); Tick(false);
        }

        void ShowFromTray()
        {
            _trayHidden = false;
            _wakeGrip = System.Drawing.Rectangle.Empty;
            _edgeOpen = _s.EdgeMode == 2 && Dock != Edge.None;
            _outsideSince = default(DateTime);
            ApplyMode(false);
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Tick(false); RestorePlacement();
        }

        void OpenSettings()
        {
            if (_settingsWindow != null) { _settingsWindow.Activate(); return; }
            _settingsWindow = new SettingsWindow(_s.Clone(), this);
            _settingsWindow.Closed += (s, e) => _settingsWindow = null;
            _settingsWindow.Show();
        }

        void OpenCalendar()
        {
            if (_calendarWindow != null) { _calendarWindow.RefreshDisplay(); _calendarWindow.Activate(); return; }
            _calendarWindow = new AttendanceWindow(this, Now().Date);
            _calendarWindow.Closed += (s, e) => _calendarWindow = null;
            _calendarWindow.Show();
        }

        string Report()
        {
            var now = Now();
            var day = _schedule.Plan(now.Date, _book.Read(now.Date));
            var r = day.At(now);
            string text = AppTitle() + " / " + now.ToString("yyyy-MM-dd") + "\n状态：" +
                (day.AllOnLeave ? "全天请假" : StateLabel(r.State)) + "\n计薪工时：" + (r.PaidElapsed / 3600).ToString("0.##") + " 小时";
            if (_s.Masked) return text + "\n金额：已隐藏";
            var month = new MonthPlan(_schedule, _book, now.Date, now.Date);
            return text + "\n今日已赚：" + _s.Currency + r.Earned.ToString("N2") +
                "\n本月累计（常规计薪估算）：" + _s.Currency + month.ToDate(r).ToString("N2");
        }

        void CopyReport()
        {
            try { Clipboard.SetText(Report()); Notify("战报已复制", _s.Masked ? "本次未复制薪资金额。" : "可以直接粘贴。"); }
            catch (System.Runtime.InteropServices.ExternalException) { Notify("复制失败", "剪贴板正被占用，请稍后重试。"); }
        }

        void ShowLicense()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NiuMa.LICENSE"))
            using (var reader = new StreamReader(stream))
                MessageBox.Show(reader.ReadToEnd(), "开源许可证 · MIT", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        void Notify(string title, string text)
        {
            if (_tray != null) _tray.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.Info);
        }

        void Persist()
        {
            if (!_saveSettings(_s)) Notify("设置未保存", "请检查本机数据目录是否可写。");
        }

        internal void ExitApp()
        {
            if (_exiting) return;
            if (_calendarWindow != null) { _calendarWindow.Close(); if (_calendarWindow != null) return; }
            if (_settingsWindow != null) _settingsWindow.Close();
            _exiting = true; Persist();
            _tick.Stop(); _dockWatch.Stop(); _gripWatch.Stop(); _trayClick.Stop(); SetRendering(false);
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            Microsoft.Win32.SystemEvents.TimeChanged -= TimeChanged;
            _tray.Visible = false; _tray.Dispose();
            for (int i = 1; i <= 3; i++) Native.UnregisterHotKey(Placement.Handle(this), i);
            Application.Current.Shutdown();
        }
    }
}
