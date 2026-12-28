namespace SendHelp.Oberflaeche;

/// <summary>Umschalter zwischen Ansichten: Text, unter dem gewählten ein Strich.</summary>
internal sealed class Reiter : Button, IThemedControl {
    private static readonly Font Gewaehlte = Ui.HeaderFont, Uebrige = Dpi.Font("Segoe UI", 10F);
    private bool _gewaehlt;

    public Reiter() {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        (Cursor, AccessibleRole) = (Cursors.Hand, AccessibleRole.PageTab);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Gewaehlt {
        get => _gewaehlt;
        set {
            (_gewaehlt, AccessibleDescription) = (value, value ? "ausgewählt" : "");
            Invalidate();
        }
    }

    public void ApplyTheme() => Invalidate();

    /// <summary>So breit wie der Text in der breiteren der beiden Schriften, damit beim Umschalten nichts rückt.</summary>
    public void Anpassen() => Width = TextRenderer.MeasureText(Text, Gewaehlte, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + Dpi.S(4);

    protected override void OnPaint(PaintEventArgs e) {
        var maus = ClientRectangle.Contains(PointToClient(MousePosition));
        e.Graphics.Clear(AppTheme.EffectiveBack(this));
        TextRenderer.DrawText(e.Graphics, Text, _gewaehlt ? Gewaehlte : Uebrige, ClientRectangle, _gewaehlt || maus ? AppTheme.Text : AppTheme.SubtleText,
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        // Die Linie, auf der die Reiter sitzen, läuft unter ihnen durch.
        using (var linie = new SolidBrush(AppTheme.Separator)) {
            e.Graphics.FillRectangle(linie, 0, Height - 1, Width, 1);
        }
        if (_gewaehlt) {
            using var strich = new SolidBrush(AppTheme.Accent);
            e.Graphics.FillRectangle(strich, 0, Height - Dpi.S(2), Width, Dpi.S(2));
        }
        if (Focused && ShowFocusCues) {
            ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
        }
    }

    protected override void OnMouseEnter(EventArgs e) {
        base.OnMouseEnter(e);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        Invalidate();
    }
}
