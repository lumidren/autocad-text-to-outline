using System;
using System.Collections.Generic;
using System.Drawing;

namespace TextOutline
{
    // What TXSCAN found in a captured window: the cleaned letters, their direction and the OCR text.
    public sealed class ScanResult
    {
        public InkImage Clean;          // letters only, in the captured image's orientation
        public bool LightLetters;       // letters were lighter than the background
        public int GapRadius;           // radius used to join point-cloud dots (0 = none)
        public bool PointMode;          // letter and surface points were told apart
        public string Method = "";      // which way of finding the letters won
        public double TextScore;        // how much the winner looks like a line of letters (0..1)
        public double Upright;          // > 0 upright, < 0 upside down, ~0 cannot tell (see Uprightness)
        public double AngleDeg;         // text direction, anticlockwise on screen (includes 180 if upside down)
        public InkImage Level;          // letters turned upright and cropped to their ink
        public Rectangle LevelBox;      // where Level sits inside Clean.Rotate(AngleDeg)
        public string Text = "";
        public string OcrError = "";
        public List<string> Tried = new List<string>();   // one line per way tried, for the log

        // The four corners of the letters' box, in captured-image pixels:
        // bottom-left, bottom-right, top-right, top-left of the upright text.
        public PointF[] Corners()
        {
            Rectangle b = LevelBox;
            return new PointF[]
            {
                Clean.UnrotatedPoint(AngleDeg, b.Left, b.Bottom),
                Clean.UnrotatedPoint(AngleDeg, b.Right, b.Bottom),
                Clean.UnrotatedPoint(AngleDeg, b.Right, b.Top),
                Clean.UnrotatedPoint(AngleDeg, b.Left, b.Top),
            };
        }
    }

    public static class ScanText
    {
        // Every way tried by the last Analyze call, best first (for tests and trouble reports).
        public static List<ScanResult> LastTried = new List<ScanResult>();

        // Tries several ways of telling letters from surface, keeps the one that looks most like a
        // line of text, straightens it, then reads it both ways up.
        public static ScanResult Analyze(Bitmap capture, bool runOcr, string ocrLanguage)
        {
            List<ScanResult> tried = new List<ScanResult>();
            foreach (InkCandidate c in AllCandidates(capture))
            {
                ScanResult r = new ScanResult();
                r.Method = c.Name;
                r.LightLetters = c.LightLetters;
                r.PointMode = c.PointMode;
                InkImage tidy = Tidy(c);
                r.GapRadius = c.GapRadius;
                r.Clean = tidy.RemoveSpecks(0.03);
                SetAngle(r, r.Clean.SkewAngle());
                string why = "";
                r.TextScore = r.Level == null ? 0
                            : TextLikeness(r.Level, tidy.Count - r.Clean.Count, capture.Width * (double)capture.Height, out why);
                // "points" takes every point, including blurred ones at the letters' edges; when a split
                // by colour finds the same letters it is the sharper of the two, so it wins a tie.
                if (c.Name == "points") r.TextScore *= 0.98;
                r.Tried.Add(string.Format("{0,-10} {1:F3} {2,-5} {3}", r.Method, r.TextScore, r.LightLetters ? "light" : "dark", why));
                tried.Add(r);
            }
            tried.Sort(delegate(ScanResult a, ScanResult b) { return b.TextScore.CompareTo(a.TextScore); });
            LastTried = tried;
            List<string> log = new List<string>();
            foreach (ScanResult t in tried) log.AddRange(t.Tried);

            ScanResult best = tried.Count > 0 ? tried[0] : new ScanResult { Clean = new InkImage(capture.Width, capture.Height) };
            best.Tried = log;
            if (best.Level == null) return best;

            // Upside down? Lowercase text has a straight baseline and a ragged top (x-height vs
            // capitals and ascenders). Capitals only give no answer; then OCR decides.
            foreach (ScanResult t in tried)
            {
                if (t.Level == null) continue;
                t.Upright = Uprightness(t.Level);
                if (t.Upright < -UprightSure) { SetAngle(t, t.AngleDeg + 180); t.Upright = -t.Upright; }
                log.Add(string.Format("upright {0,-12} {1:F2}", t.Method, t.Upright));
            }
            if (!runOcr)
            {
                TrueStrokes(best, tried);
                return best;
            }

            // Read the strongest few both ways up (one OCR run) and keep the reading with the most
            // letters, weighted by how text-like its ink looked. A reading much shorter than the
            // line's length allows is a misread.
            List<ScanResult> top = new List<ScanResult>();
            foreach (ScanResult t in tried)
                if (t.Level != null && t.TextScore >= 0.5 * best.TextScore && top.Count < 3) top.Add(t);
            List<Bitmap> pics = new List<Bitmap>();
            foreach (ScanResult t in top) { pics.Add(OcrImage(t.Level)); pics.Add(OcrImage(t.Level.Flip180())); }
            List<List<string>> read = WindowsOcr.RecognizeAll(pics, ocrLanguage);
            string ocrError = WindowsOcr.LastError;
            foreach (Bitmap p in pics) p.Dispose();

            double bestQ = 0;
            int pick = -1;
            for (int i = 0; i < read.Count; i++)
            {
                ScanResult t = top[i / 2];
                bool down = i % 2 == 1;
                int letters = Readable(read[i]);
                double expected = 1.5 * t.Level.W / (double)t.Level.H;
                bool plausible = letters >= 0.6 * expected;
                double cue = down ? -t.Upright : t.Upright;
                double way = cue > UprightSure ? 1.5 : cue < -UprightSure ? 0.5 : 1;
                double q = plausible ? letters * way * (0.5 + (0.5 * t.TextScore)) : 0;
                log.Add(string.Format("OCR {0,-12} {1} \"{2}\"{3}", t.Method, down ? "down" : "up  ",
                                      string.Join(" ", read[i].ToArray()), plausible ? "" : "  (ignored)"));
                if (q > bestQ + 1e-9) { bestQ = q; pick = i; }
            }
            if (pick < 0)
            {
                best.OcrError = ocrError.Length > 0 ? ocrError : "no readable text";
                TrueStrokes(best, tried);
                return best;
            }
            ScanResult chosen = top[pick / 2];
            chosen.Tried = log;
            if (pick % 2 == 1) SetAngle(chosen, chosen.AngleDeg + 180);
            chosen.Text = string.Join(" ", read[pick].ToArray()).Trim();
            TrueStrokes(chosen, tried);
            return chosen;
        }

