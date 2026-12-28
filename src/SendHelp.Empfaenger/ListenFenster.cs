using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Offene Meldungen und die Antwort darauf. Schließen blendet nur aus.</summary>
internal sealed class ListenFenster : FuturisticForm {
    private const int AnyDeskKnoepfe = 3;
    private static readonly int[] RueckrufMinuten = [10, 30, 60, 120];
    private readonly Func<BetreuerMeldung, StatusAenderung, Task<string?>> _antworten;
    private readonly string _server;
    private readonly Listenseite _seite = new() { Visible = true };
    private readonly ChatSeite _chat;
    private readonly ComputerSeite _computer;
    private readonly Seite[] _seiten;
    private readonly Label _offen, _verbindung, _kunde, _angaben, _nummer, _leer, _ergebnis;
    private readonly StatCard _neu, _dringend, _aelteste;
    private readonly ThemedListView _liste;
    private readonly ThemedTextBox _text, _hinweis;
    private readonly ThemedButton _gesehen, _rueckruf, _erledigt, _chatten, _angabenZumPc, _ansehen, _telefon, _mail;
    private readonly ThemedButton[] _anydesk;
    private readonly ThemedComboBox _minuten;
    private readonly List<Control> _einzelheiten;
    private BetreuerMeldung? _gewaehlt;
    private IReadOnlyList<BetreuerMeldung> _meldungen = [];
    private NavItem? _navMeldungen, _navChat, _navComputer;
    private Seite _aktuell;
    private bool _fuellt, _sendet;
    private int _neue, _antwortenOffen;

