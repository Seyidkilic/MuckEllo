using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MuckArena
{
    /// <summary>
    /// The player on this machine: puts the real inventory aside for the match and brings it back afterwards,
    /// equips the chosen kit, and handles hits, knock-outs and respawns.
    /// </summary>
    public class LocalFighter : MonoBehaviour
    {
        public static LocalFighter Instance;

        public Dictionary<ShopEntry, int> Build = new Dictionary<ShopEntry, int>();
        public readonly List<int> OwnChoice = new List<int>();  // positions in Belongings

        private sealed class Saved
        {
            public InventoryItem[] Cells;
            public InventoryItem Mouse;
            public int[] Armor, Powerups;
            public float Hp, Shield, Stamina, Hunger;
            public int Dracula;
            public Vector3 Position;
        }

        private Saved saved;
        private Vector3 holdAt;
        private bool holding;
        private int ladderLevel = -1, myTeam = -1;
        private Vector3 thrown;
        private float thrownUntil;
        private float zoneTick;
        private Flight flight;
        private int lastGeyser = -1;
        private bool taskBoxHidden;

        private static readonly AccessTools.FieldRef<PowerupInventory, int[]> powerupCounts = AccessTools.FieldRefAccess<PowerupInventory, int[]>("powerups");
        private static readonly AccessTools.FieldRef<PowerupUI, Dictionary<int, GameObject>> powerupIcons = AccessTools.FieldRefAccess<PowerupUI, Dictionary<int, GameObject>>("powerups");
        private static readonly AccessTools.FieldRef<PlayerStatus, bool> deadFlag = AccessTools.FieldRefAccess<PlayerStatus, bool>("dead");

        public bool InArena { get { return saved != null; } }

        private void Awake()
        {
            Instance = this;
        }

        /// <summary>The world is gone (back to the menu): nothing left to restore.</summary>
        public void Forget()
        {
            saved = null;
            holding = false;
            ladderLevel = -1;
            OwnChoice.Clear();
        }

        // ================================================================ belongings

        /// <summary>Fighting items the player owned when the match began (or owns now, while none is running).</summary>
        public List<InventoryItem> Belongings
        {
            get
            {
                IEnumerable<InventoryItem> all = saved != null ? saved.Cells : InventoryUI.Instance.allCells.Where(c => c != null).Select(c => c.currentItem);
                return all.Where(Useful).ToList();
            }
        }

        private static bool Useful(InventoryItem i)
        {
            if (i == null) return false;
            return i.type == InventoryItem.ItemType.Bow || i.tag == InventoryItem.ItemTag.Food || i.tag == InventoryItem.ItemTag.Arrow || IsArmor(i)
                || i.type == InventoryItem.ItemType.Sword || i.type == InventoryItem.ItemType.Axe || i.type == InventoryItem.ItemType.Pickaxe || i.type == InventoryItem.ItemType.Shovel;
        }

        public static bool IsArmor(InventoryItem i)
        {
            return i.tag == InventoryItem.ItemTag.Helmet || i.tag == InventoryItem.ItemTag.Torso || i.tag == InventoryItem.ItemTag.Legs || i.tag == InventoryItem.ItemTag.Feet;
        }

        private void Enter()
        {
            if (saved != null) return;
            InventoryUI ui = InventoryUI.Instance;
            PlayerStatus st = PlayerStatus.Instance;
            if (ui.gameObject.activeInHierarchy) OtherInput.Instance.ToggleInventory(OtherInput.CraftingState.Inventory);
            saved = new Saved
            {
                Cells = ui.allCells.Select(c => c != null ? c.currentItem : null).ToArray(),
                Mouse = ui.currentMouseItem,
                Armor = st.armor.Select(a => a != null ? a.id : -1).ToArray(),
                Powerups = (int[])powerupCounts(PowerupInventory.Instance).Clone(),
                Hp = st.hp, Shield = st.shield, Stamina = st.stamina, Hunger = st.hunger, Dracula = st.draculaStacks,
                Position = PlayerMovement.Instance.transform.position
            };
            OwnChoice.Clear();
            Equip(null);
        }

        private void Leave()
        {
            if (saved == null) return;
            Saved s = saved;
            saved = null;
            holding = false;
            ladderLevel = -1;
            PlayerStatus st = PlayerStatus.Instance;
            InventoryUI ui = InventoryUI.Instance;
            try
            {
                Revive(s.Position + Vector3.up * 0.3f, -1f);
                ClearCells();
                for (int i = 0; i < s.Cells.Length && i < ui.allCells.Length; i++)
                {
                    if (ui.allCells[i] == null) continue;
                    ui.allCells[i].currentItem = s.Cells[i];
                    ui.allCells[i].UpdateCell();
                }
                ui.currentMouseItem = null;
                if (s.Mouse != null)
                {
                    int left = ui.AddItemToInventory(s.Mouse);
                    if (left > 0) ClientSend.DropItem(s.Mouse.id, left);
                }
                Hotbar.Instance.UpdateHotbar();
            }
            finally
            {
                for (int i = 0; i < s.Armor.Length; i++) st.UpdateArmor(i, s.Armor[i]);
                SetPowerups(s.Powerups);
                st.draculaStacks = s.Dracula;
                st.UpdateStats();
                st.hp = Mathf.Max(1f, s.Hp);
                st.shield = s.Shield;
                st.stamina = s.Stamina;
                st.hunger = s.Hunger;
            }
        }

        private static void ClearCells()
        {
            foreach (InventoryCell c in InventoryUI.Instance.allCells)
            {
                if (c == null) continue;
                c.currentItem = null;
                c.UpdateCell();
            }
            InventoryUI.Instance.currentMouseItem = null;
        }

        private static InventoryItem Make(int id, int amount)
        {
            InventoryItem i = ScriptableObject.CreateInstance<InventoryItem>();
            i.Copy(ItemManager.Instance.allItems[id], amount);
            return i;
        }

        /// <summary>Replaces everything the player carries with the kit; null empties the inventory.</summary>
        public static void Equip(Kit kit)
        {
            InventoryUI ui = InventoryUI.Instance;
            PlayerStatus st = PlayerStatus.Instance;
            ClearCells();
            int[] armor = new int[st.armor.Length];
            for (int i = 0; i < armor.Length; i++) armor[i] = -1;
            InventoryCell[] bar = ui.hotkeysTransform.GetComponentsInChildren<InventoryCell>(true);
            int next = 0;
            if (kit != null)
            {
                foreach (KeyValuePair<int, int> entry in kit.Items)
                {
                    InventoryItem item;
                    if (!ItemManager.Instance.allItems.TryGetValue(entry.Key, out item)) continue;
                    InventoryCell cell = null;
                    if (IsArmor(item))
                    {
                        cell = ui.armorCells.FirstOrDefault(c => c.tags.Length > 0 && c.tags[0] == item.tag);
                        if (cell != null) armor[cell.transform.GetSiblingIndex()] = item.id;
                    }
                    else if (item.tag == InventoryItem.ItemTag.Arrow)
                    {
                        if (ui.arrows.currentItem == null) cell = ui.arrows;
                    }
                    else if (next < bar.Length) cell = bar[next++];
                    if (cell == null) cell = ui.cells.FirstOrDefault(c => c.currentItem == null);
                    if (cell == null) continue;
                    cell.currentItem = Make(item.id, entry.Value);
                    cell.UpdateCell();
                }
            }
            for (int i = 0; i < armor.Length; i++) st.UpdateArmor(i, armor[i]);
            int[] counts = new int[powerupCounts(PowerupInventory.Instance).Length];
            if (kit != null) foreach (KeyValuePair<int, int> p in kit.Powerups) if (p.Key < counts.Length) counts[p.Key] = p.Value;
            SetPowerups(counts);
            st.draculaStacks = 0;
            st.UpdateStats();
            Hotbar.Instance.UpdateHotbar();
        }

        private static void SetPowerups(int[] counts)
        {
            powerupCounts(PowerupInventory.Instance) = (int[])counts.Clone();
            Dictionary<int, GameObject> icons = powerupIcons(PowerupUI.Instance);
            foreach (GameObject g in icons.Values) if (g != null) Destroy(g);
            icons.Clear();
            for (int id = 0; id < counts.Length; id++)
                for (int n = 0; n < counts[id]; n++) PowerupUI.Instance.AddPowerup(id);
            Net.Powerups(counts);
        }

        private Kit CurrentKit()
        {
            Match m = Match.Instance;
            switch (m.Settings.Mode)
            {
                case Mode.PushOff: return new Kit().Add(94).Add(90);
                case Mode.Football: return new Kit();
                case Mode.OneArrow: return new Kit().Add(116).Add(90).Add(133, 1);
                case Mode.BombTag: return new Kit().Add(94).Power(7, 2);
                case Mode.Infection: return m.Me != null && m.Me.Team == 0 ? new Kit().Add(143).Power(7, 5).Power(2, 2) : new Kit().Add(94).Power(7, 2);
                case Mode.WeaponLadder: return new Kit().Add(Shop.Ladder[Mathf.Clamp(m.Me != null ? m.Me.Level : 0, 0, Shop.Ladder.Length - 1)]);
            }
            switch (m.Settings.Style)
            {
                case Style.EqualKit: return Shop.EqualKit(m.Settings.Kit);
                case Style.RandomKit: return Shop.FromCounts(Shop.RandomBuild(m.Settings.Budget, m.Round * 977 + Game.MyId * 31 + (int)(Time.realtimeSinceStartup * 10f)));
                case Style.OwnItems:
                {
                    Kit k = new Kit();
                    List<InventoryItem> own = Belongings;
                    foreach (int i in OwnChoice)
                        if (i < own.Count) k.Add(own[i].id, Mathf.Min(own[i].amount, own[i].tag == InventoryItem.ItemTag.Food ? 5 : 40));
                    if (!k.Items.Any(i => ItemManager.Instance.allItems[i.Key].attackDamage > 1 && ItemManager.Instance.allItems[i.Key].tag != InventoryItem.ItemTag.Arrow)) k.Add(90);
                    return k;
                }
            }
            Kit build = Shop.FromCounts(Build);
            if (!Build.Keys.Any(e => e.Tab == ShopTab.Weapons)) build.Add(90);  // nobody fights with bare hands
            return build;
        }

        // ================================================================ phases

        public void OnPhase(Phase from, Phase to)
        {
            Match m = Match.Instance;
            if (to == Phase.Idle)
            {
                Leave();
                return;
            }
            if (to == Phase.Loadout) ShowEverybody();
            if (!m.Mine) return;
            if (from == Phase.Idle) Enter();
            if (saved == null) return;
            if (to == Phase.Loadout)
            {
                Pose p = Arena.Spawn(m.Settings.Info.Teams ? m.Me.Team : 2, m.Fighters.IndexOf(m.Me), m.Fighters.Count);
                Equip(null);
                Revive(p.position, p.rotation.eulerAngles.y);
                Hold(p.position);
            }
            else if (to == Phase.Fight) holding = false;
        }

        /// <summary>Whoever was knocked out stands again as soon as the round is over, on every machine.</summary>
        private static void ShowEverybody()
        {
            foreach (Fighter f in Match.Instance.Players)
            {
                PlayerManager p = Game.Player(f.Id);
                if (p == null || f.Id == Game.MyId) continue;
                p.dead = false;
                p.gameObject.SetActive(true);
                p.SetHpRatio(1f);
            }
        }

        /// <summary>Clients: called with every state update.</summary>
        public void OnState()
        {
        }

        private void Hold(Vector3 at)
        {
            holding = true;
            flight = null;
            holdAt = at;
        }

        public void OnSpawn(int id, Vector3 pos, float yaw)
        {
            Match m = Match.Instance;
            if (id != Game.MyId)
            {
                PlayerManager p = Game.Player(id);
                if (p == null) return;
                p.dead = false;
                p.gameObject.SetActive(true);
                p.transform.position = pos;
                p.SetDesiredPosition(pos);
                p.SetHpRatio(1f);
                return;
            }
            if (saved == null) return;
            Equip(CurrentKit());
            ladderLevel = m.Me != null ? m.Me.Level : 0;
            myTeam = m.Me != null ? m.Me.Team : -1;
            Revive(pos, yaw);
            if (m.Phase != Phase.Fight) Hold(pos);
        }

        private void Revive(Vector3 pos, float yaw)
        {
            PlayerMovement pm = PlayerMovement.Instance;
            PlayerStatus st = PlayerStatus.Instance;
            pm.transform.position = pos;
            pm.gameObject.SetActive(true);
            Rigidbody rb = pm.GetRb();
            rb.isKinematic = false;
            rb.velocity = Vector3.zero;
            st.UpdateStats();
            st.Respawn();
            if (yaw >= 0f) pm.playerCam.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Physics.SyncTransforms();
        }

        // ================================================================ hits and knock-outs

        public void OnHit(int attacker, int victim, int damage, Vector3 push, int effect, Vector3 pos)
        {
            PlayerManager v = Game.Player(victim);
            if (v == null) return;
            if (damage > 0 && attacker >= 0 && Game.Player(attacker) != null && v.hitable != null) v.hitable.Damage(damage, attacker, effect, pos);
            if (attacker >= 0)
            {
                bool hard = push.magnitude > 14f || damage > 30;
                Vfx.Hit(pos, hard);
                Sfx.Play("hit", pos, hard ? 0.9f : 0.6f, UnityEngine.Random.Range(0.9f, 1.12f));
                if (hard) Arena.Cheer(0.4f);
            }
            if (victim != Game.MyId)
            {
                Bots.Instance.Pushed(victim, push);
                return;
            }
            if (saved == null || !Match.Instance.Fighting || PlayerStatus.Instance.IsPlayerDead()) return;
            if (push.sqrMagnitude > 0.1f)
            {
                PlayerMovement pm = PlayerMovement.Instance;
                Rigidbody rb = pm.GetRb();
                rb.isKinematic = false;
                pm.grounded = false;
                flight = null;
                rb.velocity = new Vector3(rb.velocity.x * 0.4f + push.x, Mathf.Max(rb.velocity.y, 0f) * 0.3f + push.y, rb.velocity.z * 0.4f + push.z);
                pm.PushPlayer();
                if (push.magnitude > 8f)
                {
                    // the game brakes a player within one step, so the flight is kept up for a moment
                    thrown = Game.Flat(rb.velocity);
                    thrownUntil = Time.time + 0.4f;
                }
            }
            if (damage > 0) PlayerStatus.Instance.DealDamage(damage, 1, true, attacker);
            else CameraShaker.Instance.DamageShake(0.25f);
        }

        /// <summary>Replaces the game's own death while a match is running: no dropped items, no grave, no game over.</summary>
        public void KnockOut(int killer)
        {
            PlayerStatus st = PlayerStatus.Instance;
            if (st.IsPlayerDead()) return;
            st.hp = 0f;
            st.shield = 0f;
            deadFlag(st) = true;
            GameManager.players[Game.MyId].dead = true;
            holding = false;
            flight = null;
            thrownUntil = 0f;
            PlayerMovement pm = PlayerMovement.Instance;
            Vector3 pos = pm.transform.position;
            if (InventoryUI.Instance.gameObject.activeInHierarchy) OtherInput.Instance.ToggleInventory(OtherInput.CraftingState.Inventory);
            pm.gameObject.SetActive(false);
            try
            {
                PlayerRagdoll doll = Instantiate(st.playerRagdoll, pos, pm.orientation.rotation).GetComponent<PlayerRagdoll>();
                MoveCamera.Instance.PlayerDied(doll.transform.GetChild(0).GetChild(0).GetChild(0));
                MoveCamera.Instance.CancelInvoke("StartSpectating");
                MoveCamera.Instance.Invoke("StartSpectating", 1.8f);
                doll.SetRagdoll(Game.MyId, -doll.transform.forward);
                Destroy(doll.gameObject, 12f);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Ragdoll: " + e.Message);
            }
            Net.Died(killer);
        }

        private static void AddArrow()
        {
            InventoryCell quiver = InventoryUI.Instance.arrows;
            if (quiver.currentItem == null) quiver.currentItem = Make(133, 1);
            else quiver.currentItem.amount++;
            quiver.UpdateCell();
        }

        public void OnKill(int victim, int killer)
        {
            Ui.Instance.AddKill(killer, victim);
            Fighter v = Match.Instance.Find(victim);
            if (Game.Player(victim) != null)
            {
                Vector3 at = Game.Position(victim);
                if (Arena.Fell(at) && Match.Instance.Settings.Map == Map.Volcano && Match.Instance.Settings.Info.PicksMap) Vfx.Explosion(at + Vector3.up * 1.5f, 2.4f);
                else Vfx.KnockOut(at, Match.Instance.Sides && v != null ? Match.TeamColor(v.Team) : Match.Neutral);
                Sfx.Play("ko", at, 0.9f);
                Arena.Cheer(0.8f);
            }
            if (killer == Game.MyId && killer != victim && saved != null && Match.Instance.Settings.Mode == Mode.OneArrow) AddArrow();
            if (victim == Game.MyId || Game.Player(victim) == null) return;
            GameManager.instance.KillPlayer(victim, Game.Position(victim));
        }

        private void Update()
        {
            try
            {
                HideTaskBox(saved != null);
                if (saved == null || !Game.Playing) return;
                Match m = Match.Instance;
                if (!m.Running) return;
                bool alive = !PlayerStatus.Instance.IsPlayerDead();
                if (alive && !holding && m.Phase != Phase.Loadout)
                {
                    Vector3 pos = PlayerMovement.Instance.transform.position;
                    if (Arena.Fell(pos))
                    {
                        if (m.Fighting) KnockOut(-1);
                        else PlayerMovement.Instance.transform.position = Arena.Spawn(2, 0, 1).position;
                    }
                    else if (m.Fighting && Arena.OutsideZone(pos))
                    {
                        zoneTick -= Time.deltaTime;
                        if (zoneTick <= 0f)
                        {
                            zoneTick = 1f;
                            Ui.Banner("Go back to the fight!", Tone.Bad);
                            PlayerStatus.Instance.DealDamage(8, 0, true);
                        }
                    }
                }
                // food and breath must not decide a duel
                if (PlayerStatus.Instance.hunger < 60f) PlayerStatus.Instance.hunger = 60f;
                if (m.Settings.Mode == Mode.WeaponLadder && m.Fighting && alive && m.Me != null && m.Me.Level != ladderLevel)
                {
                    ladderLevel = m.Me.Level;
                    float hp = PlayerStatus.Instance.hp;
                    Equip(CurrentKit());
                    PlayerStatus.Instance.hp = Mathf.Min(PlayerStatus.Instance.maxHp, hp + 35f);
                }
                if (m.Settings.Mode == Mode.Infection && m.Fighting && alive && m.Me != null && m.Me.Team != myTeam)
                {
                    myTeam = m.Me.Team;
                    Equip(CurrentKit());
                }
                if (m.Settings.Mode == Mode.Football && m.Fighting && alive && !Ui.Instance.TakesInput && Cursor.lockState == CursorLockMode.Locked)
                {
                    if (Input.GetMouseButtonDown(0)) Shoot(false);
                    else if (Input.GetMouseButtonDown(1)) Shoot(true);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("LocalFighter: " + e);
            }
        }

        /// <summary>The game's beginner tasks ("find a rock") have no place in an arena.</summary>
        private void HideTaskBox(bool hide)
        {
            if (hide == taskBoxHidden || Tutorial.Instance == null) return;
            taskBoxHidden = hide;
            if (Tutorial.Instance.taskParent != null) Tutorial.Instance.taskParent.gameObject.SetActive(!hide);
            if (hide && Tutorial.Instance.tutorialArrow != null) Tutorial.Instance.tutorialArrow.gameObject.SetActive(false);
        }

        /// <summary>Running speed: orbs, the bomb in the hands, a flag on the back.</summary>
        public float SpeedFactor
        {
            get
            {
                Match m = Match.Instance;
                if (saved == null || !m.Fighting || m.Me == null) return 1f;
                float f = m.Me.Buff == 2 && Time.time < m.Me.BuffUntil ? 1.35f : 1f;
                if (m.Settings.Mode == Mode.BombTag && m.Carrier == Game.MyId) f *= 1.15f;
                if (m.Settings.Mode == Mode.FlagRush && m.FlagHolder[1 - m.Me.Team] == Game.MyId) f *= 0.92f;
                return f;
            }
        }

        private float nextShot;

        private void Shoot(bool lob)
        {
            if (Time.time < nextShot) return;
            nextShot = Time.time + 0.35f;
            ClientSend.AnimationUpdate(OnlinePlayer.SharedAnimation.Attack, true);
            Transform cam = PlayerMovement.Instance.playerCam;
            Vector3 me = PlayerMovement.Instance.transform.position;
            if (Ball.Near(me, 5f))
            {
                Net.Kick(cam.forward, lob);
                return;
            }
            Fighter target = Match.Instance.Players.Where(f => f.Alive && Match.Instance.Enemies(Game.MyId, f.Id) && Vector3.Distance(Game.Position(f.Id), me) < 5f && Vector3.Dot(cam.forward, (Game.Position(f.Id) - me).normalized) > 0.4f)
                .OrderBy(f => Vector3.Distance(Game.Position(f.Id), me)).FirstOrDefault();
            if (target != null) Net.HitRequest(target.Id, 0, -1, 0, Game.Position(target.Id), false);
        }

        private void FixedUpdate()
        {
            if (saved == null || PlayerMovement.Instance == null) return;
            Rigidbody rb = PlayerMovement.Instance.GetRb();
            if (rb == null) return;
            Vector3 body = PlayerMovement.Instance.transform.position;
            if (!holding && Match.Instance.Fighting && !PlayerStatus.Instance.IsPlayerDead())
            {
                if (flight == null && (flight = Arena.PadAt(body)) != null)
                {
                    thrownUntil = 0f;
                    Arena.PadUsed(body);
                }
                if (Arena.GeyserHits(body, ref lastGeyser))
                {
                    flight = null;
                    rb.velocity = new Vector3(rb.velocity.x * 0.5f, 19f, rb.velocity.z * 0.5f);
                    PlayerMovement.Instance.grounded = false;
                    PlayerStatus.Instance.DealDamage(24, 0, true);
                    CameraShaker.Instance.DamageShake(0.6f);
                }
            }
            else flight = null;
            if (flight != null)
            {
                rb.isKinematic = false;
                PlayerMovement.Instance.grounded = false;
                rb.velocity = (flight.At(Time.time + Time.fixedDeltaTime) - body) / Time.fixedDeltaTime;
                if (rb.velocity.magnitude > 90f) flight = null;    // something is in the way
                else if (flight.Over)
                {
                    rb.velocity = Game.Flat(flight.To - flight.From).normalized * 6f;
                    flight = null;
                }
                return;
            }
            if (!holding && Time.time < thrownUntil && !rb.isKinematic)
            {
                Vector3 now = Game.Flat(rb.velocity);
                if (thrownUntil - Time.time < 0.3f && now.magnitude < thrown.magnitude * 0.3f) thrownUntil = 0f;   // a wall stopped the flight
                else rb.velocity = new Vector3(thrown.x, rb.velocity.y, thrown.z);
                PlayerMovement.Instance.grounded = false;
                thrown *= 1f - 0.8f * Time.fixedDeltaTime;
            }
            if (!holding) return;
            if (!rb.isKinematic) rb.velocity = Vector3.zero;
            PlayerMovement.Instance.transform.position = holdAt;
        }
    }
}
