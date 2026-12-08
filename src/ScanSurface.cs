using System;
using System.Collections.Generic;
using System.Drawing;

namespace TextOutline
{
    // One guess at which pixels of a capture are letters.
    public sealed class InkCandidate
    {
        public string Name;
        public InkImage Ink;
        public bool LightLetters;
        public bool PointMode;          // letter and surface points were told apart
        public int GapRadius;           // radius that joins separate scan points (0 = none)
        public InkImage Outside;        // empty view beyond the scan's edge (null = none); not letters
    }

    // Finds letters that differ from the surface around them only a little, the way real scans show
    // them: dense noisy points, a colour ramp across the view (elevation colouring), shading on
    // engraved letters, CAD lines in the window. Each pixel is compared with the surface colour around
    // it instead of with one threshold for the whole window. No AutoCAD dependency.
    public static class ScanSurface
    {
        public static List<InkCandidate> Candidates(Bitmap bmp)
        {
            List<InkCandidate> list = new List<InkCandidate>();
            int w = bmp.Width, h = bmp.Height, n = w * h;
            int[] rgb;
            InkImage.GrayOf(bmp, out rgb);

            // 1. The empty view background between points (one flat colour), if there is one.
            InkImage known = new InkImage(w, h);
            bool[] canvas = CanvasMask(rgb, w, h);
            int nKnown = 0;
            for (int i = 0; i < n; i++) if (!canvas[i]) { known.P[i] = true; nKnown++; }
            if (nKnown < Math.Max(30, n / 500)) return list;
            bool hasCanvas = nKnown < n;

            // 2. Join separate points into a surface, and give the gaps the colour of the nearest point.
            int gap = hasCanvas ? known.PointGapRadius() : 0;
            InkImage surface = gap > 0 ? known.Close(gap) : known;
            float[] r = new float[n], g = new float[n], b = new float[n];
            FillFromNearest(rgb, known, surface, w, h, r, g, b);

            // Empty view beyond the edge of the scan (not the small gaps between points), plus a thin
            // strip of scan along it: the scan's edge often looks darker or lighter than the rest.
            InkImage outside = null;
            if (hasCanvas)
            {
                InkImage near = known.Dilate(Math.Max(4, gap + 2));
                outside = new InkImage(w, h);
                int nOut = 0;
                for (int i = 0; i < n; i++) if (!near.P[i]) { outside.P[i] = true; nOut++; }
                outside = nOut == 0 ? null : outside.Dilate(Math.Max(4, gap + 2) + 6);
            }

            if (hasCanvas)
            {
                // The points themselves may be the letters (text cut out of the scan, or only the
                // letters are coloured to show).
                double canvasLum = 0, pointLum = 0;
                int nc = 0;
                for (int i = 0; i < n; i++)
                {
                    double l = Lum(rgb[i]);
                    if (canvas[i]) { canvasLum += l; nc++; } else pointLum += l;
                }
                list.Add(new InkCandidate
                {
                    Name = "points",
                    Ink = surface,
                    GapRadius = gap,
                    LightLetters = pointLum / Math.Max(1, nKnown) > canvasLum / Math.Max(1, nc),
                });
            }

            // 3. Local colour difference: a little smoothing to average out point noise, minus the
            // surface colour over a wide box (which follows colour ramps and shading).
            float[] wt = new float[n];
            for (int i = 0; i < n; i++) wt[i] = surface.P[i] ? 1f : 0f;
            const int rs = 2;
            int rl = Math.Max(8, Math.Min(w, h) / 3);
            float[][] small = BoxMean(new float[][] { r, g, b }, wt, w, h, rs);
            float[][] wide = BoxMean(new float[][] { r, g, b }, wt, w, h, rl);
            float[][] d = Diff(small, wide, surface);

            // Second pass: the wide box should see only surface, so leave the clearly different
            // pixels (probably letters) out of it and measure again.
            float[] f = Project(d, surface, Principal(d, surface));
            double med, mad;
            Spread(f, surface, out med, out mad);
            float[] wt2 = new float[n];
            for (int i = 0; i < n; i++) wt2[i] = surface.P[i] && Math.Abs(f[i] - med) <= 2.5 * mad ? 1f : 0f;
            float[][] wide2 = BoxMean(new float[][] { r, g, b }, wt2, w, h, rl);
            float[] w2 = BoxSum(wt2, w, h, rl);
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < n; i++)
                    if (w2[i] <= 0) wide2[c][i] = wide[c][i];
            d = Diff(small, wide2, surface);
            double[] axis = Principal(d, surface);

