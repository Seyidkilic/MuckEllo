using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MuckArena
{
    /// <summary>Everything drawn on the screen: lobby, loadout shop, score display, kill feed and results.</summary>
    public class Ui : MonoBehaviour
    {
        public static Ui Instance;

        private sealed class Kill { public string Killer, Victim; public Color KillerColor, VictimColor; public float Until; }

        private static readonly Color Back = new Color(0.075f, 0.085f, 0.11f, 0.97f), Card = new Color(0.135f, 0.15f, 0.19f, 1f), CardHover = new Color(0.19f, 0.21f, 0.27f, 1f),
            Accent = new Color(0.98f, 0.72f, 0.25f), Text = new Color(0.94f, 0.95f, 0.97f), Dim = new Color(0.62f, 0.66f, 0.73f), Good = new Color(0.36f, 0.78f, 0.42f), Bad = new Color(0.95f, 0.4f, 0.35f);

        private bool open, wasOpen;
        private ShopTab tab;
        private string message = "";
        private float messageUntil;
        private readonly List<Kill> kills = new List<Kill>();
        private string banner = "";
        private Color bannerColor;
        private float bannerUntil;
        private bool bannerBig;
        private Vector2 shopScroll, buildScroll;
        private ShopEntry hovered;
        private int closedFrame = -1;

        // drawing helpers
        private float k = 1f;
        private readonly Dictionary<int, GUIStyle> styles = new Dictionary<int, GUIStyle>();
        private float stylesFor = -1f;

        /// <summary>The panel is open: the game must not use mouse and attack keys.</summary>
        public bool TakesInput { get { return open; } }
        public bool SwallowsKeys { get { return open || closedFrame == Time.frameCount; } }

        private bool Shopping { get { Match m = Match.Instance; return m.Phase == Phase.Loadout && m.Mine && m.Settings.Info.PicksLoadout && (m.Settings.Style == Style.PointBuild || m.Settings.Style == Style.OwnItems); } }

        private void Awake()
        {
            Instance = this;
        }

        public void ResetState()
        {
            open = wasOpen = false;
            kills.Clear();
            bannerUntil = messageUntil = 0f;
        }

        public void OnPhase(Phase from, Phase to)
        {
            if (to == Phase.Loadout)
            {
                kills.Clear();
                bool mine = Match.Instance.Mine;
                open = mine && Shopping;
            }
            else if (to == Phase.Idle) open = Match.Instance.Me != null && Match.Instance.Me.In && from == Phase.MatchEnd;
            else if (to != Phase.RoundEnd) open = false;
            if (to == Phase.Fight) Banner(Match.Instance.Settings.Mode == Mode.Football ? "PLAY!" : "FIGHT!", Tone.Big);
        }

        public static void Banner(string text, Tone tone)
        {
            Ui u = Instance;
            u.banner = text;
            u.bannerBig = tone == Tone.Big;
            u.bannerColor = tone == Tone.Good ? Good : tone == Tone.Bad ? Bad : tone == Tone.Big ? Accent : Text;
            u.bannerUntil = Time.unscaledTime + (tone == Tone.Big ? 1.8f : 2.5f);
        }

        public void AddKill(int killer, int victim)
        {
            Match m = Match.Instance;
            Fighter k1 = m.Find(killer), v = m.Find(victim);
            kills.Add(new Kill
            {
                Killer = killer >= 0 ? Game.NameOf(killer) : "", Victim = Game.NameOf(victim), Until = Time.unscaledTime + 6f,
                KillerColor = ColorOf(k1), VictimColor = ColorOf(v)
            });
            if (kills.Count > 6) kills.RemoveAt(0);
            if (killer == Game.MyId && victim != killer) Banner("You knocked out " + Game.NameOf(victim), Tone.Good);
            else if (victim == Game.MyId) Banner(killer >= 0 ? "Knocked out by " + Game.NameOf(killer) : "You are out", Tone.Bad);
        }

        private static Color ColorOf(Fighter f)
        {
            if (f == null) return Text;
            if (Match.Instance.Sides && Match.Instance.Running) return Match.TeamColor(f.Team);
            return f.Id == Game.MyId ? Accent : Text;
        }

        private void Say(string text)
        {
            message = text ?? "";
            messageUntil = Time.unscaledTime + 5f;
        }

        // ================================================================ input

        private void Update()
        {
            try
            {
                if (!Game.Playing)
                {
                    open = wasOpen = false;
                    return;
                }
                bool typing = ChatBox.Instance != null && ChatBox.Instance.typing;
                bool paused = OtherInput.Instance.pauseUi.activeInHierarchy || OtherInput.Instance.settingsUi.activeInHierarchy;
                if (!typing && !paused && Input.GetKeyDown(Plugin.KeyMenu.Value))
                {
                    if (!open && InventoryUI.Instance.gameObject.activeInHierarchy) OtherInput.Instance.ToggleInventory(OtherInput.CraftingState.Inventory);
                    open = !open;
                }
                else if (open && Input.GetKeyDown(KeyCode.Escape)) open = false;

                if (open)
                {
                    Cursor.visible = true;
                    Cursor.lockState = CursorLockMode.None;
                    OtherInput.lockCamera = true;
                }
                else if (wasOpen)
                {
                    closedFrame = Time.frameCount;
                    bool other = paused || InventoryUI.Instance.gameObject.activeInHierarchy;
                    if (!other)
                    {
                        Cursor.visible = false;
                        Cursor.lockState = CursorLockMode.Locked;
                        OtherInput.lockCamera = false;
                    }
                }
                wasOpen = open;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Ui: " + e);
            }
        }

        // ================================================================ drawing helpers

        private Rect R(float x, float y, float w, float h) { return new Rect(x * k, y * k, w * k, h * k); }

        private void Box(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = new Color(c.r, c.g, c.b, c.a * old.a);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private GUIStyle S(int size, TextAnchor anchor, bool bold = false, bool wrap = false)
        {
            if (stylesFor != k)
            {
                styles.Clear();
                stylesFor = k;
            }
            int key = size * 100 + (int)anchor * 4 + (bold ? 2 : 0) + (wrap ? 1 : 0);
            GUIStyle s;
            if (styles.TryGetValue(key, out s)) return s;
            s = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(8, Mathf.RoundToInt(size * k)), alignment = anchor, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, wordWrap = wrap,
                clipping = wrap ? TextClipping.Clip : TextClipping.Overflow, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0), richText = false
            };
            s.normal.textColor = Color.white;
            styles[key] = s;
            return s;
        }

        private void Label(Rect r, string text, int size, Color c, TextAnchor a = TextAnchor.MiddleLeft, bool bold = false, bool wrap = false, bool shadow = false)
        {
            Color old = GUI.color;
            GUIStyle s = S(size, a, bold, wrap);
            if (shadow)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.75f * c.a * old.a);
                GUI.Label(new Rect(r.x + 2f * k, r.y + 2f * k, r.width, r.height), text, s);
            }
            GUI.color = new Color(c.r, c.g, c.b, c.a * old.a);
            GUI.Label(r, text, s);
            GUI.color = old;
        }

        private bool Hover(Rect r) { return r.Contains(Event.current.mousePosition); }

        private bool Button(Rect r, string text, bool enabled = true, bool strong = false, int size = 20)
        {
            bool over = enabled && Hover(r);
            Color c = strong ? (over ? new Color(1f, 0.8f, 0.4f) : Accent) : over ? CardHover : Card;
            if (!enabled) c = new Color(Card.r, Card.g, Card.b, 0.5f);
            Box(r, c);
            Label(r, text, size, !enabled ? new Color(Dim.r, Dim.g, Dim.b, 0.6f) : strong ? new Color(0.1f, 0.09f, 0.05f) : Text, TextAnchor.MiddleCenter, strong);
            if (!enabled || !over || Event.current.type != EventType.MouseDown || Event.current.button != 0) return false;
            Event.current.Use();
            if (OtherInput.Instance != null && OtherInput.Instance.UiSfx != null) OtherInput.Instance.UiSfx.PlayClick();
            return true;
        }

        private void Icon(Rect r, Sprite s)
        {
            if (s == null || s.texture == null || Event.current.type != EventType.Repaint) return;
            Rect t = s.textureRect;
            GUI.DrawTextureWithTexCoords(r, s.texture, new Rect(t.x / s.texture.width, t.y / s.texture.height, t.width / s.texture.width, t.height / s.texture.height));
        }

        // ================================================================ frame

        private void OnGUI()
        {
            if (!Game.Playing) return;
            try
            {
                k = Screen.height / 1080f * Plugin.UiScale.Value;
                GUI.depth = -20;
                Match m = Match.Instance;
                if (m.Running) Hud();
                if (open)
                {
                    if (m.Running && Shopping) ShopPanel();
                    else LobbyPanel();
                }
                DrawBanner();
            }
            catch (Exception e)
            {
                if (e is ExitGUIException) throw;
                Plugin.Log.LogError("Draw: " + e);
                open = false;
            }
        }

        private float W { get { return Screen.width / k; } }
        private float H { get { return Screen.height / k; } }

        // ================================================================ lobby

        private void LobbyPanel()
        {
            Match m = Match.Instance;
            const float w = 1240f, h = 780f;
            float x = (W - w) * 0.5f, y = (H - h) * 0.5f;
            Box(R(x, y, w, h), Back);
            Box(R(x, y, w, 4f), Accent);
            Label(R(x + 32f, y + 18f, 500f, 50f), "MuckArena", 34, Text, TextAnchor.MiddleLeft, true);
            Label(R(x + 230f, y + 24f, 600f, 44f), "arena fights, your world stays as it is", 18, Dim);
            if (Button(R(x + w - 62f, y + 20f, 40f, 40f), "X")) open = false;

            if (!m.Connected)
            {
                Label(R(x, y + 300f, w, 60f), "The host does not have MuckArena installed.", 24, Text, TextAnchor.MiddleCenter);
                return;
            }
            if (m.Running)
            {
                Label(R(x, y + 250f, w, 60f), m.Settings.Info.Name + " is running", 28, Text, TextAnchor.MiddleCenter, true);
                Label(R(x, y + 305f, w, 40f), m.Mine ? "Close this window to go on." : "You can join the next match.", 20, Dim, TextAnchor.MiddleCenter);
                if (Game.IsHost && Button(R(x + w * 0.5f - 130f, y + 380f, 260f, 56f), "End the match")) m.HostStop();
                return;
            }
            bool host = Game.IsHost;
            MatchSettings s = m.Settings;
            ModeInfo info = s.Info;

            // modes
            Label(R(x + 32f, y + 84f, 300f, 30f), "MODE", 16, Dim, TextAnchor.MiddleLeft, true);
            for (int i = 0; i < ModeInfo.All.Length; i++)
            {
                ModeInfo mi = ModeInfo.All[i];
                Rect r = R(x + 32f, y + 114f + i * 51f, 300f, 46f);
                bool on = s.Mode == mi.Mode;
                Box(r, on ? CardHover : host && Hover(r) ? CardHover : Card);
                if (on) Box(R(x + 32f, y + 114f + i * 51f, 5f, 46f), Accent);
                Label(R(x + 54f, y + 114f + i * 51f, 270f, 46f), mi.Name, 20, on ? Text : host ? Text : Dim, TextAnchor.MiddleLeft, on);
                if (host && Event.current.type == EventType.MouseDown && Event.current.button == 0 && Hover(r))
                {
                    s.Mode = mi.Mode;
                    s.Target = mi.Target;
                    m.HostSettingsChanged();
                    Event.current.Use();
                }
            }

            // settings
            float cx = x + 364f, cy = y + 84f;
            Label(R(cx, cy, 440f, 30f), info.Name.ToUpperInvariant(), 16, Dim, TextAnchor.MiddleLeft, true);
            Label(R(cx, cy + 32f, 440f, 80f), info.Text, 19, Text, TextAnchor.UpperLeft, false, true);
            cy += 124f;
            if (info.PicksMap) Row(cx, ref cy, "Arena", MapName(s.Map), d => s.Map = (Map)Cycle((int)s.Map, d, 6));
            if (info.PicksLoadout)
            {
                Row(cx, ref cy, "Equipment", StyleName(s.Style), d => s.Style = (Style)Cycle((int)s.Style, d, 4));
                if (s.Style == Style.PointBuild || s.Style == Style.RandomKit) Row(cx, ref cy, "Points each", s.Budget.ToString(), d => s.Budget = Mathf.Clamp(s.Budget + d * 10, 20, 400));
                if (s.Style == Style.OwnItems) Row(cx, ref cy, "Items each", s.OwnPicks.ToString(), d => s.OwnPicks = Mathf.Clamp(s.OwnPicks + d, 1, 12));
                if (s.Style == Style.EqualKit) Row(cx, ref cy, "Kit", Shop.KitNames[s.Kit], d => s.Kit = Cycle(s.Kit, d, Shop.KitNames.Length));
            }
            if (info.TargetMin != info.TargetMax) Row(cx, ref cy, "First to", s.Target + " " + info.Unit, d => s.Target = Mathf.Clamp(s.Target + d * info.TargetStep, info.TargetMin, info.TargetMax));
            if (s.Mode != Mode.Football && s.Mode != Mode.PushOff) Row(cx, ref cy, "Weapon damage", s.Damage + "%", d => s.Damage = Mathf.Clamp(s.Damage + d * 10, 10, 200));
            if (info.PicksLoadout) Row(cx, ref cy, "Power orbs", s.Pickups ? "On" : "Off", d => s.Pickups = !s.Pickups);
            Row(cx, ref cy, "Bot skill", new[] { "Easy", "Normal", "Hard" }[s.BotLevel], d => s.BotLevel = Cycle(s.BotLevel, d, 3));
            if (info.PicksLoadout) Label(R(cx, cy + 6f, 440f, 74f), StyleText(s.Style), 17, Dim, TextAnchor.UpperLeft, false, true);

            // players
            float px = x + 840f, py = y + 84f;
            Label(R(px, py, 368f, 30f), "PLAYERS", 16, Dim, TextAnchor.MiddleLeft, true);
            py += 34f;
            foreach (Fighter f in m.Fighters.ToList())
            {
                Box(R(px, py, 368f, 44f), Card);
                Color c = !f.In ? Dim : info.Teams ? Match.TeamColor(f.Team) : Text;
                if (f.In && info.Teams) Box(R(px, py, 5f, 44f), Match.TeamColor(f.Team));
                Label(R(px + 18f, py, 210f, 44f), Short(Game.NameOf(f.Id), 20), 19, c);
                bool mine = f.Id == Game.MyId;
                if (info.Teams && f.In && (host || mine) && Button(R(px + 232f, py + 6f, 62f, 32f), Match.TeamName(f.Team), true, false, 16))
                {
                    if (host) m.HostToggleTeam(f);
                    else Net.Choice(f.In, false, 1 - f.Team);
                }
                if (mine && Button(R(px + 300f, py + 6f, 62f, 32f), f.In ? "Playing" : "Watch", true, false, 15)) Net.Choice(!f.In, false, f.Team);
                py += 50f;
                if (py > y + h - 190f) break;
            }
            if (host)
            {
                if (Button(R(px, y + h - 170f, 180f, 42f), "Add bot", m.Fighters.Count(f => f.Bot) < Bots.Max)) m.HostAddBot();
                if (Button(R(px + 188f, y + h - 170f, 180f, 42f), "Remove bot", m.Fighters.Any(f => f.Bot))) m.HostRemoveBot();
                if (Button(R(px, y + h - 112f, 368f, 76f), "START", true, true, 30))
                {
                    string why = m.HostStart();
                    if (why != null) Say(why);
                }
            }
            else Label(R(px, y + h - 112f, 368f, 76f), "The host starts the match.", 19, Dim, TextAnchor.MiddleCenter);
            if (Time.unscaledTime < messageUntil) Label(R(x + 32f, y + h - 96f, 770f, 44f), message, 20, Bad, TextAnchor.MiddleLeft, true);
            else Label(R(x + 32f, y + h - 96f, 770f, 44f), Plugin.KeyMenu.Value + " opens this window. Items, power-ups, health and position come back after the match.", 16, Dim);
        }

        private void Row(float x, ref float y, string name, string value, Action<int> change)
        {
            bool host = Game.IsHost;
            Label(R(x, y, 150f, 42f), name, 19, Dim);
            Box(R(x + 160f, y, 280f, 42f), Card);
            Label(R(x + 200f, y, 200f, 42f), value, 19, Text, TextAnchor.MiddleCenter);
            if (host)
            {
                int d = Button(R(x + 160f, y, 40f, 42f), "<") ? -1 : Button(R(x + 400f, y, 40f, 42f), ">") ? 1 : 0;
                if (d != 0)
                {
                    change(d);
                    Match.Instance.HostSettingsChanged();
                }
            }
            y += 50f;
        }

        private static int Cycle(int v, int d, int n) { return ((v + d) % n + n) % n; }
        private static string Short(string s, int n) { return s.Length <= n ? s : s.Substring(0, n - 1) + "."; }

        private static string MapName(Map m) { return m == Map.SkyIslands ? "Sky Islands" : m == Map.Island ? "This island" : m.ToString(); }

        private static string StyleName(Style s)
        {
            return s == Style.PointBuild ? "Buy with points" : s == Style.OwnItems ? "Your own items" : s == Style.EqualKit ? "Same kit" : "Random kit";
        }

        private static string StyleText(Style s)
        {
            switch (s)
            {
                case Style.OwnItems: return "Everyone picks from what they carry right now. Nothing is used up.";
                case Style.EqualKit: return "Everyone gets the same equipment.";
                case Style.RandomKit: return "Everyone gets a random build worth the same number of points.";
                default: return "Everyone spends the same points on weapons, armor, power-ups and food.";
            }
        }

        // ================================================================ choosing equipment

        private void ShopPanel()
        {
            Match m = Match.Instance;
            const float w = 1300f, h = 840f;
            float x = (W - w) * 0.5f, y = (H - h) * 0.5f;
            Box(R(x, y, w, h), Back);
            Box(R(x, y, w, 4f), Accent);
            bool own = m.Settings.Style == Style.OwnItems;
            Label(R(x + 32f, y + 16f, 700f, 50f), own ? "Pick from your items" : "Build your fighter", 30, Text, TextAnchor.MiddleLeft, true);
            Label(R(x + w - 332f, y + 16f, 300f, 50f), Mathf.CeilToInt(m.TimeLeft) + " s", 32, m.TimeLeft < 10f ? Bad : Accent, TextAnchor.MiddleRight, true);
            Label(R(x + w - 730f, y + 16f, 580f, 50f), "Ready: " + m.Players.Count(f => f.Ready) + " / " + m.Players.Count(), 19, Dim, TextAnchor.MiddleRight);
            hovered = null;
            bool ready = m.Me.Ready;
            if (own) OwnItems(x, y, w, h, ready);
            else PointShop(x, y, w, h, ready);
            if (Button(R(x + w - 392f, y + h - 92f, 360f, 64f), ready ? "Change my mind" : "READY", true, !ready, 26)) Net.Choice(true, !ready, m.Me.Team);
        }

        private void PointShop(float x, float y, float w, float h, bool locked)
        {
            Dictionary<ShopEntry, int> build = LocalFighter.Instance.Build;
            int budget = Match.Instance.Settings.Budget, spent = Shop.CostOf(build);
            // a build from a richer match
            while (spent > budget && build.Count > 0)
            {
                build.Remove(build.Keys.OrderByDescending(e => e.Cost).First());
                spent = Shop.CostOf(build);
            }
            ShopTab[] tabs = (ShopTab[])Enum.GetValues(typeof(ShopTab));
            for (int i = 0; i < tabs.Length; i++)
            {
                Rect r = R(x + 32f + i * 172f, y + 80f, 164f, 46f);
                if (Button(r, tabs[i] == ShopTab.Bows ? "Bows, arrows" : tabs[i] == ShopTab.Powerups ? "Power-ups" : tabs[i].ToString(), true, false, 18)) { tab = tabs[i]; shopScroll = Vector2.zero; }
                if (tab == tabs[i]) Box(R(x + 32f + i * 172f, y + 122f, 164f, 4f), Accent);
            }
            List<ShopEntry> list = Shop.Entries.Where(e => e.Tab == tab).ToList();
            const float cw = 206f, ch = 112f;
            Rect view = R(x + 32f, y + 142f, 860f, h - 270f);
            Rect content = R(0f, 0f, 836f, Mathf.Ceil(list.Count / 4f) * (ch + 8f));
            shopScroll = GUI.BeginScrollView(view, shopScroll, content);
            for (int i = 0; i < list.Count; i++)
            {
                ShopEntry e = list[i];
                float ex = i % 4 * (cw + 4f), ey = i / 4 * (ch + 8f);
                Rect r = R(ex, ey, cw, ch);
                int have;
                build.TryGetValue(e, out have);
                bool over = Hover(r);
                if (over) hovered = e;
                Box(r, over ? CardHover : Card);
                if (have > 0) Box(R(ex, ey, 4f, ch), Good);
                Icon(R(ex + 12f, ey + 12f, 58f, 58f), e.Icon);
                Label(R(ex + 78f, ey + 8f, cw - 84f, 62f), e.Label + (e.Amount > 1 ? " x" + e.Amount : ""), 16, Text, TextAnchor.MiddleLeft, false, true);
                Label(R(ex + 12f, ey + 74f, 100f, 32f), e.Cost.ToString(), 21, e.Cost <= budget - spent || have > 0 ? Accent : Bad, TextAnchor.MiddleLeft, true);
                if (have > 0) Label(R(ex + 90f, ey + 74f, cw - 102f, 32f), have + " / " + e.Max, 17, Good, TextAnchor.MiddleRight, true);
                if (locked || !over || Event.current.type != EventType.MouseDown) continue;
                if (Event.current.button == 1) Take(build, e);
                else if (!Shop.TryAdd(build, e, budget))
                {
                    if (have >= e.Max && e.Max == 1) Take(build, e);
                    else Say(have >= e.Max ? "You already have the most you can take." : "Not enough points.");
                }
                Event.current.Use();
            }
            GUI.EndScrollView();

            Label(R(x + 32f, y + h - 116f, 860f, 34f), hovered != null ? hovered.Label + ": " + hovered.Describe() : Time.unscaledTime < messageUntil ? message : "Left click takes an item, right click gives it back.", 18, hovered != null ? Text : Time.unscaledTime < messageUntil ? Bad : Dim);
            for (int i = 0; i < 3; i++)
            {
                if (Button(R(x + 32f + i * 200f, y + h - 74f, 104f, 40f), "Use " + (i + 1), !locked && Plugin.SavedBuilds[i].Value.Length > 0, false, 17)) LocalFighter.Instance.Build = Shop.Load(Plugin.SavedBuilds[i].Value, budget);
                if (Button(R(x + 140f + i * 200f, y + h - 74f, 76f, 40f), "Save", build.Count > 0, false, 17)) { Plugin.SavedBuilds[i].Value = Shop.Save(build); Say("Saved as build " + (i + 1) + "."); }
            }
            if (Button(R(x + 640f, y + h - 74f, 120f, 40f), "Random", !locked, false, 17)) LocalFighter.Instance.Build = Shop.RandomBuild(budget, UnityEngine.Random.Range(0, 1 << 30));
            if (Button(R(x + 768f, y + h - 74f, 120f, 40f), "Clear", !locked && build.Count > 0, false, 17)) build.Clear();

            // chosen
            float rx = x + w - 392f;
            Label(R(rx, y + 80f, 360f, 46f), (budget - spent) + " points left", 24, spent == budget ? Good : Text, TextAnchor.MiddleLeft, true);
            Box(R(rx, y + 128f, 360f, 8f), Card);
            Box(R(rx, y + 128f, 360f * Mathf.Clamp01((float)spent / budget), 8f), Accent);
            List<KeyValuePair<ShopEntry, int>> chosen = build.OrderBy(b => b.Key.Tab).ToList();
            buildScroll = GUI.BeginScrollView(R(rx, y + 150f, 360f, h - 260f), buildScroll, R(0f, 0f, 336f, chosen.Count * 46f));
            for (int i = 0; i < chosen.Count; i++)
            {
                Rect r = R(0f, i * 46f, 336f, 42f);
                Box(r, Hover(r) ? CardHover : Card);
                Icon(R(6f, i * 46f + 4f, 34f, 34f), chosen[i].Key.Icon);
                Label(R(50f, i * 46f, 220f, 42f), Short(chosen[i].Key.Label, 22) + (chosen[i].Value * chosen[i].Key.Amount > 1 ? " x" + chosen[i].Value * chosen[i].Key.Amount : ""), 17, Text);
                Label(R(230f, i * 46f, 96f, 42f), (chosen[i].Key.Cost * chosen[i].Value).ToString(), 18, Accent, TextAnchor.MiddleRight, true);
                if (!locked && Hover(r) && Event.current.type == EventType.MouseDown) { Take(build, chosen[i].Key); Event.current.Use(); }
            }
            GUI.EndScrollView();
            if (chosen.Count == 0) Label(R(rx, y + 160f, 350f, 70f), "Nothing chosen yet. Without a weapon you fight with a rock.", 18, Dim, TextAnchor.UpperLeft, false, true);
        }

        private static void Take(Dictionary<ShopEntry, int> build, ShopEntry e)
        {
            int have;
            if (!build.TryGetValue(e, out have)) return;
            if (have <= 1) build.Remove(e);
            else build[e] = have - 1;
        }

        private void OwnItems(float x, float y, float w, float h, bool locked)
        {
            LocalFighter me = LocalFighter.Instance;
            List<InventoryItem> items = me.Belongings;
            int max = Match.Instance.Settings.OwnPicks;
            Label(R(x + 32f, y + 72f, 900f, 40f), "Chosen: " + me.OwnChoice.Count + " / " + max, 21, me.OwnChoice.Count == max ? Good : Dim, TextAnchor.MiddleLeft, true);
            if (items.Count == 0) Label(R(x + 32f, y + 150f, 900f, 60f), "You carry nothing to fight with. You will get a rock.", 21, Dim);
            const float cw = 200f, ch = 112f;
            for (int i = 0; i < items.Count && i < 30; i++)
            {
                float ex = x + 32f + i % 6 * (cw + 6f), ey = y + 124f + i / 6 * (ch + 8f);
                Rect r = R(ex, ey, cw, ch);
                bool on = me.OwnChoice.Contains(i);
                Box(r, Hover(r) ? CardHover : Card);
                if (on) Box(R(ex, ey, 5f, ch), Good);
                Icon(R(ex + 14f, ey + 16f, 60f, 60f), items[i].sprite);
                Label(R(ex + 82f, ey + 8f, cw - 88f, 70f), items[i].name + (items[i].amount > 1 ? " x" + items[i].amount : ""), 16, Text, TextAnchor.MiddleLeft, false, true);
                Label(R(ex + 14f, ey + 78f, cw - 20f, 28f), items[i].armor > 0 && LocalFighter.IsArmor(items[i]) ? "armor " + items[i].armor : items[i].tag == InventoryItem.ItemTag.Food ? "heals " + items[i].heal : "damage " + items[i].attackDamage, 15, Dim);
                if (locked || !Hover(r) || Event.current.type != EventType.MouseDown) continue;
                if (on) me.OwnChoice.Remove(i);
                else if (me.OwnChoice.Count < max) me.OwnChoice.Add(i);
                else Say("You can take " + max + " items.");
                Event.current.Use();
            }
            if (Time.unscaledTime < messageUntil) Label(R(x + 32f, y + h - 92f, 800f, 60f), message, 20, Bad);
        }

        // ================================================================ during the match

        private void Hud()
        {
            Match m = Match.Instance;
            ModeInfo info = m.Settings.Info;
            float mid = W * 0.5f;
            if (!m.Mine)
            {
                // somebody else's match: a short list at the side, the own display stays readable
                Label(R(W - 310f, 126f, 290f, 30f), info.Name + (info.Teams ? "   " + m.TeamScore[0] + " : " + m.TeamScore[1] : ""), 17, Accent, TextAnchor.MiddleLeft, true, false, true);
                Standings(m, info);
                return;
            }

            // clock and score
            Box(R(mid - 190f, 14f, 380f, 74f), new Color(Back.r, Back.g, Back.b, 0.8f));
            int left = Mathf.CeilToInt(m.TimeLeft);
            string clock = m.Phase == Phase.Fight ? left / 60 + ":" + (left % 60).ToString("00") : m.Phase == Phase.Loadout ? "Get ready" : info.Name;
            if (info.Teams)
            {
                Box(R(mid - 190f, 14f, 84f, 74f), Match.Red * 0.85f);
                Box(R(mid + 106f, 14f, 84f, 74f), Match.Blue * 0.85f);
                Label(R(mid - 190f, 14f, 84f, 74f), m.TeamScore[0].ToString(), 38, Color.white, TextAnchor.MiddleCenter, true);
                Label(R(mid + 106f, 14f, 84f, 74f), m.TeamScore[1].ToString(), 38, Color.white, TextAnchor.MiddleCenter, true);
            }
            Label(R(mid - 106f, 14f, 212f, 48f), clock, 28, m.Phase == Phase.Fight && left <= 15 ? Bad : Text, TextAnchor.MiddleCenter, true);
            string sub = info.Elimination ? "Round " + Mathf.Max(1, m.Round) + ", first to " + m.Settings.Target : "First to " + m.Settings.Target + " " + info.Unit;
            Label(R(mid - 106f, 56f, 212f, 26f), sub, 15, Dim, TextAnchor.MiddleCenter);

            Standings(m, info);

            for (int i = kills.Count - 1; i >= 0; i--) if (Time.unscaledTime > kills[i].Until) kills.RemoveAt(i);
            float ky = 160f + Mathf.Min(8, m.Players.Count()) * 35f + 14f;
            foreach (Kill e in kills)
            {
                Box(R(W - 420f, ky, 400f, 34f), new Color(Back.r, Back.g, Back.b, 0.7f));
                bool fell = e.Killer.Length == 0;
                if (!fell) Label(R(W - 412f, ky, 160f, 34f), Short(e.Killer, 16), 17, e.KillerColor, TextAnchor.MiddleRight);
                Label(R(W - 246f, ky, 52f, 34f), fell ? "out" : "beat", 15, Dim, TextAnchor.MiddleCenter);
                Label(R(W - 188f, ky, 160f, 34f), Short(e.Victim, 16), 17, e.VictimColor);
                ky += 38f;
            }

            if (m.Phase == Phase.Loadout && !open)
                Label(R(0f, H * 0.3f, W, 60f), Shopping ? Plugin.KeyMenu.Value + ": choose your equipment (" + left + " s)" : info.Text, 26, Text, TextAnchor.MiddleCenter, true, false, true);
            if (m.Phase == Phase.Countdown)
            {
                int n = Mathf.CeilToInt(m.TimeLeft);
                Label(R(0f, H * 0.28f, W, 160f), n > 3 ? "Ready?" : n.ToString(), n > 3 ? 64 : 130, Accent, TextAnchor.MiddleCenter, true, false, true);
            }
            if (m.Phase == Phase.RoundEnd) RoundResult(m, info);
            if (m.Phase == Phase.MatchEnd) MatchResult(m, info);
            if (m.Fighting && m.Mine && m.Settings.Mode == Mode.PushOff && m.Me.Alive)
            {
                Label(R(0f, H - 250f, W, 80f), m.Me.Percent + "%", 58, Color.Lerp(Color.white, Bad, m.Me.Percent / 120f), TextAnchor.MiddleCenter, true, false, true);
            }
            if (m.Fighting && m.Mine && m.Me.Alive && m.Settings.Mode == Mode.Infection)
                Label(R(0f, 100f, W, 40f), m.Me.Team == 0 ? "You are infected. Catch the others!" : "Survive! " + m.Players.Count(f => f.Team == 1) + " left", 26, Match.TeamColor(m.Me.Team), TextAnchor.MiddleCenter, true, false, true);
            if (m.Fighting && m.Settings.Mode == Mode.FlagRush) FlagDisplay(m, mid);
            if (m.Fighting && m.Settings.Mode == Mode.BombTag) BombDisplay(m);
            if (m.Settings.Mode == Mode.KingOfTheHill && m.Fighting) Marker(Arena.HillCenter + Vector3.up * 3f, "HILL", m.HillOwner >= 0 ? Match.TeamColor(m.HillOwner) : Match.Neutral);
            if (m.Fighting && m.Mine && m.Me.Alive && m.Me.Buff > 1 && m.Me.BuffUntil > Time.time)
            {
                float share = Mathf.Clamp01((m.Me.BuffUntil - Time.time) / 9f);
                Label(R(mid - 130f, H - 178f, 260f, 28f), Arena.OrbName(m.Me.Buff), 21, Arena.OrbColor(m.Me.Buff), TextAnchor.MiddleCenter, true, false, true);
                Box(R(mid - 130f, H - 146f, 260f, 9f), new Color(0f, 0f, 0f, 0.5f));
                Box(R(mid - 130f, H - 146f, 260f * share, 9f), Arena.OrbColor(m.Me.Buff));
            }
            if (m.Fighting && m.Mine && !m.Me.Alive)
                Label(R(0f, H * 0.7f, W, 50f), info.Elimination ? "Watching. Left and right click change the view." : "Back in a moment...", 22, Text, TextAnchor.MiddleCenter, false, false, true);
        }

        /// <summary>A label at a place in the world; at the edge of the screen when it is out of sight.</summary>
        private void Marker(Vector3 world, string text, Color c)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 p = cam.WorldToScreenPoint(world);
            float x = p.x / k, y = H - p.y / k;
            if (p.z < 0f) { x = W - x; y = H - 160f; }
            x = Mathf.Clamp(x, 90f, W - 90f);
            y = Mathf.Clamp(y, 150f, H - 160f);
            Label(R(x - 90f, y - 30f, 180f, 28f), text, 17, c, TextAnchor.MiddleCenter, true, false, true);
            Box(R(x - 5f, y, 10f, 10f), c);
        }

        private void FlagDisplay(Match m, float mid)
        {
            for (int t = 0; t < 2; t++)
            {
                int h = m.FlagHolder[t];
                string s = h >= 0 ? "with " + Short(Game.NameOf(h), 14) : m.FlagAtHome[t] ? "at home" : "dropped";
                float x = t == 0 ? mid - 262f : mid + 6f;
                Box(R(x, 94f, 256f, 32f), new Color(Back.r, Back.g, Back.b, 0.7f));
                Box(R(x, 94f, 5f, 32f), Match.TeamColor(t));
                Label(R(x + 14f, 94f, 236f, 32f), Match.TeamName(t) + " flag " + s, 16, m.FlagAtHome[t] ? Dim : Text);
                if (h != Game.MyId) Marker(m.FlagHolder[t] >= 0 ? Game.Position(h) + Vector3.up * 2.6f : m.FlagPos[t] + Vector3.up * 4.6f, Match.TeamName(t) + " flag", Match.TeamColor(t));
            }
            if (m.Mine && m.FlagHolder[1 - m.Me.Team] == Game.MyId)
                Label(R(0f, 134f, W, 40f), m.FlagAtHome[m.Me.Team] ? "You have the flag. Bring it to your own!" : "Your own flag is gone. Get it back before you can score.", 25, m.FlagAtHome[m.Me.Team] ? Accent : Bad, TextAnchor.MiddleCenter, true, false, true);
        }

        private void BombDisplay(Match m)
        {
            Fighter c = m.Find(m.Carrier);
            if (c == null || !c.Alive) return;
            float left = Mathf.Max(0f, m.FuseLeft);
            bool me = c.Id == Game.MyId;
            Label(R(0f, 96f, W, 44f), me ? "YOU HAVE THE BOMB! Hit somebody!" : Game.NameOf(c.Id) + " has the bomb. Run!", me ? 32 : 24, me ? Bad : Text, TextAnchor.MiddleCenter, true, false, true);
            Label(R(0f, 138f, W, 60f), left.ToString("0.0"), 44, left < 4f ? Bad : Accent, TextAnchor.MiddleCenter, true, false, true);
            if (!me) Marker(Game.Position(c.Id) + Vector3.up * 3.4f, "BOMB", Bad);
        }

        private void Standings(Match m, ModeInfo info)
        {
            List<Fighter> list = m.Players.OrderByDescending(f => f.Score).ThenByDescending(f => f.Kills).Take(8).ToList();
            float y = 160f, sx = W - 310f;
            foreach (Fighter f in list)
            {
                bool gone = m.Fighting && !f.Alive;
                Color c = ColorOf(f);
                if (gone) c = new Color(c.r, c.g, c.b, 0.4f);
                Box(R(sx, y, 290f, 32f), new Color(Back.r, Back.g, Back.b, 0.62f));
                if (m.Sides) Box(R(sx, y, 4f, 32f), Match.TeamColor(f.Team));
                Label(R(sx + 14f, y, 190f, 32f), Short(Game.NameOf(f.Id), 18), 17, c, TextAnchor.MiddleLeft, f.Id == Game.MyId);
                string v = m.Settings.Mode == Mode.PushOff ? f.Percent + "%   " + f.Score : m.Settings.Mode == Mode.WeaponLadder ? Mathf.Min(f.Level + 1, Shop.Ladder.Length) + " / " + Shop.Ladder.Length : m.Settings.Mode == Mode.TeamFight ? f.Kills.ToString() : f.Score.ToString();
                Label(R(sx + 180f, y, 100f, 32f), v, 17, gone ? Dim : Text, TextAnchor.MiddleRight, true);
                y += 35f;
            }
        }

        private void RoundResult(Match m, ModeInfo info)
        {
            Color c = m.Winner < 0 ? Text : m.Sides ? Match.TeamColor(m.Winner) : m.IWon ? Good : Text;
            string t = m.Winner < 0 ? "Draw" : m.Settings.Mode == Mode.Football ? m.WinnerText() + " scores" : m.WinnerText() + " wins the round";
            if (m.Settings.Mode != Mode.Football) Label(R(0f, H * 0.24f, W, 80f), t, 50, c, TextAnchor.MiddleCenter, true, false, true);
            string next = info.Elimination && info.PicksLoadout ? "Back to the equipment in " : info.Elimination || m.Settings.Mode == Mode.Infection ? "Next round in " : "Kick-off in ";
            Label(R(0f, H * 0.24f + (m.Settings.Mode == Mode.Football ? 165f : 78f), W, 40f), next + Mathf.CeilToInt(m.TimeLeft), 24, Text, TextAnchor.MiddleCenter, false, false, true);
            string best = Honours(m);
            if (best.Length > 0) Label(R(0f, H * 0.24f + (m.Settings.Mode == Mode.Football ? 205f : 118f), W, 34f), best, 20, Dim, TextAnchor.MiddleCenter, false, false, true);
        }

        /// <summary>Who stood out so far.</summary>
        private static string Honours(Match m)
        {
            Fighter hard = m.Players.OrderByDescending(f => f.Dealt).FirstOrDefault(), run = m.Players.OrderByDescending(f => f.BestStreak).FirstOrDefault();
            string s = hard != null && hard.Dealt > 0 ? "Most damage: " + Game.NameOf(hard.Id) + " (" + hard.Dealt + ")" : "";
            if (run != null && run.BestStreak > 1) s += (s.Length > 0 ? "     " : "") + "Best streak: " + Game.NameOf(run.Id) + " (" + run.BestStreak + ")";
            return s;
        }

        private void MatchResult(Match m, ModeInfo info)
        {
            List<Fighter> list = m.Players.OrderByDescending(f => info.Teams && f.Team == m.Winner).ThenByDescending(f => f.Score).ThenByDescending(f => f.Kills).ToList();
            float w = 760f, h = 246f + list.Count * 44f, x = (W - w) * 0.5f, y = Mathf.Max(100f, (H - h) * 0.4f);
            Box(R(x, y, w, h), Back);
            Box(R(x, y, w, 5f), m.IWon ? Good : Accent);
            Label(R(x, y + 18f, w, 64f), m.Winner < 0 ? "Nobody wins" : m.IWon ? "Victory!" : m.WinnerText() + " wins", 44, m.IWon ? Good : Text, TextAnchor.MiddleCenter, true);
            Label(R(x, y + 80f, w, 30f), info.Name + (info.Teams ? "   " + m.TeamScore[0] + " : " + m.TeamScore[1] : ""), 20, Dim, TextAnchor.MiddleCenter);
            bool damage = list.Any(f => f.Dealt > 0);
            if (damage) Label(R(x + 270f, y + 118f, 110f, 26f), "Damage", 16, Dim, TextAnchor.MiddleRight);
            Label(R(x + 380f, y + 118f, 110f, 26f), "Score", 16, Dim, TextAnchor.MiddleRight);
            Label(R(x + 490f, y + 118f, 110f, 26f), "Beat", 16, Dim, TextAnchor.MiddleRight);
            Label(R(x + 600f, y + 118f, 110f, 26f), "Out", 16, Dim, TextAnchor.MiddleRight);
            float ry = y + 148f;
            foreach (Fighter f in list)
            {
                Box(R(x + 30f, ry, w - 60f, 40f), Card);
                if (damage) Label(R(x + 270f, ry, 110f, 40f), f.Dealt.ToString(), 20, Text, TextAnchor.MiddleRight);
                Label(R(x + 48f, ry, 230f, 40f), Short(Game.NameOf(f.Id), 20), 20, ColorOf(f), TextAnchor.MiddleLeft, f.Id == Game.MyId);
                Label(R(x + 380f, ry, 110f, 40f), f.Score.ToString(), 20, Text, TextAnchor.MiddleRight, true);
                Label(R(x + 490f, ry, 110f, 40f), f.Kills.ToString(), 20, Text, TextAnchor.MiddleRight);
                Label(R(x + 600f, ry, 110f, 40f), f.Deaths.ToString(), 20, Text, TextAnchor.MiddleRight);
                ry += 44f;
            }
            Label(R(x, y + h - 84f, w, 34f), Honours(m), 18, Accent, TextAnchor.MiddleCenter);
            Label(R(x, y + h - 48f, w, 34f), "Back to your world in " + Mathf.CeilToInt(m.TimeLeft), 18, Dim, TextAnchor.MiddleCenter);
        }

        private void DrawBanner()
        {
            float left = bannerUntil - Time.unscaledTime;
            if (left <= 0f || banner.Length == 0 || Match.Instance.Phase == Phase.MatchEnd) return;
            Color c = bannerColor;
            c.a = Mathf.Clamp01(left * 2.5f);
            Label(R(0f, H * (bannerBig ? 0.3f : 0.14f), W, 90f), banner, bannerBig ? 72 : 30, c, TextAnchor.MiddleCenter, true, false, true);
        }
    }
}
