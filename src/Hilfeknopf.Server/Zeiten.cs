using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Hilfeknopf.Server;

/// <param name="MeldungId">Null ohne Meldung oder wenn deren Frist abgelaufen ist.</param>
/// <param name="Tag">Kalendertag beim Betreuer.</param>
/// <param name="Wofuer">Schreibt der Betreuer. Der Meldungstext kommt nie von selbst hierher.</param>
public sealed record Zeiteintrag(long Id, long KundeId, string Kunde, Guid? MeldungId, DateOnly Tag, int Minuten, string? Wofuer);

/// <summary>Erfasste Arbeitszeit je Kunde, als Grundlage für die Rechnung.</summary>
public sealed class Zeiten(Datenbank datenbank) {
    public const int MinutenHoechstens = 24 * 60;
    public const int WofuerZeichen = 200;
    private const string TagFormat = "yyyy-MM-dd";

    private const string Spalten = "SELECT z.*, k.name AS kunde FROM zeiten z JOIN kunden k ON k.id = z.kunde_id ";

    public void Eintragen(long kunde, Guid? meldung, DateOnly tag, int minuten, string? wofuer) {
        using var db = datenbank.Oeffnen();
        db.Ausfuehren("INSERT INTO zeiten (kunde_id, meldung_id, tag, minuten, wofuer) VALUES ($kunde, $meldung, $tag, $minuten, $wofuer)",
            ("$kunde", kunde), ("$meldung", meldung?.ToString()), ("$tag", Tagestext(tag)), ("$minuten", minuten),
            ("$wofuer", string.IsNullOrWhiteSpace(wofuer) ? null : wofuer.Trim()));
    }

    public bool Loeschen(long id) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("DELETE FROM zeiten WHERE id = $id", ("$id", id)) == 1;
    }

    public List<Zeiteintrag> ZurMeldung(Guid id) {
        using var db = datenbank.Oeffnen();
        return db.Zeilen(Spalten + "WHERE z.meldung_id = $id ORDER BY z.tag, z.id", Lesen, ("$id", id.ToString()));
    }

    /// <param name="monat">Irgendein Tag darin.</param>
    public List<Zeiteintrag> Monat(DateOnly monat, long? kunde = null) {
        var erster = new DateOnly(monat.Year, monat.Month, 1);
        using var db = datenbank.Oeffnen();
        return db.Zeilen(Spalten + """
            WHERE z.tag >= $von AND z.tag < $bis AND ($kunde IS NULL OR z.kunde_id = $kunde)
            ORDER BY k.name COLLATE NOCASE, z.tag, z.id
            """, Lesen, ("$von", Tagestext(erster)), ("$bis", Tagestext(erster.AddMonths(1))), ("$kunde", kunde));
    }

    /// <summary>Für Excel: mit BOM und Strichpunkt, sonst stimmen im deutschen Excel weder Umlaute noch Spalten.</summary>
    public static byte[] AlsCsv(IEnumerable<Zeiteintrag> zeiten) {
        var text = new StringBuilder("Datum;Kunde;Minuten;Stunden;Wofür\r\n");
        foreach (var z in zeiten) {
            text.Append(z.Tag.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)).Append(';').Append(Feld(z.Kunde)).Append(';')
                .Append(z.Minuten).Append(';').Append((z.Minuten / 60m).ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',')).Append(';')
                .Append(Feld(z.Wofuer ?? "")).Append("\r\n");
        }
        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>Beginnt ein Text wie eine Formel, würde Excel ihn ausführen. Der Apostroph davor verhindert das.</summary>
    private static string Feld(string text) =>
        $"\"{(text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" : "")}{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    public static string Dauer(int minuten) => string.Create(CultureInfo.InvariantCulture, $"{minuten / 60}:{minuten % 60:00} Std.");

    internal static string Tagestext(DateOnly tag) => tag.ToString(TagFormat, CultureInfo.InvariantCulture);

    public static DateOnly? TagLesen(string? text) =>
        DateOnly.TryParseExact(text, TagFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var tag) ? tag : null;

    private static Zeiteintrag Lesen(SqliteDataReader z) => new(
        z.GetInt64(0), z.GetInt64(1), z.Text("kunde"), z.TextOderNull("meldung_id") is { } id ? Guid.Parse(id) : null,
        TagLesen(z.Text("tag"))!.Value, z.GetInt32(4), z.TextOderNull("wofuer"));
}
