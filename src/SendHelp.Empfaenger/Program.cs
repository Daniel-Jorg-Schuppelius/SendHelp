using System.Security;

namespace SendHelp.Empfaenger;

internal static class Program {
    /// <summary>Nur zum Ausprobieren: anderer Ordner für die Einstellungen.</summary>
    private const string OrdnerVariable = "SENDHELP_ORDNER";

    [STAThread]
    private static void Main() {
        ApplicationConfiguration.Initialize();
        Programmsymbol.InTitelleisten();
        var testordner = Environment.GetEnvironmentVariable(OrdnerVariable);
        var name = testordner is null ? @"Local\SendHelp.Empfaenger" : @"Local\SendHelp.Empfaenger.Test";
        using var einzeln = new Mutex(true, name, out var erster);
        using var oeffnen = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Oeffnen");
        if (!erster) {
            oeffnen.Set(); // Ein zweiter Start zeigt das Fenster des ersten.
            return;
        }
        var pfad = Path.Combine(testordner ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SendHelp"), "empfaenger.dat");

        var autostart = Autostart.Dieses(probe: testordner is not null);
        try {
            autostart.Nachziehen();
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
}