        // Letters and digits in an OCR reading, less the stray marks noise turns into (quotes,
        // brackets, bars): those mean the engine was guessing.
        static int Readable(List<string> lines)
        {
            int n = 0;
            foreach (string l in lines)
                foreach (char c in l)
                {
                    if (char.IsLetterOrDigit(c)) n++;
                    else if (!char.IsWhiteSpace(c) && "-.,&/".IndexOf(c) < 0) n--;
                }
            return n;
        }

        // The "-thin" cuts keep touching letters apart for reading, but their strokes are thinner than
        // the real ones. For the letter shapes (font matching, placement) take the same pieces from the
        // halfway cut, unless that cut runs letters together.
        static void TrueStrokes(ScanResult chosen, List<ScanResult> tried)
        {
            if (!chosen.Method.EndsWith("-thin")) return;
            string full = chosen.Method.Substring(0, chosen.Method.Length - 5);
            ScanResult sib = tried.Find(delegate(ScanResult t) { return t.Method == full; });
            if (sib == null) return;

            InkImage near = chosen.Clean.Dilate(2);
            int[] label;
            List<int> areas = sib.Clean.Components(out label);
            bool[] hit = new bool[areas.Count];
            for (int i = 0; i < label.Length; i++) if (label[i] >= 0 && near.P[i]) hit[label[i]] = true;
            // Only inside the thin letters' box (a few pixels wider for the thicker strokes), so specks
            // the halfway cut adds beyond the line stay out.
            RectangleF box = chosen.LevelBox;
            box.Inflate(4, 4);
            InkImage merged = new InkImage(sib.Clean.W, sib.Clean.H);
            for (int i = 0; i < label.Length; i++)
            {
                if (label[i] < 0 || !hit[label[i]]) continue;
                PointF q = merged.RotatedPoint(chosen.AngleDeg, (i % merged.W) + 0.5, (i / merged.W) + 0.5);
                merged.P[i] = box.Contains(q);
            }

            // Keep the swap only if the letters stay apart and the box grows by no more than a few
            // pixels (more means a clump of noise came along).
            InkImage oldClean = chosen.Clean, oldLevel = chosen.Level;
            Rectangle oldBox = chosen.LevelBox;
            int[] l2;
            int piecesThin = oldLevel.Components(out l2).Count;
            chosen.Clean = merged;
            SetAngle(chosen, chosen.AngleDeg);
            int piecesFull = chosen.Level == null ? 0 : chosen.Level.Components(out l2).Count;
            bool ok = chosen.Level != null && piecesFull >= 0.8 * piecesThin
                      && Math.Abs(chosen.LevelBox.Width - oldBox.Width) <= Math.Max(6, 0.03 * oldBox.Width)
                      && Math.Abs(chosen.LevelBox.Height - oldBox.Height) <= Math.Max(6, 0.08 * oldBox.Height);
            chosen.Tried.Add(string.Format("strokes from {0}: {1} pieces (thin {2}), box {3}x{4} (thin {5}x{6}){7}", full,
                             piecesFull, piecesThin, chosen.LevelBox.Width, chosen.LevelBox.Height, oldBox.Width, oldBox.Height,
                             ok ? "" : ", kept thin"));
            if (!ok)
            {
                chosen.Clean = oldClean;
                chosen.Level = oldLevel;
                chosen.LevelBox = oldBox;
            }
        }

        const double UprightSure = 0.8;     // bottom band at least 2.2 times the top band's ink

