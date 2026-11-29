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

## D32 – Modulation: Live-Ziele und Form-Parameter getrennt
Alles, was das Bild nur verschiebt, dreht oder skaliert (Shape-Transform, Gesamtbild) und Tonhöhe,
Größe, Lautstärke wird im Audio-Thread pro Frame moduliert – sofort und ohne Neuberechnung.
Form-Parameter (z. B. Zackenzahl, Spiralwindungen) ändern die Geometrie; sie werden auf einer Kopie
der Szene mit ~30 Hz neu kompiliert (die Engine blendet weich über). Das Modell des Nutzers wird
dabei nie verändert, Speichern und Undo sehen nur die Grundwerte.
Menge 1 × Quelle 1 = gesamter Regelbereich (Form-Parameter) bzw. ±24 Halbtöne, ±180°, ±1.

## D33 – LFOs und Makros im Audio-Thread
4 LFOs (Sinus, Dreieck, Säge auf/ab, Rechteck, Zufall gestuft/weich; 0,01–50 Hz; Phase; bi-/unipolar)
und 8 Makros laufen in der Engine und stehen auch Formeln als lfo1–4/macro1–8 zur Verfügung.
Quellen „Anschlag“, „Hüllkurve“, „Key-Track“ beziehen sich auf die zuletzt angeschlagene Stimme.
Die Routing-Tabelle ist unveränderlich und wird atomar getauscht (wie Szenen).

## D34 – Kontextmenü an jedem Regler über die Bindung
Alle Slider bekommen per Style ein Kontextmenü. Das Ziel wird aus der Datenbindung des Reglers
ermittelt (Quelle + Eigenschaft): MIDI-Learn funktioniert so für jeden Regler, „Modulieren mit …“
für alle Shape-Parameter sowie Tonhöhe, Größe und Lautstärke. Scope-Einstellungen sind bewusst
nicht modulierbar (reine Darstellung, kein Teil des Signals).
Offsets wirken auf ein Audiosignal: langsame Verschiebungen werden vom DC-Blocker entfernt –
für stehende Verschiebungen den DC-Blocker ausschalten.

## D35 – Effekte: zustandslos pro Shape, mit Zustand nur im Master
Shape-Ketten werden bei jeder Reglerbewegung (und bei Form-Modulation ~30-mal pro Sekunde) neu
kompiliert und während der Überblendung doppelt ausgewertet. Deshalb gibt es dort nur zustandslose
Effekte (Drehen, Wirbel, Welle, Kaleidoskop, Spiegeln, Raster, Sättigung, Zittern). Tiefpass und Echo
brauchen Speicher und laufen nur im Master; beim Neubau übernimmt die neue Kette Filterzustände und
Echo-Puffer gleicher Effekte (gleiche Id), sodass Reglerbewegungen nicht knacken.

## D36 – Wo die Ketten laufen
Shape-Effekte laufen in der Szenenabtastung, also mit Oversampling (nichtlineare Effekte wie
Raster und Sättigung erzeugen so weniger Aliasing), relativ zum Shape-Mittelpunkt. Die Master-Kette
läuft nach der Dezimierung mit Ausgaberate, vor Größe, DC-Blocker und Limiter. Kaleidoskop
verteilt die Zeichenphase auf N Kopien und ist daher nur pro Shape möglich; wirksam ist das erste
Kaleidoskop einer Kette. Effektparameter sind per MIDI-Learn steuerbar, aber (noch) nicht in der
Modulationsmatrix.

## D37 – Leertaste steuert die Timeline
Die Leertaste startet/pausiert jetzt die Timeline-Wiedergabe (und schaltet dabei die Audioausgabe
bei Bedarf ein). Die Audioausgabe selbst hat einen eigenen Knopf „Audio an/aus“. So verhält sich
die Leertaste wie in üblichen Musikprogrammen, ohne dass der Dauerton-Betrieb verloren geht.

