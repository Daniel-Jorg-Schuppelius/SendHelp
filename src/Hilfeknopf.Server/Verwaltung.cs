using Hilfeknopf.Server.Alarm;

namespace Hilfeknopf.Server;

/// <summary>Befehle auf der Kommandozeile. Fast alles davon kann auch die Webübersicht. Schlüssel erscheinen nur einmal.</summary>
public static class Verwaltung {
    private const string Hilfe = """
        hilfeknopf-server                            Dienst starten
        hilfeknopf-server kunde-anlegen <Name>       Kunde anlegen, zeigt den ersten Kundencode
        hilfeknopf-server code-anlegen <Name> [1h|1d|1w]  Weiterer Kundencode, gilt eine Stunde, einen Tag oder eine Woche
        hilfeknopf-server kunde-nachts <Name> ja|nein    Dringendes ruft auch außerhalb der Servicezeiten an
        hilfeknopf-server kunde-ansage <Name> [Text]     Anderer Name für Anruf und E-Mail, etwa "4711"
        hilfeknopf-server kunde-loeschen <Name> [ja]     Zeigt, was wegfällt. Mit "ja" löscht es den Kunden endgültig
        hilfeknopf-server testanruf                  Ruft jetzt an und zeigt das Ergebnis
        hilfeknopf-server testmail                   Schickt jetzt eine E-Mail
        hilfeknopf-server empfaenger-anlegen <Name>  Empfänger anlegen, zeigt den Schlüssel
        hilfeknopf-server empfaenger-sperren <Name>
        hilfeknopf-server betreuer-anlegen <Name>    Zugang zur Webübersicht anlegen
        hilfeknopf-server betreuer-zuruecksetzen <Name>  Neues Kennwort und neuer Einmalcode
        hilfeknopf-server arbeitsplaetze             Angemeldete Arbeitsplätze auflisten
        hilfeknopf-server arbeitsplatz-sperren <Nr>
        hilfeknopf-server arbeitsplatz-loeschen <Nr> [ja]  Wie kunde-loeschen, für einen Arbeitsplatz
        """;

    public static int Ausfuehren(string[] args, Zugaenge zugaenge, Anmeldung anmeldung, TextWriter ausgabe) {
        try {
            switch (args) {
                case ["kunde-anlegen", var name] when Brauchbar(name):
                    CodeZeigen(zugaenge.KundeAnlegen(name.Trim()), Zugaenge.Codestandard, ausgabe);
                    return 0;
                case ["code-anlegen", var name]:
                    CodeZeigen(zugaenge.CodeAnlegen(name.Trim()), Zugaenge.Codestandard, ausgabe);
                    return 0;
                case ["code-anlegen", var name, var dauer]:
                    CodeZeigen(zugaenge.CodeAnlegen(name.Trim(), dauer), dauer, ausgabe);
                    return 0;
                case ["kunde-nachts", var name, "ja" or "nein"]:
                    return Geaendert(zugaenge.NachtsSetzen(name.Trim(), args[2] == "ja"), "Gespeichert.", ausgabe);
                case ["kunde-ansage", var name]:
                    return Geaendert(zugaenge.AnsageSetzen(name.Trim(), null), "Gespeichert.", ausgabe);
                case ["kunde-ansage", var name, var ansage] when Brauchbar(ansage):
                    return Geaendert(zugaenge.AnsageSetzen(name.Trim(), ansage.Trim()), "Gespeichert.", ausgabe);
                case ["kunde-loeschen", var name]:
                    return KundeZeigen(name.Trim(), zugaenge.KundeUmfang(name.Trim()), ausgabe);
                case ["kunde-loeschen", var name, "ja"]:
                    return Geloescht(zugaenge.KundeLoeschen(name.Trim()) is not null, zugaenge, ausgabe);
                case ["empfaenger-anlegen", var name] when Brauchbar(name):
                    ausgabe.WriteLine($"Schlüssel (wird nur jetzt angezeigt): {zugaenge.EmpfaengerAnlegen(name.Trim())}");
                    return 0;
                case ["empfaenger-sperren", var name]:
                    return Geaendert(zugaenge.EmpfaengerSperren(name.Trim()), "Gesperrt.", ausgabe);
                case ["betreuer-anlegen", var name] when Brauchbar(name):
                    ZugangZeigen(name.Trim(), anmeldung.Anlegen(name.Trim()), ausgabe);
                    return 0;
                case ["betreuer-zuruecksetzen", var name]:
                    ZugangZeigen(name.Trim(), anmeldung.Zuruecksetzen(name.Trim()), ausgabe);
                    return 0;
                case ["arbeitsplatz-sperren", var nr] when long.TryParse(nr, out var id):
                    return Geaendert(zugaenge.ArbeitsplatzSperren(id), "Gesperrt.", ausgabe);
                case ["arbeitsplatz-loeschen", var nr] when long.TryParse(nr, out var id):
                    return ArbeitsplatzZeigen(zugaenge.Arbeitsplaetze().Find(a => a.Id == id), zugaenge.ArbeitsplatzUmfang(id), ausgabe);
                case ["arbeitsplatz-loeschen", var nr, "ja"] when long.TryParse(nr, out var id):
                    return Geloescht(zugaenge.ArbeitsplatzLoeschen(id), zugaenge, ausgabe);
                case ["arbeitsplaetze"]:
                    foreach (var a in zugaenge.Arbeitsplaetze()) {
                        ausgabe.WriteLine($"{a.Id,5}  {a.Kunde}  {a.Rechner}  {a.Benutzer}  " +
                            $"zuletzt {a.ZuletztUm.ToLocalTime():dd.MM.yyyy HH:mm}{(a.Gesperrt ? "  gesperrt" : "")}");
                    }
                    return 0;
                default:
                    ausgabe.WriteLine(Hilfe);
                    return 2;
            }
        } catch (ApiFehler e) {
            ausgabe.WriteLine(e.Message);
            return 1;
        }
    }

