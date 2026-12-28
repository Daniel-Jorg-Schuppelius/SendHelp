using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using SendHelp.Vertrag;

namespace SendHelp.Empfaenger;

internal sealed class DienstFehler(string message, HttpStatusCode? status = null) : Exception(message) {
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Der Betreuer-Teil der Schnittstelle.</summary>
internal sealed class Betreuerdienst : IDisposable {
    private readonly HttpClient _http;

    public Betreuerdienst(HttpClient http, string schluessel) {
        _http = http;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", schluessel);
    }

    public static Betreuerdienst Zu(Einstellungen e) =>
        new(new HttpClient { BaseAddress = new Uri(e.Server.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) }, e.Schluessel);

    public Task<BetreuerListe> SeitAsync(long stand) =>
        SendenAsync<BetreuerListe>(HttpMethod.Get, $"meldungen?seit={stand}", null);

    public Task<BetreuerMeldung> SetzenAsync(Guid id, StatusAenderung aenderung) =>
        SendenAsync<BetreuerMeldung>(HttpMethod.Post, $"meldungen/{id}/status", JsonContent.Create(aenderung));

    public Task<BetreuerMeldung> SchreibenAsync(Guid id, NeueNachricht nachricht) =>
        SendenAsync<BetreuerMeldung>(HttpMethod.Post, $"meldungen/{id}/nachrichten", JsonContent.Create(nachricht), grundVomServer: true);

    public Task<Computerangaben> ComputerAsync(Guid id) => SendenAsync<Computerangaben>(HttpMethod.Get, $"meldungen/{id}/computer", null);

    public Task<byte[]> BildAsync(Guid id) =>
        SendenAsync(HttpMethod.Get, $"meldungen/{id}/bild", null, async inhalt => (byte[]?)await inhalt.ReadAsByteArrayAsync().ConfigureAwait(false));

    public void Dispose() => _http.Dispose();

    private Task<T> SendenAsync<T>(HttpMethod methode, string pfad, HttpContent? inhalt, bool grundVomServer = false) where T : class =>
        SendenAsync(methode, pfad, inhalt, c => c.ReadFromJsonAsync<T>(), grundVomServer);

    private async Task<T> SendenAsync<T>(
        HttpMethod methode, string pfad, HttpContent? inhalt, Func<HttpContent, Task<T?>> lesen, bool grundVomServer = false) where T : class {
        using var anfrage = new HttpRequestMessage(methode, "api/v1/betreuer/" + pfad) { Content = inhalt };
        try {
            using var antwort = await _http.SendAsync(anfrage).ConfigureAwait(false);
            if (!antwort.IsSuccessStatusCode) {
                // Beim Schreiben gibt es mehrere Gründe, etwa erledigt oder zu viele Nachrichten.
                if (grundVomServer && antwort.StatusCode == HttpStatusCode.Conflict &&
                    await antwort.Content.ReadFromJsonAsync<FehlerAntwort>().ConfigureAwait(false) is { Fehler: { Length: > 0 } grund }) {
                    throw new DienstFehler(grund, antwort.StatusCode);
                }
                throw new DienstFehler(antwort.StatusCode switch {
                    HttpStatusCode.Unauthorized => "Der Schlüssel ist ungültig oder gesperrt.",
                    HttpStatusCode.Conflict => "Die Meldung hat inzwischen einen anderen Stand.",
                    HttpStatusCode.NotFound => "Das gibt es auf dem Server nicht mehr.",
                    _ => $"Der Server meldet Fehler {(int)antwort.StatusCode}.",
                }, antwort.StatusCode);
            }
            return await lesen(antwort.Content).ConfigureAwait(false) ?? throw new JsonException();
        } catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) {
            throw new DienstFehler("Der Server ist nicht erreichbar.");
        } catch (JsonException) {
            throw new DienstFehler("Der Server hat unverständlich geantwortet.");
        }
    }
}
