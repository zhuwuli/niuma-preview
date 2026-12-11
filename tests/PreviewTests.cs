using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NiuMa;

internal static class PreviewTests
{
    static readonly DateTime Monday = new DateTime(2026, 12, 7);
    static readonly DateTime Today = new DateTime(2026, 12, 9, 13, 0, 0);
    static int _checks;

    static void Check(bool condition, string name)
    {
        _checks++;
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS  " + name);
    }

    static void Money(double amount, double value, string name) { Check(Math.Abs(amount - value) < .00001, name + " (" + amount + ")"); }
    static T Field<T>(object obj, string name) { return (T)obj.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(obj); }
    static object Invoke(object obj, string name, params object[] args)
    {
        try { return obj.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(obj, args); }
        catch (TargetInvocationException e) { throw e.InnerException; }
    }

    static AppSettings Fixture()
    {
        return new AppSettings { Amount = 800, StartTime = "09:00", EndTime = "18:00", LunchEnabled = true,
            LunchStart = "12:00", LunchEnd = "13:00", Topmost = false, OffWorkNotify = false };
    }

    static LeavePeriod Period(int from, int until, LeavePay pay, decimal deduction = 0)
    {
        return new LeavePeriod { Start = from, End = until, Pay = pay, Deduction = deduction };
    }

