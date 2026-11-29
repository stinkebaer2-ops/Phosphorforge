# PhosphorForge – Architektur

PhosphorForge erzeugt Stereo-Audio, bei dem **links = X** und **rechts = Y** ist. Bild und Klang
sind dasselbe Signal. Diese Datei beschreibt den Aufbau, die Threads und den Datenfluss.

## 1. Projekte und Abhängigkeiten

```
PhosphorForge.App  (net10.0-windows, WPF)
   │  ├─► PhosphorForge.Rendering (net10.0)  ─► PhosphorForge.Core
   │  └─► PhosphorForge.Audio     (net10.0)  ─► PhosphorForge.Core
   └────► PhosphorForge.Core      (net10.0, keine UI-/Audio-Abhängigkeit)

tests/PhosphorForge.Tests (net10.0) ─► Core, Audio, Rendering
```

| Projekt | Inhalt | Externe Pakete |
|---|---|---|
| **Core** | Signal-Engine, Offline-Renderer (`ProjectRenderer`), WAV/FLAC-Writer und -Reader, Lasttest (`EngineBenchmark`), Modelle (Projekt, Szene, Shape, Clip), Shape-Engine (Pfade, Bogenlängen-Abtastung, Pfad-Optimierung), DSP (Oversampling, Halfband, DC-Blocker, Limiter, Smoother), Synth (Voices, ADSR, Glide), Modulation (LFO, Matrix, Makros), Effekte, Timeline/Automation, Formel-Compiler, SVG/OBJ-Parser, Serialisierung, Undo-Infrastruktur, Lock-free-Puffer | NCalc, System.Text.Json (BCL) |
| **Audio** | WASAPI-Ausgabe (Shared/Exclusive) mit Geräte-Enumeration, Hotplug und Wiederanlauf, `EngineWaveProvider` (Echtzeit-Callback), MIDI-Eingang, Audio-Import (WAV/FLAC eingebaut, MP3 über Media Foundation) | NAudio.Core, NAudio.Wasapi, NAudio.Midi |
| **Rendering** | Phosphor-Simulation (Strahl → HDR-Akkumulation → Nachleuchten → Bloom → Tonemapping), Looks, einfacher Scope als Fallback, Offline-Frame-Renderer und ffmpeg-Pipe für den Video-Export | SkiaSharp |
| **App** | WPF-Shell, MVVM-ViewModels, eigene Controls (Knob, Piano-Roll, Automationsspuren, Scope-Host), Dialoge, Theme, Lokalisierung, DI-Bootstrap | CommunityToolkit.Mvvm, SkiaSharp, Serilog, Microsoft.Extensions.DependencyInjection |

**Regel:** Core kennt weder WPF noch NAudio noch SkiaSharp. Audio und Rendering kennen kein WPF.
Dadurch laufen fast alle Tests plattformunabhängig.

NAudio wird über die Teilpakete (`NAudio.Core`, `NAudio.Wasapi`, `NAudio.Midi`) eingebunden. Die
Gerätezugriffe sind nur unter Windows aktiv. Alles andere (Engine-Logik, Offline-Render) ist testbar.

## 2. Threads

| Thread | Aufgabe | Regeln |
|---|---|---|
| **UI-Thread** (WPF Dispatcher) | Eingaben, ViewModels, Undo/Redo, Scope-Darstellung pro Frame (`CompositionTarget.Rendering`) | Darf nie auf den Audio-Thread warten |
| **Audio-Callback** (WASAPI-Thread, MMCSS „Pro Audio“) | `SignalEngine.Render(Span<float>)`: Commands abarbeiten, Stimmen rendern, Effekte, Oversampling, Master | **Keine Allokation, keine Locks, kein LINQ, keine Exceptions**, nur vorab allokierte Puffer |
| **Scene-Compiler** (Hintergrund-Task) | Baut aus dem Szenenmodell eine unveränderliche `CompiledScene` (abgetastete Pfade, LUTs, Effekt-Instanzen) | Darf allokieren; Ergebnis wird atomar übergeben |
| **MIDI-Thread** (NAudio-Callback) | MIDI-Events → Command-Queue | Kein UI-Zugriff |
| **Offline-Render** (Task) | WAV/FLAC/MP4-Export schneller als Echtzeit; nutzt dieselbe Engine-Instanz-Klasse ohne Gerät | Fortschritt über `IProgress<T>` |
| **Autosave** (Timer, 2 min) | Serialisiert einen Snapshot des Projekts | Snapshot wird auf UI-Thread gezogen, Schreiben im Hintergrund |

## 3. Datenfluss Audio ↔ UI

