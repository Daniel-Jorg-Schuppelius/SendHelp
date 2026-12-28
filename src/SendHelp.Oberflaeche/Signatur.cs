using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SendHelp.Oberflaeche;

/// <summary>Liest, wer eine Programmdatei signiert hat (Authenticode). Aus DataSend übernommen.</summary>
internal static class Signatur {
    private static readonly Guid Pruefart = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    // Unbekannter Aussteller oder abgelaufen: Beides meldet Windows erst, wenn die Signatur zum Inhalt passt.
    private const int UnbekannterAussteller = unchecked((int)0x800B0109);
    private const int KetteUnvollstaendig = unchecked((int)0x800B010A);
    private const int Abgelaufen = unchecked((int)0x800B0101);

    /// <returns>Der öffentliche Schlüssel als Hashwert, er übersteht eine Verlängerung des Zertifikats. Null, wenn die Datei
    /// nicht signiert ist oder danach verändert wurde.</returns>
    public static string? Schluessel(string datei) {
        if (Pruefen(datei) is not (0 or UnbekannterAussteller or KetteUnvollstaendig or Abgelaufen)) {
            return null;
        }
        try {
#pragma warning disable SYSLIB0057 // Für das Zertifikat einer signierten Datei gibt es keinen neueren Weg.
            using var roh = X509Certificate.CreateFromSignedFile(datei);
            using var zertifikat = new X509Certificate2(roh);
#pragma warning restore SYSLIB0057
            return Convert.ToHexString(SHA256.HashData(zertifikat.PublicKey.ExportSubjectPublicKeyInfo()));
        } catch (CryptographicException) {
            return null;
        }
    }

    private static int Pruefen(string datei) {
        var ziel = Marshal.AllocHGlobal(Marshal.SizeOf<Dateiangabe>());
        var auftrag = Marshal.AllocHGlobal(Marshal.SizeOf<Auftrag>());
        Marshal.StructureToPtr(new Dateiangabe { Groesse = (uint)Marshal.SizeOf<Dateiangabe>(), Pfad = datei }, ziel, false);
        try {
            var daten = new Auftrag {
                Groesse = (uint)Marshal.SizeOf<Auftrag>(),
                Dialoge = 2, // keine
                Art = 1, // Datei
                Ziel = ziel,
                Schritt = 1, // prüfen
                Schalter = 0x1000 | 0x10, // nichts aus dem Netz nachladen, keine Sperrlisten
            };
            Marshal.StructureToPtr(daten, auftrag, false);
            var art = Pruefart;
            var ergebnis = WinVerifyTrust(IntPtr.Zero, ref art, auftrag);
            daten = Marshal.PtrToStructure<Auftrag>(auftrag);
            daten.Schritt = 2; // Den Zustand der Prüfung wieder freigeben.
            Marshal.StructureToPtr(daten, auftrag, true);
            _ = WinVerifyTrust(IntPtr.Zero, ref art, auftrag);
            return ergebnis;
        } finally {
            Marshal.DestroyStructure<Dateiangabe>(ziel);
            Marshal.FreeHGlobal(ziel);
            Marshal.FreeHGlobal(auftrag);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Dateiangabe {
        public uint Groesse;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string Pfad;
        public IntPtr Datei;
        public IntPtr Kennung;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Auftrag {
        public uint Groesse;
        public IntPtr Richtlinie, Sip;
        public uint Dialoge, Sperrpruefung, Art;
        public IntPtr Ziel;
        public uint Schritt;
        public IntPtr Zustand, Adresse;
        public uint Schalter, Zweck;
        public IntPtr Einstellungen;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WinVerifyTrust(IntPtr fenster, ref Guid art, IntPtr auftrag);
}
