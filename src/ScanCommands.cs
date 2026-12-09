using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
using GsView = Autodesk.AutoCAD.GraphicsSystem.View;

[assembly: CommandClass(typeof(TextOutline.ScanCommands))]

namespace TextOutline
{
    // TXSCAN: window around text in a point cloud -> read it -> pick the font -> polylines.
    public class ScanCommands
    {
        static List<FontCandidate> fontCache;
        static bool keepText;

        [CommandMethod("TXSCAN", CommandFlags.Modal)]
        public void ScanCommand()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            try { Run(doc); }
            catch (System.Exception ex) { ed.WriteMessage("\nTXSCAN failed: {0}\n", ex.Message); }
        }

        static void Run(Document doc)
        {
            Editor ed = doc.Editor;
            if (System.Convert.ToInt32(AcApp.GetSystemVariable("PERSPECTIVE")) != 0)
            {
                ed.WriteMessage("\nTurn perspective off first (PERSPECTIVE = 0), then run TXSCAN again.\n");
                return;
            }
            ed.WriteMessage("\nTXSCAN {0}. Zoom so the text fills a good part of the screen. One window can hold " +
                            "several lines of text; leave a little space around them.", VersionText());

            // One window is meant to be enough. Only when nothing at all was found in it does the
            // prompt come back, so the command does not have to be typed again.
            while (Once(doc)) ed.WriteMessage("\nDraw the window again, or press Esc to stop.");
        }

