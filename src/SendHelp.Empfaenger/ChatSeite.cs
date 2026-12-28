using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Links alle Gespräche, rechts das zu einer Meldung. Angefangenes bleibt je Meldung stehen, bis es gesendet ist.</summary>
internal sealed class ChatSeite : Seite {
    private const int Links = 24, Listenbreite = 264, Rechts = Links + Listenbreite + 20;
    private readonly Label _oben, _kunde, _worum, _fehler, _titel, _dringend;
    private readonly Gespraechsliste _liste;
    private readonly Gespraechsverlauf _verlauf;
    private readonly ThemedTextBox _eingabe;
    private readonly ThemedButton _senden, _gelesen, _zurMeldung;
    private readonly Antwortfeld _feld;
    private readonly Dictionary<Guid, Entwurf> _entwuerfe = [];
    private BetreuerMeldung? _meldung;
    private bool _beendet;

    /// <summary>Zeigt diese Meldung bei den Meldungen, etwa um sie abzuschließen.</summary>
    public event Action<BetreuerMeldung>? MeldungGewuenscht;

    public Guid? MeldungId => _meldung?.Id;
    public bool Angefangen => _feld.Angefangen;
    public override Control? Eingabe => _meldung is null || _beendet ? _liste : _eingabe;

    /// <summary>Selbst notierte Meldungen sieht der Kunde nicht, und ein älterer Server kennt den Chat nicht.</summary>
    public static bool Moeglich(BetreuerMeldung m) => m.Gespraech is not null;

    /// <summary>Wo eine Antwort wartet zuerst, danach das zuletzt Geschriebene.</summary>
    internal static List<BetreuerMeldung> Gespraeche(IEnumerable<BetreuerMeldung> offene) =>
        [.. offene.Where(Moeglich).OrderBy(m => m.AntwortUm is null).ThenByDescending(Zuletzt)];

    internal static DateTime Zuletzt(BetreuerMeldung m) => m.Gespraech is [.., var letzte] ? letzte.Nachricht.Um : m.EingegangenUm;

