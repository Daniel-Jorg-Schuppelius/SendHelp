using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Hilfeknopf.Server.Web;

/// <summary>Wann jemand da ist, welche Feiertage gelten und wann Urlaub ist.</summary>
public sealed class ServicezeitenModel(Servicezeiten zeiten, Servicespeicher speicher, Termine termine, Ansicht ansicht) : PageModel {
    public static readonly DayOfWeek[] Woche = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    public IReadOnlyCollection<DayOfWeek> Tage { get; private set; } = zeiten.Tage;
    public string? Von { get; private set; } = Zeiten.Uhrtext(zeiten.Von);
    public string? Bis { get; private set; } = Zeiten.Uhrtext(zeiten.Bis);
    public string? Hinweis { get; private set; } = zeiten.Hinweis;
    public Bundesland? Land { get; private set; } = zeiten.Land;
    public (string? Von, string? Bis, string? Name) Neu { get; private set; }

    public string? Fehler { get; private set; }
    public bool Gespeichert { get; private set; }

    public string Jetzt { get; private set; } = "";
    public IReadOnlyList<(Schliesszeit Zeit, int Termine)> Schliesszeiten { get; private set; } = [];
    public IReadOnlyList<(DateOnly Tag, string Name)> Feiertage { get; private set; } = [];

    public void OnGet(bool gespeichert) => (Gespeichert, _) = (gespeichert, Laden());

    public IActionResult OnPost(DayOfWeek[] tage, string? von, string? bis, string? hinweis, Bundesland? land) {
        if ((Fehler = speicher.Speichern(tage, Zeiten.UhrLesen(von), Zeiten.UhrLesen(bis), hinweis, land is { } l && Enum.IsDefined(l) ? l : null)) is null) {
            return RedirectToPage(new { gespeichert = true });
        }
        (Tage, Von, Bis, Hinweis, Land) = (tage, von, bis, hinweis, land);
        return Laden();
    }

    public IActionResult OnPostFrei(string? von, string? bis, string? name) {
        if (!string.IsNullOrEmpty(bis) && Zeiten.TagLesen(bis) is null) {
            Fehler = "Den letzten Tag gibt es nicht.";
        } else if ((Fehler = speicher.SchliesszeitSpeichern(Zeiten.TagLesen(von), Zeiten.TagLesen(bis), name)) is null) {
            return RedirectToPage(null, null, null, "frei");
        }
        Neu = (von, bis, name);
        return Laden();
    }

    public IActionResult OnPostFreiLoeschen(long id) {
        speicher.SchliesszeitLoeschen(id);
        return RedirectToPage(null, null, null, "frei");
    }

    private PageResult Laden() {
        var jetzt = ansicht.Jetzt.UtcDateTime;
        var info = zeiten.Auskunft(jetzt);
        Jetzt = info.Besetzt ? $"Gerade ist Servicezeit, bis {Zeiten.Uhrtext(info.Bis)} Uhr."
            : $"Gerade ist keine Servicezeit{(zeiten.Frei(ansicht.Heute) is { } grund ? $" ({grund})" : "")}."
              + (info.WiederBesetztUm is { } wieder ? $" Weiter geht es am {ansicht.Terminlang(wieder)}." : "");
        // Vergangenes bleibt gespeichert, denn die Auswertung rechnet damit, steht hier aber nicht mehr im Weg.
        Schliesszeiten = [.. zeiten.Schliesszeiten.Where(s => s.Bis >= ansicht.Heute)
            .Select(s => (s, termine.Zwischen(ansicht.Tagesbeginn(s.Von), ansicht.Tagesbeginn(s.Bis.AddDays(1))).Count(t => !t.Erledigt)))];
        Feiertage = zeiten.Land is not { } land ? [] : [.. Server.Feiertage.Im(ansicht.Heute.Year, land).Concat(Server.Feiertage.Im(ansicht.Heute.Year + 1, land))
            .Where(f => f.Tag >= ansicht.Heute && f.Tag < ansicht.Heute.AddYears(1))];
        return Page();
    }
}

/// <summary>Wer den Dienst aufgerufen hat. Nur zum Ansehen, gelöscht wird allein nach der Frist.</summary>
public sealed class ZugriffeModel(Zugriffsprotokoll protokoll, Loeschfristen fristen) : PageModel {
    public const string Alle = "alle";
    public const int AdressenHoechstens = 200;
    public const int ZeilenHoechstens = 300;

    /// <summary>Null steht für alle vorhandenen Tage.</summary>
    public DateOnly? Tag { get; private set; }
    public string? Art { get; private set; }
    public string? Adresse { get; private set; }
    public bool ZuGross { get; private set; }
    public int Frist => fristen.Zugriff;
    public IReadOnlyList<DateOnly> Tage { get; private set; } = [];
    public IReadOnlyList<Besucher> Besucher { get; private set; } = [];
    public int Adressen { get; private set; }

    /// <summary>Die neuesten zuerst, nur mit gewählter Adresse.</summary>
    public IReadOnlyList<Zugriff> Zeilen { get; private set; } = [];

    public IActionResult OnGet(string? tag, string? art) => Laden(tag, art, null);

    /// <summary>Die Adresse kommt nur per POST, wie jeder Suchbegriff: So steht sie in keinem Protokoll davor.</summary>
    public IActionResult OnPost(string? adresse, string? tag, string? art) => Laden(tag, art, System.Net.IPAddress.TryParse(adresse, out var ip) ? ip.ToString() : null);

