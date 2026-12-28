using System.Drawing;
using System.Media;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using SendHelp.Empfaenger;
using SendHelp.Oberflaeche;
using SendHelp.Server.Tests;
using SendHelp.Vertrag;

namespace SendHelp.Empfaenger.Tests;

public sealed class EmpfaengerTests {
    private static readonly DateTime Jetzt = new(2027, 1, 11, 9, 0, 0, DateTimeKind.Utc);

    private static readonly int[] Minuten = [0, 1, 59, 60, 61, 300];

    private static BetreuerMeldung Neu(Dringlichkeit d, MeldungsStatus status = MeldungsStatus.Angekommen, int minute = 0) => new(
        Guid.NewGuid(), "Muster", d, "Text", null, "1234", Jetzt.AddMinutes(minute), Jetzt.AddMinutes(minute), false,
        status, Jetzt.AddMinutes(minute), null, null, null, []);

    [Fact]
    public void DringendesTontBisZurReaktionUndMeldetSichNurEinmalNeu() {
        var (liste, m) = (new Meldungsliste(), Neu(Dringlichkeit.Arbeitsunfaehig));
        liste.Uebernehmen(new BetreuerListe(1, false, [m]));
        Assert.Equal(m, Assert.Single(liste.Faellig(Jetzt).Dringend));
        Assert.Empty(liste.Faellig(Jetzt).Dringend);
        Assert.True(liste.Dauerton);
        liste.Uebernehmen(new BetreuerListe(2, false, [m with { Status = MeldungsStatus.Gesehen }]));
        Assert.False(liste.Dauerton);
    }

    [Fact]
    public void QuittiertSchweigtAuchOhneServerAberWiederGeoeffnetAlarmiertNeu() {
        var (liste, m) = (new Meldungsliste(), Neu(Dringlichkeit.Arbeitsunfaehig));
        liste.Uebernehmen(m);
        liste.Faellig(Jetzt);
        liste.Quittieren(m);
        Assert.False(liste.Dauerton);
        // Erledigt und wieder geöffnet zwischen zwei Abfragen: Nur der Zeitpunkt verrät es.
        liste.Uebernehmen(m with { StatusUm = m.StatusUm.AddMinutes(3) });
        Assert.True(liste.Dauerton);
        Assert.Single(liste.Faellig(Jetzt).Dringend);
    }

    [Fact]
    public void StoertErinnertGenauEinmalNachEinerStundeUndFrageNie() {
        var liste = new Meldungsliste();
        liste.Uebernehmen(Neu(Dringlichkeit.Stoert));
        liste.Uebernehmen(Neu(Dringlichkeit.Frage));
        int Hinweise(int minuten) => liste.Faellig(Jetzt.AddMinutes(minuten)).Hinweise.Count;
        Assert.Equal([1, 0, 0, 1, 0, 0], Minuten.Select(Hinweise));
        Assert.False(liste.Dauerton);
        Assert.Equal(2, liste.Neue);
    }

    [Fact]
    public void AntwortMeldetSichJeEinmalUndStehtOben() {
        var (liste, m) = (new Meldungsliste(), Neu(Dringlichkeit.Frage, MeldungsStatus.Gesehen, 5));
        liste.Uebernehmen(Neu(Dringlichkeit.Arbeitsunfaehig, MeldungsStatus.Gesehen));
        liste.Uebernehmen(m with { Antwort = "Ja", AntwortUm = Jetzt });
        Assert.Equal(m.Id, Assert.Single(liste.Faellig(Jetzt).Hinweise).Id);
        Assert.Empty(liste.Faellig(Jetzt).Hinweise);
        Assert.Equal((m.Id, 1, false), (liste.Offene[0].Id, liste.Neue, liste.Dauerton));
        liste.Uebernehmen(m with { Antwort = "Ja\nNein", AntwortUm = Jetzt.AddMinutes(1) });
        Assert.Single(liste.Faellig(Jetzt).Hinweise);
        liste.Uebernehmen(m);
        Assert.Equal(0, liste.Neue);
    }

