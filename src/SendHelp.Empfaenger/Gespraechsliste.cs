using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Je Meldung drei Zeilen: Kunde und Uhrzeit, Computer und Abgleichnummer, Anfang der Meldung.</summary>
internal sealed class Gespraechsliste : ListBox, IThemedControl {
    private static readonly Font KundeSchrift = Dpi.Font("Segoe UI Semibold", 9.75F);
    private const TextFormatFlags Zeile = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
        | TextFormatFlags.PreserveGraphicsTranslateTransform; // Sonst landet im Zwischenbild nur die erste Zeile an der richtigen Stelle.
    private bool _fuellt;

    /// <summary>Der Betreuer hat ein anderes Gespräch gewählt.</summary>
    public event Action<BetreuerMeldung>? Gewaehlt;

    // ToString() liest die Sprachausgabe vor.
    private sealed record Eintrag(BetreuerMeldung Meldung) {
        public override string ToString() => $"{(Meldung.AntwortUm is null ? "" : "Neue Antwort, ")}{Meldung.Kunde}, {Meldung.Rechner}, {Meldung.Abgleichnummer}, {Meldung.Text}";
    }

    public Gespraechsliste() {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = Dpi.S(68);
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        AccessibleName = "Gespräche";
        ApplyTheme();
    }

    public void ApplyTheme() {
        (BackColor, ForeColor) = (AppTheme.Surface, AppTheme.Text);
        if (IsHandleCreated) {
            AppTheme.ApplyNativeTheme(this);
        }
    }

    public void Zeigen(IReadOnlyList<BetreuerMeldung> gespraeche, Guid? gewaehlt) {
        var neu = gespraeche.Select(m => new Eintrag(m)).ToArray();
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

    private static (Guid, string, bool) Sichtbares(Eintrag e) => (e.Meldung.Id, ListenFenster.Zeit(ChatSeite.Zuletzt(e.Meldung)), e.Meldung.AntwortUm is null);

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
        var innen = Rectangle.Inflate(e.Bounds, -Dpi.S(10), 0);
        var ungelesen = m.AntwortUm is not null;
        var leise = gewaehlt ? AppTheme.Blend(AppTheme.Text, grund, 0.75f) : AppTheme.SubtleText;
        var zeit = ungelesen ? $"neu, {ListenFenster.Zeit(ChatSeite.Zuletzt(m))}" : ListenFenster.Zeit(ChatSeite.Zuletzt(m));
        var breite = TextRenderer.MeasureText(g, zeit, Ui.BaseFont, Size.Empty, Zeile & ~TextFormatFlags.EndEllipsis).Width;
        TextRenderer.DrawText(g, zeit, Ui.BaseFont, new Rectangle(innen.Right - breite, innen.Top + Dpi.S(8), breite, Dpi.S(18)), ungelesen ? AppTheme.Warning : leise, Zeile);
        TextRenderer.DrawText(g, m.Kunde, KundeSchrift, new Rectangle(innen.Left, innen.Top + Dpi.S(7), innen.Width - breite - Dpi.S(8), Dpi.S(18)), AppTheme.Text, Zeile);
        TextRenderer.DrawText(g, m.Rechner is null ? m.Abgleichnummer : $"{m.Rechner}, {m.Abgleichnummer}", Ui.BaseFont,
            new Rectangle(innen.Left, innen.Top + Dpi.S(26), innen.Width, Dpi.S(17)), leise, Zeile);
        TextRenderer.DrawText(g, m.Text.ReplaceLineEndings(" "), Ui.BaseFont, new Rectangle(innen.Left, innen.Top + Dpi.S(44), innen.Width, Dpi.S(17)), AppTheme.Text, Zeile);
        puffer.Render();
    }
}
