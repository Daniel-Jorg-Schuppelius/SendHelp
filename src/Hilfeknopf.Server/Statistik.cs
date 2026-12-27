using System.Globalization;

namespace Hilfeknopf.Server;

/// <param name="Beschreibung">Ausführlicher Name für Tooltip und Vorleser.</param>
/// <param name="Wert">Null, wenn es für diesen Abschnitt nichts zu messen gab.</param>
/// <param name="Dringend">Teil des Werts, der farbig abgesetzt wird.</param>
/// <param name="Ziel">Eigene Seite mit den Einzelheiten.</param>
public sealed record Punkt(string Name, string Beschreibung, int? Wert, int Dringend = 0, string? Ziel = null);

/// <param name="Reaktion">Mittlere Minuten bis zur ersten Reaktion, nur aus der Servicezeit und ohne selbst Angelegtes.</param>
public sealed record Monatswerte(int Meldungen, int? Reaktion, int Minuten);

/// <param name="Vormonat">Nur bis zum selben Tag, sonst sähe jeder Monatsanfang schlecht aus.</param>
/// <param name="VormonatBis">Letzter Tag, der im Vormonat zählt.</param>
/// <param name="MeisteZeit">Kunde mit der meisten erfassten Zeit in diesem Monat.</param>
public sealed record Auswertung(
    IReadOnlyList<Punkt> Meldungen, IReadOnlyList<Punkt> JeKunde, IReadOnlyList<Punkt> Minuten,
    Monatswerte Monat, Monatswerte Vormonat, DateOnly VormonatBis, Punkt? MeisteZeit);

/// <summary>Zahlen für die Graphen, bei jedem Aufruf aus den vorhandenen Meldungen gerechnet. Gelöschtes fehlt darin.</summary>
public sealed class Statistik(Datenbank datenbank, Servicezeiten zeiten, TimeProvider uhr) {
    public const int Wochen = 12;
    private const int Monate = 6;
    private const int KundenEinzeln = 6;

