using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using TextOutline;

// Checks TXSCAN's image side without AutoCAD: fake point-cloud captures (text drawn in a known
// font, turned, broken into scattered dots with noise) must come back level, read correctly by
// Windows OCR (when this PC has it) and matched to the right font.
static class ScanTest
{
    static int passed, failed;

    static int Main(string[] args)
    {
        bool ocr = !(args.Length > 0 && args[0] == "--no-ocr");
        List<FontCandidate> fonts = Candidates();
        Console.WriteLine("{0} candidate font styles", fonts.Count);

        Case("painted marking: light dots on dark, Arial Bold, 23 deg", "PARKING 12", "Arial", FontStyle.Bold,
             23, true, 3, fonts, ocr, "Arial Bold");
        Case("engraved plate: dark dots on light, Times New Roman, -8 deg", "Station 4", "Times New Roman", FontStyle.Regular,
             -8, false, 3, fonts, ocr, "Times New Roman");
        Case("upside-down text: Verdana, 170 deg", "EXIT 3", "Verdana", FontStyle.Regular,
             170, true, 3, fonts, ocr, "Verdana");
        Case("solid capture (no dots): Courier New, 0 deg", "CODE 77", "Courier New", FontStyle.Regular,
             0, false, 0, fonts, ocr, "Courier New");

        // Views that a single brightness threshold cannot split (from real TXSCAN failures).
        Scene("intensity view: letters a different colour in dense noisy points, fading", Kind.Intensity,
              "Harbour View", "Times New Roman", FontStyle.Regular, 0, fonts, ocr, true);
        Scene("only the letters are points, white CAD lines above them", Kind.LettersAndLines,
              "Harbour View", "Georgia", FontStyle.Bold, 4, fonts, ocr, true);
        Scene("engraved capitals in elevation colours (shadow and highlight edges only)", Kind.Engraved,
              "STATION HOUSE", "Times New Roman", FontStyle.Regular, 0, fonts, ocr, false);

        TwoLines(fonts, ocr);
        FontChoiceChecks();
        ScreenMapChecks();

        // Corner mapping round trip.
        InkImage blank = new InkImage(300, 120);
        PointF q = blank.RotatedPoint(37, 40, 90);
        PointF back = blank.UnrotatedPoint(37, q.X, q.Y);
        Check("rotate / unrotate point round trip", Math.Abs(back.X - 40) < 1e-3 && Math.Abs(back.Y - 90) < 1e-3);

        Console.WriteLine();
        Console.WriteLine("{0} passed, {1} failed", passed, failed);
        return failed == 0 ? 0 : 1;
    }

    static List<FontCandidate> Candidates()
    {
        string[] names = { "Arial", "Times New Roman", "Courier New", "Verdana", "Georgia", "Consolas",
                           "Segoe UI", "Tahoma", "Calibri", "Impact", "Trebuchet MS", "Comic Sans MS" };
        List<FontCandidate> list = new List<FontCandidate>();
        using (InstalledFontCollection ifc = new InstalledFontCollection())
            foreach (FontFamily f in ifc.Families)
                if (Array.IndexOf(names, f.Name) >= 0)
                    foreach (FontStyle s in new FontStyle[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic })
                        if (f.IsStyleAvailable(s)) list.Add(FontCandidate.TrueType(f, s));
        return list;
    }

