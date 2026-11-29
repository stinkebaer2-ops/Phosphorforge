# PhosphorForge – Benutzerhandbuch

PhosphorForge macht aus Bildern Klang und aus Klang Bilder. Ein Oszilloskop im XY-Modus lenkt seinen
Strahl mit dem linken Kanal waagerecht (X) und mit dem rechten senkrecht (Y). Wenn das Signal immer
wieder dieselbe Form abfährt, steht ein Bild auf dem Schirm, und genau dieses Signal hörst du.
PhosphorForge zeigt das Bild im eingebauten Scope. Ein echtes Oszilloskop brauchst du nicht.

> **Lautstärke:** Oszilloskop-Musik ist sehr obertonreich und kann laut und scharf klingen. Fang mit
> leiser Abhöre an, vor allem mit Kopfhörern. Der Limiter (Master-Bereich) ist standardmäßig an.

## 1. Erste Schritte

1. PhosphorForge starten. Der **Startbildschirm** bietet ein neues Projekt, zuletzt geöffnete Dateien und
   drei **Demo-Projekte**. Öffne zum Kennenlernen „Demo 1 – Sternenmelodie“. Demos öffnen als Kopie,
   das Original bleibt unverändert.
2. Oben links **„▶ Audio an“** klicken. Du hörst einen Ton und siehst das Bild im Scope.
3. **Leertaste** startet die Timeline. Die Demo spielt ihre Melodie, und die Automation verändert das Bild.
4. Im Reiter **PRESETS** (rechts) per Doppelklick ein Preset laden, zum Beispiel „Rotierender Würfel“.
   **Strg+Z** macht das wieder rückgängig.

Unter **Hilfe → Leistungstest** prüfst du, ob dein Rechner die Engine locker schafft (Ziel: unter 15 %).

## 2. Die Oberfläche

| Bereich | Inhalt |
|---|---|
| Kopfleiste | Audio an/aus, Transport (⏮ ▶ ⏹ ●), Position, BPM, Loop, Metronom, Pegel und CPU-Last |
| Links | Shape-Liste der Szene: hinzufügen, duplizieren, löschen, sortieren, ein-/ausschalten |
| Mitte | Der Scope mit Phosphor-Look; im Modus „✎ Zeichnen“ zeichnest du direkt hinein |
| Rechts | Inspector (Parameter der gewählten Shape und ihre Effekte), Signal/Master, Scope-Look, Presets |
| Unten | Timeline (Strg+T): Piano-Roll, Automationsspuren, Audiospur, Modulation, Synth |

Die Breite der Seitenleisten und die Höhe der Timeline lassen sich ziehen. PhosphorForge merkt sich das
Layout, die Fensterposition und die zuletzt benutzten Audio- und MIDI-Geräte.

**Regler:** Ziehen ändert den Wert, **Umschalt** beim Ziehen ändert fein, das **Mausrad** ändert in Schritten,
ein **Doppelklick** setzt den Standardwert. Der Wert lässt sich auch direkt eintippen. **Rechtsklick** öffnet
MIDI-Learn, „Modulieren mit …“ und Zurücksetzen.

## 3. Shapes – was gezeichnet wird

Eine Szene besteht aus einer oder mehreren Shapes. Der Strahl zeichnet sie nacheinander. Die
**Gewichtung** bestimmt, wie viel Zeit jede Shape bekommt: mehr Zeit bedeutet hellere, ruhigere Linien.

- **Grundformen:** Kreis, Ellipse, Linie, Rechteck, Vieleck, Stern, Spirale, Herz, Unendlich, Lissajous,
  Rosenkurve, Spirograph innen und außen.
- **Text:** eigene Strichschrift mit Umlauten. Enter beginnt eine neue Zeile. Als **Laufschrift** wandert
  der Text durch ein Fenster.
