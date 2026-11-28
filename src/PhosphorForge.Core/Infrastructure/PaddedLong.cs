using System.Runtime.InteropServices;

namespace PhosphorForge.Core.Infrastructure;

/// <summary>
/// Ein long auf eigener Cache-Line (64 Byte Abstand zu Nachbarfeldern), damit Lese- und
/// Schreibindex lock-freier Puffer sich nicht gegenseitig ausbremsen (False Sharing).
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 128)]
internal struct PaddedLong
{
    [FieldOffset(64)]
    public long Value;
}
