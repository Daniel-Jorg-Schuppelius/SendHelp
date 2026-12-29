namespace SendHelp.Empfaenger.Tests;

public sealed class SelbsttauschTests : IDisposable {
    private readonly string _ordner = Directory.CreateTempSubdirectory("sendhelp-update-").FullName;

    public void Dispose() => Directory.Delete(_ordner, recursive: true);

    private string Datei(string name, byte[] inhalt) {
        var pfad = Path.Combine(_ordner, name);
        File.WriteAllBytes(pfad, inhalt);
        return pfad;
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
}