- **3D-Körper:** Würfel, Tetraeder, Oktaeder, Dodekaeder, Ikosaeder, Kugel, Torus, Zylinder. Mit
  Drehung, Dauerrotation (°/s) und Perspektive. Eigene Modelle über **Importieren… → OBJ**.
- **SVG:** Vektorgrafiken (Pfade, Rechtecke, Kreise …) über **Importieren… → SVG**.
- **Freihand:** „✎ Zeichnen“ einschalten und mit der Maus auf den Scope malen.
- **Formel:** eigene Kurven, siehe nächster Abschnitt.

Jede Shape hat Position, Drehung, Skalierung, Scherung und **Zeichnen ab/bis**. Mit Letzterem lässt sich
eine Form „schreiben“, zum Beispiel per Automation.

## 4. Formeln

Eine Formel-Shape beschreibt die Kurve mit zwei Ausdrücken `x(t)` und `y(t)`. `t` läuft bei jedem
Durchgang von 0 bis 1. Werte zwischen −1 und 1 füllen den Schirm.

**Variablen:** `t`, `time` (Sekunden seit Start), `freq`, `note`, `velocity`, `env` (Hüllkurve),
`lfo1`–`lfo4`, `macro1`–`macro8`, `clock` (Ortszeit in Sekunden seit Mitternacht), `pi`, `tau`, `e`.

**Funktionen:** `sin cos tan asin acos atan atan2 abs sqrt exp log log10 floor ceil round sign pow min max
mod frac saw tri square noise clamp lerp if`. Die Funktionen `saw`, `tri` und `square` haben die Periode 1.

Beispiele:

| Bild | x(t) | y(t) |
|---|---|---|
| Kreis | `cos(tau*t)` | `sin(tau*t)` |
| Lissajous 3:2, langsam drehend | `sin(3*tau*t + time)` | `sin(2*tau*t)` |
| Atmende Blume | `(0.6 + 0.3*sin(5*tau*t)) * cos(tau*t) * (0.8 + 0.2*lfo1)` | `(0.6 + 0.3*sin(5*tau*t)) * sin(tau*t) * (0.8 + 0.2*lfo1)` |
| Sekundenzeiger | `0.8*t*sin(tau*floor(clock)/60)` | `0.8*t*cos(tau*floor(clock)/60)` |

Fehler werden sofort rot mit Position angezeigt. Ein Fehler stoppt nie den Ton, und Werte wie „unendlich“
werden im Audio sicher abgefangen. Formeln mit `time`, `lfo`, `env` oder `clock` werden für jedes Sample
neu berechnet, alle anderen einmal vorab.

## 5. Spielen: Synth, MIDI und Tastatur

- **Dauerton (Drone):** spielt die Szene ununterbrochen mit der eingestellten Frequenz.
- **Noten** kommen von der Timeline, einem **MIDI-Keyboard** (Gerät und Kanal im Synth-Bereich), der
  **PC-Tastatur** (untere Reihe Y S X D C V G B H N J M, obere Reihe Q 2 W 3 E R 5 T 6 Z 7 U I,
  Bild↑/Bild↓ wechselt die Oktave) oder der Klick-Klaviatur.
- Bis zu **8 Stimmen**, ADSR-Hüllkurve, Glide, Unisono mit Verstimmung, Pitch-Bend und Haltepedal.
- **Mischen:** Als *Summe* klingen Akkorde natürlich, aber verschieden hohe Stimmen verschmieren das Bild.
  Mit *Zeitscheiben* zeichnet der Strahl die Stimmen abwechselnd, und jede bleibt als eigene Form sichtbar.

## 6. Modulation

Im Reiter **Modulation** gibt es 4 **LFOs** (Sinus, Dreieck, Sägezahn, Rechteck, Zufall …, 0,01–50 Hz),
8 benennbare **Makros** und die **Matrix**: Quelle (LFO, Makro, Modrad, Anschlag, Hüllkurve, Tonhöhe,
Pitch-Bend) → Ziel (Tonhöhe, Größe, Lautstärke, ganzes Bild oder jeder Shape-Parameter) mit Stärke.
Am schnellsten geht es per Rechtsklick auf einen Regler → „Modulieren mit …“.
**MIDI-Learn:** Rechtsklick → MIDI-Learn, dann am Hardware-Regler drehen.

