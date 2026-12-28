using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MuckArena
{
    public enum Tone { Info, Good, Bad, Big }

    /// <summary>
    /// The match itself. The host runs the rules in Update; every other machine only mirrors the state it is sent.
    /// Idle -> Loadout -> Countdown -> Fight -> RoundEnd -> (Loadout again | MatchEnd) -> Idle
    /// </summary>
    public partial class Match : MonoBehaviour
    {
        public static Match Instance;

        public MatchSettings Settings = new MatchSettings();
        public readonly List<Fighter> Fighters = new List<Fighter>();
        public readonly int[] TeamScore = new int[2];
        public Phase Phase = Phase.Idle;
        public int Round, Winner = -1, HillOwner = -1;
        public float PhaseEnds;
        public Vector3 Center;

        /// <summary>The host runs the mod (always true on the host itself).</summary>
        public bool Connected { get { return Game.IsHost || heardHost; } }

        private bool heardHost, dirty, suddenDeath;
        private int firstInfected;
        private float roundStart, stateTimer, helloTimer, clock, decideAt = -1f, hillTick, painTick;
        private int helloTries;
        private ModeInfo Info { get { return Settings.Info; } }
        /// <summary>Red and blue count: chosen teams, or infected (red) against survivors (blue).</summary>
        public bool Sides { get { return Info.Teams || Settings.Mode == Mode.Infection; } }

        public bool Running { get { return Phase != Phase.Idle; } }
        public float TimeLeft { get { return Mathf.Max(0f, PhaseEnds - Time.unscaledTime); } }
        public Fighter Me { get { return Find(Game.MyId); } }
        /// <summary>The local player takes part in the running match.</summary>
        public bool Mine { get { return Running && Me != null && Me.In; } }
        public bool Fighting { get { return Phase == Phase.Fight; } }

        public Fighter Find(int id)
        {
            foreach (Fighter f in Fighters) if (f.Id == id) return f;
            return null;
        }

        public IEnumerable<Fighter> Players { get { return Fighters.Where(f => f.In); } }

        public bool Enemies(int a, int b)
        {
            if (a == b) return false;
            if (!Sides) return true;
            Fighter x = Find(a), y = Find(b);
            return x == null || y == null || x.Team != y.Team;
        }

        private void Awake()
        {
            Instance = this;
        }

        public void ResetAll()
        {
            LocalFighter.Instance.Forget();
            Bots.Instance.RemoveAll();
            Ball.Remove();
            Arena.Remove();
            Ui.Instance.ResetState();
            Fighters.Clear();
            Net.Modded.Clear();
            Phase = Phase.Idle;
            heardHost = false;
            helloTries = 0;
            helloTimer = 0f;
            Round = 0;
            TeamScore[0] = TeamScore[1] = 0;
        }

        // ================================================================ every machine

        private void Update()
        {
            try
            {
                if (!Game.Playing) return;
                if (Time.timeScale == 0f)
                {
                    // paused single-player game
                    PhaseEnds += Time.unscaledDeltaTime;
                    FuseEnds += Time.unscaledDeltaTime;
                }
                Vfx.Tick();
                CountSounds();
                Net.Bind();
                if (Game.IsHost)
                {
                    HostRoster();
                    if (Running) HostTick();
                    stateTimer -= Time.unscaledDeltaTime;
                    if (dirty || stateTimer <= 0f)
                    {
                        dirty = false;
                        stateTimer = 0.5f;
                        Net.State();
                    }
                }
                else if (!heardHost && helloTries < 5)
                {
                    helloTimer -= Time.unscaledDeltaTime;
                    if (helloTimer <= 0f)
                    {
                        helloTimer = 4f;
                        helloTries++;
                        Net.Hello();
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Match: " + e);
            }
        }

        private void SetPhase(Phase phase, float seconds)
        {
            Phase old = Phase;
            Phase = phase;
            PhaseEnds = Time.unscaledTime + seconds;
            dirty = true;
            if (Game.IsHost) Net.State();
            Changed(old);
        }

        private void Changed(Phase old)
        {
            if (Phase == old) return;
            if (old == Phase.Idle) Arena.Build(Settings, Center);
            Bots.Instance.Refresh();
            LocalFighter.Instance.OnPhase(old, Phase);
            Ui.Instance.OnPhase(old, Phase);
            PhaseEffects(old);
            if (Phase == Phase.Idle)
            {
                Ball.Remove();
                Arena.Remove();
            }
        }

        // ================================================================ network state

        public void WriteState(Packet p)
        {
            Settings.Write(p);
            p.Write((int)Phase);
            p.Write(TimeLeft);
            p.Write(Round);
            p.Write(Winner);
            p.Write(HillOwner);
            p.Write(Center);
            p.Write(TeamScore[0]);
            p.Write(TeamScore[1]);
            WriteGoals(p);
            p.Write(Fighters.Count);
            foreach (Fighter f in Fighters) f.Write(p);
        }

        public void ReadState(Packet p)
        {
            if (Game.IsHost) return;
            heardHost = true;
            Phase old = Phase;
            Settings.Read(p);
            Phase = (Phase)p.ReadInt();
            float left = p.ReadFloat();
            if (Phase != old || Mathf.Abs(PhaseEnds - Time.unscaledTime - left) > 0.4f) PhaseEnds = Time.unscaledTime + left;
            Round = p.ReadInt();
            Winner = p.ReadInt();
            HillOwner = p.ReadInt();
            Center = p.ReadVector3();
            TeamScore[0] = p.ReadInt();
            TeamScore[1] = p.ReadInt();
            ReadGoals(p);
            int n = p.ReadInt();
            Fighters.Clear();
            for (int i = 0; i < n; i++) Fighters.Add(Fighter.Read(p));
            Changed(old);
            LocalFighter.Instance.OnState();
        }

        // ================================================================ host: lobby

        /// <summary>Keeps the list in line with who is in the game and has the mod.</summary>
        private void HostRoster()
        {
            if (Find(Game.MyId) == null) AddFighter(Game.MyId, false);
            foreach (int id in Net.Modded.ToList())
            {
                Client c;
                if (!Server.clients.TryGetValue(id, out c) || c == null || c.player == null || Game.Player(id) == null) Net.Modded.Remove(id);
                else if (Find(id) == null) AddFighter(id, false);
            }
            foreach (Fighter f in Fighters.ToList())
            {
                if (f.Bot || f.Id == Game.MyId || Net.Modded.Contains(f.Id)) continue;
                Fighters.Remove(f);
                dirty = true;
                if (Fighting && Info.Elimination) CheckElimination();
            }
        }

        private Fighter AddFighter(int id, bool bot)
        {
            Fighter f = new Fighter { Id = id, Bot = bot, Ready = bot, Team = SmallerTeam(), In = !Running };
            Fighters.Add(f);
            dirty = true;
            return f;
        }

        private int SmallerTeam()
        {
            return Players.Count(f => f.Team == 0) <= Players.Count(f => f.Team == 1) ? 0 : 1;
        }

        public void OnHello(int from, string version)
        {
            if (version != Plugin.Version) Plugin.Log.LogWarning(Game.NameOf(from) + " runs MuckArena " + version + ", this is " + Plugin.Version);
            if (Net.Modded.Add(from)) Ui.Banner(Game.NameOf(from) + " joined the arena", Tone.Info);
            dirty = true;
        }

        public void OnChoice(int from, bool wantsIn, bool ready, int team)
        {
            Fighter f = Find(from);
            if (f == null) return;
            if (!Running)
            {
                f.In = wantsIn;
                f.Team = Mathf.Clamp(team, 0, 1);
            }
            f.Ready = ready;
            dirty = true;
        }

        public void HostAddBot()
        {
            if (!Game.IsHost || Running || Fighters.Count(f => f.Bot) >= Bots.Max) return;
            int id = Bots.FirstId;
            while (Find(id) != null) id++;
            AddFighter(id, true);
        }

        public void HostRemoveBot()
        {
            Fighter bot = Fighters.LastOrDefault(f => f.Bot);
            if (!Game.IsHost || Running || bot == null) return;
            Fighters.Remove(bot);
            dirty = true;
        }

        public void HostToggleTeam(Fighter f)
        {
            if (!Game.IsHost || Running) return;
            f.Team = 1 - f.Team;
            dirty = true;
        }

        public void HostSettingsChanged()
        {
            dirty = true;
        }

        /// <summary>Starts a match. Returns null, or why it cannot start.</summary>
        public string HostStart()
        {
            if (!Game.IsHost) return "Only the host can start.";
            if (Running) return "A match is already running.";
            if (GameManager.gameSettings.gameMode == GameSettings.GameMode.Versus) return "Not available in the game's own Versus mode.";
            if (Game.TowerDefenseBusy) return "Finish the MuckTD wave first.";
            foreach (Fighter f in Players)
                if (!f.Bot && (Game.Player(f.Id) == null || Game.Player(f.Id).dead)) return Game.NameOf(f.Id) + " is dead. Revive them first.";
            int count = Players.Count();
            if (count == 0) return "Nobody takes part.";
            if (count < 2 && Settings.Mode != Mode.Football) return "You need an opponent. Add a bot or wait for a friend.";
            if (Info.Teams && Settings.Mode != Mode.Football && (Players.All(f => f.Team == 0) || Players.All(f => f.Team == 1))) return "Both teams need a player.";

            Center = Arena.InTheSky;
            if (Info.PicksMap && Settings.Map == Map.Island)
            {
                Vector3 c;
                if (!Arena.FindIslandSpot(Game.Position(Game.MyId), out c)) return "No flat ground nearby. Move to open land or pick an arena.";
                Center = c;
            }
            Round = 0;
            Winner = -1;
            HillOwner = -1;
            TeamScore[0] = TeamScore[1] = 0;
            foreach (Fighter f in Fighters) f.Score = f.Kills = f.Deaths = f.Level = f.Percent = f.Dealt = f.Streak = f.BestStreak = 0;
            clock = Info.Seconds;
            firstInfected = UnityEngine.Random.Range(0, 100);
            BeginLoadout();
            return null;
        }

        public void HostStop()
        {
            if (!Game.IsHost || !Running) return;
            SetPhase(Phase.Idle, 0f);
        }

        // ================================================================ host: rounds

        private void BeginLoadout()
        {
            foreach (Fighter f in Fighters)
            {
                f.Ready = f.Bot;
                f.Alive = false;
                f.Percent = 0;
                Client c;
                if (!f.Bot && Server.clients.TryGetValue(f.Id, out c) && c != null && c.player != null) c.player.dead = false;
            }
            // with a fixed kit there is nothing to choose, only a moment to read the rules
            bool choose = Info.PicksLoadout && (Settings.Style == Style.PointBuild || Settings.Style == Style.OwnItems);
            SetPhase(Phase.Loadout, choose ? Plugin.LoadoutSeconds.Value : 5f);
        }

        private void BeginRound()
        {
            Round++;
            Winner = -1;
            HillOwner = -1;
            suddenDeath = false;
            decideAt = -1f;
            if (Settings.Mode == Mode.Infection)
            {
                List<Fighter> all = Players.ToList();
                int first = (firstInfected + Round) % all.Count;
                for (int i = 0; i < all.Count; i++) all[i].Team = i == first ? 0 : 1;
                Net.Text(Game.NameOf(all[first].Id) + " is infected!", Tone.Bad);
            }
            ResetGoals();
            int[] slot = new int[3];
            foreach (Fighter f in Players)
            {
                f.Percent = 0;
                f.LastHitBy = -1;
                SpawnFighter(f, Arena.Spawn(Info.Teams ? f.Team : 2, slot[Info.Teams ? f.Team : 2]++, Info.Teams ? 0 : Players.Count()));
            }
            if (Settings.Mode == Mode.Football) Ball.HostPlace();
            roundStart = Time.time;
            SetPhase(Phase.Countdown, 4f);
        }

        private void SpawnFighter(Fighter f, Pose at)
        {
            f.Alive = true;
            f.SpawnedAt = Time.time;
            f.LastPos = at.position;
            f.Percent = 0;
            f.Buff = 0;
            if (!f.Bot)
            {
                Client c;
                if (Server.clients.TryGetValue(f.Id, out c) && c != null && c.player != null)
                {
                    c.player.dead = false;
                    c.player.currentHp = PowerupInventory.Instance.GetMaxHpAndShield(c.player.powerups);
                }
            }
            dirty = true;
            Net.Spawn(f.Id, at.position, at.rotation.eulerAngles.y);
            if (f.Bot) Bots.Instance.HostSpawned(f, at);
        }

        private void HostTick()
        {
            switch (Phase)
            {
                case Phase.Loadout:
                    if (Players.All(f => f.Ready) && TimeLeft > 1.5f && (Info.PicksLoadout && (Settings.Style == Style.PointBuild || Settings.Style == Style.OwnItems)))
                    {
                        PhaseEnds = Time.unscaledTime + 1f;
                        dirty = true;
                    }
                    if (TimeLeft <= 0f) BeginRound();
                    break;
                case Phase.Countdown:
                    if (TimeLeft <= 0f) SetPhase(Phase.Fight, Info.Elimination || Settings.Mode == Mode.Infection ? Info.Seconds : clock);
                    break;
                case Phase.Fight:
                    HostFight();
                    break;
                case Phase.RoundEnd:
                    if (TimeLeft > 0f) break;
                    if (Info.Elimination && Info.PicksLoadout) BeginLoadout();
                    else BeginRound();
                    break;
                case Phase.MatchEnd:
                    if (TimeLeft <= 0f) SetPhase(Phase.Idle, 0f);
                    break;
            }
        }

        private void HostFight()
        {
            float dt = Time.deltaTime;
            foreach (Fighter f in Players)
            {
                Vector3 pos = Game.Position(f.Id);
                if (dt > 0f) f.Velocity = Vector3.Lerp(f.Velocity, (pos - f.LastPos) / dt, dt * 8f);
                f.LastPos = pos;
            }
            if (!Info.Elimination)
            {
                foreach (Fighter f in Players.ToList())
                    if (!f.Alive && Time.time >= f.RespawnAt) SpawnFighter(f, Arena.RespawnPoint(f));
            }
            HostGoals();
            if (Phase != Phase.Fight) return;
            if (Settings.Mode == Mode.KingOfTheHill) HostHill(dt);
            if (Info.Elimination)
            {
                if (FireRing && !suddenDeath)
                {
                    suddenDeath = true;
                    Net.Text("SUDDEN DEATH! Get to the middle", Tone.Bad);
                }
                if (suddenDeath)
                {
                    painTick -= dt;
                    if (painTick <= 0f)
                    {
                        painTick = 1f;
                        foreach (Fighter f in Players.Where(x => x.Alive && Arena.InFire(Game.Position(x.Id))).ToList())
                        {
                            int burn = TimeLeft < 8f ? 20 : 10;    // once the ring stands still nobody eats his way through
                            Net.Hit(-1, f.Id, burn, Vector3.zero, 0, Game.Position(f.Id));
                            if (f.Bot) Bots.Instance.HostEnvironmentHit(f.Id, burn);
                        }
                    }
                }
                if (decideAt > 0f && Time.time >= decideAt) Decide();
            }
            if (Phase == Phase.Fight && TimeLeft <= 0f) TimeUp();
        }

        /// <summary>The last half minute of a round to the last one standing: a ring of fire closes in.</summary>
        public bool FireRing { get { return Fighting && Info.Elimination && Settings.Mode != Mode.PushOff && Settings.Mode != Mode.BombTag && TimeLeft < 30f; } }

        private void HostHill(float dt)
        {
            List<Fighter> on = Players.Where(f => f.Alive && Game.Flat(Game.Position(f.Id) - Arena.HillCenter).magnitude <= Arena.HillRadius && Mathf.Abs(Game.Position(f.Id).y - Arena.HillCenter.y) < 7f).ToList();
            int owner = on.Count > 0 && on.All(f => f.Team == on[0].Team) ? on[0].Team : -1;
            if (owner != HillOwner)
            {
                HillOwner = owner;
                hillTick = 1f;
                dirty = true;
            }
            if (owner < 0) return;
            hillTick -= dt;
            if (hillTick > 0f) return;
            hillTick += 1f;
            TeamScore[owner]++;
            foreach (Fighter f in on) f.Score++;
            dirty = true;
            if (TeamScore[owner] >= Settings.Target) EndRound(owner, true);
        }

        public void HostGoal(int team, int scorer)
        {
            if (!Fighting) return;
            TeamScore[team]++;
            Fighter f = Find(scorer);
            bool own = f != null && f.Team != team;
            if (f != null && !own) f.Score++;
            Net.Text((own ? "OWN GOAL by " : "GOAL! ") + (f != null ? Game.NameOf(f.Id) : TeamName(team)), Tone.Big);
            clock = TimeLeft;
            EndRound(team, TeamScore[team] >= Settings.Target);
        }

        private void TimeUp()
        {
            if (Info.Elimination)
            {
                Decide();
                if (Phase == Phase.Fight) EndRound(-1, false);
                return;
            }
            if (Settings.Mode == Mode.Infection)
            {
                foreach (Fighter f in Players.Where(x => x.Team == 1)) f.Score += 2;
                EndInfection(1);
            }
            else if (Info.Teams) EndRound(TeamScore[0] == TeamScore[1] ? -1 : TeamScore[0] > TeamScore[1] ? 0 : 1, true);
            else
            {
                int best = Players.Max(f => f.Score);
                List<Fighter> top = Players.Where(f => f.Score == best).ToList();
                EndRound(top.Count == 1 ? top[0].Id : -1, true);
            }
        }

        private void Infect(Fighter victim, Fighter by)
        {
            if (victim.Team == 0) return;
            victim.Team = 0;
            victim.Deaths++;
            victim.LastHitAt = Time.time;
            if (by != null) { by.Kills++; by.Score++; }
            dirty = true;
            Net.Text(Game.NameOf(victim.Id) + " is infected!", Tone.Bad);
            if (victim.Bot) Bots.Instance.HostRearm(victim);
            if (Players.All(f => f.Team == 0)) EndInfection(0);
        }

        /// <summary>The round goes to a side, the match to whoever has collected enough points.</summary>
        private void EndInfection(int side)
        {
            int best = Players.Max(f => f.Score);
            List<Fighter> top = Players.Where(f => f.Score == best).ToList();
            bool over = best >= Settings.Target && top.Count == 1;
            EndRound(over ? top[0].Id : side, over);
        }

        private void CheckElimination()
        {
            // a short wait, so that two fighters killing each other is a draw
            if (decideAt < 0f && SidesAlive() <= 1) decideAt = Time.time + 0.5f;
        }

        private int SidesAlive()
        {
            return Info.Teams ? Players.Where(f => f.Alive).Select(f => f.Team).Distinct().Count() : Players.Count(f => f.Alive);
        }

        private void Decide()
        {
            decideAt = -1f;
            List<Fighter> alive = Players.Where(f => f.Alive).ToList();
            if (SidesAlive() > 1) return;
            int winner = alive.Count == 0 ? -1 : Info.Teams ? alive[0].Team : alive[0].Id;
            bool over = false;
            if (winner >= 0)
            {
                if (Info.Teams) over = ++TeamScore[winner] >= Settings.Target;
                else over = ++alive[0].Score >= Settings.Target;
            }
            EndRound(winner, over);
        }

        private void EndRound(int winner, bool matchOver)
        {
            if (Phase != Phase.Fight) return;
            Winner = winner;
            bool goal = Settings.Mode == Mode.Football && !matchOver;
            SetPhase(matchOver ? Phase.MatchEnd : Phase.RoundEnd, matchOver ? 12f : goal ? 3.5f : 6f);
        }

        // ================================================================ host: fighting

        public void OnDied(int victim, int killer)
        {
            Fighter v = Find(victim);
            if (!Fighting || v == null || !v.Alive) return;
            // falling off the arena counts for whoever pushed last
            if (killer < 0 && v.LastHitBy >= 0 && Time.time - v.LastHitAt < 6f) killer = v.LastHitBy;
            Fighter k = Find(killer);
            v.Alive = false;
            v.Deaths++;
            v.Streak = 0;
            v.RespawnAt = Time.time + 3f;
            v.LastHitBy = -1;
            if (k == v) k = null;
            if (k != null && Enemies(k.Id, v.Id))
            {
                k.Kills++;
                k.BestStreak = Mathf.Max(k.BestStreak, ++k.Streak);
            }
            dirty = true;
            Net.Kill(victim, k != null ? k.Id : -1);

            if (Info.Elimination)
            {
                CheckElimination();
                return;
            }
            if (Settings.Mode == Mode.Infection)
            {
                Infect(v, null);
                return;
            }
            if (Settings.Mode == Mode.OneArrow && k != null && k.Bot) Bots.Instance.HostGiveArrow(k);
            if (Settings.Mode == Mode.Deathmatch || Settings.Mode == Mode.OneArrow)
            {
                if (k != null) k.Score++;
                else v.Score = Mathf.Max(0, v.Score - 1);
                if (k != null && k.Score >= Settings.Target) EndRound(k.Id, true);
            }
            else if (Settings.Mode == Mode.WeaponLadder)
            {
                if (k == null) return;
                k.Level++;
                k.Score = k.Level;
                if (k.Level >= Shop.Ladder.Length) EndRound(k.Id, true);
                else if (k.Level == Shop.Ladder.Length - 1) Net.Text(Game.NameOf(k.Id) + " is on the last weapon!", Tone.Bad);
                if (k.Bot) Bots.Instance.HostGiveLadderWeapon(k);
            }
        }

        /// <summary>A fighter says it hit somebody. damage is the weapon's damage with the attacker's own bonuses.</summary>
        public void OnHitRequest(int attacker, int victim, int damage, int weapon, int effect, Vector3 pos, bool ranged)
        {
            Fighter a = Find(attacker), v = Find(victim);
            if (!Fighting || a == null || v == null || !a.Alive || !v.Alive || !Enemies(attacker, victim)) return;
            bool respawns = !Info.Elimination;
            if (respawns && Time.time - v.SpawnedAt < 2f) return;
            Vector3 dir = Game.Flat(Game.Position(victim) - Game.Position(attacker));
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
            v.LastHitBy = attacker;
            v.LastHitAt = Time.time;

            if (Settings.Mode == Mode.PushOff)
            {
                bool stone = weapon == 90;
                // the stick is quick, the stone swings slowly and hits hard
                v.Percent = Mathf.Min(300, v.Percent + (stone ? 17 : 6));
                float force = (stone ? 11f : 7f) * (1f + v.Percent / 90f);
                dirty = true;
                Net.Hit(attacker, victim, 0, dir * force + Vector3.up * (4f + force * 0.22f), effect, pos);
                return;
            }
            if (Settings.Mode == Mode.BombTag)
            {
                BombHit(a, v, dir, effect, pos);
                return;
            }
            if (Settings.Mode == Mode.Football)
            {
                if (Time.time < a.NextPush) return;
                a.NextPush = Time.time + 1.5f;
                Net.Hit(attacker, victim, 0, dir * 17f + Vector3.up * 6f, effect, pos);
                return;
            }

            if (Settings.Mode == Mode.Infection)
            {
                if (a.Team == 0)
                {
                    // nobody is caught in the first seconds
                    if (Time.time - roundStart > 4f) Infect(v, a);
                }
                else Net.Hit(attacker, victim, 0, dir * 15f + Vector3.up * 6f, effect, pos);
                return;
            }
            if (Settings.Mode == Mode.OneArrow)
            {
                int hurt = ranged ? 500 : 34;
                a.Dealt += v.Bot ? Mathf.Min(hurt, Mathf.CeilToInt(Bots.Instance.HpOf(victim))) : Mathf.Min(hurt, 100);
                Net.Hit(attacker, victim, hurt, ranged ? Vector3.zero : dir * 6f + Vector3.up * 2f, effect, pos);
                if (v.Bot && Bots.Instance.HostDamage(v, hurt)) OnDied(victim, attacker);
                return;
            }

            float armor = 0f;
            Client c;
            if (v.Bot) armor = Bots.Instance.ArmorOf(victim);
            else if (Server.clients.TryGetValue(victim, out c) && c != null && c.player != null)
                armor = c.player.totalArmor + PowerupInventory.Instance.GetDefenseMultiplier(c.player.powerups);
            int dealt = Mathf.Max(1, GameManager.instance.CalculateDamage(damage * Settings.Damage / 100f * (a.Buff == 3 ? 1.5f : 1f) * (v.Buff == 4 ? 0.5f : 1f), armor, 0f, 0f));
            // blows beyond the last bit of health do not count
            float rest = v.Bot ? Bots.Instance.HpOf(victim) : Server.clients.TryGetValue(victim, out c) && c != null && c.player != null && c.player.currentHp > 0 ? c.player.currentHp : dealt;
            a.Dealt += Mathf.Min(dealt, Mathf.CeilToInt(rest));
            dirty = true;
            Net.Hit(attacker, victim, dealt, ranged ? Vector3.zero : dir * 5f + Vector3.up * 2f, effect, pos);
            if (v.Bot && Bots.Instance.HostDamage(v, dealt)) OnDied(victim, attacker);
        }

        // ================================================================ names

        public static string TeamName(int team) { return team == 0 ? "Red" : "Blue"; }

        public static readonly Color Red = new Color(0.93f, 0.33f, 0.28f), Blue = new Color(0.3f, 0.6f, 0.98f), Neutral = new Color(1f, 0.83f, 0.42f);

        public static Color TeamColor(int team) { return team == 0 ? Red : team == 1 ? Blue : Neutral; }

        public string WinnerText()
        {
            if (Winner < 0) return "Draw";
            if (Settings.Mode == Mode.Infection && Phase != Phase.MatchEnd) return Winner == 0 ? "The infection" : "The survivors";
            return Info.Teams ? TeamName(Winner) + " team" : Game.NameOf(Winner);
        }

        public bool IWon { get { return Winner >= 0 && Me != null && (Info.Teams || (Settings.Mode == Mode.Infection && Phase != Phase.MatchEnd) ? Me.Team == Winner : Me.Id == Winner); } }
    }
}