    /// <param name="schreiben">Liefert den Grund, wenn es nicht geklappt hat.</param>
    /// <param name="gelesen">Hakt die Antwort des Kunden ab. Liefert den Grund, wenn es nicht geklappt hat.</param>
    public ChatSeite(Func<BetreuerMeldung, NeueNachricht, Task<string?>> schreiben, Func<BetreuerMeldung, Task<string?>> gelesen)
        : base(Listenseite.Breite, Listenseite.Hoehe) {
        (_oben, _kunde, _worum) = Rahmen.Seitenkopf(this, "Chat", "", "");
        _dringend = Ui.Label(this, "", 21, 106, Width - 42);
        (_dringend.Tag, _dringend.ForeColor, _dringend.Font, _dringend.Anchor) = ("nostyle", AppTheme.Error, Ui.HeaderFont, Ui.AnchorTop);
        _dringend.Height = 20;

        var auswahl = new CardPanel { Title = "Gespräche", Location = new Point(4, 134), Size = new Size(Links + Listenbreite - 4, 554), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
        Controls.Add(auswahl);
        _liste = new Gespraechsliste { Location = new Point(Links - 4, 40), Size = new Size(Listenbreite - 16, 514), Anchor = Ui.AnchorAll };
        _liste.Gewaehlt += Oeffnen;
        _liste.MouseClick += (_, _) => Eingabe?.Select();
        auswahl.Controls.Add(_liste);

        var bereich = new CardPanel { Title = "Verlauf", Location = new Point(Rechts - 20, 134), Size = new Size(Width - Rechts + 21, 404), Anchor = Ui.AnchorAll };
        Controls.Add(bereich);
        _verlauf = new Gespraechsverlauf { Location = new Point(20, 40), Size = new Size(bereich.Width - 37, 356), Anchor = Ui.AnchorAll };
        bereich.Controls.Add(_verlauf);
        _titel = Ui.Label(this, "Deine Nachricht", Rechts - 3, 546);
        (_titel.Font, _titel.Anchor) = (Ui.HeaderFont, AnchorStyles.Bottom | AnchorStyles.Left);
        // Neben der Überschrift, denn unten ist bei kleinem Fenster kein Platz.
        _fehler = Ui.Label(this, "", Rechts + 127, 547, Width - Rechts - 146);
        (_fehler.TextAlign, _fehler.Anchor) = (ContentAlignment.TopRight, Ui.AnchorBottom);
        _eingabe = Ui.MultiLine(this, Rechts, 570, Width - Rechts - 19, 72);
        _eingabe.Anchor = Ui.AnchorBottom;
        _eingabe.PlaceholderText = "Enter sendet, Umschalt+Enter beginnt eine neue Zeile";

        _senden = Ui.Button(null, "Senden", 110, ButtonKind.Primary);
        _gelesen = Ui.Button(null, "Antwort gelesen", 140);
        _zurMeldung = Ui.Button(null, "Zur Meldung", 110);
        Rahmen.Knopfzeile(this, Width - 19, 656, _gelesen, _senden, _zurMeldung);
        _senden.Click += async (_, _) => await SendenAsync();
        _zurMeldung.Click += (_, _) => {
            if (_meldung is { } m) {
                MeldungGewuenscht?.Invoke(m);
            }
        };
        _gelesen.Click += async (_, _) => {
            if (_meldung is { } m) {
                _gelesen.Enabled = false;
                var fehler = await gelesen(m);
                if (!IsDisposed) {
                    _gelesen.Enabled = true;
                    (_fehler.ForeColor, _fehler.Text) = (AppTheme.Error, fehler ?? "");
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
        Zeigen(null);
    }

    /// <summary>Wechselt zu einer Meldung.</summary>
    public void Oeffnen(BetreuerMeldung m) {
        if (m.Id != _meldung?.Id) {
            if (_feld.Sendet) {
                _liste.Markieren(_meldung?.Id);
                return; // Das Ergebnis gehört noch zu dem Text, der gerade im Feld steht.
            }
            EntwurfMerken();
            _feld.Entwurf = _entwuerfe.GetValueOrDefault(m.Id) ?? new Entwurf("", null);
        }
        Zeigen(m);
        _liste.Markieren(m.Id);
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
        _liste.Zeigen(Gespraeche(offene), _meldung?.Id);
        _dringend.Text = offene.FirstOrDefault(m => m.Id != _meldung?.Id && m is { Status: MeldungsStatus.Angekommen, Dringlichkeit: Dringlichkeit.Arbeitsunfaehig }) is { } dringend
            ? $"{dringend.Kunde} kann nicht arbeiten und wartet bei den Meldungen." : "";
    }

    public void AnsEnde() => _verlauf.AnsEnde();

    /// <summary>Über dem Namen des Kunden: welche Meldung das ist.</summary>
    internal static string Kopfzeile(BetreuerMeldung m) =>
        $"Chat zur Meldung {m.Abgleichnummer}{(m.Rechner is null ? "" : $", {m.Rechner}")}, eingegangen {ListenFenster.Zeit(m.EingegangenUm)}";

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

    private void Zeigen(BetreuerMeldung? m, bool beendet = false) {
        (_meldung, _beendet) = (m, beendet);
        var schreibbar = m is not null && !beendet;
        _titel.Visible = _eingabe.Visible = _senden.Visible = _zurMeldung.Visible = schreibbar;
        _gelesen.Visible = schreibbar && m!.AntwortUm is not null;
        if (!schreibbar) {
            _fehler.Text = "";
        }
        _oben.Text = m is null ? "Chat" : Kopfzeile(m);
        _kunde.Text = m?.Kunde ?? "Kein Gespräch gewählt";
        _worum.Text = m is null ? "Links stehen alle offenen Meldungen, zu denen du schreiben kannst."
            : beendet ? "Die Meldung ist erledigt, hier kann niemand mehr schreiben."
            : $"{ListenFenster.Dringlichkeitstext(m.Dringlichkeit)}: {m.Text.ReplaceLineEndings(" ")}";
        if (m is not null) {
            _verlauf.Zeigen(m);
        }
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
