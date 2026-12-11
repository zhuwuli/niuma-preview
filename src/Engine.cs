using System;
using System.Collections.Generic;

namespace NiuMa
{
    public enum WorkState { RestDay, BeforeWork, Working, Lunch, Leave, AfterWork, Overtime }

    public sealed class Snapshot
    {
        public WorkState State;
        public double Earned, RegularEarned, Speed, DailyPay, HourlyPay, PaidSeconds, PaidElapsed;
        public double OvertimeSeconds, SecondsToNext, Progress, AnimationSeconds;
    }

    public sealed class WorkSchedule
    {
        readonly bool[] _week;
        public readonly int Start, End, LunchStart, LunchEnd;
        public readonly decimal DailyPay;
        public readonly double OvertimeMultiplier;

        public WorkSchedule(AppSettings settings)
        {
            _week = settings.WorkDaySet();
            Start = (int)AppSettings.Time(settings.StartTime, TimeSpan.FromHours(10)).TotalMinutes;
            End = (int)AppSettings.Time(settings.EndTime, TimeSpan.FromHours(19)).TotalMinutes;
            if (Start >= End) { Start = 10 * 60; End = 19 * 60; }
            if (settings.LunchEnabled)
            {
                int a = (int)AppSettings.Time(settings.LunchStart, TimeSpan.FromHours(12)).TotalMinutes;
                int b = (int)AppSettings.Time(settings.LunchEnd, TimeSpan.FromHours(13)).TotalMinutes;
                if (a >= Start && b <= End && a < b && b - a < End - Start) { LunchStart = a; LunchEnd = b; }
            }
            DailyPay = (decimal)settings.DailyPay();
            OvertimeMultiplier = settings.Overtime && !double.IsNaN(settings.OvertimeRate)
                ? Math.Max(0, Math.Min(10, settings.OvertimeRate)) : 0;
        }

        public bool IsScheduled(DateTime day) { return _week[(int)day.DayOfWeek]; }

        public bool IsWorkDay(DateTime day, DayRecord record)
        {
            return record == null || record.Kind == DayOverride.Schedule ? IsScheduled(day) : record.Kind == DayOverride.Work;
        }

        static double Overlap(double from, double to, double start, double end)
        {
            return Math.Max(0, Math.Min(to, end) - Math.Max(from, start));
        }

        public double PaidBetween(double from, double to)
        {
            return Overlap(from, to, Start * 60, End * 60) - Overlap(from, to, LunchStart * 60, LunchEnd * 60);
        }

        public int SplitShift()
        {
            int half = (int)Math.Ceiling(PaidBetween(0, 86400) / 120.0);
            int split = Start + half;
            if (LunchEnd > LunchStart && split > LunchStart) split += LunchEnd - LunchStart;
            return Math.Min(End, split);
        }

        public DayPlan Plan(DateTime day, DayRecord record) { return new DayPlan(this, day.Date, record); }
    }

    public sealed class DayPlan
    {
        static readonly LeavePeriod[] NoLeaves = new LeavePeriod[0];
        readonly WorkSchedule _shift;
        readonly IList<LeavePeriod> _leaves;
        readonly double _basePaidSeconds, _creditRate;
        public readonly DateTime Date;
        public readonly bool IsWorkDay, AllOnLeave;
        public readonly double LeaveSeconds, UnpaidSeconds, PaidSeconds;
        public readonly decimal FullPay, FixedDeduction;

