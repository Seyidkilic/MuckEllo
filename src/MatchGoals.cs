using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MuckArena
{
    /// <summary>What the fighters are after besides each other: flags, the bomb and the power orbs. The host decides, the state packet carries it.</summary>
    public partial class Match
    {
        public enum Event { Explosion, Orb, FlagTaken, FlagHomeAgain, FlagScored }

        public readonly int[] FlagHolder = { -1, -1 };
        public readonly Vector3[] FlagPos = new Vector3[2];
        public readonly bool[] FlagAtHome = { true, true };
        public readonly int[] Orbs = new int[Arena.OrbCount];
        public int Carrier = -1;
        public float FuseEnds;
        private float fuseAdded;    // host: seconds that passes gave to the current bomb

        private readonly float[] droppedAt = new float[2];
        private float nextCarrier, lastPass, nextOrb;
        private int passedBy = -1;
        private int explosions, lastCount = -1;

        public float FuseLeft { get { return FuseEnds - Time.unscaledTime; } }

        private void ResetGoals()
        {
            Carrier = -1;
            explosions = 0;
            nextCarrier = 0f;
            nextOrb = Time.time + 12f;
            for (int i = 0; i < Orbs.Length; i++) Orbs[i] = 0;
            for (int t = 0; t < 2; t++) SendHome(t);
        }

        private void SendHome(int team)
        {
            FlagHolder[team] = -1;
            FlagAtHome[team] = true;
            FlagPos[team] = Arena.FlagHome(team);
            dirty = true;
        }

        private void WriteGoals(Packet p)
        {
            p.Write(Carrier);
            p.Write(FuseLeft);
            foreach (int o in Orbs) p.Write(o);
            for (int t = 0; t < 2; t++)
            {
                p.Write(FlagHolder[t]);
                p.Write(FlagAtHome[t]);
                p.Write(FlagPos[t]);
            }
        }

        private void ReadGoals(Packet p)
        {
            Carrier = p.ReadInt();
            float left = p.ReadFloat();
            if (Mathf.Abs(FuseLeft - left) > 0.3f) FuseEnds = Time.unscaledTime + left;
            for (int i = 0; i < Orbs.Length; i++) Orbs[i] = p.ReadInt();
            for (int t = 0; t < 2; t++)
            {
                FlagHolder[t] = p.ReadInt();
                FlagAtHome[t] = p.ReadBool();
                FlagPos[t] = p.ReadVector3();
            }
        }

        private void HostGoals()
        {
            foreach (Fighter f in Fighters)
                if (f.Buff > 0 && Time.time > f.BuffUntil) { f.Buff = 0; dirty = true; }
            HostOrbs();
            if (Phase == Phase.Fight && Settings.Mode == Mode.FlagRush) HostFlags();
            if (Phase == Phase.Fight && Settings.Mode == Mode.BombTag) HostBomb();
        }

        // ================================================================ power orbs

        private void HostOrbs()
        {
            int n = Arena.OrbSpots;
            if (n == 0) return;
            if (Time.time >= nextOrb)
            {
                nextOrb = Time.time + 9f;
                List<int> free = Enumerable.Range(0, n).Where(i => Orbs[i] == 0).ToList();
                if (free.Count > 0)
                {
                    Orbs[free[Random.Range(0, free.Count)]] = Random.Range(1, 5);
                    dirty = true;
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (Orbs[i] == 0) continue;
                Vector3 at = Arena.OrbSpot(i);
                Fighter f = Players.FirstOrDefault(x => x.Alive && Game.Flat(Game.Position(x.Id) - at).magnitude < 1.7f && Mathf.Abs(Game.Position(x.Id).y - Arena.BodyHeight - at.y) < 2.5f);
                if (f == null) continue;
                int kind = Orbs[i];
                Orbs[i] = 0;
                dirty = true;
                if (kind == 1)
                {
                    if (f.Bot) Bots.Instance.HostHeal(f.Id, 45);
                }
                else
                {
                    f.Buff = kind;
                    f.BuffUntil = Time.time + 9f;
                }
                Net.State();
                Net.Effect((int)Event.Orb, f.Id, kind, at);
            }
        }

        // ================================================================ flags

        private void HostFlags()
        {
            for (int t = 0; t < 2; t++)
            {
                Fighter holder = FlagHolder[t] >= 0 ? Find(FlagHolder[t]) : null;
                if (FlagHolder[t] >= 0 && (holder == null || !holder.Alive || !holder.In))
                {
                    Vector3 ground;
                    FlagHolder[t] = -1;
                    droppedAt[t] = Time.time;
                    dirty = true;
                    if (holder != null && Arena.TryGround(holder.LastPos, out ground))
                    {
                        FlagPos[t] = ground;
                        Net.Text("The " + TeamName(t) + " flag was dropped", Tone.Info);
                    }
                    else FlagBack(t);
                    continue;
                }
                if (holder != null)
                {
                    FlagPos[t] = Game.Position(holder.Id) + Vector3.down * Arena.BodyHeight;
                    int mine = 1 - t;
                    if (!FlagAtHome[mine] || Vector3.Distance(FlagPos[t], Arena.FlagHome(mine)) > 3.2f) continue;
                    TeamScore[mine]++;
                    holder.Score++;
                    Vector3 at = FlagPos[t];
                    SendHome(t);
                    Net.State();
                    Net.Effect((int)Event.FlagScored, holder.Id, mine, at);
                    Net.Text(Game.NameOf(holder.Id) + " scores for " + TeamName(mine) + "!", Tone.Big);
                    if (TeamScore[mine] >= Settings.Target)
                    {
                        EndRound(mine, true);
                        return;
                    }
                    continue;
                }
                if (!FlagAtHome[t] && Time.time - droppedAt[t] > 14f)
                {
                    FlagBack(t);
                    continue;
                }
                foreach (Fighter f in Players)
                {
                    if (!f.Alive || (FlagAtHome[t] && f.Team == t) || Vector3.Distance(Game.Position(f.Id) + Vector3.down * Arena.BodyHeight, FlagPos[t]) > 2.3f) continue;
                    if (f.Team == t)
                    {
                        FlagBack(t);
                        break;
                    }
                    FlagHolder[t] = f.Id;
                    FlagAtHome[t] = false;
                    Net.State();
                    Net.Effect((int)Event.FlagTaken, f.Id, t, FlagPos[t]);
                    Net.Text(Game.NameOf(f.Id) + " has the " + TeamName(t) + " flag!", Tone.Info);
                    break;
                }
            }
        }

        private void FlagBack(int team)
        {
            SendHome(team);
            Net.Effect((int)Event.FlagHomeAgain, -1, team, FlagPos[team]);
            Net.Text("The " + TeamName(team) + " flag is home again", Tone.Info);
        }

        // ================================================================ the bomb

        private void HostBomb()
        {
            Fighter c = Find(Carrier);
            if (c == null || !c.Alive)
            {
                List<Fighter> alive = Players.Where(f => f.Alive).ToList();
                if (Carrier >= 0 || nextCarrier <= 0f)
                {
                    Carrier = -1;
                    nextCarrier = Time.time + 2.2f;
                    dirty = true;
                }
                if (alive.Count < 2 || Time.time < nextCarrier) return;
                fuseAdded = 0f;
                GiveBomb(alive[Random.Range(0, alive.Count)], Mathf.Max(8f, 17f - explosions * 1.5f));
                return;
            }
            if (FuseLeft > 0f) return;
            Vector3 at = Game.Position(c.Id);
            Carrier = -1;
            explosions++;
            nextCarrier = Time.time + 3f;
            dirty = true;
            Net.Effect((int)Event.Explosion, c.Id, 0, at);
            foreach (Fighter f in Players.Where(x => x.Alive && x != c).ToList())
            {
                Vector3 d = Game.Position(f.Id) - at;
                if (d.magnitude < 8f) Net.Hit(-2, f.Id, 0, Game.Flat(d).normalized * Mathf.Lerp(20f, 9f, d.magnitude / 8f) + Vector3.up * 9f, 0, Game.Position(f.Id));
            }
            if (c.Bot) Bots.Instance.HostEnvironmentHit(c.Id, 99999);
            else Net.Hit(-1, c.Id, 9999, Vector3.zero, 0, at);
        }

        private void GiveBomb(Fighter f, float seconds)
        {
            passedBy = Carrier;
            Carrier = f.Id;
            FuseEnds = Time.unscaledTime + seconds;
            lastPass = Time.time;
            dirty = true;
            Net.State();
            Net.Text(Game.NameOf(f.Id) + " has the bomb!", Tone.Bad);
        }

        /// <summary>A hit in Bomb Tag: the carrier hands the bomb over, everybody else only pushes.</summary>
        private void BombHit(Fighter a, Fighter v, Vector3 dir, int effect, Vector3 pos)
        {
            // not straight back to the one it came from
            bool pass = a.Id == Carrier && Time.time - lastPass > (v.Id == passedBy ? 1.5f : 0.6f);
            Net.Hit(a.Id, v.Id, 0, dir * (pass ? 8f : 13f) + Vector3.up * 5f, effect, pos);
            if (!pass) return;
            // whoever gets it has a moment to react, but every pass gives less, so the bomb does go off
            float left = FuseLeft, least = fuseAdded < 6f ? Mathf.Lerp(3.5f, 1f, fuseAdded / 6f) : 0f;
            if (least > left) fuseAdded += least - left;
            GiveBomb(v, Mathf.Max(left, least));
        }

        // ================================================================ every machine: what it looks and sounds like

        public void OnEffect(int kind, int who, int value, Vector3 pos)
        {
            bool mine = who == Game.MyId;
            switch ((Event)kind)
            {
                case Event.Explosion:
                    Vfx.Explosion(pos, 5f);
                    Sfx.Play("explode", pos, 1f);
                    if (Mine && Vector3.Distance(pos, Game.Position(Game.MyId)) < 25f) CameraShaker.Instance.DamageShake(0.8f);
                    Arena.Cheer(1f);
                    break;
                case Event.Orb:
                    Vfx.Spray(Vfx.K.Glow, pos + Vector3.up, 22, 5f, 0.6f, Color.white, Arena.OrbColor(value), 0.7f, 3f);
                    Vfx.Ring(pos, 3.5f, Arena.OrbColor(value), 0.5f);
                    Sfx.Play("pickup", pos, 0.9f);
                    if (!mine) break;
                    if (value == 1 && LocalFighter.Instance.InArena && !PlayerStatus.Instance.IsPlayerDead()) PlayerStatus.Instance.Heal(45);
                    Ui.Banner(value == 1 ? "+45 health" : value == 2 ? "Speed: you run faster" : value == 3 ? "Power: your hits hurt more" : "Guard: you take half the damage", Tone.Good);
                    break;
                case Event.FlagTaken:
                    Vfx.Ring(pos, 4f, TeamColor(value), 0.6f);
                    Vfx.Spray(Vfx.K.Paper, pos + Vector3.up, 16, 5f, 0.3f, TeamColor(value), Color.white, 1.2f, 6f);
                    Sfx.Play(Me != null && Me.Team == value ? "alarm" : "flag", null, 0.6f);
                    break;
                case Event.FlagHomeAgain:
                    Vfx.Ring(pos, 4f, TeamColor(value), 0.6f);
                    Sfx.Play("flag", null, 0.5f, 0.85f);
                    break;
                case Event.FlagScored:
                    Vfx.Confetti(pos + Vector3.up * 2f, TeamColor(value), 90);
                    Sfx.Play("goal", null, 0.55f);
                    Arena.Cheer(1f);
                    break;
            }
        }

        private void CountSounds()
        {
            int n = Phase == Phase.Countdown ? Mathf.CeilToInt(TimeLeft) : -1;
            if (n == lastCount) return;
            lastCount = n;
            if (n >= 1 && n <= 3 && Mine) Sfx.Play("beep", null, 0.6f);
        }

        private void PhaseEffects(Phase old)
        {
            if (Phase == old) return;
            if (Phase == Phase.Fight) Sfx.Play(Settings.Mode == Mode.Football ? "whistle" : "go", null, 0.6f);
            if (Phase == Phase.RoundEnd && Settings.Mode == Mode.Football && Winner >= 0)
            {
                Sfx.Play("goal", null, 0.6f);
                Arena.Cheer(1f);
                for (int s = -1; s <= 1; s += 2) Vfx.Confetti(Center + new Vector3((Winner == 0 ? 1f : -1f) * (Arena.PitchX - 1f), 1f, s * Arena.GoalZ), TeamColor(Winner), 90);
            }
            else if (Phase == Phase.RoundEnd || Phase == Phase.MatchEnd)
            {
                if (Mine) Sfx.Play(IWon ? "win" : "lose", null, 0.6f);
                Arena.Cheer(1f);
                Fighter w = Info.Teams ? null : Find(Winner);
                if (w != null && w.Alive) Vfx.Confetti(Game.Position(w.Id) + Vector3.up * 2f, Neutral, 70);
                if (Phase == Phase.MatchEnd && Info.Teams && Winner >= 0)
                    foreach (Fighter f in Players.Where(x => x.Team == Winner && x.Alive)) Vfx.Confetti(Game.Position(f.Id) + Vector3.up * 2f, TeamColor(Winner), 50);
            }
        }
    }
}
