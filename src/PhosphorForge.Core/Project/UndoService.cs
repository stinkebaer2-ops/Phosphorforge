namespace PhosphorForge.Core.Project;

/// <summary>Eine rückgängig machbare Änderung.</summary>
public interface IUndoableCommand
{
    /// <summary>Kurzer Name für Menü/Tooltip („Rückgängig: …“).</summary>
    string Description { get; }

    /// <summary>Ungefährer Speicherbedarf in Bytes (für die Begrenzung des Verlaufs).</summary>
    long SizeBytes { get; }

    void Do();

    void Undo();
}

/// <summary>
/// Undo/Redo-Verlauf. Befehle werden entweder ausgeführt (<see cref="Execute"/>) oder als bereits
/// geschehen eingetragen (<see cref="Record"/>). Der Verlauf ist nach Anzahl und Speicher begrenzt;
/// die ältesten Einträge fallen zuerst heraus.
/// </summary>
public sealed class UndoService
{
    private readonly LinkedList<IUndoableCommand> _undo = new();
    private readonly Stack<IUndoableCommand> _redo = new();
    private long _bytes;

    public UndoService(int maxEntries = 200, long maxBytes = 128L * 1024 * 1024)
    {
        MaxEntries = Math.Max(1, maxEntries);
        MaxBytes = Math.Max(1, maxBytes);
    }

    public int MaxEntries { get; }

    public long MaxBytes { get; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public int UndoCount => _undo.Count;

    public int RedoCount => _redo.Count;

    public string? UndoDescription => _undo.Last?.Value.Description;

    public string? RedoDescription => _redo.Count > 0 ? _redo.Peek().Description : null;

    /// <summary>Wird nach jeder Änderung des Verlaufs ausgelöst.</summary>
    public event EventHandler? Changed;

    public void Execute(IUndoableCommand command)
    {
        command.Do();
        Record(command);
    }

    /// <summary>Trägt eine Änderung ein, die bereits passiert ist. Leert den Redo-Stapel.</summary>
    public void Record(IUndoableCommand command)
    {
        _redo.Clear();
        _undo.AddLast(command);
        _bytes += command.SizeBytes;
        Trim();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Undo()
    {
        if (_undo.Last is not { } node)
        {
            return false;
        }

        _undo.RemoveLast();
        _bytes -= node.Value.SizeBytes;
        node.Value.Undo();
        _redo.Push(node.Value);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0)
        {
            return false;
        }

        var c = _redo.Pop();
        c.Do();
        _undo.AddLast(c);
        _bytes += c.SizeBytes;
        Trim();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _bytes = 0;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Trim()
    {
        // Mindestens den neuesten Eintrag behalten, auch wenn er allein das Limit sprengt.
        while (_undo.Count > 1 && (_undo.Count > MaxEntries || _bytes > MaxBytes))
        {
            _bytes -= _undo.First!.Value.SizeBytes;
            _undo.RemoveFirst();
        }
    }
}

/// <summary>
/// Änderung als Paar von Zuständen (vorher/nachher, z. B. Projekt-JSON). Undo/Redo stellen den
/// jeweiligen Zustand über <paramref name="apply"/> wieder her.
/// </summary>
public sealed class SnapshotCommand(string description, string before, string after, Action<string> apply) : IUndoableCommand
{
    public string Description { get; } = description;

    public string Before { get; } = before;

    public string After { get; } = after;

    public long SizeBytes => 2L * (Before.Length + After.Length);

    public void Do() => apply(After);

    public void Undo() => apply(Before);
}