    static void Core(string folder)
    {
        var settings = Fixture();
        var schedule = new WorkSchedule(settings);
        var record = new DayRecord();
        record.Leaves.Add(Period(11 * 60, 14 * 60, LeavePay.Unpaid));
        var day = schedule.Plan(Monday, record);
        Money(day.PaidSeconds / 3600, 6, "lunch isn't deducted twice");
        Check(day.FullPay == 600m, "partial unpaid leave");
        var duringLeave = day.At(Monday.AddHours(11.5));
        Money(duringLeave.Earned, 200, "earning pauses before lunch");
        Check(duringLeave.State == WorkState.Leave && duringLeave.Speed == 0, "unpaid leave state");
        Check(day.At(Monday.AddHours(12.5)).State == WorkState.Lunch, "lunch status during partial leave");
        Money(day.At(Monday.AddHours(15)).Earned, 300, "resumes after leave");
        Check(Engine.PaidProgressText(day.At(Monday.AddHours(15).AddSeconds(27))) == "已计薪 03:00:27 / 应计薪 06:00:00",
            "paid progress shows exact elapsed and scheduled time after unpaid leave and lunch");
        record.Leaves.Add(Period(16 * 60, 17 * 60, LeavePay.Fixed, 25));
        record.Leaves.Insert(0, Period(9 * 60, 10 * 60, LeavePay.Paid));
        var path = Path.Combine(folder, "attendance.db");
        var book = new AttendanceBook(path);
        book.Apply(new[] { Monday }, record);
        book.Apply(new[] { Monday.AddDays(-2) }, new DayRecord { Kind = DayOverride.Work });
        book.Apply(new[] { Monday.AddDays(1) }, new DayRecord { Kind = DayOverride.Rest });
        Check(File.Exists(path + ".bak"), "previous attendance data backed up on save");
        var reopened = new AttendanceBook(path);
        Check(reopened.LoadError == null && reopened.Edit(Monday).Leaves.Count == 3, "three leave periods reopen");
        Check(schedule.Plan(Monday, reopened.Read(Monday)).FullPay == 575m, "paid, unpaid and manual deductions combine");
        Check(schedule.Plan(Monday.AddDays(-2), reopened.Read(Monday.AddDays(-2))).FullPay == 800m, "Saturday work override");
        Check(schedule.Plan(Monday.AddDays(1), reopened.Read(Monday.AddDays(1))).FullPay == 0, "Tuesday rest override");
        var rollup = new MonthPlan(schedule, reopened, Today.Date, Today.Date);
        Check(rollup.Completed == 4575m && rollup.EstimatedDays == 4, "historical totals and estimate count");
        var current = schedule.Plan(Today.Date, null).At(Today);
        Check(rollup.ToDate(current) == 4875m && rollup.Projected == 18175m, "current and projected monthly pay are separate");
        var certainPast = new MonthPlan(schedule, reopened, Monday.AddMonths(-1), Today.Date);
        Check(!certainPast.HasToday && certainPast.ToDate(current) == certainPast.Projected, "closed month excludes today's live pay");
        var future = new MonthPlan(schedule, reopened, Monday.AddMonths(1), Today.Date);
        Check(!future.HasToday && future.ToDate(current) == 0 && future.Projected > 0, "future month has forecast but no accrued pay");

        var full = new DayRecord();
        full.Leaves.Add(Period(0, 1440, LeavePay.Paid));
        var paid = schedule.Plan(Monday, full);
        Check(paid.AllOnLeave && paid.FullPay == 800m, "fully paid leave");
        Check(paid.At(Monday.AddHours(12.5)).State == WorkState.Leave && paid.At(Monday.AddHours(12.5)).Speed == 0, "fully paid leave still honors unpaid lunch");
        full.Leaves[0].Pay = LeavePay.Unpaid;
        var unpaid = schedule.Plan(Monday, full);
        Check(unpaid.AllOnLeave && unpaid.FullPay == 0 && unpaid.PaidSeconds == 0, "full day unpaid leave");
        Check(schedule.SplitShift() == 14 * 60, "half shift splits billable time");
        settings.Overtime = true;
        var overtime = new WorkSchedule(settings).Plan(Monday, null).At(Monday.AddHours(19));
        Check(overtime.Earned > 800 && overtime.RegularEarned == 800, "overtime excluded from regular month totals");
        string rateText = Engine.EarningRateText(overtime, "¥");
        Check(rateText.Contains("/秒") && rateText.Contains("¥2.5/分钟") && rateText.Contains("¥150/小时"),
            "earnings rate shows seconds, minutes and overtime hourly rate");
        var paused = schedule.Plan(Monday, null).At(Monday.AddHours(12.5));
        Check(Engine.EarningRateText(paused, "¥").Contains("基准时薪 ¥100/小时"), "paused earnings still show the base hourly rate");

        var before = File.ReadAllText(path);
        var overlapping = new DayRecord();
        overlapping.Leaves.Add(Period(600, 700, LeavePay.Paid));
        overlapping.Leaves.Add(Period(650, 730, LeavePay.Unpaid));
        bool rejected = false;
        try { reopened.Apply(new[] { Monday }, overlapping); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected && before == File.ReadAllText(path), "overlap rejected without changing file");
        reopened.Apply(new[] { Monday, Monday.AddDays(1) }, new DayRecord());
        var cleared = new AttendanceBook(path);
        Check(!cleared.Has(Monday) && !cleared.Has(Monday.AddDays(1)) && cleared.Has(Monday.AddDays(-2)), "clear records without touching other dates");

        var badPath = Path.Combine(folder, "corrupt.db");
        File.WriteAllText(badPath, "bad table");
        var bad = new AttendanceBook(badPath);
        bool readOnly = false;
        try { bad.Apply(new[] { Monday }, full); }
        catch (IOException) { readOnly = true; }
        Check(bad.LoadError != null && readOnly && File.ReadAllText(badPath) == "bad table", "corrupt file never overwritten");

        var area = Rectangle.FromLTRB(-1900, -120, 0, 900);
        var size = new System.Drawing.Size(330, 180);
        var position = Placement.Position(area, size, Edge.Right, .95, 0, 0);
        Check(position.X == -330 && position.Y == 720, "right dock clamps to negative-coordinate monitor work area");
        Check(Placement.Position(area, size, Edge.Bottom, 0, 0, 0).Y == 720, "bottom dock leaves room for reserved area");
        Check(Placement.Nearest(new Rectangle(-1840, -120, 300, 170), area, 18) == Edge.Top, "snap detects nearest edge only");
        Check(Placement.Nearest(new Rectangle(-1710, 130, 300, 170), area, 18) == Edge.None, "drag away clears snap");
        var display = Rectangle.FromLTRB(-1920, -50, 0, 1030);
        var reserved = Rectangle.FromLTRB(-1860, -50, 0, 990);
        var atWork = new Rectangle(-1600, 830, 320, 160);
        var atBottom = new Rectangle(-1600, 870, 320, 160);
        var cursor = new System.Drawing.Point(-1400, 920);
        Check(!settings.SnapToScreenBottom && Placement.SnapEdge(atWork, reserved, display, cursor, 18, false) == Edge.Bottom &&
            Placement.SnapEdge(atWork, reserved, display, cursor, 18, true) == Edge.None &&
            Placement.SnapEdge(atBottom, reserved, display, cursor, 18, true) == Edge.Bottom,
            "bottom snap distinguishes work area from physical screen without changing the default");
        var baseRect = new Rectangle(100, 100, 300, 200);
        var limit = new Rectangle(0, 0, 800, 600);
        var min = new System.Drawing.Size(150, 100);
        var delta = new System.Drawing.Point(40, 25);
        Check(Placement.ResizeFrom(baseRect, limit, ResizeSides.Right, delta, min) == new Rectangle(100, 100, 340, 200) &&
            Placement.ResizeFrom(baseRect, limit, ResizeSides.Bottom, delta, min) == new Rectangle(100, 100, 300, 225),
            "dragging a single side changes only its own axis");
        Check(Placement.ResizeHit(new System.Windows.Point(2, 2), 300, 200, 8, Edge.None) == (ResizeSides.Left | ResizeSides.Top) &&
            Placement.ResizeHit(new System.Windows.Point(298, 198), 300, 200, 8, Edge.Bottom) == ResizeSides.Right &&
            Placement.ResizeFrom(baseRect, limit, ResizeSides.Left | ResizeSides.Top, delta, min) == new Rectangle(140, 125, 260, 175),
            "corner resizing keeps the opposite edges and avoids resizing the docked edge");
        Check(Placement.ResizeFrom(baseRect, limit, ResizeSides.Left | ResizeSides.Bottom, new System.Drawing.Point(999, 999), min) ==
            new Rectangle(250, 100, 150, 500), "resize is bounded by the minimum and monitor");
        Check(Placement.SnapEdge(new Rectangle(-1600, 1000, 320, 160), reserved, display,
            new System.Drawing.Point(-1400, 1029), 18, true) == Edge.Bottom,
            "release in the physical bottom band also catches an overshooting window edge");
        var targetArea = Placement.DockArea(reserved, display, Edge.Bottom, true);
        var bottom = Placement.Position(targetArea, size, Edge.Bottom, 0, 0, 0);
        Check(bottom.X == reserved.Left && bottom.Y + size.Height == display.Bottom &&
            Placement.DockArea(reserved, display, Edge.Left, true) == reserved &&
            Placement.DockArea(reserved, display, Edge.Right, true) == reserved &&
            Placement.DockArea(reserved, display, Edge.Top, true) == reserved,
            "physical option preserves lateral work area and other edges");
        var grip = Rectangle.FromLTRB(-1600, 1012, -1536, 1030);
        var lowerTaskbar = Rectangle.FromLTRB(-1920, 990, 0, 1030);
        Check(Placement.UncoveredBottom(reserved, display, grip, lowerTaskbar) == 990 &&
            Placement.UncoveredBottom(display, display, grip, lowerTaskbar) == 990 &&
            !Placement.UncoveredBottom(reserved, display, grip, Rectangle.Empty).HasValue,
            "taskbar occlusion yields a reachable edge even if an auto-hidden taskbar reserves no work area");
        Check(Placement.WithinOpenDock(atWork, grip, new System.Drawing.Point(-1570, 1025)) &&
            Placement.WithinOpenDock(atWork, grip, new System.Drawing.Point(-1570, 1000)) &&
            !Placement.WithinOpenDock(atWork, grip, new System.Drawing.Point(-1420, 1000)),
            "open dock stays awake across its taskbar gap but not elsewhere");
        var displayEdge = new Rectangle(0, 0, 1200, 800);
        Check(Placement.SnapEdge(new Rectangle(-55, 200, 300, 180), displayEdge, displayEdge, new System.Drawing.Point(2, 233), 18, false) == Edge.Left &&
            Placement.SnapEdge(new Rectangle(1070, 200, 300, 180), displayEdge, displayEdge, new System.Drawing.Point(1197, 233), 18, false) == Edge.Right,
            "left and right pointer drops can catch an overshooting window");
        Check(Placement.SnapEdge(new Rectangle(12, 0, 18, 64), displayEdge, displayEdge, new System.Drawing.Point(23, 25), 18, false, Edge.Left) == Edge.Left &&
            Placement.SnapEdge(new Rectangle(950, 230, 18, 64), displayEdge, displayEdge, new System.Drawing.Point(960, 240), 18, false, Edge.Right) == Edge.None,
            "side grip keeps its edge at a corner and detaches when dragged into the desktop");
        Check(AppSettings.Dir.EndsWith("NiuMaAttendancePreview", StringComparison.Ordinal) &&
            !AppSettings.FilePath.Contains("NiuMaTuoMinQi"), "settings path isolated from original");
        Check(settings.ShowDailyWish && settings.ShowMonthlyWish && settings.ShowProgress && settings.ShowMonthSummary &&
            !settings.ShowEarningRate && !settings.ShowPayday && !settings.ShowQuote, "new settings show essentials without optional details");
        string legacySettings = Path.Combine(folder, "fixture-settings.ini");
        File.WriteAllLines(legacySettings, new[] { "ShowEarningRate=True", "ShowPayday=True", "ShowQuote=False", "ShowMonthSummary=False",
            "AppName=自定义搬砖 · 试用版", "BgOpacity=NaN", "WindowOpacity=Infinity" });
        var loaded = AppSettings.LoadFrom(legacySettings);
        Check(loaded.ShowEarningRate && loaded.ShowPayday && !loaded.ShowQuote && !loaded.ShowMonthSummary,
            "saved display choices take precedence over new defaults");
        Check(loaded.AppName == "自定义搬砖 · 试用版" && loaded.DisplayName == "自定义搬砖" &&
            new AppSettings().DisplayName == "努力搬砖", "production branding keeps custom names without rewriting old settings");
        Check(loaded.BgOpacity == new AppSettings().BgOpacity && loaded.WindowOpacity == new AppSettings().WindowOpacity,
            "corrupt non-finite settings fall back to safe defaults");
        Check(SettingsWindow.StartupNeedsUpdate("\"C:\\apps\\old.exe\"", "C:\\apps\\new.exe", true) &&
            !SettingsWindow.StartupNeedsUpdate("\"C:\\Apps\\APP.exe\"", "c:\\apps\\app.exe", true) &&
            SettingsWindow.StartupNeedsUpdate("\"C:\\apps\\old.exe\"", "C:\\apps\\new.exe", false) &&
            !SettingsWindow.StartupNeedsUpdate(null, "C:\\apps\\new.exe", false), "startup follows the new exe only when saving a corresponding user choice");
        var wishes = WishItem.Parse("火车票＝300\n耳机=800\n笔记本=4800\n无效=NaN\n零元=0\n火车票=999");
        Check(wishes.Count == 3 && wishes[0].Price == 300m, "legacy wish syntax and full-width equals remain valid");
        var automatic = new RewardSnapshot(wishes, 300m, 2100m, "");
        Check(automatic.Today.Item.Name == "火车票" && automatic.Today.Count == 1 &&
            automatic.Month.Item.Name == "耳机" && automatic.Month.Count == 2 && automatic.NextMonth.Item.Name == "笔记本",
            "daily unlock and monthly multiples use the best affordable wish and show a next goal");
        var pinned = new RewardSnapshot(wishes, 300m, 2100m, "火车票");
        Check(pinned.Month.Count == 7 && pinned.NextMonth.Item == null, "pinned repeatable wish shows seven units");
        var longGoal = new RewardSnapshot(wishes, 70m, 2100m, "笔记本");
        Check(longGoal.Today.Count == 0 && longGoal.Month.Item.Name == "笔记本" && longGoal.Month.Count == 0 && longGoal.Month.Percent == 43,
            "large pinned goal stays visible before it is affordable");
        Check(new RewardSnapshot(wishes, 299.99m, 2399.99m, "耳机").Month.Count == 2 &&
            new RewardSnapshot(wishes, 299.99m, 2400m, "耳机").Month.Count == 3, "quantity increases only at a full unit");
        var removedWish = new RewardSnapshot(wishes, 0m, 2100m, "removed");
        Check(removedWish.Month.Item.Name == "耳机" && removedWish.Today.Item.Name == "火车票", "removed pinned wish falls back to auto");
    }

