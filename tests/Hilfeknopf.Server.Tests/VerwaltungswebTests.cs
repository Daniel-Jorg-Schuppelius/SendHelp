using System.Net;
using System.Text;
using Hilfeknopf.Vertrag;
using Microsoft.Extensions.DependencyInjection;

namespace Hilfeknopf.Server.Tests;

/// <summary>Kundenakte, Zeiten, Suche, Verwaltung und Graphen in der Webübersicht.</summary>
public sealed partial class VerwaltungswebTests : Webtest {
    private const string Leistung = """
        {"gruppen":[{"schluessel":"windows","titel":"Windows","werte":[{"name":"Ausgabe","wert":"Windows 11 Pro, 64-Bit"},{"name":"Neustart ausstehend","wert":"ja"}]},
          {"schluessel":"leistung","titel":"Leistung","werte":[{"name":"Laufwerk C","wert":"9,0 von 100,0 GB frei (9%)"},{"name":"Laufwerk D","wert":"10,0 von 100,0 GB frei (10%)"},
            {"name":"Arbeitsspeicher","wert":"0,1 von 8,0 GB frei (1%)"}]},
          {"schluessel":"fernwartung","titel":"F","werte":[{"name":"AnyDesk","wert":"1 234 567 890"}]}]}
        """;

    private T Dienst<T>() where T : notnull => _dienst.Services.GetRequiredService<T>();

    private async Task<string> Text(string seite) => WebUtility.HtmlDecode(await _browser.GetStringAsync(seite));

    private async Task<string> Gesendet(string seite, string ziel, params (string, string)[] felder) {
        var antwort = await Absenden(_browser, seite, ziel, felder);
        Assert.Equal(HttpStatusCode.OK, antwort.StatusCode);
        return WebUtility.HtmlDecode(await antwort.Content.ReadAsStringAsync());
    }

    private string NeuerCode() {
        _dienst.Uhr.Jetzt += TimeSpan.FromSeconds(30); // Jeder Code gilt nur einmal.
        return Code();
    }

    [System.Text.RegularExpressions.GeneratedRegex("<code>([^<]+)</code>")]
    private static partial System.Text.RegularExpressions.Regex Einmaliges();

    [Fact]
    public async Task KundeWirdAngelegtUndBekommtCodesMitWaehlbarerDauer() {
        await Angemeldet();
        var alt = Einmaliges().Match(await Gesendet("/kunden", "/kunden", ("name", " Muster & Söhne "))).Groups[1].Value;
        await _dienst.Arbeitsplatz(alt);
        Assert.DoesNotContain(alt, await Text("/kunden"), StringComparison.Ordinal);
        Assert.Contains("gibt es schon", await Gesendet("/kunden", "/kunden", ("name", "Muster & Söhne")), StringComparison.Ordinal);
        Assert.Contains("Bitte einen Namen", await Gesendet("/kunden", "/kunden", ("name", "  ")), StringComparison.Ordinal);

        var neu = Einmaliges().Match(await Gesendet("/kunden/1/einstellungen", "/kunden/1/einstellungen?handler=Code", ("dauer", "1w"))).Groups[1].Value;
        await _dienst.Arbeitsplatz(neu, "PC-08");
        Assert.Contains("1h, 1d oder 1w", await Gesendet("/kunden/1/einstellungen", "/kunden/1/einstellungen?handler=Code", ("dauer", "9y")), StringComparison.Ordinal);
        var seite = await Text("/kunden/1/einstellungen");
        Assert.Contains($"{alt[..4]}-…", seite, StringComparison.Ordinal);
        Assert.Contains($"{neu[..4]}-…", seite, StringComparison.Ordinal);
        Assert.DoesNotContain(neu, seite, StringComparison.Ordinal);
        var id = _dienst.Zugaenge.Codes(1).Single(c => c.Anfang == alt[..4]).Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Absenden(_browser, "/kunden/1/einstellungen", "/kunden/1/einstellungen?handler=CodeBeenden", ("code", id));
        await Assert.ThrowsAsync<HttpRequestException>(() => _dienst.Arbeitsplatz(alt, "PC-09"));
        await _dienst.Arbeitsplatz(neu, "PC-10");
        Assert.Equal(HttpStatusCode.NotFound, (await _browser.GetAsync("/kunden/2")).StatusCode);
    }

