using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Der Computer zu einer Meldung: alles, was GetHelp mitgeschickt hat, und das Bildschirmfoto.</summary>
internal sealed class ComputerSeite : Seite {
    private readonly Label _name, _worum, _auffaellig, _fehler;
    private readonly Datenblatt _daten;
    private readonly ThemedButton _kopieren, _foto, _zurueck;
    private readonly Betreuerdienst _dienst;
    private BetreuerMeldung? _meldung;

    /// <summary>Zurück zu den Meldungen.</summary>
    public event Action? Zurueck;

    public override Control? Eingabe => _zurueck;

    public ComputerSeite(Betreuerdienst dienst) : base(Listenseite.Breite, Listenseite.Hoehe) {
        _dienst = dienst;
        (_, _name, _worum) = Rahmen.Seitenkopf(this, "Computer", "", "");
        _auffaellig = Ui.Label(this, "", 21, 106, Width - 42);
        (_auffaellig.Tag, _auffaellig.ForeColor, _auffaellig.Font, _auffaellig.Anchor) = ("nostyle", AppTheme.Warning, Ui.HeaderFont, Ui.AnchorTop);
        _auffaellig.Height = 20;
        var bereich = Rahmen.Bereich(this, "Technische Angaben", 134, 508, Ui.AnchorAll);
        _daten = new Datenblatt { Location = new Point(20, 40), Size = new Size(bereich.Width - 37, 460), Anchor = Ui.AnchorAll };
        bereich.Controls.Add(_daten);
        _fehler = Ui.Label(this, "", 21, 656, 340);
        (_fehler.Tag, _fehler.ForeColor, _fehler.Height, _fehler.Anchor) = ("nostyle", AppTheme.Error, 36, Ui.AnchorBottom);

        _foto = Ui.Button(null, "Bildschirmfoto", 150, ButtonKind.Primary);
        _foto.Click += async (_, _) => await FotoZeigenAsync();
        _kopieren = Ui.Button(null, "Alles kopieren", 130, icon: IconKind.Copy);
        _kopieren.Click += (_, _) => Zwischenablage.Kopieren(_daten.AlsText());
        _zurueck = Ui.Button(null, "Zu den Meldungen", 150);
        _zurueck.Click += (_, _) => Zurueck?.Invoke();
        Rahmen.Knopfzeile(this, Width - 19, 656, _foto, _kopieren, _zurueck);
        _ = ZeigenAsync(null);
    }

    public async Task ZeigenAsync(BetreuerMeldung? m) {
        if (m?.Id != _meldung?.Id || m is null) {
            _daten.Zeigen(null);
            _auffaellig.Text = "";
        }
        _meldung = m;
        _fehler.Text = "";
        _name.Text = m?.Rechner ?? "Kein Computer";
        _foto.Visible = m is { HatScreenshot: true };
        _kopieren.Enabled = _daten.Gefuellt;
        _worum.Text = m is null ? "Wähl bei den Meldungen eine aus und klick auf „Computer“."
            : m.Rechner is null ? $"{m.Kunde}, zu dieser Meldung ist kein Computer bekannt." : m.Kunde;
        if (m?.Rechner is null) {
            return;
        }
        try {
            var c = await _dienst.ComputerAsync(m.Id);
            if (IsDisposed || _meldung?.Id != m.Id) {
                return; // Inzwischen ist eine andere Meldung gewählt.
            }
            _worum.Text = $"{m.Kunde}, angemeldet: {c.Benutzer}" + (c.Stand is { } stand ? $", Stand {ListenFenster.Zeit(stand)}" : "");
            _auffaellig.Text = string.Join(", ", c.Auffaellig);
            _daten.Zeigen(c);
            _kopieren.Enabled = _daten.Gefuellt;
        } catch (DienstFehler e) {
            if (!IsDisposed && _meldung?.Id == m.Id) {
                _fehler.Text = e.Message;
            }
        }
    }

    private async Task FotoZeigenAsync() {
        if (_meldung is not { } m) {
            return;
        }
        (_foto.Enabled, _fehler.Text) = (false, "");
        try {
            var daten = await _dienst.BildAsync(m.Id);
            if (!IsDisposed) {
                new FotoFenster(daten, $"{m.Kunde}, {m.Rechner}").Show(FindForm());
            }
        } catch (Exception e) when (e is DienstFehler or ArgumentException) {
            if (!IsDisposed) {
                _fehler.Text = e is DienstFehler ? e.Message : "Das Bild lässt sich nicht lesen.";
            }
        } finally {
            if (!IsDisposed) {
                _foto.Enabled = true;
            }
        }
    }
}

/// <summary>Gruppen mit Überschrift, darunter Name und Wert in zwei Spalten.</summary>
internal sealed class Datenblatt : Lesefeld {
    private Computerangaben? _computer;

    public Datenblatt() => AccessibleName = "Technische Angaben";

    public bool Gefuellt => _computer is { Gruppen.Count: > 0 };

    public void Zeigen(Computerangaben? c) {
        _computer = c;
        Aendern(c is null ? "" : AlsText() + c.Rechner);
    }

    public string AlsText() => _computer is not { } c ? "" : string.Join(Environment.NewLine,
        [$"{c.Rechner}, {c.Benutzer}", .. c.Gruppen.SelectMany(g => (string[])["", g.Titel, .. g.Werte.Select(w => $"{w.Name}: {w.Wert}")])]);

    protected override void Schreiben() {
        if (_computer is not { } c) {
            return;
        }
        if (c.Gruppen.Count == 0) {
            Absatz("Zu diesem Computer liegen keine technischen Angaben vor. Der Kunde hat sie nicht mitgeschickt, oder ihre Löschfrist ist abgelaufen.",
                Schrift, AppTheme.SubtleText, 0, 0);
        }
        foreach (var g in c.Gruppen) {
            Absatz(g.Titel, Ui.HeaderFont, AppTheme.Link, 0, 0);
            foreach (var w in g.Werte) {
                Absatz($"{Einzeilig(w.Name)}\t{Einzeilig(w.Wert)}", Schrift, AppTheme.Text, 0, 0, Dpi.S(220));
            }
            Absatz("", Schrift, AppTheme.Text, 0, 0);
        }
    }

    // Sonst verlöre die zweite Zeile ihre Spalte.
    private static string Einzeilig(string text) => text.ReplaceLineEndings(" ").Replace('\t', ' ');
}

/// <summary>Das Bildschirmfoto des Kunden, so groß wie das Fenster.</summary>
internal sealed class FotoFenster : FuturisticForm {
    private readonly Bitmap _bild;

    public FotoFenster(byte[] daten, string worum) {
        using (var strom = new MemoryStream(daten))
        using (var gelesen = Image.FromStream(strom)) {
            _bild = new Bitmap(gelesen); // Ohne Kopie müsste der Strom offen bleiben.
        }
        Text = "Bildschirmfoto";
        CaptionSubtitle = worum;
        ClientSize = new Size(1100, 700);
        StartPosition = FormStartPosition.CenterParent;
        EnableMaximizeButton = AllowResize = true;
        ResizeMinimum = new Size(500, 360);
        Font = Ui.BaseFont;
        Icon = Programmsymbol.Laden();
        Controls.Add(new PictureBox { Image = _bild, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill, AccessibleName = "Bildschirmfoto des Kunden" });
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _bild.Dispose();
        }
        base.Dispose(disposing);
    }
}
