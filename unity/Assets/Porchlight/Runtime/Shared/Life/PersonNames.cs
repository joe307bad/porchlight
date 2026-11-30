// Everyone in a town has a name: picked from faker-js's English first and last
// names (PersonNames.Lists.cs, written by Tools~/names/generate.mjs), seeded by
// the town and who they are, so the same person has the same name in every
// player's game, on the server and in Manage, and keeps it day after day. The
// town's people (TownLife.people) by their id. Pure.

using Porchlight.Core;

namespace Porchlight.Life
{
    public static partial class PersonNames
    {
        /// <summary>One of the town's people (TownLife.people[id]): "Ada Brekke".</summary>
        public static string Of(string townSeed, int person) => Pick($"{townSeed}::person::{person}");

        /// <summary>A surname picked by `key` (a shop's owner: Explore/Storefronts.cs).</summary>
        public static string Surname(string key) => LAST[(int)(new Rng(key).Next() * LAST.Length)];

        /// <summary>A first name picked by `key`.</summary>
        public static string FirstName(string key) => FIRST[(int)(new Rng(key).Next() * FIRST.Length)];

        public static int FirstCount => FIRST.Length;
        public static int LastCount => LAST.Length;

        static string Pick(string key)
        {
            var r = new Rng(key);
            string first = FIRST[(int)(r.Next() * FIRST.Length)];
            return $"{first} {LAST[(int)(r.Next() * LAST.Length)]}";
        }
    }
}
