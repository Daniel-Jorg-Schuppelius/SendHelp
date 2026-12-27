namespace Hilfeknopf.Empfaenger;

internal static class Program {
    /// <summary>Nur zum Ausprobieren: anderer Ordner für die Einstellungen.</summary>
    private const string OrdnerVariable = "HILFEKNOPF_ORDNER";

    [STAThread]
    private static void Main() {
        ApplicationConfiguration.Initialize();
        Programmsymbol.InTitelleisten();
        var testordner = Environment.GetEnvironmentVariable(OrdnerVariable);
        var name = testordner is null ? @"Local\Hilfeknopf.Empfaenger" : @"Local\Hilfeknopf.Empfaenger.Test";
        using var einzeln = new Mutex(true, name, out var erster);
        using var oeffnen = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Oeffnen");
        if (!erster) {
            oeffnen.Set(); // Ein zweiter Start zeigt das Fenster des ersten.
            return;
        }
        var pfad = Path.Combine(testordner ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hilfeknopf"), "empfaenger.dat");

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
            infobereich = new Infobereich(einstellungen, () => {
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
