using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace BotinTormenta
{
    public class LootEntry
    {
        public string Type = "item";
        public string Code;
        public int Min = 1;
        public int Max = 1;
        public double Chance = 1;

        public LootEntry() { }
        public LootEntry(string code, int min, int max, double chance = 1, string type = "item")
        {
            Code = code; Min = min; Max = max; Chance = chance; Type = type;
        }
    }

    public class LootLevel
    {
        public int MinPoints;
        public List<LootEntry> Loot = new List<LootEntry>();

        public LootLevel() { }
        public LootLevel(int minPoints, params LootEntry[] loot) { MinPoints = minPoints; Loot = loot.ToList(); }
    }

    /// <summary>Editable en ModConfig/botintormenta.json. El último nivel es el límite del botín.</summary>
    public class BotinConfig
    {
        // Puntos por enemigo según la última parte de su código (drifter-corrupt -> corrupt).
        public Dictionary<string, int> PointsByVariant;
        public string[] EnemyPrefixes;
        public List<LootLevel> Levels;
        // Cantidad de objetos según las muertes: 0, 1, 2, 3 o más.
        public double[] DeathMultipliers;
        // Cantidad de objetos según la tormenta: ligera, media, fuerte. Se multiplica por la de las muertes.
        public double[] StormMultipliers;

        public static double[] DefaultStormMultipliers => new[] { 1, 1.25, 1.5 };

        public static BotinConfig CreateDefault()
        {
            return new BotinConfig
            {
                DeathMultipliers = new[] { 1.25, 1, 0.75, 0.5 },
                StormMultipliers = DefaultStormMultipliers,
                EnemyPrefixes = new[] { "drifter-", "shiver-", "bowtorn-" },
                PointsByVariant = new Dictionary<string, int>
                {
                    ["normal"] = 1, ["surface"] = 1, ["deep"] = 2, ["tainted"] = 3, ["corrupt"] = 5, ["nightmare"] = 8,
                    ["stilt"] = 8, ["gearfoot"] = 10, ["double-headed"] = 12, ["deepsplit"] = 12, ["bellhead"] = 12
                },
                Levels = new List<LootLevel>
                {
                    new LootLevel(0,
                        new LootEntry("soil-medium-none", 8, 16, 1, "block"), new LootEntry("clay-blue", 8, 16), new LootEntry("drygrass", 16, 32)),
                    new LootLevel(1,
                        new LootEntry("clay-blue", 12, 20), new LootEntry("flint", 4, 8), new LootEntry("flaxfibers", 6, 12),
                        new LootEntry("resin", 1, 3), new LootEntry("arrow-flint", 6, 12), new LootEntry("candle", 2, 4),
                        new LootEntry("nugget-nativecopper", 5, 10)),
                    new LootLevel(10,
                        new LootEntry("clay-fire", 10, 16), new LootEntry("flaxtwine", 4, 8), new LootEntry("resin", 2, 4),
                        new LootEntry("metalbit-copper", 15, 30), new LootEntry("arrow-copper", 8, 16), new LootEntry("candle", 3, 6),
                        new LootEntry("poultice-reed-horsetail", 2, 4), new LootEntry("gear-rusty", 2, 4)),
                    new LootLevel(25,
                        new LootEntry("ingot-copper", 3, 5), new LootEntry("ingot-tinbronze", 2, 4), new LootEntry("leather-normal-plain", 3, 6),
                        new LootEntry("flaxtwine", 8, 12), new LootEntry("arrow-tinbronze", 10, 18),
                        new LootEntry("poultice-linen-horsetail", 3, 5), new LootEntry("gear-rusty", 4, 7)),
                    new LootLevel(50,
                        new LootEntry("ingot-tinbronze", 4, 6), new LootEntry("ingot-iron", 2, 3), new LootEntry("leather-normal-plain", 5, 8),
                        new LootEntry("arrow-iron", 12, 20), new LootEntry("poultice-linen-honey-sulfur", 3, 6),
                        new LootEntry("gear-rusty", 7, 10), new LootEntry("gear-temporal", 1, 1, 0.35)),
                    new LootLevel(90,
                        new LootEntry("ingot-iron", 4, 6), new LootEntry("ingot-steel", 1, 2, 0.5), new LootEntry("leather-sturdy-plain", 4, 6),
                        new LootEntry("arrow-iron", 20, 30), new LootEntry("poultice-linen-honey-sulfur", 5, 8),
                        new LootEntry("gear-rusty", 10, 15), new LootEntry("gear-temporal", 1, 1))
                }
            };
        }

        public bool IsValid()
        {
            return EnemyPrefixes != null && PointsByVariant != null && Levels != null && Levels.Count > 0 && Levels.All(l => l?.Loot != null)
                && DeathMultipliers != null && DeathMultipliers.Length > 0 && DeathMultipliers.All(m => m > 0)
                && StormMultipliers != null && StormMultipliers.Length > 0 && StormMultipliers.All(m => m > 0);
        }
    }

    /// <summary>Un objeto guardado entre partidas. Los atributos van aparte solo si los tiene.</summary>
    public class SavedStack
    {
        public string Type;
        public string Code;
        public int Amount;
        public byte[] Attributes;
    }

    public class StormState
    {
        public bool Active;
        // Fuerza de la tormenta: 0 ligera, 1 media, 2 fuerte.
        public int Strength;
        public Dictionary<string, int> Points = new Dictionary<string, int>();
        public Dictionary<string, int> Kills = new Dictionary<string, int>();
        public Dictionary<string, int> Deaths = new Dictionary<string, int>();
        // Cofres por entregar: jugador -> nivel, y las muertes y la fuerza de esa tormenta.
        public Dictionary<string, int> Pending = new Dictionary<string, int>();
        public Dictionary<string, int> PendingDeaths = new Dictionary<string, int>();
        public Dictionary<string, int> PendingStrength = new Dictionary<string, int>();
        // Botín de los monstruos que mató cada jugador. Se queda aquí hasta que reciba su cofre.
        public Dictionary<string, List<SavedStack>> Collected = new Dictionary<string, List<SavedStack>>();
    }

    /// <summary>Lo que el servidor cuenta a cada jugador para dibujar su barra.</summary>
    [ProtoContract]
    public class ProgressPacket
    {
        [ProtoMember(1)] public bool Active;
        [ProtoMember(2)] public int Points;
        [ProtoMember(3)] public int Kills;
        [ProtoMember(4)] public int Deaths;
        [ProtoMember(5)] public int LootPercent;
        [ProtoMember(6)] public int[] Thresholds;
        [ProtoMember(7)] public int Strength;
        [ProtoMember(8)] public int StormPercent;
        // Momento del calendario en que termina; 0 si no hay que mostrarlo.
        [ProtoMember(9)] public double EndTotalDays;

        public string Key => $"{Active}/{Points}/{Kills}/{Deaths}/{Strength}/{EndTotalDays:0.0000}";
    }

    public class BotinTormentaSystem : ModSystem
    {
        const string ConfigFile = "botintormenta.json";
        const string SaveKey = "botintormenta";
        const int SearchRadius = 4;

        ICoreServerAPI sapi;
        SystemTemporalStability storms;
        public BotinConfig Config;
        public StormState State = new StormState();
        readonly HashSet<string> warnedNoSpace = new HashSet<string>();
        readonly Dictionary<string, string> lastSent = new Dictionary<string, string>();
        IServerNetworkChannel channel;

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockEntityClass("BotinTormentaCofre", typeof(BlockEntityStormChest));
            api.Network.RegisterChannel("botintormenta").RegisterMessageType<ProgressPacket>();
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            var hud = new HudStormLoot(api);
            api.Network.GetChannel("botintormenta").SetMessageHandler<ProgressPacket>(hud.OnProgress);

            api.ChatCommands.Create("barrabotin")
                .WithDescription(Lang.Get("botintormenta:cmd-bar-desc"))
                .WithArgs(api.ChatCommands.Parsers.Int("x"), api.ChatCommands.Parsers.Int("y"))
                .HandleWith(args =>
                {
                    hud.MoveTo((int)args[0], (int)args[1]);
                    return TextCommandResult.Success(Lang.Get("botintormenta:bar-moved"));
                });
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            storms = api.ModLoader.GetModSystem<SystemTemporalStability>();
            LoadConfig();

            api.Event.SaveGameLoaded += LoadState;
            api.Event.GameWorldSave += SaveState;
            channel = api.Network.GetChannel("botintormenta");
            api.Event.OnEntityDeath += OnEntityDeath;
            api.Event.PlayerDeath += OnPlayerDeath;
            api.Event.PlayerNowPlaying += player => lastSent.Remove(player.PlayerUID);
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, CheckLootCodes);
            api.Event.RegisterGameTickListener(OnTick, 1000);

            CommandArgumentParsers parsers = api.ChatCommands.Parsers;
            api.ChatCommands.Create("botin")
                .WithDescription(Lang.Get("botintormenta:cmd-desc"))
                .RequiresPrivilege(Privilege.chat)
                .RequiresPlayer()
                .HandleWith(CmdStatus)
                .BeginSubCommand("prueba")
                    .WithDescription(Lang.Get("botintormenta:cmd-test-desc"))
                    .RequiresPrivilege(Privilege.controlserver)
                    .WithArgs(parsers.Int("nivel"), parsers.OptionalInt("muertes"), parsers.OptionalInt("fuerza"))
                    .HandleWith(CmdTest)
                .EndSubCommand()
                .BeginSubCommand("barra")
                    .WithDescription(Lang.Get("botintormenta:cmd-preview-desc"))
                    .RequiresPrivilege(Privilege.controlserver)
                    .WithArgs(parsers.Int("puntos"), parsers.OptionalInt("muertes"), parsers.OptionalInt("fuerza"))
                    .HandleWith(CmdPreview)
                .EndSubCommand()
                .BeginSubCommand("tormenta")
                    .WithDescription(Lang.Get("botintormenta:cmd-storm-desc"))
                    .RequiresPrivilege(Privilege.controlserver)
                    .WithArgs(parsers.IntRange("fuerza", 1, 3))
                    .HandleWith(CmdStorm)
                .EndSubCommand();
        }

        void LoadConfig()
        {
            try
            {
                Config = sapi.LoadModConfig<BotinConfig>(ConfigFile);
                if (Config == null)
                {
                    Config = BotinConfig.CreateDefault();
                    sapi.StoreModConfig(Config, ConfigFile);
                }
                else if (Config.StormMultipliers == null)
                {
                    // Archivo de una versión anterior: se le agrega solo la opción que falta.
                    Config.StormMultipliers = BotinConfig.DefaultStormMultipliers;
                    if (!Config.IsValid()) throw new Exception("faltan datos");
                    sapi.StoreModConfig(Config, ConfigFile);
                }
                else if (!Config.IsValid()) throw new Exception("faltan datos");
            }
            catch (Exception e)
            {
                // No se sobrescribe: así el jugador puede corregir su archivo.
                Mod.Logger.Error("No se pudo leer {0}, se usan los valores normales: {1}", ConfigFile, e.Message);
                Config = BotinConfig.CreateDefault();
            }
            Config.Levels = Config.Levels.OrderBy(l => l.MinPoints).ToList();
        }

        void CheckLootCodes()
        {
            foreach (LootEntry entry in Config.Levels.SelectMany(l => l.Loot))
            {
                if (Resolve(entry) == null) Mod.Logger.Warning("Objeto de botin desconocido: {0} {1}", entry.Type, entry.Code);
            }
        }

        void LoadState()
        {
            try
            {
                byte[] data = sapi.WorldManager.SaveGame.GetData(SaveKey);
                if (data != null) State = JsonUtil.FromBytes<StormState>(data) ?? new StormState();
            }
            catch (Exception e)
            {
                Mod.Logger.Error("No se pudo leer el progreso guardado: {0}", e.Message);
                State = new StormState();
            }
        }

        void SaveState()
        {
            sapi.WorldManager.SaveGame.StoreData(SaveKey, JsonUtil.ToBytes(State));
        }

        // ---------- Tormenta ----------

        void OnTick(float dt)
        {
            TemporalStormRunTimeData storm = storms?.StormData;
            bool active = storm != null && storm.nowStormActive;

            if (active && !State.Active)
            {
                State.Active = true;
                State.Points.Clear();
                State.Kills.Clear();
                State.Deaths.Clear();
                lastSent.Clear();
            }

            if (active)
            {
                // El juego guarda aquí la fuerza de la tormenta en curso y no la cambia hasta que termina.
                State.Strength = (int)storm.nextStormStrength;
                // Quien está conectado durante la tormenta participa, aunque no pelee.
                foreach (IServerPlayer player in PlayersInWorld()) 
                {
                    State.Points.TryAdd(player.PlayerUID, 0);
                    SyncBar(player);
                }
            }
            else if (State.Active)
            {
                State.Active = false;
                foreach (KeyValuePair<string, int> entry in State.Points)
                {
                    int level = LevelFor(entry.Value);
                    // Si quedaba un cofre mejor sin entregar, se conserva ese.
                    if (State.Pending.TryGetValue(entry.Key, out int old) && old > level) continue;
                    State.Pending[entry.Key] = level;
                    State.PendingDeaths[entry.Key] = DeathsOf(entry.Key);
                    State.PendingStrength[entry.Key] = State.Strength;
                }
                foreach (IServerPlayer player in PlayersInWorld()) SyncBar(player);
            }

            if (!active && State.Pending.Count > 0) DeliverPending();
        }

        IEnumerable<IServerPlayer> PlayersInWorld()
        {
            return sapi.World.AllOnlinePlayers.OfType<IServerPlayer>()
                .Where(p => p.Entity != null && p.WorldData.CurrentGameMode != EnumGameMode.Spectator);
        }

        void OnPlayerDeath(IServerPlayer player, DamageSource source)
        {
            if (!State.Active) return;
            State.Deaths[player.PlayerUID] = DeathsOf(player.PlayerUID) + 1;
            SyncBar(player);
        }

        int DeathsOf(string uid) => State.Deaths.TryGetValue(uid, out int deaths) ? deaths : 0;

        public double LootMultiplier(int deaths)
        {
            return Config.DeathMultipliers[GameMath.Clamp(deaths, 0, Config.DeathMultipliers.Length - 1)];
        }

        public double StormMultiplier(int strength)
        {
            return Config.StormMultipliers[GameMath.Clamp(strength, 0, Config.StormMultipliers.Length - 1)];
        }

        static int ToPercent(double multiplier) => (int)Math.Round(multiplier * 100, MidpointRounding.AwayFromZero);

        void SyncBar(IServerPlayer player)
        {
            State.Points.TryGetValue(player.PlayerUID, out int points);
            State.Kills.TryGetValue(player.PlayerUID, out int kills);
            ProgressPacket packet = MakePacket(State.Active, points, kills, DeathsOf(player.PlayerUID), State.Strength, State.Active ? storms?.StormData?.stormActiveTotalDays ?? 0 : 0);
            if (lastSent.TryGetValue(player.PlayerUID, out string key) && key == packet.Key) return;
            lastSent[player.PlayerUID] = packet.Key;
            SendProgress(player, packet);
        }

        ProgressPacket MakePacket(bool active, int points, int kills, int deaths, int strength, double end)
        {
            return new ProgressPacket
            {
                Active = active, Points = points, Kills = kills, Deaths = deaths,
                LootPercent = ToPercent(LootMultiplier(deaths) * StormMultiplier(strength)),
                Strength = strength, StormPercent = ToPercent(StormMultiplier(strength)), EndTotalDays = end,
                Thresholds = Config.Levels.Select(l => l.MinPoints).ToArray()
            };
        }

        public void SendProgress(IServerPlayer player, ProgressPacket packet)
        {
            channel.SendPacket(packet, player);
        }

        void OnEntityDeath(Entity entity, DamageSource source)
        {
            if (!State.Active || entity?.Code == null || source == null) return;
            if (!(source.GetCauseEntity() is EntityPlayer killer)) return;

            int points = PointsFor(entity.Code.Path);
            if (points <= 0) return;

            // El juego termina de preparar el cuerpo después de este aviso, así que se espera un instante.
            sapi.Event.RegisterCallback(_ =>
            {
                // Otros mods intervienen al vaciar un cuerpo; si alguno falla, el botín se queda en el cuerpo.
                try { CollectLoot(entity, killer); }
                catch (Exception e) { Mod.Logger.Warning("No se pudo recoger el botín de {0}: {1}", entity.Code, e.Message); }
            }, 50);

            string uid = killer.PlayerUID;
            State.Points.TryGetValue(uid, out int before);
            State.Kills.TryGetValue(uid, out int kills);
            State.Points[uid] = before + points;
            State.Kills[uid] = kills + 1;
            if (killer.Player is IServerPlayer online) SyncBar(online);

            int level = LevelFor(before + points);
            if (level > LevelFor(before)) Tell(killer.Player as IServerPlayer, "botintormenta:level-up", LevelName(killer.Player, level), level, Config.Levels.Count - 1);
        }

        /// <summary>
        /// Vacía el cuerpo como si el jugador lo hubiera abierto con el cuchillo: el sorteo lo hace el juego,
        /// con sus probabilidades y los bonos del jugador. Lo que salga espera al cofre.
        /// </summary>
        void CollectLoot(Entity entity, EntityPlayer killer)
        {
            var body = entity.GetBehavior<EntityBehaviorHarvestable>();
            if (body == null || body.IsHarvested || body.DropsGenerated || killer.Player == null) return;

            body.SetHarvested(killer.Player, 1);
            foreach (ItemSlot slot in body.Inventory)
            {
                if (slot.Empty) continue;
                Store(killer.PlayerUID, slot.Itemstack);
                slot.Itemstack = null;
                slot.MarkDirty();
            }
            // Ya no hay nada que recoger: el cuerpo desaparece igual que al vaciarlo a mano.
            sapi.Event.RegisterCallback(_ => entity.GetBehavior<EntityBehaviorDeadDecay>()?.DecayNow(), 2500);
        }

        void Store(string uid, ItemStack stack)
        {
            if (!State.Collected.TryGetValue(uid, out List<SavedStack> list)) State.Collected[uid] = list = new List<SavedStack>();
            byte[] attributes = stack.Attributes is TreeAttribute tree && tree.Count > 0 ? tree.ToBytes() : null;
            string type = stack.Class == EnumItemClass.Block ? "block" : "item", code = stack.Collectible.Code.ToString();
            SavedStack same = attributes == null ? list.Find(s => s.Type == type && s.Code == code && s.Attributes == null) : null;
            if (same != null) same.Amount += stack.StackSize;
            else list.Add(new SavedStack { Type = type, Code = code, Amount = stack.StackSize, Attributes = attributes });
        }

        List<ItemStack> CollectedStacks(string uid)
        {
            var result = new List<ItemStack>();
            if (!State.Collected.TryGetValue(uid, out List<SavedStack> list)) return result;
            foreach (SavedStack saved in list)
            {
                CollectibleObject obj = Resolve(new LootEntry { Type = saved.Type, Code = saved.Code });
                if (obj == null) continue;
                for (int left = saved.Amount; left > 0; left -= Math.Max(1, obj.MaxStackSize))
                {
                    var stack = new ItemStack(obj, Math.Min(left, Math.Max(1, obj.MaxStackSize)));
                    if (saved.Attributes != null) stack.Attributes = TreeAttribute.CreateFromBytes(saved.Attributes);
                    result.Add(stack);
                }
            }
            return result;
        }

        static string ListOf(string lang, List<ItemStack> stacks)
        {
            return string.Join(", ", stacks.GroupBy(s => Lang.GetMatchingL(lang, s.Collectible.Code.Domain + ":" + s.Class.Name() + "-" + s.Collectible.Code.Path))
                .Select(g => g.Sum(s => s.StackSize) + " " + g.Key));
        }

        public int PointsFor(string path)
        {
            string prefix = Config.EnemyPrefixes.FirstOrDefault(p => path.StartsWith(p, StringComparison.Ordinal));
            if (prefix == null) return 0;
            return Config.PointsByVariant.TryGetValue(path.Substring(prefix.Length), out int points) ? points : 1;
        }

        public int LevelFor(int points)
        {
            return Math.Max(0, Config.Levels.FindLastIndex(l => points >= l.MinPoints));
        }

        // ---------- Entrega ----------

        void DeliverPending()
        {
            foreach (IServerPlayer player in PlayersInWorld().ToList())
            {
                string uid = player.PlayerUID;
                if (!State.Pending.TryGetValue(uid, out int level) || !player.Entity.Alive) continue;

                State.PendingDeaths.TryGetValue(uid, out int deaths);
                State.PendingStrength.TryGetValue(uid, out int strength);
                double multiplier = LootMultiplier(deaths) * StormMultiplier(strength);
                List<ItemStack> collected = CollectedStacks(uid);
                string collectedText = ListOf(player.LanguageCode ?? "en", collected);
                if (!PlaceChest(player, level, multiplier, collected))
                {
                    if (warnedNoSpace.Add(uid)) Tell(player, "botintormenta:no-space");
                    continue;
                }

                State.Pending.Remove(uid);
                State.PendingDeaths.Remove(uid);
                State.PendingStrength.Remove(uid);
                State.Collected.Remove(uid);
                warnedNoSpace.Remove(uid);
                State.Kills.TryGetValue(uid, out int kills);
                Tell(player, kills > 0 ? "botintormenta:reward-fight" : "botintormenta:reward-hide", LevelName(player, level), level, Config.Levels.Count - 1, kills);
                Tell(player, "botintormenta:storm-" + GameMath.Clamp(strength, 0, 2), ToPercent(StormMultiplier(strength)));
                Tell(player, deaths == 0 ? "botintormenta:reward-nodeath" : "botintormenta:reward-deaths", ToPercent(multiplier), deaths);
                if (collected.Count > 0) Tell(player, "botintormenta:reward-collected", collectedText);
            }
        }

        public bool PlaceChest(IServerPlayer player, int level, double multiplier, List<ItemStack> extra = null)
        {
            Block chest = sapi.World.GetBlock(new AssetLocation("botintormenta:cofretormenta"));
            BlockPos pos = chest == null ? null : FindSpot(player);
            if (pos == null) return false;

            IBlockAccessor blocks = sapi.World.BlockAccessor;
            blocks.SetBlock(chest.Id, pos);
            if (!(blocks.GetBlockEntity(pos) is BlockEntityStormChest be))
            {
                blocks.SetBlock(0, pos);
                return false;
            }

            foreach (ItemStack stack in RollLoot(level, multiplier).Concat(extra ?? new List<ItemStack>()))
            {
                if (!AddToChest(be.Inventory, stack)) sapi.World.SpawnItemEntity(stack, pos.ToVec3d().Add(0.5, 1.1, 0.5));
            }
            be.MarkDirty(true);
            sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/translocate-breakdimension"), pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5, null, true, 24, 0.6f);
            return true;
        }

        /// <summary>Junta con lo que ya haya y usa casillas libres. Devuelve falso si algo no cupo; ese resto queda en stack.</summary>
        bool AddToChest(InventoryBase inventory, ItemStack stack)
        {
            foreach (ItemSlot slot in inventory)
            {
                if (slot.Empty || !slot.Itemstack.Equals(sapi.World, stack, GlobalConstants.IgnoredStackAttributes)) continue;
                int moved = Math.Min(stack.StackSize, slot.Itemstack.Collectible.MaxStackSize - slot.StackSize);
                if (moved <= 0) continue;
                slot.Itemstack.StackSize += moved;
                stack.StackSize -= moved;
                slot.MarkDirty();
                if (stack.StackSize == 0) return true;
            }
            foreach (ItemSlot slot in inventory)
            {
                if (!slot.Empty) continue;
                slot.Itemstack = stack;
                slot.MarkDirty();
                return true;
            }
            return false;
        }

        /// <summary>El multiplicador cambia las cantidades; en los objetos únicos solo baja su probabilidad.</summary>
        public List<ItemStack> RollLoot(int level, double multiplier)
        {
            var result = new List<ItemStack>();
            Random rand = sapi.World.Rand;
            foreach (LootEntry entry in Config.Levels[GameMath.Clamp(level, 0, Config.Levels.Count - 1)].Loot)
            {
                CollectibleObject obj = Resolve(entry);
                bool single = entry.Max <= 1;
                double chance = single ? entry.Chance * Math.Min(1, multiplier) : entry.Chance;
                if (obj == null || rand.NextDouble() >= chance) continue;

                int amount = rand.Next(entry.Min, Math.Max(entry.Min, entry.Max) + 1);
                if (!single) amount = Math.Max(1, (int)Math.Round(amount * multiplier, MidpointRounding.AwayFromZero));
                while (amount > 0)
                {
                    int size = Math.Min(amount, Math.Max(1, obj.MaxStackSize));
                    result.Add(new ItemStack(obj, size));
                    amount -= size;
                }
            }
            return result;
        }

        CollectibleObject Resolve(LootEntry entry)
        {
            if (string.IsNullOrEmpty(entry?.Code)) return null;
            var code = new AssetLocation(entry.Code);
            if (entry.Type != "block") return sapi.World.GetItem(code);
            Block block = sapi.World.GetBlock(code);
            return block == null || block.Id == 0 ? null : block;
        }

        /// <summary>
        /// Busca el hueco libre más cercano al que el jugador pueda llegar caminando, para que
        /// el cofre no aparezca detrás de una pared.
        /// </summary>
        BlockPos FindSpot(IServerPlayer player)
        {
            IBlockAccessor blocks = sapi.World.BlockAccessor;
            BlockPos start = player.Entity.Pos.AsBlockPos;
            var seen = new HashSet<BlockPos> { start };
            var queue = new Queue<BlockPos>();
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                BlockPos pos = queue.Dequeue();
                if ((pos.X != start.X || pos.Z != start.Z) && CanHoldChest(blocks, player, pos)) return pos;

                foreach (BlockFacing face in BlockFacing.ALLFACES)
                {
                    BlockPos next = pos.AddCopy(face);
                    if (Math.Abs(next.X - start.X) > SearchRadius || Math.Abs(next.Z - start.Z) > SearchRadius || Math.Abs(next.Y - start.Y) > 2) continue;
                    if (!seen.Add(next)) continue;
                    Cuboidf[] boxes = blocks.GetBlock(next).GetCollisionBoxes(blocks, next);
                    if (boxes == null || boxes.Length == 0) queue.Enqueue(next);
                }
            }
            return null;
        }

        bool CanHoldChest(IBlockAccessor blocks, IPlayer player, BlockPos pos)
        {
            Block here = blocks.GetBlock(pos);
            if (here.Id != 0 && !here.Code.Path.StartsWith("tallgrass", StringComparison.Ordinal)) return false;
            if (blocks.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) return false;
            if (!blocks.GetBlock(pos.DownCopy()).SideSolid[BlockFacing.UP.Index]) return false;
            return sapi.World.Claims.TestAccess(player, pos, EnumBlockAccessFlags.BuildOrBreak) == EnumWorldAccessResponse.Granted;
        }

        // ---------- Mensajes y comando ----------

        string LevelName(IPlayer player, int level)
        {
            string lang = (player as IServerPlayer)?.LanguageCode ?? "en";
            return Lang.GetL(lang, "botintormenta:level-" + Math.Min(level, 5));
        }

        void Tell(IServerPlayer player, string key, params object[] args)
        {
            player?.SendMessage(GlobalConstants.GeneralChatGroup, Lang.GetL(player.LanguageCode ?? "en", key, args), EnumChatType.Notification);
        }

        TextCommandResult CmdStatus(TextCommandCallingArgs args)
        {
            var player = args.Caller.Player as IServerPlayer;
            string lang = player?.LanguageCode ?? "en";
            if (!State.Active) return TextCommandResult.Success(Lang.GetL(lang, "botintormenta:status-none"));

            State.Points.TryGetValue(player.PlayerUID, out int points);
            State.Kills.TryGetValue(player.PlayerUID, out int kills);
            int level = LevelFor(points);
            string text = Lang.GetL(lang, "botintormenta:status", kills, points, LevelName(player, level), level, Config.Levels.Count - 1);
            if (level < Config.Levels.Count - 1) text += " " + Lang.GetL(lang, "botintormenta:status-next", Config.Levels[level + 1].MinPoints - points);
            return TextCommandResult.Success(text);
        }

        /// <summary>Enseña la barra unos segundos sin esperar a una tormenta.</summary>
        TextCommandResult CmdPreview(TextCommandCallingArgs args)
        {
            var player = args.Caller.Player as IServerPlayer;
            int deaths = args.Parsers[1].IsMissing ? 0 : Math.Max(0, (int)args[1]);
            lastSent.Remove(player.PlayerUID);
            SendProgress(player, MakePacket(false, Math.Max(0, (int)args[0]), 0, deaths, StrengthArg(args), sapi.World.Calendar.TotalDays + 0.1));
            return TextCommandResult.Success(Lang.GetL(player.LanguageCode ?? "en", "botintormenta:preview-ok"));
        }

        /// <summary>Inicia ya una tormenta real del juego con la fuerza pedida: 1 ligera, 2 media, 3 fuerte.</summary>
        TextCommandResult CmdStorm(TextCommandCallingArgs args)
        {
            string lang = (args.Caller.Player as IServerPlayer)?.LanguageCode ?? "en";
            TemporalStormRunTimeData storm = storms?.StormData;
            if (storm == null || sapi.World.Config.GetString("temporalStorms") == "off")
                return TextCommandResult.Error(Lang.GetL(lang, "botintormenta:storm-off"));
            if (storm.nowStormActive) return TextCommandResult.Error(Lang.GetL(lang, "botintormenta:storm-running"));

            int strength = GameMath.Clamp((int)args[0], 1, 3) - 1;
            storm.nextStormStrength = (EnumTempStormStrength)strength;
            // De este número depende cuánto dura.
            storm.nextStormStrDouble = strength;
            storm.nextStormTotalDays = sapi.World.Calendar.TotalDays;
            return TextCommandResult.Success(Lang.GetL(lang, "botintormenta:storm-start-" + strength));
        }

        // En los comandos de prueba: 1 ligera, 2 media, 3 fuerte.
        static int StrengthArg(TextCommandCallingArgs args)
        {
            return args.Parsers[2].IsMissing ? 0 : GameMath.Clamp((int)args[2] - 1, 0, 2);
        }

        TextCommandResult CmdTest(TextCommandCallingArgs args)
        {
            var player = args.Caller.Player as IServerPlayer;
            int level = GameMath.Clamp((int)args[0], 0, Config.Levels.Count - 1);
            bool ok = PlaceChest(player, level, LootMultiplier(args.Parsers[1].IsMissing ? 0 : (int)args[1]) * StormMultiplier(StrengthArg(args)));
            return ok
                ? TextCommandResult.Success(Lang.GetL(player.LanguageCode ?? "en", "botintormenta:test-ok", level))
                : TextCommandResult.Error(Lang.GetL(player.LanguageCode ?? "en", "botintormenta:no-space"));
        }
    }

    /// <summary>
    /// Barra de la tormenta: una división por nivel de premio. La primera ya está llena,
    /// porque sobrevivir siempre da el premio básico.
    /// </summary>
    public class HudStormLoot : HudElement
    {
        public class Position { public int X = 12; public int Y = 12; }

        public const int Width = 340, Height = 92;
        const string ConfigFile = "botintormenta-barra.json";
        const long LingerMs = 12000;

        ProgressPacket data;
        Position position;
        long hideAt;
        string timer;

        public HudStormLoot(ICoreClientAPI capi) : base(capi)
        {
            try { position = capi.LoadModConfig<Position>(ConfigFile); } catch (Exception) { }
            position = position ?? new Position();
            capi.Event.RegisterGameTickListener(_ =>
            {
                if (hideAt > 0 && capi.ElapsedMilliseconds > hideAt) { hideAt = 0; TryClose(); }
                if (data == null || !IsOpened() || SingleComposer == null) return;
                string now = TimeLeft();
                if (now == timer) return;
                timer = now;
                SingleComposer.GetCustomDraw("bar").Redraw();
            }, 250);
        }

        public override string ToggleKeyCombinationCode => null;
        public override bool Focusable => false;

        public void OnProgress(ProgressPacket packet)
        {
            data = packet;
            timer = TimeLeft();
            hideAt = packet.Active ? 0 : capi.ElapsedMilliseconds + LingerMs;
            if (SingleComposer == null) Compose();
            else SingleComposer.GetCustomDraw("bar").Redraw();
            if (!IsOpened()) TryOpen();
        }

        string TimeLeft()
        {
            IGameCalendar calendar = capi.World.Calendar;
            return calendar == null ? null : FormatTimeLeft(data.EndTotalDays - calendar.TotalDays, calendar.HoursPerDay, calendar.SpeedOfTime * calendar.CalendarSpeedMul);
        }

        /// <summary>Días del juego que faltan, en minutos y segundos reales. Nulo si no hay nada que contar.</summary>
        public static string FormatTimeLeft(double days, double hoursPerDay, double gameSecondsPerSecond)
        {
            if (days <= 0 || gameSecondsPerSecond <= 0) return null;
            int seconds = (int)Math.Ceiling(days * hoursPerDay * 3600 / gameSecondsPerSecond - 0.001);
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        public void MoveTo(int x, int y)
        {
            position.X = Math.Max(0, x);
            position.Y = Math.Max(0, y);
            capi.StoreModConfig(position, ConfigFile);
            if (data != null) Compose();
        }

        void Compose()
        {
            ElementBounds bar = ElementBounds.Fixed(0, 0, Width, Height);
            ElementBounds dialog = new ElementBounds { Alignment = EnumDialogArea.LeftTop, BothSizing = ElementSizing.Fixed, fixedWidth = Width, fixedHeight = Height }
                .WithFixedAlignmentOffset(position.X, position.Y);
            SingleComposer?.Dispose();
            SingleComposer = capi.Gui.CreateCompo("botintormentabarra", dialog)
                .BeginChildElements(dialog.FlatCopy().WithAlignment(EnumDialogArea.None).WithFixedAlignmentOffset(0, 0))
                .AddDynamicCustomDraw(bar, (ctx, surface, bounds) => { if (data != null) Draw(ctx, data, RuntimeEnv.GUIScale, key => Lang.Get("botintormenta:" + key), (key, args) => Lang.Get("botintormenta:" + key, args), timer); }, "bar")
                .EndChildElements()
                .Compose();
        }

        public static int LevelFor(ProgressPacket p)
        {
            int level = 0;
            for (int i = 1; i < p.Thresholds.Length; i++) if (p.Points >= p.Thresholds[i]) level = i;
            return level;
        }

        /// <summary>Parte llena (0 a 1) de cada división.</summary>
        public static double SegmentFill(ProgressPacket p, int segment)
        {
            if (segment == 0) return 1;
            int from = p.Thresholds[segment - 1], to = p.Thresholds[segment];
            return to <= from ? (p.Points >= to ? 1 : 0) : GameMath.Clamp((p.Points - from) / (double)(to - from), 0, 1);
        }

        public static void Draw(Context ctx, ProgressPacket p, double scale, System.Func<string, string> text, System.Func<string, object[], string> format, string timer = null)
        {
            if (p.Thresholds == null || p.Thresholds.Length == 0) return;
            int count = p.Thresholds.Length, level = LevelFor(p);
            bool max = level == count - 1;

            ctx.Save();
            ctx.Scale(scale, scale);

            ctx.SetSourceRGBA(0.10, 0.08, 0.06, 0.72);
            RoundRect(ctx, 0, 0, Width, Height, 5);
            ctx.Fill();

            Write(ctx, text("level-" + Math.Min(level, 5)), 10, 20, 16, false, max ? 1 : 0.95, max ? 0.80 : 0.92, max ? 0.32 : 0.85);
            string deaths = p.Deaths == 0 ? format("bar-nodeath", new object[] { p.LootPercent }) : format("bar-deaths", new object[] { p.Deaths, p.LootPercent });
            if (p.Deaths == 0) Write(ctx, deaths, Width - 10, 20, 13, true, 0.60, 0.88, 0.55);
            else Write(ctx, deaths, Width - 10, 20, 13, true, 0.95, 0.58, 0.45);

            const double gap = 3, barY = 29, barH = 14;
            double w = (Width - 20 - gap * (count - 1)) / count;
            for (int i = 0; i < count; i++)
            {
                double x = 10 + i * (w + gap), fill = SegmentFill(p, i);
                ctx.SetSourceRGBA(0, 0, 0, 0.55);
                RoundRect(ctx, x, barY, w, barH, 2);
                ctx.Fill();
                if (fill > 0)
                {
                    if (max) ctx.SetSourceRGBA(0.95, 0.72, 0.25, 1);
                    else ctx.SetSourceRGBA(0.27, 0.72, 0.68, 1);
                    RoundRect(ctx, x, barY, Math.Max(3, w * fill), barH, 2);
                    ctx.Fill();
                }
                ctx.SetSourceRGBA(1, 1, 1, 0.30);
                ctx.LineWidth = 1;
                RoundRect(ctx, x + 0.5, barY + 0.5, w - 1, barH - 1, 2);
                ctx.Stroke();
            }

            string next = max ? text("bar-max") : format("bar-next", new object[] { p.Thresholds[level + 1] - p.Points, text("level-" + Math.Min(level + 1, 5)) });
            Write(ctx, next, 10, 61, 13, false, 0.90, 0.88, 0.82);
            Write(ctx, format("bar-kills", new object[] { p.Kills }), Width - 10, 61, 13, true, 0.90, 0.88, 0.82);

            // La fuerza de la tormenta, más cálida cuanto más peligrosa.
            int strength = GameMath.Clamp(p.Strength, 0, 2);
            Write(ctx, format("storm-" + strength, new object[] { p.StormPercent }), 10, 81, 13, false,
                strength == 0 ? 0.62 : 0.97, strength == 0 ? 0.80 : strength == 1 ? 0.76 : 0.50, strength == 0 ? 0.86 : strength == 1 ? 0.38 : 0.36);
            if (timer != null) Write(ctx, format("bar-time", new object[] { timer }), Width - 10, 81, 13, true, 0.90, 0.88, 0.82);
            ctx.Restore();
        }

        static void Write(Context ctx, string text, double x, double y, double size, bool right, double r, double g, double b)
        {
            ctx.SelectFontFace(GuiStyle.StandardFontName, FontSlant.Normal, FontWeight.Normal);
            ctx.SetFontSize(size);
            if (right) x -= ctx.TextExtents(text).XAdvance;
            ctx.SetSourceRGBA(r, g, b, 1);
            ctx.MoveTo(x, y);
            ctx.ShowText(text);
        }

        static void RoundRect(Context ctx, double x, double y, double w, double h, double r)
        {
            r = Math.Min(r, Math.Min(w, h) / 2);
            ctx.NewPath();
            ctx.Arc(x + w - r, y + r, r, -Math.PI / 2, 0);
            ctx.Arc(x + w - r, y + h - r, r, 0, Math.PI / 2);
            ctx.Arc(x + r, y + h - r, r, Math.PI / 2, Math.PI);
            ctx.Arc(x + r, y + r, r, Math.PI, Math.PI * 1.5);
            ctx.ClosePath();
        }
    }

    /// <summary>
    /// Cofre de un solo uso: cuando se cierra por primera vez desaparece y suelta al suelo
    /// todo lo que quede dentro.
    /// </summary>
    public class BlockEntityStormChest : BlockEntityGenericContainer
    {
        const double MaxDistance = 12;
        bool opened;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side != EnumAppSide.Server) return;
            Inventory.OnInventoryOpened += player => { opened = true; MarkDirty(); };
            RegisterGameTickListener(CheckClosed, 250);
        }

        void CheckClosed(float dt)
        {
            if (!opened) return;

            // Sigue abierto mientras alguien cercano lo esté mirando.
            foreach (string uid in Inventory.openedByPlayerGUIds)
            {
                IPlayer player = Api.World.PlayerByUid(uid);
                if (player?.Entity != null && player.Entity.Pos.SquareDistanceTo(Pos.X + 0.5, Pos.Y + 0.5, Pos.Z + 0.5) < MaxDistance * MaxDistance) return;
            }

            opened = false;
            Inventory.DropAll(Pos.ToVec3d().Add(0.5, 0.3, 0.5));
            Api.World.PlaySoundAt(new AssetLocation("game:sounds/effect/translocate-active"), Pos.X + 0.5, Pos.Y + 0.5, Pos.Z + 0.5, null, true, 16, 0.4f);
            Api.World.BlockAccessor.SetBlock(0, Pos);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            opened = tree.GetBool("stormChestOpened");
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetBool("stormChestOpened", opened);
        }
    }
}
