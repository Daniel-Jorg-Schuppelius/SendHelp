namespace Hilfeknopf.Oberflaeche;

internal static class Zwischenablage {
    public static void Kopieren(string text) {
        try {
            Clipboard.SetText(text);
        } catch (System.Runtime.InteropServices.ExternalException) {
            // Ein anderes Programm hält die Zwischenablage gerade fest, etwa eine Fernwartung.
            System.Media.SystemSounds.Exclamation.Play();
        }
    }
}

internal static class Programmsymbol {
    /// <summary>Das Logo über der Seitenleiste.</summary>
    public static Image Logo { get; } = AlsBild(128);

    /// <summary>Das kleine Logo gehört in die Titelleiste jedes Dialogs. Einmal beim Start aufrufen.</summary>
    public static void InTitelleisten() => AppTheme.BrandImage = AlsBild(32);

    private static Bitmap AlsBild(int kante) {
        using var alle = Laden();
        using var passend = new Icon(alle, kante, kante);
        return passend.ToBitmap();
    }

    public static Icon Laden() {
        using var strom = typeof(Programmsymbol).Assembly.GetManifestResourceStream("Hilfeknopf.ico");
        return strom is null ? SystemIcons.Application : new Icon(strom);
    }
}
