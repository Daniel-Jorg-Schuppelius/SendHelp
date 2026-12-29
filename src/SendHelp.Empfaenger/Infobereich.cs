using System.Drawing.Drawing2D;
using System.Net;
using System.Runtime.InteropServices;
using System.Security;
using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

/// <summary>Fragt alle fünf Sekunden den Server, schlägt Alarm und zeigt am Symbol Zahl und Verbindung.</summary>
internal sealed partial class Infobereich : ApplicationContext {
    private static readonly TimeSpan WarnenNach = TimeSpan.FromMinutes(1);
    private readonly Betreuerdienst _dienst;
    private readonly Meldungsliste _meldungen = new();
    private readonly Tonausgabe _ton = new();
    private readonly NotifyIcon _symbol;
    private readonly ContextMenuStrip _menue = new() { Renderer = new ThemedMenuRenderer(), ForeColor = AppTheme.Text };
    private readonly string _programm = Environment.ProcessPath!;
    private readonly Programmupdate _updates;
    private readonly ToolStripMenuItem _updatePunkt = new("Nach Updates suchen");
    private Version? _update;
    private bool _updateLaeuft;
    private long _naechsteSuche;
    private readonly System.Windows.Forms.Timer _takt = new() { Interval = 5_000 };
    private readonly ListenFenster _fenster;
    private readonly Icon _grundsymbol = Programmsymbol.Laden();
    private DateTime _zuletztVerbunden = DateTime.UtcNow;
    private bool _fragtGerade, _gewarnt, _oben;
    private Guid? _hinweisZu;
    private (int Neue, bool Getrennt) _gezeichnet = (-1, false);

    /// <param name="neuEinrichten">Beendet diese Verbindung und fragt nach neuen Zugangsdaten.</param>
    public Infobereich(Einstellungen einstellungen, Autostart autostart, Action neuEinrichten) {
        _dienst = Betreuerdienst.Zu(einstellungen);
        _fenster = new ListenFenster(einstellungen.Server, _dienst, AntwortenAsync, SchreibenAsync);
        _ = _fenster.Handle; // Richtet den Kontext der Oberfläche ein, ohne das Fenster zu zeigen.
        _menue.Items.Add("Meldungen", null, (_, _) => Oeffnen());
        _menue.Items.Add("Neu einrichten …", null, (_, _) => neuEinrichten());
        var mitWindows = new ToolStripMenuItem("Mit Windows starten");
        mitWindows.Click += (_, _) => AutostartUmschalten(autostart);
        _menue.Items.Add(mitWindows);
        // Bei jedem Öffnen neu gelesen, denn auch der Task-Manager kann ihn abschalten.
        _menue.Opening += (_, _) => mitWindows.Checked = autostart.An;
        _updates = new Programmupdate(Programmupdate.NeuerHttpClient("SendHelp"), "Daniel-Jorg-Schuppelius", "SendHelp", _ => "SendHelp.exe", _programm);
        _updatePunkt.Click += async (_, _) => await (_update is { } neu ? UpdateEinspielenAsync(neu) : UpdateSuchenAsync(gefragt: true));
        _menue.Items.Add(_updatePunkt);
        _menue.Items.Add(new ToolStripSeparator());
        _menue.Items.Add("Beenden", null, (_, _) => ExitThread());
        _symbol = new NotifyIcon { ContextMenuStrip = _menue, Icon = _grundsymbol, Text = "SendHelp", Visible = true };
        _symbol.MouseClick += (_, e) => {
            if (e.Button == MouseButtons.Left) {
                Oeffnen();
            }
        };
        _symbol.BalloonTipClicked += (_, _) => {
            // Sonst wäre noch die alte Auswahl aktiv, und "Erledigt" träfe die falsche Meldung.
            if (_meldungen.Offene.FirstOrDefault(m => m.Id == _hinweisZu) is { } gemeint) {
                if (gemeint.AntwortUm is not null && ChatAnsicht.Moeglich(gemeint)) {
                    _fenster.ChatOeffnen(gemeint);
                } else {
                    _fenster.Zeigen(_meldungen.Offene, gemeint);
                }
            }
            Oeffnen();
        };
        _takt.Tick += async (_, _) => {
            await AbfragenAsync();
            await UpdateSuchenAsync(gefragt: false);
        };
        _takt.Start();
        _ = AbfragenAsync();
    }

    public void Oeffnen() {
        _fenster.Show();
        if (_fenster.WindowState == FormWindowState.Minimized) {
            _fenster.WindowState = FormWindowState.Normal;
        }
        _fenster.Activate();
    }

