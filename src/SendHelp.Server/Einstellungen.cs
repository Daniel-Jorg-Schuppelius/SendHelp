using SendHelp.Vertrag;

namespace SendHelp.Server;

public sealed class Grenzwerte {
    public int ArbeitsplaetzeJeKunde { get; set; } = 200;

    /// <summary>Neue und wieder geöffnete Meldungen in zehn Minuten.</summary>
    public int AlarmeJeArbeitsplatz { get; set; } = 10;
    /// <summary>Antworten auf Rückfragen. Mehr als bei Meldungen, denn im Chat folgen kurze Sätze schnell aufeinander.</summary>
    public int AntwortenJeArbeitsplatz { get; set; } = 40;
    public int AlarmeJeKunde { get; set; } = 60;

    /// <summary>Je IP-Adresse, bremst das Raten von Kundencodes. Bei einer Verteilung kommen viele PCs eines Kunden von derselben Adresse.</summary>
    public int RegistrierungenJeMinute { get; set; } = 60;
}

/// <summary>Wann jemand da ist. Die Webseite ändert die Werte im laufenden Betrieb, siehe <see cref="Servicespeicher"/>.</summary>
public sealed class Servicezeiten {
    public string Zeitzone { get; set; } = "Europe/Berlin";
    public DayOfWeek[] Tage { get; set; } = [];
    public TimeOnly Von { get; set; } = new(8, 0);
    public TimeOnly Bis { get; set; } = new(17, 0);
    public string? Hinweis { get; set; }

    /// <summary>Dessen gesetzliche Feiertage sind frei. Ohne Angabe zählen keine.</summary>
    public Bundesland? Land { get; set; }

    /// <summary>Urlaub und andere freie Tage. Wird nur als Ganzes ersetzt, damit niemand eine halbe Liste liest.</summary>
    internal IReadOnlyList<Schliesszeit> Schliesszeiten { get; set; } = [];

    /// <returns>Warum an diesem Tag geschlossen ist, oder null. Das Wochenende zählt hier nicht.</returns>
    public string? Frei(DateOnly tag) =>
        Schliesszeiten.FirstOrDefault(s => s.Umfasst(tag))?.Name ?? (Land is { } land ? Feiertage.Am(tag, land) : null);

    public bool IstServicetag(DateOnly tag) => Tage.Contains(tag.DayOfWeek) && Frei(tag) is null;

    /// <summary>Bei der Umstellung auf Sommerzeit gibt es eine Stunde des Tages nicht, dann gilt die danach.</summary>
    public DateTime Utc(DateTime ortszeit) {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Zeitzone);
        return TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(ortszeit) ? ortszeit.AddHours(1) : ortszeit, zone);
    }

    public Info Auskunft(DateTime jetztUtc) {
        var ortszeit = Ortszeit(jetztUtc);
        var besetzt = Besetzt(ortszeit);
        return new Info(Tage, Von, Bis, besetzt, besetzt ? null : NaechsterBeginn(ortszeit), Hinweis);
    }

    public DateTime Ortszeit(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(Zeitzone));

    /// <summary>Wann die laufende Servicezeit begann, oder null außerhalb davon.</summary>
    public DateTime? BesetztSeit(DateTime jetztUtc) {
        var ortszeit = Ortszeit(jetztUtc);
        return Besetzt(ortszeit) ? jetztUtc - (TimeOnly.FromDateTime(ortszeit) - Von) : null;
    }

    private bool Besetzt(DateTime ortszeit) {
        var uhrzeit = TimeOnly.FromDateTime(ortszeit);
        return uhrzeit >= Von && uhrzeit < Bis && IstServicetag(DateOnly.FromDateTime(ortszeit));
    }

    private DateTime? NaechsterBeginn(DateTime ortszeit) {
        for (var tag = 0; tag <= 400; tag++) { // Länger als jede Schließzeit.
            var beginn = ortszeit.Date.AddDays(tag) + Von.ToTimeSpan();
            if (beginn > ortszeit && IstServicetag(DateOnly.FromDateTime(beginn))) {
                return Utc(beginn);
            }
        }
        return null;
    }
}