        // One window: capture, find and read the text, dialog, draw. True = nothing was found, pick again.
        static bool Once(Document doc)
        {
            Database db = doc.Database;
            Editor ed = doc.Editor;

            // 1. Pick the window and take pictures of it. Snaps and dynamic input are off while picking,
            // so the mouse is exactly on the picked corners and nothing is drawn over the scan: the
            // screen pixels inside the window can then be tied to the drawing.
            List<ViewCapture> caps = new List<ViewCapture>();
            List<string> notes = new List<string>();
            object osmode = SetVar("OSMODE", 0), osmode3d = SetVar("3DOSMODE", 1);
            object snap = SetVar("SNAPMODE", 0), dyn = SetVar("DYNMODE", 0), grid = null;
            try
            {
                PromptPointResult p1 = ed.GetPoint("\nFirst corner of a window around the text: ");
                System.Drawing.Point c1 = System.Windows.Forms.Cursor.Position;
                if (p1.Status != PromptStatus.OK) return false;
                PromptCornerOptions pco = new PromptCornerOptions("\nOther corner: ", p1.Value);
                PromptPointResult p2 = ed.GetCorner(pco);
                System.Drawing.Point c2 = System.Windows.Forms.Cursor.Position;
                if (p2.Status != PromptStatus.OK) return false;

                Matrix3d ucs = ed.CurrentUserCoordinateSystem;
                Point3d w1 = p1.Value.TransformBy(ucs), w2 = p2.Value.TransformBy(ucs);

                // The screen as the user sees it, before anything redraws: a point cloud is drawn in
                // steps, and a fresh render of the view may hold few or none of its points.
                ViewCapture.FromScreen(ed, w1, w2, c1, c2, "screen", caps, notes);

                // Then without the grid and the rubber band, and AutoCAD's own render of the view.
                grid = SetVar("GRIDMODE", 0);
                ed.UpdateScreen();
                System.Threading.Thread.Sleep(150);
                ViewCapture.FromScreen(ed, w1, w2, c1, c2, "screen after redraw", caps, notes);
                ViewCapture.FromView(doc, w1, w2, caps, notes);
            }
            finally
            {
                Restore("GRIDMODE", grid);
                Restore("DYNMODE", dyn);
                Restore("SNAPMODE", snap);
                Restore("3DOSMODE", osmode3d);
                Restore("OSMODE", osmode);
            }
            if (caps.Count == 0)
            {
                ed.WriteMessage("\nCould not take a picture of that window ({0}).\n", string.Join("; ", notes.ToArray()));
                return true;
            }

            // 2. Find the letters in each picture; keep the one where they look most like text.
            ViewCapture cap = null;
            ScanResult scan = null;
            double bestScore = -1;
            foreach (ViewCapture shot in caps)
            {
                ScanResult r = ScanText.Analyze(shot.Image, false, null);
                double s = Found(r) ? r.TextScore : 0;
                notes.Add(string.Format("{0}: {1} x {2} pixels, text score {3:F2}", shot.Source, shot.Image.Width, shot.Image.Height, s));
                if (s > bestScore) { bestScore = s; cap = shot; scan = r; }
                if (s >= 0.6) break;
            }
            ed.WriteMessage("\nCaptured {0} x {1} pixels ({2}). Reading the text...", cap.Image.Width, cap.Image.Height, cap.Source);
            if (notes.Count > 0 && notes[0].StartsWith("screen: not used"))
                ed.WriteMessage("\nThe screen itself was not used: {0}. Click both corners with the mouse.", notes[0].Substring(18));
            if (Found(scan)) scan = ScanText.Analyze(cap.Image, true, null);
            if (!Found(scan))
            {
                ed.WriteMessage("\nNo letters found in that window. Zoom in closer, or change the point cloud colours " +
                                "so the letters stand out (intensity for painted text, elevation for engraved text).\n");
                SaveDebug(caps, cap, scan, notes, ed);
                return true;
            }
            ed.WriteMessage("\nFound {0} line{1} of text ({2}).", scan.Lines.Count, scan.Lines.Count == 1 ? "" : "s", ScanText.Describe(scan));
            if (scan.Text.Length == 0)
            {
                ed.WriteMessage("\nWindows OCR could not read it{0}. Type the text in the dialog.",
                                scan.OcrError.Length > 0 ? " (" + scan.OcrError + ")" : "");
                SaveDebug(caps, cap, scan, notes, ed);
            }

            // 3. One dialog for everything in the window: every line's text, the way the letters were
            // found, the font (best matches or any other), Bold and Italic.
            List<FontCandidate> fonts = Fonts(db);
            ScanDialog dlg = new ScanDialog(scan, fonts, keepText);
            if (AcApp.ShowModalDialog(dlg) != System.Windows.Forms.DialogResult.OK || dlg.Choices.Count == 0) return false;
            keepText = dlg.KeepText;

            // 4. Place real text in the chosen font over each line of the scan, then explode it to polylines.
            Vector3d normal = cap.ViewNormal;
            Report report = new Report();
            int placed = 0;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTableRecord space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                foreach (LineChoice choice in dlg.Choices)
                {
                    PointF[] box = choice.Line.Corners();       // bottom-left, bottom-right, top-right, top-left
                    Point3d bl = cap.PixelToWorld(box[0]), br = cap.PixelToWorld(box[1]), tl = cap.PixelToWorld(box[3]);
                    ObjectId styleId = Styles.FindOrCreate(db, tr, choice.Match.Font);
                    DBText txt = Placement.Create(choice.Text, styleId, choice.Match, bl, br, tl, normal, space, tr);
                    if (txt == null)
                    {
                        ed.WriteMessage("\n\"{0}\" could not be placed.", choice.Text);
                        continue;
                    }
                    int before = report.Polylines;
                    bool ok = Converter.Convert(txt, txt, space, tr, report);
                    if (ok && !keepText && report.Polylines > before) txt.Erase();
                    placed++;
                    ed.WriteMessage("\n\"{0}\" in {1}{2}, match {3:P0}.", choice.Text, choice.Match.Font.Name,
                                    choice.Match.ObliqueDeg != 0 ? " slanted" : "", choice.Match.Score);
                }
                tr.Commit();
            }

