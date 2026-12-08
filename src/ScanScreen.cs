using System;
using System.Drawing;
using System.Drawing.Imaging;

namespace TextOutline
{
    // Ties the screen pixels of a picked window to the drawing, from the mouse positions of the two
    // clicks alone. Grabbing the screen shows the point cloud exactly as the user sees it; a fresh
    // off-screen render of the view may hold few or none of its points. No AutoCAD dependency.
    //
    // In a parallel view, moving right by one drawing unit moves the same number of pixels as moving
    // up by one unit. So the two clicks give that number twice (once across, once up); when both agree,
    // the mouse really was on the picked points (no snap, no typed coordinates) and the map is exact.
    public sealed class ScreenMap
    {
        public Rectangle Rect;              // screen rectangle to grab (inside the picked window)
        public double PixelsPerUnit;
        Point first;                        // screen position of the first picked corner

        // c1, c2: mouse positions at the two picks. across, up: the second corner's offset from the
        // first in drawing units, along the view's right and up directions. inset: pixels left out at
        // each edge (crosshair and rubber-band lines run along the edges).
        public static ScreenMap Calibrate(Point c1, Point c2, double across, double up, int inset, out string why)
        {
            why = "";
            int sx = c2.X - c1.X, sy = c2.Y - c1.Y;
            if (Math.Abs(sx) < 16 + (2 * inset) || Math.Abs(sy) < 8 + (2 * inset))
            {
                why = "the window is too small on screen";
                return null;
            }
            if (Math.Abs(across) < 1e-12 || Math.Abs(up) < 1e-12)
            {
                why = "the window has no size in the view";
                return null;
            }
            double kx = sx / across, ky = -sy / up;         // screen y runs down
            if (kx <= 0 || ky <= 0)
            {
                why = "the mouse was not on the picked corners";
                return null;
            }
            // The two scales must predict each other's span to within a few pixels.
            if (Math.Abs(kx - ky) * Math.Max(Math.Abs(across), Math.Abs(up)) > 3)
            {
                why = "the mouse was not on the picked corners (snap or typed coordinates)";
                return null;
            }
            ScreenMap m = new ScreenMap();
            m.first = c1;
            m.PixelsPerUnit = ((kx * Math.Abs(sx)) + (ky * Math.Abs(sy))) / (Math.Abs(sx) + Math.Abs(sy));
            m.Rect = Rectangle.FromLTRB(Math.Min(c1.X, c2.X) + inset, Math.Min(c1.Y, c2.Y) + inset,
                                        Math.Max(c1.X, c2.X) - inset, Math.Max(c1.Y, c2.Y) - inset);
            return m;
        }

        // A pixel of the grabbed image as an offset from the first picked corner, in drawing units
        // along the view's right and up directions.
        public void PixelToView(double px, double py, out double across, out double up)
        {
            across = (Rect.X + px - first.X) / PixelsPerUnit;
            up = -(Rect.Y + py - first.Y) / PixelsPerUnit;
        }

        // The screen as it is now inside Rect (null if Windows refuses).
        public Bitmap Grab()
        {
            try
            {
                Bitmap b = new Bitmap(Rect.Width, Rect.Height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(b))
                    g.CopyFromScreen(Rect.Location, Point.Empty, Rect.Size, CopyPixelOperation.SourceCopy);
                return b;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
