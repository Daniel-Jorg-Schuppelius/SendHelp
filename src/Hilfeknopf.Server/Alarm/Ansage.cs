using System.Buffers.Binary;
using System.Diagnostics;

namespace Hilfeknopf.Server.Alarm;

/// <summary>Texte für den Anruf und die Tondateien dazu. Gesprochen wird auf dem Server, kein Text geht an einen Sprachdienst.</summary>
public static class Ansage {
    private const string Tasten = "Drücken Sie 1 für gesehen, 2 für Rückruf in zehn Minuten, 3 zum Wiederholen.";
    private const int KundenHoechstens = 5;
    private const int Kopf = 44;
    private const int Rate = 8000;

    public const string Test = "Dies ist ein Testanruf. Drücken Sie zur Bestätigung die 1.";

    /// <param name="kunden">Je Meldung ein Eintrag. Vom Inhalt der Meldung wird nie etwas angesagt.</param>
    public static string Text(IReadOnlyList<string> kunden) {
        var namen = kunden.Distinct().Select(Sprechbar).ToList();
        var liste = string.Join(", ", namen.Take(KundenHoechstens).Select(n => "Kunde " + n))
            + (namen.Count > KundenHoechstens ? " und weitere" : "");
        return $"{(kunden.Count == 1 ? "Dringende Meldung" : $"{kunden.Count} dringende Meldungen")} von {liste}. {Tasten}";
    }

    /// <summary>Zeichen wie &lt; liest pico2wave als Steuerbefehl.</summary>
    private static string Sprechbar(string name) => string.Join(' ', string.Concat(name.Replace("&", " und ", StringComparison.Ordinal)
        .Select(z => char.IsLetterOrDigit(z) || z is '-' or '.' ? z : ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <param name="wiederholungen">Danach endet die Datei, und baresip legt auf. So endet auch ein Anruf bei der Mailbox.</param>
    public static async Task Erzeugen(string text, string ziel, int wiederholungen, int pauseSekunden, CancellationToken abbruch) {
        var roh = ziel + ".roh.wav";
        // Der Text ist ein eigenes Argument und läuft durch keine Shell.
        using (var pico = Process.Start(new ProcessStartInfo("pico2wave", ["-l", "de-DE", "-w", roh, text]))!) {
            try {
                await pico.WaitForExitAsync(abbruch).WaitAsync(TimeSpan.FromSeconds(15), abbruch);
            } catch {
                pico.Kill();
                throw;
            }
            if (pico.ExitCode != 0) {
                throw new InvalidOperationException($"pico2wave endete mit {pico.ExitCode}.");
            }
        }
        await File.WriteAllBytesAsync(ziel, MitPausen(await File.ReadAllBytesAsync(roh, abbruch), wiederholungen, pauseSekunden), abbruch);
        File.Delete(roh);
    }

    /// <summary>
    /// Eine Sekunde Stille vorweg, denn der Anfang geht beim Abheben oft verloren. Nach jeder Ansage Zeit für die Taste.
    /// Das Ergebnis hat die 8 kHz des Telefonnetzes: baresip rechnet nicht um, sondern schickt sonst doppelt so
    /// viele Pakete, wie die Gegenstelle abspielen kann, und das knackt.
    /// </summary>
    internal static byte[] MitPausen(byte[] wav, int wiederholungen, int pauseSekunden) {
        if (wav.Length <= Kopf || !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wav.AsSpan(36, 4).SequenceEqual("data"u8) ||
            BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)) != 1 || BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)) != 2 * Rate ||
            BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)) != 16) {
            throw new InvalidDataException("Die Tondatei hat ein unerwartetes Format.");
        }
        var ton = Halbieren(wav.AsSpan(Kopf));
        var abstand = ton.Length + pauseSekunden * Rate;
        var laenge = 2 * (Rate + wiederholungen * abstand);
        var neu = new byte[Kopf + laenge];
        wav.AsSpan(0, Kopf).CopyTo(neu);
        BinaryPrimitives.WriteInt32LittleEndian(neu.AsSpan(4), neu.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(neu.AsSpan(24), Rate);
        BinaryPrimitives.WriteInt32LittleEndian(neu.AsSpan(28), 2 * Rate);
        BinaryPrimitives.WriteInt32LittleEndian(neu.AsSpan(40), laenge);
        for (var i = 0; i < wiederholungen; i++) {
            for (var n = 0; n < ton.Length; n++) {
                BinaryPrimitives.WriteInt16LittleEndian(neu.AsSpan(Kopf + 2 * (Rate + i * abstand + n)), ton[n]);
            }
        }
        return neu;
    }

    /// <summary>Halbiert die Abtastrate. Der Tiefpass davor entfernt, was sich bei 8 kHz als Störgeräusch hineinspiegeln würde.</summary>
    private static short[] Halbieren(ReadOnlySpan<byte> ton) {
        const int seite = 32;
        const double grenze = 0.45; // Anteil der neuen Rate, also 3,6 kHz.
        var filter = new double[2 * seite + 1];
        for (var i = 0; i < filter.Length; i++) {
            var x = Math.PI * grenze * (i - seite);
            var fenster = 0.42 - 0.5 * Math.Cos(Math.PI * i / seite) + 0.08 * Math.Cos(2 * Math.PI * i / seite);
            filter[i] = (i == seite ? 1 : Math.Sin(x) / x) * fenster;
        }
        var summe = filter.Sum();
        var proben = ton.Length / 2;
        var neu = new short[proben / 2];
        for (var n = 0; n < neu.Length; n++) {
            double wert = 0;
            for (var i = 0; i < filter.Length; i++) {
                var stelle = 2 * n + i - seite;
                if (stelle >= 0 && stelle < proben) {
                    wert += filter[i] * BinaryPrimitives.ReadInt16LittleEndian(ton[(2 * stelle)..]);
                }
            }
            neu[n] = (short)Math.Clamp(Math.Round(wert / summe), short.MinValue, short.MaxValue);
        }
        return neu;
    }
}
