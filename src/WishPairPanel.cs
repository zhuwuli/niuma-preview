using System;
using System.Windows;
using System.Windows.Controls;

namespace NiuMa
{
    // Two one-line labels share finite space; auto size keeps the compact default.
    internal sealed class WishPairPanel : Panel
    {
        const double Gap = 9;
        double _left, _right;

        protected override Size MeasureOverride(Size available)
        {
            var unconstrained = new Size(double.PositiveInfinity, available.Height);
            InternalChildren[0].Measure(unconstrained);
            InternalChildren[1].Measure(unconstrained);
            _left = InternalChildren[0].DesiredSize.Width;
            _right = InternalChildren[1].DesiredSize.Width;
            var widths = Allocate(available.Width);
            InternalChildren[0].Measure(new Size(widths.Width, available.Height));
            InternalChildren[1].Measure(new Size(widths.Height, available.Height));
            return new Size(widths.Width + widths.Height + Spacing(widths),
                Math.Max(InternalChildren[0].DesiredSize.Height, InternalChildren[1].DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var widths = Allocate(finalSize.Width);
            InternalChildren[0].Arrange(new Rect(0, 0, widths.Width, finalSize.Height));
            InternalChildren[1].Arrange(new Rect(widths.Width + Spacing(widths), 0, widths.Height, finalSize.Height));
            return finalSize;
        }

        static double Spacing(Size widths) { return widths.Width > 0 && widths.Height > 0 ? Gap : 0; }

        Size Allocate(double width)
        {
            if (double.IsPositiveInfinity(width)) return new Size(Math.Min(140, _left), Math.Min(145, _right));
            if (_left == 0 || _right == 0) return new Size(Math.Min(width, _left), Math.Min(width, _right));
            double usable = Math.Max(0, width - Gap);
            double left = Math.Min(_left, Math.Max(usable / 2, usable - _right));
            return new Size(left, Math.Min(_right, usable - left));
        }
    }
}
