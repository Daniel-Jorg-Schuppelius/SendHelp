using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Html;

namespace Hilfeknopf.Server.Web;

/// <summary>Zeichnet Säulen und Balken als SVG auf dem Server, damit sie auch ohne Skript und Bibliothek dastehen. Farben stehen im Stylesheet.</summary>
public static class Diagramm {
    private const int Breite = 360, Hoehe = 150, Oben = 20, Unten = 22;

    /// <param name="titel">Beschreibt das Bild für Vorleser, gefolgt von allen Werten.</param>
    /// <param name="anzeige">Wie ein Wert über der Säule steht.</param>
    public static IHtmlContent Saeulen(string titel, IReadOnlyList<Punkt> punkte, Func<int, string> anzeige) {
        var hoechster = Math.Max(1, punkte.Max(p => p.Wert ?? 0));
        var feld = (double)Breite / punkte.Count;
        var dicke = Math.Min(24, feld * 0.7);
        var svg = Kopf(titel, punkte, anzeige, Breite, Hoehe, "saeulen");
        svg.Append(CultureInfo.InvariantCulture, $"<line class=\"achse\" x1=\"0\" x2=\"{Breite}\" y1=\"{Hoehe - Unten}\" y2=\"{Hoehe - Unten}\"/>");
        for (var i = 0; i < punkte.Count; i++) {
            var (p, mitte) = (punkte[i], (i + 0.5) * feld);
            var name = Text($"{p.Beschreibung}: {Wert(p, anzeige)}");
            var ziel = p is { Ziel: not null, Wert: > 0 } ? Text(p.Ziel) : null;
            svg.Append(ziel is null ? "<g>" : $"<a href=\"{ziel}\" aria-label=\"{name}\">").Append("<title>").Append(name).Append("</title>");
            // Auch über und neben einer kurzen Säule soll der Klick treffen.
            svg.Append(CultureInfo.InvariantCulture, $"<rect class=\"feld\" x=\"{i * feld:0.#}\" y=\"0\" width=\"{feld:0.#}\" height=\"{Hoehe}\"/>");
            if (p.Wert is > 0 and var wert) {
                var h = Math.Max(2, (double)wert / hoechster * (Hoehe - Oben - Unten));
                var (x, y, r) = (mitte - dicke / 2, Hoehe - Unten - h, Math.Min(4, h));
                // Oben rund, an der Achse gerade.
                var dringend = p.Dringend >= wert ? 0 : (double)p.Dringend / wert * h;
                var klasse = p.Dringend >= wert ? "dringend" : "wert";
                svg.Append(CultureInfo.InvariantCulture, $"<path class=\"{klasse}\" d=\"M{x:0.#} {Hoehe - Unten}V{y + r:0.#}q0 {-r:0.#} {r:0.#} {-r:0.#}h{dicke - 2 * r:0.#}q{r:0.#} 0 {r:0.#} {r:0.#}V{Hoehe - Unten}z\"/>");
                if (dringend > 0) {
                    svg.Append(CultureInfo.InvariantCulture, $"<rect class=\"dringend\" x=\"{x:0.#}\" y=\"{Hoehe - Unten - dringend:0.#}\" width=\"{dicke:0.#}\" height=\"{dringend:0.#}\"/>");
                }
                svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{mitte:0.#}\" y=\"{y - 5:0.#}\" class=\"zahl\">{Text(anzeige(wert))}</text>");
            }
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{mitte:0.#}\" y=\"{Hoehe - 6}\">{Text(p.Name)}</text>{(ziel is null ? "</g>" : "</a>")}");
        }
        return new HtmlString(svg.Append("</svg>").ToString());
    }

    /// <summary>Ein einzelner waagerechter Balken. Name und Zahl stehen daneben in der Tabelle, deshalb ist er für Vorleser unsichtbar.</summary>
    /// <param name="spur">Zeigt auch, wie lang der Balken höchstens wäre.</param>
    public static IHtmlContent Balken(int wert, int hoechster, int dringend = 0, bool spur = false) => new HtmlString(string.Create(CultureInfo.InvariantCulture,
        $"<svg class=\"balken\" viewBox=\"0 0 100 12\" preserveAspectRatio=\"none\" aria-hidden=\"true\">{(spur ? "<rect class=\"spur\" width=\"100\" height=\"12\"/>" : "")}<rect class=\"wert\" width=\"{100.0 * wert / Math.Max(1, hoechster):0.#}\" height=\"12\"/><rect class=\"dringend\" width=\"{100.0 * dringend / Math.Max(1, hoechster):0.#}\" height=\"12\"/></svg>"));

    /// <summary>Wie voll ein Laufwerk ist. Der Wert steht daneben als Text.</summary>
    public static IHtmlContent Belegt(Laufwerk l) => Balken(100 - l.Frei, 100, l.Knapp ? 100 - l.Frei : 0, spur: true);

    private static StringBuilder Kopf(string titel, IReadOnlyList<Punkt> punkte, Func<int, string> anzeige, int breite, int hoehe, string klasse) =>
        new StringBuilder().Append(CultureInfo.InvariantCulture, $"<svg class=\"{klasse}\" viewBox=\"0 0 {breite} {hoehe}\" role=\"{(punkte.Any(p => p.Ziel is not null) ? "group" : "img")}\" aria-label=\"")
            .Append(Text($"{titel}. {string.Join(", ", punkte.Select(p => $"{p.Beschreibung}: {Wert(p, anzeige)}"))}")).Append("\">");

    private static string Wert(Punkt p, Func<int, string> anzeige) => p.Wert is not { } wert ? "keine Angabe" : p.Dringend > 0 ? $"{anzeige(wert)}, davon {p.Dringend} dringend" : anzeige(wert);

    private static string Text(string text) => WebUtility.HtmlEncode(text);
}