    private void AutostartUmschalten(Autostart autostart) {
        try {
            autostart.Setzen(!autostart.An);
        } catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException) {
            Hinweisen("Autostart nicht geändert", e.Message, ToolTipIcon.Warning);
        }
    }

    /// <param name="gefragt">Aus dem Menü. Von selbst meldet sich nur eine neue Version, einmal am Tag.</param>
    private async Task UpdateSuchenAsync(bool gefragt) {
        if (_updateLaeuft || (!gefragt && (_update is not null || Environment.TickCount64 < _naechsteSuche))) {
            return;
        }
        _updateLaeuft = true;
        _naechsteSuche = Environment.TickCount64 + (long)TimeSpan.FromDays(1).TotalMilliseconds;
        try {
            _update = await _updates.SuchenAsync(Programmupdate.Laufende);
            if (_fenster.IsDisposed) {
                return;
            }
            if (_update is { } neu) {
                _updatePunkt.Text = $"Update auf {neu} einspielen";
                Hinweisen($"SendHelp {neu} ist da", "Einspielen über das Menü des Symbols (Rechtsklick).", ToolTipIcon.Info);
                _gezeichnet = (-1, false);
                SymbolZeichnen();
            } else if (gefragt) {
                Hinweisen("Kein Update", $"SendHelp {Programmupdate.Laufende} ist die neueste Version.", ToolTipIcon.Info);
            }
        } catch (UpdateFehler e) {
            _naechsteSuche = Environment.TickCount64 + (long)TimeSpan.FromHours(1).TotalMilliseconds;
            if (gefragt && !_fenster.IsDisposed) {
                Hinweisen("Suche nicht möglich", e.Message, ToolTipIcon.Warning);
            }
        } finally {
            _updateLaeuft = false;
        }
    }

    private async Task UpdateEinspielenAsync(Version neu) {
        if (_updateLaeuft) {
            return;
        }
        _updateLaeuft = true;
        _updatePunkt.Text = $"Update auf {neu} wird geladen …";
        _updatePunkt.Enabled = false;
        try {
            await _updates.LadenAsync(neu, Selbsttausch.Neu(_programm));
            // Erst jetzt fragen: Beim Laden lief der Chat weiter.
            if (_fenster.IsDisposed || (_fenster.Entwuerfe && AppDialog.Show("Im Chat steht noch etwas, das nicht gesendet ist. Es geht beim Update verloren.\n\nTrotzdem einspielen?",
                "SendHelp", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)) {
                return;
            }
            Selbsttausch.Starten(Selbsttausch.Neu(_programm), Selbsttausch.Einspielen);
            ExitThread();
        } catch (UpdateFehler e) when (!_fenster.IsDisposed) {
            Hinweisen("Update nicht eingespielt", e.Message, ToolTipIcon.Warning);
        } catch (UpdateFehler) {
            // Das Programm wird gerade beendet.
        } finally {
            _updateLaeuft = false;
            if (!_fenster.IsDisposed) {
                _updatePunkt.Text = $"Update auf {neu} einspielen";
                _updatePunkt.Enabled = true;
            }
        }
    }

    /// <summary>Ein Hinweis, der zu keiner Meldung gehört.</summary>
    private void Hinweisen(string titel, string text, ToolTipIcon art) {
        _hinweisZu = null;
        _symbol.ShowBalloonTip(10_000, titel, text, art);
    }

    private async Task AbfragenAsync() {
        if (_fragtGerade) {
            return;
        }
        _fragtGerade = true;
        try {
            BetreuerListe antwort;
            do {
                antwort = await _dienst.SeitAsync(_meldungen.Stand);
                if (_fenster.IsDisposed) {
                    return;
                }
            } while (!_meldungen.Uebernehmen(antwort) || antwort.Weitere);
            _zuletztVerbunden = DateTime.UtcNow;
            _gewarnt = false;
            _fenster.VerbindungZeigen($"Verbunden, zuletzt {DateTime.Now:HH:mm:ss}", gestoert: false);
            Anzeigen(neu: antwort.Meldungen.Count > 0);
        } catch (DienstFehler e) when (!_fenster.IsDisposed) {
            Getrennt(e);
        } catch (DienstFehler) {
            // Das Programm wird gerade beendet.
        } finally {
            _fragtGerade = false;
            if (!_fenster.IsDisposed) {
                _takt.Interval = _fenster.ChatSichtbar ? 3_000 : 5_000;
            }
        }
    }

    private void Getrennt(DienstFehler e) {
        _fenster.VerbindungZeigen($"Keine Verbindung seit {_zuletztVerbunden.ToLocalTime():HH:mm}: {e.Message}", gestoert: true);
        SymbolZeichnen();
        // Ein gesperrter Schlüssel erledigt sich nicht von selbst, darauf muss niemand eine Minute warten.
        if (!_gewarnt && (e.Status == HttpStatusCode.Unauthorized || DateTime.UtcNow - _zuletztVerbunden >= WarnenNach)) {
            _gewarnt = true;
            _ton.Warnung();
            _hinweisZu = null;
            _symbol.ShowBalloonTip(20_000, "SendHelp empfängt nichts", e.Message, ToolTipIcon.Warning);
        }
    }

    private void Anzeigen(bool neu) {
        var alarme = _meldungen.Faellig(DateTime.UtcNow);
        if (neu) {
            _fenster.Zeigen(_meldungen.Offene, alarme.Dringend is [var dringend, ..] ? dringend : null);
        }
        _ton.Dauerton(_meldungen.Dauerton);
        if (alarme.Dringend.Count > 0) {
            _oben = true;
            Rahmen.NachVorn(_fenster);
        } else if (_oben && !_meldungen.Dauerton) {
            _oben = false;
            Rahmen.ImmerOben(_fenster, false);
        }
        if (alarme.Hinweise is [var erste, ..]) {
            _ton.Hinweis();
            _hinweisZu = erste.Id;
            var (titel, text) = alarme.Hinweise.Count == 1
                ? erste.Antwort is { } antwort ? ($"Antwort von {erste.Kunde}", Antworthinweis(erste.Text, antwort)) : ($"{erste.Kunde}: {Meldungstext.Dringlich(erste.Dringlichkeit)}", Kurz(erste.Text))
                : ("SendHelp", $"{alarme.Hinweise.Count} Meldungen warten auf eine Antwort.");
            _symbol.ShowBalloonTip(10_000, titel, text, ToolTipIcon.Info);
        }
        SymbolZeichnen();
    }

    /// <summary>Mit der Meldung dahinter, denn ein Kunde kann mehrere offen haben.</summary>
    internal static string Antworthinweis(string meldung, string antwort) => $"{Kurz(antwort, 150)}\nZur Meldung: {Kurz(meldung.ReplaceLineEndings(" "), 60)}";

    private static string Kurz(string text, int laenge = 200) => text.Length > laenge ? text[..laenge] + " …" : text;

    private Task<string?> AntwortenAsync(BetreuerMeldung meldung, StatusAenderung aenderung) =>
        SendenAsync(meldung, () => _dienst.SetzenAsync(meldung.Id, aenderung));

    private Task<string?> SchreibenAsync(BetreuerMeldung meldung, NeueNachricht nachricht) =>
        SendenAsync(meldung, () => _dienst.SchreibenAsync(meldung.Id, nachricht));

    private async Task<string?> SendenAsync(BetreuerMeldung meldung, Func<Task<BetreuerMeldung>> senden) {
        _meldungen.Quittieren(meldung);
        _ton.Dauerton(_meldungen.Dauerton);
        try {
            _meldungen.Uebernehmen(await senden());
            if (!_fenster.IsDisposed) {
                Anzeigen(neu: true);
            }
            return null;
        } catch (DienstFehler e) {
            return e.Message;
        }
    }

    private void SymbolZeichnen() {
        var stand = (_meldungen.Neue, DateTime.UtcNow - _zuletztVerbunden > TimeSpan.FromSeconds(12));
        if (stand == _gezeichnet) {
            return;
        }
        _gezeichnet = stand;
        var (neue, getrennt) = stand;
        _symbol.Text = (getrennt ? "SendHelp: keine Verbindung" : neue == 0 ? "SendHelp: nichts Neues" : $"SendHelp: {neue} neu")
            + (_update is null ? "" : ", Update bereit");
        var alt = _symbol.Icon;
        using var bild = Bild(_grundsymbol, neue, getrennt);
        var griff = bild.GetHicon();
        using (var geliehen = Icon.FromHandle(griff)) {
            _symbol.Icon = (Icon)geliehen.Clone();
        }
        // Clone teilt sich den Griff nicht mit dem Original, deshalb darf er hier weg.
        DestroyIcon(griff);
        if (alt != _grundsymbol) {
            alt?.Dispose();
        }
    }

    internal static Bitmap Bild(Icon grund, int neue, bool getrennt) {
        var bild = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bild);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var klein = new Icon(grund, 32, 32)) {
            g.DrawIcon(klein, new Rectangle(0, 0, 32, 32));
        }
        if (neue == 0 && !getrennt) {
            return bild;
        }
        g.FillEllipse(getrennt ? Brushes.DimGray : Brushes.Firebrick, 8, 8, 24, 24);
        using var schrift = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
        using var mitte = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(getrennt ? "!" : neue > 9 ? "9+" : $"{neue}", schrift, Brushes.White, new RectangleF(4, 8, 32, 25), mitte);
        return bild;
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _takt.Dispose();
            _ton.Dispose();
            _symbol.Dispose();
            _menue.Dispose();
            _fenster.Dispose();
            _dienst.Dispose();
            _updates.Dispose();
            _grundsymbol.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr symbol);
}
