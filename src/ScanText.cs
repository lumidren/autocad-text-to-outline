using System;
using System.Collections.Generic;
using System.Drawing;

namespace TextOutline
{
    // What TXSCAN found in a captured window: the cleaned letters, their direction and the OCR text.
    // The result of Analyze is a block: all the text in the window, with one entry in Lines per line
    // of text. Each line is a ScanResult of its own (its Clean holds only that line's ink).
    public sealed class ScanResult
    {
        public InkImage Clean;          // letters only, in the captured image's orientation
        public bool LightLetters;       // letters were lighter than the background
        public int GapRadius;           // radius used to join point-cloud dots (0 = none)
        public bool PointMode;          // letter and surface points were told apart
        public string Method = "";      // which way of finding the letters this is
        public double TextScore;        // how much it looks like lines of letters (0..1)
        public double Upright;          // > 0 upright, < 0 upside down, ~0 cannot tell (see Uprightness)
        public double AngleDeg;         // text direction, anticlockwise on screen (includes 180 if upside down)
        public InkImage Level;          // letters turned upright and cropped to their ink
        public Rectangle LevelBox;      // where Level sits inside Clean.Rotate(AngleDeg)
        public string Text = "";
        public string OcrError = "";
        public bool WasRead;            // OCR has been run on it
        public bool OrientationKnown;   // OCR settled which way up the text is
        public List<string> Tried = new List<string>();   // one line per way tried, for the log

        // On a block: its lines of text, top to bottom. Empty on a line.
        public List<ScanResult> Lines = new List<ScanResult>();
        // On the block Analyze returns: every way of finding the letters that was tried, best first
        // (this block is one of them). The user can switch to another without picking a new window.
        public List<ScanResult> Alternatives = new List<ScanResult>();

        internal int SpeckInk;          // ink dropped as specks while cleaning
        internal double WindowArea;     // pixels in the captured window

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

        // Tries several ways of telling letters from surface, keeps the one that looks most like
        // text, straightens it, splits it into lines, then reads it both ways up.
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
                r.SpeckInk = tidy.Count - r.Clean.Count;
                r.WindowArea = capture.Width * (double)capture.Height;
                Layout(r, r.Clean.SkewAngle());
                string why;
                r.TextScore = TextLikeness(r, out why);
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
            best.Alternatives = tried;
            if (best.Level == null) return best;

            // Upside down? Lowercase text has a straight baseline and a ragged top (x-height vs
            // capitals and ascenders). Capitals only give no answer; then OCR decides.
            foreach (ScanResult t in tried)
            {
                if (t.Level == null) continue;
                t.Upright = Uprightness(t);
                if (t.Upright < -UprightSure) { Layout(t, t.AngleDeg + 180); t.Upright = -t.Upright; }
                log.Add(string.Format("upright {0,-12} {1:F2}", t.Method, t.Upright));
            }
            if (!runOcr)
            {
                TrueStrokes(best, tried);
                return best;
            }

            // Read the strongest few both ways up (one OCR run) and keep the reading with the most
            // letters, weighted by how text-like its ink looked. A reading much shorter than the
            // lines' length allows is a misread.
            List<ScanResult> top = new List<ScanResult>();
            foreach (ScanResult t in tried)
                if (t.Level != null && t.TextScore >= 0.5 * best.TextScore && top.Count < 3) top.Add(t);
            List<string[]> read = ReadLines(top, true, ocrLanguage);
            string ocrError = WindowsOcr.LastError;

            double bestQ = 0;
            int pick = -1;
            for (int i = 0; i < read.Count; i++)
            {
                ScanResult t = top[i / 2];
                bool down = i % 2 == 1;
                string raw = string.Join(" / ", read[i]);
                double q = ReadingQuality(t, read[i], down);
                log.Add(string.Format("OCR {0,-12} {1} \"{2}\"{3}", t.Method, down ? "down" : "up  ", raw, q > 0 ? "" : "  (ignored)"));
                if (q > bestQ + 1e-9) { bestQ = q; pick = i; }
            }
            foreach (ScanResult t in top) t.WasRead = true;
            if (pick < 0)
            {
                best.OcrError = ocrError.Length > 0 ? ocrError : "no readable text";
                TrueStrokes(best, tried);
                return best;
            }
            ScanResult chosen = top[pick / 2];
            chosen.Tried = log;
            chosen.Alternatives = tried;
            if (pick % 2 == 1) Layout(chosen, chosen.AngleDeg + 180);
            chosen.OrientationKnown = true;
            TrueStrokes(chosen, tried);
            SetTexts(chosen, read[pick], pick % 2 == 1, ocrLanguage);
            return chosen;
        }