    [Fact]
    public async Task MailadresseWirdZumLinkInListeUndMeldung() {
        var platz = await _dienst.Arbeitsplatz(_dienst.Zugaenge.KundeAnlegen("Mailkunde"));
        var meldung = _dienst.Meldung() with { Mail = "anna@example.org" };
        (await platz.Melden(meldung)).EnsureSuccessStatusCode();
        await Angemeldet();
        foreach (var seite in new[] { "/meldungen", $"/meldung/{meldung.Id}" }) {
            Assert.Contains("href=\"mailto:anna@example.org?subject=Deine%20Meldung%20", await _browser.GetStringAsync(seite), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task KundenakteZeigtKontaktNotizenUndAuffaelligeComputer() {
        var (platz, id) = await Meldung(diagnose: Leistung);
        await Angemeldet();
        await Absenden(_browser, "/kunden/1", "/kunden/1?handler=Kontakt", ("ansprechpartner", "Frau <b>"), ("telefon", "0331 1234"), ("notiz", "Server im Keller"));
        await Absenden(_browser, "/kunden/1/einstellungen", "/kunden/1/einstellungen?handler=Alarm", ("ansage", "4711"), ("nachts", "true"));
        var roh = await _browser.GetStringAsync("/kunden/1");
        Assert.DoesNotContain("Frau <b>", roh, StringComparison.Ordinal);
        Assert.Contains("href=\"tel:03311234\"", roh, StringComparison.Ordinal);
        Assert.Contains("href=\"anydesk:1234567890\"", roh, StringComparison.Ordinal);
        var akte = WebUtility.HtmlDecode(roh);
        foreach (var teil in new[] { "Server im Keller", "Windows 11 Pro", "Laufwerk C: nur 9 % frei", "Neustart steht aus", "Outlook" }) {
            Assert.Contains(teil, akte, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("Laufwerk D: nur", akte, StringComparison.Ordinal);
        Assert.DoesNotContain("Arbeitsspeicher: nur", akte, StringComparison.Ordinal);
        Assert.Equal(("4711", true), (Dienst<Kunden>().Lesen(1)!.Ansage, Dienst<Kunden>().Lesen(1)!.Nachts));

        // Nichts davon erreicht den Kunden oder den Empfänger.
        await Absenden(_browser, $"/meldung/{id}", $"/meldung/{id}?handler=Abschliessen", ("notiz", "GEHEIMNOTIZ"));
        Assert.Contains("GEHEIMNOTIZ", await Text($"/meldung/{id}"), StringComparison.Ordinal);
        Assert.DoesNotContain("GEHEIMNOTIZ", await platz.GetStringAsync($"/api/v1/meldungen/{id}"), StringComparison.Ordinal);
        Assert.DoesNotContain("GEHEIMNOTIZ", await _dienst.Empfaenger().GetStringAsync("/api/v1/betreuer/meldungen?seit=0"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task KundeVerschwindetErstMitFrischemEinmalcode() {
        var (platz, _) = await Meldung();
        Dienst<Zeiten>().Eintragen(1, null, new DateOnly(2027, 1, 11), 75, null);
        await Angemeldet();
        const string seite = "/loeschen/kunde/1";
        var text = await Text(seite);
        Assert.Contains("Meldungen: 1, davon 1 offen", text, StringComparison.Ordinal);
        Assert.Contains("1:15 Std.", text, StringComparison.Ordinal);
        // Der Code von der Anmeldung ist verbraucht.
        Assert.Contains("Einmalcode stimmt nicht", await Gesendet(seite, seite, ("name", "Muster & Söhne"), ("code", Code())), StringComparison.Ordinal);
        // Unter der Nummer steht inzwischen womöglich ein anderer Kunde.
        Assert.Equal(HttpStatusCode.NotFound, (await Absenden(_browser, seite, seite, ("name", "Anderer"), ("code", NeuerCode()))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await platz.GetAsync("/api/v1/info")).StatusCode);

        var ok = await Absenden(_browser, seite, seite, ("name", "Muster & Söhne"), ("code", Code()));
        Assert.Equal("/kunden", ok.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await platz.GetAsync("/api/v1/info")).StatusCode);
        Assert.Empty(Dienst<Kunden>().Liste());
        Assert.Empty(Dienst<Zeiten>().Monat(new DateOnly(2027, 1, 1)));
    }

    [Fact]
    public async Task PcLaesstSichSperrenUndMitEinmalcodeLoeschen() {
        _dienst.Zugaenge.GeraetAnmelden(_dienst.Zugaenge.KundeAnlegen("Muster"), "PC-LAGER");
        await Angemeldet();
        const string einstellungen = "/kunden/1/einstellungen";
        Assert.Contains("1 PC damit eingerichtet", await Text(einstellungen), StringComparison.Ordinal);
        var gesperrt = await Absenden(_browser, einstellungen, einstellungen + "?handler=PcSperren", ("pc", "1"), ("sperren", "true"));
        Assert.EndsWith("#pcs", gesperrt.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.True(Assert.Single(_dienst.Zugaenge.Geraete(1)).Gesperrt);
        Assert.Contains("Freigeben", await Text(einstellungen), StringComparison.Ordinal);

        const string seite = "/loeschen/pc/1";
        Assert.Equal(HttpStatusCode.OK, (await Absenden(_browser, seite, seite, ("name", "PC-LAGER (Muster)"), ("code", "000000"))).StatusCode);
        Assert.Single(_dienst.Zugaenge.Geraete(1));
        var ok = await Absenden(_browser, seite, seite, ("name", "PC-LAGER (Muster)"), ("code", NeuerCode()));
        Assert.Equal(einstellungen, ok.Headers.Location!.OriginalString);
        Assert.Empty(_dienst.Zugaenge.Geraete(1));
    }

    [Fact]
    public async Task ComputerLoeschenLaesstDieErfassteZeitStehen() {
        var (_, id) = await Meldung();
        await Angemeldet();
        await Absenden(_browser, $"/meldung/{id}", $"/meldung/{id}?handler=Zeit", ("minuten", "20"), ("tag", "2027-01-11"), ("wofuer", "Outlook"));
        const string seite = "/loeschen/computer/1";
        var ok = await Absenden(_browser, seite, seite, ("name", "PC-07, anna (Muster & Söhne)"), ("code", NeuerCode()));
        Assert.Equal("/kunden/1", ok.Headers.Location!.OriginalString);
        Assert.Empty(_dienst.Zugaenge.Arbeitsplaetze());
        var zeit = Assert.Single(Dienst<Zeiten>().Monat(new DateOnly(2027, 1, 1)));
        Assert.Equal((null, 20, "Outlook"), (zeit.MeldungId, zeit.Minuten, zeit.Wofuer));
        Assert.Equal(HttpStatusCode.NotFound, (await _browser.GetAsync("/loeschen/anderes/1")).StatusCode);
    }

    [Fact]
    public async Task ZuVieleFalscheEinmalcodesSperrenAuchDasLoeschen() {
        await Meldung();
        await Angemeldet();
        const string seite = "/loeschen/kunde/1";
        for (var i = 0; i < Web.Anmeldebremse.Versuche; i++) {
            await Gesendet(seite, seite, ("name", "Muster & Söhne"), ("code", "000000"));
        }
        Assert.Contains("Zu viele Fehlversuche", await Gesendet(seite, seite, ("name", "Muster & Söhne"), ("code", NeuerCode())), StringComparison.Ordinal);
        Assert.Single(Dienst<Kunden>().Liste());
    }

    [Theory]
    [InlineData("0", "2027-01-11")]
    [InlineData("1441", "2027-01-11")]
    [InlineData("viel", "2027-01-11")]
    [InlineData("10", "2027-01-12")]
    [InlineData("10", "2025-12-31")]
    [InlineData("10", "gestern")]
    public async Task UnsinnigeZeitenWerdenNichtGespeichert(string minuten, string tag) {
        var (_, id) = await Meldung();
        await Angemeldet();
        foreach (var seite in new[] { $"/meldung/{id}", "/kunden/1" }) {
            Assert.Contains("role=\"alert\"", await Gesendet(seite, seite + "?handler=Zeit", ("minuten", minuten), ("tag", tag)), StringComparison.Ordinal);
        }
        Assert.Contains("0:00 Std.", await Text("/kunden/1"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ZeitenlisteJeKundeOeffnetInExcelOhneFormelnAuszufuehren() {
        _dienst.Zugaenge.KundeAnlegen("Muster");
        _dienst.Zugaenge.KundeAnlegen("Andere");
        var zeiten = Dienst<Zeiten>();
        zeiten.Eintragen(1, null, new DateOnly(2027, 1, 31), 90, "=HYPERLINK(\"x\")");
        zeiten.Eintragen(1, null, new DateOnly(2027, 1, 1), 5, "Tür; Kabel");
        zeiten.Eintragen(2, null, new DateOnly(2027, 1, 2), 10, null);
        zeiten.Eintragen(1, null, new DateOnly(2027, 2, 1), 60, "Februar");
        await Angemeldet();
        var antwort = await _browser.GetAsync("/zeiten.csv?monat=2027-01&kunde=1");
        Assert.Equal("zeiten-2027-01.csv", antwort.Content.Headers.ContentDisposition!.FileName);
        var daten = await antwort.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), daten[..3]);
        Assert.Equal("""
            Datum;Kunde;Minuten;Stunden;Wofür
            01.01.2027;"Muster";5;0,08;"Tür; Kabel"
            31.01.2027;"Muster";90;1,50;"'=HYPERLINK(""x"")"

            """.ReplaceLineEndings("\r\n"), Encoding.UTF8.GetString(daten[3..]));
        Assert.Contains("\"Andere\"", await _browser.GetStringAsync("/zeiten.csv?monat=2027-01"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await _browser.GetAsync("/zeiten.csv?monat=quatsch")).StatusCode);

        Assert.Contains("1:45 Std.", await Text("/zeiten"), StringComparison.Ordinal);
        await Absenden(_browser, "/zeiten", "/zeiten?handler=Loeschen", ("id", "1"), ("monat", "2027-01"));
        Assert.Contains("0:15 Std.", await Text("/zeiten?monat=2027-01"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SucheFindetAuchNotizenUndHinterlaesstNichtsInDerAdresse() {
        var (platz, id) = await Meldung("ÄRGER mit dem Drucker 100%");
        (await platz.Melden(_dienst.Meldung(text: "Maus klemmt"))).EnsureSuccessStatusCode();
        await Angemeldet();
        await Absenden(_browser, $"/meldung/{id}", $"/meldung/{id}", ("status", "Erledigt"));
        await Absenden(_browser, $"/meldung/{id}", $"/meldung/{id}?handler=Abschliessen", ("notiz", "Treiber getauscht"));
        async Task<string> Suchen(string wort) {
            var weiter = await Absenden(_browser, "/meldungen", "/meldungen", ("suche", wort));
            Assert.Equal("/meldungen?gesucht=True", weiter.Headers.Location!.OriginalString);
            return await Text(weiter.Headers.Location.OriginalString);
        }
        foreach (var wort in new[] { "ärger", "treiber DRUCKER", "söhne ärger", "100%", "pc-07 anna ärger" }) {
            var treffer = await Suchen(wort);
            Assert.Contains("1 Treffer", treffer, StringComparison.Ordinal);
            Assert.Contains("Drucker 100%", treffer, StringComparison.Ordinal);
        }
        Assert.Contains("0 Treffer", await Suchen("1_0%"), StringComparison.Ordinal);
        Assert.Contains("2 Treffer", await Suchen("muster"), StringComparison.Ordinal);
        // Zurück aus der Meldung steht die Suche noch da.
        Assert.Contains("„muster“", await Text("/meldungen?gesucht=true"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmpfaengerBrauchtEinenEinmalcodeUndLaesstSichSperrenUndLoeschen() {
        await Angemeldet();
        const string neu = "/verwaltung?handler=Empfaenger";
        Assert.Contains("Einmalcode stimmt nicht", await Gesendet("/verwaltung", neu, ("name", "Büro"), ("code", "123456")), StringComparison.Ordinal);
        Assert.Empty(_dienst.Zugaenge.Empfaenger());
        var schluessel = Einmaliges().Match(await Gesendet("/verwaltung", neu, ("name", "Büro"), ("code", NeuerCode()))).Groups[1].Value;
        var empfaenger = _dienst.MitSchluessel(schluessel);
        async Task<HttpStatusCode> Abruf() => (await empfaenger.GetAsync("/api/v1/betreuer/meldungen?seit=0")).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await Abruf());
        await Absenden(_browser, "/verwaltung", "/verwaltung?handler=Sperren", ("name", "Büro"), ("sperren", "true"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Abruf());
        await Absenden(_browser, "/verwaltung", "/verwaltung?handler=Sperren", ("name", "Büro"), ("sperren", "false"));
        Assert.Equal(HttpStatusCode.OK, await Abruf());
        await Absenden(_browser, "/loeschen/empfaenger/1", "/loeschen/empfaenger/1", ("name", "Büro"), ("code", NeuerCode()));
        Assert.Equal(HttpStatusCode.Unauthorized, await Abruf());
        Assert.Empty(_dienst.Zugaenge.Empfaenger());
    }

    [Fact]
    public async Task BetriebZeigtWasFehlt() {
        var betrieb = Dienst<Betrieb>();
        bool? Gut(string name) => betrieb.Pruefen().Single(p => p.Name == name).Gut;
        await Angemeldet();
        Assert.Equal((false, false, false, null), (Gut("Empfänger"), Gut("Anruf"), Gut("E-Mail"), Gut("Sicherung")));
        Assert.Contains("Keiner eingerichtet", await Text("/"), StringComparison.Ordinal);
        await _dienst.Empfaenger().Liste();
        Assert.True(Gut("Empfänger"));
        _dienst.Uhr.Jetzt += TimeSpan.FromMinutes(1);
        Assert.False(Gut("Empfänger"));

        var datei = Path.Combine(Path.GetDirectoryName(_dienst.Datenbankpfad)!, "letzte-sicherung");
        await File.WriteAllTextAsync(datei, "");
        File.SetLastWriteTimeUtc(datei, _dienst.Uhr.Jetzt.UtcDateTime.AddHours(-33));
        Assert.True(Gut("Sicherung"));
        File.SetLastWriteTimeUtc(datei, _dienst.Uhr.Jetzt.UtcDateTime.AddHours(-35));
        Assert.False(Gut("Sicherung"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Absenden(_browser, "/verwaltung", "/verwaltung?handler=Testen", ("art", "anderes"))).StatusCode);
    }

    [Fact]
    public async Task GraphenZaehlenInOrtszeitUndReaktionenNurInDerServicezeit() {
        // Sonntag, 23:30 Uhr in UTC, in Berlin schon Montag.
        _dienst.Uhr.Jetzt = new DateTimeOffset(2027, 1, 10, 23, 30, 0, TimeSpan.Zero);
        var (platz, nachts) = await Meldung();
        var empfaenger = _dienst.Empfaenger();
        async Task Reagieren(Guid id, int minuten) {
            _dienst.Uhr.Jetzt += TimeSpan.FromMinutes(minuten);
            (await empfaenger.Setzen(id, MeldungsStatus.Gesehen)).EnsureSuccessStatusCode();
        }
        await Reagieren(nachts, 500);
        _dienst.Uhr.Jetzt = new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero);
        foreach (var minuten in new[] { 4, 11 }) {
            var m = _dienst.Meldung();
            (await platz.Melden(m)).EnsureSuccessStatusCode();
            await Reagieren(m.Id, minuten);
        }
        Dienst<Zeiten>().Eintragen(1, null, new DateOnly(2027, 1, 11), 75, null);
        Dienst<Zeiten>().Eintragen(1, null, new DateOnly(2026, 7, 31), 60, null); // Älter als sechs Monate.

        var zahlen = Dienst<Statistik>().Rechnen();
        Assert.Equal(12, zahlen.Meldungen.Count);
        Assert.Equal(("2", 3), (zahlen.Meldungen[^1].Name, zahlen.Meldungen[^1].Wert));
        Assert.Equal(3, zahlen.Meldungen.Sum(p => p.Wert));
        Assert.Equal(new Monatswerte(3, 8, 75), zahlen.Monat); // 7,5 gerundet
        Assert.Equal(new Monatswerte(0, null, 0), zahlen.Vormonat);
        Assert.Equal(("Muster & Söhne", 75, "/kunden/1"), (zahlen.MeisteZeit!.Name, zahlen.MeisteZeit.Wert, zahlen.MeisteZeit.Ziel));
        Assert.Equal(("Jan", 75), (zahlen.Minuten[^1].Name, zahlen.Minuten[^1].Wert));
        Assert.Equal(75, zahlen.Minuten.Sum(p => p.Wert));

        _dienst.Uhr.Jetzt += TimeSpan.FromDays(7 * 11);
        Assert.Equal(3, Dienst<Statistik>().Rechnen().Meldungen[0].Wert);
        _dienst.Uhr.Jetzt += TimeSpan.FromDays(7);
        Assert.Empty(Dienst<Statistik>().Rechnen().JeKunde);
    }

    [Fact]
    public async Task VormonatZaehltNurBisZumSelbenTag() {
        _dienst.Uhr.Jetzt = new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero);
        var (platz, _) = await Meldung();
        foreach (var (tag, minuten) in new[] { (11, 10), (12, 100) }) {
            _dienst.Uhr.Jetzt = new DateTimeOffset(2027, 1, tag, 9, 0, 0, TimeSpan.Zero);
            (await platz.Melden(_dienst.Meldung())).EnsureSuccessStatusCode();
            Dienst<Zeiten>().Eintragen(1, null, new DateOnly(2027, 1, tag), minuten, null);
        }
        _dienst.Uhr.Jetzt = new DateTimeOffset(2027, 2, 11, 9, 0, 0, TimeSpan.Zero);
        var zahlen = Dienst<Statistik>().Rechnen();
        Assert.Equal((2, 10), (zahlen.Vormonat.Meldungen, zahlen.Vormonat.Minuten));
        Assert.Equal((0, 0), (zahlen.Monat.Meldungen, zahlen.Monat.Minuten));
        _dienst.Uhr.Jetzt = new DateTimeOffset(2027, 3, 31, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2027, 2, 28), Dienst<Statistik>().Rechnen().VormonatBis);
    }

    [Fact]
    public async Task OffenesStehtInDerReihenfolgeInDerEsDranIst() {
        var (platz, stoert) = await Meldung("Frueh");
        async Task<Guid> Neu(string text, Dringlichkeit d, int minuten) {
            _dienst.Uhr.Jetzt += TimeSpan.FromMinutes(minuten);
            var m = _dienst.Meldung(text: text) with { Dringlichkeit = d };
            (await platz.Melden(m)).EnsureSuccessStatusCode();
            return m.Id;
        }
        var spaeter = await Neu("Spaeter", Dringlichkeit.Stoert, 5);
        var dringend = await Neu("Dringend", Dringlichkeit.Arbeitsunfaehig, 5);
        var gesehen = await Neu("Gesehen", Dringlichkeit.Arbeitsunfaehig, 5);
        var zugesagt = await Neu("Zugesagt", Dringlichkeit.Frage, 5);
        await Angemeldet();
        await Absenden(_browser, $"/meldung/{zugesagt}", $"/meldung/{zugesagt}", ("wann", "15"));
        // Der Knopf in der Liste führt dorthin zurück, wo er stand, aber nie auf fremde Seiten.
        Assert.Equal("/meldungen?kunde=1", (await Absenden(_browser, "/meldungen?kunde=1", "/?handler=Gesehen", ("id", $"{gesehen}"), ("zurueck", "/meldungen?kunde=1"))).Headers.Location!.OriginalString);
        Assert.Equal("/", (await Absenden(_browser, "/", "/?handler=Gesehen", ("id", $"{gesehen}"), ("zurueck", "https://boese.example"))).Headers.Location!.OriginalString);
        Assert.Equal("/", (await Absenden(_browser, "/", "/?handler=Gesehen", ("id", $"{Guid.NewGuid()}"))).Headers.Location!.OriginalString);

        Guid[] Reihe() => [.. Dienst<Meldungen>().Liste(nurOffene: true).Select(z => z.Meldung.Id)];
        Assert.Equal([dringend, stoert, spaeter, gesehen, zugesagt], Reihe());
        _dienst.Uhr.Jetzt += TimeSpan.FromMinutes(39);
        Assert.Equal([zugesagt, dringend, stoert, spaeter, gesehen], Reihe());
        var seite = await Text("/");
        Assert.Contains("5 offen", seite, StringComparison.Ordinal);
        Assert.Contains("1 Rückruf überfällig", seite, StringComparison.Ordinal);
        Assert.Contains("seit 24 Min. überfällig", seite, StringComparison.Ordinal);
        Assert.Contains("wartet seit 49 Min.", seite, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AbschliessenSpeichertNotizUndZeitInEinemSchritt() {
        var (platz, id) = await Meldung();
        await Angemeldet();
        var seite = $"/meldung/{id}";
        const string ziel = "?handler=Abschliessen";
        foreach (var minuten in new[] { "0", "1441", "viel", "-5" }) {
            var text = await Gesendet(seite, seite + ziel, ("notiz", "Bleibt stehen"), ("minuten", minuten), ("erledigt", "true"));
            Assert.Contains("role=\"alert\"", text, StringComparison.Ordinal);
            Assert.Contains("Bleibt stehen", text, StringComparison.Ordinal);
        }
        // Bei einem Fehler ist nichts davon geschehen.
        Assert.Equal((MeldungsStatus.Angekommen, null), ((await platz.Auskunft(id)).Status, Dienst<Meldungen>().Einzelheiten(id)!.Notiz));
        Assert.Empty(Dienst<Zeiten>().ZurMeldung(id));

        await Absenden(_browser, seite, seite + ziel, ("notiz", "Treiber getauscht"), ("minuten", ""), ("erledigt", "false"));
        Assert.Equal(MeldungsStatus.Angekommen, (await platz.Auskunft(id)).Status);
        await Absenden(_browser, seite, seite + ziel, ("notiz", "Treiber getauscht"), ("minuten", "45"), ("hinweis", "Läuft wieder"), ("erledigt", "true"));
        var auskunft = await platz.Auskunft(id);
        Assert.Equal((MeldungsStatus.Erledigt, "Läuft wieder"), (auskunft.Status, auskunft.Hinweis));
        Assert.Equal((45, new DateOnly(2027, 1, 11)), Dienst<Zeiten>().ZurMeldung(id).Select(z => (z.Minuten, z.Tag)).Single());
        Assert.Contains("Notiz: Treiber getauscht", await Text("/kunden/1"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("15", "2027-01-15T10:15")]
    [InlineData("60", "2027-01-15T11:00")]
    [InlineData("morgen", "2027-01-18T08:00")] // Freitag: Der nächste Tag mit Service ist Montag.
    public async Task RueckrufLaesstSichMitEinemKlickZusagen(string wann, string utc) {
        var (platz, id) = await Meldung();
        _dienst.Uhr.Jetzt = new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.Zero);
        await Angemeldet();
        var seite = $"/meldung/{id}";
        Assert.Contains("Montag 9:00", await Text(seite), StringComparison.Ordinal);
        await Absenden(_browser, seite, seite, ("wann", wann), ("rueckrufUm", "2027-01-20T10:00"), ("hinweis", "Bis dann"));
        var auskunft = await platz.Auskunft(id);
        Assert.Equal((MeldungsStatus.Rueckruf, DateTime.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), "Bis dann"),
            (auskunft.Status, auskunft.RueckrufUm, auskunft.Hinweis));
    }

    [Fact]
    public async Task MeldungZeigtWasDerselbeComputerSchonHatte() {
        var code = _dienst.Zugaenge.KundeAnlegen("Muster");
        var platz = await _dienst.Arbeitsplatz(code);
        var andererPc = await _dienst.Arbeitsplatz(code, "PC-08");
        var fremd = await _dienst.Arbeitsplatz(_dienst.Zugaenge.KundeAnlegen("Fremd")); // Heißt auch PC-07.
        foreach (var (wer, text) in new[] { (platz, "Drucker klemmt"), (andererPc, "Maus klemmt"), (fremd, "Tastatur klemmt") }) {
            (await wer.Melden(_dienst.Meldung(text: text))).EnsureSuccessStatusCode();
        }
        var m = _dienst.Meldung(text: "Outlook hängt");
        (await platz.Melden(m)).EnsureSuccessStatusCode();
        await Angemeldet();
        var seite = await Text($"/meldung/{m.Id}");
        seite = seite[seite.IndexOf("Sonst an diesem Computer", StringComparison.Ordinal)..]; // Links steht alles Offene.
        Assert.Contains("Drucker klemmt", seite, StringComparison.Ordinal);
        Assert.DoesNotContain("Maus klemmt", seite, StringComparison.Ordinal);
        Assert.DoesNotContain("Tastatur klemmt", seite, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WocheImGraphenFuehrtZuIhrenMeldungen() {
        // Sonntag, 22:59 und 23:01 Uhr in UTC: in Berlin Sonntag und Montag.
        _dienst.Uhr.Jetzt = new DateTimeOffset(2027, 1, 10, 22, 59, 0, TimeSpan.Zero);
        var (platz, _) = await Meldung("Vorige Woche");
        _dienst.Uhr.Jetzt += TimeSpan.FromMinutes(2);
        (await platz.Melden(_dienst.Meldung(text: "Diese Woche") with { Dringlichkeit = Dringlichkeit.Arbeitsunfaehig })).EnsureSuccessStatusCode();
        await Angemeldet();
        var start = await _browser.GetStringAsync("/auswertung");
        const string ziel = "/meldungen?alle=true&amp;woche=2027-01-11";
        Assert.Contains($"href=\"{ziel}\" aria-label=\"KW 2 ab 11.01.: 1, davon 1 dringend\"", start, StringComparison.Ordinal);
        var woche = await Text(WebUtility.HtmlDecode(ziel));
        Assert.Contains("Diese Woche", woche, StringComparison.Ordinal);
        Assert.DoesNotContain("Vorige Woche", woche, StringComparison.Ordinal);
        foreach (var falsch in new[] { "quatsch", "9999-12-31", "0001-01-01" }) {
            Assert.Equal(HttpStatusCode.NotFound, (await _browser.GetAsync($"/meldungen?woche={falsch}")).StatusCode);
        }
    }

    [Fact]
    public async Task VieleKundenWerdenImGraphenZusammengefasst() {
        for (var i = 1; i <= 9; i++) {
            var platz = await _dienst.Arbeitsplatz(_dienst.Zugaenge.KundeAnlegen($"Kunde {i}"));
            for (var n = 0; n < (i == 9 ? 2 : 1); n++) {
                (await platz.Melden(_dienst.Meldung())).EnsureSuccessStatusCode();
            }
        }
        var kunden = Dienst<Statistik>().Rechnen().JeKunde;
        Assert.Equal((7, "Kunde 9", "Weitere", 3), (kunden.Count, kunden[0].Name, kunden[^1].Name, kunden[^1].Wert));
        await Angemeldet();
        var seite = await _browser.GetStringAsync("/auswertung");
        Assert.Contains("aria-label=\"Meldungen je Kalenderwoche.", seite, StringComparison.Ordinal);
        Assert.DoesNotContain("style=", seite, StringComparison.Ordinal); // Die Sicherheitsregeln der Seite ließen es nicht zu.
    }
}
