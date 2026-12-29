using System.ComponentModel;
using System.Diagnostics;
using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Alles zu einer Meldung an einem Ort: Kontakt, Chat oder Computer, und unten der Abschluss.</summary>
internal sealed class MeldungAnsicht : ScrollHostPanel {
    private static readonly int[] RueckrufMinuten = [10, 30, 60, 120];
    private readonly Func<BetreuerMeldung, StatusAenderung, Task<string?>> _antworten;
    private readonly string _server;
    private readonly Label _kunde, _angaben, _ergebnis;
    private readonly StatCard _nummer;
    private readonly ThemedButton _telefon, _mail, _fern, _gesehen, _rueckruf, _erledigt;
    private readonly ThemedComboBox _minuten;
    private readonly Reiter _zumChat, _zumComputer;
    private readonly ChatAnsicht _chat;
    private readonly ComputerAnsicht _computer;
    private readonly ContextMenuStrip _zugaenge = new() { Renderer = new ThemedMenuRenderer() };
    private BetreuerMeldung? _meldung;
    private bool _sendet, _beendet;

    /// <summary>Der Betreuer schließt gerade ab und hat dem Verwerfen seines Textes schon zugestimmt.</summary>
    public bool Schliesst { get; private set; }

    public Guid? MeldungId => _meldung?.Id;
    public bool Angefangen => _chat.Angefangen;
    public bool Entwuerfe => _chat.Entwuerfe;
    public bool ImChat => _zumChat.Gewaehlt && _meldung is not null;
    public Control? Eingabe => _zumChat.Gewaehlt ? _chat.Eingabe : null;