    private static readonly string[] Monatsnamen = ["Jan", "Feb", "Mär", "Apr", "Mai", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dez"];

    public Auswertung Rechnen() {
        var heute = DateOnly.FromDateTime(zeiten.Ortszeit(uhr.GetUtcNow().UtcDateTime));
        var montag = heute.AddDays(-((int)heute.DayOfWeek + 6) % 7);
        var beginn = montag.AddDays(-7 * (Wochen - 1));
        var monat = new DateOnly(heute.Year, heute.Month, 1).AddMonths(1 - Monate);

        using var db = datenbank.Oeffnen();
        // Etwas großzügiger geholt und dann in Ortszeit einsortiert.
        var meldungen = db.Zeilen("""
            SELECT k.id, k.name AS kunde, m.dringlichkeit = 'Arbeitsunfaehig' AS dringend, m.eingegangen_um, (SELECT MIN(um) FROM verlauf v WHERE v.meldung_id = m.id AND v.status <> 'Angekommen' AND m.herkunft IS NULL) AS reaktion_um
            FROM meldungen m JOIN arbeitsplaetze a ON a.id = m.arbeitsplatz_id JOIN kunden k ON k.id = a.kunde_id WHERE m.eingegangen_um >= $ab
            """, z => (KundeId: z.GetInt64(0), Kunde: z.Text("kunde"), Dringend: z.GetInt64(2) != 0, Um: z.Zeit("eingegangen_um"), Reaktion: z.ZeitOderNull("reaktion_um")),
            ("$ab", beginn.AddDays(-1).ToDateTime(TimeOnly.MinValue).Millisekunden()))
            .Select(m => (m.KundeId, m.Kunde, m.Dringend, m.Um, m.Reaktion, Tag: DateOnly.FromDateTime(zeiten.Ortszeit(m.Um)))).Where(m => m.Tag >= beginn).ToList();

        var jeWoche = new List<Punkt>();
        for (var w = 0; w < Wochen; w++) {
            var tag = beginn.AddDays(7 * w);
            var kw = ISOWeek.GetWeekOfYear(tag.ToDateTime(TimeOnly.MinValue)).ToString(CultureInfo.InvariantCulture);
            var name = $"KW {kw} ab {tag.ToString("dd.MM.", CultureInfo.InvariantCulture)}";
            var darin = meldungen.Where(m => m.Tag >= tag && m.Tag < tag.AddDays(7)).ToList();
            jeWoche.Add(new Punkt(kw, name, darin.Count, darin.Count(m => m.Dringend), $"/meldungen?alle=true&woche={Zeiten.Tagestext(tag)}"));
        }

        var kunden = meldungen.GroupBy(m => (m.KundeId, m.Kunde))
            .Select(g => new Punkt(g.Key.Kunde, g.Key.Kunde, g.Count(), g.Count(m => m.Dringend), $"/kunden/{g.Key.KundeId}"))
            .OrderByDescending(p => p.Wert).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (kunden.Count > KundenEinzeln + 1) {
            var rest = kunden[KundenEinzeln..];
            kunden = [.. kunden[..KundenEinzeln], new Punkt("Weitere", $"{rest.Count} weitere Kunden", rest.Sum(p => p.Wert), rest.Sum(p => p.Dringend))];
        }

        var minuten = db.Zeilen("SELECT substr(tag, 1, 7), SUM(minuten) FROM zeiten WHERE tag >= $ab GROUP BY 1",
            z => (Monat: z.GetString(0), Summe: z.GetInt32(1)), ("$ab", Zeiten.Tagestext(monat))).ToDictionary(z => z.Monat, z => z.Summe);
        var jeMonat = Enumerable.Range(0, Monate).Select(monat.AddMonths).Select(m => new Punkt(Monatsnamen[m.Month - 1],
            $"{Monatsnamen[m.Month - 1]} {m.Year}", minuten.GetValueOrDefault(Zeiten.Tagestext(m)[..7])));

        var erster = new DateOnly(heute.Year, heute.Month, 1);
        Monatswerte Werte(DateOnly von, DateOnly bis) {
            var darin = meldungen.Where(m => m.Tag >= von && m.Tag <= bis).ToList();
            // Was nachts oder am Wochenende kommt, wartet zu Recht und würde die Zahl nur verfälschen.
            return new Monatswerte(darin.Count,
                Median(darin.Where(m => m.Reaktion is not null && zeiten.BesetztSeit(m.Um) is not null).Select(m => (m.Reaktion!.Value - m.Um).TotalMinutes)),
                (int)db.Wert<long>("SELECT COALESCE(SUM(minuten), 0) FROM zeiten WHERE tag >= $von AND tag <= $bis",
                    ("$von", Zeiten.Tagestext(von)), ("$bis", Zeiten.Tagestext(bis))));
        }
        var vormonatBis = heute.AddMonths(-1); // Am 31. ist das der letzte Tag des kürzeren Vormonats.
        var meiste = db.Zeilen("""
            SELECT k.id, k.name, SUM(z.minuten) FROM zeiten z JOIN kunden k ON k.id = z.kunde_id
            WHERE z.tag >= $ab GROUP BY k.id ORDER BY 3 DESC, k.name COLLATE NOCASE LIMIT 1
            """, z => new Punkt(z.GetString(1), z.GetString(1), z.GetInt32(2), 0, $"/kunden/{z.GetInt64(0)}"), ("$ab", Zeiten.Tagestext(erster))).FirstOrDefault();

        return new Auswertung(jeWoche, kunden, [.. jeMonat], Werte(erster, heute), Werte(erster.AddMonths(-1), vormonatBis), vormonatBis, meiste);
    }

    internal static int? Median(IEnumerable<double> werte) {
        var liste = werte.Order().ToList();
        return liste.Count == 0 ? null : (int)Math.Round((liste[(liste.Count - 1) / 2] + liste[liste.Count / 2]) / 2, MidpointRounding.AwayFromZero);
    }
}
