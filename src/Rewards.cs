using System;
using System.Collections.Generic;
using System.Globalization;

namespace NiuMa
{
    internal sealed class WishItem
    {
        public readonly string Name;
        public readonly decimal Price;

        public WishItem(string name, decimal price)
        {
            Name = name;
            Price = price;
        }

        public static List<WishItem> Parse(string content)
        {
            var list = new List<WishItem>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in (content ?? "").Split('\n'))
            {
                string entry = line.Trim().Replace('＝', '=');
                int separator = entry.LastIndexOf('=');
                if (separator <= 0) continue;
                string name = entry.Substring(0, separator).Trim();
                decimal price;
                if (name.Length == 0 || !decimal.TryParse(entry.Substring(separator + 1).Trim(),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out price) || price < 0.01m ||
                    price > 1000000000000m || !names.Add(name)) continue;
                list.Add(new WishItem(name, price));
            }
            list.Sort((a, b) =>
            {
                int prices = a.Price.CompareTo(b.Price);
                return prices == 0 ? string.CompareOrdinal(a.Name, b.Name) : prices;
            });
            return list;
        }
    }

    internal sealed class WishProgress
    {
        public readonly WishItem Item;
        public readonly decimal Count;
        public readonly int Percent;

        public WishProgress(WishItem item, decimal earned)
        {
            Item = item;
            if (item == null) return;
            var multiples = Math.Max(0m, earned) / item.Price;
            Count = decimal.Floor(multiples);
            Percent = (int)decimal.Floor(Math.Min(1m, multiples) * 100);
        }
    }

    internal sealed class RewardSnapshot
    {
        public readonly WishProgress Today, Month, NextMonth;

        public RewardSnapshot(IList<WishItem> wishes, decimal today, decimal month, string pinned)
        {
            WishItem next;
            Today = new WishProgress(Best(wishes, today, out next) ?? next, today);
            WishItem monthly = Best(wishes, month, out next);
            WishItem fixedGoal = null;
            if (!string.IsNullOrEmpty(pinned))
            {
                foreach (var item in wishes)
                    if (item.Name == pinned) { fixedGoal = item; break; }
            }
            Month = new WishProgress(fixedGoal ?? monthly ?? next, month);
            NextMonth = new WishProgress(fixedGoal == null && monthly != null ? next : null, month);
        }

        static WishItem Best(IList<WishItem> wishes, decimal earned, out WishItem next)
        {
            WishItem best = null;
            next = null;
            foreach (var item in wishes)
            {
                if (item.Price <= earned) best = item;
                else { next = item; break; }
            }
            return best;
        }
    }
}