        // Reads one block with OCR, both ways up, and fills in its lines' text. For a block the user
        // switched to after Analyze (see ScanResult.Alternatives).
        public static void Read(ScanResult block, string ocrLanguage)
        {
            if (block.Level == null || (block.WasRead && block.OrientationKnown)) return;
            block.WasRead = true;
            List<string[]> read = ReadLines(new List<ScanResult> { block }, true, ocrLanguage);
            string ocrError = WindowsOcr.LastError;
            double up = ReadingQuality(block, read[0], false), down = ReadingQuality(block, read[1], true);
            if (up <= 0 && down <= 0)
            {
                block.OcrError = ocrError.Length > 0 ? ocrError : "no readable text";
                return;
            }
            if (down > up) Layout(block, block.AngleDeg + 180);
            block.OrientationKnown = true;
            block.OcrError = "";
            SetTexts(block, down > up ? read[1] : read[0], down > up, ocrLanguage);
        }

        // One OCR run over every line of the given blocks, each line as its own picture (a small
        // line next to a big one is otherwise skipped). Returns, per block, its lines' text the way
        // it lies, then (bothWays) turned upside down; lines stay in the block's order.
        static List<string[]> ReadLines(List<ScanResult> blocks, bool bothWays, string ocrLanguage)
        {
            List<Bitmap> pics = new List<Bitmap>();
            foreach (ScanResult b in blocks)
                for (int way = 0; way < (bothWays ? 2 : 1); way++)
                    foreach (ScanResult l in b.Lines) pics.Add(OcrImage(l.Level, way == 1));
            List<List<string>> raw = WindowsOcr.RecognizeAll(pics, ocrLanguage);
            foreach (Bitmap p in pics) p.Dispose();

            List<string[]> result = new List<string[]>();
            int k = 0;
            foreach (ScanResult b in blocks)
                for (int way = 0; way < (bothWays ? 2 : 1); way++)
                {
                    string[] texts = new string[b.Lines.Count];
                    for (int i = 0; i < texts.Length; i++) texts[i] = string.Join(" ", raw[k++].ToArray()).Trim();
                    result.Add(texts);
                }
            return result;
        }

        // How good an OCR reading of a block is: the letters of its believable lines, weighted by
        // which way up the ink looks and how text-like it is. A line whose reading is far too short
        // for its length is a misread: its text is cleared and does not count.
        static double ReadingQuality(ScanResult t, string[] texts, bool down)
        {
            int letters = 0;
            for (int i = 0; i < texts.Length && i < t.Lines.Count; i++)
            {
                InkImage lev = t.Lines[i].Level;
                int n = Readable(texts[i]);
                if (n < 0.6 * 1.5 * lev.W / lev.H) texts[i] = "";
                else letters += n;
            }
            if (letters == 0) return 0;
            double cue = down ? -t.Upright : t.Upright;
            double way = cue > UprightSure ? 1.5 : cue < -UprightSure ? 0.5 : 1;
            return letters * way * (0.5 + (0.5 * t.TextScore));
        }

        // Gives each line its text. texts follow the lines' order when they were read; turning the
        // block upside down since then reversed that order.
        static void SetTexts(ScanResult block, string[] texts, bool turnedSince, string ocrLanguage)
        {
            if (turnedSince) Array.Reverse(texts);
            if (texts.Length != block.Lines.Count)
            {
                // The lines changed since reading (rare): read them again as they are now.
                texts = ReadLines(new List<ScanResult> { block }, false, ocrLanguage)[0];
                ReadingQuality(block, texts, false);
            }
            List<string> all = new List<string>();
            for (int i = 0; i < block.Lines.Count; i++)
            {
                ScanResult l = block.Lines[i];
                l.Text = texts[i];
                l.OrientationKnown = true;
                l.WasRead = true;
                if (l.Text.Length > 0) all.Add(l.Text);
            }
            block.Text = string.Join(" ", all.ToArray());
        }

