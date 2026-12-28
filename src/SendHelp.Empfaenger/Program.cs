using System.Security;

namespace SendHelp.Empfaenger;

internal static class Program {
    /// <summary>Nur zum Ausprobieren: anderer Ordner für die Einstellungen.</summary>
    private const string OrdnerVariable = "SENDHELP_ORDNER";

    [STAThread]
    private static void Main(string[] argumente) {
        ApplicationConfiguration.Initialize();
        Programmsymbol.InTitelleisten();
        var testordner = Environment.GetEnvironmentVariable(OrdnerVariable);
        var name = testordner is null ? @"Local\SendHelp.Empfaenger" : @"Local\SendHelp.Empfaenger.Test";
        using var einzeln = new Mutex(true, name, out var erster);
        using var oeffnen = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Oeffnen");
        var einspielen = argumente.Contains(Selbsttausch.Einspielen, StringComparer.OrdinalIgnoreCase);
        if (!erster && (einspielen || argumente.Contains(Selbsttausch.NachUpdate, StringComparer.OrdinalIgnoreCase))) {
            erster = Abwarten(einzeln);
        }
        if (!erster) {
            oeffnen.Set(); // Ein zweiter Start zeigt das Fenster des ersten.
            return;
        }
        if (einspielen && Selbsttausch.Ziel(Environment.ProcessPath!) is { } ziel) {
            UpdateEinspielen(ziel, einzeln);
            return;
        }
        _ = Task.Run(() => Selbsttausch.AufraeumenAsync(Environment.ProcessPath!));
        var pfad = Path.Combine(testordner ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SendHelp"), "empfaenger.dat");

        var autostart = Autostart.Dieses(probe: testordner is not null);
        try {
            autostart.Nachziehen();
            Installation.VersionNachtragen(Autostart.Wurzel(probe: testordner is not null), Environment.ProcessPath!, Programmupdate.Laufende.ToString(3));
        } catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException) {
            // Vom Administrator gesperrt: Meldungen empfangen geht trotzdem.
        }
        var einstellungen = Einstellungen.Laden(pfad);
        var einrichten = einstellungen is null;
        do {
            if (einrichten) {
                using var fenster = new EinrichtenFenster(einstellungen?.Server);
                if (fenster.ShowDialog() == DialogResult.OK) {
                    einstellungen = fenster.Ergebnis;
                    einstellungen!.Speichern(pfad);
                }
            }
            if (einstellungen is null) {
                return;
            }
            einrichten = false;
            Infobereich? infobereich = null;
            infobereich = new Infobereich(einstellungen, autostart, () => {
                einrichten = true;
                infobereich!.ExitThread();
            });
            var oberflaeche = SynchronizationContext.Current!;
            var warten = ThreadPool.RegisterWaitForSingleObject(oeffnen,
                (_, _) => oberflaeche.Post(_ => infobereich.Oeffnen(), null), null, Timeout.Infinite, executeOnlyOnce: false);
            Application.Run(infobereich);
            warten.Unregister(null);
            infobereich.Dispose();
        } while (einrichten);
    }

    private static void UpdateEinspielen(string ziel, Mutex einzeln) {
        string? fehler = null;
        try {
            Selbsttausch.Austauschen(ziel);
        } catch (UpdateFehler e) {
            fehler = e.Message;
        }
        einzeln.ReleaseMutex();
        try {
            Selbsttausch.Starten(ziel, Selbsttausch.NachUpdate); // Bei einem Fehler ist das wieder die alte.
        } catch (UpdateFehler e) {
            fehler = e.Message;
        }
        if (fehler is not null) {
            AppDialog.Show($"Das Update hat nicht geklappt.\n\n{fehler}", "SendHelp", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static bool Abwarten(Mutex vorgaenger) {
        try {
            return vorgaenger.WaitOne(TimeSpan.FromSeconds(20));
        } catch (AbandonedMutexException) {
            return true; // Er endet, ohne ihn freizugeben. Genau darauf wird gewartet.
        }
    }
}
