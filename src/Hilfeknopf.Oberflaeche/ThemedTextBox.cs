using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Hilfeknopf.Oberflaeche;

/// <summary>
/// Textfeld in derselben Form wie Knöpfe und Dropdownlisten: runde Ecken, Innenabstand, einzeilig mittig,
/// lesbarer Hinweistext und eine Bildlaufleiste nur dann, wenn der Text nicht hineinpasst.
/// </summary>
public class ThemedTextBox : TextBox, IThemedControl {
    private const int WmSize = 0x0005, WmPaint = 0x000F, WmNcCalcSize = 0x0083, WmNcPaint = 0x0085, EmGetLineCount = 0x00BA;
    private string _hinweis = "";
    private bool _leiste = true, _prueft;

    public ThemedTextBox() {
        BorderStyle = BorderStyle.FixedSingle;
        AutoSize = false; // Sonst bestimmt allein die Schrift die Höhe.
        ApplyTheme();
    }

    private bool MitRahmen => BorderStyle == BorderStyle.FixedSingle;

    protected override CreateParams CreateParams {
        get {
            var werte = base.CreateParams;
            werte.Style &= ~0x00800000; // WS_BORDER: Windows zöge sonst innen eine zweite Linie.
            return werte;
        }
    }

    // Windows zeichnet den eigenen Hinweistext auf dunklem Grund fast unsichtbar.
    [DefaultValue(""), System.Diagnostics.CodeAnalysis.AllowNull]
    public override string PlaceholderText {
        get => _hinweis;
        set {
            _hinweis = value ?? "";
            Invalidate();
        }
    }

    public void ApplyTheme() {
        BackColor = MitRahmen ? AppTheme.SurfaceAlt : AppTheme.Surface;
        ForeColor = AppTheme.Text;
        RahmenNeu();
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        AppTheme.ApplyNativeTheme(this);
        _leiste = true;
        // Windows hat den Innenabstand beim Anlegen noch ohne Schrift berechnet.
        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOACTIVATE | 0x0004 | 0x0020); // NOZORDER, FRAMECHANGED
        LeistePruefen();
    }

    protected override void OnTextChanged(EventArgs e) {
        base.OnTextChanged(e);
        LeistePruefen();
    }

    protected override void OnGotFocus(EventArgs e) {
        base.OnGotFocus(e);
        RahmenNeu();
    }

    protected override void OnLostFocus(EventArgs e) {
        base.OnLostFocus(e);
        RahmenNeu();
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == WmNcCalcSize && MitRahmen) {
            // Beide Formen dieser Nachricht beginnen mit dem Rechteck des Fensters.
            var flaeche = Marshal.PtrToStructure<Rechteck>(m.LParam);
            var (seite, oben) = (Dpi.S(6), Multiline ? Dpi.S(4) : Math.Max(1, (flaeche.Unten - flaeche.Oben - FontHeight) / 2));
            if (flaeche.Rechts - flaeche.Links > 4 * seite && flaeche.Unten - flaeche.Oben > 2 * oben + 2) {
                flaeche = new Rechteck(flaeche.Links + seite, flaeche.Oben + oben, flaeche.Rechts - (Multiline ? Dpi.S(2) : seite), flaeche.Unten - oben);
                Marshal.StructureToPtr(flaeche, m.LParam, false);
            }
        }
        base.WndProc(ref m);
        if (m.Msg == WmNcPaint && MitRahmen && IsHandleCreated) {
            RahmenZeichnen();
        } else if (m.Msg == WmPaint && TextLength == 0 && !Focused && _hinweis.Length > 0) {
            using var g = Graphics.FromHwnd(Handle);
            TextRenderer.DrawText(g, _hinweis, Font, ClientRectangle, AppTheme.SubtleText, BackColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | (Multiline ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine));
        } else if (m.Msg == WmSize) {
            LeistePruefen();
        }
    }

    private void LeistePruefen() {
        if (_prueft || !IsHandleCreated || !Multiline || !WordWrap || ScrollBars != ScrollBars.Vertical) {
            return;
        }
        _prueft = true;
        try {
            // Ohne Leiste ist die Zeile breiter. Erst wenn der Text auch so nicht passt, braucht es sie.
            Leiste(false);
            var zeilen = (int)NativeMethods.SendMessage(Handle, EmGetLineCount, IntPtr.Zero, IntPtr.Zero);
            Leiste(zeilen * FontHeight > ClientSize.Height);
        } finally {
            _prueft = false;
        }
    }

    private void Leiste(bool zeigen) {
        if (_leiste != zeigen) {
            _leiste = zeigen;
            ShowScrollBar(Handle, 1, zeigen);
            RahmenNeu();
        }
    }

    private void RahmenNeu() {
        if (IsHandleCreated) {
            NativeMethods.RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, NativeMethods.RDW_FRAME | NativeMethods.RDW_INVALIDATE);
        }
    }

    private void RahmenZeichnen() {
        var hdc = NativeMethods.GetWindowDC(Handle);
        if (hdc == IntPtr.Zero) {
            return;
        }
        try {
            GetWindowRect(Handle, out var fenster);
            var ecke = PointToScreen(Point.Empty);
            var innen = new Rectangle(ecke.X - fenster.Links, ecke.Y - fenster.Oben, ClientSize.Width, ClientSize.Height);
            if (Multiline && ScrollBars != ScrollBars.None && (_leiste || !WordWrap)) {
                innen.Width += SystemInformation.VerticalScrollBarWidth;
            }
            using var g = Graphics.FromHdc(hdc);
            var ganz = new Rectangle(0, 0, Width, Height);
            using var form = AppTheme.RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), Dpi.S(3));
            using var rand = new Region(ganz);
            using var ecken = new Region(ganz);
            using var flaeche = new SolidBrush(BackColor);
            using var dahinter = new SolidBrush(AppTheme.EffectiveBack(this));
            using var stift = new Pen(Focused && !ReadOnly ? AppTheme.Accent : AppTheme.InputBorder);
            rand.Exclude(innen);
            ecken.Exclude(form);
            g.FillRegion(flaeche, rand);
            g.FillRegion(dahinter, ecken);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawPath(stift, form);
        } finally {
            _ = NativeMethods.ReleaseDC(Handle, hdc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Rechteck(int links, int oben, int rechts, int unten) {
        public readonly int Links = links, Oben = oben, Rechts = rechts, Unten = unten;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr fenster, out Rechteck rechteck);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowScrollBar(IntPtr fenster, int leiste, [MarshalAs(UnmanagedType.Bool)] bool zeigen);
}