        // Letters and digits in an OCR reading, less the stray marks noise turns into (quotes,
        // brackets, bars): those mean the engine was guessing.
        static int Readable(string text)
        {
            int n = 0;
            foreach (char c in text)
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
            // the halfway cut adds beyond the text stay out.
            RectangleF box = chosen.LevelBox;
            box.Inflate(4, 4);
            InkImage merged = new InkImage(sib.Clean.W, sib.Clean.H);
            for (int i = 0; i < label.Length; i++)
            {
                if (label[i] < 0 || !hit[label[i]]) continue;
                PointF q = merged.RotatedPoint(chosen.AngleDeg, (i % merged.W) + 0.5, (i / merged.W) + 0.5);
                merged.P[i] = box.Contains(q);
            }

            // Keep the swap only if the letters stay apart, the lines stay the same and the box grows
            // by no more than a few pixels (more means a clump of noise came along).
            InkImage oldClean = chosen.Clean, oldLevel = chosen.Level;
            Rectangle oldBox = chosen.LevelBox;
            List<ScanResult> oldLines = new List<ScanResult>(chosen.Lines);
            int[] l2;
            int piecesThin = oldLevel.Components(out l2).Count;
            chosen.Clean = merged;
            Layout(chosen, chosen.AngleDeg);
            int piecesFull = chosen.Level == null ? 0 : chosen.Level.Components(out l2).Count;
            bool ok = chosen.Level != null && piecesFull >= 0.8 * piecesThin && chosen.Lines.Count == oldLines.Count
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
                chosen.Lines.Clear();
                chosen.Lines.AddRange(oldLines);
            }
        }

        // In plain words, how a result told letters from surface.
        public static string Describe(ScanResult scan)
        {
            switch (scan.Method.Replace("-thin", ""))
            {
                case "lighter": return "points lighter than the surface around them" + (scan.Method.EndsWith("-thin") ? " (strongest only)" : "");
                case "darker": return "points darker than the surface around them" + (scan.Method.EndsWith("-thin") ? " (strongest only)" : "");
                case "edges": return "shadow and highlight edges of engraved letters";
                case "points": return "the only points in the window";
                default: return scan.LightLetters ? "light letters, one brightness cut" : "dark letters, one brightness cut";
            }
        }

        const double UprightSure = 0.8;     // bottom band at least 2.2 times the top band's ink

        // > 0 when the ink looks upright, < 0 when upside down, near 0 when it cannot tell.
        // Lowercase text leaves the top band of the line (above x-height) nearly empty except for
        // capitals and ascenders, while every letter reaches the bottom band: log of bottom-band ink
        // over top-band ink. Capitals and digits alone give values near 0.
        public static double Uprightness(InkImage level)
        {
            double top, bottom;
            Bands(level, out top, out bottom);
            return Math.Log((bottom + 1) / (top + 1));
        }

        // The same over all the lines of a block.
        static double Uprightness(ScanResult block)
        {
            double top = 0, bottom = 0;
            foreach (ScanResult l in block.Lines)
            {
                double t, b;
                Bands(l.Level, out t, out b);
                top += t;
                bottom += b;
            }
            return Math.Log((bottom + 1) / (top + 1));
        }

        static void Bands(InkImage level, out double top, out double bottom)
        {
            int band = Math.Max(1, (int)(0.3 * level.H));
            top = bottom = 0;
            for (int y = 0; y < band; y++)
                for (int x = 0; x < level.W; x++)
                {
                    if (level.P[(y * level.W) + x]) top++;
                    if (level.P[((level.H - 1 - y) * level.W) + x]) bottom++;
                }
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

        // 0..1: how much the levelled ink looks like lines of letters (each line weighted by its ink):
        //   tall  - most ink is in pieces at least a third as tall as its line (letters, even touching ones)
        //   cross - a row through the middle of a line crosses about two strokes per letter, a blob once
        //   clean - few specks had to be dropped (noise gives many)
        //   size  - the letters cover a fair part of the window (not three specks in a corner)
        static double TextLikeness(ScanResult block, out string why)
        {
            why = "";
            double ink = 0, tall = 0, cross = 0, rawCross = 0;
            foreach (ScanResult l in block.Lines)
            {
                double t, c;
                int n = LineShape(l.Level, out t, out c);
                ink += n;
                tall += n * t;
                cross += n * Math.Min(1, c / 1.2);
                rawCross += n * c;
            }
            if (ink == 0) return 0;
            tall /= ink;
            cross /= ink;
            double clean = 1 - (block.SpeckInk / (block.SpeckInk + ink));
            double size = ink / block.WindowArea;
            why = string.Format("tall {0:F2}  cross {1:F2}  clean {2:F2}  size {3:F3}  lines {4}  box {5}x{6}",
                                tall, rawCross / ink, clean, size, block.Lines.Count, block.Level.W, block.Level.H);
            return tall * cross * clean * Math.Min(1, size / 0.02);
        }

        // One line's ink count, the share of it in tall pieces, and its stroke crossings per
        // line-height of length along the middle rows.
        static int LineShape(InkImage level, out double tall, out double cross)
        {
            tall = cross = 0;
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
            tall = tallInk / (double)total;

            double runs = 0;
            int rows = 0;
            for (int y = level.H / 4; y <= (3 * level.H) / 4; y++, rows++)
                for (int x = 0; x < level.W; x++)
                    if (level[x, y] && !level[x - 1, y]) runs++;
            cross = rows > 0 ? runs / rows / Math.Max(1, level.W / hb) : 0;
            return total;
        }

        // ------------------------------------------------------------------ lines

        // Turns a block to the given direction and splits it into its lines of text. The block's own
        // Level then holds all the lines together, as they sit in the turned image.
        public static void Layout(ScanResult block, double deg)
        {
            deg = Norm(deg);
            block.AngleDeg = deg;
            block.Lines.Clear();
            InkImage rot = block.Clean.Rotate(deg);
            List<int[]> bands = LineBands(rot);
            if (bands.Count <= 1)
            {
                SetAngle(block, deg);
                if (block.Level != null) block.Lines.Add(LineOf(block, block.Clean));
                return;
            }

            // Each line gets the ink whose row in the turned image falls in its band.
            InkImage[] parts = new InkImage[bands.Count];
            for (int k = 0; k < parts.Length; k++) parts[k] = new InkImage(block.Clean.W, block.Clean.H);
            int w = block.Clean.W;
            for (int i = 0; i < block.Clean.P.Length; i++)
            {
                if (!block.Clean.P[i]) continue;
                int row = (int)Math.Floor(block.Clean.RotatedPoint(deg, (i % w) + 0.5, (i / w) + 0.5).Y);
                int k = 0;
                while (k < bands.Count - 1 && row >= bands[k][1]) k++;
                parts[k].P[i] = true;
            }
            foreach (InkImage part in parts)
            {
                ScanResult line = LineOf(block, part);
                SetAngle(line, deg);
                if (line.Level != null && line.Level.W >= 8 && line.Level.H >= 6) block.Lines.Add(line);
            }
            if (block.Lines.Count == 0)
            {
                block.Level = null;
                block.LevelBox = Rectangle.Empty;
                return;
            }
            Rectangle u = block.Lines[0].LevelBox;
            foreach (ScanResult l in block.Lines) u = Rectangle.Union(u, l.LevelBox);
            InkImage all = new InkImage(u.Width, u.Height);
            foreach (ScanResult l in block.Lines)
                for (int y = 0; y < l.Level.H; y++)
                    for (int x = 0; x < l.Level.W; x++)
                        if (l.Level.P[(y * l.Level.W) + x]) all[x + l.LevelBox.X - u.X, y + l.LevelBox.Y - u.Y] = true;
            block.Level = all;
            block.LevelBox = u;
        }

        static ScanResult LineOf(ScanResult block, InkImage clean)
        {
            ScanResult l = new ScanResult();
            l.Clean = clean;
            l.LightLetters = block.LightLetters;
            l.GapRadius = block.GapRadius;
            l.PointMode = block.PointMode;
            l.Method = block.Method;
            l.TextScore = block.TextScore;
            l.AngleDeg = block.AngleDeg;
            l.Level = block.Level;
            l.LevelBox = block.LevelBox;
            l.OrientationKnown = block.OrientationKnown;
            return l;
        }

        // Row ranges {from, to} of the lines of text in a levelled image, covering every row (the gap
        // between two lines is shared half and half, so dots and descenders stay with their line).
        // A line is a run of rows with ink; runs much shorter or emptier than the biggest are marks
        // and noise, and runs almost touching are one line.
        static List<int[]> LineBands(InkImage rot)
        {
            int[] rows = new int[rot.H];
            for (int y = 0; y < rot.H; y++)
                for (int x = 0; x < rot.W; x++)
                    if (rot.P[(y * rot.W) + x]) rows[y]++;
            List<int> nz = new List<int>();
            foreach (int r in rows) if (r > 0) nz.Add(r);
            List<int[]> none = new List<int[]>();
            if (nz.Count == 0) return none;
            nz.Sort();
            int thr = Math.Max(1, (int)(0.03 * nz[(int)(0.9 * (nz.Count - 1))]));

            // Runs of ink rows {start, end (exclusive), ink}; a single empty row does not end a run.
            List<int[]> runs = new List<int[]>();
            int start = -1, ink = 0, last = -1;
            for (int y = 0; y <= rot.H; y++)
            {
                bool on = y < rot.H && rows[y] >= thr;
                if (on)
                {
                    if (start < 0) { start = y; ink = 0; }
                    ink += rows[y];
                    last = y;
                }
                else if (start >= 0 && (y == rot.H || y - last >= 2))
                {
                    runs.Add(new int[] { start, last + 1, ink });
                    start = -1;
                }
            }
            // Runs closer than a tenth of the smaller one's height are one line.
            for (int i = 0; i < runs.Count - 1; )
            {
                int[] a = runs[i], b = runs[i + 1];
                if (b[0] - a[1] < 0.1 * Math.Min(a[1] - a[0], b[1] - b[0]))
                {
                    runs[i] = new int[] { a[0], b[1], a[2] + b[2] };
                    runs.RemoveAt(i + 1);
                }
                else i++;
            }
            int maxH = 0, maxInk = 0;
            foreach (int[] r in runs) { maxH = Math.Max(maxH, r[1] - r[0]); maxInk = Math.Max(maxInk, r[2]); }
            List<int[]> lines = new List<int[]>();
            foreach (int[] r in runs)
                if (r[1] - r[0] >= 0.25 * maxH && r[2] >= 0.02 * maxInk) lines.Add(r);
            if (lines.Count <= 1 || lines.Count > 12) return none;

            List<int[]> bands = new List<int[]>();
            for (int i = 0; i < lines.Count; i++)
            {
                int from = i == 0 ? 0 : (lines[i - 1][1] + lines[i][0]) / 2;
                int to = i == lines.Count - 1 ? rot.H : (lines[i][1] + lines[i + 1][0]) / 2;
                bands.Add(new int[] { from, to });
            }
            return bands;
        }

        static double Norm(double deg)
        {
            while (deg > 180) deg -= 360;
            while (deg <= -180) deg += 360;
            return deg;
        }

        // Turns one line (or a block taken as one line) to the given direction and crops it to its ink.
        public static void SetAngle(ScanResult r, double deg)
        {
            deg = Norm(deg);
            r.AngleDeg = deg;
            InkImage lev = r.Clean.Rotate(deg).KeepTextBand();
            Rectangle b = lev.InkBounds();
            r.LevelBox = b;
            r.Level = b.Width > 0 && b.Height > 0 ? lev.Crop(b) : null;
        }

        // OCR reads best with dark letters about 60 px tall and a white margin.
        static Bitmap OcrImage(InkImage level, bool upsideDown)
        {
            InkImage img = upsideDown ? level.Flip180() : level;
            double k = 60.0 / Math.Max(1, level.H);
            if (k < 0.5 || k > 2)
                img = img.Resize(Math.Max(1, (int)Math.Round(img.W * k)), Math.Max(1, (int)Math.Round(img.H * k)));
            return img.ToBitmap(24);
        }
    }
}
