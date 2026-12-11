using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace NiuMa
{
    public enum DayOverride { Schedule, Work, Rest }
    public enum LeavePay { Unpaid, Paid, Fixed }

    public sealed class LeavePeriod
    {
        public int Start;
        public int End;
        public LeavePay Pay;
        public decimal Deduction;
    }

    public sealed class DayRecord
    {
        public DayOverride Kind;
        public readonly List<LeavePeriod> Leaves = new List<LeavePeriod>();

        public DayRecord Copy()
        {
            var result = new DayRecord { Kind = Kind };
            foreach (var l in Leaves)
                result.Leaves.Add(new LeavePeriod { Start = l.Start, End = l.End, Pay = l.Pay, Deduction = l.Deduction });
            return result;
        }

        public bool IsEmpty { get { return Kind == DayOverride.Schedule && Leaves.Count == 0; } }

        internal void Validate()
        {
            if (!Enum.IsDefined(typeof(DayOverride), Kind) || (Kind == DayOverride.Rest && Leaves.Count > 0))
                throw new InvalidDataException("休息日不能同时标记请假。");
            Leaves.Sort((a, b) => a.Start.CompareTo(b.Start));
            int until = 0;
            foreach (var l in Leaves)
            {
                if (l.Start < until || l.End <= l.Start || l.End > 1440)
                    throw new InvalidDataException("请假时段不能重叠，且结束时间必须晚于开始时间。");
                if (!Enum.IsDefined(typeof(LeavePay), l.Pay) || l.Deduction < 0 || l.Deduction > 1000000000m ||
                    decimal.Round(l.Deduction, 2) != l.Deduction ||
                    (l.Pay != LeavePay.Fixed && l.Deduction != 0))
                    throw new InvalidDataException("扣款不正确。");
                until = l.End;
            }
        }
    }

    internal static class LocalData
    {
        public static void Write(string path, string contents)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                {
                    writer.Write(contents);
                    writer.Flush();
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
        }
    }

    public sealed class AttendanceBook
    {
        const string Header = "NIUMA-ATTENDANCE-1";
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        readonly string _path;
        SortedDictionary<DateTime, DayRecord> _days = new SortedDictionary<DateTime, DayRecord>();
        public string LoadError { get; private set; }
        public int Revision { get; private set; }

        public AttendanceBook(string path)
        {
            _path = path;
            if (path == null || !File.Exists(path)) return;
            try { _days = Parse(File.ReadAllLines(path, Encoding.UTF8)); }
            catch (Exception e)
            {
                if (!(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
                    e is FormatException || e is OverflowException || e is ArgumentException)) throw;
                LoadError = "无法读取月历文件；为保护原记录，暂时禁用保存。可检查 " + path +
                    " 以及同目录下的 .bak 备份。";
            }
        }

        public bool Has(DateTime day) { return _days.ContainsKey(day.Date); }

        internal DayRecord Read(DateTime day)
        {
            DayRecord value;
            return _days.TryGetValue(day.Date, out value) ? value : null;
        }

        public DayRecord Edit(DateTime day)
        {
            var value = Read(day);
            return value == null ? new DayRecord() : value.Copy();
        }

        public void Apply(IEnumerable<DateTime> days, DayRecord record)
        {
            if (LoadError != null) throw new IOException(LoadError);
            var clean = record.Copy();
            clean.Validate();
            var updated = new SortedDictionary<DateTime, DayRecord>(_days);
            foreach (var date in days)
            {
                if (clean.IsEmpty) updated.Remove(date.Date);
                else updated[date.Date] = clean;
            }
            if (_path != null) LocalData.Write(_path, Serialize(updated));
            _days = updated;
            Revision++;
        }

        static SortedDictionary<DateTime, DayRecord> Parse(string[] lines)
        {
            if (lines.Length == 0 || lines[0] != Header) throw new InvalidDataException();
            var result = new SortedDictionary<DateTime, DayRecord>();
            for (int i = 1; i < lines.Length; i++)
            {
                var cols = lines[i].Split('|');
                if (cols.Length != 3) throw new InvalidDataException();
                var date = DateTime.ParseExact(cols[0], "yyyy-MM-dd", Invariant);
                var record = new DayRecord { Kind = (DayOverride)int.Parse(cols[1], Invariant) };
                if (cols[2].Length > 0)
                {
                    foreach (var piece in cols[2].Split(';'))
                    {
                        var p = piece.Split(',');
                        if (p.Length != 4) throw new InvalidDataException();
                        record.Leaves.Add(new LeavePeriod
                        {
                            Start = int.Parse(p[0], Invariant), End = int.Parse(p[1], Invariant),
                            Pay = (LeavePay)int.Parse(p[2], Invariant), Deduction = decimal.Parse(p[3], Invariant)
                        });
                    }
                }
                record.Validate();
                result.Add(date, record);
            }
            return result;
        }

        static string Serialize(SortedDictionary<DateTime, DayRecord> days)
        {
            var output = new StringBuilder().AppendLine(Header);
            foreach (var item in days)
            {
                output.Append(item.Key.ToString("yyyy-MM-dd", Invariant)).Append('|').Append((int)item.Value.Kind).Append('|');
                bool first = true;
                foreach (var leave in item.Value.Leaves)
                {
                    if (!first) output.Append(';');
                    first = false;
                    output.AppendFormat(Invariant, "{0},{1},{2},{3:0.##}", leave.Start, leave.End, (int)leave.Pay, leave.Deduction);
                }
                output.AppendLine();
            }
            return output.ToString();
        }
    }
}