    /// <param name="antworten">Setzt den Stand und liefert bei einem Fehler dessen Text.</param>
    /// <param name="schreiben">Schickt eine Nachricht und liefert bei einem Fehler dessen Text.</param>
    public MeldungAnsicht(Size groesse, string server, Betreuerdienst dienst, Func<BetreuerMeldung, StatusAenderung, Task<string?>> antworten,
        Func<BetreuerMeldung, NeueNachricht, Task<string?>> schreiben) {
        (Size, _server, _antworten) = (groesse, server, antworten);
        _kunde = Ui.Label(this, "", -4, 14, Width - 120);
        (_kunde.Font, _kunde.Height, _kunde.Anchor) = (Ui.SeitenFont, 34, Ui.AnchorTop);
        _angaben = Ui.Label(this, "", -3, 48, Width - 120, subtle: true);
        (_angaben.Font, _angaben.Height, _angaben.Anchor) = (Ui.SubtitleFont, 22, Ui.AnchorTop);
        _nummer = new StatCard { Caption = "Abgleichnummer", Location = new Point(Width - 104, 21), Size = new Size(104, 46), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        Controls.Add(_nummer);

        _telefon = Kontakt(IconKind.Copy, "Kopiert die Rückrufnummer", () => Zwischenablage.Kopieren(_meldung?.Rueckruf ?? ""));
        _mail = Kontakt(IconKind.Mail, "Öffnet eine E-Mail an den Kunden", MailSchreiben);
        _fern = Kontakt(IconKind.Play, "Startet die Fernwartung", FernwartungStarten);
        Rahmen.Knopfreihe(this, new Rectangle(0, Rahmen.Kopfhoehe, Width, 32), _telefon, _mail, _fern);

        _zumChat = Umschalter("Chat", 0);
        _zumComputer = Umschalter("Computer", _zumChat.Right + 24);
        var web = new LinkLabel { Text = "Im Browser öffnen", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        Controls.Add(web);
        web.Location = new Point(Width - web.PreferredWidth + 3, 137);
        web.LinkClicked += (_, _) => Aufruf.Oeffnen($"{_server}/meldung/{_meldung?.Id}");
        Strich(161);

        var platz = new Rectangle(0, 176, Width, Height - 176 - 76);
        _chat = new ChatAnsicht(platz.Size, schreiben) { Location = platz.Location, Anchor = Ui.AnchorAll };
        _computer = new ComputerAnsicht(platz.Size, dienst) { Location = platz.Location, Anchor = Ui.AnchorAll, Visible = false };
        Controls.AddRange([_chat, _computer]);
        _chat.Geaendert += KnoepfeSetzen;

        Strich(Height - 64).Anchor = Ui.AnchorBottom;
        _rueckruf = Knopf("Rückruf in", 90, () => new StatusAenderung(MeldungsStatus.Rueckruf, DateTimeOffset.UtcNow.AddMinutes(RueckrufMinuten[_minuten!.SelectedIndex]), null));
        _rueckruf.Location = new Point(0, Height - 52);
        _minuten = Ui.Combo(this, 96, Height - 52, 104, [.. RueckrufMinuten.Select(m => m < 60 ? $"{m} Minuten" : m == 60 ? "1 Stunde" : $"{m / 60} Stunden")]);
        _minuten.AccessibleName = "Rückruf in";
        _rueckruf.Anchor = _minuten.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        // "Gesehen" verschwindet nach dem Klick. Links stünde danach ein anderer Knopf unter der Maus.
        _gesehen = Knopf("Gesehen", 124, () => new StatusAenderung(MeldungsStatus.Gesehen, null, null));
        _erledigt = Knopf("Erledigt", 100, () => new StatusAenderung(MeldungsStatus.Erledigt, null, null));
        (_gesehen.Location, _erledigt.Location) = (new Point(Width - 234, Height - 52), new Point(Width - 100, Height - 52));
        _gesehen.Anchor = _erledigt.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _ergebnis = Ui.Label(this, "", -3, Height - 18, Width);
        _ergebnis.Anchor = Ui.AnchorBottom;
        Umschalten(_zumChat);
    }

    /// <summary>Zeigt eine Meldung oder ihren neuen Stand.</summary>
    /// <returns>Falsch, solange noch eine Nachricht zur vorigen unterwegs ist.</returns>
    public bool Zeigen(BetreuerMeldung m, bool beendet = false) {
        if (!_chat.Zeigen(m, beendet)) {
            return false;
        }
        var andere = m.Id != _meldung?.Id;
        if (andere) {
            _ergebnis.Text = "";
        }
        (_meldung, _beendet) = (m, beendet);
        _kunde.Text = m.Kunde;
        _angaben.Text = beendet ? "Erledigt" : Meldungstext.Angaben(m);
        _nummer.Value = m.Abgleichnummer;
        (_telefon.Text, _telefon.Enabled) = (m.Rueckruf ?? "Keine Nummer", m.Rueckruf is not null);
        (_mail.Text, _mail.Enabled) = (m.Mail ?? "Keine E-Mail", Mailadresse.Gueltig(m.Mail));
        var zugaenge = m.Zugaenge();
        _fern.Enabled = zugaenge.Count > 0;
        _fern.Text = zugaenge switch { [] => "Keine Fernwartung", [var eins] => $"{eins.Programm()} {eins.LesbareId()}", var viele => $"Fernwartung, {viele.Count} Zugänge" };
        _zumComputer.Text = m.HatScreenshot ? "Computer und Foto" : "Computer";
        _zumComputer.Anpassen();
        KnoepfeSetzen();
        if (andere && _zumComputer.Gewaehlt) {
            _ = _computer.ZeigenAsync(m);
        }
        return true;
    }

    public void ChatZeigen() {
        Umschalten(_zumChat);
        _chat.AnsEnde();
    }

    public void Aufraeumen(IEnumerable<BetreuerMeldung> offene) => _chat.Aufraeumen(offene);

    private void Umschalten(Reiter ziel) {
        (_zumChat.Gewaehlt, _zumComputer.Gewaehlt) = (ziel == _zumChat, ziel == _zumComputer);
        (_chat.Visible, _computer.Visible) = (_zumChat.Gewaehlt, _zumComputer.Gewaehlt);
        if (_zumComputer.Gewaehlt && _meldung is { } m) {
            _ = _computer.ZeigenAsync(m);
        }
    }

    private Reiter Umschalter(string text, int x) {
        var reiter = new Reiter { Text = text, Location = new Point(x, 128), Height = 34 };
        reiter.Anpassen();
        reiter.Click += (_, _) => {
            Umschalten(reiter);
            Eingabe?.Select();
        };
        Controls.Add(reiter);
        return reiter;
    }

    private Panel Strich(int y) {
        var strich = new Panel { Location = new Point(0, y), Size = new Size(Width, 1), Tag = "separator", Anchor = Ui.AnchorTop };
        Controls.Add(strich);
        return strich;
    }

    private static ThemedButton Kontakt(IconKind symbol, string beschreibung, Action klick) {
        // Ohne Tastenkürzel: Die Texte liefert der PC des Kunden.
        var knopf = Ui.Button(null, "", 190, icon: symbol);
        (knopf.UseMnemonic, knopf.AccessibleDescription) = (false, beschreibung);
        knopf.Click += (_, _) => klick();
        return knopf;
    }

    private ThemedButton Knopf(string text, int breite, Func<StatusAenderung> aenderung) {
        var knopf = Ui.Button(this, text, breite);
        knopf.Click += async (_, _) => await SendenAsync(aenderung());
        return knopf;
    }

    private async Task SendenAsync(StatusAenderung aenderung) {
        if (_meldung is not { } meldung || _sendet || _beendet) {
            return;
        }
        if (aenderung.Status == MeldungsStatus.Erledigt && _chat.Angefangen && AppDialog.Show(FindForm(),
                "Deine Nachricht ist noch nicht gesendet. Trotzdem abschließen?", "SendHelp", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) {
            return;
        }
        (_sendet, _ergebnis.Text, Schliesst) = (true, "", aenderung.Status == MeldungsStatus.Erledigt);
        KnoepfeSetzen();
        var fehler = await _antworten(meldung, aenderung);
        (_sendet, Schliesst) = (false, false);
        if (IsDisposed) {
            return;
        }
        if (fehler is not null && _meldung?.Id == meldung.Id) {
            Melden($"Nicht gespeichert: {fehler}");
        }
        KnoepfeSetzen();
    }

    // Blau ist immer nur ein Knopf: erst die eigene Nachricht, sonst "Gesehen".
    private void KnoepfeSetzen() {
        _rueckruf.Enabled = _minuten.Enabled = _erledigt.Enabled = !_sendet && !_beendet;
        _gesehen.Visible = !_beendet && _meldung is { Status: MeldungsStatus.Angekommen } or { Status: MeldungsStatus.Gesehen, BestaetigtPer: Weg.Telefon } or { AntwortUm: not null };
        _gesehen.Enabled = !_sendet;
        _gesehen.Text = _meldung?.AntwortUm is null ? "Gesehen" : "Antwort gelesen";
        _gesehen.Kind = _chat.Angefangen && _zumChat.Gewaehlt ? ButtonKind.Secondary : ButtonKind.Primary;
    }

    private void FernwartungStarten() {
        if (_meldung?.Zugaenge() is not { Count: > 0 } ziele) {
            return;
        }
        if (ziele is [var eins]) {
            Verbinden(eins);
            return;
        }
        _zugaenge.Items.Clear();
        _zugaenge.ForeColor = AppTheme.Text;
        foreach (var ziel in ziele) {
            // Ein einzelnes & würde sonst zum Tastenkürzel.
            var text = $"{ziel.LesbareId()}  {ziel.Name}{(ziel.Hinweis is null ? "" : $", {ziel.Hinweis}")}".Replace("&", "&&", StringComparison.Ordinal);
            _zugaenge.Items.Add(text, null, (_, _) => Verbinden(ziel));
        }
        _zugaenge.Show(_fern, new Point(0, _fern.Height));
    }

    private void Verbinden(Fernziel ziel) {
        // Adresse() lässt nur Ziffern durch. Der Text stammt vom PC des Kunden und wird hier zum Programmaufruf.
        if (ziel.Adresse() is not { } adresse || !Aufruf.Oeffnen(adresse)) {
            Zwischenablage.Kopieren(ziel.Id);
            Melden($"{ziel.Programm()} ließ sich nicht starten. Die ID liegt in der Zwischenablage.");
        } else if (ziel.Hinweis is { } hinweis) {
            Melden($"{ziel.Programm()} beim Kunden: {hinweis}");
        }
    }

    private void MailSchreiben() {
        // Link() prüft und maskiert die Adresse, sie stammt vom Kunden.
        if (_meldung is { Mail: { } mail } m && (Mailadresse.Link(mail, m.Abgleichnummer) is not { } link || !Aufruf.Oeffnen(link))) {
            Zwischenablage.Kopieren(mail);
            Melden("Das Mailprogramm ließ sich nicht öffnen. Die Adresse liegt in der Zwischenablage.");
        }
    }

    private void Melden(string text) => (_ergebnis.ForeColor, _ergebnis.Text) = (AppTheme.Error, text);

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _zugaenge.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class Aufruf {
    public static bool Oeffnen(string adresse) {
        try {
            using var _ = Process.Start(new ProcessStartInfo(adresse) { UseShellExecute = true });
            return true;
        } catch (Win32Exception) {
            return false;
        }
    }
}
