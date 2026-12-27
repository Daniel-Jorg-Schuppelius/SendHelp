using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Empfaenger;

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

    public void Dispose() => _http.Dispose();

    private async Task<T> SendenAsync<T>(HttpMethod methode, string pfad, HttpContent? inhalt) {
        using var anfrage = new HttpRequestMessage(methode, "api/v1/betreuer/" + pfad) { Content = inhalt };
        try {
            using var antwort = await _http.SendAsync(anfrage).ConfigureAwait(false);
            if (!antwort.IsSuccessStatusCode) {
                throw new DienstFehler(antwort.StatusCode switch {
                    HttpStatusCode.Unauthorized => "Der Schlüssel ist ungültig oder gesperrt.",
                    HttpStatusCode.Conflict => "Die Meldung hat inzwischen einen anderen Stand.",
                    _ => $"Der Server meldet Fehler {(int)antwort.StatusCode}.",
                }, antwort.StatusCode);
            }
            return await antwort.Content.ReadFromJsonAsync<T>().ConfigureAwait(false) ?? throw new JsonException();
        } catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) {
            throw new DienstFehler("Der Server ist nicht erreichbar.");
        } catch (JsonException) {
            throw new DienstFehler("Der Server hat unverständlich geantwortet.");
        }
    }
}