        internal DayPlan(WorkSchedule shift, DateTime date, DayRecord record)
        {
            _shift = shift;
            Date = date;
            IsWorkDay = shift.IsWorkDay(date, record);
            _basePaidSeconds = shift.PaidBetween(0, 86400);
            _leaves = record == null ? (IList<LeavePeriod>)NoLeaves : record.Leaves;
            if (!IsWorkDay) return;
            foreach (var leave in _leaves)
            {
                var covered = shift.PaidBetween(leave.Start * 60, leave.End * 60);
                if (covered == 0) continue;
                LeaveSeconds += covered;
                if (leave.Pay == LeavePay.Unpaid) UnpaidSeconds += covered;
                if (leave.Pay == LeavePay.Fixed) FixedDeduction += leave.Deduction;
            }
            AllOnLeave = LeaveSeconds >= _basePaidSeconds;
            PaidSeconds = Math.Max(0, _basePaidSeconds - UnpaidSeconds);
            var gross = _basePaidSeconds == 0 ? 0 : shift.DailyPay * (decimal)PaidSeconds / (decimal)_basePaidSeconds;
            FullPay = Math.Max(0, gross - FixedDeduction);
            // Spread fixed deductions over credited hours so the live total never jumps backwards.
            _creditRate = PaidSeconds > 0 ? (double)FullPay / PaidSeconds : 0;
        }

        double CreditedUntil(double seconds)
        {
            double work = _shift.PaidBetween(0, seconds);
            foreach (var leave in _leaves)
            {
                if (leave.Start * 60 >= seconds) break;
                if (leave.Pay == LeavePay.Unpaid)
                    work -= _shift.PaidBetween(leave.Start * 60, Math.Min(seconds, leave.End * 60));
            }
            return Math.Max(0, work);
        }

        public double SecondsUntilSwitch(DateTime now)
        {
            double t = now.TimeOfDay.TotalSeconds;
            double next = 86400;
            if (!IsWorkDay) return next - t;
            AdvanceBoundary(ref next, t, _shift.Start * 60);
            AdvanceBoundary(ref next, t, _shift.End * 60);
            AdvanceBoundary(ref next, t, _shift.LunchStart * 60);
            AdvanceBoundary(ref next, t, _shift.LunchEnd * 60);
            foreach (var leave in _leaves)
            {
                AdvanceBoundary(ref next, t, leave.Start * 60);
                AdvanceBoundary(ref next, t, leave.End * 60);
            }
            return next - t;
        }

        static void AdvanceBoundary(ref double next, double now, double boundary)
        {
            if (boundary > now && boundary < next) next = boundary;
        }

        public Snapshot At(DateTime now)
        {
            double t = now.TimeOfDay.TotalSeconds;
            double baseRate = _basePaidSeconds > 0 ? (double)_shift.DailyPay / _basePaidSeconds : 0;
            var r = new Snapshot { DailyPay = (double)FullPay, HourlyPay = baseRate * 3600, PaidSeconds = PaidSeconds };
            if (!IsWorkDay) { r.State = WorkState.RestDay; return r; }
            r.PaidElapsed = CreditedUntil(t);
            r.Earned = r.RegularEarned = t >= _shift.End * 60 ? (double)FullPay : r.PaidElapsed * _creditRate;
            r.Progress = PaidSeconds > 0 ? Math.Min(1, r.PaidElapsed / PaidSeconds) : 0;
            r.AnimationSeconds = SecondsUntilSwitch(now);
            if (t < _shift.Start * 60)
            {
                r.State = AllOnLeave ? WorkState.Leave : WorkState.BeforeWork;
                r.SecondsToNext = _shift.Start * 60 - t;
            }
            else if (t >= _shift.End * 60)
            {
                if (_shift.OvertimeMultiplier > 0 && !AllOnLeave)
                {
                    r.State = WorkState.Overtime;
                    r.OvertimeSeconds = t - _shift.End * 60;
                    r.Speed = baseRate * _shift.OvertimeMultiplier;
                    r.Earned += r.OvertimeSeconds * r.Speed;
                }
                else r.State = AllOnLeave ? WorkState.Leave : WorkState.AfterWork;
            }
            else if (t >= _shift.LunchStart * 60 && t < _shift.LunchEnd * 60)
            {
                r.State = AllOnLeave ? WorkState.Leave : WorkState.Lunch;
                r.SecondsToNext = _shift.LunchEnd * 60 - t;
            }
            else
            {
                foreach (var leave in _leaves)
                {
                    if (t < leave.Start * 60) break;
                    if (t >= leave.End * 60) continue;
                    r.State = WorkState.Leave;
                    r.SecondsToNext = Math.Min(_shift.End * 60, leave.End * 60) - t;
                    r.Speed = leave.Pay == LeavePay.Unpaid ? 0 : _creditRate;
                    return r;
                }
                r.State = WorkState.Working;
                r.Speed = _creditRate;
                r.SecondsToNext = _shift.End * 60 - t;
            }
            return r;
        }
    }