    private IActionResult Laden(string? tag, string? art, string? adresse) {
        if (tag is not (null or "" or Alle) && Zeiten.TagLesen(tag) is null) {
            return NotFound();
        }
        Art = art is "zugang" or "abgewiesen" ? art : null;
        Adresse = adresse;
        Tage = [.. protokoll.Tage().Append(protokoll.Heute).Distinct().OrderDescending()];
        Tag = tag == Alle ? null : Zeiten.TagLesen(tag) ?? protokoll.Heute;
        DateOnly[] gewaehlt = Tag is { } t ? [t] : [.. Tage];
        if (Tag is null && protokoll.Groesse() > Zugriffsprotokoll.LesenHoechstens) {
            ZuGross = true;
            return Page();
        }
        var (besucher, letzte) = protokoll.Auswerten(gewaehlt, adresse, ZeilenHoechstens);
        Zeilen = letzte;
        var passende = besucher.Where(b => Art switch { "zugang" => b.Zugang != Zugang.Keiner, "abgewiesen" => b.Zugang == Zugang.Keiner, _ => true }).ToList();
        Adressen = passende.Count;
        Besucher = adresse is null ? [.. passende.OrderByDescending(b => b.Zuletzt).Take(AdressenHoechstens)] : besucher;
        return Page();
    }

    public static string Ergebnis(Zugriff z) => z.Fehlanmeldung ? "Falsche Anmeldung"
        : z.Art == Zugang.Webseite && z.Methode == "POST" && z.Status == 302 ? "Angemeldet"
        : z.Status switch {
            499 => "Abgebrochen",
            401 or 403 => $"Abgelehnt ({z.Status})",
            404 => "Gibt es nicht (404)",
            429 => "Gesperrt, zu oft (429)",
            >= 500 => $"Fehler ({z.Status})",
            >= 400 => $"Abgewiesen ({z.Status})",
            >= 300 => $"Weitergeleitet ({z.Status})",
            _ => $"Beantwortet ({z.Status})",
        };
}

/// <summary>Bereitet noch nicht abgerechnete Zeiten für workDiary auf.</summary>
public sealed class UebergabeModel(Uebergabe uebergabe, Zeiten zeiten, Kunden kunden, Ansicht ansicht) : PageModel {
    public DateOnly? Monat { get; private set; }
    public long? Kunde { get; private set; }
    public string? Mail { get; private set; }
    public string? Fehler { get; private set; }
    public int? Fertig { get; private set; }
    public IReadOnlyList<Uebergabezeile> Zeilen { get; private set; } = [];
    public IReadOnlyDictionary<long, string> Projekte { get; private set; } = new Dictionary<long, string>();

    public string Auswahl => (Monat is { } m ? $"?monat={ZeitenModel.Kurz(m)}" : "?offen=true") + (Kunde is { } k ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"&kunde={k}") : "");

    public IActionResult OnGet(string? monat, long? kunde, int? fertig) {
        if (!string.IsNullOrEmpty(monat) && Zeiten.TagLesen(monat + "-01") is not { Year: > 2000 and < 9000 }) {
            return NotFound();
        }
        (Monat, Kunde, Fertig, Mail) = (Zeiten.TagLesen(monat + "-01"), kunde, fertig, uebergabe.Mail);
        Zeilen = uebergabe.Planen([.. (Monat is { } m ? zeiten.Monat(m, kunde) : zeiten.NichtAbgerechnet(kunde)).Where(z => z.AbgerechnetUm is null)]);
        Projekte = kunden.Projekte();
        return Page();
    }

    public IActionResult OnPostZuordnung(string? monat, long? kunde, string? mail, Dictionary<long, string?> projekt) {
        mail = mail?.Trim() ?? "";
        if (mail.Length > 0 && !Vertrag.Mailadresse.Gueltig(mail) || projekt.Values.Any(p => p?.Length > KundenGrenzen.Projekt)) {
            Fehler = mail.Length > 0 && !Vertrag.Mailadresse.Gueltig(mail) ? "Die E-Mail-Adresse stimmt nicht." : "Ein Projekt ist zu lang.";
            return OnGet(monat, kunde, null);
        }
        uebergabe.Mail = mail;
        foreach (var (id, wert) in projekt) {
            kunden.ProjektSetzen(id, wert);
        }
        return RedirectToPage(new { monat, kunde });
    }

    /// <param name="ids">Genau die gezeigten. Was inzwischen dazukam, bleibt für das nächste Mal.</param>
    public IActionResult OnPostDatei(string? monat, long? kunde, string? ids) {
        var liste = Gezeigte(ids);
        if (uebergabe.Mail is null || liste.Count == 0) {
            Fehler = liste.Count == 0 ? "Davon ist nichts mehr offen." : "Trag zuerst ein, mit welcher E-Mail-Adresse du in workDiary geführt wirst.";
            return OnGet(monat, kunde, null);
        }
        return File(uebergabe.Datei(liste), "text/csv; charset=utf-8", $"workdiary-{Zeiten.Tagestext(ansicht.Heute)}.csv");
    }

    public IActionResult OnPostFertig(string? monat, long? kunde, string? ids) {
        var liste = Gezeigte(ids);
        zeiten.Abrechnen(liste.Select(z => z.Id), ansicht.Jetzt.UtcDateTime);
        return RedirectToPage(new { monat, kunde, fertig = liste.Count });
    }

    private List<Zeiteintrag> Gezeigte(string? ids) {
        var nummern = (ids ?? "").Split(',').Select(t => long.TryParse(t, out var nr) ? nr : 0).ToHashSet();
        return zeiten.NichtAbgerechnet().FindAll(z => nummern.Contains(z.Id));
    }
}