    static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => frame.Continue = false), DispatcherPriority.ApplicationIdle);
        Dispatcher.PushFrame(frame);
    }

    static Button FindButton(DependencyObject node, string name)
    {
        var match = node as Button;
        if (match != null && match.Name == name) return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var found = FindButton(VisualTreeHelper.GetChild(node, i), name);
            if (found != null) return found;
        }
        return null;
    }

    static void Click(Button button)
    {
        if (button == null || !button.IsEnabled) throw new InvalidOperationException("Expected an enabled button.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    }

    static Button DateButton(AttendanceWindow window, DateTime date)
    {
        foreach (UIElement child in Field<System.Windows.Controls.Primitives.UniformGrid>(window, "_days").Children)
        {
            var button = child as Button;
            if (button != null && button.Tag is DateTime && (DateTime)button.Tag == date.Date) return button;
        }
        return null;
    }

    static void Capture(Window window, string path)
    {
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        int width = Math.Max(1, (int)Math.Ceiling(content.ActualWidth));
        int height = Math.Max(1, (int)Math.Ceiling(content.ActualHeight));
        var output = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        output.Render(content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(output));
        using (var stream = File.Create(path)) png.Save(stream);
    }

    static void UiSmoke(string folder)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Exception failure = null;
        app.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { RunUiCases(folder); }
            catch (Exception e) { failure = e; app.Shutdown(1); }
        }), DispatcherPriority.Normal);
        app.Run();
        if (failure != null) throw failure;
    }

    static void RunUiCases(string folder)
    {
        var models = new AttendanceBook(null);
        var fixture = Fixture();
        fixture.AppName = "努力搬砖 · 试用版";
        fixture.ShowEarningRate = fixture.ShowPayday = fixture.ShowQuote = true;
        fixture.Wishlist = "火车票=300\n耳机=800\n笔记本=4800";
        fixture.MonthlyWish = "火车票";
        bool settingsWritable = true;
        var main = new MainWindow(fixture, models, s => settingsWritable);
        main.Show();
        Pump();
        Check(main.IsVisible && main.ActualWidth > 150 && !Field<bool>(main, "_gripped"), "WPF widget starts in a visible panel");
        Check(main.Title == "努力搬砖", "the production window title has no preview suffix");
        var root = (UIElement)main.Content;
        var statusLabel = Field<TextBlock>(main, "_status");
        var origin = new System.Windows.Point(0, 0);
        Check(statusLabel.FontSize >= 22 && statusLabel.TranslatePoint(origin, root).Y <
            Field<Odometer>(main, "_fullNumber").TranslatePoint(origin, root).Y && Field<TextBlock>(main, "_countdown").IsVisible,
            "large status and countdown sit above the amount");
        var now = Monday.AddHours(14).AddMinutes(30);
        var scheduled = main.Schedule.Plan(Monday, null);
        Field<TextBlock>(main, "_hoursText").Text = "";
        Invoke(main, "RenderText", now, scheduled.At(now));
        Check(Field<TextBlock>(main, "_hoursText").Text.Contains("已计薪 04:30:00 / 应计薪 08:00:00") &&
            Field<TextBlock>(main, "_countdown").Text.Contains("下班还有 3 小时 30 分"),
            "widget shows paid time beside the progress bar without replacing the countdown");
        Check(Field<Border>(main, "_miniFrame") == null, "unused mini view not allocated");
        Invoke(main, "RenderRewards", 300d, 2100m);
        Check(Field<FrameworkElement>(main, "_rewardCard").IsVisible && Field<TextBlock>(main, "_dayWish").Text.Contains("今天赚到了") &&
            Field<TextBlock>(main, "_monthWish").Text.Contains("火车票") &&
            Field<TextBlock>(main, "_monthWishValue").Text == "×7", "default full panel shows daily feedback and monthly count");
        Capture(main, Path.Combine(folder, "widget.png"));
        var partialDisplay = fixture.Clone();
        partialDisplay.ShowDailyWish = false;
        partialDisplay.ShowMonthSummary = false;
        partialDisplay.ShowQuote = false;
        partialDisplay.ShowEarningRate = false;
        main.ApplySettings(partialDisplay, false);
        Check(Field<TextBlock>(main, "_dayWish").Visibility == Visibility.Collapsed && Field<TextBlock>(main, "_monthWish").IsVisible &&
            Field<Button>(main, "_monthLink").IsVisible && Field<TextBlock>(main, "_monthText").Visibility == Visibility.Collapsed &&
            Field<Button>(main, "_quoteButton").Visibility == Visibility.Collapsed &&
            Field<TextBlock>(main, "_detailText").Text.Contains("发薪日") && Field<TextBlock>(main, "_speedText").Visibility == Visibility.Collapsed,
            "display toggles work independently and cannot hide the calendar entry");
        main.ApplySettings(fixture, false);
        var calendar = new AttendanceWindow(main, Monday) { ShowActivated = false, ShowInTaskbar = false };
        calendar.Show();
        Pump();
        Check(Field<System.Windows.Controls.Primitives.UniformGrid>(calendar, "_days").Children.Count == 42, "month grid renders 42 cells");
        Field<ComboBox>(calendar, "_preset").SelectedIndex = 3;
        Field<TextBox>(calendar, "_start").Text = "11:00";
        Field<TextBox>(calendar, "_end").Text = "14:00";
        Invoke(calendar, "Save");
        Check(models.Has(Monday) && models.Edit(Monday).Leaves[0].End == 14 * 60, "calendar saves entered hours for a selected date");
        Invoke(calendar, "Navigate", Monday.AddDays(5));
        Field<ComboBox>(calendar, "_kind").SelectedIndex = 1;
        Invoke(calendar, "Save");
        Check(models.Edit(Monday.AddDays(5)).Kind == DayOverride.Work && models.Has(Monday), "calendar Saturday work keeps earlier leave");
        Invoke(calendar, "Navigate", Monday);
        Pump();
        var hoursText = Field<TextBlock>(calendar, "_hoursBody");
        var hoursTitle = Field<TextBlock>(calendar, "_hoursTitle");
        Invoke(calendar, "RefreshHours", Monday.AddHours(15));
        Check(hoursTitle.Text.Contains("已计薪 3 小时") && hoursText.Text.Contains("午休 12:00 至 13:00") &&
            hoursText.Text.Contains("不计薪请假 2 小时") && hoursText.Text.Contains("常规应计薪 6 小时"),
            "calendar explains lunch, actual paid time and the planned payable time");
        Invoke(calendar, "RefreshHours", Monday.AddDays(-1));
        Check(hoursTitle.Text.Contains("预计计薪 6 小时"), "future day shows projected hours rather than earned hours");
        Invoke(calendar, "RefreshHours", Monday.AddDays(1));
        Check(hoursText.Text.Contains("不是实际打卡"), "past day labels hours as a schedule estimate");
        var hoursPanel = (Expander)LogicalTreeHelper.GetParent(hoursText);
        hoursPanel.IsExpanded = true;
        Pump();
        var saveButton = Field<Button>(calendar, "_save");
        var calendarRoot = (UIElement)calendar.Content;
        Check(saveButton.IsVisible && saveButton.TranslatePoint(origin, calendarRoot).Y + saveButton.ActualHeight <= calendarRoot.RenderSize.Height,
            "calendar save button stays in view when work hours are expanded");
        Capture(calendar, Path.Combine(folder, "calendar.png"));
        hoursPanel.IsExpanded = false;

        Click(FindButton(calendar, "ToggleBatchDates"));
        Click(DateButton(calendar, Monday));
        Click(DateButton(calendar, Monday.AddDays(2)));
        Click(DateButton(calendar, Monday.AddDays(4)));
        Click(DateButton(calendar, Monday.AddDays(4)));
        Invoke(calendar, "MoveMonth", 1);
        var nextMonth = new DateTime(2027, 1, 4);
        Click(DateButton(calendar, nextMonth));
        Check(Field<TextBlock>(calendar, "_batchPreview").Text == "已选 3 天 · 将应用 2 天 · 跳过 1 天",
            "distinct date clicks toggle and keep the selection across months");
        Pump();
        Capture(calendar, Path.Combine(folder, "calendar-multiselect.png"));
        Click(FindButton(calendar, "ApplySelectedDates"));
        Check(models.Edit(Monday.AddDays(2)).Kind == DayOverride.Rest && models.Edit(nextMonth).Kind == DayOverride.Rest,
            "batch applies rest only to the selected available dates");
        Check(models.Edit(Monday).Leaves.Count == 1 && !models.Has(Monday.AddDays(3)) && !models.Has(Monday.AddDays(4)),
            "batch keeps existing leave and never edits the dates between selections");
        Click(DateButton(calendar, nextMonth));
        Check(!FindButton(calendar, "ApplySelectedDates").IsEnabled, "batch cannot apply when every selection already has a record");
        Click(DateButton(calendar, nextMonth));
        Click(DateButton(calendar, nextMonth.AddDays(1)));
        Click(DateButton(calendar, nextMonth.AddDays(5)));
        Field<ComboBox>(calendar, "_batchKind").SelectedIndex = 1;
        Click(FindButton(calendar, "ApplySelectedDates"));
        Check(models.Edit(nextMonth.AddDays(1)).Kind == DayOverride.Work && models.Edit(nextMonth.AddDays(5)).Kind == DayOverride.Work,
            "batch also supports make-up work days");
        Click(FindButton(calendar, "ToggleBatchDates"));
        Invoke(calendar, "Navigate", Monday.AddDays(-1));
        Field<DatePicker>(calendar, "_until").SelectedDate = Monday;
        Invoke(calendar, "Save");
        Check(models.Edit(Monday).Leaves.Count == 1 && Field<TextBlock>(calendar, "_error").Text.Contains("没有可批量应用"),
            "empty continuous range cannot clear existing records");
        Invoke(calendar, "Pick", Monday);
        var picker = Field<DatePicker>(calendar, "_until");
        picker.SelectedDate = Monday.AddDays(1);
        picker.Text = "invalid";
        Check(Field<bool>(calendar, "_untilRejected"), "date picker remembers rejected manual input");
        var beforeRange = models.Revision;
        Invoke(calendar, "Save");
        Check(models.Revision == beforeRange && Field<TextBlock>(calendar, "_error").Text.Contains("结束日期无效"),
            "invalid range cannot silently save the previous date");
        Invoke(calendar, "ClearRangeEnd");
        Check(!picker.SelectedDate.HasValue && !Field<bool>(calendar, "_untilRejected"), "clearing the endpoint restores single-day editing");

        var cleanDay = Monday.AddDays(3);
        Invoke(calendar, "Pick", cleanDay);
        models.Apply(new[] { cleanDay }, new DayRecord { Kind = DayOverride.Rest });
        calendar.RefreshDisplay();
        Check(Field<ComboBox>(calendar, "_kind").SelectedIndex == (int)DayOverride.Rest,
            "calendar reloads a clean date changed by another command");
        var editedDay = Monday.AddDays(4);
        Invoke(calendar, "Pick", editedDay);
        Field<ComboBox>(calendar, "_kind").SelectedIndex = (int)DayOverride.Work;
        models.Apply(new[] { editedDay }, new DayRecord { Kind = DayOverride.Rest });
        calendar.RefreshDisplay();
        Check(!saveButton.IsEnabled && Field<Button>(calendar, "_reloadDay").IsVisible,
            "calendar flags a stale draft and offers to reload");
        Invoke(calendar, "Save");
        Check(models.Edit(editedDay).Kind == DayOverride.Rest, "a stale draft cannot overwrite an externally updated date");
        Invoke(calendar, "Pick", Monday);

        Invoke(main, "ToggleMask");
        Check(Field<TextBlock>(main, "_speedText").Visibility == Visibility.Collapsed &&
            Field<TextBlock>(main, "_speedText").Text == "" && Field<TextBlock>(main, "_speedText").ToolTip == null,
            "privacy hides all earning rate units");
        Check(Field<FrameworkElement>(main, "_rewardCard").Visibility == Visibility.Collapsed &&
            Field<TextBlock>(main, "_monthWish").Text == "" && Field<TextBlock>(main, "_monthWish").ToolTip == null &&
            Field<TextBlock>(main, "_monthWishValue").Text == "" && Field<TextBlock>(main, "_monthWishValue").ToolTip == null,
            "privacy clears reward values and tooltips from the full panel");
        calendar.RefreshPrivacy();
        Check(Field<TextBlock>(calendar, "_summary").Text.Contains("****") &&
            !((string)Invoke(main, "Report")).Contains(fixture.Currency), "privacy masks month and copied report");
        var settings = new SettingsWindow(main.Current.Clone(), main) { ShowActivated = false, ShowInTaskbar = false };
        settings.Show();
        Pump();
        Check(Field<TextBox>(settings, "_amount").Visibility == Visibility.Hidden, "salary setting hidden in privacy mode");
        Check(Field<ComboBox>(settings, "_bottomEdge").SelectedIndex == 0, "settings exposes a work-area bottom default");
        Check((string)Field<ComboBox>(settings, "_monthlyWish").SelectedItem == "火车票",
            "settings uses the existing wish list for pinned monthly goals");
        Field<TextBox>(settings, "_name").Text = "unsaved test name";
        var cancel = FindButton(settings, "CancelSettings");
        Check(cancel != null, "modeless settings has a visible cancel control");
        bool cancelled = false;
        settings.Closed += (s, e) => cancelled = true;
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, cancel));
        Check(cancelled && main.Current.AppName == fixture.AppName, "cancel click closes modeless settings and discards draft");
        settings = new SettingsWindow(main.Current.Clone(), main) { ShowActivated = false, ShowInTaskbar = false };
        settings.Show();
        Pump();
        Check(settings.Title == "设置 - 努力搬砖", "production settings title uses the cleaned display name");
        Field<TextBox>(settings, "_name").Text = "should not be applied";
        settingsWritable = false;
        Invoke(settings, "Save");
        Check(settings.IsVisible && main.Current.AppName == fixture.AppName &&
            Field<TextBlock>(settings, "_error").Text.Contains("设置未保存"), "failed settings save leaves the editor open and preserves live settings");
        settingsWritable = true;
        bool escaped = false;
        settings.Closed += (s, e) => escaped = true;
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(settings), Environment.TickCount, Key.Escape)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        settings.RaiseEvent(key);
        Check(escaped && key.Handled, "escape closes modeless settings");
        calendar.Close();
        Invoke(main, "ToggleMini");
        Pump();
        Check(Field<Border>(main, "_miniFrame").IsVisible && !Field<Border>(main, "_fullFrame").IsVisible, "mini mode replaces rather than overlays full UI");
        Check(Field<FrameworkElement>(main, "_miniRewards").Visibility == Visibility.Collapsed, "privacy also hides rewards in mini");
        Invoke(main, "ToggleMask");
        Invoke(main, "RenderRewards", 300d, 2100m);
        Check(Field<TextBlock>(main, "_miniDayWish").Text.Contains("火车票") &&
            Field<TextBlock>(main, "_miniMonthWish").Text.Contains("×7"), "mini displays both compact wish lines");
        Capture(main, Path.Combine(folder, "widget-mini.png"));
        Invoke(main, "ToggleMask");

        var edgeSettings = main.Current.Clone();
        edgeSettings.DisplayDevice = System.Windows.Forms.Screen.PrimaryScreen.DeviceName;
        edgeSettings.EdgeMode = 2;
        edgeSettings.DockEdge = (int)Edge.Right;
        edgeSettings.ClickThrough = true;
        main.ApplySettings(edgeSettings, false);
        Pump();
        var handle = new WindowInteropHelper(main).Handle;
        Check(Field<bool>(main, "_gripped") && (Native.GetWindowLong(handle, Native.GWL_EXSTYLE) & Native.WS_EX_TRANSPARENT) == 0,
            "edge handle is clickable even when content is configured click-through");
        var gripBounds = Placement.Bounds(main);
        Check(gripBounds.Right == System.Windows.Forms.Screen.PrimaryScreen.WorkingArea.Right && gripBounds.Width < 70,
            "native edge handle stays inside work area");
        Invoke(main, "OpenGrip");
        Pump();
        Check(!Field<bool>(main, "_gripped") && Placement.Bounds(main).Width > gripBounds.Width &&
            (Native.GetWindowLong(handle, Native.GWL_EXSTYLE) & Native.WS_EX_TRANSPARENT) != 0,
            "opening handle expands content and restores click-through");
        Invoke(main, "HideToTray");
        Check(!Field<bool>(main, "_renderSubscribed") && !Field<DispatcherTimer>(main, "_tick").IsEnabled,
            "hidden without reminders disables animation and UI timer");
        Invoke(main, "ShowFromTray");
        Pump();
        Check(main.IsVisible, "restore from tray");
        var primary = System.Windows.Forms.Screen.PrimaryScreen;
        var dockBottom = main.Current.Clone();
        dockBottom.DockEdge = (int)Edge.Bottom;
        dockBottom.EdgeMode = 1;
        dockBottom.SnapToScreenBottom = false;
        main.ApplySettings(dockBottom, false);
        Pump();
        Check(Placement.Bounds(main).Bottom == primary.WorkingArea.Bottom, "default bottom widget stays above reserved area");
        var physicalBottom = dockBottom.Clone();
        physicalBottom.SnapToScreenBottom = true;
        main.ApplySettings(physicalBottom, false);
        Pump();
        Check(Placement.Bounds(main).Bottom == primary.Bounds.Bottom && Field<Border>(main, "_miniFrame").Margin.Bottom == 0,
            "physical bottom dock aligns the native window and visible frame with the screen");
        var retractBottom = physicalBottom.Clone();
        retractBottom.EdgeMode = 2;
        main.ApplySettings(retractBottom, false);
        Pump();
        var bottomGrip = Placement.Bounds(main);
        Check(Field<bool>(main, "_gripped") && bottomGrip.Bottom == primary.Bounds.Bottom &&
            (Native.GetWindowLong(handle, Native.GWL_EXSTYLE) & Native.WS_EX_TRANSPARENT) == 0,
            "collapsed bottom grip aligns physically and remains interactive");
        Invoke(main, "OpenGrip");
        var preservedBottomGrip = Field<Rectangle>(main, "_wakeGrip");
        Pump();
        Check(!Field<bool>(main, "_gripped") && Placement.Bounds(main).Bottom == primary.WorkingArea.Bottom &&
            preservedBottomGrip == bottomGrip,
            "opening the physical grip keeps its wake area and puts content above the taskbar");
        var away = new System.Drawing.Point(-10000, -10000);
        Invoke(main, "WatchEdgeAt", away, Today);
        Invoke(main, "WatchEdgeAt", away, Today.AddSeconds(1));
        Pump();
        var taskbar = Rectangle.FromLTRB(primary.Bounds.Left, primary.Bounds.Bottom - 40, primary.Bounds.Right, primary.Bounds.Bottom);
        Check(Field<DispatcherTimer>(main, "_gripWatch").IsEnabled, "a physical bottom grip stays monitored after retraction");
        Invoke(main, "CheckBottomGrip", taskbar);
        Pump();
        Check(Placement.Bounds(main).Bottom == Math.Min(primary.WorkingArea.Bottom, taskbar.Top) &&
            main.Current.SnapToScreenBottom && Field<bool>(main, "_gripped") &&
            !Field<DispatcherTimer>(main, "_gripWatch").IsEnabled,
            "a later taskbar occlusion moves the grip to safety without changing the user's preference");
        Invoke(main, "OpenGrip");
        Pump();
        Check(!Field<bool>(main, "_gripped"), "fallback grip can still open");
        foreach (var edge in new[] { Edge.Left, Edge.Right, Edge.Top, Edge.Bottom })
        {
            var docked = main.Current.Clone();
            docked.EdgeMode = 2;
            docked.DockEdge = (int)edge;
            docked.SnapToScreenBottom = false;
            main.ApplySettings(docked, false);
            if (!Field<bool>(main, "_gripped"))
            {
                var reset = new System.Drawing.Point(-10000, -10000);
                Invoke(main, "WatchEdgeAt", reset, Today);
                Invoke(main, "WatchEdgeAt", reset, Today.AddSeconds(1));
            }
            Pump();
            var anchor = Placement.Bounds(main);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Invoke(main, "OpenGrip");
                Pump();
                var panel = (Rectangle)Invoke(main, "OpenPanelBounds");
                var center = new System.Drawing.Point(panel.Left + panel.Width / 2, panel.Top + panel.Height / 2);
                Invoke(main, "WatchEdgeAt", center, Today);
                var outside = new System.Drawing.Point(panel.Left - 20, panel.Top - 20);
                if (Placement.Vertical(edge))
                {
                    outside = new System.Drawing.Point(edge == Edge.Left ? panel.Left - 1 : panel.Right, center.Y);
                    Check(Placement.Bounds(main).Contains(outside) && !panel.Contains(outside), "transparent side margin is outside the visible panel " + edge);
                }
                Invoke(main, "WatchEdgeAt", outside, Today.AddMilliseconds(10));
                Check(!Field<bool>(main, "_gripped"), "moving out starts, rather than skips, the dock delay " + edge);
                Invoke(main, "WatchEdgeAt", outside, Today.AddMilliseconds(700));
                Pump();
                Check(Field<bool>(main, "_gripped") && main.Current.DockEdge == (int)edge &&
                    Placement.Bounds(main).Location == anchor.Location, "open and retract preserve the original anchor " + edge);
            }
        }
        var removedMonitor = main.Current.Clone();
        removedMonitor.DisplayDevice = "test disconnected screen";
        main.ApplySettings(removedMonitor, false);
        Pump();
        Check(!Field<bool>(main, "_gripped") && main.Current.DockEdge == 0 &&
            System.Windows.Forms.Screen.PrimaryScreen.WorkingArea.Contains(Placement.Bounds(main)),
            "disconnected monitor returns expanded widget to the main work area");
        var reminders = main.Current.Clone();
        reminders.OffWorkNotify = true;
        main.ApplySettings(reminders, false);
        Invoke(main, "HideToTray");
        Check(Field<DispatcherTimer>(main, "_tick").IsEnabled && !Field<bool>(main, "_renderSubscribed"),
            "hidden with reminders keeps only a lightweight timer");
        Invoke(main, "ShowFromTray");
        var floats = main.Current.Clone();
        floats.ClickThrough = false; floats.EdgeMode = 1; floats.DockEdge = 0;
        floats.NormalX = .4; floats.NormalY = .3; floats.Mini = false;
        main.ApplySettings(floats, false);
        Pump();
        var full = Placement.Bounds(main);
        var start = new System.Drawing.Point(full.Right - 1, full.Top + full.Height / 2);
        Invoke(main, "BeginResize", ResizeSides.Right, start);
        Check(Field<ResizeSides>(main, "_resizeSides") == ResizeSides.Right, "widget captures a border drag");
        Invoke(main, "DragResize", new System.Drawing.Point(start.X + 58, start.Y));
        Invoke(main, "EndResize");
        Pump();
        var fullResized = Placement.Bounds(main);
        Check(Math.Abs(fullResized.Width - full.Width - 58) <= 2 && Math.Abs(fullResized.Height - full.Height) <= 2 &&
            main.Current.FullWidth > 0 && main.Current.MiniWidth == 0, "full panel holds an independently resized width");
        Invoke(main, "ToggleMini");
        Pump();
        var mini = Placement.Bounds(main);
        var corner = new System.Drawing.Point(mini.Right - 1, mini.Bottom - 1);
        Invoke(main, "BeginResize", ResizeSides.Right | ResizeSides.Bottom, corner);
        Invoke(main, "DragResize", new System.Drawing.Point(corner.X + 49, corner.Y + 29));
        Invoke(main, "EndResize");
        Pump();
        var miniResized = Placement.Bounds(main);
        Check(Math.Abs(miniResized.Width - mini.Width - 49) <= 2 && Math.Abs(miniResized.Height - mini.Height - 29) <= 2 &&
            main.Current.MiniWidth > 0, "mini can resize both axes and remember them");
        Invoke(main, "ToggleMini");
        Pump();
        Check(Placement.Bounds(main).Size == fullResized.Size, "switching back restores the full size");
        Invoke(main, "ToggleMini");
        Pump();
        Check(Placement.Bounds(main).Size == miniResized.Size, "switching again restores the separate mini size");
        var manualIni = Path.Combine(folder, "fixture-manual-size.ini");
        Check(main.Current.SaveTo(manualIni), "manual resize settings can be written");
        var reloaded = AppSettings.LoadFrom(manualIni);
        Check(reloaded.FullWidth == main.Current.FullWidth && reloaded.FullHeight == main.Current.FullHeight &&
            reloaded.MiniWidth == main.Current.MiniWidth && reloaded.MiniHeight == main.Current.MiniHeight,
            "both manual sizes survive settings reload");

        var dock = main.Current.Clone();
        dock.DockEdge = (int)Edge.Bottom; dock.SnapToScreenBottom = true;
        main.ApplySettings(dock, false);
        Pump();
        var bottomBefore = Placement.Bounds(main);
        var topHandle = new System.Drawing.Point(bottomBefore.Left + bottomBefore.Width / 2, bottomBefore.Top + 1);
        Invoke(main, "BeginResize", ResizeSides.Top, topHandle);
        Invoke(main, "DragResize", new System.Drawing.Point(topHandle.X, topHandle.Y - 24));
        Invoke(main, "EndResize");
        Pump();
        Check(main.Current.DockEdge == (int)Edge.Bottom && Placement.Bounds(main).Bottom == primary.Bounds.Bottom &&
            Math.Abs(Placement.Bounds(main).Height - bottomBefore.Height - 24) <= 2 &&
            !Field<DispatcherTimer>(main, "_gripWatch").IsEnabled, "resizing from inside preserves physical bottom snap without auto-avoidance");
        var firstClick = new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, 0, 0, 0);
        var secondClick = new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 2, 0, 0, 0);
        Invoke(main, "TrayClick", null, firstClick);
        Check(Field<DispatcherTimer>(main, "_trayClick").IsEnabled && main.Current.DockEdge == (int)Edge.Bottom,
            "first tray click waits for a possible double-click");
        Invoke(main, "TrayDoubleClick", null, secondClick);
        Invoke(main, "TrayClick", null, secondClick);
        Pump();
        Check(!Field<DispatcherTimer>(main, "_trayClick").IsEnabled && main.IsVisible && main.Current.DockEdge == 0 &&
            main.Current.SnapToScreenBottom && primary.WorkingArea.Contains(Placement.Bounds(main)),
            "tray double-click recovers to a reachable area without altering the bottom preference");

        var wideText = main.Current.Clone();
        wideText.Masked = false;
        wideText.ShowDailyWish = true; wideText.ShowMonthlyWish = true; wideText.ShowQuote = true;
        string wish = "很长的火车票心愿文字用来测试横向拉宽之后能否完整显示";
        wideText.Wishlist = wish + "=1";
        wideText.Quotes = new string('长', 32);
        foreach (bool compact in new[] { false, true })
        {
            wideText.Mini = compact;
            wideText.FullWidth = 245; wideText.FullHeight = 240;
            wideText.MiniWidth = 200; wideText.MiniHeight = 63;
            main.ApplySettings(wideText.Clone(), false);
            Invoke(main, "RenderRewards", 300d, 2100m);
            Pump();
            var label = Field<TextBlock>(main, compact ? "_miniDayWish" : "_dayWish");
            var second = Field<TextBlock>(main, compact ? "_miniMonthWish" : "_quote");
            Capture(main, Path.Combine(folder, compact ? "narrow-mini.png" : "narrow-full.png"));
            var narrow = label.ActualWidth;
            var otherNarrow = second.ActualWidth;
            var naturalText = new TextBlock { Text = label.Text, FontSize = label.FontSize, FontFamily = label.FontFamily };
            naturalText.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (compact) wideText.MiniWidth = 790; else wideText.FullWidth = 650;
            main.ApplySettings(wideText.Clone(), false);
            Invoke(main, "RenderRewards", 300d, 2100m);
            Pump();
            Capture(main, Path.Combine(folder, compact ? "wide-mini.png" : "wide-full.png"));
            Console.WriteLine("Responsive dimensions mini={0}: first {1}->{2} (natural {3}), second {4}->{5}",
                compact, narrow, label.ActualWidth, naturalText.DesiredSize.Width, otherNarrow, second.ActualWidth);
            Check(naturalText.DesiredSize.Width > narrow + 15 && label.ActualWidth >= naturalText.DesiredSize.Width - 2 &&
                second.ActualWidth > otherNarrow + 15,
                "horizontal growth reveals the full long label and gives the second line more space, mini=" + compact);
        }
        main.ExitApp();
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            string root = args.Length > 0 ? args[0] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-runs");
            string folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            Console.WriteLine("Fixtures: " + folder);
            Core(folder);
            if (args.Length > 1 && args[1] == "ui") UiSmoke(folder);
            Console.WriteLine("Checks passed: " + _checks);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