## D38 – Noten im Audio-Thread, Automation über die Regler
Noten werden sample-genau im Audio-Thread gespielt (Sequencer vor dem Synth, unveränderliche,
sortierte Ereignisliste; bei gleichem Zeitpunkt Note-Off vor Note-On). Automation wird in der App
etwa 30-mal pro Sekunde ausgewertet und setzt die normalen Regler – man sieht die Bewegung, und
alle Wege (Undo, MIDI, Modulation) bleiben gleich. Feine Bewegungen schneller als ~30 Hz gehören
in LFOs/Modulation. Während der Wiedergabe überschreibt Automation Handeinstellungen des Ziels;
„Automation lesen“ schaltet das ab. Andere Ziele (Effekte, Szene-Einstellungen) erreicht man über
Makros und die Modulationsmatrix. Der Offline-Export (M12) wertet dieselben Spuren pro Block aus.

## D39 – Metronom im Signal, aber nicht im Export
Der Klick wird nach Lautstärke/Limiter auf beide Kanäle addiert (sichtbar als kleiner Punkt in der
Mitte) – nur zur Orientierung beim Spielen. Der Export (M12) rendert ohne Metronom.
Ändert man Noten während der Wiedergabe, werden klingende Noten der Sequenz beendet, damit keine
Note hängen bleibt, deren Note-Off nicht mehr existiert.

## D40 – Undo über Projekt-Schnappschüsse
Statt für jede Eigenschaft eigene Befehle zu schreiben, wird der Projektzustand alle 250 ms als
JSON gelesen. Ist er zweimal hintereinander gleich (Regler steht still, keine Maustaste gedrückt)
und anders als der letzte Stand, entsteht ein `SnapshotCommand` (vorher/nachher) im `UndoService`.
Vorteil: wirklich *jede* Änderung ist rückgängig zu machen – egal ob per Maus, Tastatur, MIDI oder
Preset –, ein Regler-Zug ist genau ein Schritt, und neue Funktionen sind automatisch abgedeckt.
Kosten: ein JSON-Vergleich pro Viertelsekunde (wenige KB, bei großen OBJ-Modellen einige 100 KB).
Verlauf: höchstens 200 Schritte bzw. 128 MB. Die Beschreibung („„Stern“ geändert“, „Synth“) wird aus
dem Unterschied der beiden Stände abgeleitet. Bewegt Automation während der Wiedergabe die Regler,
entstehen keine Schritte. Textfelder behalten ihr eigenes Strg+Z.

## D41 – Projektformat
`.pfproj` = ZIP mit `project.json` (camelCase, Aufzählungen als Text, `formatVersion`) und `assets/`.
Eingebettete Daten ab 256 Zeichen (SVG-Inhalt, OBJ, Freihand-Punkte) liegen als eigene Einträge
daneben. Migrationen laufen auf dem JSON-Baum (Schritt n → n+1); Dateien neuerer Versionen werden
mit klarer Meldung abgelehnt. Unbekannte Shape-/Effekttypen werden übersprungen und gemeldet,
fehlende Teile mit Standardwerten ergänzt. Gespeichert wird über eine Zwischendatei, damit ein
Absturz beim Schreiben die alte Datei nicht zerstört.
Nicht im Projekt (Programmeinstellungen bzw. Bedienzustand): Audio- und MIDI-Gerät, Oktave der
PC-Tastatur, Scope-Qualität, Metronom an/aus, Auswahl und Zoom. MIDI-Zuordnungen werden mit stabilen
Zielnamen gespeichert („audio“, „macro:2“, „shape:{id}:{param}“ …).

