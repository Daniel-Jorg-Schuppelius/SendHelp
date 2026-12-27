using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Empfaenger;

/// <summary>Offene Meldungen und die Antwort darauf. Schließen blendet nur aus.</summary>
internal sealed class ListenFenster : FuturisticForm {
    private const int AnyDeskKnoepfe = 3;
    private static readonly int[] RueckrufMinuten = [10, 30, 60, 120];
    private readonly Func<BetreuerMeldung, StatusAenderung, Task<string?>> _antworten;
    private readonly string _server;
    private readonly Listenseite _seite = new() { Visible = true };
    private readonly Label _offen, _verbindung, _kunde, _angaben, _nummer, _leer, _ergebnis;
    private readonly StatCard _neu, _dringend, _aelteste;
    private readonly ThemedListView _liste;
    private readonly ThemedTextBox _text, _hinweis;
    private readonly ThemedButton _gesehen, _rueckruf, _erledigt, _ansehen, _telefon, _mail;
    private readonly ThemedButton[] _anydesk;
    private readonly ThemedComboBox _minuten;
    private readonly List<Control> _einzelheiten;
    private BetreuerMeldung? _gewaehlt;
    private NavItem? _navMeldungen;
    private bool _fuellt, _sendet;
    private int _neue;

    /// <param name="antworten">Schickt die Antwort und liefert bei einem Fehler dessen Text.</param>
    public ListenFenster(string server, Func<BetreuerMeldung, StatusAenderung, Task<string?>> antworten) {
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
        _liste = new ThemedListView { Location = new Point(20, 40), Size = new Size(offene.Width - 37, 148), Anchor = Ui.AnchorAll, StatusColumn = 0, FillColumn = 2 };
        _liste.Columns.Add("Dringlichkeit", 160);
        _liste.Columns.Add("Kunde", 170);
        _liste.Columns.Add("Meldung", 260);
        _liste.Columns.Add("Eingang", 90);
        _liste.Columns.Add("Status", 150);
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

        _gesehen = Knopf(unten, "Gesehen", 20, 110, () => new StatusAenderung(MeldungsStatus.Gesehen, null, Hinweis), ButtonKind.Primary);
        _rueckruf = Knopf(unten, "Rückruf in", 140, 110, () => new StatusAenderung(
            MeldungsStatus.Rueckruf, DateTimeOffset.UtcNow.AddMinutes(RueckrufMinuten[_minuten!.SelectedIndex]), Hinweis));
        _minuten = Ui.Combo(unten, 260, 274, 110, [.. RueckrufMinuten.Select(m => m < 60 ? $"{m} Minuten" : m == 60 ? "1 Stunde" : $"{m / 60} Stunden")]);
        _erledigt = Knopf(unten, "Erledigt", 380, 110, () => new StatusAenderung(MeldungsStatus.Erledigt, null, Hinweis));
        _ansehen = Ui.Button(unten, "Im Browser öffnen", 160);
        _ansehen.Location = new Point(unten.Width - 17 - 160, 274);
        _ansehen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _ansehen.Click += (_, _) => Oeffnen($"{_server}/meldung/{_gewaehlt?.Id}");
        _ergebnis = Ui.Label(_seite, "", 22, 696, _seite.Width - 41);
        _ergebnis.Anchor = Ui.AnchorBottom;

        _einzelheiten = [_kunde, _text, _telefon, _mail, abgleich, _nummer, _angaben, hinweisTitel, _hinweis,
            _gesehen, _rueckruf, _minuten, _erledigt, _ansehen];
        Waehlen(null);
    }

    private string? Hinweis => string.IsNullOrWhiteSpace(_hinweis.Text) ? null : _hinweis.Text.Trim();

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);
        _seite.ScrollenAb(new Size(790, 660));
        _navMeldungen = AddNavItem(IconKind.Mail, "Meldungen", null);
        _navMeldungen.Count = _neue;
        SelectNavItem(_navMeldungen);
        AddNavItem(IconKind.Monitor, "Webübersicht", (_, _) => Oeffnen(_server + "/"));
        CenterToScreen();
        _liste.FitColumns();
    }

    // Bei einem Alarm soll das Fenster zu sehen sein, aber keine Tasten abfangen, die gerade jemand tippt.
    protected override bool ShowWithoutActivation => true;

    public void Zeigen(IReadOnlyList<BetreuerMeldung> meldungen, BetreuerMeldung? vorschlag = null) {
        // Wer gerade einen Hinweis schreibt, behält seine Auswahl.
        var ziel = meldungen.FirstOrDefault(m => m.Id == _gewaehlt?.Id);
        if (ziel is null || (vorschlag is not null && _hinweis.TextLength == 0)) {
            ziel = vorschlag ?? (meldungen is [var erste, ..] ? erste : null);
        }
        _fuellt = true;
        _liste.BeginUpdate();
        _liste.Items.Clear();
        foreach (var m in meldungen) {
            var zeile = new ListViewItem([Dringlichkeitstext(m.Dringlichkeit), m.Kunde, m.Text.ReplaceLineEndings(" "), Zeit(m.EingegangenUm), Status(m)]) {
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

    private static string Zeit(DateTime utc) {
        var ort = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        return ort.ToString(ort.Date == DateTime.Today ? "HH:mm" : "dd.MM. HH:mm", CultureInfo.InvariantCulture);
    }
}

/// <summary>Die einzige Seite des Empfängers.</summary>
internal sealed class Listenseite() : Seite(Breite, Hoehe) {
    public const int Breite = 830, Hoehe = 720;
}
