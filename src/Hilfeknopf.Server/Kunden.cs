using System.Text.RegularExpressions;
using Hilfeknopf.Vertrag;
using Microsoft.Data.Sqlite;

namespace Hilfeknopf.Server;

/// <param name="Ansage">Name für Anruf und E-Mail, wenn es nicht der des Kunden sein soll.</param>
/// <param name="ZuletztUm">Letzte Verbindung irgendeines Computers.</param>
public sealed record Kunde(
    long Id, string Name, string? Ansage, bool Nachts, string? Ansprechpartner, string? Telefon, string? Notiz,
    int Computer, int Offene, DateTime? ZuletztUm);

/// <param name="Frei">Prozent.</param>
public sealed record Laufwerk(string Name, int Frei) {
    public bool Knapp => Frei < 10;
}

/// <param name="Stand">Von wann die Angaben stammen. Null, wenn es keine Meldung mit Diagnose mehr gibt.</param>
/// <param name="Auffaellig">Was einen Blick wert ist, etwa eine fast volle Platte.</param>
public sealed record Computer(
    long Id, string Rechner, string Benutzer, DateTime AngelegtUm, DateTime ZuletztUm, bool Gesperrt,
    DateTime? Stand, string? Windows, IReadOnlyList<string> Auffaellig, IReadOnlyList<Laufwerk> Laufwerke, IReadOnlyList<AnyDeskZiel> AnyDesk);

public static class KundenGrenzen {
    public const int Ansprechpartner = 200;
    public const int Telefon = 50;
    public const int Notiz = 4000;
}

/// <summary>Die Kundenakte. Alles darin schreibt der Betreuer, nur die Angaben zu den Computern kommen aus Meldungen.</summary>
public sealed partial class Kunden(Datenbank datenbank) {
    private const string Spalten = """
        SELECT k.id, k.name, k.ansage, k.nachts, k.ansprechpartner, k.telefon, k.notiz,
               (SELECT COUNT(*) FROM arbeitsplaetze a WHERE a.kunde_id = k.id AND a.intern = 0) AS computer,
               (SELECT COUNT(*) FROM meldungen m JOIN arbeitsplaetze a ON a.id = m.arbeitsplatz_id
                WHERE a.kunde_id = k.id AND m.status <> 'Erledigt') AS offene,
               (SELECT MAX(zuletzt_um) FROM arbeitsplaetze a WHERE a.kunde_id = k.id AND a.intern = 0) AS zuletzt_um
        FROM kunden k
        """;

    [GeneratedRegex(@"\((?<frei>[0-9]{1,3})[\s\u00A0]?%\)\s*$")]
    private static partial Regex FreiInProzent();

    public List<Kunde> Liste() {
        using var db = datenbank.Oeffnen();
        return db.Zeilen(Spalten + " ORDER BY k.name COLLATE NOCASE", KundeLesen);
    }

    public Kunde? Lesen(long id) {
        using var db = datenbank.Oeffnen();
        return db.Zeilen(Spalten + " WHERE k.id = $id", KundeLesen, ("$id", id)).FirstOrDefault();
    }

    public bool KontaktSpeichern(long id, string? ansprechpartner, string? telefon, string? notiz) {
        using var db = datenbank.Oeffnen();
        return db.Ausfuehren("UPDATE kunden SET ansprechpartner = $wer, telefon = $telefon, notiz = $notiz WHERE id = $id",
            ("$id", id), ("$wer", Leer(ansprechpartner)), ("$telefon", Leer(telefon)), ("$notiz", Leer(notiz))) == 1;
    }

    public List<Computer> Computer(long kunde) {
        using var db = datenbank.Oeffnen();
        return db.Zeilen("""
            SELECT a.id, a.rechner, a.benutzer, a.angelegt_um, a.zuletzt_um, a.gesperrt, m.eingegangen_um AS stand, m.diagnose
            FROM arbeitsplaetze a LEFT JOIN meldungen m ON m.id =
                (SELECT id FROM meldungen WHERE arbeitsplatz_id = a.id AND diagnose IS NOT NULL ORDER BY eingegangen_um DESC LIMIT 1)
            WHERE a.kunde_id = $kunde AND a.intern = 0 ORDER BY a.rechner COLLATE NOCASE, a.benutzer COLLATE NOCASE
            """, z => {
                var diagnose = Fernwartung.DiagnoseLesen(z.TextOderNull("diagnose"));
                return new Computer(z.GetInt64(0), z.Text("rechner"), z.Text("benutzer"), z.Zeit("angelegt_um"), z.Zeit("zuletzt_um"),
                    z.GetInt64(5) != 0, z.ZeitOderNull("stand"), Werte(diagnose, DiagnoseSchluessel.Windows).FirstOrDefault(w => w.Name == "Ausgabe")?.Wert,
                    Auffaelliges(diagnose), Laufwerke(diagnose), Fernwartung.Ziele(diagnose));
            }, ("$kunde", kunde));
    }

