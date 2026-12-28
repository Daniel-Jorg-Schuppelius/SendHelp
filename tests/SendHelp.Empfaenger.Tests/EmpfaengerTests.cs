using System.Drawing;
using System.Media;
using System.Net;
using System.Text;
using System.Text.Json;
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
        using var platz = await server.Arbeitsplatz(server.Zugaenge.KundeAnlegen("Muster GmbH"));
        var m = server.Meldung(Dringlichkeit.Arbeitsunfaehig) with {
            Diagnose = JsonSerializer.SerializeToElement(new Vertrag.Diagnose([new(DiagnoseSchluessel.Fernwartung, "Fernwartung",
                [new("AnyDesk", "1 234 567 890"), new("AnyDesk, Alias", "pc7@ad"), new("Böse", "123 456 789 & calc")])]), JsonSerializerOptions.Web),
        };
        await platz.Melden(m);

        using var dienst = new Betreuerdienst(server.CreateClient(), server.Zugaenge.EmpfaengerAnlegen("Büro"));
        var liste = new Meldungsliste();
        Assert.True(liste.Uebernehmen(await dienst.SeitAsync(0)));
        var ziel = Assert.Single(Assert.Single(liste.Offene).AnyDesk);
        Assert.Equal(("1 234 567 890", "anydesk:1234567890"), (ziel.LesbareId(), ziel.Adresse()));

        liste.Uebernehmen(await dienst.SetzenAsync(m.Id, new StatusAenderung(MeldungsStatus.Erledigt, null, "Neustart half.")));
        Assert.Empty(liste.Offene);
        Assert.Equal("Neustart half.", (await platz.Auskunft(m.Id)).Hinweis);
        Assert.Equal(HttpStatusCode.Conflict, (await Assert.ThrowsAsync<Empfaenger.DienstFehler>(
            () => dienst.SetzenAsync(m.Id, new StatusAenderung(MeldungsStatus.Gesehen, null, null)))).Status);

        server.Zugaenge.EmpfaengerSperren("Büro");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Assert.ThrowsAsync<Empfaenger.DienstFehler>(() => dienst.SeitAsync(0))).Status);
    }

    [Fact]
    public async Task ChattetUndLiestComputerGegenDenEchtenDienst() {
        using var server = new Testdienst();
        using var platz = await server.Arbeitsplatz(server.Zugaenge.KundeAnlegen("Muster GmbH"));
        var m = server.Meldung();
        await platz.Melden(m);
        using var dienst = new Betreuerdienst(server.CreateClient(), server.Zugaenge.EmpfaengerAnlegen("Büro"));
        var danach = await dienst.SchreibenAsync(m.Id, new NeueNachricht(Guid.NewGuid(), "Welcher Drucker?"));
        Assert.Equal([false, true], Gespraechsverlauf.Zeilen(danach).Select(z => z.Selbst));
        Assert.EndsWith(", noch nicht beim Kunden", Gespraechsverlauf.Zeilen(danach)[1].Kopf, StringComparison.Ordinal);
        Assert.Equal("PC-07", (await dienst.ComputerAsync(m.Id)).Rechner);
        Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<Empfaenger.DienstFehler>(() => dienst.BildAsync(m.Id))).Status);
        await dienst.SetzenAsync(m.Id, new StatusAenderung(MeldungsStatus.Erledigt, null, null));
        Assert.Equal("Die Meldung ist schon erledigt.",
            (await Assert.ThrowsAsync<Empfaenger.DienstFehler>(() => dienst.SchreibenAsync(m.Id, new NeueNachricht(Guid.NewGuid(), "Noch da?")))).Message);
    }

    [Fact]
    public void ChatBehaeltEntwuerfeJeMeldungUndEndetMitIhr() => Oberflaeche(() => {
        var (a, b) = (Neu(Dringlichkeit.Frage) with { Gespraech = [] }, Neu(Dringlichkeit.Stoert) with { Gespraech = [] });
        using var chat = new ChatSeite((_, _) => Task.FromResult<string?>(null), _ => Task.FromResult<string?>(null));
        var eingabe = chat.Controls.OfType<ThemedTextBox>().Single();
        chat.Oeffnen(a);
        eingabe.Text = "Für a";
        chat.Oeffnen(b);
        Assert.Equal("", eingabe.Text);
        eingabe.Text = "Für b";
        chat.Oeffnen(a);
        Assert.Equal("Für a", eingabe.Text);
        chat.Aktualisieren([a with { AntwortUm = Jetzt }, b]);
        Assert.Equal("Für a", eingabe.Text);
        chat.Aktualisieren([a]); // b ist erledigt, sein Entwurf auch.
        chat.Oeffnen(b);
        Assert.Equal("", eingabe.Text);
        chat.Aktualisieren([a]);
        Assert.NotSame(eingabe, chat.Eingabe); // Niemand kann mehr schreiben.
        Assert.False(ChatSeite.Moeglich(Neu(Dringlichkeit.Frage)));
    });

    [Fact]
    public void GespraecheZeigenZuWelcherMeldungSieGehoeren() => Oberflaeche(() => {
        Gespraechszeile Nachricht(int minute) => new(new Nachricht(1, Jetzt.AddMinutes(minute), false, "?"), null);
        var alt = Neu(Dringlichkeit.Frage) with { Gespraech = [Nachricht(9)], Text = "Alt" };
        var neuer = Neu(Dringlichkeit.Frage, minute: 5) with { Gespraech = [], Text = "Neuer", Rechner = "PC-07" };
        var antwort = Neu(Dringlichkeit.Frage) with { Gespraech = [Nachricht(1)], AntwortUm = Jetzt.AddMinutes(2), Text = "Antwort" };
        BetreuerMeldung[] offene = [neuer, Neu(Dringlichkeit.Stoert), alt, antwort]; // Die zweite ist selbst notiert.
        Assert.Equal(["Antwort", "Alt", "Neuer"], ChatSeite.Gespraeche(offene).Select(m => m.Text));
        Assert.StartsWith("Chat zur Meldung 1234, PC-07, eingegangen ", ChatSeite.Kopfzeile(neuer), StringComparison.Ordinal);
        Assert.StartsWith("Chat zur Meldung 1234, eingegangen ", ChatSeite.Kopfzeile(alt), StringComparison.Ordinal);
        Assert.Equal("Ja\nZur Meldung: Drucker druckt nicht", SendHelp.Empfaenger.Infobereich.Antworthinweis("Drucker\r\ndruckt nicht", "Ja"));

        using var chat = new ChatSeite((_, _) => Task.FromResult<string?>(null), _ => Task.FromResult<string?>(null));
        chat.Aktualisieren(offene);
        Assert.Null(chat.MeldungId); // Von selbst öffnet sich nichts.
        var liste = chat.Controls.OfType<CardPanel>().SelectMany(c => c.Controls.OfType<Gespraechsliste>()).Single();
        _ = liste.Handle;
        liste.SelectedIndex = 2;
        Assert.Equal(neuer.Id, chat.MeldungId);
        // Rutscht das Gespräch nach oben, bleibt es gewählt, und der neue Stand wechselt nichts.
        chat.Aktualisieren([neuer with { AntwortUm = Jetzt.AddMinutes(20), Gespraech = [Nachricht(20)] }, alt, antwort]);
        Assert.Equal((neuer.Id, 0), (chat.MeldungId!.Value, liste.SelectedIndex));
        chat.Aktualisieren([alt, antwort]);
        Assert.Equal((neuer.Id, -1), (chat.MeldungId!.Value, liste.SelectedIndex));
        chat.Oeffnen(alt);
        Assert.Equal(1, liste.SelectedIndex);

        // Jede Zeile zeigt ihren Text, nicht nur die oberste.
        using var bild = new Bitmap(liste.Width, liste.Height);
        liste.DrawToBitmap(bild, new Rectangle(Point.Empty, bild.Size));
        for (var i = 0; i < liste.Items.Count; i++) {
            var zeile = Rectangle.Inflate(liste.GetItemRectangle(i), -2, -2);
            var grund = bild.GetPixel(zeile.Left, zeile.Top);
            var bunt = Enumerable.Range(zeile.Top, zeile.Height).Sum(y => Enumerable.Range(zeile.Left, zeile.Width).Count(x => bild.GetPixel(x, y) != grund));
            Assert.True(bunt > 100, $"Zeile {i} ist leer.");
        }
    });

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