```
 UI / MIDI ──► CommandQueue (MPSC, lock-free, struct-Commands) ──► Audio-Callback
 UI ──► SceneCompiler ──► CompiledScene ──Interlocked.Exchange──► Audio-Callback
 Audio-Callback ──► ScopeRing (SPSC, float-Stereo-Frames) ──► Scope-Renderer (UI)
 Audio-Callback ──► MeterState (Volatile floats: Peak/RMS L/R, CPU-Last) ──► UI
```

- **Parameteränderungen** (Knob drehen) laufen als `ParamCommand { Id, Value }` durch die Queue.
  Im Audio-Thread landen sie in einem `SmoothedParam` (One-Pole-Glättung, ~5–20 ms) → keine Klicks.
- **Strukturänderungen** (Shape hinzufügen, SVG laden) erzeugen eine neue `CompiledScene`.
  Der Audio-Thread tauscht nur die Referenz; das alte Objekt wird außerhalb des Callbacks vom GC
  eingesammelt (die Engine hält es bis zum nächsten Tausch, damit nichts im Callback freigegeben wird).
- **Scope-Daten**: Der Callback schreibt jedes erzeugte Sample-Paar in einen SPSC-Ringpuffer
  (Zweierpotenz-Größe, `Volatile` Lese-/Schreibindizes). Der Renderer liest pro Frame alles Neue aus.
  Ist der Puffer voll, verwirft der Writer die ältesten Daten nicht, sondern überspringt – Audio hat Vorrang.

## 4. Signalkette (pro Audio-Block)

```
Commands abarbeiten → Modulation (LFO/ADSR/Makros/Matrix, Block-Rate + Interpolation)
 → für jede aktive Stimme:
     Phase φ (float64) += f / fs_os
     → CompiledScene.Sample(φ): Shape-Auswahl nach Gewichtung → Pfad-Abtastung nach Bogenlänge
     → Shape-Effektkette → Transform
 → Stimmen mischen (Time-Slicing oder Summe), Unisono
 → Master-Effektkette
 → Oversampling 2x/4x: Generierung bei fs·N, Halfband-Dezimation auf fs
 → DC-Blocker → Soft-Clip/Limiter → Volume → Swap/Invert → Meter → Ausgabe + ScopeRing
```

### Pfad-Abtastung
Jede Shape liefert einen `PathSet` (mehrere Polylinien, Kurven werden adaptiv geglättet).
Beim Kompilieren:
1. Pfadreihenfolge optimieren: Nearest-Neighbor-Start + 2-opt (inkl. Richtungsumkehr der Teilpfade).
2. Sprünge zwischen Teilpfaden als eigene „Blanking“-Segmente mit einstellbarem Zeitanteil.
3. Optional „Ecken-Verweilen“: an Knicken > Schwellwinkel einen kleinen Zeitanteil auf dem Punkt.
4. Kumulative Bogenlängen-Tabelle → Abtastung `φ ∈ [0,1)` → Position per Binärsuche/Cursor.
So ist die Strahlgeschwindigkeit konstant und das Bild gleichmäßig hell.

## 5. Scope-Renderer (Phosphor)

1. Neue Samples aus dem ScopeRing holen.
2. Für jedes Segment (p_i → p_i+1): Intensität ∝ 1/Länge (langsamer Strahl = heller),
   Gauß-Profil quer zur Linie, additiv in einen **HDR-Puffer** (float).
3. Persistence: Puffer pro Frame mit `exp(-Δt/τ)` multiplizieren.
4. Bloom: mehrstufiger Gauß-Blur (Downsample-Kette), additiv zurückmischen.
5. Tonemapping (Reinhard/ACES-artig) + Phosphorfarbe → Bild; optional CRT (Krümmung, Rauschen, Raster).

Umsetzung (siehe DECISIONS D13): CPU-Pipeline in `PhosphorSimulator` (SIMD-Nachleuchten, Strahl-Splats
mit Subpixel-Gauß-Tabellen, Bloom-Pyramide, Tonemapping per Lookup-Tabelle, parallel in Zeilenbändern).
`PhosphorRenderer` hält die interne Auflösung (automatische Qualitätsanpassung für 60 FPS) und
legt das Raster in Bildschirmauflösung darüber. In der App rendert `SkiaHost` direkt in eine
`WriteableBitmap`, synchron zu `CompositionTarget.Rendering`. Video-Export nutzt denselben Pfad.

## 6. Modell, Persistenz, Undo

- **Modell** (Core): `Project → Scenes → Shapes (+Transform, Trace, Weight, Effects)`,
  `Timeline → Tracks → Clips/Automation/Notes`, `Modulation → LFOs, Routings, Macros`.
  Jeder modulierbare Parameter hat eine stabile `ParamId`.
- **.pfproj**: ZIP mit `project.json` (mit `formatVersion`) + `assets/` (SVG, OBJ, Audio).
  Migrationen: Kette `IMigration(vN → vN+1)` auf dem JSON-DOM.
