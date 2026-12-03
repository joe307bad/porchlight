// A pad button that's one thing tapped and another held a moment: the right
// stick's click (a tap swings the camera behind you, held it gets you on or off
// your ride) and X (a tap's the close camera behind you, held a hug). Each frame
// it's told whether the button's down: the tap comes when it's let go of, the
// hold once, the moment it's been held long enough.

namespace Porchlight.App
{
    public struct PadHold
    {
        /// <summary>How long a button's held to be a hold, not a tap (s).</summary>
        public const double HOLD = 0.35;
        public const int None = 0, Tapped = 1, Held = 2;

        double down;
        bool spent;

        /// <summary>This frame: None, Tapped (let go of before HOLD) or Held (just reached HOLD).</summary>
        public int Update(bool isDown, double dt)
        {
            if (isDown)
            {
                down += dt;
                if (spent || down < HOLD) return None;
                spent = true;
                return Held;
            }
            bool tapped = down > 0 && !spent;
            down = 0;
            spent = false;
            return tapped ? Tapped : None;
        }

        /// <summary>This press is used up already (by something else): neither a tap nor a hold.</summary>
        public void Spend() => spent = true;
    }
}
