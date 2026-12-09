using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TextOutline
{
    // One line of text to draw: where it is, what it says and in which font.
    public sealed class LineChoice
    {
        public ScanResult Line;
        public string Text;
        public FontMatch Match;
    }

    // TXSCAN's window. Everything found in one picked window is handled here, so the window never
    // has to be picked again: every line of text (tick the ones to draw, correct their text), the way
    // the letters were found (switch it if the letters look wrong), the best fonts, any other font
    // from a list, Bold and Italic on or off, and a preview over the scan. No AutoCAD dependency.
    public sealed class ScanDialog : Form
    {
        // A font as set in the dialog. Auto is the ranked match it came from, until the user changes
        // the font, Bold or Italic by hand.
        sealed class Pick
        {
            public string Family;
            public bool Bold, Italic;
            public FontMatch Auto;
        }

        sealed class LineState
        {
            public ScanResult Line;
            public string Text = "";
            public List<FontMatch> Matches;         // ranking for this line (null = not ranked yet)
            public Pick Pick;                       // this line's own font (when lines differ)
        }

        readonly IList<FontCandidate> fonts;
        readonly List<ScanResult> blocks = new List<ScanResult>();
        readonly List<LineState> lines = new List<LineState>();
        ScanResult block;
        Pick shared;                                // the font for all lines (when they share one)
        List<FontMatch> shownMatches = new List<FontMatch>();
        bool syncing;

        readonly ComboBox cmbMethod = new ComboBox();
        readonly Label lblCount = new Label();
        readonly CheckedListBox clbLines = new CheckedListBox();
        readonly PictureBox picScan = new PictureBox();
        readonly TextBox txtText = new TextBox();
        readonly Button btnMatch = new Button();
        readonly ListBox lstFonts = new ListBox();
        readonly PictureBox picPreview = new PictureBox();
        readonly ComboBox cmbFont = new ComboBox();
        readonly CheckBox chkBold = new CheckBox();
        readonly CheckBox chkItalic = new CheckBox();
        readonly CheckBox chkSame = new CheckBox();
        readonly Label lblStyle = new Label();
        readonly Label lblInfo = new Label();
        readonly CheckBox chkKeep = new CheckBox();
        readonly Button btnOk = new Button();
        readonly Button btnCancel = new Button();

        // The lines to draw, filled when the user clicks Draw polylines.
        public List<LineChoice> Choices { get; private set; }
        public bool KeepText { get { return chkKeep.Checked; } }

        public ScanDialog(ScanResult scan, IList<FontCandidate> fonts, bool keepText)
        {
            this.fonts = fonts;
            Choices = new List<LineChoice>();

            Text = "TXSCAN - text from scan";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(900, 592);
            Font = new Font("Segoe UI", 9f);

            Label lm = NewLabel("Letters found by:", 12, 14, 104);
            cmbMethod.SetBounds(118, 10, 420, 24);
            cmbMethod.DropDownStyle = ComboBoxStyle.DropDownList;
            lblCount.SetBounds(550, 14, 338, 18);
            lblCount.ForeColor = Color.DimGray;

            Label l1 = NewLabel("Lines of text (untick one to leave it out):", 12, 44, 300);
            clbLines.SetBounds(12, 64, 300, 112);
            clbLines.CheckOnClick = false;
            clbLines.IntegralHeight = false;
            Label l1b = NewLabel("Letters of the selected line (straightened):", 324, 44, 400);
            picScan.SetBounds(324, 64, 564, 112);
            picScan.BackColor = Color.White;
            picScan.BorderStyle = BorderStyle.FixedSingle;
            picScan.SizeMode = PictureBoxSizeMode.Zoom;

            Label l2 = NewLabel("Text of the selected line (correct it if Windows read it wrong):", 12, 188, 500);
            txtText.SetBounds(12, 208, 740, 24);
            btnMatch.Text = "Match fonts";
            btnMatch.SetBounds(764, 207, 124, 27);

            Label l3 = NewLabel("Best matches:", 12, 244, 200);
            lstFonts.SetBounds(12, 264, 300, 150);
            lstFonts.IntegralHeight = false;
            lstFonts.Font = new Font("Consolas", 10f);
            Label l4 = NewLabel("Preview: black = font and scan agree, grey = scan only, red = font only", 324, 244, 560);
            picPreview.SetBounds(324, 264, 564, 150);
            picPreview.BackColor = Color.White;
            picPreview.BorderStyle = BorderStyle.FixedSingle;
            picPreview.SizeMode = PictureBoxSizeMode.Zoom;

            Label l5 = NewLabel("Font:", 12, 432, 40);
            cmbFont.SetBounds(56, 428, 330, 24);
            cmbFont.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbFont.MaxDropDownItems = 18;
            foreach (string name in FontChoice.Families(fonts)) cmbFont.Items.Add(name);
            chkBold.Text = "Bold";
            chkBold.SetBounds(404, 429, 62, 24);
            chkBold.Font = new Font(Font, FontStyle.Bold);
            chkItalic.Text = "Italic";
            chkItalic.SetBounds(472, 429, 64, 24);
            chkItalic.Font = new Font(Font, FontStyle.Italic);
            chkSame.Text = "Same font for all lines";
            chkSame.SetBounds(560, 429, 220, 24);
            chkSame.Checked = true;
            lblStyle.SetBounds(56, 458, 832, 18);
            lblStyle.ForeColor = Color.DimGray;

            lblInfo.SetBounds(12, 488, 876, 36);
            lblInfo.ForeColor = Color.DimGray;
            chkKeep.Text = "Keep the text object as well";
            chkKeep.Checked = keepText;
            chkKeep.SetBounds(12, 550, 300, 24);
            btnOk.Text = "Draw polylines";
            btnOk.SetBounds(660, 548, 120, 30);
            btnCancel.Text = "Cancel";
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.SetBounds(788, 548, 100, 30);
            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.AddRange(new Control[] { lm, cmbMethod, lblCount, l1, clbLines, l1b, picScan, l2, txtText, btnMatch,
                                              l3, lstFonts, l4, picPreview, l5, cmbFont, chkBold, chkItalic, chkSame,
                                              lblStyle, lblInfo, chkKeep, btnOk, btnCancel });

            // Every way the letters were found that gave something, the chosen one first.
            blocks.Add(scan);
            foreach (ScanResult alt in scan.Alternatives)
                if (alt != scan && alt.Level != null && alt.Lines.Count > 0 && alt.TextScore > 0.05) blocks.Add(alt);
            foreach (ScanResult b in blocks)
                cmbMethod.Items.Add(string.Format("{0}  -  {1} line{2}", ScanText.Describe(b), b.Lines.Count, b.Lines.Count == 1 ? "" : "s"));

            cmbMethod.SelectedIndexChanged += delegate { if (!syncing) SwitchBlock(cmbMethod.SelectedIndex); };
            clbLines.SelectedIndexChanged += delegate { if (!syncing) ShowLine(); };
            txtText.TextChanged += delegate { if (!syncing) TextEdited(); };
            btnMatch.Click += delegate { MatchSelected(); };
            lstFonts.SelectedIndexChanged += delegate { if (!syncing) PickFromList(); };
            lstFonts.DoubleClick += delegate { Accept(); };
            cmbFont.SelectedIndexChanged += delegate { if (!syncing) PickByHand(); };
            chkBold.CheckedChanged += delegate { if (!syncing) PickByHand(); };
            chkItalic.CheckedChanged += delegate { if (!syncing) PickByHand(); };
            chkSame.CheckedChanged += delegate { if (!syncing) SameChanged(); };
            btnOk.Click += delegate { Accept(); };

            syncing = true;
            cmbMethod.SelectedIndex = 0;
            syncing = false;
            LoadBlock(scan);
            Shown += delegate { FirstMatch(); };
        }

        static Label NewLabel(string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, w, 18);
            return l;
        }

        // ------------------------------------------------------------------ lines

        LineState Current
        {
            get { return clbLines.SelectedIndex >= 0 && clbLines.SelectedIndex < lines.Count ? lines[clbLines.SelectedIndex] : null; }
        }

        bool Same { get { return chkSame.Checked || lines.Count <= 1; } }

        Pick CurrentPick
        {
            get { return Same ? shared : (Current == null ? null : Current.Pick); }
            set { if (Same) shared = value; else if (Current != null) Current.Pick = value; }
        }

        void LoadBlock(ScanResult b)
        {
            block = b;
            lines.Clear();
            shared = null;
            shownMatches = new List<FontMatch>();
            syncing = true;
            clbLines.Items.Clear();
            foreach (ScanResult l in b.Lines)
            {
                LineState ls = new LineState();
                ls.Line = l;
                ls.Text = l.Text ?? "";
                lines.Add(ls);
                clbLines.Items.Add(ItemText(lines.Count, ls.Text), true);
            }
            lstFonts.Items.Clear();
            chkSame.Visible = lines.Count > 1;
            lblCount.Text = lines.Count == 1 ? "1 line of text in the window" : lines.Count + " lines of text in the window";
            if (lines.Count > 0) clbLines.SelectedIndex = Reference();
            syncing = false;
            ShowLine();
        }

        static string ItemText(int number, string text)
        {
            return number + ". " + (text.Trim().Length > 0 ? text.Trim() : "(not read: type it)");
        }

        // The line fonts are matched on first: the one with the most ink among those with text.
        int Reference()
        {
            int best = 0, bestInk = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                int ink = lines[i].Line.Level.Count + (lines[i].Text.Trim().Length > 0 ? 1 << 24 : 0);
                if (ink > bestInk) { bestInk = ink; best = i; }
            }
            return best;
        }

        void SwitchBlock(int index)
        {
            if (index < 0 || index >= blocks.Count || blocks[index] == block) return;
            ScanResult b = blocks[index];
            Cursor = Cursors.WaitCursor;
            lblInfo.Text = "Reading the text...";
            Refresh();
            try { ScanText.Read(b, null); }
            finally { Cursor = Cursors.Default; }
            LoadBlock(b);
            FirstMatch();
        }

        void FirstMatch()
        {
            LineState ls = Current;
            if (ls == null) return;
            if (ls.Text.Trim().Length > 0) MatchSelected();
            else
            {
                lblInfo.Text = "Windows could not read the text" + (block.OcrError.Length > 0 ? " (" + block.OcrError + ")" : "") +
                               ". Type it above and click Match fonts, or try another way under \"Letters found by\".";
                txtText.Focus();
            }
        }

        void ShowLine()
        {
            LineState ls = Current;
            syncing = true;
            txtText.Text = ls == null ? "" : ls.Text;
            syncing = false;
            Image old = picScan.Image;
            picScan.Image = ls == null ? null : ls.Line.Level.ToBitmap(8);
            if (old != null) old.Dispose();
            ShowMatches(ls != null && ls.Matches != null ? ls.Matches : (Same ? shownMatches : new List<FontMatch>()));
            SyncFontControls();
            ShowPreview();
            // Lines with their own fonts: a line that has none yet is matched as soon as it is selected.
            if (!Same && ls != null && ls.Pick == null && ls.Text.Trim().Length > 0 && Visible) MatchSelected();
        }

        void TextEdited()
        {
            LineState ls = Current;
            if (ls == null) return;
            ls.Text = txtText.Text;
            int i = clbLines.SelectedIndex;
            bool ticked = clbLines.GetItemChecked(i);
            syncing = true;
            clbLines.Items[i] = ItemText(i + 1, ls.Text);
            clbLines.SetItemChecked(i, ticked);
            if (clbLines.SelectedIndex != i) clbLines.SelectedIndex = i;
            syncing = false;
        }

        // ------------------------------------------------------------------ fonts

        // Ranks every font against the selected line and takes the best as the font.
        void MatchSelected()
        {
            LineState ls = Current;
            if (ls == null) return;
            if (ls.Text.Trim().Length == 0)
            {
                lblInfo.Text = "Type the text of this line first.";
                txtText.Focus();
                return;
            }
            if (!Rank(ls)) return;
            ShowMatches(ls.Matches);
            if (ls.Matches.Count > 0)
            {
                syncing = true;
                lstFonts.SelectedIndex = 0;
                syncing = false;
                PickFromList();
                lblInfo.Text = "Compared " + fonts.Count + " font styles. A score near 100% is a close match; check the preview. " +
                               "Not the right font? Choose another under Font, and set Bold and Italic." +
                               (lines.Count > 1 ? " Lines in different fonts? Untick \"Same font for all lines\"." : "");
            }
            else lblInfo.Text = "No font could draw that text. Choose one under Font.";
        }

        bool Rank(LineState ls)
        {
            Cursor = Cursors.WaitCursor;
            lblInfo.Text = "Comparing " + fonts.Count + " font styles...";
            Refresh();
            try
            {
                double before = ls.Line.AngleDeg;
                ls.Matches = ls.Line.OrientationKnown ? FontMatcher.Rank(ls.Line.Level, ls.Text.Trim(), fonts, 5)
                                                      : FontMatcher.RankBothWays(ls.Line, ls.Text.Trim(), fonts, 5);
                if (ls.Line.AngleDeg != before && ls == Current)
                {
                    Image old = picScan.Image;
                    picScan.Image = ls.Line.Level.ToBitmap(8);
                    if (old != null) old.Dispose();
                }
                return true;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        void ShowMatches(List<FontMatch> matches)
        {
            shownMatches = matches;
            syncing = true;
            lstFonts.Items.Clear();
            for (int i = 0; i < matches.Count; i++)
            {
                FontMatch m = matches[i];
                string extra = (Math.Abs(m.WidthFactor - 1) > 0.05 ? string.Format("  w{0:F2}", m.WidthFactor) : "")
                             + (m.ObliqueDeg != 0 ? "  slant" : "");
                lstFonts.Items.Add(string.Format("{0}. {1,-24}{2,4:P0}{3}", i + 1, Short(m.Font.Name, 24), m.Score, extra));
            }
            Pick p = CurrentPick;
            lstFonts.SelectedIndex = p != null && p.Auto != null ? matches.IndexOf(p.Auto) : -1;
            syncing = false;
        }

        static string Short(string s, int n) { return s.Length <= n ? s : s.Substring(0, n - 1) + "~"; }

        // The user clicked one of the best matches: it becomes the font, with its own bold and italic.
        void PickFromList()
        {
            int i = lstFonts.SelectedIndex;
            if (i < 0 || i >= shownMatches.Count) return;
            FontMatch m = shownMatches[i];
            Pick p = new Pick();
            p.Family = FontChoice.FamilyOf(m.Font);
            p.Bold = !m.Font.IsShx && (m.Font.Style & FontStyle.Bold) != 0;
            p.Italic = m.ObliqueDeg != 0 || (!m.Font.IsShx && (m.Font.Style & FontStyle.Italic) != 0);
            p.Auto = m;
            CurrentPick = p;
            SyncFontControls();
            ShowPreview();
        }

        // The user chose a font from the list, or switched Bold or Italic: that overrides the match.
        void PickByHand()
        {
            if (cmbFont.SelectedItem == null) return;
            Pick p = new Pick();
            p.Family = (string)cmbFont.SelectedItem;
            p.Bold = chkBold.Checked;
            p.Italic = chkItalic.Checked;
            CurrentPick = p;
            syncing = true;
            lstFonts.SelectedIndex = -1;
            syncing = false;
            SyncFontControls();
            ShowPreview();
        }

        void SameChanged()
        {
            // Going to one font per line: the selected line keeps the shared font, the others are
            // matched on their own when selected (or when drawing).
            if (!Same && Current != null && Current.Pick == null) Current.Pick = shared;
            if (Same && Current != null && Current.Pick != null) shared = Current.Pick;
            ShowLine();
        }

        // Shows the current font in the Font list and the Bold and Italic boxes, greys out what the
        // family cannot do, and says so.
        void SyncFontControls()
        {
            Pick p = CurrentPick;
            syncing = true;
            if (p == null)
            {
                cmbFont.SelectedIndex = -1;
                chkBold.Checked = chkItalic.Checked = false;
                chkBold.Enabled = chkItalic.Enabled = false;
                lblStyle.Text = "No font yet: click Match fonts, or choose one here.";
                syncing = false;
                return;
            }
            bool isShx, hasBold, hasNotBold, hasItalic;
            FontChoice.Abilities(fonts, p.Family, out isShx, out hasBold, out hasNotBold, out hasItalic);
            if (!hasBold && !hasNotBold) hasNotBold = true;         // a family not in the list: plain only
            if (!hasBold) p.Bold = false;
            if (!hasNotBold) p.Bold = true;
            int at = cmbFont.FindStringExact(p.Family);
            cmbFont.SelectedIndex = at;
            chkBold.Checked = p.Bold;
            chkItalic.Checked = p.Italic;
            chkBold.Enabled = hasBold && hasNotBold;
            chkItalic.Enabled = true;

            string note;
            if (isShx) note = "SHX font: no bold. Italic slants it " + FontChoice.SlantDeg + " degrees.";
            else if (!hasBold) note = p.Family + " has no bold style.";
            else if (!hasNotBold) note = p.Family + " only comes in bold.";
            else if (!hasItalic) note = p.Family + " has no italic style: Italic slants it " + FontChoice.SlantDeg + " degrees.";
            else note = "";
            string source = p.Auto != null ? "Auto-detected." : "Chosen by hand.";
            lblStyle.Text = (source + " " + note).Trim();
            syncing = false;
        }

        // The current font fitted to one line. Null if the font cannot draw the text.
        FontMatch MatchFor(LineState ls, Pick p)
        {
            if (p == null || ls.Text.Trim().Length == 0) return null;
            if (p.Auto != null && ls.Matches != null && ls.Matches.Contains(p.Auto)) return p.Auto;
            FontCandidate f;
            double slant;
            if (p.Auto != null)
            {
                f = p.Auto.Font;                    // the match found on another line: same font and slant
                slant = p.Auto.ObliqueDeg;
            }
            else
            {
                string note;
                f = FontChoice.Resolve(fonts, p.Family, p.Bold, p.Italic, out slant, out note);
            }
            if (f == null) return null;
            return ls.Line.OrientationKnown ? FontMatcher.Fit(ls.Line.Level, ls.Text.Trim(), f, slant)
                                            : FontMatcher.FitBothWays(ls.Line, ls.Text.Trim(), f, slant);
        }

        void ShowPreview()
        {
            LineState ls = Current;
            FontMatch m = ls == null ? null : MatchFor(ls, CurrentPick);
            Image old = picPreview.Image;
            picPreview.Image = m == null ? null : Overlay(ls.Line.Level, m);
            if (old != null) old.Dispose();
            if (m != null && CurrentPick != null && CurrentPick.Auto == null)
                lblInfo.Text = string.Format("{0} fits this line {1:P0}.", m.Font.Name + (m.ObliqueDeg != 0 ? " slanted" : ""), m.Score);
        }

        static Bitmap Overlay(InkImage level, FontMatch m)
        {
            InkImage s = level.Crop(level.InkBounds());
            InkImage target = s.Resize(m.Render.W, m.Render.H);
            Bitmap b = new Bitmap(target.W + 8, target.H + 8, PixelFormat.Format24bppRgb);
            BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            byte[] raw = new byte[d.Stride * b.Height];
            for (int k = 0; k < raw.Length; k++) raw[k] = 255;
            for (int y = 0; y < target.H; y++)
                for (int x = 0; x < target.W; x++)
                {
                    bool a = target[x, y], f = m.Render[x, y];
                    if (!a && !f) continue;
                    int o = ((y + 4) * d.Stride) + ((x + 4) * 3);
                    if (a && f) { raw[o] = raw[o + 1] = raw[o + 2] = 0; }
                    else if (a) { raw[o] = raw[o + 1] = raw[o + 2] = 190; }
                    else { raw[o] = 40; raw[o + 1] = 40; raw[o + 2] = 220; }
                }
            Marshal.Copy(raw, 0, d.Scan0, raw.Length);
            b.UnlockBits(d);
            return b;
        }

        // ------------------------------------------------------------------ result

        // Every ticked line with text gets its font fitted and goes to Choices.
        void Accept()
        {
            List<LineChoice> result = new List<LineChoice>();
            for (int i = 0; i < lines.Count; i++)
            {
                LineState ls = lines[i];
                if (!clbLines.GetItemChecked(i)) continue;
                if (ls.Text.Trim().Length == 0)
                {
                    clbLines.SelectedIndex = i;
                    lblInfo.Text = "Line " + (i + 1) + " has no text. Type it, or untick the line to leave it out.";
                    txtText.Focus();
                    return;
                }
                Pick p = Same ? shared : ls.Pick;
                if (p == null)
                {
                    // No font yet for this line: take its best match.
                    if (!Rank(ls) || ls.Matches.Count == 0)
                    {
                        clbLines.SelectedIndex = i;
                        lblInfo.Text = "No font could draw line " + (i + 1) + ". Choose one under Font.";
                        return;
                    }
                    FontMatch top = ls.Matches[0];
                    p = new Pick();
                    p.Family = FontChoice.FamilyOf(top.Font);
                    p.Bold = !top.Font.IsShx && (top.Font.Style & FontStyle.Bold) != 0;
                    p.Italic = top.ObliqueDeg != 0 || (!top.Font.IsShx && (top.Font.Style & FontStyle.Italic) != 0);
                    p.Auto = top;
                    if (Same) shared = p; else ls.Pick = p;
                }
                FontMatch m = MatchFor(ls, p);
                if (m == null)
                {
                    clbLines.SelectedIndex = i;
                    lblInfo.Text = "That font cannot draw line " + (i + 1) + ". Choose another under Font.";
                    return;
                }
                result.Add(new LineChoice { Line = ls.Line, Text = ls.Text.Trim(), Match = m });
            }
            if (result.Count == 0)
            {
                lblInfo.Text = "Tick at least one line.";
                return;
            }
            Choices = result;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
