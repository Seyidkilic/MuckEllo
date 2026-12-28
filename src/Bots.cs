using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MuckArena
{
    /// <summary>
    /// Computer opponents. They use the game's own player model and are listed in GameManager.players while a match runs.
    /// The host thinks and moves for them; the other machines receive their positions.
    /// </summary>
    public class Bots : MonoBehaviour
    {
        public const int FirstId = 100, Max = 7;
        public static Bots Instance;

        private static readonly string[] Names = { "Bruno", "Mila", "Otto", "Pip", "Rusty", "Sage", "Tuva" };
        private static readonly float[] Speeds = { 7f, 9f, 11f }, Reaction = { 0.75f, 0.42f, 0.2f }, Strength = { 0.6f, 0.8f, 1f }, AimError = { 5f, 2.4f, 1f };

        private sealed class Bot
        {
            public int Id, Weapon = -1, Bow = -1, Arrow = -1, Arrows, Food, Swings;
            public int[] Armor = { -1, -1, -1, -1 };
            public float ArmorValue, Hp = 100f, MaxHp = 100f, Yaw, NextAttack, NextShot, NextThink, Strafe = 1f, StrafeUntil, Slow, FleeUntil, FleeAgain;
            public Vector3 Pos, Velocity, Goal, Final;   // Goal: the next step, Final: where the way ends
            public bool Grounded = true;
            public int Target = -1;
            public Vector3 Hide;
            public float NextHide;
            public Flight Flight;
            public int LastGeyser = -1;
            public bool Mission;    // the goal is more important than the nearest enemy
        }

        private readonly Dictionary<int, Bot> bots = new Dictionary<int, Bot>();
        private float sendTimer;

        private void Awake()
        {
            Instance = this;
        }

        public static string NameOf(int id)
        {
            return Names[Mathf.Abs(id - FirstId) % Names.Length] + " (bot)";
        }

        private static int Level { get { return Mathf.Clamp(Match.Instance.Settings.BotLevel, 0, 2); } }

        // ================================================================ creating and removing

        /// <summary>Makes the bodies match the fighter list: bots exist only while a match runs.</summary>
        public void Refresh()
        {
            Match m = Match.Instance;
            if (!m.Running)
            {
                RemoveAll();
                return;
            }
            // nobody shoots in the same instant the fight starts
            if (m.Phase == Phase.Fight) foreach (Bot b in bots.Values) b.NextAttack = b.NextShot = Time.time + UnityEngine.Random.Range(0.7f, 1.6f);
            foreach (Fighter f in m.Fighters)
            {
                if (!f.Bot || bots.ContainsKey(f.Id) || GameManager.players.ContainsKey(f.Id)) continue;
                Vector3 pos = Arena.Spawn(2, m.Fighters.IndexOf(f), m.Fighters.Count).position;
                PlayerManager p = Instantiate(GameManager.instance.playerPrefab, pos, Quaternion.identity).GetComponent<PlayerManager>();
                p.id = f.Id;
                p.username = NameOf(f.Id);
                p.color = Color.white;
                p.graveId = -1;
                p.SetDesiredPosition(pos);
                GameManager.players.Add(f.Id, p);
                bots[f.Id] = new Bot { Id = f.Id, Pos = pos };
            }
        }

        public void RemoveAll()
        {
            foreach (int id in bots.Keys)
            {
                PlayerManager p;
                if (GameManager.players == null || !GameManager.players.TryGetValue(id, out p)) continue;
                GameManager.players.Remove(id);
                if (p != null) Destroy(p.gameObject);
            }
            bots.Clear();
        }

        // ================================================================ host: called by the match

        public void HostSpawned(Fighter f, Pose at)
        {
            Bot b;
            if (!bots.TryGetValue(f.Id, out b)) return;
            b.Pos = at.position;
            b.Velocity = Vector3.zero;
            b.Yaw = at.rotation.eulerAngles.y;
            b.Target = -1;
            b.Goal = b.Hide = b.Final = b.Pos;
            b.FleeUntil = b.FleeAgain = 0f;
            b.Flight = null;
            b.Mission = false;
            b.NextAttack = b.NextShot = Time.time + UnityEngine.Random.Range(0.6f, 1.4f);
            Dress(b, KitFor(f));
            b.Hp = b.MaxHp;
        }

        public void HostGiveLadderWeapon(Fighter f)
        {
            Bot b;
            if (!bots.TryGetValue(f.Id, out b)) return;
            b.Weapon = Shop.Ladder[Mathf.Clamp(f.Level, 0, Shop.Ladder.Length - 1)];
            b.Hp = Mathf.Min(b.MaxHp, b.Hp + 35f);
        }

        public void HostGiveArrow(Fighter f)
        {
            Bot b;
            if (bots.TryGetValue(f.Id, out b)) b.Arrows++;
        }

        /// <summary>New equipment without a respawn.</summary>
        public void HostRearm(Fighter f)
        {
            Bot b;
            if (bots.TryGetValue(f.Id, out b)) Dress(b, KitFor(f));
        }

        private static Kit KitFor(Fighter f)
        {
            MatchSettings s = Match.Instance.Settings;
            switch (s.Mode)
            {
                case Mode.PushOff: return new Kit().Add(UnityEngine.Random.value < 0.6f ? 94 : 90);
                case Mode.Football: return new Kit();
                case Mode.OneArrow: return new Kit().Add(116).Add(90).Add(133, 1);
                case Mode.BombTag: return new Kit().Add(94);
                case Mode.Infection: return new Kit().Add(f.Team == 0 ? 143 : 94);
                case Mode.WeaponLadder: return new Kit().Add(Shop.Ladder[Mathf.Clamp(f.Level, 0, Shop.Ladder.Length - 1)]);
            }
            if (s.Style == Style.EqualKit) return Shop.EqualKit(s.Kit);
            return Shop.FromCounts(Shop.RandomBuild(s.Style == Style.OwnItems ? 70 : s.Budget, UnityEngine.Random.Range(0, 1 << 30)));
        }

        private static void Dress(Bot b, Kit kit)
        {
            b.Weapon = b.Bow = b.Arrow = -1;
            b.Arrows = b.Food = 0;
            b.ArmorValue = 0f;
            for (int i = 0; i < 4; i++) b.Armor[i] = -1;
            foreach (KeyValuePair<int, int> e in kit.Items)
            {
                InventoryItem item;
                if (!ItemManager.Instance.allItems.TryGetValue(e.Key, out item)) continue;
                if (LocalFighter.IsArmor(item))
                {
                    InventoryCell cell = InventoryUI.Instance.armorCells.FirstOrDefault(c => c.tags.Length > 0 && c.tags[0] == item.tag);
                    if (cell != null) b.Armor[Mathf.Clamp(cell.transform.GetSiblingIndex(), 0, 3)] = item.id;
                    b.ArmorValue += item.armor;
                }
                else if (item.tag == InventoryItem.ItemTag.Arrow) { b.Arrow = item.id; b.Arrows = e.Value; }
                else if (item.tag == InventoryItem.ItemTag.Food) b.Food += e.Value;
                else if (item.type == InventoryItem.ItemType.Bow) b.Bow = item.id;
                else if (b.Weapon < 0) b.Weapon = item.id;
            }
            if (b.Weapon < 0 && Match.Instance.Settings.Mode != Mode.Football) b.Weapon = 90;
            int[] counts = new int[ItemManager.Instance.allPowerups.Count];
            foreach (KeyValuePair<int, int> p in kit.Powerups) if (p.Key < counts.Length) counts[p.Key] = p.Value;
            b.MaxHp = PowerupInventory.Instance.GetMaxHpAndShield(counts);
            b.ArmorValue += PowerupInventory.Instance.GetDefenseMultiplier(counts);
        }

        public float ArmorOf(int id)
        {
            Bot b;
            return bots.TryGetValue(id, out b) ? b.ArmorValue : 0f;
        }

        public float HpOf(int id)
        {
            Bot b;
            return bots.TryGetValue(id, out b) ? Mathf.Max(0f, b.Hp) : 0f;
        }

        /// <summary>Takes health away; true when the bot is out.</summary>
        public bool HostDamage(Fighter f, int damage)
        {
            Bot b;
            if (!bots.TryGetValue(f.Id, out b) || b.Hp <= 0f) return false;
            b.Hp -= damage;
            if (b.Hp < b.MaxHp * 0.4f && b.Hp > 0f && b.Food > 0 && b.FleeUntil <= 0f && Time.time > b.FleeAgain) b.FleeUntil = Time.time + 1.4f + Level * 0.3f;
            return b.Hp <= 0f;
        }

        public void HostHeal(int id, int amount)
        {
            Bot b;
            if (bots.TryGetValue(id, out b)) b.Hp = Mathf.Min(b.MaxHp, b.Hp + amount);
        }

        /// <summary>Damage that does not come from a fighter (sudden death).</summary>
        private void HostHurt(Bot b, int damage)
        {
            Fighter f = Match.Instance.Find(b.Id);
            if (f != null && f.Alive && HostDamage(f, damage)) Match.Instance.OnDied(b.Id, -1);
        }

        public void Pushed(int id, Vector3 push)
        {
            Bot b;
            if (!Game.IsHost || push.sqrMagnitude < 0.1f || !bots.TryGetValue(id, out b)) return;
            b.Flight = null;
            b.Velocity = new Vector3(push.x, push.y, push.z);
            b.Grounded = false;
            b.Slow = Time.time + 0.4f;
        }

        public void HostEnvironmentHit(int id, int damage)
        {
            Bot b;
            if (Game.IsHost && bots.TryGetValue(id, out b)) HostHurt(b, damage);
        }

        // ================================================================ host: thinking and moving

        private void FixedUpdate()
        {
            Match m = Match.Instance;
            if (!Game.IsHost || bots.Count == 0 || !m.Running || !Game.Playing) return;
            try
            {
                foreach (Bot b in bots.Values.ToList())
                {
                    Fighter f = m.Find(b.Id);
                    PlayerManager p = Game.Player(b.Id);
                    if (f == null || p == null || !f.Alive) continue;
                    Vector3 wish = Vector3.zero;
                    if (m.Fighting) wish = m.Settings.Mode == Mode.Football ? PlayFootball(b, f) : Fight(b, f);
                    if (b.Flight != null)
                    {
                        Vector3 next = b.Flight.At(Time.time);
                        b.Velocity = (next - b.Pos) / Time.fixedDeltaTime * 0.3f;
                        b.Pos = next;
                        if (b.Flight.Over) { b.Flight = null; b.Velocity = Vector3.zero; }
                        Show(b, p);
                        continue;
                    }
                    Vector3 away;
                    if (m.Fighting && Level > 0 && Arena.AboutToErupt(b.Pos, out away)) wish = away;
                    if (m.Fighting && Arena.InFire(b.Pos, 2.5f)) wish = Game.Flat(Arena.NextStep(b.Pos + Vector3.down * Arena.BodyHeight, Arena.Middle) - b.Pos).normalized;
                    if (m.Fighting && Arena.OutsideZone(b.Pos + Game.Flat(b.Pos - m.Center).normalized * 4f)) wish = Game.Flat(m.Center - b.Pos).normalized;
                    Move(b, wish, Time.fixedDeltaTime);
                    if (m.Fighting && b.Grounded && (b.Flight = PadFor(b)) != null) Arena.PadUsed(b.Pos);
                    if (m.Fighting && Arena.GeyserHits(b.Pos, ref b.LastGeyser))
                    {
                        Pushed(b.Id, new Vector3(0f, 17f, 0f));
                        HostHurt(b, 24);
                    }
                    if (m.Fighting && Arena.Fell(b.Pos))
                    {
                        m.OnDied(b.Id, -1);
                        continue;
                    }
                    Show(b, p);
                }
                sendTimer -= Time.fixedDeltaTime;
                if (sendTimer > 0f) return;
                sendTimer = 0.08f;
                Net.BotPositions(WritePositions);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Bots: " + e);
            }
        }

        /// <summary>The jump pad under the bot, if it throws the bot closer to where it wants to go.</summary>
        private static Flight PadFor(Bot b)
        {
            Flight pad = Arena.PadAt(b.Pos);
            return pad != null && Game.Flat(pad.To - b.Final).magnitude < Game.Flat(b.Pos - b.Final).magnitude - 3f ? pad : null;
        }

        private static void Show(Bot b, PlayerManager p)
        {
            p.SetDesiredPosition(b.Pos);
            p.SetDesiredRotation(b.Yaw, 0f);
            p.SetHpRatio(Mathf.Clamp01(b.Hp / b.MaxHp));
            Wear(p, b.Weapon, b.Armor);
        }

        private static void Wear(PlayerManager p, int weapon, int[] armor)
        {
            if (p.onlinePlayer == null) return;
            if (p.onlinePlayer.currentWeaponId != weapon)
            {
                try
                {
                    p.onlinePlayer.UpdateWeapon(weapon);
                }
                catch (NullReferenceException)
                {
                    p.onlinePlayer.currentWeaponId = -1;    // the model has not run its Start yet; next frame works
                }
            }
            for (int i = 0; i < 4 && i < p.onlinePlayer.armor.Length; i++)
            {
                GameObject piece = p.onlinePlayer.armor[i].gameObject;
                if (piece.activeSelf != armor[i] >= 0) p.SetArmor(i, armor[i]);
            }
        }

        private Vector3 Fight(Bot b, Fighter f)
        {
            Match m = Match.Instance;
            float now = Time.time;
            if (now >= b.NextThink)
            {
                b.NextThink = now + Reaction[Level];
                Fighter best = null;
                float bestScore = float.MaxValue;
                foreach (Fighter e in m.Players)
                {
                    if (!e.Alive || !m.Enemies(e.Id, b.Id)) continue;
                    float score = Vector3.Distance(Game.Position(e.Id), b.Pos) * (e.Id == b.Target ? 0.8f : 1f) + (Arena.Fell(Game.Position(e.Id)) ? 500f : 0f);
                    if (score >= bestScore) continue;
                    best = e;
                    bestScore = score;
                }
                b.Target = best != null ? best.Id : -1;
                Vector3 goal = best != null ? Game.Position(best.Id) + Vector3.down * Arena.BodyHeight : b.Pos;
                if (m.Settings.Mode == Mode.KingOfTheHill && (best == null || bestScore > 9f)) goal = Arena.HillCenter + Quaternion.Euler(0f, b.Id * 77f, 0f) * Vector3.forward * 3f;
                b.Mission = false;
                if (m.Settings.Mode == Mode.BombTag && m.Carrier != b.Id)
                {
                    // the only one to fear is the one with the bomb
                    Fighter holder = m.Find(m.Carrier);
                    b.Target = holder != null && holder.Alive ? holder.Id : -1;
                }
                if (m.Settings.Mode == Mode.FlagRush) goal = FlagGoal(b, f, goal, bestScore);
                else if (best != null && bestScore > 6f && m.Settings.Mode != Mode.KingOfTheHill)
                {
                    int orb = OrbFor(b);
                    if (orb >= 0) { goal = Arena.OrbSpot(orb); b.Mission = true; }
                }
                b.Final = goal;
                b.Goal = Arena.NextStep(b.Pos + Vector3.down * Arena.BodyHeight, goal);
            }
            if (now > b.StrafeUntil)
            {
                b.StrafeUntil = now + UnityEngine.Random.Range(0.6f, 1.8f);
                b.Strafe = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            }
            if (b.Target < 0)
            {
                Vector3 walk = Game.Flat(b.Goal - b.Pos);
                if (!b.Mission || walk.magnitude < 0.5f) return Vector3.zero;
                Face(b, walk.normalized);
                return walk.normalized;
            }
            Vector3 enemy = Game.Position(b.Target), to = Game.Flat(enemy - b.Pos);
            float dist = to.magnitude, height = Mathf.Abs(enemy.y - b.Pos.y);
            InventoryItem weapon = ItemManager.Instance.allItems[b.Weapon];
            float reach = 3.6f + weapon.attackRange;
            Vector3 dir = dist > 0.1f ? to / dist : Vector3.forward;
            if (((m.Settings.Mode == Mode.Infection && f.Team == 1) || (m.Settings.Mode == Mode.BombTag && m.Carrier != b.Id)) && dist > reach)
            {
                // survivors keep away
                b.Final = b.Hide;
                Vector3 run = Game.Flat(Arena.NextStep(b.Pos + Vector3.down * Arena.BodyHeight, b.Hide) - b.Pos);
                if (now >= b.NextHide || run.magnitude < 2f)
                {
                    b.NextHide = now + UnityEngine.Random.Range(2.5f, 4.5f);
                    b.Hide = HidingPlace(b, f, enemy);
                }
                Vector3 away = run.sqrMagnitude > 0.1f ? run.normalized : -dir;
                Face(b, away);
                // far away there is no need to sprint, but nobody stands around
                return away * (dist > 24f ? 0.6f : 0.92f);
            }
            if (b.FleeUntil > 0f)
            {
                // hurt: get out of reach first, then eat
                if (now < b.FleeUntil) { Face(b, -dir); return -dir; }
                b.FleeUntil = 0f;
                b.FleeAgain = now + 3f;
                if (b.Food > 0) { b.Food--; b.Hp = Mathf.Min(b.MaxHp, b.Hp + 18f); }
            }

            Vector3 wish;
            bool carries = m.Settings.Mode == Mode.FlagRush && m.FlagHolder[1 - f.Team] == b.Id;
            if (dist < reach * 0.8f && height < 3f && !carries)
            {
                Face(b, dir);
                wish = Quaternion.Euler(0f, 90f, 0f) * dir * b.Strafe * 0.55f + (dist < 1.8f ? -dir * 0.4f : Vector3.zero);
            }
            else
            {
                Vector3 step = Game.Flat(b.Goal - b.Pos);
                wish = step.sqrMagnitude > 0.2f ? step.normalized : dir;
                bool archer = b.Bow >= 0 && b.Arrows > 0 && !b.Mission;
                if (archer && dist < 12f && height < 3f) wish = (-dir + Quaternion.Euler(0f, 90f, 0f) * dir * b.Strafe * 0.6f).normalized;  // archers back off
                else if (archer && dist < 30f && Clear(b.Pos, enemy)) wish = Quaternion.Euler(0f, 90f, 0f) * dir * b.Strafe * 0.7f;
                else if (Level > 0 && !b.Mission && dist < 16f && dist > reach + 1.5f) wish = (wish + Quaternion.Euler(0f, 90f, 0f) * wish * b.Strafe * 0.45f).normalized;  // no straight line into arrows
                Face(b, dist < 14f && !carries ? dir : wish);
            }
            // on the crumbling platform nobody walks to the rim, and everybody drifts back to the middle
            if (m.Settings.Mode == Mode.PushOff)
            {
                Vector3 inward = Game.Flat(m.Center - b.Pos);
                if (inward.magnitude > Arena.SafeRadius - 3.5f) wish = inward.normalized;
            }

            if (dist <= reach && height < 3.4f && now >= b.NextAttack)
            {
                b.NextAttack = now + 0.75f / Mathf.Max(0.4f, weapon.attackSpeed) + Reaction[Level] * UnityEngine.Random.Range(0.5f, 1.4f);
                b.Swings++;
                Animate(b.Id);
                StartCoroutine(Swing(b, f, b.Target, weapon, reach));
            }
            else if (b.Bow >= 0 && b.Arrows > 0 && dist > 6f && dist < 70f && now >= b.NextShot && Clear(b.Pos, enemy))
            {
                InventoryItem bow = ItemManager.Instance.allItems[b.Bow];
                b.NextShot = now + 1.3f / Mathf.Max(0.4f, bow.attackSpeed) + Reaction[Level] * 2f;
                b.Swings++;
                Animate(b.Id);
                Shoot(b, bow, enemy, dist);
                Face(b, dir);
            }
            return wish;
        }

        /// <summary>Flag Rush: run home with the flag, chase a thief, bring a dropped flag back or go for the other one.</summary>
        private static Vector3 FlagGoal(Bot b, Fighter f, Vector3 enemy, float enemyDistance)
        {
            Match m = Match.Instance;
            int own = f.Team, other = 1 - f.Team;
            b.Mission = true;
            if (m.FlagHolder[other] == b.Id) return Arena.FlagHome(own);
            Fighter thief = m.FlagHolder[own] >= 0 ? m.Find(m.FlagHolder[own]) : null;
            if (thief != null && (b.Id % 2 == 0 || m.FlagHolder[other] >= 0))
            {
                b.Target = thief.Id;
                b.Mission = false;
                return Game.Position(thief.Id) + Vector3.down * Arena.BodyHeight;
            }
            if (thief == null && !m.FlagAtHome[own] && Vector3.Distance(m.FlagPos[own], b.Pos) < 40f) return m.FlagPos[own];
            if (enemyDistance < 8f)
            {
                b.Mission = false;
                return enemy;
            }
            // whoever has nothing to fetch escorts the one who carries
            return m.FlagHolder[other] >= 0 ? Game.Position(m.FlagHolder[other]) + Vector3.down * Arena.BodyHeight : m.FlagPos[other];
        }

        /// <summary>Where to run from a chaser: away from it, not where the others already are, past a power orb if there is one.</summary>
        private static Vector3 HidingPlace(Bot b, Fighter f, Vector3 chaser)
        {
            Match m = Match.Instance;
            Vector3 best = b.Pos + Vector3.down * Arena.BodyHeight;
            float bestScore = float.MinValue;
            for (int i = 0; i < Arena.OrbSpots + 7; i++)
            {
                bool orb = i < Arena.OrbSpots;
                if (orb && m.Orbs[i] == 0) continue;
                Vector3 p = orb ? Arena.OrbSpot(i) : Arena.AnyPlace();
                float own = Game.Flat(p - b.Pos).magnitude, threat = Game.Flat(p - chaser).magnitude;
                float score = Mathf.Min(threat, 30f) - own * 0.35f + (orb ? 14f : 0f) + UnityEngine.Random.value * 5f;
                if (own < 5f) score -= 12f;
                if (threat < own) score -= 15f;     // the chaser would be there first
                if (Vector3.Dot(Game.Flat(p - b.Pos).normalized, Game.Flat(chaser - b.Pos).normalized) > 0.6f) score -= 15f;
                foreach (Fighter o in m.Players) if (o.Alive && o != f && o.Id != m.Carrier && Game.Flat(Game.Position(o.Id) - p).magnitude < 7f) score -= 6f;
                if (score <= bestScore) continue;
                best = p;
                bestScore = score;
            }
            return best;
        }

        /// <summary>A power orb close enough to be worth the way, or -1.</summary>
        private static int OrbFor(Bot b)
        {
            int best = -1;
            float bestDist = 13f;
            for (int i = 0; i < Arena.OrbSpots; i++)
            {
                int kind = Match.Instance.Orbs[i];
                if (kind == 0 || (kind == 1 && b.Hp > b.MaxHp * 0.75f)) continue;
                float d = Vector3.Distance(Arena.OrbSpot(i), b.Pos);
                if (d >= bestDist) continue;
                best = i;
                bestDist = d;
            }
            return best;
        }

        private System.Collections.IEnumerator Swing(Bot b, Fighter f, int target, InventoryItem weapon, float reach)
        {
            yield return new WaitForSeconds(0.22f / Mathf.Max(0.6f, weapon.attackSpeed));
            Match m = Match.Instance;
            Fighter t = m.Find(target);
            if (!m.Fighting || !f.Alive || t == null || !t.Alive) yield break;
            Vector3 pos = Game.Position(target), to = pos - b.Pos;
            if (Game.Flat(to).magnitude > reach + 0.4f || Mathf.Abs(to.y) > 3.6f || !Clear(b.Pos, pos)) yield break;
            m.OnHitRequest(b.Id, target, Mathf.RoundToInt(weapon.attackDamage * Strength[Level] * UnityEngine.Random.Range(0.8f, 1.2f)), weapon.id, 0, pos - to.normalized * 0.6f, false);
        }

        private static bool Clear(Vector3 a, Vector3 b)
        {
            return !Physics.Linecast(a + Vector3.up * 0.8f, b + Vector3.up * 0.4f, 1 << 9);
        }

        private void Shoot(Bot b, InventoryItem bow, Vector3 enemy, float dist)
        {
            InventoryItem arrow = ItemManager.Instance.allItems[b.Arrow];
            Rigidbody body = arrow.prefab.GetComponent<Rigidbody>();
            float mass = body != null ? Mathf.Max(0.01f, body.mass) : 1f, force = 100f * bow.bowComponent.projectileSpeed, speed = force * Time.fixedDeltaTime / mass;
            Fighter t = Match.Instance.Find(b.Target);
            float time = dist / Mathf.Max(1f, speed);
            Vector3 aim = enemy + (t != null ? Game.Flat(t.Velocity) * time * (0.4f + 0.3f * Level) : Vector3.zero);
            if (body == null || body.useGravity) aim += Vector3.up * 0.5f * -Physics.gravity.y * time * time;
            Vector3 from = b.Pos + Vector3.up * 1.1f, dir = (aim - from).normalized;
            for (int i = 0; i < bow.bowComponent.nArrows && b.Arrows > 0; i++)
            {
                b.Arrows--;
                float spread = bow.bowComponent.angleDelta * (i - (bow.bowComponent.nArrows - 1) * 0.5f);
                Vector3 d = Quaternion.Euler(UnityEngine.Random.Range(-1f, 1f) * AimError[Level], spread + UnityEngine.Random.Range(-1f, 1f) * AimError[Level], 0f) * dir;
                Net.Arrow(b.Id, from + d, d, force, arrow.id);
                StartCoroutine(Fly(b.Id, from + d, d * speed, body == null || body.useGravity, Mathf.RoundToInt(arrow.attackDamage * Strength[Level])));
            }
        }

        /// <summary>The arrow everybody sees does no damage; the host follows its path and reports the hit.</summary>
        private System.Collections.IEnumerator Fly(int from, Vector3 pos, Vector3 velocity, bool falls, int damage)
        {
            for (float t = 0f; t < 4f; t += Time.fixedDeltaTime)
            {
                yield return new WaitForFixedUpdate();
                Match m = Match.Instance;
                if (!m.Fighting) yield break;
                if (falls) velocity += Physics.gravity * Time.fixedDeltaTime;
                Vector3 next = pos + velocity * Time.fixedDeltaTime;
                foreach (Fighter e in m.Players)
                {
                    if (!e.Alive || e.Id == from) continue;
                    Vector3 body = Game.Position(e.Id), closest = Closest(pos, next, body);
                    if (Game.Flat(closest - body).magnitude > 0.85f || Mathf.Abs(closest.y - body.y) > 2f) continue;
                    if (m.Enemies(from, e.Id)) m.OnHitRequest(from, e.Id, damage, -1, 0, closest, true);
                    yield break;
                }
                if (Physics.Linecast(pos, next, 1 << 9 | 1 << 10)) yield break;
                pos = next;
            }
        }

        private static Vector3 Closest(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 d = b - a;
            return a + d * Mathf.Clamp01(Vector3.Dot(p - a, d) / Mathf.Max(0.0001f, d.sqrMagnitude));
        }

        public static void ShowArrow(int from, Vector3 pos, Vector3 dir, float force, int item)
        {
            if (Game.Player(from) != null) ProjectileController.Instance.SpawnProjectileFromPlayer(pos, dir, force, item, from);
        }

        private Vector3 PlayFootball(Bot b, Fighter f)
        {
            Match m = Match.Instance;
            if (!Ball.Exists) return Vector3.zero;
            Vector3 center = m.Center, ball = Ball.Position + Game.Flat(Ball.Velocity) * 0.25f;
            float side = f.Team == 0 ? 1f : -1f;    // the way this team attacks
            Vector3 goal = center + new Vector3(side * (Arena.PitchX + 1f), 0f, 0f), own = center - new Vector3(side * Arena.PitchX, 0f, 0f);
            Fighter chaser = m.Players.Where(x => x.Alive && x.Team == f.Team).OrderBy(x => Game.Flat(Game.Position(x.Id) - ball).magnitude + (x.Bot ? 0f : 3f)).FirstOrDefault();
            Vector3 toGoal = Game.Flat(goal - ball).normalized, spot;
            Fighter near = m.Players.Where(x => x.Alive && x.Team != f.Team).OrderBy(x => Vector3.Distance(Game.Position(x.Id), b.Pos)).FirstOrDefault();
            if (near != null && Ball.Near(Game.Position(near.Id), 4f) && Vector3.Distance(Game.Position(near.Id), b.Pos) < 3.8f && !Ball.Near(b.Pos, 2.6f) && Time.time >= b.NextShot)
            {
                b.NextShot = Time.time + 5f - Level;
                b.Swings++;
                Animate(b.Id);
                m.OnHitRequest(b.Id, near.Id, 0, -1, 0, Game.Position(near.Id), false);
            }
            Vector3 fromCenter = ball - center;
            bool atWall = Mathf.Abs(fromCenter.z) > Arena.PitchZ - 3f || (Mathf.Abs(fromCenter.x) > Arena.PitchX - 3f && Mathf.Abs(fromCenter.z) > Arena.GoalZ);
            if (atWall && Ball.Near(b.Pos, 4f) && Time.time >= b.NextAttack)
            {
                // free a ball that is stuck in a corner
                b.NextAttack = Time.time + 1.2f;
                b.Swings++;
                Animate(b.Id);
                Ball.HostKick(b.Id, Game.Flat(center + new Vector3(side * 12f, 0f, 0f) - ball).normalized, false);
            }
            if (chaser == f || chaser == null)
            {
                // run around the ball until it lies between the bot and the goal
                Vector3 behind = ball - toGoal * 2f;
                bool wrongSide = !atWall && Vector3.Dot(Game.Flat(ball - b.Pos), toGoal) < 0.3f;
                spot = wrongSide ? behind + Quaternion.Euler(0f, 90f, 0f) * toGoal * 3.2f * (Vector3.Cross(toGoal, b.Pos - ball).y > 0f ? 1f : -1f) : ball;
                if (!wrongSide && Ball.Near(b.Pos, 3.6f) && Time.time >= b.NextAttack && Game.Flat(goal - ball).magnitude < 14f + Level * 13f)
                {
                    b.NextAttack = Time.time + 0.9f + Reaction[Level];
                    b.Swings++;
                    Animate(b.Id);
                    Vector3 aim = goal + Vector3.forward * UnityEngine.Random.Range(-1f, 1f) * (Arena.GoalZ + 2.5f - Level) - Ball.Position;
                    Ball.HostKick(b.Id, Game.Flat(aim).normalized + Vector3.up * UnityEngine.Random.Range(0f, 0.2f), false);
                }
            }
            else
            {
                List<Fighter> rest = m.Players.Where(x => x.Bot && x.Team == f.Team && x != chaser).ToList();
                spot = rest.IndexOf(f) == 0 ? own + new Vector3(side * 2.5f, 0f, Mathf.Clamp((ball.z - center.z) * (0.45f + 0.25f * Level), -Arena.GoalZ + 1f, Arena.GoalZ - 1f)) : Vector3.Lerp(ball, goal, 0.4f) + Vector3.forward * (f.Id % 2 == 0 ? 8f : -8f);
            }
            Vector3 way = Game.Flat(spot - b.Pos);
            Face(b, Game.Flat(ball - b.Pos).normalized);
            return way.magnitude > 0.6f ? way.normalized : Vector3.zero;
        }

        private static void Face(Bot b, Vector3 dir)
        {
            if (dir.sqrMagnitude > 0.01f) b.Yaw = Mathf.MoveTowardsAngle(b.Yaw, Quaternion.LookRotation(dir).eulerAngles.y, 540f * Time.fixedDeltaTime);
        }

        /// <summary>A small walker: gravity, floor, walls, no stepping off ledges on its own.</summary>
        private static void Move(Bot b, Vector3 wish, float dt)
        {
            Fighter self = Match.Instance.Find(b.Id);
            if (Match.Instance.Settings.Mode == Mode.Infection && self != null && self.Team == 0) wish *= 1.18f;
            float fast = (self != null && self.Buff == 2 ? 1.3f : 1f) * (Match.Instance.Settings.Mode == Mode.BombTag && Match.Instance.Carrier == b.Id ? 1.15f : 1f);
            const int ground = 1 << 9;
            int walls = ground | 1 << 10;
            bool stunned = Time.time < b.Slow;
            Vector3 flat = Game.Flat(b.Velocity);
            if (!stunned) flat = Vector3.MoveTowards(flat, Vector3.ClampMagnitude(wish, 1.18f) * fast * Speeds[Level], (b.Grounded ? 60f : 30f) * dt);
            else if (b.Grounded) flat = Vector3.MoveTowards(flat, Vector3.zero, 22f * dt);

            RaycastHit hit;
            float len = flat.magnitude * dt;
            if (len > 0.0001f && Physics.SphereCast(b.Pos, 0.6f, flat.normalized, out hit, len + 0.25f, walls))
            {
                Vector3 slide = Vector3.ProjectOnPlane(flat, Game.Flat(hit.normal).normalized);
                flat = Physics.SphereCast(b.Pos, 0.6f, slide.normalized, out hit, slide.magnitude * dt + 0.25f, walls) ? Vector3.zero : slide;
            }
            Vector3 next = b.Pos + flat * dt;
            if (b.Grounded && !stunned && len > 0.0001f && !Floor(b.Pos + flat.normalized * 0.9f))
            {
                flat = AlongEdge(b.Pos, flat, walls);
                next = b.Pos + flat * dt;
            }
            float vy = b.Velocity.y + Physics.gravity.y * 2f * dt;
            float probe = Arena.BodyHeight + (b.Grounded ? 0.5f : 0f) + Mathf.Max(0f, -vy * dt);
            b.Grounded = false;
            if (vy <= 0f && Physics.Raycast(next + Vector3.up * 0.2f, Vector3.down, out hit, probe + 0.2f, ground))
            {
                next.y = hit.point.y + Arena.BodyHeight;
                vy = 0f;
                b.Grounded = true;
            }
            else next.y += vy * dt;
            b.Pos = next;
            b.Velocity = new Vector3(flat.x, vy, flat.z);
        }

        private static bool Floor(Vector3 at)
        {
            return Physics.Raycast(at, Vector3.down, Arena.BodyHeight + 3f, 1 << 9);
        }

        /// <summary>The way that still has floor and comes closest to the wanted one, or none.</summary>
        private static Vector3 AlongEdge(Vector3 pos, Vector3 flat, int walls)
        {
            for (int angle = 25; angle <= 75; angle += 25)
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 dir = Quaternion.Euler(0f, angle * side, 0f) * flat;
                    if (Floor(pos + dir.normalized * 0.9f) && !Physics.SphereCast(pos, 0.6f, dir.normalized, out _, 0.5f, walls)) return dir * 0.8f;
                }
            return Vector3.zero;
        }

        private static void Animate(int id)
        {
            PlayerManager p = Game.Player(id);
            if (p != null && p.onlinePlayer != null && p.gameObject.activeInHierarchy) p.onlinePlayer.NewAnimation((int)OnlinePlayer.SharedAnimation.Attack, true);
        }

        // ================================================================ network

        private void WritePositions(Packet p)
        {
            p.Write(bots.Count);
            foreach (Bot b in bots.Values)
            {
                p.Write(b.Id);
                p.Write(b.Pos);
                p.Write(b.Yaw);
                p.Write(Mathf.Clamp01(b.Hp / b.MaxHp));
                p.Write(b.Weapon);
                p.Write(b.Swings);
                foreach (int a in b.Armor) p.Write(a);
            }
        }

        public void ReadPositions(Packet p)
        {
            int n = p.ReadInt();
            for (int i = 0; i < n; i++)
            {
                int id = p.ReadInt();
                Vector3 pos = p.ReadVector3();
                float yaw = p.ReadFloat(), hp = p.ReadFloat();
                int weapon = p.ReadInt(), swings = p.ReadInt();
                int[] armor = { p.ReadInt(), p.ReadInt(), p.ReadInt(), p.ReadInt() };
                Bot b;
                PlayerManager pm = Game.Player(id);
                if (Game.IsHost || pm == null || !bots.TryGetValue(id, out b)) continue;
                pm.SetDesiredPosition(pos);
                pm.SetDesiredRotation(yaw, 0f);
                pm.SetHpRatio(hp);
                if (!pm.gameObject.activeInHierarchy) continue;
                Wear(pm, weapon, armor);
                if (swings != b.Swings) Animate(id);
                b.Swings = swings;
            }
        }
    }
}
