// Grip - Left+Right click chord (ported from the Keychron toggle, unchanged behaviour).
// Pass-through: NEVER delays, holds or replays a click. click-guardian (still installed until
// the new switches arrive) drops a press ~60 ms after another, which broke a hold-and-replay
// design on 2026-11-20. Only the chord's SECOND button is swallowed; the first goes through.
// Runs on the hook thread: O(1), logging goes through the queue.
using System;

sealed class Chord
{
    const int LEFT = 1, RIGHT = 2;

    readonly Action fire;               // marshals to the UI thread itself
    readonly Func<bool> fullscreenNow;  // cached by the app watcher, cheap to read

    public volatile bool Enabled = true;
    public volatile bool InFullscreen;
    public uint WindowMs = 80;

    int first;          // button held that could start a chord (0 = none)
    uint firstTime;
    int second;         // chord in progress: the swallowed button (0 = none)
    bool lHeld, rHeld;

    public Chord(Action fire, Func<bool> fullscreenNow)
    {
        this.fire = fire;
        this.fullscreenNow = fullscreenNow;
    }

    /// Returns true to swallow the event.
    public bool Handle(int btn, bool down, uint time)
    {
        if (second != 0 && down && ((btn == LEFT && lHeld) || (btn == RIGHT && rHeld)))
        {   // a press of a button we think is still held: its release was lost. Start over.
            second = 0;
            first = 0;
            lHeld = rHeld = false;
        }
        if (second != 0)
        {   // chord in progress
            if (btn == LEFT) lHeld = down; else rHeld = down;
            bool swallow = btn == second;
            if (!lHeld && !rHeld)
            {
                second = 0;
                first = 0;
                Log.Write("chord", "left+right -> flip");
                fire();
            }
            return swallow;
        }
        if (!Enabled) { first = 0; return false; }

        if (down)
        {
            if (first != 0 && btn != first && unchecked(time - firstTime) <= WindowMs)
            {
                second = btn;
                lHeld = rHeld = true;
                return true;
            }
            if (first == 0 && (InFullscreen || !fullscreenNow())) { first = btn; firstTime = time; }
            else if (btn != first) first = 0;
            return false;
        }

        if (btn == first) first = 0;
        return false;
    }
}
