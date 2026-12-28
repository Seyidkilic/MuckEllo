using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MuckArena
{
    public enum Mode { Duel, TeamFight, Deathmatch, KingOfTheHill, WeaponLadder, PushOff, Football, OneArrow, Infection, FlagRush, BombTag }
    public enum Map { Coliseum, SkyIslands, Ruins, Crossing, Island, Volcano }
    public enum Style { PointBuild, OwnItems, EqualKit, RandomKit }
    public enum Phase { Idle, Loadout, Countdown, Fight, RoundEnd, MatchEnd }

    public class ModeInfo
    {
        public Mode Mode;
        public string Name, Text, Unit;
        public bool Teams, Elimination, PicksLoadout, PicksMap;
        public int Target, TargetMin, TargetMax, TargetStep, Seconds;

        public static readonly ModeInfo[] All =
        {
            new ModeInfo { Mode = Mode.Duel, Name = "Duel", Text = "Everyone for themselves. The last one standing wins the round.", Unit = "round wins", Elimination = true, PicksLoadout = true, PicksMap = true, Target = 3, TargetMin = 1, TargetMax = 10, TargetStep = 1, Seconds = 120 },
            new ModeInfo { Mode = Mode.TeamFight, Name = "Team Fight", Text = "Red against Blue. Wipe out the other team to win the round.", Unit = "round wins", Teams = true, Elimination = true, PicksLoadout = true, PicksMap = true, Target = 3, TargetMin = 1, TargetMax = 10, TargetStep = 1, Seconds = 150 },
            new ModeInfo { Mode = Mode.Deathmatch, Name = "Deathmatch", Text = "You respawn after three seconds. Most kills win.", Unit = "kills", PicksLoadout = true, PicksMap = true, Target = 10, TargetMin = 3, TargetMax = 40, TargetStep = 1, Seconds = 300 },
            new ModeInfo { Mode = Mode.KingOfTheHill, Name = "King of the Hill", Text = "Hold the golden circle alone with your team to score.", Unit = "seconds", Teams = true, PicksLoadout = true, PicksMap = true, Target = 60, TargetMin = 20, TargetMax = 240, TargetStep = 10, Seconds = 420 },
            new ModeInfo { Mode = Mode.WeaponLadder, Name = "Weapon Ladder", Text = "Every kill swaps your weapon for the next one. Finish with the rock to win.", Unit = "weapons", PicksMap = true, Target = 12, TargetMin = 12, TargetMax = 12, TargetStep = 1, Seconds = 480 },
            new ModeInfo { Mode = Mode.PushOff, Name = "Push-Off", Text = "Stick or stone: knock the others off a crumbling platform. Every hit makes you fly further.", Unit = "round wins", Elimination = true, Target = 3, TargetMin = 1, TargetMax = 10, TargetStep = 1, Seconds = 100 },
            new ModeInfo { Mode = Mode.Football, Name = "Football", Text = "Left click shoots, right click lobs. No ball near you? Left click tackles.", Unit = "goals", Teams = true, Target = 5, TargetMin = 1, TargetMax = 15, TargetStep = 1, Seconds = 300 },
            new ModeInfo { Mode = Mode.OneArrow, Name = "One Arrow", Text = "One arrow, one hit, one kill. Every kill earns a new arrow. Out of arrows? Use the rock.", Unit = "kills", PicksMap = true, Target = 10, TargetMin = 3, TargetMax = 40, TargetStep = 1, Seconds = 300 },
            new ModeInfo { Mode = Mode.Infection, Name = "Infection", Text = "One player is infected and fast. A touch of the blade infects you too. Push them away with your stick and survive.", Unit = "points", PicksMap = true, Target = 5, TargetMin = 2, TargetMax = 20, TargetStep = 1, Seconds = 75 },
            new ModeInfo { Mode = Mode.FlagRush, Name = "Flag Rush", Text = "Take the other team's flag and carry it to your own. Your flag must be at home to score.", Unit = "flags", Teams = true, PicksLoadout = true, PicksMap = true, Target = 3, TargetMin = 1, TargetMax = 10, TargetStep = 1, Seconds = 480 },
            new ModeInfo { Mode = Mode.BombTag, Name = "Bomb Tag", Text = "Somebody holds a burning bomb. Hit another player to hand it over before it goes off. The last one standing wins the round.", Unit = "round wins", Elimination = true, PicksMap = true, Target = 3, TargetMin = 1, TargetMax = 10, TargetStep = 1, Seconds = 200 }
        };

        public static ModeInfo Get(Mode m) { return All[(int)m]; }
    }

    public class MatchSettings
    {
        public Mode Mode = Mode.Duel;
        public Map Map = Map.Coliseum;
        public Style Style = Style.PointBuild;
        public int Budget = 100;
        public int Target = 3;
        public int Damage = 60;     // percent of the game's weapon damage
        public int Kit;
        public int OwnPicks = 5;
        public int BotLevel = 1;    // 0 easy, 1 normal, 2 hard
        public bool Pickups = true; // power orbs in the modes with a loadout

        public ModeInfo Info { get { return ModeInfo.Get(Mode); } }

        public void Write(Packet p)
        {
            foreach (int v in new[] { (int)Mode, (int)Map, (int)Style, Budget, Target, Damage, Kit, OwnPicks, BotLevel }) p.Write(v);
            p.Write(Pickups);
        }

        public void Read(Packet p)
        {
            Mode = (Mode)p.ReadInt();
            Map = (Map)p.ReadInt();
            Style = (Style)p.ReadInt();
            Budget = p.ReadInt();
            Target = p.ReadInt();
            Damage = p.ReadInt();
            Kit = p.ReadInt();
            OwnPicks = p.ReadInt();
            BotLevel = p.ReadInt();
            Pickups = p.ReadBool();
        }
    }

    public class Fighter
    {
        public int Id, Team, Score, Kills, Deaths, Level, Percent, Dealt, Streak, BestStreak;
        public bool Bot, In = true, Ready, Alive;
        public int Buff;            // the power orb at work: 2 speed, 3 power, 4 guard
        public float BuffUntil;

        // host only
        public float RespawnAt, SpawnedAt, LastHitAt = -99f, NextPush;
        public int LastHitBy = -1;
        public Vector3 LastPos;
        public Vector3 Velocity;

        public void Write(Packet p)
        {
            foreach (int v in new[] { Id, Team, Score, Kills, Deaths, Level, Percent, Dealt, BestStreak }) p.Write(v);
            p.Write(Bot);
            p.Write(In);
            p.Write(Ready);
            p.Write(Alive);
            p.Write(Buff);
            p.Write(BuffUntil - Time.time);
        }

        public static Fighter Read(Packet p)
        {
            return new Fighter
            {
                Id = p.ReadInt(), Team = p.ReadInt(), Score = p.ReadInt(), Kills = p.ReadInt(), Deaths = p.ReadInt(), Level = p.ReadInt(), Percent = p.ReadInt(), Dealt = p.ReadInt(), BestStreak = p.ReadInt(),
                Bot = p.ReadBool(), In = p.ReadBool(), Ready = p.ReadBool(), Alive = p.ReadBool(), Buff = p.ReadInt(), BuffUntil = Time.time + p.ReadFloat()
            };
        }
    }

    /// <summary>What a fighter takes into a round.</summary>
    public class Kit
    {
        public readonly List<KeyValuePair<int, int>> Items = new List<KeyValuePair<int, int>>();
        public readonly Dictionary<int, int> Powerups = new Dictionary<int, int>();

        public Kit Add(int item, int amount = 1)
        {
            Items.Add(new KeyValuePair<int, int>(item, amount));
            return this;
        }

        public Kit Power(int powerup, int amount = 1)
        {
            int n;
            Powerups.TryGetValue(powerup, out n);
            Powerups[powerup] = n + amount;
            return this;
        }
    }

    public enum ShopTab { Weapons, Bows, Armor, Powerups, Food }

    public class ShopEntry
    {
        public ShopTab Tab;
        public int Item = -1, Powerup = -1, Amount = 1, Cost, Max = 1;
        public string Note = "";

        public InventoryItem ItemType { get { InventoryItem i; return Item >= 0 && ItemManager.Instance != null && ItemManager.Instance.allItems.TryGetValue(Item, out i) ? i : null; } }
        public Powerup PowerupType { get { Powerup u; return Powerup >= 0 && ItemManager.Instance != null && ItemManager.Instance.allPowerups.TryGetValue(Powerup, out u) ? u : null; } }
        public Sprite Icon { get { return Powerup >= 0 ? (PowerupType != null ? PowerupType.sprite : null) : (ItemType != null ? ItemType.sprite : null); } }
        public string Label { get { return Powerup >= 0 ? (PowerupType != null ? PowerupType.name : "?") : (ItemType != null ? ItemType.name : "?"); } }
        public string Key { get { return (Powerup >= 0 ? "p" + Powerup : "i" + Item); } }

        public string Describe()
        {
            if (Powerup >= 0) return PowerupType != null ? PowerupType.description : "";
            InventoryItem i = ItemType;
            if (i == null) return "";
            if (i.armor > 0 && i.tag != InventoryItem.ItemTag.Arrow && Tab == ShopTab.Armor) return "Armor " + i.armor + Note;
            if (i.tag == InventoryItem.ItemTag.Food) return "Heals " + i.heal + ", stamina " + i.stamina;
            if (i.tag == InventoryItem.ItemTag.Arrow) return "Arrow damage " + i.attackDamage + ", you get " + Amount;
            if (i.type == InventoryItem.ItemType.Bow) return "Draw speed " + i.attackSpeed.ToString("0.0") + (i.bowComponent != null && i.bowComponent.nArrows > 1 ? ", shoots " + i.bowComponent.nArrows + " arrows" : "") + ". Needs arrows.";
            return "Damage " + i.attackDamage + ", speed " + i.attackSpeed.ToString("0.0") + (i.attackRange > 0f ? ", long reach" : "");
        }
    }

    public static class Shop
    {
        public static readonly List<ShopEntry> Entries = Make();

        // fighters climb this ladder in Weapon Ladder: strongest first, the rock last
        public static readonly int[] Ladder = { 138, 142, 139, 140, 128, 143, 125, 108, 127, 129, 124, 90 };

        private static List<ShopEntry> Make()
        {
            List<ShopEntry> l = new List<ShopEntry>();
            foreach (int[] w in new[]
            {
                new[] { 90, 1 }, new[] { 126, 8 }, new[] { 111, 9 }, new[] { 129, 13 }, new[] { 110, 14 }, new[] { 124, 16 }, new[] { 127, 22 }, new[] { 108, 26 },
                new[] { 125, 34 }, new[] { 143, 46 }, new[] { 128, 52 }, new[] { 140, 64 }, new[] { 139, 66 }, new[] { 142, 74 }, new[] { 138, 80 }
            }) l.Add(new ShopEntry { Tab = ShopTab.Weapons, Item = w[0], Cost = w[1] });
            foreach (int[] w in new[] { new[] { 114, 5 }, new[] { 115, 8 }, new[] { 116, 12 }, new[] { 113, 18 }, new[] { 117, 40 } }) l.Add(new ShopEntry { Tab = ShopTab.Bows, Item = w[0], Cost = w[1] });
            foreach (int[] w in new[] { new[] { 133, 20, 3 }, new[] { 136, 16, 5 }, new[] { 135, 14, 8 }, new[] { 131, 10, 13 }, new[] { 137, 6, 13 }, new[] { 132, 6, 13 }, new[] { 134, 6, 13 } })
                l.Add(new ShopEntry { Tab = ShopTab.Bows, Item = w[0], Amount = w[1], Cost = w[2], Max = 3 });
            // boots, helmet, pants, chest of each material; order of the ids: Adamantite, Chunkium, Gold, Mithril, Obamium, Steel, Wolfskin
            int[][] armor = { new[] { 2, 3, 6, 8 }, new[] { 3, 4, 8, 10 }, new[] { 4, 6, 11, 14 }, new[] { 4, 6, 11, 15 }, new[] { 6, 8, 14, 18 }, new[] { 7, 9, 16, 20 } };
            int[] offset = { 6, 5, 3, 1, 0, 4 };
            string[] notes = { ". Full set: faster", "", "", ". Full set: longer reach", "", "" };
            int[] first = { 5, 12, 19, 26 };
            for (int m = 0; m < offset.Length; m++)
                for (int part = 3; part >= 0; part--)
                    l.Add(new ShopEntry { Tab = ShopTab.Armor, Item = first[part] + offset[m], Cost = Mathf.Max(1, Mathf.RoundToInt(armor[m][part] * 1.15f)), Note = notes[m] });
            foreach (int[] w in new[]
            {
                new[] { 1, 6 }, new[] { 3, 6 }, new[] { 6, 5 }, new[] { 5, 5 }, new[] { 7, 5 }, new[] { 2, 4 }, new[] { 4, 3 }, new[] { 0, 4 }, new[] { 8, 6 },
                new[] { 11, 6 }, new[] { 12, 8 }, new[] { 14, 10 }, new[] { 16, 8 }, new[] { 17, 7 }, new[] { 18, 14 }, new[] { 19, 18 }, new[] { 20, 14 }, new[] { 21, 18 }, new[] { 22, 18 }, new[] { 23, 14 }, new[] { 24, 18 }
            }) l.Add(new ShopEntry { Tab = ShopTab.Powerups, Powerup = w[0], Cost = w[1], Max = w[0] >= 18 ? 2 : 5 });
            foreach (int[] w in new[] { new[] { 45, 4, 2 }, new[] { 56, 3, 4 }, new[] { 58, 3, 5 }, new[] { 63, 2, 6 } }) l.Add(new ShopEntry { Tab = ShopTab.Food, Item = w[0], Amount = w[1], Cost = w[2], Max = 3 });
            return l;
        }

        public static readonly string[] KitNames = { "Swordsman", "Archer", "Knight", "Hammer", "Assassin", "Spearman" };

        public static Kit EqualKit(int i)
        {
            switch (i)
            {
                case 1: return new Kit().Add(116).Add(129).Add(136, 40).Add(56, 2).Power(8, 2);
                case 2: return new Kit().Add(127).Add(12).Add(26).Add(19).Add(5).Add(58);
                case 3: return new Kit().Add(139).Add(17).Add(31).Add(24).Add(10).Power(6, 2);
                case 4: return new Kit().Add(143).Add(18).Add(32).Add(25).Add(11).Power(7, 3).Power(16);
                case 5: return new Kit().Add(138).Add(115).Add(133, 15).Add(45, 4);
                default: return new Kit().Add(125).Add(17).Add(31).Add(24).Add(10).Add(56, 2);
            }
        }

        public static Kit FromCounts(Dictionary<ShopEntry, int> build)
        {
            Kit k = new Kit();
            foreach (KeyValuePair<ShopEntry, int> b in build)
            {
                if (b.Key.Powerup >= 0) k.Power(b.Key.Powerup, b.Value);
                else k.Add(b.Key.Item, b.Key.Amount * b.Value);
            }
            return k;
        }

        public static int CostOf(Dictionary<ShopEntry, int> build)
        {
            return build.Sum(b => b.Key.Cost * b.Value);
        }

        /// <summary>Adds an entry when it fits; armor replaces the piece on the same body part.</summary>
        public static bool TryAdd(Dictionary<ShopEntry, int> build, ShopEntry e, int budget)
        {
            int have;
            build.TryGetValue(e, out have);
            if (have >= e.Max) return false;
            ShopEntry replaced = null;
            if (e.Tab == ShopTab.Armor && e.ItemType != null) replaced = build.Keys.FirstOrDefault(b => b.Tab == ShopTab.Armor && b.ItemType != null && b.ItemType.tag == e.ItemType.tag);
            // one kind of arrow fits the quiver
            if (e.ItemType != null && e.ItemType.tag == InventoryItem.ItemTag.Arrow) replaced = build.Keys.FirstOrDefault(b => b != e && b.ItemType != null && b.ItemType.tag == InventoryItem.ItemTag.Arrow);
            int cost = CostOf(build) + e.Cost - (replaced != null ? replaced.Cost * build[replaced] : 0);
            if (cost > budget) return false;
            if (replaced != null) build.Remove(replaced);
            build[e] = have + 1;
            return true;
        }

        public static Dictionary<ShopEntry, int> RandomBuild(int budget, int seed)
        {
            System.Random r = new System.Random(seed);
            Dictionary<ShopEntry, int> build = new Dictionary<ShopEntry, int>();
            List<ShopEntry> weapons = Entries.Where(e => e.Tab == ShopTab.Weapons && e.Cost <= budget * 0.7f && e.Cost >= budget * 0.08f).ToList();
            if (weapons.Count == 0) weapons.Add(Entries[0]);
            TryAdd(build, weapons[r.Next(weapons.Count)], budget);
            if (r.NextDouble() < 0.4)
            {
                List<ShopEntry> bows = Entries.Where(e => e.Tab == ShopTab.Bows && e.ItemType != null && e.ItemType.type == InventoryItem.ItemType.Bow && e.Cost <= budget * 0.25f).ToList();
                List<ShopEntry> arrows = Entries.Where(e => e.Tab == ShopTab.Bows && e.Amount > 1 && e.Cost <= budget * 0.15f).ToList();
                if (bows.Count > 0 && arrows.Count > 0 && TryAdd(build, bows[r.Next(bows.Count)], budget)) TryAdd(build, arrows[r.Next(arrows.Count)], budget);
            }
            List<ShopEntry> rest = Entries.Where(e => e.Tab == ShopTab.Armor || e.Tab == ShopTab.Powerups || e.Tab == ShopTab.Food).ToList();
            for (int i = 0; i < 200 && CostOf(build) < budget; i++) TryAdd(build, rest[r.Next(rest.Count)], budget);
            return build;
        }

        public static string Save(Dictionary<ShopEntry, int> build)
        {
            return string.Join(",", build.Select(b => b.Key.Key + ":" + b.Value).ToArray());
        }

        public static Dictionary<ShopEntry, int> Load(string text, int budget)
        {
            Dictionary<ShopEntry, int> build = new Dictionary<ShopEntry, int>();
            foreach (string part in (text ?? "").Split(','))
            {
                string[] kv = part.Split(':');
                int n;
                ShopEntry e = kv.Length == 2 ? Entries.FirstOrDefault(x => x.Key == kv[0]) : null;
                if (e == null || !int.TryParse(kv[1], out n)) continue;
                for (int i = 0; i < n; i++) if (!TryAdd(build, e, budget)) break;
            }
            return build;
        }
    }
}
