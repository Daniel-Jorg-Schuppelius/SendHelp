using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Das Gespräch zur gewählten Meldung. Angefangenes bleibt je Meldung stehen, bis es gesendet ist.</summary>
internal sealed class ChatAnsicht : ScrollHostPanel {
    private readonly Sprechblasen _verlauf;
    private readonly ThemedTextBox _eingabe;
    private readonly ThemedButton _senden;
    private readonly Label _fehler, _hinweis;
    private readonly Antwortfeld _feld;
    private readonly Dictionary<Guid, Entwurf> _entwuerfe = [];
    private BetreuerMeldung? _meldung;
    private bool _beendet;

    /// <summary>Im Feld steht jetzt etwas, oder es ist wieder leer.</summary>
    public event Action? Geaendert;

    public bool Angefangen => _feld.Angefangen;
    /// <summary>Auch zu einer Meldung, die gerade nicht zu sehen ist.</summary>
    public bool Entwuerfe => Angefangen || _entwuerfe.Count > 0;
    public Control? Eingabe => Schreibbar ? _eingabe : null;
    private bool Schreibbar => _meldung is not null && !_beendet && Moeglich(_meldung);

    /// <summary>Selbst notierte Meldungen sieht der Kunde nicht, und ein älterer Server kennt den Chat nicht.</summary>
    public static bool Moeglich(BetreuerMeldung m) => m.Gespraech is not null;

    /// <param name="schreiben">Liefert den Grund, wenn es nicht geklappt hat.</param>
    public ChatAnsicht(Size groesse, Func<BetreuerMeldung, NeueNachricht, Task<string?>> schreiben) {
        Size = groesse;
        _verlauf = new Sprechblasen { Location = Point.Empty, Size = new Size(Width, Height - 98), Anchor = Ui.AnchorAll };
        Controls.Add(_verlauf);
        _fehler = Ui.Label(this, "", -3, Height - 90, Width);
        _hinweis = Ui.Label(this, "", -3, Height - 66, Width, subtle: true);
        _fehler.Anchor = _hinweis.Anchor = Ui.AnchorBottom;
        _eingabe = Ui.MultiLine(this, 0, Height - 68, Width - 110, 68);
        _eingabe.Anchor = Ui.AnchorBottom;
        _eingabe.PlaceholderText = "Nachricht an den Kunden, Umschalt+Enter für eine neue Zeile";
        _senden = Ui.Button(this, "Senden", 100, ButtonKind.Primary);
        (_senden.Location, _senden.Anchor) = (new Point(Width - 100, Height - 32), AnchorStyles.Bottom | AnchorStyles.Right);
        _senden.Click += async (_, _) => await SendenAsync();
        _feld = new Antwortfeld(_eingabe, _senden, _fehler, (_, n) => schreiben(_meldung!, n), "Nachricht an den Kunden");
        _eingabe.TextChanged += (_, _) => Geaendert?.Invoke();
        _eingabe.KeyDown += async (_, e) => {
            if (e is { KeyCode: Keys.Enter, Modifiers: Keys.None }) {
                e.SuppressKeyPress = true; // Sonst stünde die neue Zeile schon im nächsten Text.
                await SendenAsync();
            }
        };
    }

    /// <summary>Wechselt zu einer Meldung oder übernimmt ihren neuen Stand.</summary>
    /// <param name="beendet">Sie ist erledigt oder gelöscht, hier steht aber noch ein angefangener Text.</param>
    /// <returns>Falsch, solange gerade gesendet wird: Das Ergebnis gehört noch zu dem Text im Feld.</returns>
    public bool Zeigen(BetreuerMeldung m, bool beendet = false) {
        if (m.Id != _meldung?.Id) {
            if (_feld.Sendet) {
                return false;
            }
            if (_meldung is { } alt) {
                _entwuerfe.Remove(alt.Id);
                if (_feld.Angefangen && !_beendet) {
                    _entwuerfe[alt.Id] = _feld.Entwurf;
                }
            }
            _feld.Entwurf = _entwuerfe.GetValueOrDefault(m.Id) ?? new Entwurf("", null);
        }
        (_meldung, _beendet) = (m, beendet);
        _senden.Visible = Schreibbar;
        var feld = Schreibbar || beendet; // Den angefangenen Text soll man noch herauskopieren können.
        (_eingabe.Visible, _hinweis.Visible) = (feld, !feld);
        _eingabe.ReadOnly = beendet || _feld.Sendet;
        _hinweis.Text = Moeglich(m) ? "" : "Selbst notiert. Der Kunde sieht diese Meldung nicht.";
        if (beendet) {
            (_fehler.ForeColor, _fehler.Text) = (AppTheme.Warning, "Die Meldung ist inzwischen erledigt. Dein Text wurde nicht gesendet.");
        }
        _verlauf.Zeigen(Blasen(m));
        return true;
    }

    /// <summary>Vergisst Entwürfe zu Meldungen, die es nicht mehr gibt.</summary>
    public void Aufraeumen(IEnumerable<BetreuerMeldung> offene) {
        foreach (var weg in _entwuerfe.Keys.Except(offene.Select(m => m.Id)).ToList()) {
            _entwuerfe.Remove(weg);
        }
    }

    public void AnsEnde() => _verlauf.AnsEnde();

    private async Task SendenAsync() {
        if (Schreibbar) {
            await _feld.SendenAsync(_meldung!.Id);
        }
    }

    internal static IReadOnlyList<Blase> Blasen(BetreuerMeldung m) => [
        new(false, $"{m.Kunde}, {Meldungstext.Zeit(m.EingegangenUm)}, Meldung", m.Text),
        .. (m.Gespraech ?? []).Select(z => new Blase(!z.Nachricht.VomKunden,
            (z.Nachricht.VomKunden ? m.Kunde : "Du") + $", {Meldungstext.Zeit(z.Nachricht.Um)}" + (z.Nachricht.VomKunden, z.AngekommenUm) switch {
                (true, null) => ", neu",
                (true, _) => "",
                (false, null) => ", noch nicht beim Kunden",
                _ => ", angekommen",
            }, z.Nachricht.Text, z.Nachricht.VomKunden && z.AngekommenUm is null)),
    ];
}