    /// <param name="antworten">Schickt die Antwort und liefert bei einem Fehler dessen Text.</param>
    /// <param name="schreiben">Schickt eine Nachricht aus dem Chat und liefert bei einem Fehler dessen Text.</param>
    public ListenFenster(string server, Betreuerdienst dienst, Func<BetreuerMeldung, StatusAenderung, Task<string?>> antworten,
        Func<BetreuerMeldung, NeueNachricht, Task<string?>> schreiben) {
        (_server, _antworten) = (server.TrimEnd('/'), antworten);
        Text = "SendHelp";
        CaptionSubtitle = "Meldungen der Kunden";
        ClientSize = new Size(Listenseite.Breite, Listenseite.Hoehe + 44);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Ui.BaseFont;
        Icon = Programmsymbol.Laden();
        EnableSidebar = EnableMaximizeButton = AllowResize = true;
        ResizeMinimum = new Size(960, 680);
        SidebarLogo = Programmsymbol.Logo;
        Controls.Add(_seite);
        _aktuell = _seite;
        _chat = new ChatSeite(schreiben, m => _antworten(m, new StatusAenderung(MeldungsStatus.Gesehen, null, null)));
        _chat.MeldungGewuenscht += m => {
            if (_meldungen.FirstOrDefault(x => x.Id == m.Id) is { } gemeint) {
                Waehlen(gemeint);
                Zeigen(_meldungen); // Markiert sie auch in der Liste.
            }
            SeiteZeigen(_seite);
        };
        Controls.Add(_chat);
        _computer = new ComputerSeite(dienst);
        _computer.Zurueck += () => SeiteZeigen(_seite);
        Controls.Add(_computer);
        _seiten = [_seite, _chat, _computer];
        var web = new LinkLabel { Text = new Uri(server).Host };
        web.LinkClicked += (_, _) => Oeffnen(_server + "/");
        FooterControl = Rahmen.Fusszeile(Listenseite.Breite, new Label { Text = "SendHelp" }, web);
        Controls.Add(FooterControl);

        (_, _offen, _verbindung) = Rahmen.Seitenkopf(_seite, "Meldungen", "Nichts offen", "Verbindet …");
        _verbindung.Tag = "nostyle"; // Rot, solange die Verbindung fehlt.
        _verbindung.ForeColor = AppTheme.SubtleText;
        if (Rahmen.Kennzahlen(_seite, 112, "Neu", "Kann nicht arbeiten", "Älteste offene") is [var neu, var dringend, var aelteste]) {
            (_neu, _dringend, _aelteste) = (neu, dringend, aelteste);
        } else {
            throw new InvalidOperationException();
        }

        var offene = Rahmen.Bereich(_seite, "Offene Meldungen", 174, 196, Ui.AnchorAll);
        _liste = new ThemedListView { Location = new Point(20, 40), Size = new Size(offene.Width - 37, 148), Anchor = Ui.AnchorAll, StatusColumn = 0, FillColumn = 3 };
        _liste.Columns.Add("Dringlichkeit", 150);
        _liste.Columns.Add("Kunde", 140);
        _liste.Columns.Add("Computer", 110);
        _liste.Columns.Add("Meldung", 180);
        _liste.Columns.Add("Eingang", 85);
        _liste.Columns.Add("Status", 145);
        _liste.SelectedIndexChanged += (_, _) => {
            if (!_fuellt && _liste.SelectedItems is [ListViewItem { Name: var id }, ..]) {
                Waehlen(_liste.Items.Cast<ListViewItem>().First(i => i.Name == id).SubItems[0].Tag as BetreuerMeldung);
            }
        };
        offene.Controls.Add(_liste);

        // Der Bereich darunter hängt unten, damit die Liste wächst, wenn das Fenster größer wird.
        var unten = new CardPanel { Title = " ", Location = new Point(4, 378), Size = new Size(_seite.Width - 3, 314), Anchor = Ui.AnchorBottom };
        _seite.Controls.Add(unten);
        _leer = Ui.Label(unten, "Gerade wartet niemand auf dich.", 18, 14, subtle: true);
        _kunde = Ui.Label(unten, "", 15, 10, 388);
        _kunde.Font = Ui.PageTitleFont;
        _kunde.Height = 28;
        _kunde.Anchor = Ui.AnchorTop;
        _text = Ui.MultiLine(unten, 20, 44, _seite.Width - 39, 74);
        _text.Anchor = Ui.AnchorTop;
        _text.ReadOnly = true;
        _text.WordWrap = true;

        _telefon = Ui.Button(unten, "", 254, icon: IconKind.Copy);
        _telefon.Location = new Point(20, 128);
        _telefon.AccessibleDescription = "Kopiert die Rückrufnummer";
        _telefon.Click += (_, _) => Zwischenablage.Kopieren(_gewaehlt?.Rueckruf ?? "");
        var abgleich = Rahmen.Zeilentext(unten, "Abgleichnummer", 552, 128, 102, leise: true);
        _nummer = Rahmen.Zeilentext(unten, "", 656, 128, 60);
        _nummer.Font = Ui.HeaderFont;
        _mail = Ui.Button(unten, "", 254, icon: IconKind.Mail);
        _mail.Location = new Point(284, 128);
        _mail.UseMnemonic = false;
        _mail.AccessibleDescription = "Öffnet eine E-Mail an den Kunden";
        _mail.Click += (_, _) => MailSchreiben();
        _angaben = Ui.Label(unten, "", 411, 10, _seite.Width - 427, subtle: true);
        (_angaben.Height, _angaben.TextAlign, _angaben.Anchor) = (28, ContentAlignment.MiddleRight, AnchorStyles.Top | AnchorStyles.Right);

        _anydesk = [.. Enumerable.Range(0, AnyDeskKnoepfe).Select(i => {
            var knopf = Ui.Button(unten, "", 254, icon: IconKind.Play);
            knopf.Location = new Point(20 + i * 264, 170);
            knopf.UseMnemonic = false; // Den Namen liefert der PC des Kunden.
            knopf.Click += (_, _) => Verbinden((AnyDeskZiel)knopf.Tag!);
            return knopf;
        })];

        var hinweisTitel = Ui.Label(unten, "Hinweis an den Kunden", 17, 211);
        _hinweis = Ui.TextBox(unten, 20, 232, _seite.Width - 39);
        _hinweis.Anchor = Ui.AnchorTop;
        _hinweis.MaxLength = Grenzen.Hinweis;
        _hinweis.PlaceholderText = "freiwillig";

        _gesehen = Knopf(unten, "Gesehen", 20, 100, () => new StatusAenderung(MeldungsStatus.Gesehen, null, Hinweis), ButtonKind.Primary);
        _rueckruf = Knopf(unten, "Rückruf in", 130, 100, () => new StatusAenderung(
            MeldungsStatus.Rueckruf, DateTimeOffset.UtcNow.AddMinutes(RueckrufMinuten[_minuten!.SelectedIndex]), Hinweis));
        _minuten = Ui.Combo(unten, 240, 274, 100, [.. RueckrufMinuten.Select(m => m < 60 ? $"{m} Minuten" : m == 60 ? "1 Stunde" : $"{m / 60} Stunden")]);
        _erledigt = Knopf(unten, "Erledigt", 350, 100, () => new StatusAenderung(MeldungsStatus.Erledigt, null, Hinweis));
        _chatten = Ui.Button(unten, "Chat", 90, icon: IconKind.Chat);
        _chatten.Location = new Point(460, 274);
        _chatten.AccessibleDescription = "Öffnet den Chat mit dem Kunden";
        _chatten.Click += (_, _) => {
            if (_gewaehlt is { } m) {
                ChatOeffnen(m);
            }
        };
        _angabenZumPc = Ui.Button(unten, "Computer", 110, icon: IconKind.Monitor);
        _angabenZumPc.Location = new Point(560, 274);
        _angabenZumPc.AccessibleDescription = "Zeigt technische Angaben und Bildschirmfoto";
        _angabenZumPc.Click += (_, _) => ComputerOeffnen(_gewaehlt);
        _ansehen = Ui.Button(unten, "Browser", 90);
        _ansehen.AccessibleDescription = "Öffnet die Meldung in der Webübersicht";
        _ansehen.Location = new Point(unten.Width - 17 - 90, 274);
        _ansehen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _ansehen.Click += (_, _) => Oeffnen($"{_server}/meldung/{_gewaehlt?.Id}");
        _ergebnis = Ui.Label(_seite, "", 22, 696, _seite.Width - 41);
        _ergebnis.Anchor = Ui.AnchorBottom;

        _einzelheiten = [_kunde, _text, _telefon, _mail, abgleich, _nummer, _angaben, hinweisTitel, _hinweis,
            _gesehen, _rueckruf, _minuten, _erledigt, _chatten, _angabenZumPc, _ansehen];
        Waehlen(null);
    }