            ed.WriteMessage("\nTXSCAN: {0} line{1} drawn, {2} polyline(s){3}.\n", placed, placed == 1 ? "" : "s",
                            report.Polylines, keepText ? ", text kept" : "");
            if (report.Failed > 0) ed.WriteMessage("Could not convert: {0}\n", report.LastError);
            return false;
        }

        // Installed TrueType fonts plus every SHX font AutoCAD can find (its Fonts folder and support paths).
        static List<FontCandidate> Fonts(Database db)
        {
            if (fontCache != null) return fontCache;
            List<FontCandidate> list = FontCandidate.InstalledTrueType();
            HashSet<string> dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string txt = HostApplicationServices.Current.FindFile("txt.shx", db, FindFileHint.CompiledShapeFile);
                if (!string.IsNullOrEmpty(txt)) dirs.Add(Path.GetDirectoryName(txt));
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { }
            string prefix = AcApp.GetSystemVariable("ACADPREFIX") as string;
            if (!string.IsNullOrEmpty(prefix))
                foreach (string d in prefix.Split(';'))
                    if (d.Trim().Length > 0) dirs.Add(d.Trim().TrimEnd('\\'));

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                foreach (string f in Directory.GetFiles(d, "*.shx"))
                {
                    string name = Path.GetFileName(f);
                    if (seen.Contains(name)) continue;
                    try
                    {
                        ShxFont font = ShxFont.Load(f);
                        if (font.ShapeCount < 20) continue;       // shape libraries, not text fonts
                        seen.Add(name);
                        list.Add(FontCandidate.FromShx(font, name));
                    }
                    catch (System.Exception) { }              // big fonts and damaged files
                }
            }
            fontCache = list;
            return list;
        }

        static bool Found(ScanResult r)
        {
            return r != null && r.Lines.Count > 0 && r.Level != null && r.Level.W >= 8 && r.Level.H >= 6;
        }

        static string VersionText()
        {
            System.Version v = typeof(ScanCommands).Assembly.GetName().Version;
            return v.Major + "." + v.Minor + "." + v.Build;
        }

        // Sets a system variable (in its own number type) and returns the old value, or null if
        // this AutoCAD does not have it or refuses.
        static object SetVar(string name, int value)
        {
            try
            {
                object old = AcApp.GetSystemVariable(name);
                if (old == null || System.Convert.ToInt32(old) == value) return null;
                AcApp.SetSystemVariable(name, System.Convert.ChangeType(value, old.GetType()));
                return old;
            }
            catch (System.Exception) { return null; }
        }

        static void Restore(string name, object old)
        {
            if (old == null) return;
            try { AcApp.SetSystemVariable(name, old); }
            catch (System.Exception) { }
        }

        // When nothing was found or read, keep every picture taken and every way tried, so the user
        // (or an issue report) can see why.
        static void SaveDebug(List<ViewCapture> caps, ViewCapture used, ScanResult scan, List<string> notes, Editor ed)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "TextOutline");
                Directory.CreateDirectory(dir);
                foreach (string old in Directory.GetFiles(dir, "txscan-*")) File.Delete(old);
                for (int i = 0; i < caps.Count; i++)
                    caps[i].Image.Save(Path.Combine(dir, string.Format("txscan-capture-{0}-{1}.png", i + 1, caps[i].Source.Replace(' ', '-'))),
                                       System.Drawing.Imaging.ImageFormat.Png);
                if (scan != null && scan.Clean != null)
                    scan.Clean.ToBitmap(0).Save(Path.Combine(dir, "txscan-letters.png"), System.Drawing.Imaging.ImageFormat.Png);
                List<string> log = new List<string>();
                log.Add("TXSCAN " + VersionText());
                log.AddRange(notes);
                log.Add("used: " + used.Source);
                if (scan != null) log.AddRange(scan.Tried);
                File.WriteAllLines(Path.Combine(dir, "txscan-log.txt"), log.ToArray());
                ed.WriteMessage("\nSaved what TXSCAN saw to {0}\n", dir);
            }
            catch (System.Exception) { }
        }
    }

    // A picture of a window of the current view, and the mapping from its pixels back to the drawing.
    sealed class ViewCapture
    {
        public Bitmap Image;
        public string Source = "";      // "screen", "screen after redraw" or "view render"
        public Vector3d ViewNormal;

        // Screen grab: pixels are tied to the drawing through the two picked corners.
        ScreenMap map;
        Point3d origin;
        Vector3d right, upDir;

        // AutoCAD's own render of the view: pixels are device coordinates of the view.
        Matrix3d deviceToWorld;
        double rx, ry, z, flipH;
        bool yUp;

        [DllImport("user32.dll")]
        static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        // Grabs the screen inside the picked window. c1, c2: where the mouse was at the two picks.
        // Adds the picture to caps, or the reason it could not be taken to notes.
        public static void FromScreen(Editor ed, Point3d w1, Point3d w2, System.Drawing.Point c1, System.Drawing.Point c2,
                                      string source, List<ViewCapture> caps, List<string> notes)
        {
            try
            {
                ViewCapture cap = new ViewCapture();
                cap.Source = source;
                cap.origin = w1;
                using (ViewTableRecord v = ed.GetCurrentView())
                {
                    // Display coordinates (x right, y up on screen, z towards the viewer) to world.
                    Matrix3d toWorld = Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target)
                                     * Matrix3d.Displacement(v.Target - Point3d.Origin)
                                     * Matrix3d.PlaneToWorld(v.ViewDirection);
                    cap.ViewNormal = v.ViewDirection.GetNormal();
                    cap.right = Vector3d.XAxis.TransformBy(toWorld).GetNormal();
                    cap.upDir = Vector3d.YAxis.TransformBy(toWorld).GetNormal();
                }
                Vector3d d = w2 - w1;
                int pickbox = 3;
                try { pickbox = System.Convert.ToInt32(AcApp.GetSystemVariable("PICKBOX")); }
                catch (System.Exception) { }
                string why;
                cap.map = ScreenMap.Calibrate(c1, c2, d.DotProduct(cap.right), d.DotProduct(cap.upDir),
                                              Math.Max(4, Math.Min(12, pickbox + 2)), out why);
                if (cap.map == null) { notes.Add(source + ": not used, " + why); return; }
                cap.Image = cap.map.Grab();
                if (cap.Image == null) { notes.Add(source + ": Windows gave no picture of the screen"); return; }
                caps.Add(cap);
            }
            catch (System.Exception ex)
            {
                notes.Add(source + ": " + ex.Message);
            }
        }

        // AutoCAD's own render of the picked window (grid off and screen updated by the caller).
        public static void FromView(Document doc, Point3d w1, Point3d w2, List<ViewCapture> caps, List<string> notes)
        {
            try
            {
                string why;
                ViewCapture cap = Take(doc, w1, w2, out why);
                if (cap == null) notes.Add("view render: " + why);
                else caps.Add(cap);
            }
            catch (System.Exception ex)
            {
                notes.Add("view render: " + ex.Message);
            }
        }

        static ViewCapture Take(Document doc, Point3d w1, Point3d w2, out string why)
        {
            why = "";
            Editor ed = doc.Editor;
            int vp = System.Convert.ToInt32(AcApp.GetSystemVariable("CVPORT"));
            GsView view = doc.GraphicsManager.GetCurrentAcGsView(vp);
            if (view == null)
            {
                why = "could not reach the current view";
                return null;
            }

            ViewCapture cap = new ViewCapture();
            cap.Source = "view render";
            Matrix3d w2d = view.WorldToDeviceMatrix;
            cap.deviceToWorld = w2d.Inverse();
            Point3d d1 = w1.TransformBy(w2d), d2 = w2.TransformBy(w2d);
            cap.z = d1.Z;
            cap.ViewNormal = ed.GetCurrentView().ViewDirection.GetNormal();

            // Device y may run up or down: test with a point above the first corner.
            Point3d up = (w1 + (view.UpVector.GetNormal() * Math.Max(1e-6, w1.DistanceTo(w2) * 0.1))).TransformBy(w2d);
            cap.yUp = up.Y > d1.Y;
            if (cap.yUp)
            {
                RECT rc;
                if (!GetClientRect(doc.Window.Handle, out rc))
                {
                    why = "could not measure the drawing window";
                    return null;
                }
                cap.flipH = rc.Bottom - rc.Top;
            }

            double x0 = Math.Min(d1.X, d2.X), x1 = Math.Max(d1.X, d2.X);
            double y0 = Math.Min(d1.Y, d2.Y), y1 = Math.Max(d1.Y, d2.Y);
            if (cap.yUp) { double t = y0; y0 = cap.flipH - y1; y1 = cap.flipH - t; }
            Rectangle rect = Rectangle.FromLTRB((int)Math.Ceiling(x0) + 2, (int)Math.Ceiling(y0) + 2,
                                                (int)Math.Floor(x1) - 2, (int)Math.Floor(y1) - 2);
            if (rect.Width < 16 || rect.Height < 8)
            {
                why = "the window is too small on screen";
                return null;
            }

            view.Update();
            cap.Image = view.GetSnapshot(rect);
            if (cap.Image == null)
            {
                why = "AutoCAD returned no picture of the view";
                return null;
            }
            cap.rx = rect.X;
            cap.ry = rect.Y;
            return cap;
        }

        public Point3d PixelToWorld(PointF p)
        {
            if (map != null)
            {
                double across, up;
                map.PixelToView(p.X, p.Y, out across, out up);
                return origin + (right * across) + (upDir * up);
            }
            double dx = rx + p.X, dy = ry + p.Y;
            if (yUp) dy = flipH - dy;
            return new Point3d(dx, dy, z).TransformBy(deviceToWorld);
        }
    }

    // Text styles named after the font TXSCAN picked.
    static class Styles
    {
        public static ObjectId FindOrCreate(Database db, Transaction tr, FontCandidate f)
        {
            string name = "TXSCAN " + Clean(f.Name);
            TextStyleTable tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            if (tst.Has(name)) return tst[name];

            TextStyleTableRecord ts = new TextStyleTableRecord();
            ts.Name = name;
            ts.TextSize = 0;
            ts.XScale = 1;
            if (f.IsShx)
            {
                ts.FileName = f.ShxFile;
            }
            else
            {
                ts.Font = new FontDescriptor(f.Family.Name, (f.Style & FontStyle.Bold) != 0, (f.Style & FontStyle.Italic) != 0, 0, 0);
            }
            tst.UpgradeOpen();
            ObjectId id = tst.Add(ts);
            tr.AddNewlyCreatedDBObject(ts, true);
            return id;
        }

        static string Clean(string s)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (char c in s) sb.Append("<>/\\\":;?*|,=`".IndexOf(c) >= 0 ? '_' : c);
            return sb.ToString();
        }
    }

    // Creates a TEXT that covers the scanned letters: same box, direction and plane.
    static class Placement
    {
        public static DBText Create(string text, ObjectId styleId, FontMatch m, Point3d bl, Point3d br, Point3d tl,
                                    Vector3d normal, BlockTableRecord space, Transaction tr)
        {
            Vector3d xdir = br - bl;
            double width = xdir.Length;
            if (width < 1e-9) return null;
            xdir = xdir.GetNormal();
            Vector3d ydir = normal.CrossProduct(xdir).GetNormal();
            double height = (tl - bl).DotProduct(ydir);
            if (height < 1e-9) return null;

            Vector3d ocsX = Vector3d.XAxis.TransformBy(Matrix3d.PlaneToWorld(normal));
            double rotation = ocsX.GetAngleTo(xdir, normal);

            DBText txt = new DBText();
            txt.SetDatabaseDefaults(space.Database);
            txt.TextString = text;
            txt.TextStyleId = styleId;
            txt.Normal = normal;
            txt.Position = bl;
            txt.Rotation = rotation;
            txt.Height = height;
            txt.WidthFactor = Math.Max(0.1, Math.Min(10, m.WidthFactor));
            txt.Oblique = m.ObliqueDeg * Math.PI / 180;
            space.AppendEntity(txt);
            tr.AddNewlyCreatedDBObject(txt, true);

            // Fit AutoCAD's own letter box onto the scanned one: height, then width, then position.
            Matrix3d toWorld = Matrix3d.Displacement(bl.GetAsVector())
                             * Matrix3d.PlaneToWorld(normal)
                             * Matrix3d.Rotation(rotation, Vector3d.ZAxis, Point3d.Origin);
            for (int pass = 0; pass < 3; pass++)
            {
                Extents3d e = Converter.LocalExtents(txt, toWorld, space, tr);
                double eh = e.MaxPoint.Y - e.MinPoint.Y, ew = e.MaxPoint.X - e.MinPoint.X;
                if (eh <= 0 || ew <= 0) break;
                txt.Height *= height / eh;
                e = Converter.LocalExtents(txt, toWorld, space, tr);
                ew = e.MaxPoint.X - e.MinPoint.X;
                if (ew > 0) txt.WidthFactor = Math.Max(0.1, Math.Min(10, txt.WidthFactor * (width / ew)));
                e = Converter.LocalExtents(txt, toWorld, space, tr);
                Vector3d shift = new Vector3d(-e.MinPoint.X, -e.MinPoint.Y, 0).TransformBy(toWorld);
                txt.Position = txt.Position + shift;
            }
            return txt;
        }
    }
}
