using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace NiuMa
{
    internal enum Edge { None, Left, Right, Top, Bottom }

    [Flags]
    internal enum ResizeSides { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

    internal static class Placement
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WinRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr h, out WinRect rect);

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);

        [DllImport("user32.dll")]
        static extern IntPtr WindowFromPoint(System.Drawing.Point point);

        [DllImport("user32.dll")]
        static extern IntPtr GetAncestor(IntPtr window, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr window, StringBuilder name, int length);

        public static IntPtr Handle(Window window) { return new WindowInteropHelper(window).Handle; }

        public static Rectangle Bounds(Window window)
        {
            return Bounds(Handle(window));
        }

        static Rectangle Bounds(IntPtr window)
        {
            WinRect r;
            return GetWindowRect(window, out r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Rectangle.Empty;
        }

        public static Rectangle TaskbarCoveringGrip(Rectangle grip)
        {
            var hit = WindowFromPoint(new System.Drawing.Point(grip.Left + grip.Width / 2, grip.Top + grip.Height / 2));
            if (hit == IntPtr.Zero) return Rectangle.Empty;
            var root = GetAncestor(hit, 2);
            var name = new StringBuilder(40);
            GetClassName(root, name, name.Capacity);
            var type = name.ToString();
            return type == "Shell_TrayWnd" || type == "Shell_SecondaryTrayWnd" ? Bounds(root) : Rectangle.Empty;
        }

        public static int? UncoveredBottom(Rectangle work, Rectangle display, Rectangle grip, Rectangle taskbar)
        {
            if (!taskbar.IntersectsWith(grip) || taskbar.Bottom < display.Bottom - 2 ||
                taskbar.Top < display.Top + display.Height / 2) return null;
            int bottom = Math.Min(work.Bottom, taskbar.Top);
            return bottom >= work.Top + grip.Height && bottom < grip.Bottom ? bottom : (int?)null;
        }

        public static Rectangle VisibleBounds(FrameworkElement frame, Window window)
        {
            if (!frame.IsVisible || frame.ActualWidth <= 0 || frame.ActualHeight <= 0 ||
                PresentationSource.FromVisual(frame) == null) return Bounds(window);
            var a = frame.PointToScreen(new System.Windows.Point(0, 0));
            var b = frame.PointToScreen(new System.Windows.Point(frame.ActualWidth, frame.ActualHeight));
            return Rectangle.FromLTRB((int)Math.Floor(a.X), (int)Math.Floor(a.Y), (int)Math.Ceiling(b.X), (int)Math.Ceiling(b.Y));
        }

        public static System.Drawing.Size Size(Window window)
        {
            var dpi = VisualTreeHelper.GetDpi(window);
            return new System.Drawing.Size(Math.Max(1, (int)Math.Round(window.ActualWidth * dpi.DpiScaleX)),
                Math.Max(1, (int)Math.Round(window.ActualHeight * dpi.DpiScaleY)));
        }

        public static Forms.Screen Monitor(string name)
        {
            foreach (var screen in Forms.Screen.AllScreens)
                if (screen.DeviceName == name) return screen;
            return null;
        }

        public static void Move(Window window, System.Drawing.Point point)
        {
            if (Handle(window) == IntPtr.Zero || Bounds(window).Location == point) return;
            const uint noSize = 0x0001, noZOrder = 0x0004, noActivate = 0x0010;
            SetWindowPos(Handle(window), IntPtr.Zero, point.X, point.Y, 0, 0, noSize | noZOrder | noActivate);
        }

        public static double Unit(double value) { return double.IsNaN(value) ? 0.5 : Math.Max(0, Math.Min(1, value)); }

        public static double Fraction(int offset, int range)
        {
            return range > 0 ? Unit((double)offset / range) : 0.5;
        }

        public static bool Vertical(Edge edge) { return edge == Edge.Left || edge == Edge.Right; }

        public static ResizeSides ResizeHit(System.Windows.Point point, double width, double height, double band, Edge dock)
        {
            var result = ResizeSides.None;
            if (point.X < 0 || point.X >= width || point.Y < 0 || point.Y >= height) return result;
            if (point.X < band && dock != Edge.Left) result |= ResizeSides.Left;
            else if (point.X >= width - band && dock != Edge.Right) result |= ResizeSides.Right;
            if (point.Y < band && dock != Edge.Top) result |= ResizeSides.Top;
            else if (point.Y >= height - band && dock != Edge.Bottom) result |= ResizeSides.Bottom;
            return result;
        }

        public static Rectangle ResizeFrom(Rectangle start, Rectangle allowed, ResizeSides sides,
            System.Drawing.Point delta, System.Drawing.Size min)
        {
            int left = start.Left, top = start.Top, right = start.Right, bottom = start.Bottom;
            if ((sides & ResizeSides.Left) != 0) left = Math.Max(allowed.Left, Math.Min(right - min.Width, left + delta.X));
            if ((sides & ResizeSides.Right) != 0) right = Math.Min(allowed.Right, Math.Max(left + min.Width, right + delta.X));
            if ((sides & ResizeSides.Top) != 0) top = Math.Max(allowed.Top, Math.Min(bottom - min.Height, top + delta.Y));
            if ((sides & ResizeSides.Bottom) != 0) bottom = Math.Min(allowed.Bottom, Math.Max(top + min.Height, bottom + delta.Y));
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        public static Rectangle DockArea(Rectangle work, Rectangle display, Edge edge, bool screenBottom)
        {
            if (edge != Edge.Bottom || !screenBottom || display.Bottom <= work.Bottom) return work;
            return Rectangle.FromLTRB(work.Left, work.Top, work.Right, display.Bottom);
        }

        public static Edge SnapEdge(Rectangle window, Rectangle work, Rectangle display,
            System.Drawing.Point cursor, double maxDistance, bool screenBottom, Edge previous = Edge.None)
        {
            var area = DockArea(work, display, Edge.Bottom, screenBottom);
            bool onDisplay = display.Contains(cursor);
            bool atLeft = onDisplay && cursor.X <= work.Left + maxDistance && window.Left <= work.Left + maxDistance;
            bool atRight = onDisplay && cursor.X >= work.Right - 1 - maxDistance && window.Right >= work.Right - maxDistance;
            bool atBottom = screenBottom && onDisplay && display.Bottom - 1 - cursor.Y <= maxDistance &&
                window.Bottom >= area.Bottom - maxDistance;
            // When moving along a docked edge, keep it even if a corner is also close.
            switch (previous)
            {
                case Edge.Left: if (atLeft || Math.Abs(window.Left - area.Left) <= maxDistance) return previous; break;
                case Edge.Right: if (atRight || Math.Abs(window.Right - area.Right) <= maxDistance) return previous; break;
                case Edge.Top: if (Math.Abs(window.Top - area.Top) <= maxDistance) return previous; break;
                case Edge.Bottom: if (atBottom || Math.Abs(window.Bottom - area.Bottom) <= maxDistance) return previous; break;
            }
            if (atBottom) return Edge.Bottom;
            if (atLeft) return Edge.Left;
            if (atRight) return Edge.Right;
            return Nearest(window, area, maxDistance);
        }

        public static bool WithinOpenDock(Rectangle panel, Rectangle oldGrip, System.Drawing.Point cursor, Edge edge = Edge.Bottom)
        {
            if (panel.Contains(cursor) || oldGrip.Contains(cursor)) return true;
            if (oldGrip.IsEmpty) return false;
            // Keep the handoff from the grip to the panel open across a taskbar or transparent margin.
            if (Vertical(edge))
            {
                int top = Math.Max(panel.Top, oldGrip.Top), bottom = Math.Min(panel.Bottom, oldGrip.Bottom);
                return cursor.Y >= top && cursor.Y < bottom && (edge == Edge.Left
                    ? cursor.X >= oldGrip.Right && cursor.X < panel.Left
                    : cursor.X >= panel.Right && cursor.X < oldGrip.Left);
            }
            int left = Math.Max(panel.Left, oldGrip.Left), right = Math.Min(panel.Right, oldGrip.Right);
            return cursor.X >= left && cursor.X < right && (edge == Edge.Top
                ? cursor.Y >= oldGrip.Bottom && cursor.Y < panel.Top
                : cursor.Y >= panel.Bottom && cursor.Y < oldGrip.Top);
        }

        public static Edge Nearest(Rectangle window, Rectangle area, double maxDistance)
        {
            double[] distances = { Math.Abs(window.Left - area.Left), Math.Abs(window.Right - area.Right),
                Math.Abs(window.Top - area.Top), Math.Abs(window.Bottom - area.Bottom) };
            Edge edge = Edge.None;
            for (int i = 0; i < distances.Length; i++)
                if (distances[i] <= maxDistance) { edge = (Edge)(i + 1); maxDistance = distances[i] - 0.01; }
            return edge;
        }

        public static System.Drawing.Point Position(Rectangle area, System.Drawing.Size window, Edge edge,
            double anchor, double normalX, double normalY)
        {
            int w = Math.Max(0, area.Width - window.Width);
            int h = Math.Max(0, area.Height - window.Height);
            int x = (int)Math.Round(w * Unit(normalX)), y = (int)Math.Round(h * Unit(normalY));
            if (Vertical(edge))
            {
                x = edge == Edge.Right ? w : 0;
                y = Math.Max(0, Math.Min(h, (int)Math.Round(area.Height * Unit(anchor) - window.Height / 2.0)));
            }
            else if (edge != Edge.None)
            {
                x = Math.Max(0, Math.Min(w, (int)Math.Round(area.Width * Unit(anchor) - window.Width / 2.0)));
                y = edge == Edge.Bottom ? h : 0;
            }
            return new System.Drawing.Point(area.Left + x, area.Top + y);
        }
    }
}
