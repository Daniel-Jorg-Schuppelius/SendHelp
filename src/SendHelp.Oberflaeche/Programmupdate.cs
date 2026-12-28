using System.Diagnostics;
using System.Net;
using System.Reflection;

namespace SendHelp.Oberflaeche;

/// <summary>Der Text ist für die Anzeige gedacht.</summary>
public sealed class UpdateFehler(string message) : Exception(message);

/// <summary>
/// Sucht und lädt neue Versionen aus den Releases auf GitHub. Verlassen wird sich nur auf die Signatur: Die Datei muss mit demselben
/// Schlüssel signiert sein wie das laufende Programm. Wer nur das GitHub-Konto hat, kann also nichts unterschieben.
/// </summary>
/// <param name="programm">Name des Repositorys und zugleich der Produktname in der Datei.</param>
/// <param name="datei">Name der Datei am Release zu einer Version.</param>
/// <param name="eigene">Die laufende Programmdatei.</param>
public sealed class Programmupdate(HttpClient http, string programm, Func<Version, string> datei, string eigene) : IDisposable {
    private const long Hoechstens = 300L * 1024 * 1024;

    public static Version Laufende { get; } = Kurz(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));

    public static HttpClient NeuerHttpClient(string programm) {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"{programm}/{Laufende}");
        return http;
    }

    private string Adresse => $"https://github.com/Daniel-Jorg-Schuppelius/{programm}/releases";

    private string Downloadadresse(Version version) => $"{Adresse}/download/v{version}/{datei(version)}";

    /// <returns>Die neuere Version, sobald ihre Datei bereitliegt, sonst null. Ohne Verbindung ein <see cref="UpdateFehler"/>.</returns>
    public async Task<Version?> SuchenAsync(Version bisher, CancellationToken abbruch = default) {
        // Die Weiterleitung nennt die neueste Version. Anders als die Schnittstelle von GitHub zählt sie die Anfragen je Anschluss nicht mit.
        using var neueste = await FragenAsync(HttpMethod.Head, $"{Adresse}/latest", abbruch).ConfigureAwait(false);
        var ziel = neueste.RequestMessage?.RequestUri?.AbsoluteUri ?? "";
        var anfang = $"{Adresse}/tag/v";
        if (!neueste.IsSuccessStatusCode || !ziel.StartsWith(anfang, StringComparison.OrdinalIgnoreCase)
            || !Version.TryParse(ziel[anfang.Length..], out var version) || version.Build < 0 || version.Revision >= 0 || version <= bisher) {
            return null;
        }
        using var da = await FragenAsync(HttpMethod.Head, Downloadadresse(version), abbruch).ConfigureAwait(false);
        return da.IsSuccessStatusCode ? version : null;
    }

    /// <summary>Lädt die Datei nach <paramref name="ziel"/>. Dort liegt sie erst, wenn sie geprüft ist.</summary>
    public async Task LadenAsync(Version version, string ziel, CancellationToken abbruch = default) {
        var teil = ziel + ".teil";
        try {
            using (var antwort = await FragenAsync(HttpMethod.Get, Downloadadresse(version), abbruch).ConfigureAwait(false)) {
                if (!antwort.IsSuccessStatusCode) {
                    throw new UpdateFehler("GitHub liefert die neue Version gerade nicht.");
                }
                await using var quelle = await antwort.Content.ReadAsStreamAsync(abbruch).ConfigureAwait(false);
                await using var neu = new FileStream(teil, FileMode.Create, FileAccess.Write, FileShare.None);
                var block = new byte[81920];
                int gelesen;
                while ((gelesen = await quelle.ReadAsync(block, abbruch).ConfigureAwait(false)) > 0) {
                    await neu.WriteAsync(block.AsMemory(0, gelesen), abbruch).ConfigureAwait(false);
                    if (neu.Length > Hoechstens) {
                        throw new UpdateFehler("Die neue Version ist unerwartet groß.");
                    }
                }
            }
            Pruefen(teil, version);
            File.Move(teil, ziel, overwrite: true);
        } catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            || e is OperationCanceledException && !abbruch.IsCancellationRequested) {
            throw new UpdateFehler($"Die neue Version ließ sich nicht herunterladen: {e.Message}");
        } finally {
            Weg(teil);
        }
    }

    /// <summary>
    /// Derselbe Schlüssel, dasselbe Programm und genau die angekündigte Version. Ohne die letzten beiden ließe sich eine alte
    /// Fassung mit bekannten Lücken oder ein anderes Programm von mir als Update ausgeben. Beides steht im signierten Teil.
    /// </summary>
    public void Pruefen(string neu, Version version) {
        if (Signatur.Schluessel(eigene) is not { } schluessel) {
            throw new UpdateFehler("Dieses Programm ist nicht signiert, deshalb lässt sich ein Update nicht prüfen.");
        }
        if (Signatur.Schluessel(neu) != schluessel) {
            throw new UpdateFehler("Die neue Version trägt nicht die richtige Signatur und wird nicht benutzt.");
        }
        var angaben = FileVersionInfo.GetVersionInfo(neu);
        if (angaben.ProductName?.Trim() != programm
            || new Version(angaben.FileMajorPart, angaben.FileMinorPart, angaben.FileBuildPart) != version) {
            throw new UpdateFehler("Die Datei am Release gehört nicht zu dieser Version und wird nicht benutzt.");
        }
    }

    public void Dispose() => http.Dispose();

    internal static void Weg(string datei) {
        try {
            File.Delete(datei);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            // Beim nächsten Mal.
        }
    }

    private static Version Kurz(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    private async Task<HttpResponseMessage> FragenAsync(HttpMethod methode, string adresse, CancellationToken abbruch) {
        using var anfrage = new HttpRequestMessage(methode, adresse);
        try {
            return await http.SendAsync(anfrage, HttpCompletionOption.ResponseHeadersRead, abbruch).ConfigureAwait(false);
        } catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !abbruch.IsCancellationRequested) {
            throw new UpdateFehler("GitHub ist nicht erreichbar.");
        }
    }
}