            // Each side (letters lighter, letters darker) at two cuts: halfway between surface and
            // letters (true stroke width), and nearer the letters (thinner, keeps touching letters apart
            // where the scan bleeds around them).
            InkImage[] sides = new InkImage[2];
            for (int s = 0; s < 2; s++)
            {
                int side = s == 0 ? 1 : -1;
                foreach (double frac in new double[] { 0.5, 0.75 })
                {
                    InkImage ink = Side(d, surface, axis, side, frac, rl);
                    if (ink == null) break;
                    if (frac == 0.5) sides[s] = ink;
                    double lum = 0;
                    for (int i = 0; i < n; i++)
                        if (ink.P[i]) lum += (0.299 * d[0][i]) + (0.587 * d[1][i]) + (0.114 * d[2][i]);
                    list.Add(new InkCandidate
                    {
                        Name = (side > 0 ? "lighter" : "darker") + (frac == 0.5 ? "" : "-thin"),
                        Ink = ink,
                        Outside = outside,
                        PointMode = true,
                        LightLetters = lum > 0,
                    });
                }
            }

            // Engraved or raised letters lit from one side: a shadow edge next to a bright edge, with
            // the inside the same colour as the surface. Both edges together (joined by the clean-up)
            // make the stroke.
            if (sides[0] != null && sides[1] != null)
            {
                InkImage both = new InkImage(w, h);
                for (int i = 0; i < n; i++) both.P[i] = sides[0].P[i] || sides[1].P[i];
                list.Add(new InkCandidate { Name = "edges", Ink = both, Outside = outside, PointMode = true, LightLetters = false });
            }
            return list;
        }

        static double Lum(int c)
        {
            return (0.299 * ((c >> 16) & 255)) + (0.587 * ((c >> 8) & 255)) + (0.114 * (c & 255));
        }

