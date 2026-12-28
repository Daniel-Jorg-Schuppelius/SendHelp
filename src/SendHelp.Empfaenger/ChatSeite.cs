using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Das Gespräch mit dem Kunden zu einer Meldung. Angefangenes bleibt je Meldung stehen, bis es gesendet ist.</summary>
internal sealed class ChatSeite : Seite {
    private readonly Label _kunde, _worum, _fehler, _titel, _leer, _dringend;
    private readonly Gespraechsverlauf _verlauf;
    private readonly ThemedTextBox _eingabe;
    private readonly ThemedButton _senden, _gelesen, _zurueck;
    private readonly Antwortfeld _feld;
    private readonly Control[] _teile;
    private readonly Dictionary<Guid, Entwurf> _entwuerfe = [];
    private BetreuerMeldung? _meldung;
    private bool _beendet;

    /// <summary>Zurück zu den Meldungen.</summary>
    public event Action? Zurueck;

    public Guid? MeldungId => _meldung?.Id;
    public bool Angefangen => _feld.Angefangen;
    public override Control? Eingabe => _meldung is null || _beendet ? _zurueck : _eingabe;

    /// <summary>Selbst notierte Meldungen sieht der Kunde nicht, und ein älterer Server kennt den Chat nicht.</summary>
    public static bool Moeglich(BetreuerMeldung m) => m.Gespraech is not null;

    /// <param name="schreiben">Liefert den Grund, wenn es nicht geklappt hat.</param>
    /// <param name="gelesen">Hakt die Antwort des Kunden ab. Liefert den Grund, wenn es nicht geklappt hat.</param>
    public ChatSeite(Func<BetreuerMeldung, NeueNachricht, Task<string?>> schreiben, Func<BetreuerMeldung, Task<string?>> gelesen)
        : base(Listenseite.Breite, Listenseite.Hoehe) {
        (_, _kunde, _worum) = Rahmen.Seitenkopf(this, "Chat", "", "");
        _dringend = Ui.Label(this, "", 21, 106, Width - 42);
        (_dringend.Tag, _dringend.ForeColor, _dringend.Font, _dringend.Anchor) = ("nostyle", AppTheme.Error, Ui.HeaderFont, Ui.AnchorTop);
        _dringend.Height = 20;

        var bereich = Rahmen.Bereich(this, "Verlauf", 134, 404, Ui.AnchorAll);
        _verlauf = new Gespraechsverlauf { Location = new Point(20, 40), Size = new Size(bereich.Width - 37, 356), Anchor = Ui.AnchorAll };
        bereich.Controls.Add(_verlauf);
        _titel = Ui.Label(this, "Deine Nachricht", 21, 546);
        (_titel.Font, _titel.Anchor) = (Ui.HeaderFont, AnchorStyles.Bottom | AnchorStyles.Left);
        _eingabe = Ui.MultiLine(this, 24, 570, Width - 43, 72);
        _eingabe.Anchor = Ui.AnchorBottom;
        _eingabe.PlaceholderText = "Enter sendet, Umschalt+Enter beginnt eine neue Zeile";
        _fehler = Ui.Label(this, "", 21, 656, 360);
        (_fehler.Height, _fehler.Anchor) = (36, Ui.AnchorBottom);

        _senden = Ui.Button(null, "Senden", 110, ButtonKind.Primary);
        _gelesen = Ui.Button(null, "Antwort gelesen", 140);
        _zurueck = Ui.Button(null, "Zu den Meldungen", 150);
        Rahmen.Knopfzeile(this, Width - 19, 656, _gelesen, _senden, _zurueck);
        _senden.Click += async (_, _) => await SendenAsync();
        _zurueck.Click += (_, _) => Zurueck?.Invoke();
        _gelesen.Click += async (_, _) => {
            if (_meldung is { } m) {
                _gelesen.Enabled = false;
                var fehler = await gelesen(m);
                if (!IsDisposed) {
                    _gelesen.Enabled = true;
                    Melden(fehler);
                }
            }
        };
        _feld = new Antwortfeld(_eingabe, _senden, _fehler, (_, n) => schreiben(_meldung!, n), "Deine Nachricht");
        _eingabe.KeyDown += async (_, e) => {
            if (e is { KeyCode: Keys.Enter, Modifiers: Keys.None }) {
                e.SuppressKeyPress = true; // Sonst stünde die neue Zeile schon im nächsten Text.
                await SendenAsync();
            }
        };
        _leer = Ui.Label(this, "Wähl bei den Meldungen eine aus und klick auf „Chat“.", 21, 80, subtle: true);
        _teile = [bereich, _titel, _eingabe, _senden, _worum];
        Zeigen(null);
    }