    [Fact]
    public void ListeZeigtUnbeantwortetesUndDringendesZuerstUndNichtsErledigtes() {
        var liste = new Meldungsliste();
        var (frage, gesehen, spaet, frueh, weg) = (Neu(Dringlichkeit.Frage), Neu(Dringlichkeit.Arbeitsunfaehig, MeldungsStatus.Gesehen),
            Neu(Dringlichkeit.Arbeitsunfaehig, minute: 5), Neu(Dringlichkeit.Arbeitsunfaehig), Neu(Dringlichkeit.Stoert));
        liste.Uebernehmen(new BetreuerListe(5, false, [frage, gesehen, spaet, frueh, weg]));
        liste.Uebernehmen(weg with { Status = MeldungsStatus.Erledigt });
        Assert.Equal([frueh, spaet, frage, gesehen], liste.Offene);
    }

    [Fact]
    public void NachRuecksicherungDesServersWirdAllesNeuGeholt() {
        var liste = new Meldungsliste();
        Assert.True(liste.Uebernehmen(new BetreuerListe(50, false, [Neu(Dringlichkeit.Frage)])));
        Assert.False(liste.Uebernehmen(new BetreuerListe(20, false, [])));
        Assert.Equal((0L, 0), (liste.Stand, liste.Offene.Count));
    }