        // Pixels of the most common colour that sit in flat patches of it. Screenshots that went
        // through JPEG are not exactly flat, so colours within a few levels count as the same.
        static bool[] CanvasMask(int[] rgb, int w, int h)
        {
            int n = rgb.Length;
            bool[] canvas = new bool[n];
            Dictionary<int, int> freq = new Dictionary<int, int>();
            foreach (int c in rgb) { int k; freq.TryGetValue(c, out k); freq[c] = k + 1; }
            int mode = 0, modeN = 0;
            foreach (KeyValuePair<int, int> kv in freq) if (kv.Value > modeN) { modeN = kv.Value; mode = kv.Key; }
            if (modeN < n / 200) return canvas;

            int mr = (mode >> 16) & 255, mg = (mode >> 8) & 255, mb = mode & 255;
            const int tol = 6;
            bool[] near = new bool[n];
            for (int i = 0; i < n; i++)
            {
                int c = rgb[i];
                near[i] = Math.Abs(((c >> 16) & 255) - mr) <= tol && Math.Abs(((c >> 8) & 255) - mg) <= tol
                          && Math.Abs((c & 255) - mb) <= tol;
            }
            // Flat core: the pixel and nearly all its neighbours have that colour.
            bool[] core = new bool[n];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w) + x;
                    if (!near[i]) continue;
                    int k = 0, t = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            t++;
                            if (near[(yy * w) + xx]) k++;
                        }
                    core[i] = k >= t - 1;
                }
            int count = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w) + x;
                    if (!near[i]) continue;
                    bool on = core[i];
                    for (int dy = -1; dy <= 1 && !on; dy++)
                        for (int dx = -1; dx <= 1 && !on; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx >= 0 && yy >= 0 && xx < w && yy < h && core[(yy * w) + xx]) on = true;
                        }
                    canvas[i] = on;
                    if (on) count++;
                }
            if (count < n / 100) return new bool[n];
            return canvas;
        }

        // Each pixel of 'surface' that is not a scan point takes the colour of the nearest point.
        static void FillFromNearest(int[] rgb, InkImage known, InkImage surface, int w, int h,
                                    float[] r, float[] g, float[] b)
        {
            int n = rgb.Length;
            int[] src = new int[n];
            Queue<int> q = new Queue<int>();
            for (int i = 0; i < n; i++)
            {
                src[i] = -1;
                if (known.P[i]) { src[i] = i; q.Enqueue(i); }
            }
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int cx = c % w, cy = c / w;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = cx + dx, yy = cy + dy;
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                        int j = (yy * w) + xx;
                        if (src[j] >= 0 || !surface.P[j]) continue;
                        src[j] = src[c];
                        q.Enqueue(j);
                    }
            }
            for (int i = 0; i < n; i++)
            {
                if (src[i] < 0) continue;
                int c = rgb[src[i]];
                r[i] = (c >> 16) & 255;
                g[i] = (c >> 8) & 255;
                b[i] = c & 255;
            }
        }

        // Sum of v over the (2r+1)^2 box around each pixel, clipped at the image edge.
        static float[] BoxSum(float[] v, int w, int h, int r)
        {
            double[] s = new double[(w + 1) * (h + 1)];
            for (int y = 0; y < h; y++)
            {
                double row = 0;
                for (int x = 0; x < w; x++)
                {
                    row += v[(y * w) + x];
                    s[((y + 1) * (w + 1)) + x + 1] = s[(y * (w + 1)) + x + 1] + row;
                }
            }
            float[] o = new float[w * h];
            for (int y = 0; y < h; y++)
            {
                int y0 = Math.Max(0, y - r), y1 = Math.Min(h, y + r + 1);
                for (int x = 0; x < w; x++)
                {
                    int x0 = Math.Max(0, x - r), x1 = Math.Min(w, x + r + 1);
                    o[(y * w) + x] = (float)(s[(y1 * (w + 1)) + x1] - s[(y0 * (w + 1)) + x1]
                                             - s[(y1 * (w + 1)) + x0] + s[(y0 * (w + 1)) + x0]);
                }
            }
            return o;
        }

        // Weighted box average of each channel (pixels with weight 0 do not count).
        static float[][] BoxMean(float[][] ch, float[] wt, int w, int h, int r)
        {
            int n = w * h;
            float[] ws = BoxSum(wt, w, h, r);
            float[][] o = new float[ch.Length][];
            float[] tmp = new float[n];
            for (int c = 0; c < ch.Length; c++)
            {
                for (int i = 0; i < n; i++) tmp[i] = ch[c][i] * wt[i];
                float[] s = BoxSum(tmp, w, h, r);
                for (int i = 0; i < n; i++) s[i] = ws[i] > 0 ? s[i] / ws[i] : 0;
                o[c] = s;
            }
            return o;
        }

        static float[][] Diff(float[][] a, float[][] b, InkImage mask)
        {
            int n = mask.P.Length;
            float[][] d = new float[3][];
            for (int c = 0; c < 3; c++)
            {
                d[c] = new float[n];
                for (int i = 0; i < n; i++) if (mask.P[i]) d[c][i] = a[c][i] - b[c][i];
            }
            return d;
        }

        // Direction (in RGB) along which the colour differences vary most.
        static double[] Principal(float[][] d, InkImage mask)
        {
            double[,] cov = new double[3, 3];
            int n = 0;
            for (int i = 0; i < mask.P.Length; i++)
            {
                if (!mask.P[i]) continue;
                n++;
                for (int a = 0; a < 3; a++)
                    for (int c = 0; c < 3; c++) cov[a, c] += (double)d[a][i] * d[c][i];
            }
            double[] v = { 0.299, 0.587, 0.114 };
            for (int it = 0; it < 50; it++)
            {
                double[] nv = new double[3];
                for (int a = 0; a < 3; a++)
                    for (int c = 0; c < 3; c++) nv[a] += cov[a, c] * v[c];
                double len = Math.Sqrt((nv[0] * nv[0]) + (nv[1] * nv[1]) + (nv[2] * nv[2]));
                if (len < 1e-12) break;
                for (int a = 0; a < 3; a++) v[a] = nv[a] / len;
            }
            // Point it the way brightness grows, so "+" means lighter.
            if ((0.299 * v[0]) + (0.587 * v[1]) + (0.114 * v[2]) < 0) for (int a = 0; a < 3; a++) v[a] = -v[a];
            return v;
        }

        static float[] Project(float[][] d, InkImage mask, double[] v)
        {
            float[] f = new float[mask.P.Length];
            for (int i = 0; i < f.Length; i++)
                if (mask.P[i]) f[i] = (float)((d[0][i] * v[0]) + (d[1][i] * v[1]) + (d[2][i] * v[2]));
            return f;
        }

        // Median and robust spread (scaled MAD) of f over the mask.
        static void Spread(float[] f, InkImage mask, out double med, out double mad)
        {
            List<float> vals = new List<float>();
            int step = Math.Max(1, mask.P.Length / 200000);
            for (int i = 0; i < f.Length; i += step) if (mask.P[i]) vals.Add(f[i]);
            if (vals.Count == 0) { med = 0; mad = 1; return; }
            vals.Sort();
            med = vals[vals.Count / 2];
            List<float> dev = new List<float>(vals.Count);
            foreach (float x in vals) dev.Add((float)Math.Abs(x - med));
            dev.Sort();
            mad = Math.Max(0.5, 1.4826 * dev[dev.Count / 2]);
        }

        // Letters on one side (+1 lighter, -1 darker) of the surface: the clear outliers on that side
        // set the direction (re-aimed at them a few times), the threshold goes midway between the
        // surface and the letters.
        static InkImage Side(float[][] d, InkImage mask, double[] axis, int side, double frac, int radius)
        {
            int n = mask.P.Length;
            double[] v = { axis[0] * side, axis[1] * side, axis[2] * side };
            for (int it = 0; ; it++)
            {
                float[] f = Project(d, mask, v);
                double med, mad;
                Spread(f, mask, out med, out mad);
                double cut = med + (2.5 * mad);
                double[] mIn = new double[3], mOut = new double[3];
                int nIn = 0, nOut = 0;
                List<float> tail = new List<float>();
                int step = Math.Max(1, n / 200000);
                for (int i = 0; i < n; i++)
                {
                    if (!mask.P[i]) continue;
                    if (f[i] > cut)
                    {
                        nIn++;
                        if (i % step == 0) tail.Add(f[i]);
                        for (int c = 0; c < 3; c++) mIn[c] += d[c][i];
                    }
                    else
                    {
                        nOut++;
                        for (int c = 0; c < 3; c++) mOut[c] += d[c][i];
                    }
                }
                if (nIn < Math.Max(20, n / 2000) || tail.Count == 0) return null;

                double[] nv = new double[3];
                for (int c = 0; c < 3; c++) nv[c] = (mIn[c] / nIn) - (mOut[c] / Math.Max(1, nOut));
                double len = Math.Sqrt((nv[0] * nv[0]) + (nv[1] * nv[1]) + (nv[2] * nv[2]));
                if (it < 3 && len > 1e-9)
                {
                    for (int c = 0; c < 3; c++) v[c] = nv[c] / len;
                    continue;
                }
                // How strong the letters are nearby: scans fade across a window (range, angle, lighting),
                // so the cut follows the letter points around each pixel, not one value for all.
                tail.Sort();
                double global = tail[tail.Count / 2];
                float[] fw = new float[n], tw = new float[n];
                for (int i = 0; i < n; i++)
                    if (mask.P[i] && f[i] > cut) { fw[i] = f[i]; tw[i] = 1; }
                float[] sumF = BoxSum(fw, mask.W, mask.H, radius), sumT = BoxSum(tw, mask.W, mask.H, radius);
                InkImage ink = new InkImage(mask.W, mask.H);
                for (int i = 0; i < n; i++)
                {
                    if (!mask.P[i]) continue;
                    double strong = sumT[i] >= 5 ? sumF[i] / sumT[i] : global;
                    ink.P[i] = f[i] > med + (frac * (strong - med)) && f[i] > cut - mad;
                }
                return ink;
            }
        }
    }
}