    /// <summary>Für die Suche: Name, Ansprechpartner, Notiz und Telefonnummer, diese in jeder Schreibweise.</summary>
    public List<Kunde> Suchen(string suche, int hoechstens) {
        var nummer = Nummer(suche);
        return [.. Liste().Where(k => Passt($"{k.Name}\n{k.Ansprechpartner}\n{k.Notiz}", suche)
            || nummer.Length >= 4 && Nummer(k.Telefon).Contains(nummer, StringComparison.Ordinal)).Take(hoechstens)];
    }

    public List<(long KundeId, string Kunde, string Rechner, string Benutzer)> ComputerSuchen(string suche, int hoechstens) {
        using var db = datenbank.Oeffnen();
        return [.. db.Zeilen("""
            SELECT k.id, k.name, a.rechner, a.benutzer FROM arbeitsplaetze a JOIN kunden k ON k.id = a.kunde_id
            WHERE a.intern = 0 ORDER BY a.rechner COLLATE NOCASE, a.benutzer COLLATE NOCASE
            """, z => (z.GetInt64(0), z.GetString(1), z.GetString(2), z.GetString(3)))
            .Where(c => Passt($"{c.Item3}\n{c.Item4}", suche)).Take(hoechstens)];
    }

    /// <summary>Alle Wörter müssen vorkommen, egal wo und in welcher Schreibung.</summary>
    internal static bool Passt(string text, string suche) => suche.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(wort => text.Contains(wort, StringComparison.OrdinalIgnoreCase));

    /// <summary>Nur die Ziffern, ohne Landesvorwahl und führende Nullen. Leer, wenn Buchstaben dabei sind.</summary>
    private static string Nummer(string? text) {
        if (text is null || text.Any(char.IsLetter)) {
            return "";
        }
        var ziffern = string.Concat(text.Replace("(0)", "", StringComparison.Ordinal).Where(char.IsAsciiDigit));
        var ausland = text.TrimStart().StartsWith('+') || ziffern.StartsWith("00", StringComparison.Ordinal);
        ziffern = ziffern.TrimStart('0');
        return ausland && ziffern.StartsWith("49", StringComparison.Ordinal) ? ziffern[2..] : ziffern;
    }

    internal static IReadOnlyList<string> Auffaelliges(Diagnose? diagnose) => [
        .. Laufwerke(diagnose).Where(l => l.Knapp).Select(l => $"{l.Name}: nur {l.Frei} % frei"),
        .. Werte(diagnose, DiagnoseSchluessel.Windows).Where(w => w is { Name: "Neustart ausstehend", Wert: "ja" }).Select(_ => "Neustart steht aus"),
    ];

    internal static IReadOnlyList<Laufwerk> Laufwerke(Diagnose? diagnose) => [.. Werte(diagnose, DiagnoseSchluessel.Leistung)
        .Where(w => w.Name.StartsWith("Laufwerk ", StringComparison.Ordinal))
        .Select(w => (w.Name, Treffer: FreiInProzent().Match(w.Wert)))
        .Where(w => w.Treffer.Success)
        .Select(w => new Laufwerk(w.Name, Math.Min(100, int.Parse(w.Treffer.Groups["frei"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture))))];

    private static IEnumerable<DiagnoseWert> Werte(Diagnose? diagnose, string gruppe) =>
        (diagnose?.Gruppen ?? []).Where(g => g.Schluessel == gruppe).SelectMany(g => g.Werte);

    private static string? Leer(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static Kunde KundeLesen(SqliteDataReader z) => new(
        z.GetInt64(0), z.Text("name"), z.TextOderNull("ansage"), z.GetInt64(3) != 0,
        z.TextOderNull("ansprechpartner"), z.TextOderNull("telefon"), z.TextOderNull("notiz"), z.GetInt32(7), z.GetInt32(8), z.ZeitOderNull("zuletzt_um"));
}
