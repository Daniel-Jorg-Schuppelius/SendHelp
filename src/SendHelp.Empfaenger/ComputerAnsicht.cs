using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Der Computer zur gewählten Meldung: alles, was GetHelp mitgeschickt hat, und das Bildschirmfoto.</summary>
internal sealed class ComputerAnsicht : ScrollHostPanel {
    private readonly Label _name, _stand, _fehler;
    private readonly Computerblatt _daten;
    private readonly ThemedButton _kopieren, _foto;
    private readonly Betreuerdienst _dienst;
    private BetreuerMeldung? _meldung;
    private string _kopf = "";

    public ComputerAnsicht(Size groesse, Betreuerdienst dienst) {
        (_dienst, Size) = (dienst, groesse);
        _name = Ui.Label(this, "", -5, 0, Width);
        (_name.Font, _name.Height, _name.Anchor) = (Ui.PageTitleFont, 26, Ui.AnchorTop);
        _stand = Ui.Label(this, "", -3, 27, Width, subtle: true);
        _stand.Anchor = Ui.AnchorTop;
        _daten = new Computerblatt { Location = new Point(0, 56), Size = new Size(Width, Height - 98), Anchor = Ui.AnchorAll };
        Controls.Add(_daten);
        _fehler = Ui.Label(this, "", -3, Height - 25, Width - 290);
        (_fehler.Tag, _fehler.ForeColor, _fehler.Anchor) = ("nostyle", AppTheme.Error, Ui.AnchorBottom);
        _foto = Ui.Button(null, "Bildschirmfoto", 140);
        _foto.Click += async (_, _) => await FotoZeigenAsync();
        _kopieren = Ui.Button(null, "Alles kopieren", 140, icon: IconKind.Copy);
        _kopieren.Click += (_, _) => Zwischenablage.Kopieren($"{_kopf}{Environment.NewLine}{Environment.NewLine}{_daten.AlsText()}");
        Rahmen.Knopfzeile(this, Width, Height - 32, _foto, _kopieren);
    }

    public async Task ZeigenAsync(BetreuerMeldung m) {
        if (m.Id != _meldung?.Id) {
            _daten.Zeigen([]);
            _name.Text = m.Rechner ?? "Kein Computer";
            _stand.Text = m.Rechner is null ? "Zu dieser Meldung ist kein Computer bekannt." : "Wird geladen …";
        }
        _meldung = m;
        _fehler.Text = "";
        _foto.Visible = m.HatScreenshot;
        _kopieren.Enabled = _daten.Gefuellt;
        if (m.Rechner is null) {
            return;
        }
        try {
            var c = await _dienst.ComputerAsync(m.Id);
            if (IsDisposed || _meldung.Id != m.Id) {
                return; // Inzwischen ist eine andere Meldung gewählt.
            }
            _kopf = $"{c.Rechner}, {c.Benutzer}";
            _name.Text = c.Rechner;
            _stand.Text = $"Angemeldet: {c.Benutzer}" + (c.Stand is { } stand ? $", Stand der Angaben {Meldungstext.Zeit(stand)}" : "");
            _daten.Zeigen(c.Gruppen, "Zu diesem Computer liegen keine technischen Angaben vor. Der Kunde hat sie nicht mitgeschickt, oder ihre Löschfrist ist abgelaufen.", c.Auffaellig);
            _kopieren.Enabled = _daten.Gefuellt;
        } catch (DienstFehler e) {
            if (!IsDisposed && _meldung.Id == m.Id) {
                (_fehler.Text, _stand.Text) = (e.Message, _daten.Gefuellt ? _stand.Text : "");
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
