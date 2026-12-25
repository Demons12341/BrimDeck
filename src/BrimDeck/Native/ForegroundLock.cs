using System.Runtime.InteropServices;

namespace BrimDeck.Native;

// While held, Windows refuses every program that asks to come to the front, also one that was allowed to. Only the program in
// front can take it, which BrimDeck is while the user types in its panel; otherwise Take does nothing. The user's own switch to
// another window (a click, Alt) ends it at once. Held for a moment only, around an action that makes another program ask.
internal sealed class ForegroundLock : IDisposable
{
    private bool _held;

    private ForegroundLock(bool held) => _held = held;

    public static ForegroundLock Take() => new(LockSetForegroundWindow(LSFW_LOCK));

    public void Dispose()
    {
        if (!_held) return;
        _held = false;
        LockSetForegroundWindow(LSFW_UNLOCK);
    }

    private const uint LSFW_LOCK = 1, LSFW_UNLOCK = 2;
    [DllImport("user32.dll")] private static extern bool LockSetForegroundWindow(uint code);
}