    [Fact]
    public async Task HoltMeldungMitAnyDeskZielUndAntwortetGegenDenEchtenDienst() {
        using var server = new Testdienst();
        using var platz = await server.Arbeitsplatz(server.Kundencodes.KundeAnlegen("Muster GmbH"));
        var m = server.Meldung(Dringlichkeit.Arbeitsunfaehig) with {
            Diagnose = JsonSerializer.SerializeToElement(new Vertrag.Diagnose([new(DiagnoseSchluessel.Fernwartung, "Fernwartung",
                [new("AnyDesk", "1 234 567 890"), new("AnyDesk, Alias", "pc7@ad"), new("Böse", "123 456 789 & calc")])]), JsonSerializerOptions.Web),
        };
        await platz.Melden(m);

        using var dienst = new Betreuerdienst(server.CreateClient(), server.Empfaengerzugaenge.Anlegen("Büro"));
        var liste = new Meldungsliste();
        Assert.True(liste.Uebernehmen(await dienst.SeitAsync(0)));
        var ziel = Assert.Single(Assert.Single(liste.Offene).AnyDesk);
        Assert.Equal(("1 234 567 890", "anydesk:1234567890"), (ziel.LesbareId(), ziel.Adresse()));

        liste.Uebernehmen(await dienst.SetzenAsync(m.Id, new StatusAenderung(MeldungsStatus.Erledigt, null, "Neustart half.")));
        Assert.Empty(liste.Offene);
        Assert.Equal("Neustart half.", (await platz.Auskunft(m.Id)).Hinweis);
        Assert.Equal(HttpStatusCode.Conflict, (await Assert.ThrowsAsync<Empfaenger.DienstFehler>(
            () => dienst.SetzenAsync(m.Id, new StatusAenderung(MeldungsStatus.Gesehen, null, null)))).Status);

        server.Empfaengerzugaenge.Sperren("Büro");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Assert.ThrowsAsync<Empfaenger.DienstFehler>(() => dienst.SeitAsync(0))).Status);
    }

    [Fact]
    public async Task ChattetUndLiestComputerGegenDenEchtenDienst() {
        using var server = new Testdienst();
        using var platz = await server.Arbeitsplatz(server.Kundencodes.KundeAnlegen("Muster GmbH"));
        var m = server.Meldung();
        await platz.Melden(m);
        using var dienst = new Betreuerdienst(server.CreateClient(), server.Empfaengerzugaenge.Anlegen("Büro"));
        var danach = await dienst.SchreibenAsync(m.Id, new NeueNachricht(Guid.NewGuid(), "Welcher Drucker?"));
        Assert.Equal([false, true], ChatAnsicht.Blasen(danach).Select(z => z.Selbst));
        Assert.EndsWith(", noch nicht beim Kunden", ChatAnsicht.Blasen(danach)[1].Kopf, StringComparison.Ordinal);
        Assert.Equal("PC-07", (await dienst.ComputerAsync(m.Id)).Rechner);
        Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<Empfaenger.DienstFehler>(() => dienst.BildAsync(m.Id))).Status);
        await dienst.SetzenAsync(m.Id, new StatusAenderung(MeldungsStatus.Erledigt, null, null));
        Assert.Equal("Die Meldung ist schon erledigt.",
            (await Assert.ThrowsAsync<Empfaenger.DienstFehler>(() => dienst.SchreibenAsync(m.Id, new NeueNachricht(Guid.NewGuid(), "Noch da?")))).Message);
    }

    [Fact]
    public void ChatBehaeltEntwuerfeJeMeldungUndEndetMitIhr() => Oberflaeche(() => {
        var (a, b) = (Neu(Dringlichkeit.Frage) with { Gespraech = [] }, Neu(Dringlichkeit.Stoert) with { Gespraech = [] });
        using var chat = new ChatAnsicht(new Size(600, 400), (_, _) => Task.FromResult<string?>(null));
        var eingabe = chat.Controls.OfType<ThemedTextBox>().Single();
        chat.Zeigen(a);
        eingabe.Text = "Für a";
        chat.Zeigen(b);
        Assert.Equal("", eingabe.Text);
        eingabe.Text = "Für b";
        chat.Zeigen(a);
        Assert.Equal("Für a", eingabe.Text);
        chat.Zeigen(a with { AntwortUm = Jetzt });
        Assert.Equal("Für a", eingabe.Text);
        chat.Aufraeumen([a]); // b ist erledigt, sein Entwurf auch.
        chat.Zeigen(b);
        Assert.Equal("", eingabe.Text);
        chat.Zeigen(Neu(Dringlichkeit.Frage)); // Selbst notiert: Niemand liest mit.
        Assert.Null(chat.Eingabe);
    });

    [Fact]
    public void EineAnsichtZeigtDieGewaehlteMeldungUndUnterbrichtNiemandenBeimSchreiben() => Oberflaeche(() => {
        var frage = Neu(Dringlichkeit.Frage) with { Gespraech = [], Text = "Frage", Rechner = "PC-07" };
        var notiz = Neu(Dringlichkeit.Stoert) with { Text = "Notiz" };
        var dringend = Neu(Dringlichkeit.Arbeitsunfaehig, minute: 5) with { Gespraech = [], Text = "Dringend" };
        using var dienst = new Betreuerdienst(new HttpClient { BaseAddress = new Uri("http://localhost:9/") }, "x");
        using var fenster = new ListenFenster("https://hilfe.example.org", dienst, (_, _) => Task.FromResult<string?>(null), (_, _) => Task.FromResult<string?>(null));
        var liste = Alle(fenster).OfType<Auswahlliste>().Single();
        var ansicht = Alle(fenster).OfType<MeldungAnsicht>().Single();
        var eingabe = Alle(Alle(fenster).OfType<ChatAnsicht>().Single()).OfType<ThemedTextBox>().Single();
        _ = (fenster.Handle, liste.Handle);
        fenster.Zeigen([frage, notiz]);
        Assert.Equal((frage.Id, 0), (ansicht.MeldungId!.Value, liste.SelectedIndex));
        liste.SelectedIndex = 1;
        Assert.Equal(notiz.Id, ansicht.MeldungId); // Auch selbst Notiertes steht in der Liste.

        // Dringendes kommt nach vorn, die Auswahl wandert mit der Meldung, nicht mit der Zeile.
        fenster.Zeigen([dringend, frage, notiz], dringend);
        Assert.Equal((dringend.Id, 0), (ansicht.MeldungId!.Value, liste.SelectedIndex));
        fenster.ChatOeffnen(frage);
        eingabe.Text = "Ich schau mal";
        fenster.Zeigen([dringend with { StatusUm = Jetzt.AddMinutes(9) }, notiz, frage], dringend);
        Assert.Equal((frage.Id, 2, "Ich schau mal"), (ansicht.MeldungId!.Value, liste.SelectedIndex, eingabe.Text));

        // Erledigt sie jemand anderes, bleibt der angefangene Text zum Kopieren stehen.
        fenster.Zeigen([dringend, notiz]);
        Assert.Equal((frage.Id, -1, "Ich schau mal", true), (ansicht.MeldungId!.Value, liste.SelectedIndex, eingabe.Text, eingabe.ReadOnly));
        fenster.ChatOeffnen(dringend);
        Assert.Equal((dringend.Id, "", false), (ansicht.MeldungId!.Value, eingabe.Text, eingabe.ReadOnly));

        // Jede Zeile zeigt ihren Text, nicht nur die oberste.
        using var bild = new Bitmap(liste.Width, liste.Height);
        liste.DrawToBitmap(bild, new Rectangle(Point.Empty, bild.Size));
        for (var i = 0; i < liste.Items.Count; i++) {
            Assert.True(Bunt(bild, Rectangle.Inflate(liste.GetItemRectangle(i), -2, -2)) > 100, $"Zeile {i} ist leer.");
        }
    });

    [Fact]
    public void BlauIstNurDerNaechsteSchritt() => Oberflaeche(() => {
        using var dienst = new Betreuerdienst(new HttpClient { BaseAddress = new Uri("http://localhost:9/") }, "x");
        using var ansicht = new MeldungAnsicht(new Size(640, 600), "https://hilfe.example.org", dienst, (_, _) => Task.FromResult<string?>(null), (_, _) => Task.FromResult<string?>(null));
        string[] Blau() => [.. Alle(ansicht).OfType<ThemedButton>().Where(k => k is { Kind: ButtonKind.Primary, Enabled: true }).Select(k => k.Text)];
        var m = Neu(Dringlichkeit.Frage) with { Gespraech = [] };
        ansicht.Zeigen(m);
        Assert.Equal(["Gesehen"], Blau());
        ansicht.Zeigen(m with { Status = MeldungsStatus.Gesehen, AntwortUm = Jetzt });
        Assert.Equal(["Antwort gelesen"], Blau());
        Alle(ansicht).OfType<ThemedTextBox>().Single().Text = "Danke";
        Assert.Equal(["Senden"], Blau());
    });

    [Fact]
    public void ComputerangabenWerdenZerlegtUndUnbekanntesBleibtStehen() {
        static Systemzeile Zeile(string gruppe, string name, string wert) => Assert.Single(Systemzeile.Deuten(new DiagnoseGruppe(gruppe, "", [new(name, wert)])));

        var voll = Zeile(DiagnoseSchluessel.Leistung, "Laufwerk C", "9,4 von 237,9 GB frei (4%)");
        Assert.Equal(("4 % frei", "9,4 von 237,9 GB frei", 96, Systemstand.Fehler), (voll.Wert, voll.Zusatz, voll.Belegt, voll.Stand));
        Assert.Equal((55, Systemstand.Normal), (Zeile(DiagnoseSchluessel.Leistung, "Laufwerk D", "4,5 von 10,0 GB frei (45%)").Belegt!.Value, Zeile(DiagnoseSchluessel.Leistung, "Laufwerk D", "1,0 von 10,0 GB frei (10%)").Stand));
        var fern = Zeile(DiagnoseSchluessel.Fernwartung, "AnyDesk", "1 234 567 890 (Dienst läuft nicht)");
        Assert.Equal(("1 234 567 890", "1234567890", "Dienst läuft nicht", Systemstand.Warnung), (fern.Wert, fern.Kopie, fern.Zusatz, fern.Stand));
        var netz = Zeile(DiagnoseSchluessel.Netzwerk, "Ethernet", "10.0.0.17, 10.0.0.18, Gateway keins, DNS 10.0.0.2, 1000 MBit/s");
        Assert.Equal(("10.0.0.17, 10.0.0.18", "Gateway keins, DNS 10.0.0.2, 1000 MBit/s"), (netz.Wert, netz.Zusatz));
        Assert.Equal(Systemstand.Warnung, Zeile(DiagnoseSchluessel.Windows, "Neustart ausstehend", "ja").Stand);
        Assert.Equal("Papierstau", Systemzeile.Deuten(new DiagnoseGruppe(DiagnoseSchluessel.Drucker, "", [new("PDF", "kein Fehler gemeldet, Standarddrucker"), new("Flur", "Papierstau")]))[0].Zusatz);

        var lang = Zeile(DiagnoseSchluessel.Netzwerk, "LAN", "10.0.0.17, Gateway 10.0.0.1, DNS 10.0.0.2, fd66:19::111, 10.0.0.3, fe80::1%4, 1000 MBit/s");
        Assert.Equal(("Gateway 10.0.0.1, DNS 10.0.0.2, 10.0.0.3, 1000 MBit/s", true), (lang.Zusatz, lang.Kopie.Contains("fd66", StringComparison.Ordinal)));
        Assert.Equal("Gateway keins, DNS keins, 10000 MBit/s", Zeile(DiagnoseSchluessel.Netzwerk, "vEthernet", "172.24.0.1, Gateway keins, DNS fec0:0:0:ffff::1, fec0:0:0:ffff::2, fec0:0:0:ffff::3, 10000 MBit/s").Zusatz);
        Assert.Equal("Gateway keins, DNS fd66::1, 100 MBit/s", Zeile(DiagnoseSchluessel.Netzwerk, "nur 6", "172.24.0.1, Gateway keins, DNS fd66::1, 100 MBit/s").Zusatz);
        Assert.Equal(["Modell: M1", "Grafik: RX", "Nicht ermittelt: Hersteller, Seriennummer"], Systemzeile.Deuten(new DiagnoseGruppe(DiagnoseSchluessel.Geraet, "",
            [new("Hersteller", "nicht ermittelt"), new("Modell", "M1"), new("Seriennummer", "nicht ermittelt"), new("Grafik", "RX"), new("Grafik", "RX")])).Select(z => $"{z.Name}: {z.Wert}"));

        // Was der Kunde schickt, kann alles sein: Nichts davon darf verschwinden oder stören.
        foreach (var (gruppe, wert) in new[] { (DiagnoseSchluessel.Leistung, "9 GB frei (999%)"), (DiagnoseSchluessel.Leistung, "300 %"), (DiagnoseSchluessel.Fernwartung, "nicht gefunden"), (DiagnoseSchluessel.Netzwerk, "fe80::1"), ("neu", "Wert"), (DiagnoseSchluessel.Leistung, "nicht ermittelt") }) {
            var z = Zeile(gruppe, "Name", wert);
            Assert.Equal(("Name", wert, wert, (int?)null), (z.Name, z.Wert, z.Kopie, z.Belegt));
        }
    }

    [Fact]
    public void ComputerblattZeigtJedeAngabeUndKlapptLangeListenAuf() => Oberflaeche(() => {
        using var blatt = new Computerblatt { Size = new Size(620, 700) };
        _ = blatt.Handle;
        blatt.Zeigen([
            new(DiagnoseSchluessel.Fernwartung, "Fernwartung", [new("AnyDesk", "123 456 789")]),
            new(DiagnoseSchluessel.Fehler, "Fehler", [.. Enumerable.Range(1, 9).Select(i => new DiagnoseWert($"Quelle {i}", "2-mal, zuletzt 01.02. 10:00 (System)"))]),
        ], hinweise: ["Neustart steht aus"]);
        var liste = blatt.AccessibilityObject;
        Assert.Equal((1 + 5 + 1, "Fernwartung, AnyDesk: 123 456 789"), (liste.GetChildCount(), liste.GetChild(0)!.Name));
        Assert.Equal("Fehler, Alle 9 zeigen", liste.GetChild(6)!.Name);
        using var bild = new Bitmap(620, 700);
        blatt.DrawToBitmap(bild, new Rectangle(Point.Empty, bild.Size));
        Assert.All(Enumerable.Range(0, 7), i => Assert.True(Bunt(bild, blatt.RectangleToClient(liste.GetChild(i)!.Bounds)) > 60, $"Angabe {i} ist leer."));
        liste.GetChild(6)!.DoDefaultAction();
        Assert.Equal((1 + 9 + 1, "Fehler, Weniger zeigen"), (liste.GetChildCount(), liste.GetChild(10)!.Name));
        Assert.Contains("Quelle 9: 2-mal", blatt.AlsText(), StringComparison.Ordinal);
    });

    [Fact]
    public void UeberblickZeigtNummerNameUndZustandUndBehauptetNichtsZuFrueh() => Oberflaeche(() => {
        using var blatt = new Computerblatt(mitUeberblick: true) { Size = new Size(760, 480) };
        _ = blatt.Handle;
        var liste = blatt.AccessibilityObject;
        string[] Kacheln(string windows, string laufwerk) {
            DiagnoseGruppe[] gruppen = [
                new(DiagnoseSchluessel.Fernwartung, "Fernwartung", [new("AnyDesk (alt)", "111 222 333 (Dienst läuft nicht)"), new("AnyDesk", "123 456 789")]),
                new(DiagnoseSchluessel.Geraet, "Gerät", [new("Rechnername", "PC-07")]),
                new(DiagnoseSchluessel.Windows, "Windows", [windows.Length > 0 ? new("Neustart ausstehend", windows) : new(Computerblatt.Liest, "")]),
                new(DiagnoseSchluessel.Leistung, "Leistung", [new("Laufwerk C", laufwerk), new("Datenträger", "SSD A, meldet OK"), new("Datenträger", "SSD B, meldet OK"), new("Datenträger", "SSD C, meldet Pred Fail")]),
            ];
            blatt.Zeigen(gruppen, hinweise: Systemzeile.Auffaelliges(gruppen));
            return [.. Enumerable.Range(0, 3).Select(i => liste.GetChild(i)!.Name!)];
        }
        const string platz = "100,0 von 200,0 GB frei (50%)", voll = "1,0 von 200,0 GB frei (1%)";
        Assert.Equal(["AnyDesk-Nummer, 123 456 789", "Computername, PC-07", "Zustand, wird geprüft …"], Kacheln("", platz));
        Assert.Equal("Zustand, Nichts auffällig", Kacheln("nein", platz)[2]);
        Assert.Equal("Zustand, Nicht alles prüfbar", Kacheln("nein", "nicht ermittelt")[2]);
        Assert.Equal("Zustand, Neustart steht aus", Kacheln("ja", platz)[2]);
        Assert.Equal("Zustand, Laufwerk C: nur 1 % frei", Kacheln("nein", voll)[2]);
        Assert.Equal("Zustand, 2 Auffälligkeiten", Kacheln("ja", voll)[2]);

        var angaben = Enumerable.Range(0, liste.GetChildCount()).Select(i => liste.GetChild(i)!.Name).ToList();
        Assert.Contains("Leistung, Datenträger: 2 melden OK: SSD A, SSD B", angaben);
        Assert.Contains("Leistung, Datenträger: SSD C, meldet Pred Fail", angaben);
        Assert.Contains("SSD A, meldet OK", blatt.AlsText(), StringComparison.Ordinal);
    });

    [Fact]
    public void BlasenStehenJeAufIhrerSeiteUndZeigenIhrenText() => Oberflaeche(() => {
        using var blasen = new Sprechblasen { Size = new Size(500, 300) };
        _ = blasen.Handle;
        blasen.Zeigen([new(false, "Muster, 09:00", "Der Drucker druckt nicht."), new(true, "Du, 09:05", "Welcher?")]);
        using var bild = new Bitmap(500, 300);
        blasen.DrawToBitmap(bild, new Rectangle(Point.Empty, bild.Size));
        var liste = blasen.AccessibilityObject;
        Assert.Equal((2, "Du, 09:05: Welcher?"), (liste.GetChildCount(), liste.GetChild(1)!.Name));
        var lage = Enumerable.Range(0, 2).Select(i => blasen.RectangleToClient(liste.GetChild(i)!.Bounds)).ToArray();
        Assert.Equal((0, 500), (lage[0].Left, lage[1].Right));
        Assert.All(lage, l => Assert.True(Bunt(bild, Rectangle.Inflate(l, -10, -6)) > 100));
        Assert.Equal("Ja\nZur Meldung: Drucker druckt nicht", SendHelp.Empfaenger.Infobereich.Antworthinweis("Drucker\r\ndruckt nicht", "Ja"));
    });

    [Fact]
    public void DasNeuesteStehtGanzImBildAuchWennDasFensterKleinerWird() => Oberflaeche(() => {
        using var fenster = new Form { ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0), ClientSize = new Size(763, 292) };
        var seite = new Panel { Dock = DockStyle.Fill };
        var blasen = new Sprechblasen { Size = new Size(763, 292), Anchor = Ui.AnchorAll };
        seite.Size = blasen.Size;
        seite.Controls.Add(blasen);
        fenster.Controls.Add(seite);
        fenster.Show();
        // Die letzte Nachricht passt erst in eine Zeile und braucht im schmaleren Fenster zwei.
        blasen.Zeigen([new(true, "a", "Eins"), new(false, "b", "Zwei"), new(true, "c", "Drei"),
            new(false, "d", "Danke. Hast du den Toner schon einmal herausgenommen und wieder eingesetzt?")]);
        seite.Visible = false;
        fenster.ClientSize = new Size(500, 197);
        seite.Visible = true;
        Application.DoEvents();
        Assert.Equal(blasen.Height, blasen.RectangleToClient(blasen.AccessibilityObject.GetChild(3)!.Bounds).Bottom);
    });

    private static IEnumerable<Control> Alle(Control c) => c.Controls.Cast<Control>().SelectMany(x => Alle(x).Prepend(x));

    /// <summary>So viele Bildpunkte unterscheiden sich vom Grund.</summary>
    private static int Bunt(Bitmap bild, Rectangle flaeche) {
        var grund = bild.GetPixel(flaeche.Left, flaeche.Top);
        return Enumerable.Range(flaeche.Top, flaeche.Height).Sum(y => Enumerable.Range(flaeche.Left, flaeche.Width).Count(x => bild.GetPixel(x, y) != grund));
    }

    private static void Oberflaeche(Action test) {
        Exception? fehler = null;
        var faden = new Thread(() => {
            try {
                test();
            } catch (Exception e) {
                fehler = e;
            }
        });
        faden.SetApartmentState(ApartmentState.STA);
        faden.Start();
        faden.Join();
        if (fehler is not null) {
            throw new InvalidOperationException(fehler.Message, fehler);
        }
    }

    [Theory]
    [InlineData("1234567890", true)]
    [InlineData("123 456 789", false)]
    [InlineData("123456789 --with-password", false)]
    [InlineData("١٢٣٤٥٦٧٨٩", false)]
    [InlineData("", false)]
    public void AnyDeskAdresseEntstehtNurAusZiffern(string id, bool erlaubt) =>
        Assert.Equal(erlaubt, new AnyDeskZiel("AnyDesk", id, null).Adresse() is not null);

    [Fact]
    public void EinstellungenLiegenVerschluesseltAb() {
        var ordner = Directory.CreateTempSubdirectory("sendhelp-empf-").FullName;
        try {
            var (pfad, e) = (Path.Combine(ordner, "neu", "empfaenger.dat"), new Einstellungen("https://hilfe.example.org", "geheim-123"));
            e.Speichern(pfad);
            Assert.Equal(e, Einstellungen.Laden(pfad));
            Assert.DoesNotContain("geheim-123", Encoding.UTF8.GetString(File.ReadAllBytes(pfad)), StringComparison.Ordinal);
            File.WriteAllText(pfad, "kaputt");
            Assert.Null(Einstellungen.Laden(pfad));
        } finally {
            Directory.Delete(ordner, recursive: true);
        }
    }

    [Fact]
    public void AutostartFolgtDerDateiUndDemTaskManager() {
        var wurzel = @"Software\SendHelp.Test." + Guid.NewGuid().ToString("N");
        const string freigabe = @"\Explorer\StartupApproved\Run";
        string? Eintrag() => (string?)Registry.GetValue(@"HKEY_CURRENT_USER\" + wurzel + @"\Run", "SendHelp", null);
        try {
            var alt = new Autostart(wurzel, @"C:\Alte Version\SendHelp.exe");
            alt.Nachziehen();
            Assert.False(alt.An); // Von selbst trägt sich niemand ein.
            alt.Setzen(true);
            Assert.True(alt.An);
            Assert.Equal(@"""C:\Alte Version\SendHelp.exe""", Eintrag());

            var neu = new Autostart(wurzel, @"C:\Neu\SendHelp.exe");
            neu.Nachziehen();
            Assert.Equal(@"""C:\Neu\SendHelp.exe""", Eintrag());

            // Die eingetragene gibt es noch, etwa weil sie installiert ist: Ein Start aus den Downloads ändert nichts.
            var da = $"\"{Environment.ProcessPath}\"";
            new Autostart(wurzel, Environment.ProcessPath!).Setzen(true);
            neu.Nachziehen();
            Assert.Equal(da, Eintrag());
            neu.Setzen(true);

            // So schaltet ihn der Task-Manager ab. Eine neue Version darf das nicht aufheben, das Menü schon.
            Registry.SetValue(@"HKEY_CURRENT_USER\" + wurzel + freigabe, "SendHelp", new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            alt.Nachziehen();
            Assert.False(alt.An);
            alt.Setzen(true);
            Assert.True(alt.An);
            alt.Setzen(false);
            Assert.False(alt.An);
            Assert.Null(Eintrag());
        } finally {
            Registry.CurrentUser.DeleteSubKeyTree(wurzel, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void InstallierteAppsZeigenNachDemUpdateDieNeueVersion() {
        var wurzel = @"Software\SendHelp.Test." + Guid.NewGuid().ToString("N");
        var app = $@"HKEY_CURRENT_USER\{wurzel}\Uninstall\{Installation.Eintrag}";
        try {
            Installation.VersionNachtragen(wurzel, @"C:\Programme\SendHelp\SendHelp.exe", "1.1.0");
            Assert.Null(Registry.CurrentUser.OpenSubKey(wurzel)); // Ohne Setup entsteht kein Eintrag.
            Registry.SetValue(app, "InstallLocation", @"C:\Programme\SendHelp\");
            Registry.SetValue(app, "DisplayVersion", "1.0.0");
            Installation.VersionNachtragen(wurzel, @"C:\Downloads\SendHelp.exe", "1.1.0");
            Assert.Equal("1.0.0", Registry.GetValue(app, "DisplayVersion", null));
            Installation.VersionNachtragen(wurzel, @"C:\Programme\SendHelp\SendHelp.exe", "1.1.0");
            Assert.Equal("1.1.0", Registry.GetValue(app, "DisplayVersion", null));
        } finally {
            Registry.CurrentUser.DeleteSubKeyTree(wurzel, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void TonUndSymbolSindGueltig() {
        using var ton = new SoundPlayer(new MemoryStream(Tonausgabe.Wav([(440, 0.05), (0, 0.05)])));
        ton.Load(); // Wirft bei einer kaputten Datei erst beim Abspielen, deshalb zusätzlich die Länge.
        Assert.Equal(44 + (int)(0.05 * 22050) * 2 * 2, Tonausgabe.Wav([(440, 0.05), (0, 0.05)]).Length);
        using var grund = Programmsymbol.Laden();
        using var ohne = SendHelp.Empfaenger.Infobereich.Bild(grund, 0, false);
        using var drei = SendHelp.Empfaenger.Infobereich.Bild(grund, 3, false);
        Assert.NotEqual(ohne.GetPixel(12, 20), drei.GetPixel(12, 20));
        Assert.Equal(Color.Firebrick.ToArgb(), drei.GetPixel(12, 20).ToArgb());
    }
}
