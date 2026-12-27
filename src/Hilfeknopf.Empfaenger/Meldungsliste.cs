using Hilfeknopf.Vertrag;

namespace Hilfeknopf.Empfaenger;

/// <param name="Dringend">Seit dem letzten Mal neu hinzugekommene dringende Meldungen.</param>
/// <param name="Hinweise">Neue Meldungen "Stört", solche, an die nach einer Stunde erinnert wird, und neue Antworten auf Rückfragen.</param>
internal sealed record Alarme(IReadOnlyList<BetreuerMeldung> Dringend, IReadOnlyList<BetreuerMeldung> Hinweise);

/// <summary>Alle offenen Meldungen und die Entscheidung, wann welche Alarm schlägt. Ohne Oberfläche.</summary>
internal sealed class Meldungsliste {
    public static readonly TimeSpan ErinnernNach = TimeSpan.FromMinutes(60);
    private readonly Dictionary<Guid, BetreuerMeldung> _offen = [];
    // StatusUm gehört dazu: Eine wieder geöffnete Meldung soll noch einmal Alarm schlagen.
    private readonly Dictionary<(Guid Id, DateTime StatusUm), (DateTime Gesehen, bool Erinnert)> _gemeldet = [];
    private readonly HashSet<(Guid, DateTime)> _quittiert = [];
    private readonly HashSet<(Guid, DateTime)> _antworten = [];

    /// <summary>Beim nächsten Abruf mitzugeben.</summary>
    public long Stand { get; private set; }

    /// <summary>Unbeantwortetes zuerst, darin nach Dringlichkeit, darin das Älteste zuerst.</summary>
    public IReadOnlyList<BetreuerMeldung> Offene => [.. _offen.Values
        .OrderBy(m => !Wartet(m)).ThenBy(m => m.Dringlichkeit).ThenBy(m => m.EingegangenUm)];

    public int Neue => _offen.Values.Count(Wartet);

    internal static bool Wartet(BetreuerMeldung m) => m.Status == MeldungsStatus.Angekommen || m.AntwortUm is not null;

    /// <summary>Eine dringende Meldung wartet auf eine Reaktion.</summary>
    public bool Dauerton => _offen.Values.Any(m => m is { Status: MeldungsStatus.Angekommen, Dringlichkeit: Dringlichkeit.Arbeitsunfaehig }
        && !_quittiert.Contains((m.Id, m.StatusUm)));

    /// <returns>Falsch, wenn der Server hinter unserem Stand liegt, etwa nach einer Rücksicherung: von vorn abrufen.</returns>
    public bool Uebernehmen(BetreuerListe antwort) {
        if (antwort.Stand < Stand) {
            _offen.Clear();
            Stand = 0;
            return false;
        }
        Stand = antwort.Stand;
        foreach (var m in antwort.Meldungen) {
            Uebernehmen(m);
        }
        return true;
    }

    public void Uebernehmen(BetreuerMeldung m) {
        if (m.Status == MeldungsStatus.Erledigt) {
            _offen.Remove(m.Id);
        } else {
            _offen[m.Id] = m;
        }
    }

    /// <summary>Bringt den Ton für diese Meldung zum Schweigen, auch wenn der Server gerade nicht antwortet.</summary>
    public void Quittieren(BetreuerMeldung m) => _quittiert.Add((m.Id, m.StatusUm));

    public Alarme Faellig(DateTime jetzt) {
        var (dringend, hinweise) = (new List<BetreuerMeldung>(), new List<BetreuerMeldung>());
        foreach (var m in Offene.Where(m => m.Status == MeldungsStatus.Angekommen)) {
            var schluessel = (m.Id, m.StatusUm);
            var bekannt = _gemeldet.TryGetValue(schluessel, out var stand);
            if (!bekannt) {
                _gemeldet[schluessel] = (jetzt, false);
            }
            switch (m.Dringlichkeit) {
                case Dringlichkeit.Arbeitsunfaehig when !bekannt:
                    dringend.Add(m);
                    break;
                case Dringlichkeit.Stoert when !bekannt:
                    hinweise.Add(m);
                    break;
                case Dringlichkeit.Stoert when !stand.Erinnert && jetzt - stand.Gesehen >= ErinnernNach:
                    _gemeldet[schluessel] = (stand.Gesehen, true);
                    hinweise.Add(m);
                    break;
            }
        }
        hinweise.AddRange(Offene.Where(m => m.AntwortUm is { } um && _antworten.Add((m.Id, um)) && !dringend.Contains(m) && !hinweise.Contains(m)));
        return new Alarme(dringend, hinweise);
    }
}