## 7. Effekte

Jede Shape hat eine eigene Effektkette, dazu kommt die **Master-Kette** für das Gesamtsignal.

| Effekt | Wirkung |
|---|---|
| Drehen | Feste oder dauerhafte Drehung |
| Wirbel | Außen stärker gedreht als innen, macht Spiralen aus jeder Form |
| Welle | Wellenförmige Verformung, die durchs Bild läuft |
| Kaleidoskop | Kopien im Kreis, wahlweise gespiegelt |
| Spiegeln/Falten | Spiegelt oder faltet an einer Achse |
| Raster | Stufen wie ein Bitcrusher: eckiges Bild, rauer Klang |
| Sättigung | Weiche Sättigung oder Wavefolder |
| Zittern | Rauschen: unruhiger Strahl, rauschender Klang |
| Tiefpass | Rundet Ecken ab und macht den Klang weicher |
| Echo | Wiederholungen, auf Wunsch mit Drehung je Echo |

Die Reihenfolge änderst du per Drag & Drop am Griff ⠿, mit dem Bypass schaltest du einen Effekt aus.
Ein Echo im Master vermischt ältere und neue Bildteile. Für klare Bilder sparsam einsetzen.

## 8. Timeline

- **Lineal:** Klick setzt den Abspielkopf, Umschalt+Ziehen setzt den Loop. Strg+Mausrad zoomt.
- **Piano-Roll:** Klick setzt eine Note, Ziehen verschiebt sie oder ändert die Länge, Rechtsklick löscht.
  Das Raster reicht von ganzen Takten bis 1/32 und Triolen.
- **Automation:** „＋ Spur“ für jeden Shape-Parameter, Makros, Frequenz, Größe oder Lautstärke.
  Ein Doppelklick auf einen Punkt wechselt die Kurve (linear, weich, Stufe).
- **Audiospur:** eine WAV-, MP3- oder FLAC-Datei laden. *Anschauen* zeigt eine fremde Oszilloskop-Musik
  auf dem Scope, *Mischen* legt sie unter dein Signal.

## 9. Presets und Projekte

- **Presets** (`.pfpreset`) speichern eine einzelne Shape oder die ganze Szene samt Klang. Der Browser hat
  Kategorien, Suche und Favoriten ★. Ein Doppelklick auf eine `.pfpreset`-Datei im Explorer übernimmt sie
  in deine eigenen Presets und lädt sie.
- **Projekte** (`.pfproj`) enthalten alles: Szene, Synth, Modulation, Effekte, Look, Timeline und eingebettete
  Dateien (SVG, OBJ, Audiospur).
- Alle 2 Minuten sichert PhosphorForge ungespeicherte Änderungen im Hintergrund. Nach einem Absturz wird
  beim nächsten Start die Wiederherstellung angeboten. **Rückgängig/Wiederholen** gilt für jede Änderung.

## 10. Export und Aufnahme

- **Datei → Exportieren (Strg+E)**, Audio: WAV mit 16 oder 24 Bit oder 32 Bit float, FLAC mit 16 oder 24 Bit,
  Samplerate frei. Gerendert wird offline, schneller als Echtzeit und unabhängig vom Audiogerät.
  Automation und Noten laufen exakt mit. Für Oszilloskop-Musik empfehlen sich 96 oder 192 kHz und
  24 Bit oder float. MP3 und andere verlustbehaftete Formate verzerren das Bild.
- **Video:** MP4 (H.264 + AAC) in 720p bis 4K mit 30 oder 60 fps, im Look des Projekts. Dafür muss
  ffmpeg installiert sein. Den Pfad trägst du in den Einstellungen ein.
