using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>Ein Eintrag der Tastenkürzel-Übersicht.</summary>
public sealed record ShortcutEntry(string Keys, string Action);

/// <summary>Eine Gruppe von Tastenkürzeln.</summary>
public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutEntry> Entries);

/// <summary>Inhalte der Hilfe (F1): alle Tastenkürzel und Mausgesten.</summary>
public static class HelpContent
{
    public static IReadOnlyList<ShortcutGroup> Shortcuts { get; } =
    [
        new(L.T("Datei"),
        [
            new(L.T("Strg+N"), L.T("Neues Projekt")),
            new(L.T("Strg+O"), L.T("Projekt öffnen")),
            new(L.T("Strg+S"), L.T("Speichern")),
            new(L.T("Strg+Umschalt+S"), L.T("Speichern unter")),
            new(L.T("Strg+E"), L.T("Exportieren (Audio/Video)")),
        ]),
        new(L.T("Bearbeiten"),
        [
            new(L.T("Strg+Z"), L.T("Rückgängig")),
            new(L.T("Strg+Y / Strg+Umschalt+Z"), L.T("Wiederholen")),
            new(L.T("Entf"), L.T("Ausgewählte Shape löschen (in der Liste)")),
            new(L.T("Strg+,"), L.T("Einstellungen")),
        ]),
        new(L.T("Ansicht"),
        [
            new("F1", L.T("Diese Übersicht")),
            new("F11", L.T("Vollbild ein/aus (Esc beendet)")),
            new(L.T("Strg+T"), L.T("Timeline ein-/ausblenden")),
        ]),
        new(L.T("Wiedergabe"),
        [
            new(L.T("Leertaste"), L.T("Timeline abspielen / anhalten")),
            new(L.T("Y S X D C V G B H N J M ,"), L.T("Klaviatur, untere Oktave (Z-Reihe auf US-Tastaturen)")),
            new(L.T("Q 2 W 3 E R 5 T 6 Z 7 U I"), L.T("Klaviatur, obere Oktave")),
            new(L.T("Bild↑ / Bild↓"), L.T("Oktave der Klaviatur wechseln")),
        ]),
        new(L.T("Maus"),
        [
            new(L.T("Doppelklick auf Regler"), L.T("Standardwert")),
            new(L.T("Rechtsklick auf Regler"), L.T("MIDI-Learn, Modulieren mit …, zurücksetzen")),
            new(L.T("Klick ins Lineal"), L.T("Abspielkopf setzen")),
            new(L.T("Umschalt+Ziehen im Lineal"), L.T("Loop-Bereich setzen")),
            new(L.T("Strg+Mausrad"), L.T("Timeline zoomen")),
            new(L.T("Umschalt+Mausrad"), L.T("Timeline scrollen")),
            new(L.T("Klick / Ziehen / Rechtsklick im Notenraster"), L.T("Note setzen / verschieben / löschen")),
            new(L.T("Doppelklick auf Automationspunkt"), L.T("Kurvenform wechseln (linear, weich, Stufe)")),
        ]),
    ];
}
