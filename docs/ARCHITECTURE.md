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
| **Core** | Modelle (Projekt, Szene, Shape, Clip), Shape-Engine (Pfade, Bogenlängen-Abtastung, Pfad-Optimierung), DSP (Oversampling, Halfband, DC-Blocker, Limiter, Smoother), Synth (Voices, ADSR, Glide), Modulation (LFO, Matrix, Makros), Effekte, Timeline/Automation, Formel-Compiler, SVG/OBJ-Parser, Serialisierung, Undo-Infrastruktur, Lock-free-Puffer | NCalc, System.Text.Json (BCL) |
| **Audio** | `IAudioOutput`-Implementierungen (WASAPI Shared/Exclusive, ASIO optional), Geräte-Enumeration + Hotplug, MIDI-Eingang, `AudioEngine` (Echtzeit-Callback), Offline-Renderer, WAV/FLAC-Writer, Audio-Import | NAudio.Core, NAudio.Wasapi, NAudio.Midi, NAudio.Asio |
| **Rendering** | Phosphor-Simulation (Beam → HDR-Akkumulation → Persistence → Bloom → Tonemapping), Look-Presets, Zusatzansichten (Waveform, FFT, Goniometer), Offline-Frame-Renderer für Video, ffmpeg-Pipe | SkiaSharp |
| **App** | WPF-Shell, MVVM-ViewModels, eigene Controls (Knob, Slider, Kurven-Editor, Piano-Roll, Timeline), Dialoge, Theme, Lokalisierung, DI-Bootstrap | CommunityToolkit.Mvvm, SkiaSharp.Views.WPF, Serilog, Microsoft.Extensions.DependencyInjection |

**Regel:** Core kennt weder WPF noch NAudio noch SkiaSharp. Audio und Rendering kennen kein WPF.
Dadurch laufen fast alle Tests plattformunabhängig.

NAudio wird über die Teilpakete (`NAudio.Core`, `NAudio.Wasapi`, `NAudio.Midi`) eingebunden. Die
Gerätezugriffe sind nur unter Windows aktiv. Alles andere (Engine-Logik, Offline-Render) ist testbar.

## 2. Threads

| Thread | Aufgabe | Regeln |
|---|---|---|
| **UI-Thread** (WPF Dispatcher) | Eingaben, ViewModels, Undo/Redo, Scope-Darstellung pro Frame (`CompositionTarget.Rendering`) | Darf nie auf den Audio-Thread warten |
| **Audio-Callback** (WASAPI/ASIO-Thread, MMCSS „Pro Audio“) | `AudioEngine.Render(Span<float>)`: Commands abarbeiten, Stimmen rendern, Effekte, Oversampling, Master | **Keine Allokation, keine Locks, kein LINQ, keine Exceptions**, nur vorab allokierte Puffer |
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

## 8. Dependency Injection

`App.xaml.cs` baut einen `ServiceProvider` (Microsoft.Extensions.DependencyInjection).
Singletons: Settings, Logger, AudioEngine, DeviceService, MidiService, UndoService, ProjectService.
ViewModels werden über den Container erzeugt; Views erhalten ihr ViewModel per Konstruktor.

## 9. Build

- `Directory.Build.props`: zentrale Version, `Nullable`, `TreatWarningsAsErrors` in Release,
  `EnableWindowsTargeting` (damit auch auf Nicht-Windows-CI gebaut werden kann).
- `build/build.ps1`: restore → build Release → test.
- `build/publish.ps1`: self-contained Single-File win-x64 (ReadyToRun, kein Trimming) → Inno Setup.