    public sealed class MonthPlan
    {
        public readonly decimal Completed, Projected;
        public readonly int EstimatedDays;
        public readonly bool HasToday;

        public MonthPlan(WorkSchedule schedule, AttendanceBook book, DateTime month, DateTime today)
        {
            today = today.Date;
            HasToday = month.Year == today.Year && month.Month == today.Month;
            int count = DateTime.DaysInMonth(month.Year, month.Month);
            for (int i = 1; i <= count; i++)
            {
                var date = new DateTime(month.Year, month.Month, i);
                var record = book.Read(date);
                var day = schedule.Plan(date, record);
                Projected += day.FullPay;
                if (date < today)
                {
                    Completed += day.FullPay;
                    if (record == null && day.IsWorkDay) EstimatedDays++;
                }
            }
        }

        public decimal ToDate(Snapshot today) { return Completed + (HasToday && today != null ? (decimal)today.RegularEarned : 0); }
    }

    public static class Engine
    {
        internal static string PaidProgressText(Snapshot state)
        {
            return "已计薪 " + ClockDuration(state.PaidElapsed) + " / 应计薪 " + ClockDuration(state.PaidSeconds);
        }

        static string ClockDuration(double seconds)
        {
            int n = (int)Math.Floor(Math.Max(0, seconds));
            return string.Format("{0:00}:{1:00}:{2:00}", n / 3600, n / 60 % 60, n % 60);
        }

        internal static string EarningRateText(Snapshot state, string currency)
        {
            double rate = state.Speed;
            string text = "赚钱速度  " + currency + rate.ToString("0.#####") + "/秒  ·  " +
                currency + (rate * 60).ToString("0.##") + "/分钟  ·  " +
                currency + (rate * 3600).ToString("0.##") + "/小时";
            if (rate == 0 && state.HourlyPay > 0)
                text += "\n计薪暂停 · 基准时薪 " + currency + state.HourlyPay.ToString("0.##") + "/小时";
            return text;
        }

        public static double PaidSecondsPerDay(AppSettings settings) { return new WorkSchedule(settings).PaidBetween(0, 86400); }

        public static int DaysToPayDay(AppSettings s, DateTime now)
        {
            int pd = Math.Max(1, Math.Min(31, s.PayDay));
            var today = now.Date;
            var target = new DateTime(today.Year, today.Month, Math.Min(pd, DateTime.DaysInMonth(today.Year, today.Month)));
            if (target < today)
            {
                var nm = today.AddMonths(1);
                target = new DateTime(nm.Year, nm.Month, Math.Min(pd, DateTime.DaysInMonth(nm.Year, nm.Month)));
            }
            return (int)(target - today).TotalDays;
        }

        public static string Duration(double sec, bool seconds)
        {
            long n = (long)Math.Floor(Math.Max(0, sec));
            long h = n / 3600, m = n / 60 % 60, s = n % 60;
            if (h > 0) return h + " 小时 " + m.ToString("00") + " 分" + (seconds ? " " + s.ToString("00") + " 秒" : "");
            if (m > 0) return m + " 分" + (seconds ? " " + s.ToString("00") + " 秒" : "");
            return seconds ? s + " 秒" : "不到 1 分钟";
        }

    }
}
