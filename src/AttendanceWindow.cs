using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NiuMa
{
    public sealed class AttendanceWindow : Window
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static readonly Brush Paper = Ui.B("#F7F2E4"), White = Ui.B("#FFFDF7"), Line = Ui.B("#DED5BF");
        static readonly Brush Selected = Ui.B("#E9EFE4"), Accent = Ui.B("#35543E");
        readonly MainWindow _main;
        readonly AttendanceBook _book;
        readonly DispatcherTimer _clockTick;
        readonly SortedSet<DateTime> _batchDates = new SortedSet<DateTime>();
        DateTime _date, _month;
        DateTime _summaryDate;
        MonthPlan _rollup;
        DayPlan _hoursPlan;
        bool _hoursUseSaved;
        DayRecord _draft, _pickedRecord;
        bool _untilRejected;
        int _editing = -1;
        bool _loading, _dirty, _inputDirty, _saving;
        TextBlock _monthTitle, _pickedTitle, _summary, _projection, _notice, _preview, _error;
        TextBlock _hoursTitle, _hoursBody;
        UniformGrid _days;
        ComboBox _kind, _preset, _pay;
        TextBox _start, _end, _deduction;
        DatePicker _until;
        ListBox _periods;
        Button _stage, _remove, _save, _reset, _reloadDay;
        FrameworkElement _leaveArea, _times, _amountRow;
        bool _batchMode;
        FrameworkElement _dayPane, _batchPane;
        StackPanel _batchEditor;
        WrapPanel _batchList;
        Button _batchToggle, _batchApply, _batchClear;
        ComboBox _batchKind;
        CheckBox _batchOverwrite;
        TextBlock _batchPreview, _batchNotice;

        public AttendanceWindow(MainWindow main, DateTime date)
        {
            _main = main; _book = main.Attendance;
            Title = "出勤月历 · " + main.Current.DisplayName;
            Icon = Ui.AppIconImage();
            Width = 840; MinWidth = 670;
            Height = Math.Min(720, SystemParameters.WorkArea.Height * 0.94);
            MinHeight = Math.Min(460, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = Ui.Cn; FontSize = 13;
            Background = Paper; UseLayoutRounding = true;
            Build();
            Pick(date);
            _clockTick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
            _clockTick.Tick += (s, e) =>
            {
                if (!IsVisible || WindowState == WindowState.Minimized) return;
                var now = _main.Now();
                RefreshTotals(now);
                if (!_batchMode) RefreshHours(now);
            };
            _clockTick.Start();
            Closing += (s, e) => { if (!CanDiscard()) e.Cancel = true; };
            Closed += (s, e) => _clockTick.Stop();
        }

        static TextBlock Text(string value, double size, Brush ink, bool bold = false)
        {
            return Ui.T(value, size, ink, bold ? FontWeights.SemiBold : FontWeights.Normal);
        }

        static Button ActionButton(string label, Action action, bool primary = false)
        {
            var b = new Button
            {
                Content = label, Foreground = primary ? Brushes.White : Ui.Ink, Background = primary ? Accent : White,
                BorderBrush = primary ? Accent : Line, BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 5, 0), MinHeight = 30,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            b.Click += (s, e) => action();
            return b;
        }

        static ComboBox Choice(params string[] labels)
        {
            var box = new ComboBox { MinHeight = 28, Padding = new Thickness(5, 2, 5, 2) };
            foreach (string label in labels) box.Items.Add(label);
            box.SelectedIndex = 0;
            return box;
        }

        static TextBox Input(double width)
        {
            return new TextBox { Width = width, MaxLength = 16, Padding = new Thickness(5, 4, 5, 4), MinHeight = 26 };
        }

        static StackPanel Row(params UIElement[] elements)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var element in elements) row.Children.Add(element);
            return row;
        }

        static void Add(StackPanel host, FrameworkElement child, double space = 7)
        {
            child.Margin = new Thickness(child.Margin.Left, space, child.Margin.Right, child.Margin.Bottom);
            host.Children.Add(child);
        }

        void Build()
        {
            var frame = new DockPanel { Margin = new Thickness(18) };
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            heading.Children.Add(Text("出勤月历", 27, Ui.Ink, true));
            Add(heading, Text("点选日期，补录请假或补班。记录仅保存在本机。", 13, Ui.Sub), 3);
            DockPanel.SetDock(heading, Dock.Top);
            frame.Children.Add(heading);

            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var calendar = new StackPanel { Margin = new Thickness(12) };
            var nav = new DockPanel { LastChildFill = true };
            var previous = ActionButton("‹", () => MoveMonth(-1)); previous.ToolTip = "上个月";
            var next = ActionButton("›", () => MoveMonth(1)); next.ToolTip = "下个月";
            var today = ActionButton("今天", () => Navigate(_main.Now().Date)); today.Margin = new Thickness(0);
            DockPanel.SetDock(previous, Dock.Left); DockPanel.SetDock(next, Dock.Left); DockPanel.SetDock(today, Dock.Right);
            nav.Children.Add(previous); nav.Children.Add(next); nav.Children.Add(today);
            _monthTitle = Text("", 17, Ui.Ink, true);
            _monthTitle.TextAlignment = TextAlignment.Center; _monthTitle.VerticalAlignment = VerticalAlignment.Center;
            nav.Children.Add(_monthTitle);
            calendar.Children.Add(nav);
            var week = new UniformGrid { Rows = 1, Columns = 7 };
            foreach (string label in new[] { "一", "二", "三", "四", "五", "六", "日" })
            {
                var t = Text(label, 12, Ui.Sub);
                t.TextAlignment = TextAlignment.Center;
                week.Children.Add(t);
            }
            Add(calendar, week, 11);
            _days = new UniformGrid { Rows = 6, Columns = 7 };
            Add(calendar, _days, 4);
            _batchToggle = ActionButton("多选日期 · 批量调休或补班", ToggleBatch);
            _batchToggle.Name = "ToggleBatchDates";
            _batchToggle.HorizontalAlignment = HorizontalAlignment.Left;
            Add(calendar, _batchToggle, 8);
            _summary = Text("", 17, Accent, true);
            Add(calendar, _summary, 11);
            _projection = Text("", 13, Ui.Sub);
            Add(calendar, _projection, 5);
            _notice = Text("", 11, Ui.Sub);
            Add(calendar, _notice, 6);

            var editor = new StackPanel { Margin = new Thickness(13, 10, 13, 13) };
            _pickedTitle = Text("", 18, Ui.Ink, true);
            editor.Children.Add(_pickedTitle);
            _reloadDay = ActionButton("当天记录已更新 · 重新载入", () => { if (CanDiscard()) Pick(_date); });
            _reloadDay.HorizontalAlignment = HorizontalAlignment.Left;
            _reloadDay.Visibility = Visibility.Collapsed;
            Add(editor, _reloadDay, 6);
            _hoursTitle = Text("", 12, Accent, true);
            _hoursBody = Text("", 12, Ui.Sub);
            _hoursBody.Margin = new Thickness(12, 4, 8, 8);
            var hours = new Expander { Header = _hoursTitle, Content = _hoursBody, Background = Paper,
                BorderBrush = Line, BorderThickness = new Thickness(1) };
            Add(editor, hours, 8);
            _kind = Choice("按每周排班", "确认出勤 / 休息日补班", "调休 / 全天不计薪");
            Add(editor, _kind);
            _leaveArea = BuildLeaveArea();
            Add(editor, _leaveArea, 10);
            _preview = Text("", 12, Accent);
            Add(editor, _preview, 11);
            Add(editor, Text("连续日期应用至（可留空；跳过已有记录）", 12, Ui.Sub), 10);
            _until = new DatePicker { SelectedDateFormat = DatePickerFormat.Short, MinHeight = 28,
                Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN") };
            _until.DateValidationError += (s, e) => { e.ThrowException = false; RejectRangeDate(); };
            _until.AddHandler(TextCompositionManager.PreviewTextInputEvent,
                new TextCompositionEventHandler((s, e) => _untilRejected = false), true);
            _until.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Back || e.Key == Key.Delete ||
                    (e.Key == Key.X && (Keyboard.Modifiers & ModifierKeys.Control) != 0)) _untilRejected = false;
            };
            DataObject.AddPastingHandler(_until, (s, e) => _untilRejected = false);
            var untilRow = new DockPanel();
            var clearUntil = ActionButton("清空", ClearRangeEnd);
            clearUntil.Margin = new Thickness(5, 0, 0, 0);
            DockPanel.SetDock(clearUntil, Dock.Right);
            untilRow.Children.Add(clearUntil);
            untilRow.Children.Add(_until);
            Add(editor, untilRow, 4);

            var actions = new StackPanel();
            _error = Text("", 12, Ui.Carrot);
            actions.Children.Add(_error);
            _save = ActionButton("保存记录", Save, true);
            _reset = ActionButton("清除当天", ResetDay);
            Add(actions, Row(_save, _reset), 5);
            var footer = new Border { Child = actions, Padding = new Thickness(13, 3, 13, 10), Background = White,
                BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0) };
            var dayPane = new DockPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            dayPane.Children.Add(footer);
            dayPane.Children.Add(Scroll(editor));
            _dayPane = dayPane;
            _batchPane = Scroll(BuildBatchEditor());
            _batchPane.Visibility = Visibility.Collapsed;

            var editorHost = new Grid();
            editorHost.Children.Add(_dayPane);
            editorHost.Children.Add(_batchPane);

            var left = Pane(Scroll(calendar));
            var right = Pane(editorHost);
            Grid.SetColumn(right, 2);
            columns.Children.Add(left); columns.Children.Add(right);
            frame.Children.Add(columns);
            Content = frame;
            _kind.SelectionChanged += (s, e) => { if (!_loading) { _dirty = true; EditorChanged(); } };
            _until.SelectedDateChanged += (s, e) =>
            {
                if (_loading || !_until.SelectedDate.HasValue) return;
                _untilRejected = false;
                _error.Text = "";
            };
        }

        void RejectRangeDate()
        {
            if (_loading) return;
            _untilRejected = true;
            _error.Text = "结束日期无效，请重新输入或清空。";
        }

        void ClearRangeEnd()
        {
            bool wasLoading = _loading;
            _loading = true;
            _until.SelectedDate = null;
            _until.Text = "";
            _loading = wasLoading;
            _untilRejected = false;
            _error.Text = "";
        }

        FrameworkElement BuildBatchEditor()
        {
            _batchEditor = new StackPanel { Margin = new Thickness(13, 10, 13, 13) };
            _batchEditor.Children.Add(Text("批量调休或补班", 18, Ui.Ink, true));
            Add(_batchEditor, Text("在左侧逐个点选日期，不用按住 Ctrl。再次点击可取消，翻月不会清空选择。", 12, Ui.Sub), 5);
            _batchKind = Choice("调休 / 全天不计薪", "补班 / 按班次计薪");
            Add(_batchEditor, _batchKind, 11);
            _batchPreview = Text("", 14, Accent, true);
            Add(_batchEditor, _batchPreview);
            _batchList = new WrapPanel();
            Add(_batchEditor, new ScrollViewer { Content = _batchList, MaxHeight = 164, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            _batchOverwrite = new CheckBox { Content = "覆盖已有出勤记录", ToolTip = "默认保留已有请假、调休和补班。勾选后会要求确认。" };
            _batchOverwrite.Click += (s, e) => RefreshBatch();
            Add(_batchEditor, _batchOverwrite, 11);
            Add(_batchEditor, Text("已有请假、调休或补班的日期默认跳过。", 12, Ui.Sub), 4);
            _batchApply = ActionButton("应用到所选日期", ApplyBatch, true);
            _batchApply.Name = "ApplySelectedDates";
            _batchClear = ActionButton("清空选择", () => { _batchDates.Clear(); RefreshDays(_main.Now().Date); RefreshBatch(); });
            Add(_batchEditor, Row(_batchApply, _batchClear), 12);
            _batchNotice = Text("", 12, Ui.Sub);
            Add(_batchEditor, _batchNotice);
            return _batchEditor;
        }

        static Border Pane(UIElement child)
        {
            return new Border
            {
                Background = White, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Child = child
            };
        }

        static ScrollViewer Scroll(UIElement child)
        {
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = child };
        }

        FrameworkElement BuildLeaveArea()
        {
            var box = new StackPanel();
            box.Children.Add(Text("请假时段", 13, Ui.Ink, true));
            _periods = new ListBox { MinHeight = 48, MaxHeight = 90, Background = Paper, BorderBrush = Line, Padding = new Thickness(2) };
            _periods.SelectionChanged += (s, e) => { if (!_loading) SelectPeriod(_periods.SelectedIndex); };
            Add(box, _periods, 4);
            _preset = Choice("全天", "前半班", "后半班", "自定义时段");
            Add(box, _preset, 6);
            _start = Input(75); _end = Input(75);
            var to = Text(" 至 ", 13, Ui.Sub); to.VerticalAlignment = VerticalAlignment.Center;
            _times = Row(_start, to, _end);
            Add(box, _times, 5);
            _pay = Choice("不计薪", "带薪", "自填扣款（不另外扣时薪）");
            Add(box, _pay, 5);
            _deduction = Input(99);
            var amount = Text("扣款额  ", 13, Ui.Sub); amount.VerticalAlignment = VerticalAlignment.Center;
            _amountRow = Row(amount, _deduction);
            Add(box, _amountRow, 5);
            _stage = ActionButton("添加时段", Stage);
            _remove = ActionButton("删除所选", RemovePeriod);
            var newEntry = ActionButton("新时段", () => SelectPeriod(-1));
            Add(box, Row(_stage, _remove, newEntry), 6);
            _preset.SelectionChanged += (s, e) => InputChanged();
            _pay.SelectionChanged += (s, e) => InputChanged();
            _start.TextChanged += (s, e) => InputChanged();
            _end.TextChanged += (s, e) => InputChanged();
            _deduction.TextChanged += (s, e) => InputChanged();
            return box;
        }

        void Navigate(DateTime date)
        {
            if (_batchMode)
            {
                var month = new DateTime(date.Year, date.Month, 1);
                if (_month != month) { _month = month; RefreshDisplay(); }
                return;
            }
            if (date.Date == _date || !CanDiscard()) return;
            Pick(date);
        }

        void MoveMonth(int offset)
        {
            DateTime month = _month.AddMonths(offset);
            if (month.Year >= 1900 && month.Year <= 2099) Navigate(month);
        }

        bool CanDiscard()
        {
            return !_dirty && !_inputDirty || MessageBox.Show(this, "这一天还有未保存的更改。放弃更改？",
                "未保存", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
        }

        void ToggleBatch()
        {
            if (_batchMode)
            {
                _batchMode = false;
                _batchDates.Clear();
                _batchPane.Visibility = Visibility.Collapsed;
                _dayPane.Visibility = Visibility.Visible;
                _batchToggle.Content = "多选日期 · 批量调休或补班";
                Pick(_date.Year == _month.Year && _date.Month == _month.Month ? _date : _month);
                return;
            }

            if (!CanDiscard()) return;
            bool work = _kind.SelectedIndex == (int)DayOverride.Work;
            Pick(_date);
            _batchMode = true;
            _batchKind.SelectedIndex = work ? 1 : 0;
            _batchOverwrite.IsChecked = false;
            _batchPane.Visibility = Visibility.Visible;
            _dayPane.Visibility = Visibility.Collapsed;
            _batchToggle.Content = "退出多选 · 返回单日编辑";
            RefreshDisplay();
        }

        List<DateTime> BatchTargets(out int existing)
        {
            existing = 0;
            var result = new List<DateTime>();
            bool overwrite = _batchOverwrite.IsChecked == true;
            foreach (var date in _batchDates)
            {
                if (_book.Has(date))
                {
                    existing++;
                    if (!overwrite) continue;
                }
                result.Add(date);
            }
            return result;
        }

        void RefreshBatch()
        {
            int existing;
            var targets = BatchTargets(out existing);
            int skipped = _batchDates.Count - targets.Count;
            _batchPreview.Text = "已选 " + _batchDates.Count + " 天 · 将应用 " + targets.Count + " 天" +
                (skipped > 0 ? " · 跳过 " + skipped + " 天" : existing > 0 ? " · 覆盖 " + existing + " 天" : "");
            _batchList.Children.Clear();
            foreach (var date in _batchDates)
            {
                var chosen = date;
                var remove = ActionButton(chosen.ToString("yyyy-MM-dd", Invariant) + " ×", () =>
                {
                    _batchDates.Remove(chosen);
                    RefreshDays(_main.Now().Date);
                    RefreshBatch();
                });
                remove.Margin = new Thickness(0, 0, 5, 4);
                remove.ToolTip = _book.Has(chosen) ? "已有记录；点击取消选择" : "点击取消选择";
                _batchList.Children.Add(remove);
            }
            _batchApply.IsEnabled = targets.Count > 0 && _book.LoadError == null && !_saving;
            _batchClear.IsEnabled = _batchDates.Count > 0;
            _batchNotice.Text = _book.LoadError ?? "";
        }

        void ApplyBatch()
        {
            if (!_batchMode || _saving || _book.LoadError != null) return;
            int existing;
            var dates = BatchTargets(out existing);
            if (dates.Count == 0) return;
            var kind = _batchKind.SelectedIndex == 1 ? DayOverride.Work : DayOverride.Rest;
            string type = kind == DayOverride.Work ? "补班" : "调休";
            int skipped = _batchDates.Count - dates.Count;
            if (existing > 0 && _batchOverwrite.IsChecked == true && MessageBox.Show(this,
                "确定对 " + dates.Count + " 天应用「" + type + "」？其中 " + existing + " 天的已有记录将被整天替换。",
                "覆盖已有出勤", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            try
            {
                _saving = true;
                _main.SaveAttendance(dates, new DayRecord { Kind = kind });
                _batchDates.Clear();
                RefreshDisplay();
                _batchNotice.Text = "已设置 " + dates.Count + " 天" + type + "。" +
                    (skipped > 0 ? "跳过 " + skipped + " 天已有记录。" : "");
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)) throw;
                _batchNotice.Text = "未保存：" + e.Message;
            }
            finally { _saving = false; }
        }

        void Pick(DateTime date)
        {
            _date = date.Date;
            _month = new DateTime(date.Year, date.Month, 1);
            _pickedRecord = _book.Read(_date);
            _draft = _book.Edit(_date);
            _dirty = _inputDirty = false;
            _loading = true;
            _pickedTitle.Text = _date.ToString("M月d日") + " · " + new[] { "周日", "周一", "周二", "周三", "周四", "周五", "周六" }[(int)_date.DayOfWeek];
            _kind.SelectedIndex = (int)_draft.Kind;
            ClearRangeEnd();
            _until.DisplayDateStart = _date;
            _until.DisplayDateEnd = _date.AddDays(365);
            _until.DisplayDate = _date;
            _loading = false;
            RefreshPeriods();
            EditPeriod(-1);
            RefreshDisplay();
        }

        public void RefreshDisplay()
        {
            if (_draft == null) return;
            if (!_batchMode && !_saving && !_dirty && !_inputDirty && SavedRecordChanged())
            {
                Pick(_date);
                return;
            }
            var now = _main.Now();
            _monthTitle.Text = _month.ToString("yyyy 年 M 月");
            _rollup = null;
            RefreshTotals(now);
            RefreshDays(now.Date);
            if (_batchMode) { RefreshBatch(); return; }
            RefreshPeriods();
            EditorChanged();
        }

        void RefreshTotals(DateTime now)
        {
            bool newDay = _summaryDate != now.Date;
            if (_rollup == null || newDay)
            {
                _summaryDate = now.Date;
                _rollup = new MonthPlan(_main.Schedule, _book, _month, now.Date);
                _projection.Text = "本月预计  " + Money(_rollup.Projected);
                _notice.Text = _book.LoadError ??
                    ("已过且无记录的 " + _rollup.EstimatedDays + " 个排班日按满勤估算；使用当前薪资和排班，不含加班。");
                if (newDay) RefreshDays(now.Date);
            }
            var today = _rollup.HasToday ? _main.Schedule.Plan(now.Date, _book.Read(now.Date)).At(now) : null;
            _summary.Text = (_rollup.HasToday ? "截至今天  " : "截至当前日期  ") + Money(_rollup.ToDate(today));
        }

        public void RefreshPrivacy()
        {
            if (_draft == null) return;
            if (!_main.Current.Masked && !_inputDirty && _editing >= 0 && _draft.Leaves[_editing].Pay == LeavePay.Fixed)
            {
                _loading = true;
                _deduction.Text = _draft.Leaves[_editing].Deduction.ToString("0.##", Invariant);
                _loading = false;
            }
            RefreshDisplay();
        }

        void RefreshDays(DateTime today)
        {
            _days.Children.Clear();
            var start = _month.AddDays(-(((int)_month.DayOfWeek + 6) % 7));
            for (int i = 0; i < 42; i++)
            {
                DateTime date = start.AddDays(i);
                if (date.Month != _month.Month) { _days.Children.Add(new Border()); continue; }
                DayRecord record = _book.Read(date);
                bool scheduled = _main.Schedule.IsScheduled(date);
                string tag = record != null && record.Leaves.Count > 0 ? (record.Kind == DayOverride.Work ? "补 / 假" : "请假")
                    : record != null && record.Kind == DayOverride.Work ? (scheduled ? "出勤" : "补班")
                    : record != null && record.Kind == DayOverride.Rest ? "调休" : scheduled ? "" : "休";
                var contents = new StackPanel();
                var day = Text(date.Day.ToString(), 13, Ui.Ink);
                day.TextAlignment = TextAlignment.Center;
                contents.Children.Add(day);
                var mark = Text(tag, 10, tag == "休" ? Ui.Gray : Accent);
                mark.TextAlignment = TextAlignment.Center;
                contents.Children.Add(mark);
                var button = new Button
                {
                    Content = contents, MinHeight = 38, Margin = new Thickness(1), Padding = new Thickness(0),
                    Cursor = System.Windows.Input.Cursors.Hand, Tag = date
                };
                PaintDay(button, day, date, today, tag);
                button.Click += (s, e) =>
                {
                    if (!_batchMode) { Navigate(date); return; }
                    if (!_batchDates.Remove(date)) _batchDates.Add(date);
                    PaintDay(button, day, date, _main.Now().Date, tag);
                    RefreshBatch();
                };
                _days.Children.Add(button);
            }
        }

        void PaintDay(Button button, TextBlock day, DateTime date, DateTime today, string tag)
        {
            bool selected = _batchMode ? _batchDates.Contains(date) : date == _date;
            day.Text = date.Day.ToString() + (_batchMode && selected ? " ✓" : "");
            day.Foreground = date == today || selected ? Accent : Ui.Ink;
            day.FontWeight = date == today || selected ? FontWeights.SemiBold : FontWeights.Normal;
            button.Background = selected ? Selected : White;
            button.BorderBrush = date == today || selected ? Accent : Line;
            System.Windows.Automation.AutomationProperties.SetName(button,
                date.ToString("yyyy-MM-dd", Invariant) + " " + tag + (selected ? " 已选中" : ""));
        }

        void RefreshPeriods()
        {
            bool previous = _loading;
            _loading = true;
            _periods.Items.Clear();
            foreach (var leave in _draft.Leaves)
            {
                string type = leave.Pay == LeavePay.Unpaid ? "不计薪" : leave.Pay == LeavePay.Paid ? "带薪" : "扣款 " + Money(leave.Deduction);
                _periods.Items.Add(FormatTime(leave.Start) + " 至 " + FormatTime(leave.End) + "  ·  " + type);
            }
            _periods.SelectedIndex = _editing >= _periods.Items.Count ? -1 : _editing;
            _loading = previous;
        }

        void EditPeriod(int index)
        {
            if (index >= _draft.Leaves.Count) index = -1;
            _loading = true;
            _editing = index;
            _inputDirty = false;
            _periods.SelectedIndex = index;
            var item = index < 0 ? null : _draft.Leaves[index];
            _preset.SelectedIndex = item == null || (item.Start == 0 && item.End == 1440) ? 0 : 3;
            _pay.SelectedIndex = item == null ? 0 : (int)item.Pay;
            _start.Text = FormatTime(item == null ? _main.Schedule.Start : item.Start);
            _end.Text = FormatTime(item == null ? _main.Schedule.End : item.End);
            _deduction.Text = item == null || _main.Current.Masked || item.Pay != LeavePay.Fixed ? "" : item.Deduction.ToString("0.##", Invariant);
            _loading = false;
            EditorChanged();
        }

        void SelectPeriod(int index)
        {
            if (_inputDirty && MessageBox.Show(this, "当前时段还有未保存的修改。放弃修改？", "编辑时段",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            {
                _loading = true;
                _periods.SelectedIndex = _editing;
                _loading = false;
                return;
            }
            EditPeriod(index);
        }

        void InputChanged()
        {
            if (_loading || _draft == null) return;
            _inputDirty = true;
            EditorChanged();
        }

        bool SavedRecordChanged() { return !ReferenceEquals(_pickedRecord, _book.Read(_date)); }

        void EditorChanged()
        {
            bool rest = _kind.SelectedIndex == (int)DayOverride.Rest;
            _leaveArea.Visibility = rest ? Visibility.Collapsed : Visibility.Visible;
            _times.Visibility = _preset.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
            _amountRow.Visibility = _pay.SelectedIndex == (int)LeavePay.Fixed && !_main.Current.Masked ? Visibility.Visible : Visibility.Collapsed;
            _stage.Content = _editing < 0 ? "添加时段" : "更新时段";
            _remove.IsEnabled = _editing >= 0;
            bool changed = !_saving && SavedRecordChanged();
            _reloadDay.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
            _save.IsEnabled = !changed && _book.LoadError == null;
            _reset.IsEnabled = !changed && _book.LoadError == null && _book.Has(_date);
            if (!_untilRejected) _error.Text = "";
            try { SetPreview(Candidate(_inputDirty)); }
            catch (InvalidDataException e)
            {
                _preview.Text = e.Message;
                _hoursUseSaved = true;
                _hoursPlan = _main.Schedule.Plan(_date, _book.Read(_date));
                RefreshHours(_main.Now());
            }
        }

        DayRecord Candidate(bool includeInput)
        {
            var result = _draft.Copy();
            result.Kind = (DayOverride)Math.Max(0, _kind.SelectedIndex);
            if (result.Kind == DayOverride.Rest) result.Leaves.Clear();
            else if (includeInput) WriteInput(result);
            result.Validate();
            return result;
        }

        void WriteInput(DayRecord record)
        {
            var shift = _main.Schedule;
            var period = new LeavePeriod { Start = 0, End = 1440, Pay = (LeavePay)Math.Max(0, _pay.SelectedIndex) };
            if (_preset.SelectedIndex == 1) { period.Start = shift.Start; period.End = shift.SplitShift(); }
            if (_preset.SelectedIndex == 2) { period.Start = shift.SplitShift(); period.End = shift.End; }
            if (_preset.SelectedIndex == 3 && (!TryTime(_start.Text, false, out period.Start) || !TryTime(_end.Text, true, out period.End)))
                throw new InvalidDataException("请填写有效的 24 小时时间，例如 14:00 至 16:30。");
            if (period.Start >= period.End) throw new InvalidDataException("请假结束时间必须晚于开始时间。");
            if (shift.PaidBetween(period.Start * 60, period.End * 60) <= 0)
                throw new InvalidDataException("所选时段没有覆盖计薪工时，请检查班次和午休。");
            if (period.Pay == LeavePay.Fixed)
            {
                if (_main.Current.Masked)
                {
                    if (_editing < 0 || _draft.Leaves[_editing].Pay != LeavePay.Fixed)
                        throw new InvalidDataException("请先关闭防窥，再填写扣款金额。");
                    period.Deduction = _draft.Leaves[_editing].Deduction;
                }
                else if (!decimal.TryParse(_deduction.Text.Trim(), NumberStyles.AllowDecimalPoint, Invariant, out period.Deduction) ||
                    period.Deduction <= 0 || period.Deduction > 1000000000m || decimal.Round(period.Deduction, 2) != period.Deduction)
                    throw new InvalidDataException("请输入大于零的扣款金额，最多两位小数。");
            }
            if (_editing < 0) record.Leaves.Add(period);
            else record.Leaves[_editing] = period;
        }

        static bool TryTime(string text, bool end, out int minutes)
        {
            if (end && text.Trim().Replace('：', ':') == "24:00") { minutes = 1440; return true; }
            TimeSpan t;
            minutes = 0;
            if (!AppSettings.TryParseTime(text, out t)) return false;
            minutes = (int)t.TotalMinutes;
            return true;
        }

        static string FormatTime(int minutes) { return (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00"); }

        void Stage()
        {
            try
            {
                _draft = Candidate(true);
                _dirty = true;
                EditPeriod(-1);
                RefreshPeriods();
            }
            catch (InvalidDataException e) { _error.Text = e.Message; }
        }

        void RemovePeriod()
        {
            if (_editing < 0) return;
            _draft.Leaves.RemoveAt(_editing);
            _dirty = true;
            EditPeriod(-1);
            RefreshPeriods();
        }

        string Money(decimal value) { return _main.Current.Masked ? "****" : _main.Current.Currency + value.ToString("N2"); }

        void SetPreview(DayRecord record)
        {
            var shift = _main.Schedule;
            var baseline = shift.Plan(_date, null);
            var result = shift.Plan(_date, record);
            decimal change = result.FullPay - baseline.FullPay;
            _preview.Text = "当天预计  " + Money(result.FullPay) +
                (change != 0 && !_main.Current.Masked ? "\n较默认排班 " + (change > 0 ? "+" : "−") + Money(Math.Abs(change)) : "");
            _hoursUseSaved = false;
            _hoursPlan = result;
            RefreshHours(_main.Now());
        }

        static string Hours(double seconds)
        {
            int minutes = (int)Math.Floor(Math.Max(0, seconds) / 60);
            if (minutes == 0 && seconds > 0) return "不足 1 分钟";
            if (minutes < 60) return minutes + " 分钟";
            return (minutes / 60) + " 小时" + (minutes % 60 == 0 ? "" : " " + (minutes % 60) + " 分钟");
        }

        void RefreshHours(DateTime now)
        {
            var plan = _hoursPlan;
            if (plan == null) return;
            var live = plan.Date == now.Date ? plan.At(now) : null;
            string time = live != null ? "已计薪 " + Hours(live.PaidElapsed)
                : (plan.Date > now.Date ? "预计计薪 " : "常规计薪 ") + Hours(plan.PaidSeconds);
            _hoursTitle.Text = "工时明细 · " + time;
            var lines = new List<string>();
            if (plan.IsWorkDay)
            {
                var shift = _main.Schedule;
                lines.Add("班次 " + FormatTime(shift.Start) + " 至 " + FormatTime(shift.End));
                if (shift.LunchEnd > shift.LunchStart)
                    lines.Add("午休 " + FormatTime(shift.LunchStart) + " 至 " + FormatTime(shift.LunchEnd) + "（不计薪）");
                lines.Add("排班计薪 " + Hours(shift.PaidBetween(0, 86400)));
                if (plan.LeaveSeconds > 0)
                {
                    lines.Add("请假覆盖 " + Hours(plan.LeaveSeconds) + " 排班计薪时段");
                    if (plan.UnpaidSeconds > 0) lines.Add("不计薪请假 " + Hours(plan.UnpaidSeconds) + "（不重复扣午休）");
                }
                lines.Add("常规应计薪 " + Hours(plan.PaidSeconds));
                if (live != null && live.OvertimeSeconds > 0)
                    lines.Add("今日加班 " + Hours(live.OvertimeSeconds) + "（不计入常规工时）");
            }
            else lines.Add("当天没有计薪班次。");
            if (_hoursUseSaved) lines.Add("当前输入无效，显示已保存记录。");
            else if (_dirty || _inputDirty) lines.Add("按当前编辑预览，尚未保存。");
            if (plan.Date < now.Date && plan.IsWorkDay) lines.Add("历史工时按排班和出勤记录估算，不是实际打卡。");
            _hoursBody.Text = string.Join("\n", lines);
        }

        void Save()
        {
            if (_saving) return;
            if (SavedRecordChanged()) { _error.Text = "当天记录已更新，重新载入后再编辑。"; return; }
            if (_untilRejected) { RejectRangeDate(); return; }
            try
            {
                var record = Candidate(_inputDirty);
                if (!string.IsNullOrWhiteSpace(_until.Text) && !_until.SelectedDate.HasValue)
                    throw new InvalidDataException("批量结束日期无效。");
                DateTime end = _until.SelectedDate ?? _date;
                if (end < _date || (end - _date).TotalDays > 365) throw new InvalidDataException("批量范围须在选中日后的 365 天内。");
                bool range = end > _date;
                if (range && record.IsEmpty) throw new InvalidDataException("没有可批量应用的内容。请添加请假时段，或选择调休或补班。");
                var dates = new List<DateTime>();
                int skipped = 0;
                for (var day = _date; day <= end; day = day.AddDays(1))
                {
                    if (record.Leaves.Count > 0 && !_main.Schedule.IsWorkDay(day, record)) continue;
                    if (range && _book.Has(day)) { skipped++; continue; }
                    dates.Add(day);
                }
                if (dates.Count == 0 && skipped > 0) throw new InvalidDataException("可应用的日期均已有记录，未改动任何日期。");
                if (dates.Count == 0) throw new InvalidDataException("所选日期没有排班；如需在休息日计薪，请先标记补班。");
                if (range && MessageBox.Show(this, "将应用到 " + dates.Count + " 天；另外跳过 " + skipped +
                    " 天已有记录。请假只应用于排班日。继续？", "连续日期应用",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                _saving = true;
                _main.SaveAttendance(dates, record);
                Pick(_date);
                _error.Text = "已保存 " + dates.Count + " 天。";
            }
            catch (Exception e)
            {
                if (!(e is InvalidDataException || e is IOException || e is UnauthorizedAccessException)) throw;
                _error.Text = "未保存：" + e.Message;
            }
            finally { _saving = false; }
        }

        void ResetDay()
        {
            if (SavedRecordChanged()) { _error.Text = "当天记录已更新，请先重新载入。"; return; }
            if (MessageBox.Show(this, "清除 " + _date.ToString("M月d日") + " 的记录并恢复默认排班？", "清除当天",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            try { _main.SaveAttendance(new[] { _date }, new DayRecord()); Pick(_date); _error.Text = "已恢复默认排班。"; }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                _error.Text = "未保存：" + e.Message;
            }
        }
    }
}