    private string? Hinweis => string.IsNullOrWhiteSpace(_hinweis.Text) ? null : _hinweis.Text.Trim();

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);
        _seite.ScrollenAb(new Size(790, 660));
        _chat.ScrollenAb(new Size(740, 540));
        _navMeldungen = AddNavItem(IconKind.Mail, "Meldungen", (_, _) => SeiteZeigen(_seite));
        _navChat = AddNavItem(IconKind.Chat, "Chat", (_, _) => ChatAusNavigation());
        _computer.ScrollenAb(new Size(740, 540));
        // Aus dem Chat heraus ist der Computer gemeint, um den es dort geht.
        _navComputer = AddNavItem(IconKind.Monitor, "Computer", (_, _) =>
            ComputerOeffnen(_aktuell == _chat && _meldungen.FirstOrDefault(m => m.Id == _chat.MeldungId) is { } m ? m : _gewaehlt));
        (_navMeldungen.Count, _navChat.Count) = (_neue, _antwortenOffen);
        Hervorheben();
        AddNavItem(IconKind.Home, "Webübersicht", (_, _) => Oeffnen(_server + "/"));
        CenterToScreen();
        _liste.FitColumns();
    }

    // Bei einem Alarm soll das Fenster zu sehen sein, aber keine Tasten abfangen, die gerade jemand tippt.
    protected override bool ShowWithoutActivation => true;

    /// <summary>Der Chat ist zu sehen. Dann lohnt es sich, öfter nach Antworten zu fragen.</summary>
    public bool ChatSichtbar => Visible && WindowState != FormWindowState.Minimized && _aktuell == _chat;

    public void ChatOeffnen(BetreuerMeldung m) {
        _chat.Oeffnen(m);
        SeiteZeigen(_chat);
    }

    // Bevorzugt, wo eine Antwort wartet, dann das offene Gespräch, dann die gewählte Meldung.
    private void ChatAusNavigation() {
        if (_aktuell != _chat && !_chat.Angefangen && ChatSeite.Gespraeche(_meldungen)
                .OrderBy(m => m.AntwortUm is null).ThenBy(m => m.Id != _chat.MeldungId).ThenBy(m => m.Id != _gewaehlt?.Id).FirstOrDefault() is { } ziel) {
            _chat.Oeffnen(ziel);
        }
        SeiteZeigen(_chat);
    }

    private void ComputerOeffnen(BetreuerMeldung? m) {
        SeiteZeigen(_computer);
        _ = _computer.ZeigenAsync(m);
    }

    private void Hervorheben() {
        if (_navMeldungen is not null) {
            SelectNavItem(_aktuell == _chat ? _navChat : _aktuell == _computer ? _navComputer : _navMeldungen);
        }
    }

    private void SeiteZeigen(Seite seite) {
        _aktuell = seite;
        seite.Visible = true; // Erst die neue, sonst blitzt der leere Hintergrund auf.
        foreach (var andere in _seiten.Where(s => s != seite)) {
            andere.Visible = false;
        }
        Hervorheben();
        if (seite == _chat) {
            _chat.Eingabe?.Select();
            _chat.AnsEnde();
        }
    }

    public void Zeigen(IReadOnlyList<BetreuerMeldung> meldungen, BetreuerMeldung? vorschlag = null) {
        // Wer gerade einen Hinweis schreibt, behält seine Auswahl.
        var ziel = meldungen.FirstOrDefault(m => m.Id == _gewaehlt?.Id);
        if (ziel is null || (vorschlag is not null && _hinweis.TextLength == 0)) {
            ziel = vorschlag ?? (meldungen is [var erste, ..] ? erste : null);
        }
        _meldungen = meldungen;
        _chat.Aktualisieren(meldungen);
        // Wer gerade schreibt, wird nicht unterbrochen. Der Chat nennt die dringende Meldung dann selbst.
        if (vorschlag is not null && !_chat.Angefangen) {
            SeiteZeigen(_seite);
        }
        _fuellt = true;
        _liste.BeginUpdate();
        _liste.Items.Clear();
        foreach (var m in meldungen) {
            var zeile = new ListViewItem([Dringlichkeitstext(m.Dringlichkeit), m.Kunde, m.Rechner ?? "", m.Text.ReplaceLineEndings(" "), Zeit(m.EingegangenUm), Status(m)]) {
                Name = m.Id.ToString(), Tag = Farbe(m), Selected = m.Id == ziel?.Id,
            };
            zeile.SubItems[0].Tag = m;
            _liste.Items.Add(zeile);
        }
        _liste.EndUpdate();
        _liste.FitColumns();
        _fuellt = false;
        _neue = meldungen.Count(Meldungsliste.Wartet);
        _offen.Text = meldungen.Count == 0 ? "Nichts offen" : meldungen.Count == 1 ? "1 offene Meldung" : $"{meldungen.Count} offene Meldungen";
        _neu.Value = $"{_neue}";
        _dringend.Value = $"{meldungen.Count(m => m.Dringlichkeit == Dringlichkeit.Arbeitsunfaehig)}";
        _aelteste.Value = meldungen.Count == 0 ? "–" : Zeit(meldungen.Min(m => m.EingegangenUm));
        if (_navMeldungen is not null) {
            _navMeldungen.Count = _neue;
        }
        _antwortenOffen = meldungen.Count(m => m.AntwortUm is not null);
        if (_navChat is not null) {
            _navChat.Count = _antwortenOffen;
        }
        Waehlen(ziel);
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

    private ThemedButton Knopf(Control bereich, string text, int x, int breite, Func<StatusAenderung> aenderung, ButtonKind art = ButtonKind.Secondary) {
        var knopf = Ui.Button(bereich, text, breite, art);
        knopf.Location = new Point(x, 274);
        knopf.Click += async (_, _) => await SendenAsync(aenderung());
        return knopf;
    }

    private async Task SendenAsync(StatusAenderung aenderung) {
        if (_gewaehlt is not { } meldung) {
            return;
        }
        (_sendet, _ergebnis.Text) = (true, "");
        KnoepfeSetzen();
        var fehler = await _antworten(meldung, aenderung);
        _sendet = false;
        if (IsDisposed) {
            return;
        }
        if (fehler is null) {
            _hinweis.Clear();
        }
        _ergebnis.ForeColor = AppTheme.Error;
        _ergebnis.Text = fehler is null ? "" : $"Der Kunde hat noch keine Antwort: {fehler}";
        KnoepfeSetzen();
    }

    private void Waehlen(BetreuerMeldung? m) {
        if (m?.Id != _gewaehlt?.Id) {
            _hinweis.Clear();
            _ergebnis.Text = "";
        }
        _gewaehlt = m;
        _leer.Visible = m is null;
        foreach (var teil in _einzelheiten) {
            teil.Visible = m is not null;
        }
        for (var i = 0; i < _anydesk.Length; i++) {
            var ziel = i < m?.AnyDesk.Count ? m.AnyDesk[i] : null;
            _anydesk[i].Visible = ziel is not null;
            _anydesk[i].Tag = ziel;
            _anydesk[i].Text = ziel is null ? "" : ziel.Hinweis is null ? $"AnyDesk {ziel.LesbareId()}" : $"{ziel.LesbareId()}, {ziel.Hinweis}";
            _anydesk[i].AccessibleDescription = ziel is null ? null : $"{ziel.Name} {ziel.Hinweis}".Trim();
        }
        if (m is null) {
            return;
        }
        _kunde.Text = $"{m.Kunde}: {Dringlichkeitstext(m.Dringlichkeit)}";
        var text = (m.AntwortUm is { } um ? $"Antwort {Zeit(um)}: {m.Antwort}\n\nMeldung: {m.Text}" : m.Text).ReplaceLineEndings();
        if (_text.Text != text) {
            _text.Text = text;
        }
        _telefon.Text = m.Rueckruf ?? "Keine Rückrufnummer";
        _telefon.Enabled = m.Rueckruf is not null;
        _mail.Text = m.Mail ?? "Keine E-Mail-Adresse";
        _mail.Enabled = Mailadresse.Gueltig(m.Mail);
        _nummer.Text = m.Abgleichnummer;
        _angaben.Text = $"{Status(m)}, eingegangen {Zeit(m.EingegangenUm)}{Verspaetung(m)}{(m.HatScreenshot ? ", mit Bildschirmfoto" : "")}";
        KnoepfeSetzen();
    }

    private void KnoepfeSetzen() {
        _rueckruf.Enabled = _erledigt.Enabled = !_sendet;
        _chatten.Enabled = _gewaehlt is { } m && ChatSeite.Moeglich(m);
        _angabenZumPc.Enabled = _gewaehlt is { Rechner: not null };
        _gesehen.Enabled = !_sendet && _gewaehlt is { Status: MeldungsStatus.Angekommen } or { Status: MeldungsStatus.Gesehen, BestaetigtPer: Weg.Telefon } or { AntwortUm: not null };
    }

    private void Verbinden(AnyDeskZiel ziel) {
        // Adresse() lässt nur Ziffern durch. Der Text stammt vom PC des Kunden und wird hier zum Programmaufruf.
        if (ziel.Adresse() is not { } adresse || !Oeffnen(adresse)) {
            Zwischenablage.Kopieren(ziel.Id);
            _ergebnis.ForeColor = AppTheme.Error;
            _ergebnis.Text = "AnyDesk ließ sich nicht starten. Die ID liegt in der Zwischenablage.";
        }
    }

    private void MailSchreiben() {
        // Link() prüft und maskiert die Adresse, sie stammt vom Kunden.
        if (_gewaehlt is { Mail: { } mail } m && (Mailadresse.Link(mail, m.Abgleichnummer) is not { } link || !Oeffnen(link))) {
            Zwischenablage.Kopieren(mail);
            _ergebnis.ForeColor = AppTheme.Error;
            _ergebnis.Text = "Das Mailprogramm ließ sich nicht öffnen. Die Adresse liegt in der Zwischenablage.";
        }
    }

    private static bool Oeffnen(string adresse) {
        try {
            using var _ = Process.Start(new ProcessStartInfo(adresse) { UseShellExecute = true });
            return true;
        } catch (Win32Exception) {
            return false;
        }
    }

    internal static string Dringlichkeitstext(Dringlichkeit d) => d switch {
        Dringlichkeit.Arbeitsunfaehig => "Kann nicht arbeiten",
        Dringlichkeit.Stoert => "Stört",
        _ => "Frage",
    };

    private static string Status(BetreuerMeldung m) => m.Status switch {
        _ when m.AntwortUm is { } um => $"Antwort {Zeit(um)}",
        MeldungsStatus.Angekommen => "Neu",
        MeldungsStatus.Gesehen => m.BestaetigtPer == Weg.Telefon ? "Per Telefon bestätigt" : "Gesehen",
        MeldungsStatus.Rueckruf => $"Rückruf {Zeit(m.RueckrufUm ?? m.StatusUm)}",
        _ => "Erledigt",
    };

    private static StatusKind Farbe(BetreuerMeldung m) => m.Dringlichkeit switch {
        _ when m.AntwortUm is not null => StatusKind.Warning,
        _ when m.Status != MeldungsStatus.Angekommen => StatusKind.Pending,
        Dringlichkeit.Arbeitsunfaehig => StatusKind.Error,
        Dringlichkeit.Stoert => StatusKind.Warning,
        _ => StatusKind.Preview,
    };

    // Ohne Internet liegt eine Meldung bis zu 24 Stunden beim Kunden. Zwei Minuten verzeihen eine ungenaue Uhr.
    private static string Verspaetung(BetreuerMeldung m) =>
        m.EingegangenUm - m.GeschriebenUm > TimeSpan.FromMinutes(2) ? $", verspätet, geschrieben {Zeit(m.GeschriebenUm)}" : "";

    internal static string Zeit(DateTime utc) {
        var ort = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        return ort.ToString(ort.Date == DateTime.Today ? "HH:mm" : "dd.MM. HH:mm", CultureInfo.InvariantCulture);
    }
}

/// <summary>Die Seite mit den Meldungen. Chat und Computer sind genauso groß.</summary>
internal sealed class Listenseite() : Seite(Breite, Hoehe) {
    public const int Breite = 930, Hoehe = 720;
}
