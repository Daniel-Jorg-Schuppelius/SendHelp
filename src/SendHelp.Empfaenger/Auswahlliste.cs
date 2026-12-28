using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Alle offenen Meldungen. Je Meldung drei Zeilen: Kunde und Eingang, Anfang der Meldung, Stand und Computer.</summary>
internal sealed class Auswahlliste : ListBox, IThemedControl {
    private static readonly Font KundeSchrift = Dpi.Font("Segoe UI Semibold", 9.75F);
    private const TextFormatFlags Zeile = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
        | TextFormatFlags.PreserveGraphicsTranslateTransform; // Sonst landet im Zwischenbild nur die erste Zeile an der richtigen Stelle.
    private bool _fuellt;

    /// <summary>Der Betreuer hat eine andere Meldung gewählt.</summary>
    public event Action<BetreuerMeldung>? Gewaehlt;

    // ToString() liest die Sprachausgabe vor.
    private sealed record Eintrag(BetreuerMeldung Meldung) {
        public override string ToString() => $"{Meldungstext.Stand(Meldung)}, {Meldung.Kunde}, {Meldung.Rechner}, {Meldung.Text}";
    }

    public Auswahlliste() {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = Dpi.S(68);
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        AccessibleName = "Offene Meldungen";
        ApplyTheme();
    }

    public void ApplyTheme() {
        (BackColor, ForeColor) = (AppTheme.Surface, AppTheme.Text);
        if (IsHandleCreated) {
            AppTheme.ApplyNativeTheme(this);
        }
    }

    public void Zeigen(IReadOnlyList<BetreuerMeldung> meldungen, Guid? gewaehlt) {
        var neu = meldungen.Select(m => new Eintrag(m)).ToArray();
        if (!neu.Select(Sichtbares).SequenceEqual(Items.Cast<Eintrag>().Select(Sichtbares))) {
            var oben = TopIndex;
            _fuellt = true;
            BeginUpdate();
            Items.Clear();
            Items.AddRange(neu);
            if (neu.Length > 0) {
                TopIndex = Math.Clamp(oben, 0, neu.Length - 1);
            }
            EndUpdate();
            _fuellt = false;
        } else {
            _fuellt = true;
            for (var i = 0; i < neu.Length; i++) {
                Items[i] = neu[i]; // Sieht gleich aus, trägt aber den neuen Stand.
            }
            _fuellt = false;
        }
        Markieren(gewaehlt);
    }

    public void Markieren(Guid? id) {
        _fuellt = true;
        SelectedIndex = Items.Cast<Eintrag>().ToList().FindIndex(e => e.Meldung.Id == id);
        _fuellt = false;
    }

    private static (Guid, string, string) Sichtbares(Eintrag e) => (e.Meldung.Id, Meldungstext.Zeit(e.Meldung.EingegangenUm), Meldungstext.Stand(e.Meldung));

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        AppTheme.ApplyNativeTheme(this);
    }

    protected override void OnSelectedIndexChanged(EventArgs e) {
        base.OnSelectedIndexChanged(e);
        if (!_fuellt && SelectedItem is Eintrag { Meldung: var m }) {
            Gewaehlt?.Invoke(m);
        }
    }

    protected override void OnDrawItem(DrawItemEventArgs e) {
        if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0) {
            return;
        }
        var m = ((Eintrag)Items[e.Index]).Meldung;
        var gewaehlt = (e.State & DrawItemState.Selected) != 0;
        // Erst daneben zeichnen, sonst flackert die Liste.
        using var puffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds);
        var g = puffer.Graphics;
        var grund = gewaehlt ? AppTheme.NavSelected : BackColor;
        using (var flaeche = new SolidBrush(grund)) {
            g.FillRectangle(flaeche, e.Bounds);
        }
        if (!gewaehlt) {
            using var linie = new Pen(AppTheme.TableLine);
            g.DrawLine(linie, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }
        if (Meldungsliste.Wartet(m)) {
            using var streifen = new SolidBrush(Meldungstext.Farbe(m));
            g.FillRectangle(streifen, e.Bounds.Left, e.Bounds.Top + Dpi.S(8), Dpi.S(3), e.Bounds.Height - Dpi.S(16));
        }
        var innen = Rectangle.Inflate(e.Bounds, -Dpi.S(12), 0);
        var leise = gewaehlt ? AppTheme.Blend(AppTheme.Text, grund, 0.75f) : AppTheme.SubtleText;
        Paar(g, innen, Dpi.S(7), m.Kunde, KundeSchrift, AppTheme.Text, Meldungstext.Zeit(m.EingegangenUm), leise);
        TextRenderer.DrawText(g, m.Text.ReplaceLineEndings(" "), Ui.BaseFont, new Rectangle(innen.Left, innen.Top + Dpi.S(26), innen.Width, Dpi.S(17)), AppTheme.Text, Zeile);
        var farbe = Meldungstext.Farbe(m);
        Paar(g, innen, Dpi.S(44), Meldungstext.Stand(m), Ui.BaseFont, farbe == AppTheme.SubtleText ? leise : farbe, m.Rechner ?? "", leise);
        puffer.Render();
    }

    /// <summary>Links der wichtige Text, rechts der kurze. Wird es eng, bekommt der rechte höchstens die Hälfte.</summary>
    private static void Paar(Graphics g, Rectangle innen, int oben, string links, Font schrift, Color farbe, string rechts, Color rechtsFarbe) {
        var breite = Math.Min(innen.Width / 2, TextRenderer.MeasureText(g, rechts, Ui.BaseFont, Size.Empty, Zeile & ~TextFormatFlags.EndEllipsis).Width);
        TextRenderer.DrawText(g, rechts, Ui.BaseFont, new Rectangle(innen.Right - breite, innen.Top + oben, breite, Dpi.S(18)), rechtsFarbe, Zeile);
        TextRenderer.DrawText(g, links, schrift, new Rectangle(innen.Left, innen.Top + oben, innen.Width - breite - Dpi.S(8), Dpi.S(18)), farbe, Zeile);
    }
}
