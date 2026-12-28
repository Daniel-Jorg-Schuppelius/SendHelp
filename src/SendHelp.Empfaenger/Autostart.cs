using Microsoft.Win32;

namespace SendHelp.Empfaenger;

/// <summary>Start bei der Windows-Anmeldung, nur für den angemeldeten Benutzer und ohne Administratorrechte.</summary>
internal sealed class Autostart(string wurzel, string programm) {
    private const string Name = "SendHelp";
    private readonly string _start = wurzel + @"\Run";
    // Hier merkt sich Windows, was im Task-Manager abgeschaltet wurde. Der Eintrag unter Run bleibt dabei stehen.
    private readonly string _freigabe = wurzel + @"\Explorer\StartupApproved\Run";

    /// <param name="probe">Zum Ausprobieren ein eigener Zweig, den Windows nicht auswertet.</param>
    public static Autostart Dieses(bool probe) => new(
        Wurzel(probe), Environment.ProcessPath!);

    public static string Wurzel(bool probe) => probe ? @"Software\SendHelp.Test" : @"Software\Microsoft\Windows\CurrentVersion";

    private string Befehl => $"\"{programm}\"";

    public bool An {
        get {
            using var start = Registry.CurrentUser.OpenSubKey(_start);
            using var freigabe = Registry.CurrentUser.OpenSubKey(_freigabe);
            // Ungerade heißt abgeschaltet.
            return start?.GetValue(Name) is string && !(freigabe?.GetValue(Name) is byte[] and [var stand, ..] && stand % 2 == 1);
        }
    }

    public void Setzen(bool an) {
        using (var start = Registry.CurrentUser.CreateSubKey(_start)) {
            if (an) {
                start.SetValue(Name, Befehl);
            } else {
                start.DeleteValue(Name, throwOnMissingValue: false);
            }
        }
        using var freigabe = Registry.CurrentUser.OpenSubKey(_freigabe, writable: true);
        freigabe?.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>Wurde die Datei verschoben, folgt ihr der Eintrag. Gibt es die eingetragene noch, bleibt er: Ein Start aus den
    /// Downloads soll ihn nicht von der installierten dorthin umziehen.</summary>
    public void Nachziehen() {
        using var start = Registry.CurrentUser.OpenSubKey(_start, writable: true);
        if (start?.GetValue(Name) is string alt && alt != Befehl && !File.Exists(alt.Trim('"'))) {
            start.SetValue(Name, Befehl);
        }
    }
}
