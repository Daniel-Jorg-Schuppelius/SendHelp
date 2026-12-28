using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SendHelp.Empfaenger;

/// <summary>Server und Schlüssel des Empfängers, über DPAPI an den Windows-Benutzer gebunden.</summary>
internal sealed record Einstellungen(string Server, string Schluessel) {
    private static readonly byte[] Zusatz = Encoding.UTF8.GetBytes("SendHelp.Empfaenger.v1");

    public static Einstellungen? Laden(string pfad) {
        try {
            return JsonSerializer.Deserialize<Einstellungen>(ProtectedData.Unprotect(File.ReadAllBytes(pfad), Zusatz, DataProtectionScope.CurrentUser));
        } catch (Exception e) when (e is IOException or CryptographicException or JsonException or UnauthorizedAccessException) {
            return null; // Fehlt oder stammt von einem anderen Benutzer: neu einrichten.
        }
    }

    public void Speichern(string pfad) {
        Directory.CreateDirectory(Path.GetDirectoryName(pfad)!);
        File.WriteAllBytes(pfad, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(this), Zusatz, DataProtectionScope.CurrentUser));
    }
}
