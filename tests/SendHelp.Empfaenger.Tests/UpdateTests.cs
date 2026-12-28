using System.Diagnostics;
using System.Net;
using SendHelp.Empfaenger;
using SendHelp.Oberflaeche;

namespace SendHelp.Empfaenger.Tests;

public sealed class UpdateTests : IDisposable {
    private readonly string _ordner = Directory.CreateTempSubdirectory("sendhelp-update-").FullName;
    // Das Testprogramm ist von Microsoft signiert. So lässt sich die Prüfung ohne eigenen Schlüssel ausprobieren.
    private static readonly string Signiert = Environment.ProcessPath!;
    private static readonly FileVersionInfo Angaben = FileVersionInfo.GetVersionInfo(Signiert);
    private static readonly string Produkt = Angaben.ProductName!.Trim();
    private static readonly Version Fassung = new(Angaben.FileMajorPart, Angaben.FileMinorPart, Angaben.FileBuildPart);

    public void Dispose() => Directory.Delete(_ordner, recursive: true);

    private string Datei(string name, byte[] inhalt) {
        var pfad = Path.Combine(_ordner, name);
        File.WriteAllBytes(pfad, inhalt);
        return pfad;
    }

    private static Programmupdate Updates(GitHub github, string? programm = null, string? eigene = null) =>
        new(new HttpClient(github), programm ?? "SendHelp", _ => "SendHelp.exe", eigene ?? Signiert);

    [Theory]
    [InlineData("tag/v0.15.0", true, "0.15.0")]
    [InlineData("tag/v0.15.0", false, null)] // Die signierte Datei fehlt noch.
    [InlineData("tag/v0.14.0", true, null)]
    [InlineData("tag/v0.9.0", true, null)]
    [InlineData("tag/v0.15", true, null)]
    [InlineData("tag/v0.15.0-test", true, null)]
    [InlineData("", true, null)] // Es gibt kein Release.
    public async Task FindetNurNeuereVersionenMitDatei(string neueste, bool datei, string? erwartet) {
        using var updates = Updates(new GitHub { Neueste = neueste, Datei = datei ? [1] : null });
        Assert.Equal(erwartet, (await updates.SuchenAsync(new Version(0, 14, 0)))?.ToString());
    }

    [Fact]
    public async Task OhneVerbindungGibtEsEinenVerstaendlichenFehler() {
        using var updates = Updates(new GitHub { Tot = true });
        Assert.Equal("GitHub ist nicht erreichbar.", (await Assert.ThrowsAsync<UpdateFehler>(() => updates.SuchenAsync(new Version(0, 1, 0)))).Message);
    }

    [Fact]
    public async Task GeladenesLiegtErstNachDerPruefungBereit() {
        var (gut, ziel) = (await File.ReadAllBytesAsync(Signiert), Path.Combine(_ordner, "neu.exe"));
        using (var updates = Updates(new GitHub { Datei = gut }, Produkt)) {
            await updates.LadenAsync(Fassung, ziel);
        }
        Assert.Equal(gut, await File.ReadAllBytesAsync(ziel));
        File.Delete(ziel);

        var verfaelscht = (byte[])gut.Clone();
        verfaelscht[verfaelscht.Length / 2] ^= 0xFF;
        foreach (var falsch in new[] { verfaelscht, gut[..(gut.Length / 2)], "<html>"u8.ToArray(), [] }) {
            using var updates = Updates(new GitHub { Datei = falsch }, Produkt);
            await Assert.ThrowsAsync<UpdateFehler>(() => updates.LadenAsync(Fassung, ziel));
            Assert.Empty(Directory.GetFiles(_ordner));
        }
    }

    [Fact]
    public void AlteFassungFremdesProgrammUndUnsigniertesWerdenAbgelehnt() {
        using (var updates = Updates(new GitHub(), Produkt)) {
            updates.Pruefen(Signiert, Fassung);
            // Unter einer neuen Nummer angeboten, in der Datei steht aber die alte.
            Assert.Contains("gehört nicht", Assert.Throws<UpdateFehler>(() => updates.Pruefen(Signiert, new Version(99, 0, 0))).Message, StringComparison.Ordinal);
            Assert.Contains("Signatur", Assert.Throws<UpdateFehler>(() => updates.Pruefen(Datei("x.exe", [1, 2, 3]), Fassung)).Message, StringComparison.Ordinal);
        }
        using (var updates = Updates(new GitHub(), "SendHelp")) {
            Assert.Contains("gehört nicht", Assert.Throws<UpdateFehler>(() => updates.Pruefen(Signiert, Fassung)).Message, StringComparison.Ordinal);
        }
        // Ein selbst gebautes Programm hat nichts zum Vergleichen und nimmt deshalb gar nichts an.
        using (var updates = Updates(new GitHub(), Produkt, Datei("eigen.exe", [1]))) {
            Assert.Contains("nicht signiert", Assert.Throws<UpdateFehler>(() => updates.Pruefen(Signiert, Fassung)).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TauschBehaeltDenPfadUndLaesstBeiFehlernDasAlteStehen() {
        var programm = Datei("SendHelp (1).exe", [1]);
        var neu = Selbsttausch.Neu(programm);
        Assert.Equal(programm, Selbsttausch.Ziel(neu));
        Assert.Null(Selbsttausch.Ziel(programm)); // Von Hand mit dem Schalter gestartet tauscht sie nichts.

        Assert.Throws<UpdateFehler>(() => Selbsttausch.Austauschen(programm, versuche: 1)); // Die neue fehlt.
        Assert.Equal([1], await File.ReadAllBytesAsync(programm));

        await File.WriteAllBytesAsync(neu, [2]);
        using (File.Open(programm, FileMode.Open, FileAccess.Read, FileShare.Read)) { // Der Vorgänger läuft noch.
            Assert.Throws<UpdateFehler>(() => Selbsttausch.Austauschen(programm, versuche: 2));
        }
        Assert.Equal([1], await File.ReadAllBytesAsync(programm));
        Selbsttausch.Austauschen(programm, versuche: 1);
        Assert.Equal([2], await File.ReadAllBytesAsync(programm));
        Assert.Throws<UpdateFehler>(() => Selbsttausch.Starten(programm, "")); // Kein lauffähiges Programm.
        await Selbsttausch.AufraeumenAsync(programm);
        Assert.Equal([programm], Directory.GetFiles(_ordner));
    }

    /// <summary>Antwortet wie die Release-Seiten, samt der Weiterleitung auf die neueste Version.</summary>
    private sealed class GitHub : HttpMessageHandler {
        public string Neueste { get; init; } = "";
        public byte[]? Datei { get; init; }
        public bool Tot { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage anfrage, CancellationToken abbruch) {
            if (Tot) {
                throw new HttpRequestException("tot");
            }
            var adresse = anfrage.RequestUri!.AbsoluteUri;
            if (adresse.EndsWith("/latest", StringComparison.Ordinal)) {
                anfrage.RequestUri = new Uri(adresse[..^"latest".Length] + Neueste);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = anfrage });
            }
            return Task.FromResult(new HttpResponseMessage(Datei is null ? HttpStatusCode.NotFound : HttpStatusCode.OK) {
                RequestMessage = anfrage, Content = new ByteArrayContent(Datei ?? []),
            });
        }
    }
}
