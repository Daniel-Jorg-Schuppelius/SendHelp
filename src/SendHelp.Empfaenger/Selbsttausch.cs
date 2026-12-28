using System.ComponentModel;
using System.Diagnostics;

namespace SendHelp.Empfaenger;

/// <summary>
/// Tauscht SendHelp.exe gegen die geprüfte neue. Das alte Programm startet die neue Datei und endet, erst dann tauscht diese die alte aus
/// und startet sie. Solange das alte läuft, darf sich seine Datei nicht ändern: Es lädt bis zuletzt Teile daraus nach.
/// Der Pfad bleibt gleich, damit gilt auch der Autostart weiter.
/// </summary>
internal static class Selbsttausch {
    public const string Einspielen = "/einspielen";
    /// <summary>So startet die ausgetauschte Datei: Sie wartet, bis ihr Vorgänger beendet ist.</summary>
    public const string NachUpdate = "/nach-update";
    private const string Endung = ".neu.exe";

    public static string Neu(string programm) => Path.ChangeExtension(programm, null) + Endung;

    private static string Alt(string programm) => programm + ".alt";

    /// <summary>Wozu eine Datei namens SendHelp.neu.exe gehört.</summary>
    public static string? Ziel(string neu) => neu.EndsWith(Endung, StringComparison.OrdinalIgnoreCase) ? neu[..^Endung.Length] + ".exe" : null;

    public static void Austauschen(string programm, int versuche = 40) {
        while (true) {
            try {
                File.Move(programm, Alt(programm), overwrite: true);
                try {
                    // Kopieren, denn gerade läuft die neue Datei selbst.
                    File.Copy(Neu(programm), programm);
                } catch {
                    File.Move(Alt(programm), programm, overwrite: true);
                    throw;
                }
                return;
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                // Der Vorgänger oder ein Virenscanner hält die Datei womöglich noch einen Augenblick fest.
                if (--versuche <= 0) {
                    throw new UpdateFehler($"{Path.GetFileName(programm)} ließ sich nicht austauschen: {e.Message}");
                }
                Thread.Sleep(250);
            }
        }
    }

    public static void Starten(string datei, string argument) {
        try {
            Process.Start(datei, argument).Dispose();
        } catch (Win32Exception e) {
            throw new UpdateFehler($"{Path.GetFileName(datei)} startet nicht: {e.Message}");
        }
    }

    /// <summary>Die neue Datei ist beim ersten Start oft noch einen Moment in Benutzung.</summary>
    public static async Task AufraeumenAsync(string programm) {
        string[] reste = [Neu(programm), Alt(programm)];
        for (var i = 0; i < 20 && reste.Any(File.Exists); i++) {
            foreach (var rest in reste) {
                Programmupdate.Weg(rest);
            }
            await Task.Delay(500).ConfigureAwait(false);
        }
    }
}