- **.pfpreset**: JSON (Shape oder Szene) + Metadaten (Kategorie, Tags, Autor).
- **Undo/Redo**: `IUndoableCommand` (Do/Undo/Merge). Alle Modelländerungen gehen durch den
  `UndoService`; fortlaufende Knob-Drags werden zu einem Eintrag zusammengeführt.

## 7. Fehlerbehandlung & Logging

- Serilog → `%APPDATA%\PhosphorForge\logs\phosphorforge-.log` (täglich rollierend, 7 Dateien).
- Globale Handler: `DispatcherUnhandledException`, `AppDomain.UnhandledException`,
  `TaskScheduler.UnobservedTaskException` → loggen, Notfall-Speichern, freundlicher Dialog.
- Audio-Gerät verloren → Engine stoppt sauber, UI zeigt Status, automatischer Wiederanlauf
  auf dem Standardgerät (Geräte-Notification von WASAPI).
- Formeln werden beim Kompilieren validiert; Laufzeitfehler (NaN/∞) werden im Callback ohne
  Exception auf 0 geklemmt.
- Sollte im Audio-Callback trotzdem eine Ausnahme auftreten, fängt `EngineWaveProvider` sie ab: Stille
  für diesen Block, ein Protokolleintrag je Fehlerserie, danach normal weiter (D54). Eine Ausnahme im
  NAudio-Thread würde sonst den Prozess beenden.

## 8. Dependency Injection

`App.xaml.cs` baut einen `ServiceProvider` (Microsoft.Extensions.DependencyInjection).
Singletons: Settings, Logger, AudioEngine, DeviceService, MidiService, UndoService, ProjectService.
ViewModels werden über den Container erzeugt; Views erhalten ihr ViewModel per Konstruktor.

## 9. Build

- `Directory.Build.props`: zentrale Version, `Nullable`, `TreatWarningsAsErrors` in Release,
  `EnableWindowsTargeting` (damit auch auf Nicht-Windows-CI gebaut werden kann).
- `build/build.ps1`: restore → build Release → test.
- `build/publish.ps1`: self-contained Single-File win-x64 (ReadyToRun, kein Trimming) → Inno Setup.
- `build/publish.ps1` liest die Version aus `Directory.Build.props` und übergibt sie an
  `installer/PhosphorForge.iss` → `dist/PhosphorForge-Setup-<Version>.exe` (Startmenü, optional
  Desktop-Symbol, Dateizuordnungen .pfproj/.pfpreset, Deinstallation).

## 10. Mitgelieferte Inhalte und Werkzeuge (C#-Datei-Apps)

| Datei | Erzeugt | Aufruf im Repo-Ordner |
|---|---|---|
| `build/PresetFactory.cs` | `presets/*.pfpreset` (20) und `demos/*.pfproj` (3) über dieselben Modellklassen wie die App; jede Formel wird dabei kompiliert | `dotnet run build/PresetFactory.cs` |
| `build/IconFactory.cs` | `assets/icon.svg`, `assets/PhosphorForge.ico` (16–256 px), `assets/icon-256.png` | `dotnet run build/IconFactory.cs` |

Die erzeugten Dateien liegen im Repo; der Build kopiert `presets/` und `demos/` neben die exe.
Name, Kategorie, Beschreibung und Tags mitgelieferter Presets sind deutsche Übersetzungsschlüssel.

## 11. Qualitätssicherung

- **Unit-Tests** für Shapes, Bogenlängen-Abtastung, Pfad-Optimierung, Formel-Compiler (auch fehlerhafte
  Eingaben), SVG/OBJ, Modulation, ADSR, Timeline, WAV/FLAC (bit-genau), Speichern → Laden.
- **Golden-Tests** (`tests/.../Golden/*.wav`): Referenz-Renderings von 7 Presets und einer Demo; Abweichung
  höchstens 0,001 je Sample. Gewollte Änderungen: `PF_UPDATE_GOLDEN=1 dotnet test`.
- **Mitgeliefertes**: jedes Preset und jede Demo lädt ohne Warnung und liefert ein gesundes XY-Signal.
- **Stresstests**: Zufallsprojekte mit Extremwerten, NaN/∞-Formeln, Befehlsflut aus mehreren Threads,
  schnelle Szenenwechsel.
- **Leistung**: `EngineBenchmark` (8 Stimmen, alle 10 Effekte, 96 kHz, Puffer 256) als Test (0 Byte
  Allokation, kein Block über dem Zeitbudget) und als „Hilfe → Leistungstest“ in der App (Ziel < 15 %).
  Heiße Stellen nutzen `FastMath` (sin/cos/tanh, plattformunabhängig bitgleich).
- **Lokalisierung**: Test findet jeden sichtbaren Text ohne englische Übersetzung.
