// What the railway's digital boards say (drawn in Game/App/Trains.cs): on each station's platform, where you
// are and when each train's next in, which way; in each carriage, the stops ahead and how long to each. From
// the timetable alone, so every client's boards say the same at the same moment. See docs/trains.md.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Porchlight.Rail
{
    public static class RailBoards
    {
        /// <summary>One line of a board: who or where (`name`), which way or what for (`detail`), and when (`when`: "2:14", "Boarding", "Now").</summary>
        public struct Row
        {
            public string name, detail, when;
            /// <summary>Seconds till then (0: now), for ordering.</summary>
            public double seconds;
        }

        /// <summary>The train `k` calls at next from station `st` going its way (the one after `st` round the line).</summary>
        public static RailStation Onward(RailLine line, int k, int st) =>
            line.stations[((st + Timetable.DirOf(k)) % line.stations.Count + line.stations.Count) % line.stations.Count];

        /// <summary>Station `st`'s departures at `now` (ms): each train, where it goes on to, and when it's in (or "Boarding" / "Departing" while it stands there), soonest first.</summary>
        public static List<Row> Departures(RailLine line, Timetable tt, int st, long now)
        {
            var rows = new List<Row>();
            for (int k = 0; k < Timetable.TRAINS; k++)
            {
                var ts = tt.State(k, now);
                string to = "to " + Onward(line, k, st).name;
                if (ts.standing == st)
                {
                    rows.Add(new Row { name = Timetable.NAMES[k], detail = to, when = ts.doorsOpen ? "Boarding" : "Departing", seconds = 0 });
                    continue;
                }
                var (arrives, _) = tt.NextAt(k, st, now);
                if (arrives == long.MaxValue) continue;
                double s = Math.Max(0, (arrives - now) / 1000.0);
                rows.Add(new Row { name = Timetable.NAMES[k], detail = to, when = s < 1 ? "Due" : Clock(s), seconds = s });
            }
            return rows.OrderBy(r => r.seconds).ThenBy(r => r.name, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Train `k`'s stops at `now` (ms), in the order it calls at them: every station once, the one it's standing
        /// at first ("Now"), then each ahead and how long till its doors open there.
        /// </summary>
        public static List<Row> StopsAhead(RailLine line, Timetable tt, int k, long now)
        {
            var ts = tt.State(k, now);
            var rows = new List<Row>();
            foreach (var st in line.stations)
            {
                if (ts.standing == st.id)
                {
                    rows.Add(new Row { name = st.name, detail = "this stop", when = "Now", seconds = 0 });
                    continue;
                }
                var (arrives, _) = tt.NextAt(k, st.id, now);
                if (arrives == long.MaxValue) continue;
                double s = Math.Max(0, (arrives - now) / 1000.0);
                rows.Add(new Row { name = st.name, detail = s < 1 ? "arriving" : "", when = s < 1 ? "Now" : Clock(s), seconds = s });
            }
            return rows.OrderBy(r => r.seconds).ToList();
        }

        /// <summary>Seconds as m:ss ("0:42", "3:05").</summary>
        public static string Clock(double seconds)
        {
            int s = Math.Max(0, (int)Math.Round(seconds));
            return $"{s / 60}:{s % 60:00}";
        }
    }
}