    static void Case(string title, string text, string family, FontStyle style, double angle, bool light,
                     int dotSpacing, List<FontCandidate> fonts, bool ocr, string expectFont)
    {
        Console.WriteLine();
        Console.WriteLine("-- " + title);
        Bitmap cap = FakeCapture(text, new FontFamily(family), style, angle, light, dotSpacing, 12345);
        Stopwatch sw = Stopwatch.StartNew();
        ScanResult r = ScanText.Analyze(cap, ocr, null);
        long tAnalyze = sw.ElapsedMilliseconds;
        string dump = Environment.GetEnvironmentVariable("TXSCAN_DUMP");
        if (!string.IsNullOrEmpty(dump))
        {
            string tag = text.Replace(" ", "_");
            cap.Save(System.IO.Path.Combine(dump, tag + "-capture.png"), ImageFormat.Png);
            r.Clean.ToBitmap(0).Save(System.IO.Path.Combine(dump, tag + "-clean.png"), ImageFormat.Png);
            if (r.Level != null) r.Level.ToBitmap(8).Save(System.IO.Path.Combine(dump, tag + "-level.png"), ImageFormat.Png);
        }

        double want = angle;
        double err = Math.Abs(Norm(r.AngleDeg - want));
        if (!ocr) err = Math.Min(err, Math.Abs(Norm(r.AngleDeg - want + 180)));
        Check(string.Format("  text direction found: {0:F2} deg (true {1})", r.AngleDeg, angle), err <= 1.5);
        Check("  letters are " + (light ? "lighter" : "darker") + " than background", r.LightLetters == light);
        if (dotSpacing > 0) Check("  scan points classified (letter vs surface)", r.PointMode);

        string read = r.Text;
        if (ocr)
        {
            bool same = Squash(read) == Squash(text);
            Check(string.Format("  OCR read \"{0}\"{1}", read, r.OcrError.Length > 0 ? " (" + r.OcrError + ")" : ""), same);
        }
        sw.Restart();
        List<FontMatch> top = ocr ? FontMatcher.Rank(r.Level, text, fonts, 5) : FontMatcher.RankBothWays(r, text, fonts, 5);
        long tRank = sw.ElapsedMilliseconds;
        for (int i = 0; i < top.Count; i++)
            Console.WriteLine("     {0}. {1,-28} score {2:F3}  width {3:F2}  slant {4}", i + 1, top[i].Font.Name, top[i].Score,
                              top[i].WidthFactor, top[i].ObliqueDeg);
        Check("  best font is " + expectFont, top.Count > 0 && top[0].Font.Name == expectFont);
        Console.WriteLine("     analyse {0} ms, rank {1} ms", tAnalyze, tRank);
    }

    // Draws the text, turns it, then samples it like a scanner: dots on a jittered grid, a little
    // intensity noise and random stray points.
    static Bitmap FakeCapture(string text, FontFamily family, FontStyle style, double angle, bool light, int spacing, int seed)
    {
        const int W = 900, H = 500;
        Random rnd = new Random(seed);
        bool[] mask = new bool[W * H];
        using (Bitmap m = new Bitmap(W, H, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(m))
            using (GraphicsPath p = new GraphicsPath())
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // Real letters keep the font's exact spacing: lay out large, then scale to 90 px.
                p.AddString(text, family, (int)style, 2000, new PointF(0, 0), StringFormat.GenericTypographic);
                using (Matrix down = new Matrix(0.045f, 0, 0, 0.045f, 0, 0)) p.Transform(down);
                RectangleF b = p.GetBounds();
                g.TranslateTransform(W / 2f, H / 2f);
                g.RotateTransform(-(float)angle);                 // screen y is down: negative = anticlockwise
                g.TranslateTransform(-b.X - (b.Width / 2), -b.Y - (b.Height / 2));
                g.FillPath(Brushes.Black, p);
            }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    mask[(y * W) + x] = m.GetPixel(x, y).R < 128;
        }

