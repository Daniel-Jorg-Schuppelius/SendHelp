using System.Media;
using System.Text;

namespace Hilfeknopf.Empfaenger;

/// <summary>Eigene Töne statt der Windows-Klänge: Die sind auf vielen PCs abgeschaltet.</summary>
internal sealed class Tonausgabe : IDisposable {
    private const int Rate = 22050;
    private readonly SoundPlayer _dringend = Laden([(880, 0.18), (0, 0.06), (1175, 0.3), (0, 1.8)]);
    private readonly SoundPlayer _hinweis = Laden([(740, 0.22), (0, 0.05)]);
    private readonly SoundPlayer _warnung = Laden([(440, 0.25), (0, 0.08), (330, 0.4), (0, 0.05)]);
    private bool _dauerton;

    public void Dauerton(bool an) {
        if (an == _dauerton) {
            return;
        }
        _dauerton = an;
        if (an) {
            _dringend.PlayLooping();
        } else {
            _dringend.Stop();
        }
    }

    // Windows spielt immer nur einen Ton. Ein kurzer würde den Dauerton beenden.
    public void Hinweis() => Kurz(_hinweis);
    public void Warnung() => Kurz(_warnung);

    private void Kurz(SoundPlayer ton) {
        if (!_dauerton) {
            ton.Play();
        }
    }

    public void Dispose() {
        _dringend.Stop();
        _dringend.Dispose();
        _hinweis.Dispose();
        _warnung.Dispose();
    }

    private static SoundPlayer Laden((int Hertz, double Sekunden)[] folge) {
        var ton = new SoundPlayer(new MemoryStream(Wav(folge)));
        ton.Load();
        return ton;
    }

    internal static byte[] Wav((int Hertz, double Sekunden)[] folge) {
        var werte = folge.SelectMany(f => {
            var laenge = (int)(f.Sekunden * Rate);
            return Enumerable.Range(0, laenge).Select(i => {
                var rand = Math.Min(1, Math.Min(i, laenge - i) / (Rate * 0.008)); // Weiche Kanten, sonst knackt es.
                return (short)(short.MaxValue * 0.4 * rand * Math.Sin(2 * Math.PI * f.Hertz * i / Rate));
            });
        }).ToArray();
        using var strom = new MemoryStream();
        using (var w = new BinaryWriter(strom, Encoding.ASCII, leaveOpen: true)) {
            w.Write("RIFF"u8);
            w.Write(36 + werte.Length * 2);
            w.Write("WAVEfmt "u8);
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(Rate);
            w.Write(Rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write("data"u8);
            w.Write(werte.Length * 2);
            foreach (var wert in werte) {
                w.Write(wert);
            }
        }
        return strom.ToArray();
    }
}
