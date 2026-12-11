using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace NiuMa
{
    public class SettingsWindow : Window
    {
        readonly AppSettings _s;
        readonly MainWindow _main;
        TextBox _name, _amount, _monthDays, _start, _end, _lunchS, _lunchE, _currency, _otRate, _payDay, _wish, _quotes, _bgPath;
        ComboBox _mode, _decimals, _edge, _bottomEdge, _monthlyWish;
        CheckBox _lunch, _topmost, _odometer, _overtime, _notify, _autostart;
        CheckBox _dailyWish, _monthWish, _progress, _monthSummary, _earningRate, _payday, _saying;
        CheckBox[] _days = new CheckBox[7];
        Slider _bgOp, _panelOp, _winOp, _scale;
        TextBlock _error, _preview;
        bool _ready, _resetSize;
        string _registeredStartup;

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = AppSettings.PreviewId;

        public SettingsWindow(AppSettings s, MainWindow main)
        {
            _s = s; _main = main;
            Title = "设置 - " + s.DisplayName;
            Icon = Ui.AppIconImage();
            Width = 520;
            Height = Math.Min(760, SystemParameters.WorkArea.Height * 0.9);
            MinWidth = 440; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = Ui.Cn;
            FontSize = 13;
            Background = Ui.B("#F7F3E6");
            UseLayoutRounding = true;
            Build();
            PreviewKeyDown += (o, e) =>
            {
                if (e.Key != Key.Escape) return;
                var combo = Keyboard.FocusedElement as ComboBox;
                if (combo != null && combo.IsDropDownOpen) return;
                e.Handled = true;
                Close();
            };
            _ready = true;
            RefreshPrivacy();
        }

        TextBox Box(string text, double width = double.NaN)
        {
            var t = new TextBox { Text = text, Width = width, Padding = new Thickness(4, 3, 4, 3), VerticalContentAlignment = VerticalAlignment.Center };
            t.TextChanged += (o, e) => Changed();
            return t;
        }

        CheckBox Check(string text, bool value)
        {
            var c = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            c.Click += (o, e) => Changed();
            return c;
        }

        Slider MakeSlider(double min, double max, double value, string fmt, Panel host)
        {
            var label = Ui.T("", 12, Ui.Sub, null, Ui.Num);
            label.Width = 46; label.TextAlignment = TextAlignment.Right; label.VerticalAlignment = VerticalAlignment.Center;
            var sl = new Slider { Minimum = min, Maximum = max, Value = value, Width = 220, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
            Action upd = () => label.Text = sl.Value.ToString(fmt);
            upd();
            sl.ValueChanged += (o, e) => { upd(); Changed(); };
            host.Children.Add(sl);
            host.Children.Add(label);
            return sl;
        }

        Grid _grid;
        int _row;

        void Section(string title)
        {
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var t = Ui.T(title, 14, Ui.Ink, FontWeights.Bold);
            t.Margin = new Thickness(0, _row == 0 ? 0 : 16, 0, 6);
            Grid.SetRow(t, _row); Grid.SetColumnSpan(t, 2);
            _grid.Children.Add(t);
            _row++;
        }

        void Row(string label, UIElement control, string hint = null)
        {
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Ui.T(label, 13, Ui.Sub);
            l.VerticalAlignment = VerticalAlignment.Center;
            l.Margin = new Thickness(0, 4, 12, 4);
            Grid.SetRow(l, _row);
            _grid.Children.Add(l);
            UIElement c = control;
            if (hint != null)
            {
                var sp = new StackPanel();
                sp.Children.Add(control);
                var h = Ui.T(hint, 11, Ui.Gray);
                h.Margin = new Thickness(0, 2, 0, 0);
                sp.Children.Add(h);
                c = sp;
            }
            ((FrameworkElement)c).Margin = new Thickness(0, 4, 0, 4);
            Grid.SetRow(c, _row); Grid.SetColumn(c, 1);
            _grid.Children.Add(c);
            _row++;
        }

        static StackPanel H(params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var i in items) sp.Children.Add(i);
            return sp;
        }

        static TextBlock L(string s)
        {
            var t = Ui.T(s, 13, Ui.Sub);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(6, 0, 6, 0);
            return t;
        }

        static string D(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        void Build()
        {
            _grid = new Grid { Margin = new Thickness(20, 16, 20, 16) };
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Section("基本");
            _name = Box(_s.DisplayName);
            Row("软件名称", _name, "显示在窗口标题、托盘和战报里");

            Section("薪资");
            _mode = new ComboBox { Width = 90 };
            _mode.Items.Add("日薪"); _mode.Items.Add("月薪");
            _mode.SelectedIndex = _s.SalaryMode == 1 ? 1 : 0;
            _mode.SelectionChanged += (o, e) => Changed();
            _amount = Box(D(_s.Amount), 110);
            _currency = Box(_s.Currency, 40);
            Row("薪资", H(_mode, L(""), _amount, L("货币符号"), _currency));
            _monthDays = Box(D(_s.MonthDays), 70);
            Row("月计薪天数", H(_monthDays, L("天")), "月薪模式下按此设置换算日薪，默认 21.75 天");
            _preview = Ui.T("", 12, Ui.Blue);
            Row("换算", _preview);

            Section("上班时间");
            _start = Box(_s.StartTime, 70);
            _end = Box(_s.EndTime, 70);
            Row("上下班", H(_start, L("至"), _end), "24 小时制，例如 10:00 / 19:00。本版仅支持同一天内的班次");
            _lunch = Check("扣除午休（午休不计薪）", _s.LunchEnabled);
            _lunchS = Box(_s.LunchStart, 70);
            _lunchE = Box(_s.LunchEnd, 70);
            var lunchRow = new StackPanel();
            lunchRow.Children.Add(_lunch);
            var lr = H(_lunchS, L("至"), _lunchE);
            lr.Margin = new Thickness(0, 4, 0, 0);
            lunchRow.Children.Add(lr);
            Row("午休", lunchRow);
            var days = new WrapPanel();
            string[] names = { "日", "一", "二", "三", "四", "五", "六" };
            var set = _s.WorkDaySet();
            int[] order = { 1, 2, 3, 4, 5, 6, 0 };
            foreach (int d in order)
            {
                _days[d] = Check("周" + names[d], set[d]);
                _days[d].Margin = new Thickness(0, 2, 10, 2);
                days.Children.Add(_days[d]);
            }
            Row("工作日", days, "按日期请假或补班，请打开出勤月历");
            _overtime = Check("下班后继续计薪（加班）", _s.Overtime);
            _otRate = Box(D(_s.OvertimeRate), 50);
            Row("加班", H(_overtime, L("倍率"), _otRate));
            _payDay = Box(_s.PayDay.ToString(), 50);
            Row("发薪日", H(L("每月"), _payDay, L("号")));

            Section("悬浮窗显示内容");
            _dailyWish = Check("今日心愿", _s.ShowDailyWish);
            _monthWish = Check("本月心愿", _s.ShowMonthlyWish);
            _progress = Check("工时进度", _s.ShowProgress);
            _monthSummary = Check("本月累计", _s.ShowMonthSummary);
            _earningRate = Check("赚钱速度", _s.ShowEarningRate);
            _payday = Check("发薪倒计时", _s.ShowPayday);
            _saying = Check("语录", _s.ShowQuote);
            var modules = new WrapPanel();
            foreach (var option in new[] { _dailyWish, _monthWish, _progress, _monthSummary, _earningRate, _payday, _saying })
            {
                option.Margin = new Thickness(0, 3, 13, 3);
                modules.Children.Add(option);
            }
            Row("显示项目", modules, "完整模式按勾选项展示，出勤月历入口始终保留。迷你模式显示金额、状态和勾选的心愿反馈。");

            Section("显示");
            _decimals = new ComboBox { Width = 70 };
            for (int i = 2; i <= 6; i++) _decimals.Items.Add(i.ToString());
            _decimals.SelectedIndex = Math.Max(0, Math.Min(4, _s.Decimals - 2));
            _decimals.SelectionChanged += (o, e) => Changed();
            Row("小数位数", H(_decimals, L("位")));
            _odometer = Check("滚轮翻牌效果（关闭则为普通数字）", _s.Odometer);
            Row("数字样式", _odometer);
            _edge = new ComboBox { MinWidth = 168 };
            _edge.Items.Add("不吸附"); _edge.Items.Add("仅吸附"); _edge.Items.Add("贴边自动收起");
            _edge.SelectedIndex = Math.Max(0, Math.Min(2, _s.EdgeMode));
            _edge.SelectionChanged += (o, e) => Changed();
            Row("贴边方式", _edge, "仅吸附可直接拖走；自动收起时，点击小把手展开，或把它拖离边缘");
            _bottomEdge = new ComboBox { MinWidth = 168 };
            _bottomEdge.Items.Add("工作区底边（避开任务栏）"); _bottomEdge.Items.Add("屏幕最底边");
            _bottomEdge.SelectedIndex = _s.SnapToScreenBottom ? 1 : 0;
            _bottomEdge.SelectionChanged += (o, e) => Changed();
            Row("底部贴边位置", _bottomEdge, "仅影响底边。贴到屏幕底边时，仅吸附可能与任务栏重叠；自动收起时只有把手贴底，展开仍避开任务栏。");
            var p1 = new StackPanel { Orientation = Orientation.Horizontal };
            _bgOp = MakeSlider(0, 1, _s.BgOpacity, "P0", p1);
            Row("背景图透明度", p1);
            var p2 = new StackPanel { Orientation = Orientation.Horizontal };
            _panelOp = MakeSlider(0, 1, _s.PanelOpacity, "P0", p2);
            Row("信息卡底色", p2, "调低可以让背景图更透出来");
            var p3 = new StackPanel { Orientation = Orientation.Horizontal };
            _winOp = MakeSlider(0.2, 1, _s.WindowOpacity, "P0", p3);
            Row("整体透明度", p3);
            var p4 = new StackPanel { Orientation = Orientation.Horizontal };
            _scale = MakeSlider(0.5, 2.0, _s.UiZoom, "P0", p4);
            var autoBtn = new Button { Content = "重置 100%", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0) };
            autoBtn.Click += (o, e) => { _resetSize = true; _scale.Value = 1.0; };
            p4.Children.Add(autoBtn);
            Row("界面大小", p4, "可直接拖动挂件边缘。「重置 100%」保存后清除两种模式的手动尺寸。");
            _bgPath = Box(_s.BgPath);
            _bgPath.IsReadOnly = true;
            var pick = new Button { Content = "选择…", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
            pick.Click += (o, e) =>
            {
                var dlg = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*" };
                if (dlg.ShowDialog(this) == true) _bgPath.Text = dlg.FileName;
            };
            var reset = new Button { Content = "默认", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
            reset.Click += (o, e) => _bgPath.Text = "";
            var bgRow = new DockPanel();
            DockPanel.SetDock(reset, Dock.Right); DockPanel.SetDock(pick, Dock.Right);
            bgRow.Children.Add(reset); bgRow.Children.Add(pick); bgRow.Children.Add(_bgPath);
            Row("背景图片", bgRow, "留空使用内置背景");

            Section("其他");
            _topmost = Check("窗口始终置顶", _s.Topmost);
            _notify = Check("上下班时托盘提醒", _s.OffWorkNotify);
            _registeredStartup = ReadAutoStart();
            _autostart = Check("开机启动", _registeredStartup != null);
            var others = new WrapPanel();
            others.Children.Add(_topmost); others.Children.Add(_notify); others.Children.Add(_autostart);
            Row("选项", others, _registeredStartup != null && StartupNeedsUpdate(_registeredStartup, ExePath, true)
                ? "开机启动目前指向之前的 exe。保留勾选并保存后，将改为启动当前版本。" : null);
            _wish = Box(_s.Wishlist);
            _wish.AcceptsReturn = true; _wish.Height = 110; _wish.TextWrapping = TextWrapping.NoWrap;
            _wish.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Row("心愿单", _wish, "每行一个：名称=价格，例如「一次车票=300」。");
            _monthlyWish = new ComboBox { MinHeight = 28, MaxDropDownHeight = 220 };
            PopulateMonthlyWishes(_s.MonthlyWish);
            _monthlyWish.SelectionChanged += (o, e) => Changed();
            _wish.TextChanged += (o, e) => PopulateMonthlyWishes(SelectedMonthlyWish());
            Row("固定月度目标", _monthlyWish, "选一件大目标可一直追踪；不指定时自动展示本月已达到的最高价项目及下一目标。");
            _quotes = Box(_s.Quotes);
            _quotes.AcceptsReturn = true; _quotes.Height = 110; _quotes.TextWrapping = TextWrapping.Wrap;
            _quotes.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Row("鼓励语录", _quotes, "每行一句，每 10 分钟轮换，点击语录可手动换");
            var keys = Ui.T(MainWindow.ShowKey + " 显示/隐藏    " + MainWindow.MaskKey + " 防窥\n" +
                MainWindow.ThroughKey + " 鼠标穿透。双击空白切换迷你模式。", 12, Ui.Gray);
            Row("快捷键", keys);

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _grid };

            _error = Ui.T("", 12, Ui.Carrot);
            _error.VerticalAlignment = VerticalAlignment.Center;
            var ok = new Button { Content = "保存", Width = 84, Height = 30, IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
            ok.Click += (o, e) => Save();
            var cancel = new Button { Name = "CancelSettings", Content = "取消", Width = 84, Height = 30, Margin = new Thickness(8, 0, 0, 0) };
            cancel.Click += (o, e) => Close();
            var restore = new Button { Content = "恢复默认", Height = 30, Padding = new Thickness(10, 0, 10, 0) };
            restore.Click += (o, e) => RestoreDefaults();
            var bar = new DockPanel { Margin = new Thickness(20, 10, 20, 12), LastChildFill = true };
            DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(ok, Dock.Right); DockPanel.SetDock(restore, Dock.Left);
            bar.Children.Add(cancel); bar.Children.Add(ok); bar.Children.Add(restore);
            _error.Margin = new Thickness(10, 0, 0, 0);
            bar.Children.Add(_error);

            var root = new DockPanel();
            var barHost = new Border { Child = bar, BorderBrush = Ui.B("#1F000000"), BorderThickness = new Thickness(0, 1, 0, 0), Background = Ui.B("#EFE9D6") };
            DockPanel.SetDock(barHost, Dock.Bottom);
            root.Children.Add(barHost);
            root.Children.Add(scroll);
            Content = root;
            UpdatePreview();
        }
        static bool Num(TextBox t, out double v)
        {
            return double.TryParse(t.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        string SelectedMonthlyWish()
        {
            return _monthlyWish != null && _monthlyWish.SelectedIndex > 0 ? (string)_monthlyWish.SelectedItem : "";
        }

        void PopulateMonthlyWishes(string selected)
        {
            bool ready = _ready;
            _ready = false;
            _monthlyWish.Items.Clear();
            _monthlyWish.Items.Add("自动选择月度目标");
            int index = 0;
            foreach (var item in WishItem.Parse(_wish.Text))
            {
                int added = _monthlyWish.Items.Add(item.Name);
                if (item.Name == selected) index = added;
            }
            _monthlyWish.SelectedIndex = index;
            _ready = ready;
        }

        // 把界面上的值写入 target，返回错误信息（null 表示全部有效）
        string Collect(AppSettings t)
        {
            double v;
            TimeSpan ts, te;
            t.AppName = _name.Text.Trim().Length == 0 ? AppSettings.DefaultAppName : _name.Text.Trim();
            t.SalaryMode = _mode.SelectedIndex < 0 ? 0 : _mode.SelectedIndex;
            if (!Num(_amount, out v) || v < 0 || v > 1e9) return "薪资金额不正确";
            t.Amount = v;
            if (!Num(_monthDays, out v) || v < 1 || v > 31) return "月计薪天数应在 1~31 之间";
            t.MonthDays = v;
            t.Currency = _currency.Text.Trim();
            if (!AppSettings.TryParseTime(_start.Text, out ts) || !AppSettings.TryParseTime(_end.Text, out te)) return "上下班时间格式应为 HH:mm";
            if (te <= ts) return "下班时间须晚于上班时间（暂不支持跨午夜班次）";
            t.StartTime = ts.ToString(@"hh\:mm"); t.EndTime = te.ToString(@"hh\:mm");
            t.LunchEnabled = _lunch.IsChecked == true;
            TimeSpan ls, le;
            if (!AppSettings.TryParseTime(_lunchS.Text, out ls) || !AppSettings.TryParseTime(_lunchE.Text, out le))
            {
                if (t.LunchEnabled) return "午休时间格式应为 HH:mm";
            }
            else
            {
                if (t.LunchEnabled && (le <= ls || ls < ts || le > te || le - ls == te - ts)) return "午休必须在上班时段内，且不能覆盖整个班次";
                t.LunchStart = ls.ToString(@"hh\:mm"); t.LunchEnd = le.ToString(@"hh\:mm");
            }
            var days = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 7; i++) if (_days[i].IsChecked == true) days.Add(i.ToString());
            t.WorkDays = string.Join(",", days);
            t.Overtime = _overtime.IsChecked == true;
            if (!Num(_otRate, out v) || v < 0 || v > 10) return "加班倍率应在 0~10 之间";
            t.OvertimeRate = v;
            int pd;
            if (!int.TryParse(_payDay.Text.Trim(), out pd) || pd < 1 || pd > 31) return "发薪日应在 1~31 之间";
            t.PayDay = pd;
            t.Decimals = _decimals.SelectedIndex + 2;
            t.Odometer = _odometer.IsChecked == true;
            t.EdgeMode = _edge.SelectedIndex < 0 ? 1 : _edge.SelectedIndex;
            t.SnapToScreenBottom = _bottomEdge.SelectedIndex == 1;
            t.ShowDailyWish = _dailyWish.IsChecked == true;
            t.ShowMonthlyWish = _monthWish.IsChecked == true;
            t.ShowProgress = _progress.IsChecked == true;
            t.ShowMonthSummary = _monthSummary.IsChecked == true;
            t.ShowEarningRate = _earningRate.IsChecked == true;
            t.ShowPayday = _payday.IsChecked == true;
            t.ShowQuote = _saying.IsChecked == true;
            t.BgOpacity = Math.Round(_bgOp.Value, 2);
            t.PanelOpacity = Math.Round(_panelOp.Value, 2);
            t.WindowOpacity = Math.Round(_winOp.Value, 2);
            t.UiZoom = Math.Round(_scale.Value, 2);
            t.BgPath = _bgPath.Text.Trim();
            t.Topmost = _topmost.IsChecked == true;
            t.OffWorkNotify = _notify.IsChecked == true;
            t.Wishlist = _wish.Text.Replace("\r", "");
            t.MonthlyWish = SelectedMonthlyWish();
            t.Quotes = _quotes.Text.Replace("\r", "");
            return null;
        }

        void Changed()
        {
            if (!_ready) return;
            _error.Text = Collect(_s.Clone()) ?? "";
            UpdatePreview();
        }

        void UpdatePreview()
        {
            if (_preview == null) return;
            if (_main.Current.Masked) { _preview.Text = "防窥开启，金额隐藏"; return; }
            var tmp = _s.Clone();
            if (Collect(tmp) != null) { _preview.Text = ""; return; }
            double daily = tmp.DailyPay();
            double sec = Engine.PaidSecondsPerDay(tmp);
            double hourly = sec > 0 ? daily / sec * 3600 : 0;
            _preview.Text = "日薪 " + tmp.Currency + daily.ToString("F2") + "  ·  每天计薪 " + (sec / 3600).ToString("0.##") + " 小时  ·  时薪 " + tmp.Currency + hourly.ToString("F2") +
                "\n每秒 " + tmp.Currency + (sec > 0 ? daily / sec : 0).ToString("F6");
        }

        public void RefreshPrivacy()
        {
            _amount.Visibility = _main.Current.Masked ? Visibility.Hidden : Visibility.Visible;
            UpdatePreview();
        }

        void Save()
        {
            var err = Collect(_s);
            if (err != null) { _error.Text = err; return; }
            var keep = _main.Current;
            _s.Mini = keep.Mini; _s.Masked = keep.Masked; _s.ClickThrough = keep.ClickThrough;
            _s.DockEdge = keep.DockEdge; _s.DisplayDevice = keep.DisplayDevice; _s.EdgeAnchor = keep.EdgeAnchor;
            _s.NormalX = keep.NormalX; _s.NormalY = keep.NormalY;
            _s.FullWidth = _resetSize ? 0 : keep.FullWidth; _s.FullHeight = _resetSize ? 0 : keep.FullHeight;
            _s.MiniWidth = _resetSize ? 0 : keep.MiniWidth; _s.MiniHeight = _resetSize ? 0 : keep.MiniHeight;
            bool run = _autostart.IsChecked == true;
            if (!_main.ApplySettings(_s.Clone(), true)) { _error.Text = "设置未保存，请检查数据目录是否可写。"; return; }
            if (StartupNeedsUpdate(_registeredStartup, ExePath, run) && !SetAutoStart(run))
            {
                _error.Text = "其他设置已保存，但无法更新开机启动。";
                return;
            }
            Close();
        }

        void RestoreDefaults()
        {
            if (MessageBox.Show(this, "把所有设置恢复为默认值？（保存后生效）", "恢复默认", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            var d = new AppSettings();
            _resetSize = true;
            _ready = false;
            _name.Text = d.AppName; _mode.SelectedIndex = d.SalaryMode; _amount.Text = D(d.Amount); _currency.Text = d.Currency;
            _monthDays.Text = D(d.MonthDays); _start.Text = d.StartTime; _end.Text = d.EndTime;
            _lunch.IsChecked = d.LunchEnabled; _lunchS.Text = d.LunchStart; _lunchE.Text = d.LunchEnd;
            var set = d.WorkDaySet();
            for (int i = 0; i < 7; i++) _days[i].IsChecked = set[i];
            _overtime.IsChecked = d.Overtime; _otRate.Text = D(d.OvertimeRate); _payDay.Text = d.PayDay.ToString();
            _decimals.SelectedIndex = d.Decimals - 2; _odometer.IsChecked = d.Odometer;
            _edge.SelectedIndex = d.EdgeMode;
            _bottomEdge.SelectedIndex = d.SnapToScreenBottom ? 1 : 0;
            _dailyWish.IsChecked = d.ShowDailyWish; _monthWish.IsChecked = d.ShowMonthlyWish;
            _progress.IsChecked = d.ShowProgress; _monthSummary.IsChecked = d.ShowMonthSummary;
            _earningRate.IsChecked = d.ShowEarningRate; _payday.IsChecked = d.ShowPayday; _saying.IsChecked = d.ShowQuote;
            _bgOp.Value = d.BgOpacity; _panelOp.Value = d.PanelOpacity; _winOp.Value = d.WindowOpacity; _scale.Value = d.UiZoom;
            _bgPath.Text = d.BgPath; _topmost.IsChecked = d.Topmost; _notify.IsChecked = d.OffWorkNotify;
            _wish.Text = d.Wishlist; _quotes.Text = d.Quotes;
            PopulateMonthlyWishes(d.MonthlyWish);
            _ready = true;
            Changed();
        }

        static string ExePath { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }

        internal static bool StartupNeedsUpdate(string registered, string executable, bool on)
        {
            return on ? registered == null || !registered.Trim('"').Equals(executable, StringComparison.OrdinalIgnoreCase) : registered != null;
        }

        static string ReadAutoStart()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    var value = k == null ? null : k.GetValue(RunName) as string;
                    return string.IsNullOrWhiteSpace(value) ? null : value;
                }
            }
            catch { return null; }
        }

        static bool SetAutoStart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(RunName, "\"" + ExePath + "\"");
                    else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
                }
                return true;
            }
            catch { return false; }
        }
    }
}