        return Sample(mask, W, H, light, spacing, rnd);
    }

    // Samples a letter mask like a scanner: dots on a jittered grid, intensity noise, stray points.
    static Bitmap Sample(bool[] mask, int W, int H, bool light, int spacing, Random rnd)
    {
        Bitmap cap = new Bitmap(W, H, PixelFormat.Format24bppRgb);
        Color bg = light ? Color.FromArgb(25, 25, 30) : Color.FromArgb(225, 222, 215);
        using (Graphics g = Graphics.FromImage(cap)) g.Clear(spacing > 0 ? (light ? Color.Black : Color.White) : bg);
        if (spacing == 0)
        {
            for (int i = 0; i < mask.Length; i++)
                if (mask[i]) cap.SetPixel(i % W, i / W, light ? Color.FromArgb(230, 230, 230) : Color.FromArgb(40, 40, 40));
            return cap;
        }
        for (int gy = 0; gy < H; gy += spacing)
            for (int gx = 0; gx < W; gx += spacing)
            {
                int x = gx + rnd.Next(spacing), y = gy + rnd.Next(spacing);
                if (x >= W || y >= H) continue;
                bool letter = mask[(y * W) + x];
                int v = letter ? (light ? 200 : 50) : (light ? 60 : 190);
                v = Math.Max(0, Math.Min(255, v + rnd.Next(-40, 41)));
                cap.SetPixel(x, y, Color.FromArgb(v, v, v));
            }
        for (int i = 0; i < 300; i++)
        {
            int v = light ? 220 : 30;
            cap.SetPixel(rnd.Next(W), rnd.Next(H), Color.FromArgb(v, v, v));
        }
        return cap;
    }

    // One window around two lines of different sizes: each line must come back on its own, with its
    // own box, text and font, so one selection is enough.
    static void TwoLines(List<FontCandidate> fonts, bool ocr)
    {
        Console.WriteLine();
        Console.WriteLine("-- two lines in one window: Arial Bold 80 px over Verdana 60 px, 6 deg");
        string[] texts = { "HARBOUR VIEW", "Est. 1987" };
        string[] families = { "Arial", "Verdana" };
        FontStyle[] styles = { FontStyle.Bold, FontStyle.Regular };
        float[] heights = { 80, 60 };
        const int W = 1000, H = 420;
        const double angle = 6;
        SizeF[] sizes = new SizeF[2];
        bool[] mask = new bool[W * H];
        using (Bitmap m = new Bitmap(W, H, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(m))
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(W / 2f, H / 2f);
                g.RotateTransform(-(float)angle);
                float y = -110;
                for (int i = 0; i < 2; i++)
                    using (GraphicsPath p = new GraphicsPath())
                    {
                        p.AddString(texts[i], new FontFamily(families[i]), (int)styles[i], 2000, new PointF(0, 0), StringFormat.GenericTypographic);
                        float k = heights[i] / p.GetBounds().Height;
                        using (Matrix down = new Matrix(k, 0, 0, k, 0, 0)) p.Transform(down);
                        RectangleF b = p.GetBounds();
                        sizes[i] = b.Size;
                        using (Matrix move = new Matrix(1, 0, 0, 1, -b.X - (b.Width / 2), y - b.Y)) p.Transform(move);
                        g.FillPath(Brushes.Black, p);
                        y += b.Height + 45;
                    }
            }
            for (int yy = 0; yy < H; yy++)
                for (int xx = 0; xx < W; xx++)
                    mask[(yy * W) + xx] = m.GetPixel(xx, yy).R < 128;
        }
        Bitmap cap = Sample(mask, W, H, true, 3, new Random(4242));
        ScanResult r = ScanText.Analyze(cap, ocr, null);
        string dump = Environment.GetEnvironmentVariable("TXSCAN_DUMP");
        if (!string.IsNullOrEmpty(dump))
        {
            cap.Save(System.IO.Path.Combine(dump, "TwoLines-capture.png"), ImageFormat.Png);
            if (r.Level != null) r.Level.ToBitmap(8).Save(System.IO.Path.Combine(dump, "TwoLines-level.png"), ImageFormat.Png);
        }
        if (!Check(string.Format("  lines found: {0} (true 2)", r.Lines.Count), r.Lines.Count == 2)) return;
        for (int i = 0; i < 2; i++)
        {
            ScanResult l = r.Lines[i];
            double err = Math.Abs(Norm(l.AngleDeg - angle));
            if (!ocr) err = Math.Min(err, Math.Abs(Norm(l.AngleDeg - angle + 180)));
            // Without OCR the block may be upside down; then the lines come bottom first.
            int t = Math.Abs(Norm(l.AngleDeg - angle)) <= 90 ? i : 1 - i;
            Check(string.Format("  line {0}: direction {1:F2} deg, box {2} x {3} px (true {4:F0} x {5:F0})", i + 1, l.AngleDeg,
                                l.Level.W, l.Level.H, sizes[t].Width, sizes[t].Height),
                  err <= 1.5 && Math.Abs(l.Level.W - sizes[t].Width) <= 0.06 * sizes[t].Width
                  && Math.Abs(l.Level.H - sizes[t].Height) <= 0.15 * sizes[t].Height);
            // Letters and digits only: a full stop next to much bigger letters is dropped as a speck.
            if (ocr) Check(string.Format("  line {0}: OCR read \"{1}\"", i + 1, l.Text),
                           Squash(l.Text).Replace(".", "") == Squash(texts[t]).Replace(".", ""));
            List<FontMatch> top = ocr ? FontMatcher.Rank(l.Level, texts[t], fonts, 3) : FontMatcher.RankBothWays(l, texts[t], fonts, 3);
            string want = families[t] + (styles[t] == FontStyle.Bold ? " Bold" : "");
            Check(string.Format("  line {0}: best font is {1} (got {2})", i + 1, want, top.Count > 0 ? top[0].Font.Name : "none"),
                  top.Count > 0 && top[0].Font.Name == want);
        }
    }

    // A font set by hand in the dialog: family, Bold and Italic on or off, as near as the family allows.
    static void FontChoiceChecks()
    {
        Console.WriteLine();
        Console.WriteLine("-- font chosen by hand: Bold and Italic applied, removed, or stood in for");
        FontFamily arial = new FontFamily("Arial"), times = new FontFamily("Times New Roman");
        List<FontCandidate> all = new List<FontCandidate>();
        foreach (FontStyle s in new FontStyle[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic })
        {
            all.Add(FontCandidate.TrueType(arial, s));
            all.Add(FontCandidate.TrueType(times, s));
        }
        double slant;
        string note;
        FontCandidate f = FontChoice.Resolve(all, "Arial", true, true, out slant, out note);
        Check("  Bold + Italic on: " + f.Name, f.Style == (FontStyle.Bold | FontStyle.Italic) && slant == 0 && note == "");
        f = FontChoice.Resolve(all, "Arial", false, true, out slant, out note);
        Check("  Bold removed, Italic kept: " + f.Name, f.Style == FontStyle.Italic && slant == 0);
        f = FontChoice.Resolve(all, "arial", false, false, out slant, out note);
        Check("  both removed: " + f.Name, f.Style == FontStyle.Regular && slant == 0 && note == "");

        // A family with no italic face and one that only comes in bold.
        List<FontCandidate> few = new List<FontCandidate>();
        few.Add(FontCandidate.TrueType(arial, FontStyle.Regular));
        few.Add(FontCandidate.TrueType(arial, FontStyle.Bold));
        few.Add(FontCandidate.TrueType(times, FontStyle.Bold));
        f = FontChoice.Resolve(few, "Arial", true, true, out slant, out note);
        Check("  no italic face: bold kept, slanted instead (" + note + ")",
              f.Style == FontStyle.Bold && slant == FontChoice.SlantDeg && note.Length > 0);
        f = FontChoice.Resolve(few, "Times New Roman", false, false, out slant, out note);
        Check("  bold-only family stays bold (" + note + ")", f.Style == FontStyle.Bold && note.Length > 0);
        bool isShx, hasBold, hasNotBold, hasItalic;
        FontChoice.Abilities(few, "Times New Roman", out isShx, out hasBold, out hasNotBold, out hasItalic);
        Check("  bold-only family: Bold cannot be switched off", hasBold && !hasNotBold && !hasItalic && !isShx);
        Check("  unknown family gives no font", FontChoice.Resolve(few, "No Such Font", false, false, out slant, out note) == null);
        List<string> names = FontChoice.Families(all);
        Check("  font list has each family once: " + string.Join(", ", names.ToArray()),
              names.Count == 2 && names[0] == "Arial" && names[1] == "Times New Roman");

        // A hand-picked font is fitted and scored like a ranked one.
        InkImage scan = FontMatcher.Draw(all[0], "Station 4", 0, 0.1);
        FontMatch right = FontMatcher.Fit(scan, "Station 4", all[0], 0), wrong = FontMatcher.Fit(scan, "Station 4", all[1], 0);
        FontMatch slanted = FontMatcher.Fit(scan, "Station 4", all[0], FontChoice.SlantDeg);
        Check(string.Format("  the true font fits {0:P0}, another {1:P0}, the true one slanted {2:P0}", right.Score, wrong.Score, slanted.Score),
              right.Score > 0.95 && wrong.Score < right.Score - 0.05 && slanted.Score < right.Score - 0.05 && slanted.ObliqueDeg == FontChoice.SlantDeg);
    }

    // TXSCAN ties screen pixels to the drawing from the mouse positions of the two picks.
    static void ScreenMapChecks()
    {
        Console.WriteLine();
        Console.WriteLine("-- screen grab: mouse positions of the two picks give the pixel-to-drawing map");
        // A view at 37.5 pixels per unit; window picked from top-right to bottom-left.
        const double k = 37.5;
        double across = -18.4, up = -4.56;
        Point c1 = new Point(1400, 300), c2 = new Point(c1.X + (int)Math.Round(k * across), c1.Y - (int)Math.Round(k * up));
        string why;
        ScreenMap m = ScreenMap.Calibrate(c1, c2, across, up, 4, out why);
        if (Check("  mouse on both corners: map accepted " + why, m != null))
        {
            Check(string.Format("  scale {0:F2} pixels per unit (true {1})", m.PixelsPerUnit, k), Math.Abs(m.PixelsPerUnit - k) < 0.1);
            Check("  grab rectangle lies inside the picked window",
                  m.Rect.Left == c2.X + 4 && m.Rect.Right == c1.X - 4 && m.Rect.Top == c1.Y + 4 && m.Rect.Bottom == c2.Y - 4);
            double a, u;
            m.PixelToView(c2.X - m.Rect.X, c2.Y - m.Rect.Y, out a, out u);          // the second corner
            Check(string.Format("  second corner maps back to ({0:F2}, {1:F2}) units", a, u),
                  Math.Abs(a - across) < 0.03 && Math.Abs(u - up) < 0.03);
        }
        // Object snap pulled the second point 20 pixels away from the mouse.
        Check("  mouse off the picked corner (snap): map refused",
              ScreenMap.Calibrate(c1, new Point(c2.X, c2.Y + 20), across, up, 4, out why) == null);
        Check("  typed coordinates (mouse left where it was): map refused",
              ScreenMap.Calibrate(c1, c1, across, up, 4, out why) == null);
    }

    enum Kind { Intensity, LettersAndLines, Engraved }

    // The letters must be found where they are: right direction and a box the size of the text.
    // The font check needs strokes of the true width, so it is skipped for engraved letters (only
    // their edges show).
    static void Scene(string title, Kind kind, string text, string family, FontStyle style, double angle,
                      List<FontCandidate> fonts, bool ocr, bool checkFont)
    {
        Console.WriteLine();
        Console.WriteLine("-- " + title);
        float tw, th;
        Bitmap cap = FakeScene(kind, text, new FontFamily(family), style, angle, 777, out tw, out th);
        ScanResult r = ScanText.Analyze(cap, ocr, null);
        string dump = Environment.GetEnvironmentVariable("TXSCAN_DUMP");
        if (!string.IsNullOrEmpty(dump))
        {
            string tag = kind.ToString();
            cap.Save(System.IO.Path.Combine(dump, tag + "-capture.png"), ImageFormat.Png);
            if (r.Level != null) r.Level.ToBitmap(8).Save(System.IO.Path.Combine(dump, tag + "-level.png"), ImageFormat.Png);
        }
        foreach (string t in r.Tried) Console.WriteLine("     " + t);
        if (!Check("  letters found (" + r.Method + ")", r.Level != null)) return;

        double err = Math.Abs(Norm(r.AngleDeg - angle));
        if (!ocr) err = Math.Min(err, Math.Abs(Norm(r.AngleDeg - angle + 180)));
        Check(string.Format("  text direction found: {0:F2} deg (true {1})", r.AngleDeg, angle), err <= 1.5);
        Check(string.Format("  text box {0} x {1} px (true {2:F0} x {3:F0})", r.Level.W, r.Level.H, tw, th),
              Math.Abs(r.Level.W - tw) <= 0.12 * tw && Math.Abs(r.Level.H - th) <= 0.2 * th);
        if (ocr)
            Check(string.Format("  OCR read \"{0}\"{1}", r.Text, r.OcrError.Length > 0 ? " (" + r.OcrError + ")" : ""),
                  Squash(r.Text) == Squash(text) || !checkFont);
        if (!checkFont) return;
        List<FontMatch> top = ocr ? FontMatcher.Rank(r.Level, text, fonts, 5) : FontMatcher.RankBothWays(r, text, fonts, 5);
        for (int i = 0; i < top.Count; i++)
            Console.WriteLine("     {0}. {1,-28} score {2:F3}", i + 1, top[i].Font.Name, top[i].Score);
        string want = family + (style == FontStyle.Bold ? " Bold" : "");
        Check("  best font is " + want, top.Count > 0 && top[0].Font.Name == want);
    }

    // A dense or letters-only point view in colour, 80 px tall text. tw, th: the text's own size.
    static Bitmap FakeScene(Kind kind, string text, FontFamily family, FontStyle style, double angle, int seed,
                            out float tw, out float th)
    {
        const int W = 1000, H = 260;
        Random rnd = new Random(seed);
        bool[] mask = new bool[W * H];
        using (Bitmap m = new Bitmap(W, H, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(m))
            using (GraphicsPath p = new GraphicsPath())
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                p.AddString(text, family, (int)style, 2000, new PointF(0, 0), StringFormat.GenericTypographic);
                RectangleF b0 = p.GetBounds();
                float k = 80f / b0.Height;
                using (Matrix down = new Matrix(k, 0, 0, k, 0, 0)) p.Transform(down);
                RectangleF b = p.GetBounds();
                tw = b.Width;
                th = b.Height;
                g.TranslateTransform(W / 2f, H / 2f);
                g.RotateTransform(-(float)angle);
                g.TranslateTransform(-b.X - (b.Width / 2), -b.Y - (b.Height / 2));
                g.FillPath(Brushes.Black, p);
            }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    mask[(y * W) + x] = m.GetPixel(x, y).R < 128;
        }

        Color canvas = Color.FromArgb(33, 40, 48);
        Bitmap cap = new Bitmap(W, H, PixelFormat.Format24bppRgb);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                bool letter = mask[(y * W) + x];
                Color c = canvas;
                if (kind == Kind.Intensity)
                {
                    // Red-brown surface, orange letters, lots of point noise, brighter to the right.
                    if (rnd.NextDouble() < 0.65)
                    {
                        double fade = 0.55 + (0.45 * x / W);
                        bool speck = !letter && rnd.NextDouble() < 0.04;
                        int rr = letter || speck ? 230 + rnd.Next(-25, 26) : 140 + rnd.Next(-70, 71);
                        int gg = letter || speck ? 150 + rnd.Next(-60, 61) : 25 + rnd.Next(-20, 21);
                        c = Rgb(rr * fade, gg * fade, rnd.Next(0, 30) * fade);
                    }
                }
                else if (kind == Kind.LettersAndLines)
                {
                    if (letter && rnd.NextDouble() < 0.75)
                        c = Rgb(220 + rnd.Next(-30, 31), 60 + rnd.Next(-50, 90), rnd.Next(0, 30));
                    if ((y == 18 || y == 22 || y == 30) && x > 4 && x < W - 5) c = Color.FromArgb(235, 235, 235);
                }
                else
                {
                    // Elevation ramp yellow -> green, scan-line texture, empty strip at the left.
                    if (x < 30) { cap.SetPixel(x, y, canvas); continue; }
                    double t = x / (double)W;
                    double rr = (210 * (1 - t)) + (70 * t), gg = 190 + (10 * t), bb = 40;
                    double v = (y % 2 == 0 ? 1.0 : 0.88) + (rnd.Next(-12, 13) / 100.0);
                    // Light from the left: the left wall of each stroke is in shadow, the right one lit.
                    bool inL = Ink(mask, W, H, x - 2, y), inR = Ink(mask, W, H, x + 2, y);
                    if (letter && !inL) v -= 0.45;
                    else if (letter && !inR) { v += 0.15; gg += 50; rr -= 40; }
                    c = Rgb(rr * v, gg * v, bb * v);
                }
                cap.SetPixel(x, y, c);
            }
        return cap;
    }

    static bool Ink(bool[] mask, int w, int h, int x, int y)
    {
        return x >= 0 && y >= 0 && x < w && y < h && mask[(y * w) + x];
    }

    static Color Rgb(double r, double g, double b)
    {
        return Color.FromArgb(Clamp(r), Clamp(g), Clamp(b));
    }

    static int Clamp(double v) { return (int)Math.Max(0, Math.Min(255, Math.Round(v))); }

    static double Norm(double d)
    {
        while (d > 180) d -= 360;
        while (d <= -180) d += 360;
        return d;
    }

    static string Squash(string s) { return s.Replace(" ", "").ToUpperInvariant(); }

    static bool Check(string name, bool ok)
    {
        Console.WriteLine("{0}  {1}", ok ? "PASS" : "FAIL", name);
        if (ok) passed++; else failed++;
        return ok;
    }
}
