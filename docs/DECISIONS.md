# Entscheidungen

Getroffene Entscheidungen mit Begründung, damit sie später nachvollziehbar sind.

## D1 – Zielframeworks: Core/Audio/Rendering `net10.0`, nur App `net10.0-windows`
Die Spezifikation nennt `net10.0-windows`. Die App (WPF) zielt darauf. Die Bibliotheken bleiben
plattformneutral, weil sie nichts Windows-Spezifisches brauchen (NAudio-Teilpakete sind
netstandard2.0, SkiaSharp ist plattformübergreifend). Vorteil: Tests laufen auch auf Linux-CI,
und die Trennung „Core kennt kein UI/Audio-API“ wird vom Compiler erzwungen.

## D2 – `EnableWindowsTargeting=true` zentral
Damit die WPF-App auch auf Nicht-Windows-Rechnern (CI, Cloud) kompiliert. Unter Windows ohne Wirkung.

## D3 – Central Package Management, bewusst gepinnte Versionen
`Directory.Packages.props` hält alle Versionen. Gepinnt auf bewährte Stände (NAudio 2.2.1,
SkiaSharp 3.119.x, xUnit 2.9.3), deren API stabil und gut dokumentiert ist.

## D4 – FluentAssertions 7.2.0 statt 8.x
Ab Version 8 ist FluentAssertions für kommerzielle Nutzung lizenzpflichtig. 7.2.0 ist die letzte
Apache-2.0-Version und deckt alles ab, was wir brauchen.

## D5 – NAudio über Teilpakete
`NAudio.Core`, `NAudio.Wasapi`, `NAudio.Midi` (später `NAudio.Asio`) statt des Meta-Pakets `NAudio`,
das WinForms mitbringt. Schlanker und passt zu D1.

## D6 – Kein Serilog-Enricher-Paket
Thread-IDs u. Ä. sind im Log nicht nötig; jedes zusätzliche Paket kostet Platz (wenig Speicher auf C:).

## D7 – Timeline ein-/ausklappen per Strg+T
Die Spezifikation nennt kein Kürzel dafür; Strg+T ist frei und naheliegend. Wird in der F1-Übersicht gelistet.

## D8 – Eigener `SkiaHost` statt SkiaSharp.Views.WPF
Das WPF-View-Paket bringt OpenTK + GLWpfControl mit und verlangt ein Windows-SDK-Zielframework
(größere Downloads, mehr Platz). Unser `SkiaHost` rendert direkt in den Backbuffer einer
`WriteableBitmap` (≈100 Zeilen, keine Zusatzpakete). Die GPU-Frage wird in M3 anhand der
gemessenen Bildrate entschieden.

## D9 – Shared-Modus nutzt die Samplerate des Windows-Mixers
Würde Windows resampeln, verschmiert das XY-Bild an Ecken. Daher rendert die Engine im
Shared-Modus mit der Mixer-Rate des Geräts; die gewählte Samplerate gilt im Exklusiv-Modus.

## D10 – Kein automatischer Ton beim Start
Ton startet erst mit Play/Leertaste (Lautstärke-Überraschungen vermeiden).

## D11 – Frequenzregler logarithmisch
Tonhöhe wird in Oktaven geregelt (20 Hz … 2,5 kHz), damit tiefe Bereiche fein einstellbar sind.

## D12 – Render-Methode mit `AggressiveOptimization`
Verhindert Tiered-JIT-Neukompilierung (mit Allokationen) während der ersten Callbacks.

## D13 – Phosphor-Simulation auf der CPU (SIMD + Multithreading) statt GPU/SKGLElement
Die Spezifikation nennt SKGLElement (GPU) mit CPU-Fallback. Entschieden: zuerst eine schnelle
CPU-Pipeline (vektorisiertes Nachleuchten, Strahl-Splats mit Subpixel-Gauß-Tabellen, Bloom-Pyramide,
Tonemapping per Lookup-Tabelle, Zeilenbänder parallel). Gründe: keine OpenTK-Abhängigkeit
(Speicherplatz), exakt derselbe Pfad für Live-Ansicht und Video-Export (deterministisch), und
WPF-GL-Interop kostet selbst Kopierzeit. Damit 60 FPS auch auf schwächeren Rechnern halten, senkt
eine **automatische Qualitätsanpassung** die interne Auflösung (bis 50 %), wenn ein Frame länger als
11 ms braucht. Sollte das auf dem Zielrechner nicht reichen, kommt in M15 ein GPU-Pfad dazu.