- **● Aufnahme** schneidet live mit, was du spielst, als WAV mit 32 Bit float und ohne Metronom.

## 11. Tipps für gute Bilder und guten Klang

- **Tiefe Töne flackern, hohe Töne stehen ruhig, zeigen aber weniger Details.** Bei 55 Hz zeichnet der
  Strahl die Form nur 55-mal pro Sekunde, und das Bild flimmert sichtbar. Dafür hat er pro Durchgang viel Zeit,
  so dass auch Text und 3D-Modelle sauber erscheinen. Bei 880 Hz steht das Bild ruhig, aber jede Form
  bekommt nur gut ein Tausendstel einer Sekunde, und feine Details verschwimmen. Komplexe Szenen klingen
  meist zwischen 40 und 150 Hz am besten, einfache Formen vertragen jede Tonhöhe.
- **Weniger ist heller.** Jede zusätzliche Shape teilt sich die Zeit des Strahls. Unwichtigen Teilen gibst
  du über die Gewichtung weniger Zeit.
- **Sprünge sind hörbar.** Der Strahl springt zwischen getrennten Linien. Die Pfad-Optimierung hält diese
  Sprünge kurz, und das Blanking-Tempo bestimmt, wie schnell (und damit wie unsichtbar) sie sind.
- **Saubere Akkorde:** Für Mehrstimmigkeit „Zeitscheiben“ wählen oder einstimmig spielen (Stimmen = 1).
- **Kein MP3 als Endformat**, siehe Export. Auch Plattformen, die Audio neu kodieren, verwischen das Bild.
- **Höhere Samplerate = feinere Bilder.** 96 kHz und mehr geben schnellen Formen mehr Punkte.
- **Oversampling** (Signal-Bereich) verringert Aliasing. 2× ist ein guter Standard, 4× kostet viel CPU.

## 12. Einstellungen und Problemlösung

**Bearbeiten → Einstellungen (Strg+,):** Sprache (wirkt nach Neustart), Autosave-Abstand, ffmpeg-Pfad,
Startbildschirm, Daten-Ordner öffnen, Layout zurücksetzen. Audio-Gerät, geteilt/exklusiv, Samplerate und
Puffer stellst du im Audio-Bereich ein.

| Problem | Lösung |
|---|---|
| Kein Ton | „▶ Audio an“ gedrückt? Richtiges Gerät gewählt? Statuszeile unten beachten. |
| Knacken oder Aussetzer | Größeren Puffer wählen, Oversampling senken, **Hilfe → Leistungstest** ausführen. |
| Exklusiv-Modus startet nicht | Ein anderes Programm nutzt das Gerät exklusiv, oder das Gerät kann die Samplerate nicht. Geteilt verwenden. |
| Gerät abgesteckt | PhosphorForge stoppt sauber und startet auf dem Standardgerät neu. |
| Video-Export nicht möglich | ffmpeg installieren und den Pfad zur `ffmpeg.exe` in den Einstellungen eintragen. |
| Etwas ist schiefgelaufen | Protokolle liegen unter `%APPDATA%\PhosphorForge\logs`. Das Projekt wurde vorher gesichert. |

## 13. Tastenkürzel (F1 zeigt sie auch in der App)

| Kürzel | Funktion |
|---|---|
| Strg+N / Strg+O / Strg+S / Strg+Umschalt+S | Neu / Öffnen / Speichern / Speichern unter |
| Strg+E | Exportieren |
| Strg+Z / Strg+Y | Rückgängig / Wiederholen |
| Entf | Gewählte Shape löschen |
| Strg+, | Einstellungen |
| F1 / F11 / Esc | Tastenkürzel / Vollbild / Vollbild beenden |
| Strg+T | Timeline ein/aus |
| Leertaste | Timeline abspielen/anhalten |
| Y S X D C V G B H N J M , und Q 2 W 3 E R 5 T 6 Z 7 U I | Klaviatur |
| Bild↑ / Bild↓ | Oktave wechseln |
