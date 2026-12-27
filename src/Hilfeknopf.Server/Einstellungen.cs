using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Server;

public sealed class Grenzwerte {
    public int ArbeitsplaetzeJeKunde { get; set; } = 200;

    /// <summary>Neue und wieder geöffnete Meldungen in zehn Minuten.</summary>
    public int AlarmeJeArbeitsplatz { get; set; } = 10;
    public int AlarmeJeKunde { get; set; } = 60;

    /// <summary>Je IP-Adresse, bremst das Raten von Kundencodes. Bei einer Verteilung kommen viele PCs eines Kunden von derselben Adresse.</summary>
    public int RegistrierungenJeMinute { get; set; } = 60;
}

/// <summary>Feiertage kennt der Dienst nicht; dafür ist der Hinweis da.</summary>
public sealed class Servicezeiten {
    public string Zeitzone { get; set; } = "Europe/Berlin";
    public DayOfWeek[] Tage { get; set; } = [];
    public TimeOnly Von { get; set; } = new(8, 0);
    public TimeOnly Bis { get; set; } = new(17, 0);
    public string? Hinweis { get; set; }

    public Info Auskunft(DateTime jetztUtc) {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Zeitzone);
        var ortszeit = TimeZoneInfo.ConvertTimeFromUtc(jetztUtc, zone);
        var besetzt = Besetzt(ortszeit);
        return new Info(Tage, Von, Bis, besetzt, besetzt ? null : NaechsterBeginn(ortszeit, zone), Hinweis);
    }

    public DateTime Ortszeit(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(Zeitzone));

    /// <summary>Wann die laufende Servicezeit begann, oder null außerhalb davon.</summary>
    public DateTime? BesetztSeit(DateTime jetztUtc) {
        var ortszeit = Ortszeit(jetztUtc);
        return Besetzt(ortszeit) ? jetztUtc - (TimeOnly.FromDateTime(ortszeit) - Von) : null;
    }

    private bool Besetzt(DateTime ortszeit) {
        var uhrzeit = TimeOnly.FromDateTime(ortszeit);
        return Tage.Contains(ortszeit.DayOfWeek) && uhrzeit >= Von && uhrzeit < Bis;
    }

    private DateTime? NaechsterBeginn(DateTime ortszeit, TimeZoneInfo zone) {
        for (var tag = 0; tag <= 7; tag++) {
            var beginn = ortszeit.Date.AddDays(tag) + Von.ToTimeSpan();
            if (beginn <= ortszeit || !Tage.Contains(beginn.DayOfWeek)) {
                continue;
            }
            // Bei der Umstellung auf Sommerzeit gibt es eine Stunde des Tages nicht.
            return TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(beginn) ? beginn.AddHours(1) : beginn, zone);
        }
        return null;
    }
}