    /// <summary>Wechselt zu einer Meldung.</summary>
    public void Oeffnen(BetreuerMeldung m) {
        if (_feld.Sendet && m.Id != _meldung?.Id) {
            return; // Das Ergebnis gehört noch zu dem Text, der gerade im Feld steht.
        }
        if (m.Id != _meldung?.Id) {
            EntwurfMerken();
            _feld.Entwurf = _entwuerfe.GetValueOrDefault(m.Id) ?? new Entwurf("", null);
        }
        Zeigen(m);
    }

    /// <summary>Übernimmt den neuen Stand. Fehlt die Meldung darin, ist sie erledigt oder gelöscht.</summary>
    public void Aktualisieren(IReadOnlyList<BetreuerMeldung> offene) {
        foreach (var weg in _entwuerfe.Keys.Except(offene.Select(m => m.Id)).ToList()) {
            _entwuerfe.Remove(weg);
        }
        if (_meldung is { } alt) {
            var jetzt = offene.FirstOrDefault(m => m.Id == alt.Id);
            Zeigen(jetzt ?? alt, beendet: jetzt is null);
        }
        _dringend.Text = offene.FirstOrDefault(m => m.Id != _meldung?.Id && m is { Status: MeldungsStatus.Angekommen, Dringlichkeit: Dringlichkeit.Arbeitsunfaehig }) is { } dringend
            ? $"{dringend.Kunde} kann nicht arbeiten und wartet bei den Meldungen." : "";
    }

    public void AnsEnde() => _verlauf.AnsEnde();

    private void EntwurfMerken() {
        if (_meldung is { } alt) {
            _entwuerfe.Remove(alt.Id);
            if (_feld.Angefangen && !_beendet) {
                _entwuerfe[alt.Id] = _feld.Entwurf;
            }
        }
    }

    private async Task SendenAsync() {
        if (_meldung is { } m && !_beendet) {
            await _feld.SendenAsync(m.Id);
        }
    }

    private void Melden(string? fehler) => (_fehler.ForeColor, _fehler.Text) = (AppTheme.Error, fehler ?? "");

    private void Zeigen(BetreuerMeldung? m, bool beendet = false) {
        (_meldung, _beendet) = (m, beendet);
        _leer.Visible = m is null;
        foreach (var teil in _teile) {
            teil.Visible = m is not null;
        }
        _kunde.Text = m?.Kunde ?? "Kein Chat offen";
        _gelesen.Visible = m?.AntwortUm is not null && !beendet;
        if (m is null) {
            return;
        }
        _worum.Text = beendet ? "Die Meldung ist erledigt, hier kann niemand mehr schreiben." : $"{ListenFenster.Dringlichkeitstext(m.Dringlichkeit)}: {m.Text.ReplaceLineEndings(" ")}";
        _titel.Visible = _eingabe.Visible = _senden.Visible = !beendet;
        if (beendet) {
            _fehler.Text = "";
        }
        _verlauf.Zeigen(m);
    }
}

/// <summary>Links der Kunde, eingerückt der Betreuer.</summary>
internal sealed class Gespraechsverlauf : Lesefeld {
    private BetreuerMeldung? _gezeigt;

    public Gespraechsverlauf() => AccessibleName = "Verlauf des Gesprächs";

    public void Zeigen(BetreuerMeldung m) {
        _gezeigt = m;
        // Wer gerade etwas markiert, behält es, solange sich nichts ändert.
        if (Aendern(string.Join('\n', Zeilen(m)))) {
            AnsEnde();
        }
    }

    protected override void Schreiben() {
        var ein = ClientSize.Width * 2 / 5;
        foreach (var (selbst, kopf, text) in _gezeigt is { } m ? Zeilen(m) : []) {
            var (links, rechts) = selbst ? (ein, Dpi.S(8)) : (0, ein);
            Absatz(kopf, Ui.BaseFont, selbst ? AppTheme.Link : AppTheme.SubtleText, links, rechts);
            Absatz(text.ReplaceLineEndings("\n") + "\n", Schrift, AppTheme.Text, links, rechts);
        }
    }

    protected override void NachUmbruch() => AnsEnde();

    internal static List<(bool Selbst, string Kopf, string Text)> Zeilen(BetreuerMeldung m) => [
        (false, $"{m.Kunde}, {ListenFenster.Zeit(m.EingegangenUm)}, Meldung", m.Text),
        .. (m.Gespraech ?? []).Select(z => (!z.Nachricht.VomKunden,
            (z.Nachricht.VomKunden ? m.Kunde : "Du") + $", {ListenFenster.Zeit(z.Nachricht.Um)}" + (z.Nachricht.VomKunden, z.AngekommenUm) switch {
                (true, null) => ", neu",
                (true, _) => "",
                (false, null) => ", noch nicht beim Kunden",
                _ => ", beim Kunden angekommen",
            }, z.Nachricht.Text)),
    ];
}
