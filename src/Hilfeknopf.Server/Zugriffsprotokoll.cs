using System.Globalization;
using System.Net;

namespace Hilfeknopf.Server;

/// <summary>
/// Schreibt je Anfrage Zeit, Adresse des Besuchers, Methode, Pfad und Ergebnis in eine Datei pro Tag. Der Webserver davor
/// kennt nur den Proxy. Die Dateien liegen neben der Datenbank und damit im verschlüsselten Bereich, aber nicht in ihr:
/// In den Sicherungen blieben sie sonst über ihre Frist hinaus erhalten.
/// </summary>
public sealed class Zugriffsprotokoll(string ordner, Loeschfristen fristen, TimeProvider uhr, ILogger<Zugriffsprotokoll> log) {
    private const string Tagesformat = "yyyy-MM-dd";

    private readonly Lock _sperre = new();
    private DateOnly _gewarnt;

    /// <summary>Bytes am Tag. Wer den Dienst mit Anfragen überhäuft, soll nicht den Platz für die Datenbank füllen.</summary>
    internal long Hoechstens { get; init; } = 100 * 1024 * 1024;

    /// <summary>Gehört hinter die Auswertung von X-Forwarded-For und vor alles, was selbst antwortet.</summary>
    public async Task Mitschreiben(HttpContext http, RequestDelegate weiter) {
        var beginn = uhr.GetLocalNow();
        // Beides jetzt merken, denn spätere Schritte dürfen den Pfad umschreiben.
        var (adresse, pfad) = (http.Connection.RemoteIpAddress, http.Request.Path);
        var fertig = false;
        void Schreiben(int status) {
            if (!fertig) {
                fertig = true;
                Anhaengen(beginn, adresse, http.Request.Method, pfad, status);
            }
        }
        // Schon beim Beginn der Antwort: Eine Live-Verbindung bleibt stundenlang offen.
        http.Response.OnStarting(() => {
            Schreiben(http.Response.StatusCode);
            return Task.CompletedTask;
        });
        // Bricht der Besucher mitten in der Anfrage ab, beginnt keine Antwort mehr. Gerade solche Versuche sollen nicht fehlen.
        http.Response.OnCompleted(() => {
            Schreiben(StatusCodes.Status499ClientClosedRequest);
            return Task.CompletedTask;
        });
        try {
            await weiter(http);
        } catch {
            Schreiben(http.RequestAborted.IsCancellationRequested ? StatusCodes.Status499ClientClosedRequest : StatusCodes.Status500InternalServerError);
            throw;
        }
    }

    private void Anhaengen(DateTimeOffset beginn, IPAddress? adresse, string methode, PathString pfad, int status) {
        // Nur der Pfad, kodiert und ohne den Teil nach dem Fragezeichen: So entstehen weder fremde Zeilen noch landen Eingaben hier.
        var ziel = pfad.ToUriComponent();
        var zeile = string.Create(CultureInfo.InvariantCulture,
            $"{beginn:yyyy-MM-ddTHH:mm:sszzz} {(adresse is { IsIPv4MappedToIPv6: true } ? adresse.MapToIPv4() : adresse)?.ToString() ?? "-"} {methode} {(ziel.Length > 200 ? ziel[..200] : ziel)} {status}\n");
        var tag = DateOnly.FromDateTime(beginn.DateTime);
        lock (_sperre) {
            try {
                Directory.CreateDirectory(ordner);
                var datei = new FileInfo(Datei(tag));
                if (!datei.Exists || datei.Length < Hoechstens) {
                    File.AppendAllText(datei.FullName, zeile);
                    return;
                }
                Warnen(tag, null, "Das Zugriffsprotokoll ist für heute voll, weitere Anfragen fehlen darin");
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                Warnen(tag, e, "Das Zugriffsprotokoll lässt sich nicht schreiben"); // Der Hilfe-Knopf muss trotzdem gehen.
            }
        }
    }

    private void Warnen(DateOnly tag, Exception? grund, string text) {
        if (_gewarnt != tag) {
            _gewarnt = tag;
            log.LogWarning(grund, "{Text}", text);
        }
    }

    private string Datei(DateOnly tag) => Path.Combine(ordner, $"zugriff-{tag.ToString(Tagesformat, CultureInfo.InvariantCulture)}.log");

    /// <summary>
    /// Entfernt Tage, bevor ihr ältester Eintrag die Frist erreicht. Ein Tag Reserve, weil der Server nachts aus sein kann.
    /// </summary>
    internal int Aufraeumen() {
        if (!Directory.Exists(ordner)) {
            return 0;
        }
        var letzter = DateOnly.FromDateTime(uhr.GetLocalNow().DateTime).AddDays(1 - fristen.Zugriff);
        var weg = 0;
        foreach (var datei in Directory.EnumerateFiles(ordner, "zugriff-*.log")) {
            if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(datei)["zugriff-".Length..], Tagesformat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var tag) && tag <= letzter) {
                File.Delete(datei);
                weg++;
            }
        }
        return weg;
    }
}