## D42 – Presets: Shape oder ganze Szene
Shape-Presets werden zur Szene hinzugefügt (neue Ids, eindeutiger Name). Szenen-Presets enthalten
Szene, Signal, Synth, Modulation, Master-Effekte und Look und ersetzen diese; Noten und Automation
bleiben erhalten (sie gehören zum Stück, nicht zum Klang). Beides ist ein Undo-Schritt.
Mitgelieferte Presets liegen schreibgeschützt neben der exe (`presets\`), eigene unter
`%APPDATA%\PhosphorForge\presets`. Favoriten stehen in `settings.json` (Schlüssel aus Herkunft
und Dateiname), damit mitgelieferte Dateien nicht verändert werden müssen.

## D43 – Autosave und Wiederherstellung
Beim Start wird `autosave\session.lock` angelegt. Alle 2 Minuten wird – nur bei Änderungen – eine
Sicherung im Hintergrund geschrieben (Daten auf dem UI-Thread eingefroren); der Absturz-Handler
schreibt zusätzlich eine Notfall-Sicherung. Normales Beenden löscht beides. Findet der nächste
Start Sperrdatei und Sicherung, wird die Wiederherstellung angeboten; der wiederhergestellte Stand
gilt als ungespeichert.

## D44 – Eigener FLAC-Encoder statt Bibliothek
FLAC wird mit einem eigenen, kleinen Encoder geschrieben (feste Prädiktoren Ordnung 0–4, Rice-Codierung,
Stereo-Dekorrelation, Blockgröße 4096) und mit einem eigenen Decoder gelesen. Gründe: keine native
Abhängigkeit, läuft überall (auch in den Tests), Ergebnis mit ffmpeg bit-genau gegengeprüft. Die
Kompression ist etwas schwächer als mit LPC – für Export-Dateien unerheblich. FLAC kennt kein Float:
„32 Bit float“ wird bei FLAC als 24 Bit geschrieben (Hinweis im Dialog).

## D45 – Offline-Rendering
Export rendert mit einer eigenen Engine-Instanz aus einer Kopie des Projekts, unabhängig vom
Audiogerät, ab Beat 0, ohne Loop und Metronom. Automation und geometrische Modulation werden 120-mal
pro Sekunde angewendet (wie die Live-Steuerung, aber in fester Taktung → reproduzierbar). Länge:
Timeline-Länge, wenn Noten/Automation vorhanden, sonst Länge der Audiodatei, sonst 10 s.
Geschrieben wird in eine Zwischendatei, die erst am Ende umbenannt wird.

## D46 – Video über ffmpeg-Pipe
Der Ton wird zuerst offline gerendert; dann zeichnet die Phosphor-Simulation für jedes Bild genau die
Samples dieses Bildes und schickt es als rohes RGBA über stdin an ffmpeg (libx264, CRF 18, yuv420p,
AAC 320 kbit/s). ffmpeg wird nicht mitgeliefert (Lizenz/Größe): gesucht wird im eingestellten Pfad,
neben der exe und im PATH; fehlt es, erklärt der Dialog die Installation.

## D47 – Audiospur und Aufnahme
Eine importierte Datei (WAV/FLAC eingebaut, MP3/AAC/WMA über Media Foundation) läuft synchron zur
Timeline, nur während der Wiedergabe, mit Versatz in Sekunden. „Anschauen“ ersetzt das Signal (zum
Betrachten fertiger Oszilloskop-Musik), „Mischen“ addiert sie vor den Master-Effekten. Die
Originalbytes werden im Projekt-ZIP gespeichert (`assets/audio/`), Undo-Schnappschüsse enthalten
nur den Namen. Die Echtzeit-Aufnahme greift den Ausgang vor dem Metronom-Klick ab, schreibt über
einen Ringpuffer in einem Hintergrund-Thread (32 Bit float WAV) und meldet verlorene Samples.
Ändert sich die Samplerate des Geräts, wird die Aufnahme beendet.

## D48 – Übersetzung: Deutsch als Schlüssel
Deutsch ist Ausgangssprache und zugleich Schlüssel; Englisch liegt als Tabelle Deutsch → Englisch in
`Core/Localization/English.json` (eingebettet). Im Code `L.T("…")` bzw. `L.F("… {0}", x)`, in XAML
`{l:Tr '…'}`. Namen aus den Registern (Shapes, Parameter, Effekte, Looks) werden erst bei der Anzeige
übersetzt (`Title`, `Label`); gespeicherte Projekte enthalten nur Ids. Gründe: kein Schlüssel-Pflegeaufwand,
fehlende Übersetzungen fallen auf Deutsch zurück, und ein Test findet jeden Text ohne englischen Eintrag
sowie verwaiste Einträge und abweichende Platzhalter. Die Sprache wird beim Start gesetzt; ein Wechsel
wirkt nach Neustart (kein Umbau aller Bindungen zur Laufzeit). Zahlenformat folgt weiter Windows.
Protokolldateien bleiben deutsch (Entwickler-Ausgabe). Die Datei heißt bewusst nicht `*.en.json`,
sonst legt MSBuild sie als Satelliten-Ressource ab.

## D49 – Startbildschirm, Vollbild, Layout
Der Startbildschirm erscheint beim Start (abschaltbar), nicht wenn eine Datei per Doppelklick geöffnet
oder eine Sicherung wiederhergestellt wurde. Demo-Projekte (Ordner `demos\` neben der exe) öffnen als
unbenannte Kopie, damit das Original nicht überschrieben wird. F11 schaltet ein randloses Vollbild über
der Taskleiste ein und blendet das Menü aus; Esc oder F11 beendet es. Fenstergröße, Aufteilung und die
zuletzt benutzten Geräte stehen in `settings.json`; eine gespeicherte Position außerhalb aller
Bildschirme wird verworfen.

## D50 – Formelvariable `clock` für die echte Uhrzeit
Die „Uhr mit echter Uhrzeit“ braucht die Ortszeit im Signal. Statt eines eigenen Uhr-Shapes gibt es die
Formelvariable `clock` (Sekunden seit Mitternacht, läuft sample-genau weiter). Die Engine liest die Zeit
einmal pro Audio-Block über `ClockSource` und zählt innerhalb des Blocks weiter – kein Systemaufruf pro
Sample, keine Allokation. Der Offline-Export setzt `ClockStart` auf die Ortszeit beim Exportstart und
rechnet dann rein aus der Sample-Anzahl, damit Exporte deterministisch und testbar bleiben.

## D51 – Presets und Demos werden aus C#-Code erzeugt
Die 20 Presets und 3 Demo-Projekte entstehen durch `build/PresetFactory.cs` (dotnet-Datei-App,
`dotnet run build/PresetFactory.cs` im Repo-Ordner) über dieselben Modellklassen wie die App. So kann
keine Datei ein veraltetes Format haben, jede Formel wird beim Erzeugen kompiliert, und Änderungen an den
Presets sind als Code nachvollziehbar. Die erzeugten Dateien liegen im Repo, damit der Build sie ohne
Zwischenschritt mitliefert. Name, Kategorie, Beschreibung und Tags mitgelieferter Presets sowie die
Dateinamen der Demos sind deutsche Übersetzungsschlüssel (eigene Presets bleiben, wie sie sind); die Suche
läuft über den angezeigten Text. Mehrstimmige Demos nutzen Zeitscheiben bzw. sind einstimmig, weil
summierte Stimmen mit unterschiedlicher Tonhöhe das Bild verschmieren; aus demselben Grund verzichten
Bild-Presets auf Echo im Master. Tests rendern jedes Preset und jede Demo offline und prüfen: lädt ohne
Warnung, kein NaN, keine Übersteuerung, X und Y bewegen sich (keine Linie, kein Punkt).

## D52 – Leistungsziel: Messung, Optimierung, Testgrenze
`EngineBenchmark` rechnet das Lastszenario der Spezifikation (8 gehaltene Stimmen, alle 10 Effektarten,
3D-Körper + Text + Formel, Modulation, 96 kHz, Puffer 256, Oversampling 2) offline und misst jeden Block.
Optimiert wurde, wo die Messung es zeigte: schnelles sin/cos (`FastMath`, Fehler < 1e-8, auf jeder
Plattform bitgleich) für Effekte, LFOs, Bild-Drehung und die Formelfunktionen `sin`/`cos`; schnelles tanh
für die Sättigung; Kaleidoskop mit vorberechneten Drehungen; die Drehmatrix von 3D-Körpern wird in
0,25-ms-Schritten aktualisiert (statt pro Sample) und von allen Stimmen geteilt. Ergebnis auf der
Linux-Build-Maschine (geteilter 2,1-GHz-Xeon): von 26 % auf etwa 20 % im Mittel, kein Block über dem
Zeitbudget, 0 Byte Speicheranforderung im Audio-Pfad.
Die 15-%-Grenze bezieht sich auf einen Desktop-Rechner; ein aktueller Desktop-Kern ist etwa doppelt so
schnell wie diese Build-Maschine. Der automatische Test prüft deshalb hart, was hardwareunabhängig ist
(keine Allokation, kein Block über 100 %), und als Mittelwert die doppelte Grenze (30 %), damit er auf
langsamen, geteilten Maschinen nicht zufällig scheitert. Das eigentliche Ziel misst „Hilfe →
Leistungstest“ in der App auf dem echten Rechner und zeigt „Ziel erreicht“ oder einen Tipp.

## D53 – Golden-Tests als kleine WAVs
Acht Referenz-Renderings (7 Presets, 1 Demo; je 0,5 s, 24 kHz, 16 Bit, zusammen ca. 400 KB) liegen in
`tests/PhosphorForge.Tests/Golden`. Erlaubt ist eine Abweichung von 0,001 je Sample: genug für
16-Bit-Rundung und kleine Unterschiede der Mathe-Bibliotheken zwischen Windows und Linux, viel weniger
als jede hörbare oder sichtbare Änderung. Gewollte Klangänderungen: `PF_UPDATE_GOLDEN=1 dotnet test`,
neue Dateien prüfen und einchecken.

## D54 – Fehler im Audio-Thread
Eine Ausnahme im NAudio-Callback würde den ganzen Prozess beenden, an der globalen Fehlerbehandlung
vorbei. `EngineWaveProvider` fängt sie deshalb ab, gibt für diesen Block Stille aus, meldet den Fehler
einmal je Fehlerserie ins Protokoll und rendert beim nächsten Block normal weiter.

## D55 – Icon, Auslieferung, Installer
Das Icon (leuchtende 3:2-Lissajous-Figur auf dunklem Schirm mit Raster) entsteht in
`build/IconFactory.cs` mit eigenem Rasterizer: SVG, ICO (16–256 px; bis 128 px als 32-Bit-DIB, 256 px als
PNG – so lesen es Windows, der .NET-Ressourcen-Compiler und Inno Setup gleichermaßen) und PNG.
Auslieferung als self-contained Single-File-exe (win-x64, ReadyToRun, ohne Trimming, weil WPF und
Reflection-basierte Teile nicht trimmsicher sind; ohne Kompression für schnellen Start, der Installer
komprimiert ohnehin). Presets und Demos liegen als Ordner neben der exe, damit sie austauschbar bleiben.
Der Installer kann für alle Benutzer oder nur für den aktuellen Benutzer installieren (Auswahl im Setup);
Dateizuordnungen werden passend unter HKLM oder HKCU eingetragen und bei der Deinstallation entfernt.
Eigene Presets und Einstellungen in `%APPDATA%\PhosphorForge` bleiben bei der Deinstallation erhalten.
Ein Doppelklick auf eine `.pfpreset`-Datei kopiert sie in die eigenen Presets (falls sie nicht schon in
einem Preset-Ordner liegt) und wendet sie an.
