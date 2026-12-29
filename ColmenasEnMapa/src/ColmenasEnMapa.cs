using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ColmenasEnMapa
{
    public class ColmenasConfig
    {
        /// <summary>Distancia en bloques a la que se marca una colmena.</summary>
        public int Radius = 16;
        /// <summary>Quitar el marcador cuando la colmena ya no existe.</summary>
        public bool RemoveWhenGone = true;
        /// <summary>Avisar en el chat al marcar una colmena.</summary>
        public bool ChatMessage = true;
    }

    /// <summary>Marca en el mapa de cada jugador las colmenas silvestres por las que pasa cerca.</summary>
    public class ColmenasEnMapaSystem : ModSystem
    {
        const string ConfigFile = "colmenasenmapa.json";
        const string ModDataKey = "colmenasenmapa";
        const int MinRadius = 4;
        const int MaxRadius = 64;
        const int BeeColor = unchecked((int)0xFFFFC61A);

        ICoreServerAPI sapi;
        ColmenasConfig config;

        public override bool ShouldLoad(EnumAppSide side)
        {
            return side == EnumAppSide.Server;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            LoadConfig();

            api.Event.RegisterGameTickListener(OnTick, 2000);

            api.ChatCommands.Create("colmenas")
                .WithDescription(Lang.Get("colmenasenmapa:cmd-desc"))
                .RequiresPrivilege(Privilege.controlserver)
                .WithArgs(api.ChatCommands.Parsers.OptionalInt("radio", 0))
                .HandleWith(OnCommand);
        }

        void LoadConfig()
        {
            try
            {
                config = sapi.LoadModConfig<ColmenasConfig>(ConfigFile);
            }
            catch (Exception e)
            {
                // No se sobrescribe un archivo con errores: puede contener ajustes del usuario
                Mod.Logger.Warning("No se pudo leer {0}, se usan los valores por defecto: {1}", ConfigFile, e.Message);
                config = new ColmenasConfig();
                return;
            }

            config = config ?? new ColmenasConfig();
            config.Radius = GameMath.Clamp(config.Radius, MinRadius, MaxRadius);
            sapi.StoreModConfig(config, ConfigFile);
        }

        TextCommandResult OnCommand(TextCommandCallingArgs args)
        {
            if (!args.Parsers[0].IsMissing)
            {
                int radius = (int)args[0];
                if (radius < MinRadius || radius > MaxRadius)
                {
                    return TextCommandResult.Error(Lang.GetL(args.LanguageCode, "colmenasenmapa:bad-radius", MinRadius, MaxRadius));
                }
                config.Radius = radius;
                sapi.StoreModConfig(config, ConfigFile);
            }
            return TextCommandResult.Success(Lang.GetL(args.LanguageCode, "colmenasenmapa:status", config.Radius));
        }

        void OnTick(float dt)
        {
            if (!sapi.World.Config.GetBool("allowMap", true)) return;

            foreach (var player in sapi.World.AllOnlinePlayers)
            {
                if (player is IServerPlayer sp && sp.ConnectionState == EnumClientState.Playing) UpdatePlayer(sp);
            }
        }

        public void UpdatePlayer(IServerPlayer player)
        {
            if (player.Entity == null) return;

            var layer = sapi.ModLoader.GetModSystem<WorldMapManager>()?.MapLayers.OfType<WaypointMapLayer>().FirstOrDefault();
            if (layer == null) return;

            BlockPos center = player.Entity.Pos.AsBlockPos;

            // Posición de la colmena -> id de su marcador. Se conserva aunque el jugador borre
            // el marcador a mano, para no volver a ponérselo.
            var marked = player.GetModData<Dictionary<string, string>>(ModDataKey, null) ?? new Dictionary<string, string>();
            bool changed = config.RemoveWhenGone && RemoveGone(player, layer, marked, center);

            foreach (BlockPos hive in FindHives(center))
            {
                string key = Key(hive);
                if (marked.ContainsKey(key)) continue;

                // Si el jugador ya la había marcado con el icono de abeja, se respeta su marcador
                bool alreadyMarked = layer.Waypoints.Any(w => w.OwningPlayerUid == player.PlayerUID && w.Icon == "bee"
                    && w.Position != null && w.Position.DistanceTo(hive.ToVec3d().Add(0.5, 0.5, 0.5)) < 3);

                marked[key] = alreadyMarked ? "" : AddMarker(player, layer, hive, center);
                changed = true;
            }

            if (changed) player.SetModData(ModDataKey, marked);
        }

        List<BlockPos> FindHives(BlockPos center)
        {
            var hives = new List<BlockPos>();
            const int size = GlobalConstants.ChunkSize;
            int r = config.Radius;
            var accessor = sapi.World.BlockAccessor;

            // Solo se miran las entidades de bloque de los chunks cercanos ya cargados
            for (int cx = (center.X - r) / size; cx <= (center.X + r) / size; cx++)
            for (int cy = Math.Max(0, center.InternalY - r) / size; cy <= (center.InternalY + r) / size; cy++)
            for (int cz = (center.Z - r) / size; cz <= (center.Z + r) / size; cz++)
            {
                var entities = accessor.GetChunk(cx, cy, cz)?.BlockEntities;
                if (entities == null) continue;

                foreach (var be in entities.Values)
                {
                    if (be is BlockEntityBeehive && be.Pos.dimension == center.dimension
                        && be.Pos.DistanceTo(center) <= r && IsWildHive(be.Pos))
                    {
                        hives.Add(be.Pos.Copy());
                    }
                }
            }
            return hives;
        }

        // Las colmenas de mimbre del jugador (skep) usan la misma entidad, pero no se marcan
        bool IsWildHive(BlockPos pos)
        {
            return sapi.World.BlockAccessor.GetBlock(pos).Code?.Path.StartsWith("wildbeehive") == true;
        }

        string AddMarker(IServerPlayer player, WaypointMapLayer layer, BlockPos hive, BlockPos center)
        {
            string lang = player.LanguageCode;
            bool inLog = sapi.World.BlockAccessor.GetBlock(hive).Code.Path.StartsWith("wildbeehive-inlog");
            string title = Lang.GetL(lang, inLog ? "colmenasenmapa:title-log" : "colmenasenmapa:title", hive.Y);

            var waypoint = new Waypoint
            {
                Guid = Guid.NewGuid().ToString(),
                OwningPlayerUid = player.PlayerUID,
                Position = hive.ToVec3d().Add(0.5, 0.5, 0.5),
                Title = title,
                Icon = "bee",
                Color = BeeColor
            };
            layer.AddWaypoint(waypoint, player);

            if (config.ChatMessage)
            {
                int dy = hive.Y - center.Y;
                string height = Lang.GetL(lang, dy > 0 ? "colmenasenmapa:above" : dy < 0 ? "colmenasenmapa:below" : "colmenasenmapa:level", Math.Abs(dy));
                player.SendMessage(GlobalConstants.GeneralChatGroup,
                    Lang.GetL(lang, "colmenasenmapa:marked", title, (int)Math.Round(hive.DistanceTo(center)), height),
                    EnumChatType.Notification);
            }
            return waypoint.Guid;
        }

        bool RemoveGone(IServerPlayer player, WaypointMapLayer layer, Dictionary<string, string> marked, BlockPos center)
        {
            bool changed = false, resend = false;
            foreach (var entry in marked.ToArray())
            {
                BlockPos pos = ParseKey(entry.Key);
                if (pos.dimension != center.dimension || pos.DistanceTo(center) > config.Radius) continue;
                if (sapi.World.BlockAccessor.GetChunkAtBlockPos(pos) == null || IsWildHive(pos)) continue;

                marked.Remove(entry.Key);
                changed = true;
                if (entry.Value != "") resend |= layer.Waypoints.RemoveAll(w => w.Guid == entry.Value) > 0;
            }

            // El método del juego que refresca el mapa del jugador es privado
            if (resend) AccessTools.Method(typeof(WaypointMapLayer), "ResendWaypoints")?.Invoke(layer, new object[] { player });
            return changed;
        }

        static string Key(BlockPos pos)
        {
            return pos.X + "," + pos.Y + "," + pos.Z + "," + pos.dimension;
        }

        static BlockPos ParseKey(string key)
        {
            int[] p = key.Split(',').Select(int.Parse).ToArray();
            return new BlockPos(p[0], p[1], p[2], p[3]);
        }
    }
}