        // > 0 when the ink looks upright, < 0 when upside down, near 0 when it cannot tell.
        // Lowercase text leaves the top band of the line (above x-height) nearly empty except for
        // capitals and ascenders, while every letter reaches the bottom band: log of bottom-band ink
        // over top-band ink. Capitals and digits alone give values near 0.
        public static double Uprightness(InkImage level)
        {
            int band = Math.Max(1, (int)(0.3 * level.H));
            double top = 0, bottom = 0;
            for (int y = 0; y < band; y++)
                for (int x = 0; x < level.W; x++)
                {
                    if (level.P[(y * level.W) + x]) top++;
                    if (level.P[((level.H - 1 - y) * level.W) + x]) bottom++;
                }
            return Math.Log((bottom + 1) / (top + 1));
        }

        static List<InkCandidate> AllCandidates(Bitmap capture)
        {
            List<InkCandidate> list = new List<InkCandidate>();
            bool light, pointMode;
            InkImage ink = InkImage.FromCapture(capture, 12, out light, out pointMode);
            list.Add(new InkCandidate { Name = "threshold", Ink = ink, LightLetters = light, PointMode = pointMode });
            list.AddRange(ScanSurface.Candidates(capture));
            return list;
        }

        // Joins scan points into solid letters, smooths ragged edges, and drops what cannot be a letter:
        // pieces cut by the window edge, CAD lines, specks.
        static InkImage Tidy(InkCandidate c)
        {
            InkImage ink = c.Ink;
            if (c.Name == "threshold")
            {
                if (c.PointMode) ink = ink.Close(1).Smooth(2);
                else
                {
                    c.GapRadius = ink.PointGapRadius();
                    if (c.GapRadius > 0) ink = ink.Close(c.GapRadius);
                }
            }
            else if (c.Name == "points") ink = ink.Smooth(1);
            else if (c.Name == "edges") ink = ink.Close(2).Open(1).Smooth(2);
            else ink = ink.Close(1).Smooth(2);
            return ink.Erase(c.Outside).RemoveBorderPieces().RemoveLines(20);
        }

        // 0..1: how much the levelled ink looks like one line of letters:
        //   tall  - most ink is in pieces at least a third as tall as the line (letters, even touching ones)
        //   cross - a row through the middle of the line crosses about two strokes per letter, a blob once
        //   clean - few specks had to be dropped (noise gives many)
        //   size  - the letters cover a fair part of the window (not three specks in a corner)
        static double TextLikeness(InkImage level, int speckInk, double windowArea, out string why)
        {
            why = "";
            int[] label;
            List<int> areas = level.Components(out label);
            int n = areas.Count, total = 0;
            foreach (int a in areas) total += a;
            if (total == 0) return 0;
            int[] minY = new int[n], maxY = new int[n];
            for (int k = 0; k < n; k++) { minY[k] = int.MaxValue; maxY[k] = -1; }
            for (int i = 0; i < label.Length; i++)
            {
                int k = label[i];
                if (k < 0) continue;
                int y = i / level.W;
                if (y < minY[k]) minY[k] = y;
                if (y > maxY[k]) maxY[k] = y;
            }
            double hb = level.H;
            int tallInk = 0;
            for (int k = 0; k < n; k++)
                if (maxY[k] - minY[k] + 1 >= 0.3 * hb) tallInk += areas[k];
            double tall = tallInk / (double)total;

            // Ink runs along the rows of the middle half of the line, per line-height of length.
            double runs = 0;
            int rows = 0;
            for (int y = level.H / 4; y <= (3 * level.H) / 4; y++, rows++)
                for (int x = 0; x < level.W; x++)
                    if (level[x, y] && !level[x - 1, y]) runs++;
            double aspect = level.W / hb;
            double cross = rows > 0 ? runs / rows / Math.Max(1, aspect) : 0;
            double clean = 1 - (speckInk / (double)(speckInk + total));
            double size = total / windowArea;

            why = string.Format("tall {0:F2}  cross {1:F2}  clean {2:F2}  size {3:F3}  aspect {4:F1}  h {5}",
                                tall, cross, clean, size, aspect, level.H);
            return tall * Math.Min(1, cross / 1.2) * clean * Math.Min(1, size / 0.02);
        }

        public static void SetAngle(ScanResult r, double deg)
        {
            while (deg > 180) deg -= 360;
            while (deg <= -180) deg += 360;
            r.AngleDeg = deg;
            InkImage lev = r.Clean.Rotate(deg).KeepTextBand();
            Rectangle b = lev.InkBounds();
            r.LevelBox = b;
            r.Level = b.Width > 0 && b.Height > 0 ? lev.Crop(b) : null;
        }

        // OCR reads best with dark letters about 60 px tall and a white margin.
        static Bitmap OcrImage(InkImage level)
        {
            InkImage img = level;
            double k = 60.0 / Math.Max(1, level.H);
            if (k < 0.5 || k > 2)
                img = level.Resize(Math.Max(1, (int)Math.Round(level.W * k)), Math.Max(1, (int)Math.Round(level.H * k)));
            return img.ToBitmap(24);
        }
    }
}