## D14 – Energie pro Zeit, nicht pro Strecke
Jedes Sample-Intervall deponiert dieselbe Energie, verteilt über die Segmentlänge. Damit sind
langsame Strahlstellen automatisch heller und Sprünge fast unsichtbar (natürliches „Blanking“).
Die Grundhelligkeit wird auf Bildgröße, Strahlbreite und Nachleuchtzeit normiert, damit diese
Regler nicht gleichzeitig die Helligkeit verstellen.

## D15 – Shapes als vorberechnete Zeit-Tabellen (LUT)
Statische Shapes werden beim Kompilieren komplett in eine gleichmäßig in der Zeit abgetastete
Tabelle (Standard 8192 Punkte) übersetzt: Transform → Pfad-Optimierung → Zuschnitt (Trace) →
Zeitachse (Zeichnen ∝ Bogenlänge, Sprünge mit Blanking-Tempo, Ecken-Verweilen) → LUT.
Im Audio-Thread bleibt nur eine Tabellen-Interpolation: extrem schnell und allokationsfrei.
Formel-Shapes mit zeitabhängigen Variablen (time, lfo, …) werden stattdessen live pro Sample berechnet.

## D16 – Weiche Überblendung bei jeder Szenenänderung
Jede Änderung (Regler, neue Shape) erzeugt eine neue kompilierte Szene; die Engine blendet in
12 ms über. So gibt es keine Klicks, ohne dass jeder Parameter einzeln geglättet werden muss.

## D17 – Formeln: `^` bedeutet Potenz
NCalc liest `^` als XOR. Für Formeln ist Potenz die erwartete Bedeutung, daher wird `^` (wie `**`)
als Potenz übersetzt. `%` ist ein mathematisches Modulo (Ergebnis hat das Vorzeichen des Divisors).

## D18 – Oversampling-Standard 2x
2x kostet wenig und glättet Sprünge/Ecken hörbar sauberer; 4x ist wählbar, 1x für exakte Tests.
Halbband-FIR (Blackman-Harris, 12 Taps je Seite) mit > 50 dB Unterdrückung im Alias-Band.

## D19 – Eigene Single-Stroke-Schrift „PhosphorStroke“ im Textformat
Ein Strahl kann nur Linien ziehen, keine Flächen füllen. Outline-Fonts (TTF) würden jeden
Buchstaben doppelt umfahren. Daher eine eigene Einstrich-Schrift, entworfen auf einem Raster mit
Versalhöhe 1, gespeichert als lesbare Textdatei (`Zeichen Breite: M/L/A-Befehle`) und als
Ressource eingebettet. Neue Zeichen lassen sich ohne Werkzeug ergänzen. Kopie unter `assets/fonts/`.

## D20 – Laufschrift als Live-Teil statt als riesige LUT
Lange Texte ergäben eine sehr lange Zeichnung. Die Laufschrift kennt die Zeitspanne jedes Glyphs
und zeichnet nur die Glyphen im sichtbaren Fenster (Binärsuche), geschoben über die Zeit.

## D21 – SVG-Inhalt wird in der Shape gespeichert
Die SVG-Datei wird als Text in der Shape abgelegt (nicht nur der Pfad zur Datei). So bleibt ein
Projekt auch ohne die Originaldatei vollständig. Eigener Importer (XmlReader ohne DTD/externe
Ressourcen): Pfade inkl. Bögen, Grundformen, verschachtelte Transformationen; Unbekanntes wird
mit Hinweis übersprungen.

## D22 – Freihand: eine Zeichensitzung = eine Shape
Im Zeichenmodus wird beim ersten Strich eine neue Freihand-Shape angelegt; weitere Striche bis zum
Ausschalten des Modus landen in derselben Shape. Punkte werden ausgedünnt (≥ 0,004 Einheiten,
danach Vereinfachung) und per Chaikin geglättet (Regler „Glättung“).

