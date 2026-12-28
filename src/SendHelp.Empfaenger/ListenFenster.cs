using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Links alle offenen Meldungen, rechts die gewählte. Schließen blendet nur aus.</summary>
internal sealed class ListenFenster : FuturisticForm {
    private const int Links = 24, Listenbreite = 256, Rechts = 304;
    private readonly string _server;
    private readonly Arbeitsseite _seite = new() { Visible = true };
    private readonly Label _offen, _davon, _leer, _verbindung;
    private readonly Auswahlliste _liste;
    private readonly MeldungAnsicht _ansicht;
    private IReadOnlyList<BetreuerMeldung> _meldungen = [];
    private BetreuerMeldung? _gezeigt;
    private NavItem? _navMeldungen;

    /// <param name="antworten">Schickt die Antwort und liefert bei einem Fehler dessen Text.</param>
    /// <param name="schreiben">Schickt eine Nachricht aus dem Chat und liefert bei einem Fehler dessen Text.</param>
    public ListenFenster(string server, Betreuerdienst dienst, Func<BetreuerMeldung, StatusAenderung, Task<string?>> antworten,
        Func<BetreuerMeldung, NeueNachricht, Task<string?>> schreiben) {
        _server = server.TrimEnd('/');
        Text = "SendHelp";
        CaptionSubtitle = "Meldungen der Kunden";
        ClientSize = new Size(Arbeitsseite.Breite, Arbeitsseite.Hoehe + 44);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Ui.BaseFont;
        Icon = Programmsymbol.Laden();
        EnableSidebar = EnableMaximizeButton = AllowResize = true;
        ResizeMinimum = new Size(1020, 680);
        SidebarLogo = Programmsymbol.Logo;
        Controls.Add(_seite);
        _verbindung = new Label { Text = "Verbindet …", Tag = "nostyle", ForeColor = AppTheme.SubtleText }; // Rot, solange die Verbindung fehlt.
        FooterControl = Rahmen.Fusszeile(Arbeitsseite.Breite, _verbindung);
        Controls.Add(FooterControl);

        (_offen, _davon) = Rahmen.Seitenkopf(_seite, "Nichts offen", "");
        (_offen.Width, _davon.Width) = (Listenbreite, Listenbreite);
        _offen.Anchor = _davon.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        _liste = new Auswahlliste {
            Location = new Point(Links, Rahmen.Kopfhoehe), Size = new Size(Listenbreite, _seite.Height - Rahmen.Kopfhoehe - 12),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
        };
        _liste.Gewaehlt += m => Waehlen(m);
        _liste.MouseClick += (_, _) => _ansicht!.Eingabe?.Select();
        _seite.Controls.Add(_liste);
        _seite.Controls.Add(new Panel {
            Location = new Point(Rechts - 12, 0), Size = new Size(1, _seite.Height), Tag = "separator", Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
        });

        _leer = Ui.Label(_seite, "Gerade wartet niemand auf dich.", Rechts + 5, 22, subtle: true);
        _leer.Font = Ui.SubtitleFont;
        _ansicht = new MeldungAnsicht(new Size(_seite.Width - Rechts - 28, _seite.Height), _server, dienst, antworten, schreiben) {
            Location = new Point(Rechts + 8, 0), Anchor = Ui.AnchorAll, Visible = false,
        };
        _seite.Controls.Add(_ansicht);
    }

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);
        _seite.ScrollenAb(new Size(720, 540));
        _navMeldungen = AddNavItem(IconKind.Mail, "Meldungen", (_, _) => _liste.Select());
        _navMeldungen.Count = _meldungen.Count(Meldungsliste.Wartet);
        SelectNavItem(_navMeldungen);
        AddNavItem(IconKind.Home, "Webübersicht", (_, _) => Aufruf.Oeffnen(_server + "/"));
        CenterToScreen();
    }

    // Bei einem Alarm soll das Fenster zu sehen sein, aber keine Tasten abfangen, die gerade jemand tippt.
    protected override bool ShowWithoutActivation => true;

    /// <summary>Der Chat ist zu sehen. Dann lohnt es sich, öfter nach Antworten zu fragen.</summary>
    public bool ChatSichtbar => Visible && WindowState != FormWindowState.Minimized && _ansicht is { Visible: true, ImChat: true };

    public bool Entwuerfe => _ansicht.Entwuerfe;

    public void ChatOeffnen(BetreuerMeldung m) {
        if (Waehlen(m)) {
            _ansicht.ChatZeigen();
            _ansicht.Eingabe?.Select();
        }
    }

    /// <param name="vorschlag">Diese Meldung ist gerade dringend geworden.</param>
    public void Zeigen(IReadOnlyList<BetreuerMeldung> meldungen, BetreuerMeldung? vorschlag = null) {
        _meldungen = meldungen;
        _ansicht.Aufraeumen(meldungen);
        var bisher = meldungen.FirstOrDefault(m => m.Id == _ansicht.MeldungId);
        // Wer gerade schreibt, wird nicht unterbrochen. Die dringende Meldung steht rot oben in der Liste.
        var schreibt = _ansicht.Angefangen && !_ansicht.Schliesst;
        if (schreibt && bisher is null && _gezeigt is { } weg) {
            _ansicht.Zeigen(weg, beendet: true);
        } else if ((schreibt ? bisher : vorschlag ?? bisher ?? (meldungen is [var erste, ..] ? erste : null)) is { } ziel) {
            var gewechselt = ziel.Id != _ansicht.MeldungId;
            if (_ansicht.Zeigen(ziel)) {
                _gezeigt = ziel;
                if (gewechselt && vorschlag is not null) {
                    _ansicht.ChatZeigen();
                }
            }
        } else {
            _gezeigt = null;
        }
        // Visible zu lesen, wäre falsch: Solange das Fenster ausgeblendet ist, meldet es überall Nein.
        (_ansicht.Visible, _leer.Visible) = (_gezeigt is not null, _gezeigt is null);
        _liste.Zeigen(meldungen, _gezeigt is null ? null : _ansicht.MeldungId);

        var (neue, antworten) = (meldungen.Count(m => m.Status == MeldungsStatus.Angekommen), meldungen.Count(m => m.AntwortUm is not null));
        _offen.Text = meldungen.Count == 0 ? "Nichts offen" : $"{meldungen.Count} offen";
        _davon.Text = string.Join(", ", new[] { neue == 0 ? null : $"{neue} neu", antworten == 0 ? null : antworten == 1 ? "1 Antwort" : $"{antworten} Antworten" }.OfType<string>());
        if (_navMeldungen is not null) {
            _navMeldungen.Count = meldungen.Count(Meldungsliste.Wartet);
        }
    }

    private bool Waehlen(BetreuerMeldung m) {
        var geklappt = _ansicht.Zeigen(m);
        if (geklappt) {
            _gezeigt = m;
            (_ansicht.Visible, _leer.Visible) = (true, false);
        }
        _liste.Markieren(_ansicht.MeldungId);
        return geklappt;
    }

    public void VerbindungZeigen(string text, bool gestoert) {
        _verbindung.Text = text;
        _verbindung.ForeColor = gestoert ? AppTheme.Error : AppTheme.SubtleText;
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (e.CloseReason == CloseReason.UserClosing) {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }
}

internal sealed class Arbeitsseite() : Seite(Breite, Hoehe) {
    public const int Breite = 960, Hoehe = 720;
}