    /// <summary>Für die Einrichtung auf dem Server: prüft Telefon und E-Mail ohne eine Meldung.</summary>
    public static async Task<int> AlarmTesten(string befehl, ITelefon telefon, IMailversand mail, TextWriter ausgabe) {
        if (befehl == "testanruf" ? !telefon.Eingerichtet : !mail.Eingerichtet) {
            await ausgabe.WriteLineAsync("Das ist noch nicht eingerichtet.");
            return 1;
        }
        if (befehl == "testanruf") {
            var anruf = await telefon.Anrufen(Ansage.Test, CancellationToken.None);
            await ausgabe.WriteLineAsync($"{anruf.Ausgang} {anruf.Einzelheit}".Trim());
            return anruf.Ausgang == Anrufausgang.Stoerung ? 1 : 0;
        }
        try {
            await mail.Senden("SendHelp: Testmail", "Die E-Mail von SendHelp kommt an.", CancellationToken.None);
            await ausgabe.WriteLineAsync("Übergeben.");
            return 0;
        } catch (Exception e) when (e is System.Net.Mail.SmtpException or FormatException or OperationCanceledException) {
            await ausgabe.WriteLineAsync($"Gescheitert: {e.Message}");
            return 1;
        }
    }

    private static bool Brauchbar(string name) => name.Trim().Length is > 0 and <= Vertrag.Grenzen.Name;

    private static void CodeZeigen(string code, string dauer, TextWriter ausgabe) =>
        ausgabe.WriteLine($"Kundencode (wird nur jetzt angezeigt, gilt {Zugaenge.Dauertext(dauer)}): {code}");

    private static void ZugangZeigen(string name, BetreuerZugang zugang, TextWriter ausgabe) {
        ausgabe.WriteLine("Beides wird nur jetzt angezeigt.");
        ausgabe.WriteLine($"Kennwort: {zugang.Kennwort}");
        ausgabe.WriteLine($"Geheimnis für die Authenticator-App: {zugang.Geheimnis}");
        ausgabe.WriteLine($"Als Adresse: otpauth://totp/SendHelp:{Uri.EscapeDataString(name)}?secret={zugang.Geheimnis}&issuer=SendHelp");
    }

    private static int KundeZeigen(string name, Umfang? u, TextWriter ausgabe) {
        if (u is null) {
            return Geaendert(false, "", ausgabe);
        }
        ausgabe.WriteLine($"{name}: {u.Arbeitsplaetze} Arbeitsplätze, {u.Meldungen} Meldungen, davon {u.Offene} offen, {Zeiten.Dauer(u.Minuten)} erfasste Zeit.");
        ausgabe.WriteLine($"Noch nichts gelöscht. Endgültig löschen: kunde-loeschen \"{name}\" ja");
        return 0;
    }

    private static int ArbeitsplatzZeigen(ArbeitsplatzZeile? a, Umfang u, TextWriter ausgabe) {
        if (a is null) {
            return Geaendert(false, "", ausgabe);
        }
        ausgabe.WriteLine($"{a.Kunde}, {a.Rechner}, {a.Benutzer}: {u.Meldungen} Meldungen, davon {u.Offene} offen.");
        ausgabe.WriteLine($"Noch nichts gelöscht. Endgültig löschen: arbeitsplatz-loeschen {a.Id} ja");
        return 0;
    }

    private static int Geloescht(bool gefunden, Zugaenge zugaenge, TextWriter ausgabe) => Geaendert(gefunden, !gefunden || zugaenge.ResteEntfernen()
        ? "Gelöscht. In den Sicherungen steht es noch bis zu 14 Tage."
        : "Gelöscht. Reste in der Datenbankdatei entfernt der Dienst innerhalb einer Stunde, in den Sicherungen stehen sie noch bis zu 14 Tage.", ausgabe);

    private static int Geaendert(bool gefunden, string erfolg, TextWriter ausgabe) {
        ausgabe.WriteLine(gefunden ? erfolg : "Nicht gefunden.");
        return gefunden ? 0 : 1;
    }
}
