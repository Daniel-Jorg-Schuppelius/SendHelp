using Microsoft.Win32;

namespace SendHelp.Empfaenger;

/// <summary>Der Eintrag des Setups unter „Installierte Apps“.</summary>
internal static class Installation {
    /// <summary>Die AppId aus installer\SendHelp.iss. Den Rest hängt Inno Setup an.</summary>
    public const string Eintrag = "{5D2F6C1A-94B7-4E0D-8A3C-2B7E61F0C9D4}_is1";

    /// <summary>Nach einem Update aus dem Programm heraus stünde dort sonst weiter die Version des Setups.</summary>
    public static void VersionNachtragen(string wurzel, string programm, string version) {
        using var app = Registry.CurrentUser.OpenSubKey($@"{wurzel}\Uninstall\{Eintrag}", writable: true);
        if (app?.GetValue("InstallLocation") is string ordner && app.GetValue("DisplayVersion") as string != version
            && string.Equals(ordner.TrimEnd('\\'), Path.GetDirectoryName(programm), StringComparison.OrdinalIgnoreCase)) {
            app.SetValue("DisplayVersion", version);
        }
    }
}