## D23 – 3D: Zugplanung über Euler-Wege
Damit jede Kante genau einmal und mit möglichst wenigen Sprüngen gezeichnet wird, werden Knoten mit
ungeradem Grad paarweise (räumlich nächster Partner) durch virtuelle Kanten verbunden; Hierholzer
liefert dann einen Rundweg, der an den virtuellen Kanten aufgeschnitten wird. Ergebnis: pro
Zusammenhangsteil höchstens (ungerade Knoten / 2) Züge – das Minimum. Die Züge werden per
nächstem Nachbarn (mit Umkehr) sortiert. Das Ergebnis wird je Drahtgitter zwischengespeichert.

## D24 – 3D wird live gedreht, Zeitachse in 3D
Die Tabelle enthält Raumpunkte, gleichmäßig nach 3D-Weglänge verteilt (Sprünge mit Blanking-Tempo).
Drehung (Grundwinkel + Rotation in °/s) und Perspektive werden pro Sample angewendet, die Drehmatrix
nur einmal je Zeitpunkt. Dadurch dreht sich ein Körper flüssig, ohne die Szene neu zu kompilieren.
Ecken-Verweilen gilt für 3D-Shapes nicht (würde sich bei Drehung ändern).

## D25 – OBJ: Kanten-Filter statt aller Dreieckskanten
Viele OBJ-Dateien bestehen aus Dreiecken; ihre Diagonalen auf ebenen Flächen sind keine echten
Kanten. Der Regler „Kanten-Filter“ (Standard 1°) entfernt Kanten zwischen zwei fast gleich
ausgerichteten Flächen. Obergrenze 10 000 Kanten (mehr kann ein Strahl nicht ruhig zeichnen).
Der OBJ-Inhalt wird wie bei SVG in der Shape gespeichert.

## D26 – Auswahlparameter
Ganzzahlige Parameter mit festen Optionen (Körper, Ausrichtung, Ja/Nein) tragen eine Liste von
Namen und erscheinen im Inspector als Auswahlliste statt als Regler. Gespeichert wird der Index.

## D27 – Dauerton (Drone) + Synth-Stimmen nebeneinander
Der bisherige Ton mit fester Frequenz bleibt als „Dauerton“ erhalten (Standard: an) und ist eine
eigene Quelle neben den 8 Synth-Stimmen. So funktioniert das Bild ohne Keyboard wie bisher; wer
spielen will, schaltet den Dauerton aus. Der erste Tastendruck startet die Audio-Ausgabe automatisch.

## D28 – Stimmen mischen: Summe oder Zeitscheiben
Summe klingt wie ein echter Akkord, das Bild überlagert sich (normiert, sobald die Pegelsumme > 1).
Zeitscheiben zeichnen abwechselnd je eine Stimme (Länge einstellbar, Standard 2 ms): jede Form
bleibt erkennbar, dafür entsteht ein leichtes Schnarren. Alle Phasen laufen immer weiter, damit
jede Stimme ihre Tonhöhe behält. Unisono-Kopien werden innerhalb einer Stimme summiert.

## D29 – Hüllkurve und Stimmenklau
ADSR mit linearem Attack und exponentiellem Decay/Release (Zeitangabe = Zeit bis 1 %). Neuanschlag
startet den Attack ab dem aktuellen Pegel (kein Klick). Stimmenklau: gleiche Note → leiseste
Stimme im Release → älteste Stimme. Mono (1 Stimme) spielt legato mit Notenstapel (letzte Note
gewinnt, beim Loslassen zurück zur vorher gehaltenen).

## D30 – MIDI direkt in die Command-Queue
MIDI-Nachrichten werden im MIDI-Thread übersetzt (eigener, testbarer `MidiRouter`) und ohne
Umweg über den UI-Thread in die lock-freie Queue gelegt (geringste Latenz). Die UI erhält nur eine
Kopie für die Tastenanzeige. Geräte werden per Name geöffnet (Index ändert sich beim Umstecken).

## D31 – PC-Tastatur (QWERTZ)
Untere Reihe Y…M = C…H (schwarze Tasten S D G H J), obere Reihe Q…P eine Oktave höher (schwarze
Tasten auf 2 3 5 6 7 9 0). Bild auf/ab = Oktave. Beim Tippen in Textfeldern und mit Strg/Alt
bleibt die Tastatur normal. Verliert das Fenster den Fokus, werden alle Noten beendet.
