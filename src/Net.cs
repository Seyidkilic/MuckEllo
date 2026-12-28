using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MuckArena
{
    /// <summary>
    /// Custom packets on the game's own connection. The host decides everything and tells the players who announced
    /// that they run the mod (C_Hello); players without it never receive these packets.
    /// </summary>
    internal static class Net
    {
        private const int S_State = 34100, S_Spawn = 34101, S_Kill = 34102, S_Hit = 34103, S_Bots = 34104, S_Ball = 34105, S_Text = 34106, S_Arrow = 34107, S_Effect = 34108;
        private const int C_Hello = 34150, C_Choice = 34151, C_Died = 34152, C_Hit = 34153, C_Kick = 34154, C_Powerups = 34155;

        public static readonly HashSet<int> Modded = new HashSet<int>();
        private static Action<int, Packet> serverTcp, serverUdp;
        private static Action<Packet> clientTcp;
        private static bool bound;

        public static void Bind()
        {
            if (!bound)
            {
                bound = true;
                serverTcp = AccessTools.MethodDelegate<Action<int, Packet>>(AccessTools.Method(typeof(ServerSend), "SendTCPData", new[] { typeof(int), typeof(Packet) }));
                serverUdp = AccessTools.MethodDelegate<Action<int, Packet>>(AccessTools.Method(typeof(ServerSend), "SendUDPData", new[] { typeof(int), typeof(Packet) }));
                clientTcp = AccessTools.MethodDelegate<Action<Packet>>(AccessTools.Method(typeof(ClientSend), "SendTCPData", new[] { typeof(Packet) }));
            }
            Dictionary<int, LocalClient.PacketHandler> c = LocalClient.packetHandlers;
            if (c != null && !c.ContainsKey(S_State))
            {
                c[S_State] = p => Safe("state", () => Match.Instance.ReadState(p));
                c[S_Spawn] = p => Safe("spawn", () => LocalFighter.Instance.OnSpawn(p.ReadInt(), p.ReadVector3(), p.ReadFloat()));
                c[S_Kill] = p => Safe("kill", () => LocalFighter.Instance.OnKill(p.ReadInt(), p.ReadInt()));
                c[S_Hit] = p => Safe("hit", () => LocalFighter.Instance.OnHit(p.ReadInt(), p.ReadInt(), p.ReadInt(), p.ReadVector3(), p.ReadInt(), p.ReadVector3()));
                c[S_Bots] = p => Safe("bots", () => Bots.Instance.ReadPositions(p));
                c[S_Ball] = p => Safe("ball", () => Ball.OnState(p.ReadVector3(), p.ReadVector3()));
                c[S_Effect] = p => Safe("effect", () => Match.Instance.OnEffect(p.ReadInt(), p.ReadInt(), p.ReadInt(), p.ReadVector3()));
                c[S_Text] = p => Safe("text", () => Ui.Banner(p.ReadString(), (Tone)p.ReadInt()));
                c[S_Arrow] = p => Safe("arrow", () => Bots.ShowArrow(p.ReadInt(), p.ReadVector3(), p.ReadVector3(), p.ReadFloat(), p.ReadInt()));
            }
            Dictionary<int, Server.PacketHandler> s = Server.PacketHandlers;
            if (s != null && !s.ContainsKey(C_Hello))
            {
                s[C_Hello] = (from, p) => Safe("hello", () => Match.Instance.OnHello(from, p.ReadString()));
                s[C_Choice] = (from, p) => Safe("choice", () => Match.Instance.OnChoice(from, p.ReadBool(), p.ReadBool(), p.ReadInt()));
                s[C_Died] = (from, p) => Safe("died", () => Match.Instance.OnDied(from, p.ReadInt()));
                s[C_Hit] = (from, p) => Safe("hit", () => Match.Instance.OnHitRequest(from, p.ReadInt(), p.ReadInt(), p.ReadInt(), p.ReadInt(), p.ReadVector3(), p.ReadBool()));
                s[C_Kick] = (from, p) => Safe("kick", () => Ball.HostKick(from, p.ReadVector3(), p.ReadBool()));
                s[C_Powerups] = (from, p) => Safe("powerups", () => HostSetPowerups(from, ReadInts(p)));
            }
        }

        private static void Safe(string what, Action a)
        {
            try
            {
                a();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Packet " + what + ": " + e);
            }
        }

        private static int[] ReadInts(Packet p)
        {
            int[] v = new int[Mathf.Clamp(p.ReadInt(), 0, 256)];
            for (int i = 0; i < v.Length; i++) v[i] = p.ReadInt();
            return v;
        }

        // ================================================================ host -> players

        private static void ToAll(int id, Action<Packet> write, bool reliable = true)
        {
            if (!Game.IsHost || Server.clients == null || Modded.Count == 0) return;
            using (Packet p = new Packet(id))
            {
                write(p);
                foreach (int c in Modded)
                {
                    Client client;
                    if (c == Game.MyId || !Server.clients.TryGetValue(c, out client) || client == null || client.player == null) continue;
                    try
                    {
                        (reliable ? serverTcp : serverUdp)(c, p);
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogWarning("Send to " + c + ": " + e.Message);
                    }
                }
            }
        }

        public static void State() { ToAll(S_State, p => Match.Instance.WriteState(p)); }

        public static void Spawn(int id, Vector3 pos, float yaw)
        {
            ToAll(S_Spawn, p => { p.Write(id); p.Write(pos); p.Write(yaw); });
            LocalFighter.Instance.OnSpawn(id, pos, yaw);
        }

        public static void Kill(int victim, int killer)
        {
            ToAll(S_Kill, p => { p.Write(victim); p.Write(killer); });
            LocalFighter.Instance.OnKill(victim, killer);
        }

        public static void Hit(int attacker, int victim, int damage, Vector3 push, int effect, Vector3 pos)
        {
            ToAll(S_Hit, p => { p.Write(attacker); p.Write(victim); p.Write(damage); p.Write(push); p.Write(effect); p.Write(pos); });
            LocalFighter.Instance.OnHit(attacker, victim, damage, push, effect, pos);
        }

        public static void Effect(int kind, int who, int value, Vector3 pos)
        {
            ToAll(S_Effect, p => { p.Write(kind); p.Write(who); p.Write(value); p.Write(pos); });
            Match.Instance.OnEffect(kind, who, value, pos);
        }

        public static void Text(string text, Tone tone)
        {
            ToAll(S_Text, p => { p.Write(text); p.Write((int)tone); });
            Ui.Banner(text, tone);
        }

        public static void BotPositions(Action<Packet> write) { ToAll(S_Bots, write, false); }

        public static void BallState(Vector3 pos, Vector3 velocity) { ToAll(S_Ball, p => { p.Write(pos); p.Write(velocity); }, false); }

        public static void Arrow(int from, Vector3 pos, Vector3 dir, float force, int item)
        {
            ToAll(S_Arrow, p => { p.Write(from); p.Write(pos); p.Write(dir); p.Write(force); p.Write(item); });
            Bots.ShowArrow(from, pos, dir, force, item);
        }

        // ================================================================ player -> host (the host calls the handler directly)

        private static void ToHost(int id, Action<Packet> write)
        {
            using (Packet p = new Packet(id))
            {
                write(p);
                clientTcp(p);
            }
        }

        public static void Hello() { ToHost(C_Hello, p => p.Write(Plugin.Version)); }

        public static void Choice(bool wantsIn, bool ready, int team)
        {
            if (Game.IsHost) Match.Instance.OnChoice(Game.MyId, wantsIn, ready, team);
            else ToHost(C_Choice, p => { p.Write(wantsIn); p.Write(ready); p.Write(team); });
        }

        public static void Died(int killer)
        {
            if (Game.IsHost) Match.Instance.OnDied(Game.MyId, killer);
            else ToHost(C_Died, p => p.Write(killer));
        }

        public static void HitRequest(int victim, int damage, int weapon, int effect, Vector3 pos, bool ranged)
        {
            if (Game.IsHost) Match.Instance.OnHitRequest(Game.MyId, victim, damage, weapon, effect, pos, ranged);
            else ToHost(C_Hit, p => { p.Write(victim); p.Write(damage); p.Write(weapon); p.Write(effect); p.Write(pos); p.Write(ranged); });
        }

        public static void Kick(Vector3 dir, bool lob)
        {
            if (Game.IsHost) Ball.HostKick(Game.MyId, dir, lob);
            else ToHost(C_Kick, p => { p.Write(dir); p.Write(lob); });
        }

        /// <summary>The host works out armor and max health from its own copy of everybody's power-ups.</summary>
        public static void Powerups(int[] counts)
        {
            if (Game.IsHost) HostSetPowerups(Game.MyId, counts);
            else ToHost(C_Powerups, p => { p.Write(counts.Length); foreach (int c in counts) p.Write(c); });
        }

        private static void HostSetPowerups(int from, int[] counts)
        {
            Client c;
            if (Server.clients == null || !Server.clients.TryGetValue(from, out c) || c == null || c.player == null || counts.Length != c.player.powerups.Length) return;
            for (int i = 0; i < counts.Length; i++) c.player.powerups[i] = Mathf.Max(0, counts[i]);
        }
    }
}
