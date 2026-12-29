using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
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

namespace BaculoDeViaje
{
    public class Destino
    {
        public string Id;
        public string Nombre;
        public int X, Y, Z;
    }

    public enum Accion { Vincular = 1, Renombrar = 2, Olvidar = 3, Viajar = 4 }

    [ProtoContract]
    public class AccionPacket
    {
        [ProtoMember(1)] public int Tipo;
        [ProtoMember(2)] public string Id;
        [ProtoMember(3)] public string Nombre;
        [ProtoMember(4)] public int X;
        [ProtoMember(5)] public int Y;
        [ProtoMember(6)] public int Z;
    }

    public class BaculoSystem : ModSystem
    {
        public const string Dominio = "baculoviaje";
        const string ClaveGuardado = "baculoviaje-piedras";
        const int MsAntesDeViajar = 2000;
        const double AlcanceVincular = 8;

        ICoreServerAPI sapi;
        ICoreClientAPI capi;
        Harmony harmony;
        DialogoDestinos menu;
        DialogoNombre pregunta;

        /// <summary>Piedras activas del mundo: identificador -> posición. Solo en el servidor.</summary>
        public Dictionary<string, int[]> Piedras = new Dictionary<string, int[]>();
        bool listaFiable;
        readonly Dictionary<string, long> viajando = new Dictionary<string, long>();

        public override void Start(ICoreAPI api)
        {
            api.RegisterItemClass("ItemBaculoViaje", typeof(ItemBaculo));
            api.RegisterBlockClass("BlockPiedraViaje", typeof(BlockPiedraViaje));
            api.RegisterBlockEntityClass("PiedraViaje", typeof(BlockEntityPiedraViaje));
            api.Network.RegisterChannel(Dominio).RegisterMessageType<AccionPacket>();

            // En un jugador, cliente y servidor comparten proceso: se aplica una sola vez.
            if (!Harmony.HasAnyPatches(Dominio))
            {
                harmony = new Harmony(Dominio);
                RecargaConEngrane.Aplicar(harmony);
            }
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(Dominio);
        }

        // ---------- Cliente ----------

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            api.Event.RegisterGameTickListener(_ =>
            {
                if (Ritual.EsperaSoltar && !api.Input.InWorldMouseButton.Right) Ritual.EsperaSoltar = false;
            }, 20);
        }

        public void AbrirMenu()
        {
            if (menu != null && menu.IsOpened()) return;
            menu = new DialogoDestinos(capi, this);
            menu.TryOpen();
        }

        public void PedirNombre(string titulo, string inicial, System.Action<string> alAceptar)
        {
            if (pregunta != null && pregunta.IsOpened()) return;
            pregunta = new DialogoNombre(capi, titulo, inicial, alAceptar);
            pregunta.TryOpen();
        }

        public void Enviar(Accion tipo, string id, string nombre = null, BlockPos pos = null)
        {
            capi.Network.GetChannel(Dominio).SendPacket(new AccionPacket
            {
                Tipo = (int)tipo, Id = id, Nombre = nombre, X = pos?.X ?? 0, Y = pos?.Y ?? 0, Z = pos?.Z ?? 0
            });
        }

        /// <summary>Clic derecho con el báculo sobre una piedra activa.</summary>
        public void EmpezarVinculo(ItemStack baculo, BlockEntityPiedraViaje piedra)
        {
            List<Destino> destinos = ItemBaculo.Destinos(baculo);
            Destino ya = destinos.FirstOrDefault(d => d.Id == piedra.Id);
            BlockPos pos = piedra.Pos.Copy();
            if (ya != null)
            {
                PedirNombre(Lang.Get("baculoviaje:titulo-renombrar"), ya.Nombre, n => Enviar(Accion.Renombrar, ya.Id, n));
            }
            else if (destinos.Count >= ItemBaculo.MaxDestinos)
            {
                capi.TriggerIngameError(this, "baculolleno", Lang.Get("baculoviaje:error-lleno", ItemBaculo.MaxDestinos));
            }
            else
            {
                PedirNombre(Lang.Get("baculoviaje:titulo-vincular"), Lang.Get("baculoviaje:nombre-inicial", destinos.Count + 1),
                    n => Enviar(Accion.Vincular, piedra.Id, n, pos));
            }
        }

        // ---------- Servidor ----------

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Network.GetChannel(Dominio).SetMessageHandler<AccionPacket>(AlRecibir);
            api.Event.SaveGameLoaded += Cargar;
            api.Event.GameWorldSave += Guardar;
            api.Event.RegisterGameTickListener(LimpiarEnMano, 250);
            api.Event.PlayerDisconnect += p => viajando.Remove(p.PlayerUID);
        }

        void Cargar()
        {
            try
            {
                byte[] datos = sapi.WorldManager.SaveGame.GetData(ClaveGuardado);
                if (datos != null) Piedras = JsonUtil.FromBytes<Dictionary<string, int[]>>(datos) ?? Piedras;
                listaFiable = true;
            }
            catch (Exception e)
            {
                // Cada piedra se vuelve a anotar sola al cargarse su zona. Con la lista incompleta
                // no se borra ningún punto de los báculos ni se guarda encima.
                Mod.Logger.Error("No se pudo leer la lista de piedras: {0}", e.Message);
            }
        }

        void Guardar()
        {
            if (listaFiable) sapi.WorldManager.SaveGame.StoreData(ClaveGuardado, JsonUtil.ToBytes(Piedras));
        }

        /// <summary>Una piedra dejó de existir: se quita de los báculos que lleven los jugadores conectados.</summary>
        public void PiedraQuitada(string id)
        {
            Piedras.Remove(id);
            foreach (IServerPlayer jugador in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>())
            {
                LimpiarManos(jugador);
                foreach (string nombre in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
                {
                    IInventory inventario = jugador.InventoryManager?.GetOwnInventory(nombre);
                    if (inventario == null) continue;
                    foreach (ItemSlot ranura in inventario) LimpiarBaculo(jugador, ranura);
                }
            }
        }

        /// <summary>Los báculos que estaban guardados en un cofre se ponen al día al tomarlos en la mano.</summary>
        void LimpiarEnMano(float dt)
        {
            foreach (IServerPlayer jugador in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>()) LimpiarManos(jugador);
        }

        void LimpiarManos(IServerPlayer jugador)
        {
            if (jugador.Entity == null) return;
            LimpiarBaculo(jugador, jugador.InventoryManager?.ActiveHotbarSlot);
            LimpiarBaculo(jugador, jugador.InventoryManager?.OffhandHotbarSlot);
        }

        void LimpiarBaculo(IServerPlayer jugador, ItemSlot ranura)
        {
            if (!listaFiable || !(ranura?.Itemstack?.Collectible is ItemBaculo)) return;
            List<Destino> destinos = ItemBaculo.Destinos(ranura.Itemstack);
            List<Destino> perdidos = destinos.Where(d => d.Id == null || !Piedras.ContainsKey(d.Id)).ToList();
            if (perdidos.Count == 0) return;

            ItemBaculo.PonerDestinos(ranura.Itemstack, destinos.Except(perdidos).ToList());
            ranura.MarkDirty();
            foreach (Destino d in perdidos) Aviso(jugador, "punto-quitado", d.Nombre);
        }

        void Fallo(IServerPlayer jugador, string clave, params object[] args)
        {
            jugador.SendIngameError(clave, Lang.GetL(jugador.LanguageCode ?? "en", "baculoviaje:" + clave, args));
        }

        void Aviso(IServerPlayer jugador, string clave, params object[] args)
        {
            jugador.SendMessage(GlobalConstants.GeneralChatGroup, Lang.GetL(jugador.LanguageCode ?? "en", "baculoviaje:" + clave, args), EnumChatType.Notification);
        }

        static ItemSlot RanuraBaculo(IPlayer jugador)
        {
            ItemSlot ranura = jugador?.InventoryManager?.ActiveHotbarSlot;
            return ranura?.Itemstack?.Collectible is ItemBaculo ? ranura : null;
        }

        /// <summary>Nada de lo que manda el cliente se da por bueno: se comprueba todo aquí.</summary>
        public void AlRecibir(IServerPlayer jugador, AccionPacket p)
        {
            ItemSlot ranura = RanuraBaculo(jugador);
            if (ranura == null || jugador.Entity == null || !jugador.Entity.Alive) return;

            List<Destino> destinos = ItemBaculo.Destinos(ranura.Itemstack);
            Destino destino = destinos.FirstOrDefault(d => d.Id == p.Id);

            switch ((Accion)p.Tipo)
            {
                case Accion.Vincular:
                    var pos = new BlockPos(p.X, p.Y, p.Z, 0);
                    if (jugador.Entity.Pos.Dimension != 0 || jugador.Entity.Pos.SquareDistanceTo(p.X + 0.5, p.Y + 0.5, p.Z + 0.5) > AlcanceVincular * AlcanceVincular) return;
                    if (!(sapi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityPiedraViaje piedra)) return;
                    if (destinos.Any(d => d.Id == piedra.Id)) return;
                    if (destinos.Count >= ItemBaculo.MaxDestinos) { Fallo(jugador, "error-lleno", ItemBaculo.MaxDestinos); return; }

                    destino = new Destino { Id = piedra.Id, Nombre = LimpiarNombre(p.Nombre, destinos.Count + 1, jugador), X = pos.X, Y = pos.Y, Z = pos.Z };
                    destinos.Add(destino);
                    ItemBaculo.PonerDestinos(ranura.Itemstack, destinos);
                    ranura.MarkDirty();
                    sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/latch"), pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5, null, true, 16, 1f);
                    Efectos.Particulas(sapi.World, new Vec3d(pos.X + 0.5, pos.Y + 1.2, pos.Z + 0.5), 0.4, 40);
                    Aviso(jugador, "vinculado", destino.Nombre, destinos.Count, ItemBaculo.MaxDestinos);
                    break;

                case Accion.Renombrar:
                    if (destino == null) return;
                    destino.Nombre = LimpiarNombre(p.Nombre, destinos.IndexOf(destino) + 1, jugador);
                    ItemBaculo.PonerDestinos(ranura.Itemstack, destinos);
                    ranura.MarkDirty();
                    break;

                case Accion.Olvidar:
                    if (destino == null) return;
                    destinos.Remove(destino);
                    ItemBaculo.PonerDestinos(ranura.Itemstack, destinos);
                    ranura.MarkDirty();
                    break;

                case Accion.Viajar:
                    if (destino != null) EmpezarViaje(jugador, ranura.Itemstack, destino);
                    break;
            }
        }

        static string LimpiarNombre(string nombre, int numero, IServerPlayer jugador)
        {
            // Los signos < y > son formato para el juego.
            string limpio = new string((nombre ?? "").Where(c => !char.IsControl(c) && c != '<' && c != '>').ToArray()).Trim();
            if (limpio.Length > ItemBaculo.MaxLetras) limpio = limpio.Substring(0, ItemBaculo.MaxLetras).Trim();
            return limpio.Length > 0 ? limpio : Lang.GetL(jugador.LanguageCode ?? "en", "baculoviaje:nombre-inicial", numero);
        }

        bool PuedeViajar(IServerPlayer jugador, ItemStack baculo, Destino destino)
        {
            if (ItemBaculo.Cargas(baculo) <= 0) { Fallo(jugador, "error-sincarga"); return false; }
            if (jugador.Entity.Pos.Dimension != 0) { Fallo(jugador, "error-dimension"); return false; }
            if (!Piedras.ContainsKey(destino.Id)) { Fallo(jugador, "error-sinpiedra", destino.Nombre); return false; }
            return true;
        }

        void EmpezarViaje(IServerPlayer jugador, ItemStack baculo, Destino destino)
        {
            string uid = jugador.PlayerUID;
            if (viajando.TryGetValue(uid, out long hasta) && sapi.World.ElapsedMilliseconds < hasta) return;
            if (!PuedeViajar(jugador, baculo, destino)) return;

            // El plazo evita que alguien quede bloqueado si la zona de destino no llega a cargar.
            viajando[uid] = sapi.World.ElapsedMilliseconds + 20000;
            Entity cuerpo = jugador.Entity;
            sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/translocate-active"), cuerpo, null, false, 24, 0.7f);

            long efecto = sapi.Event.RegisterGameTickListener(_ => Efectos.Particulas(sapi.World, cuerpo.Pos.XYZ.Add(0, 0.9, 0), 0.7, 12), 100);
            sapi.Event.RegisterCallback(_ =>
            {
                sapi.Event.UnregisterGameTickListener(efecto);
                CompletarViaje(jugador, destino.Id);
            }, MsAntesDeViajar);
        }

        void CompletarViaje(IServerPlayer jugador, string id)
        {
            string uid = jugador.PlayerUID;
            if (!viajando.ContainsKey(uid)) return;

            ItemSlot ranura = RanuraBaculo(jugador);
            Destino destino = ranura == null ? null : ItemBaculo.Destinos(ranura.Itemstack).FirstOrDefault(d => d.Id == id);
            if (destino == null || jugador.Entity == null || !jugador.Entity.Alive || !PuedeViajar(jugador, ranura.Itemstack, destino))
            {
                viajando.Remove(uid);
                return;
            }

            int[] p = Piedras[id];
            const int cs = GlobalConstants.ChunkSize;
            var opciones = new ChunkLoadOptions
            {
                OnLoaded = () =>
                {
                    if (!viajando.Remove(uid)) return;
                    Llegar(jugador, id, new BlockPos(p[0], p[1], p[2], 0));
                }
            };
            sapi.WorldManager.LoadChunkColumnPriority((p[0] - 2) / cs, (p[2] - 2) / cs, (p[0] + 2) / cs, (p[2] + 2) / cs, opciones);
        }

        void Llegar(IServerPlayer jugador, string id, BlockPos pos)
        {
            // Mientras cargaba la zona pudo cambiar de objeto o morir.
            ItemSlot ranura = RanuraBaculo(jugador);
            if (ranura == null || jugador.Entity == null || !jugador.Entity.Alive) return;
            Destino destino = ItemBaculo.Destinos(ranura.Itemstack).FirstOrDefault(d => d.Id == id);
            int cargas = ItemBaculo.Cargas(ranura.Itemstack);
            if (destino == null || cargas <= 0) return;

            if (!(sapi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityPiedraViaje piedra) || piedra.Id != id)
            {
                Fallo(jugador, "error-sinpiedra", destino.Nombre);
                PiedraQuitada(id);
                return;
            }

            Vec3d sitio = BuscarSitio(sapi.World.BlockAccessor, pos);
            if (sitio == null) { Fallo(jugador, "error-tapada", destino.Nombre); return; }

            bool creativo = jugador.WorldData.CurrentGameMode == EnumGameMode.Creative;
            if (!creativo)
            {
                ItemBaculo.PonerCargas(ranura.Itemstack, --cargas);
                ranura.MarkDirty();
            }
            Efectos.Particulas(sapi.World, jugador.Entity.Pos.XYZ.Add(0, 0.9, 0), 0.6, 120);

            jugador.Entity.TeleportToDouble(sitio.X, sitio.Y, sitio.Z, () =>
            {
                sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/translocate-breakdimension"), sitio.X, sitio.Y, sitio.Z, null, false, 24, 0.6f);
                Efectos.Particulas(sapi.World, sitio.AddCopy(0, 0.9, 0), 0.6, 120);
            });
            if (!creativo && cargas <= 3) Aviso(jugador, cargas == 0 ? "aviso-vacio" : "aviso-pocas", cargas);
        }

        /// <summary>Hueco seguro de dos bloques de alto junto a la piedra, o encima de ella.</summary>
        public static Vec3d BuscarSitio(IBlockAccessor mundo, BlockPos piedra)
        {
            for (int radio = 1; radio <= 2; radio++)
            foreach (int dy in new[] { 0, 1, -1 })
            for (int dx = -radio; dx <= radio; dx++)
            for (int dz = -radio; dz <= radio; dz++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != radio) continue;
                Vec3d sitio = Seguro(mundo, piedra.AddCopy(dx, dy, dz));
                if (sitio != null) return sitio;
            }
            return Seguro(mundo, piedra.UpCopy());
        }

        /// <summary>Punto de llegada en ese bloque, o null si no se cabe o hace daño.</summary>
        static Vec3d Seguro(IBlockAccessor mundo, BlockPos pies)
        {
            // Una capa baja (nieve) no estorba: se aparece encima de ella.
            float capa = Altura(mundo, pies);
            if (capa > 0.5f || Altura(mundo, pies.UpCopy()) > 0 || capa > 0.1f && Altura(mundo, pies.UpCopy(2)) > 0) return null;

            BlockPos suelo = pies.DownCopy();
            if (HaceDano(mundo.GetBlock(suelo))) return null;
            // El suelo debe llegar arriba del todo: ni vallas ni huecos.
            float alto = Altura(mundo, suelo);
            return alto > 0.87f && alto < 1.13f ? new Vec3d(pies.X + 0.5, pies.Y + capa + 0.01, pies.Z + 0.5) : null;
        }

        /// <summary>Alto de lo que choca en ese bloque: 0 si está libre, 9 si no se puede estar ahí.</summary>
        static float Altura(IBlockAccessor mundo, BlockPos pos)
        {
            Block bloque = mundo.GetBlock(pos);
            if (HaceDano(bloque) || mundo.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) return 9;
            Cuboidf[] cajas = bloque.GetCollisionBoxes(mundo, pos);
            return cajas == null || cajas.Length == 0 ? 0 : cajas.Max(c => c.Y2);
        }

        static bool HaceDano(Block bloque)
        {
            return bloque.BlockMaterial == EnumBlockMaterial.Lava || bloque.BlockMaterial == EnumBlockMaterial.Fire
                || bloque is BlockDamageOnTouch || bloque is BlockPlantDamageOnTouch;
        }
    }
    /// <summary>Partículas verdes como las del engranaje temporal.</summary>
    public static class Efectos
    {
        public static void Particulas(IWorldAccessor mundo, Vec3d centro, double radio, int cantidad)
        {
            Random azar = mundo.Rand;
            int color = ColorUtil.ReverseColorBytes(ColorUtil.HsvToRgba(110 + azar.Next(15), 180, 100 + azar.Next(50), 150));
            var p = new SimpleParticleProperties(cantidad * 0.7f, cantidad, color,
                centro.AddCopy(-radio, -radio, -radio), centro.AddCopy(radio, radio, radio),
                new Vec3f(-0.15f, -0.05f, -0.15f), new Vec3f(0.15f, 0.35f, 0.15f), 1.2f, 0, 0.2f, 0.5f, EnumParticleModel.Quad);
            p.OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -150);
            p.SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -0.2f);
            mundo.SpawnParticles(p);
        }
    }

    /// <summary>
    /// Mantener pulsado el clic derecho con un engrane, con el mismo sonido, temblor y
    /// duración que cuando el juego fija el punto de reaparición.
    /// </summary>
    public static class Ritual
    {
        public const float Segundos = 3.5f;
        public const float SegundosMinimos = 3.45f;
        const string ClaveSonido = "baculoViajeSonido";

        /// <summary>Tras gastar un engrane hay que soltar el botón: así nunca se gasta otro sin querer.</summary>
        public static bool EsperaSoltar;

        public static bool EsEngrane(ItemSlot ranura)
        {
            AssetLocation codigo = ranura?.Itemstack?.Collectible?.Code;
            return codigo != null && codigo.Domain == "game" && codigo.Path == "gear-temporal";
        }

        public static void Empezar(EntityAgent quien)
        {
            if (!(quien.World is IClientWorldAccessor mundo)) return;
            Parar(quien.World.Api);
            ILoadedSound sonido = mundo.LoadSound(new SoundParams
            {
                Location = new AssetLocation("game:sounds/effect/gears.ogg"), ShouldLoop = true,
                Position = quien.Pos.XYZ.ToVec3f().Add(0, 1, 0), DisposeOnFinish = false, Volume = 1f, Pitch = 0.7f
            });
            if (sonido == null) return;
            quien.World.Api.ObjectCache[ClaveSonido] = sonido;
            sonido.Start();
            // Por si el juego no llega a avisar del final.
            mundo.RegisterCallback(_ => { if (ReferenceEquals(Actual(quien.World.Api), sonido)) Parar(quien.World.Api); }, 4200);
        }

        static ILoadedSound Actual(ICoreAPI api)
        {
            return api.ObjectCache.TryGetValue(ClaveSonido, out object o) ? o as ILoadedSound : null;
        }

        public static bool Paso(float segundos, EntityAgent quien, Vec3d centro)
        {
            if (quien.World is IClientWorldAccessor mundo)
            {
                if (EsperaSoltar) return false;
                if (mundo.Rand.NextDouble() < 0.4) Efectos.Particulas(mundo, centro, 0.25, 2);
                mundo.AddCameraShake(0.035f);
                Actual(quien.World.Api)?.SetPitch(0.7f + segundos / 4);
            }
            return segundos < Segundos;
        }

        /// <summary>Devuelve si se completó.</summary>
        public static bool Terminar(float segundos, EntityAgent quien, Vec3d centro)
        {
            Parar(quien.World.Api);
            if (segundos < SegundosMinimos) return false;
            if (quien.World is IClientWorldAccessor mundo)
            {
                EsperaSoltar = true;
                Efectos.Particulas(mundo, centro, 0.4, 150);
            }
            else
            {
                quien.World.PlaySoundAt(new AssetLocation("game:sounds/effect/portal"), quien, null, false, 32, 1f);
            }
            return true;
        }

        public static void Parar(ICoreAPI api)
        {
            ILoadedSound sonido = Actual(api);
            if (sonido == null) return;
            api.ObjectCache.Remove(ClaveSonido);
            sonido.Stop();
            sonido.Dispose();
        }
    }

    /// <summary>
    /// Báculo en la mano izquierda y engrane en la derecha: el engrane recarga el báculo en
    /// lugar de fijar el punto de reaparición. Sin báculo, el engrane funciona como siempre.
    /// </summary>
    public static class RecargaConEngrane
    {
        public static void Aplicar(Harmony harmony)
        {
            foreach (string nombre in new[] { "Start", "Step", "Stop", "Cancel" })
            {
                harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemTemporalGear), "OnHeldInteract" + nombre),
                    new HarmonyMethod(typeof(RecargaConEngrane), nombre));
            }
        }

        static ItemSlot Baculo(EntityAgent quien)
        {
            ItemSlot ranura = (quien as EntityPlayer)?.LeftHandItemSlot;
            return ranura?.Itemstack?.Collectible is ItemBaculo ? ranura : null;
        }

        static Vec3d Centro(EntityAgent quien)
        {
            return quien.Pos.XYZ.Add(0, quien.LocalEyePos.Y - 0.4, 0).Add(quien.Pos.GetViewVector().ToVec3d().Mul(0.8));
        }

        public static bool Start(EntityAgent byEntity, ref EnumHandHandling handHandling)
        {
            if (Baculo(byEntity) == null) return true;
            handHandling = EnumHandHandling.PreventDefault;
            if (byEntity.World.Side == EnumAppSide.Client && !Ritual.EsperaSoltar) Ritual.Empezar(byEntity);
            return false;
        }

        public static bool Step(float secondsUsed, EntityAgent byEntity, ref bool __result)
        {
            if (Baculo(byEntity) == null) return true;
            __result = Ritual.Paso(secondsUsed, byEntity, Centro(byEntity));
            return false;
        }

        public static bool Stop(float secondsUsed, ItemSlot slot, EntityAgent byEntity)
        {
            ItemSlot baculo = Baculo(byEntity);
            if (baculo == null) return true;
            if (byEntity.World.Side == EnumAppSide.Client && Ritual.EsperaSoltar) { Ritual.Parar(byEntity.World.Api); return false; }
            if (!Ritual.Terminar(secondsUsed, byEntity, Centro(byEntity)) || byEntity.World.Side != EnumAppSide.Server || !Ritual.EsEngrane(slot)) return false;

            IPlayer jugador = (byEntity as EntityPlayer)?.Player;
            if (jugador?.WorldData?.CurrentGameMode != EnumGameMode.Creative)
            {
                slot.TakeOut(1);
                slot.MarkDirty();
            }
            int cargas = ItemBaculo.Cargas(baculo.Itemstack) + ItemBaculo.UsosPorEngrane;
            ItemBaculo.PonerCargas(baculo.Itemstack, cargas);
            baculo.MarkDirty();
            if (jugador is IServerPlayer sp)
            {
                sp.SendMessage(GlobalConstants.GeneralChatGroup, Lang.GetL(sp.LanguageCode ?? "en", "baculoviaje:recargado", ItemBaculo.UsosPorEngrane, cargas), EnumChatType.Notification);
            }
            return false;
        }

        public static bool Cancel(EntityAgent byEntity, ref bool __result)
        {
            if (Baculo(byEntity) == null) return true;
            Ritual.Parar(byEntity.World.Api);
            __result = true;
            return false;
        }
    }

    public class ItemBaculo : Item
    {
        public const int UsosPorEngrane = 20;
        public const int MaxDestinos = 5;
        public const int MaxLetras = 24;

        /// <summary>Un báculo recién hecho no lleva el dato: tiene los usos del engrane con que se fabricó.</summary>
        public static int Cargas(ItemStack baculo) => Math.Max(0, baculo.Attributes.GetInt("cargas", UsosPorEngrane));

        public static void PonerCargas(ItemStack baculo, int cargas) => baculo.Attributes.SetInt("cargas", Math.Max(0, cargas));

        public static List<Destino> Destinos(ItemStack baculo)
        {
            var lista = new List<Destino>();
            ITreeAttribute arbol = baculo?.Attributes?.GetTreeAttribute("destinos");
            for (int i = 0; arbol != null && i < MaxDestinos; i++)
            {
                ITreeAttribute t = arbol.GetTreeAttribute("d" + i);
                if (t == null) break;
                lista.Add(new Destino { Id = t.GetString("id"), Nombre = t.GetString("nombre", ""), X = t.GetInt("x"), Y = t.GetInt("y"), Z = t.GetInt("z") });
            }
            return lista;
        }

        public static void PonerDestinos(ItemStack baculo, List<Destino> lista)
        {
            var arbol = new TreeAttribute();
            for (int i = 0; i < lista.Count && i < MaxDestinos; i++)
            {
                var t = new TreeAttribute();
                t.SetString("id", lista[i].Id);
                t.SetString("nombre", lista[i].Nombre);
                t.SetInt("x", lista[i].X);
                t.SetInt("y", lista[i].Y);
                t.SetInt("z", lista[i].Z);
                arbol["d" + i] = t;
            }
            baculo.Attributes["destinos"] = arbol;
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            if (handling != EnumHandHandling.NotHandled || byEntity.Controls.ShiftKey) return;
            handling = EnumHandHandling.PreventDefault;
            if (firstEvent && api.Side == EnumAppSide.Client && ((ICoreClientAPI)api).World.Player.Entity == byEntity) api.ModLoader.GetModSystem<BaculoSystem>().AbrirMenu();
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            int cargas = Cargas(inSlot.Itemstack);
            List<Destino> destinos = Destinos(inSlot.Itemstack);
            dsc.AppendLine(Lang.Get("baculoviaje:info-cargas", cargas));
            dsc.AppendLine(Lang.Get("baculoviaje:info-puntos", destinos.Count, MaxDestinos));
            foreach (Destino d in destinos) dsc.AppendLine("  • " + d.Nombre);
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
        {
            return new[] { new WorldInteraction { ActionLangCode = "baculoviaje:ayuda-menu", MouseButton = EnumMouseButton.Right } }
                .Append(base.GetHeldInteractionHelp(inSlot));
        }
    }

    public class BlockPiedraViaje : Block
    {
        bool Activa => Variant["estado"] == "activa";
        Block Otra(string estado) => api.World.GetBlock(CodeWithVariant("estado", estado));
        static Vec3d Centro(BlockSelection sel) => new Vec3d(sel.Position.X + 0.5, sel.Position.Y + 1.15, sel.Position.Z + 0.5);

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            ItemSlot ranura = byPlayer?.InventoryManager?.ActiveHotbarSlot;
            var capi = api as ICoreClientAPI;

            if (Ritual.EsEngrane(ranura))
            {
                if (Activa)
                {
                    // Con el báculo en la izquierda, el engrane sigue su camino y lo recarga.
                    if (byPlayer.Entity.LeftHandItemSlot?.Itemstack?.Collectible is ItemBaculo) return false;
                    if (!Ritual.EsperaSoltar) capi?.TriggerIngameError(this, "piedraactiva", Lang.Get("baculoviaje:error-yaactiva"));
                    return true;
                }
                if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.BuildOrBreak)) return true;
                if (capi != null && !Ritual.EsperaSoltar) Ritual.Empezar(byPlayer.Entity);
                return true;
            }

            if (ranura?.Itemstack?.Collectible is ItemBaculo)
            {
                if (capi == null) return true;
                if (!Activa) capi.TriggerIngameError(this, "piedradormida", Lang.Get("baculoviaje:error-dormida"));
                else if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityPiedraViaje piedra && piedra.Id != null)
                    api.ModLoader.GetModSystem<BaculoSystem>().EmpezarVinculo(ranura.Itemstack, piedra);
                return true;
            }
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        bool Activando(IPlayer jugador) => !Activa && Ritual.EsEngrane(jugador?.InventoryManager?.ActiveHotbarSlot);

        public override bool OnBlockInteractStep(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            return Activando(byPlayer) && blockSel != null && Ritual.Paso(secondsUsed, byPlayer.Entity, Centro(blockSel));
        }

        public override void OnBlockInteractStop(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!Activando(byPlayer) || blockSel == null) { if (world.Side == EnumAppSide.Client) Ritual.Parar(api); return; }
            if (world.Side == EnumAppSide.Client && Ritual.EsperaSoltar) { Ritual.Parar(api); return; }
            if (!Ritual.Terminar(secondsUsed, byPlayer.Entity, Centro(blockSel)) || world.Side != EnumAppSide.Server) return;
            if (world.BlockAccessor.GetBlock(blockSel.Position).Id != Id || !world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.BuildOrBreak)) return;

            if (byPlayer.WorldData.CurrentGameMode != EnumGameMode.Creative)
            {
                ItemSlot ranura = byPlayer.InventoryManager.ActiveHotbarSlot;
                ranura.TakeOut(1);
                ranura.MarkDirty();
            }
            world.BlockAccessor.SetBlock(Otra("activa").Id, blockSel.Position);
        }

        public override bool OnBlockInteractCancel(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, EnumItemUseCancelReason cancelReason)
        {
            if (world.Side == EnumAppSide.Client) Ritual.Parar(api);
            return true;
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) => new ItemStack(Otra("inactiva"));

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            var ayuda = new WorldInteraction { MouseButton = EnumMouseButton.Right };
            CollectibleObject objeto = Activa ? world.GetItem(new AssetLocation("baculoviaje:baculo")) : world.GetItem(new AssetLocation("game:gear-temporal"));
            ayuda.ActionLangCode = Activa ? "baculoviaje:ayuda-vincular" : "baculoviaje:ayuda-activar";
            if (objeto != null) ayuda.Itemstacks = new[] { new ItemStack(objeto) };
            return new[] { ayuda }.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }
    }

    public class BlockEntityPiedraViaje : BlockEntity
    {
        public string Id;
        EngraneRenderer engrane;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api is ICoreClientAPI capi)
            {
                engrane = EngraneRenderer.Crear(capi, Pos, Block);
                return;
            }

            // Una copia hecha con herramientas de construcción no puede compartir identidad.
            Dictionary<string, int[]> piedras = api.ModLoader.GetModSystem<BaculoSystem>().Piedras;
            if (Id == null || piedras.TryGetValue(Id, out int[] p) && (p[0] != Pos.X || p[1] != Pos.Y || p[2] != Pos.Z))
            {
                Id = Guid.NewGuid().ToString("N");
                MarkDirty();
            }
            piedras[Id] = new[] { Pos.X, Pos.Y, Pos.Z };
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            Soltar();
            if (Api?.Side == EnumAppSide.Server && Id != null) Api.ModLoader.GetModSystem<BaculoSystem>().PiedraQuitada(Id);
        }

        public override void OnBlockUnloaded()
        {
            base.OnBlockUnloaded();
            Soltar();
        }

        void Soltar()
        {
            engrane?.Dispose();
            engrane = null;
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            if (Id != null) tree.SetString("piedraId", Id);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            base.FromTreeAttributes(tree, worldAccessForResolve);
            Id = tree.GetString("piedraId", Id);
        }
    }

    /// <summary>El engrane que flota y gira sobre una piedra activa.</summary>
    public class EngraneRenderer : IRenderer
    {
        readonly ICoreClientAPI capi;
        readonly BlockPos pos;
        readonly MultiTextureMeshRef malla;
        readonly Matrixf matriz = new Matrixf();
        bool cerrado;

        public double RenderOrder => 0.5;
        public int RenderRange => 48;

        public static EngraneRenderer Crear(ICoreClientAPI capi, BlockPos pos, Block bloque)
        {
            Shape forma = Shape.TryGet(capi, new AssetLocation("baculoviaje:shapes/block/engrane.json"));
            if (forma == null) return null;
            capi.Tesselator.TesselateShape(bloque, forma, out MeshData datos);
            return new EngraneRenderer(capi, pos.Copy(), datos);
        }

        EngraneRenderer(ICoreClientAPI capi, BlockPos pos, MeshData datos)
        {
            this.capi = capi;
            this.pos = pos;
            malla = capi.Render.UploadMultiTextureMesh(datos);
            capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "baculoviaje-engrane");
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (cerrado || malla == null) return;
            IRenderAPI rpi = capi.Render;
            Vec3d camara = capi.World.Player.Entity.CameraPos;
            float t = (capi.InWorldEllapsedMilliseconds % 3600000) / 1000f;

            rpi.GlDisableCullFace();
            rpi.GlToggleBlend(true);
            IStandardShaderProgram prog = rpi.PreparedStandardShader(pos.X, pos.Y, pos.Z);
            prog.ViewMatrix = rpi.CameraMatrixOriginf;
            prog.ProjectionMatrix = rpi.CurrentProjectionMatrix;
            prog.ModelMatrix = matriz.Identity()
                .Translate(pos.X - camara.X + 0.5, pos.Y - camara.Y + 1.28 + Math.Sin(t * 1.5) * 0.035, pos.Z - camara.Z + 0.5)
                .RotateY(t * 0.9f)
                .Scale(1.3f, 1.3f, 1.3f)
                .Values;
            rpi.RenderMultiTextureMesh(malla, "tex");
            prog.Stop();
            rpi.GlEnableCullFace();
        }

        public void Dispose()
        {
            if (cerrado) return;
            cerrado = true;
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
            malla?.Dispose();
        }
    }

    /// <summary>Ventana con los puntos del báculo.</summary>
    public class DialogoDestinos : GuiDialogGeneric
    {
        readonly BaculoSystem sistema;
        string firma;
        string porOlvidar;
        long revisar;

        public DialogoDestinos(ICoreClientAPI capi, BaculoSystem sistema) : base(Lang.Get("baculoviaje:titulo-menu"), capi)
        {
            this.sistema = sistema;
        }

        ItemStack Baculo
        {
            get
            {
                ItemStack pila = capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack;
                return pila?.Collectible is ItemBaculo ? pila : null;
            }
        }

        static string Firmar(ItemStack baculo)
        {
            return ItemBaculo.Cargas(baculo) + "|" + string.Join("|", ItemBaculo.Destinos(baculo).Select(d => d.Id + d.Nombre));
        }

        public override void OnGuiOpened()
        {
            Componer();
            base.OnGuiOpened();
            revisar = capi.Event.RegisterGameTickListener(_ =>
            {
                ItemStack baculo = Baculo;
                if (baculo == null) TryClose();
                else if (Firmar(baculo) != firma) Componer();
            }, 100);
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            capi.Event.UnregisterGameTickListener(revisar);
        }

        void Componer()
        {
            ItemStack baculo = Baculo;
            if (baculo == null) return;
            firma = Firmar(baculo);
            List<Destino> destinos = ItemBaculo.Destinos(baculo);
            int cargas = ItemBaculo.Cargas(baculo);

            const double ancho = 560, alto = 38;
            double y = 34;
            CairoFont texto = CairoFont.WhiteSmallText();
            ElementBounds fondo = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            fondo.BothSizing = ElementSizing.FitToChildren;
            var hijos = new List<ElementBounds>();
            System.Func<double, double, double, double, ElementBounds> caja = (x, cy, w, h) => { var b = ElementBounds.Fixed(x, cy, w, h); hijos.Add(b); return b; };

            GuiComposer c = capi.Gui.CreateCompo("baculoviaje-menu", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(fondo)
                .AddDialogTitleBar(DialogTitle, () => TryClose())
                .BeginChildElements(fondo)
                .AddStaticText(Lang.Get(cargas > 0 ? "baculoviaje:menu-cargas" : "baculoviaje:menu-vacio", cargas), texto, caja(0, y, ancho, 25));
            y += 34;

            if (destinos.Count == 0)
            {
                c.AddStaticText(Lang.Get("baculoviaje:menu-sinpuntos"), texto, caja(0, y, ancho, 60));
                y += 60;
            }
            Vec3d yo = capi.World.Player.Entity.Pos.XYZ;
            foreach (Destino d in destinos)
            {
                double dx = d.X + 0.5 - yo.X, dz = d.Z + 0.5 - yo.Z;
                bool seguro = porOlvidar == d.Id;
                c.AddSmallButton(d.Nombre, () => { sistema.Enviar(Accion.Viajar, d.Id); TryClose(); return true; }, caja(0, y, 250, 28), EnumButtonStyle.Normal, "viajar-" + d.Id);
                c.AddStaticText(Lang.Get("baculoviaje:menu-distancia", (int)Math.Sqrt(dx * dx + dz * dz)), texto, caja(262, y + 5, 88, 25));
                c.AddSmallButton(Lang.Get("baculoviaje:boton-renombrar"), () =>
                {
                    sistema.PedirNombre(Lang.Get("baculoviaje:titulo-renombrar"), d.Nombre, n => sistema.Enviar(Accion.Renombrar, d.Id, n));
                    return true;
                }, caja(352, y, 104, 28), EnumButtonStyle.Small);
                c.AddSmallButton(Lang.Get(seguro ? "baculoviaje:boton-seguro" : "baculoviaje:boton-olvidar"), () =>
                {
                    if (porOlvidar == d.Id) { porOlvidar = null; sistema.Enviar(Accion.Olvidar, d.Id); }
                    else { porOlvidar = d.Id; capi.Event.EnqueueMainThreadTask(() => { if (IsOpened()) Componer(); }, "baculoviaje-menu"); }
                    return true;
                }, caja(464, y, 96, 28), EnumButtonStyle.Small);
                y += alto;
            }
            fondo.WithChildren(hijos.ToArray());
            SingleComposer = c.EndChildElements().Compose();
        }
    }

    public class DialogoNombre : GuiDialogGeneric
    {
        readonly string inicial;
        readonly System.Action<string> alAceptar;

        public DialogoNombre(ICoreClientAPI capi, string titulo, string inicial, System.Action<string> alAceptar) : base(titulo, capi)
        {
            this.inicial = inicial;
            this.alAceptar = alAceptar;
        }

        public override double DrawOrder => 0.3;

        public override void OnGuiOpened()
        {
            ElementBounds fondo = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            fondo.BothSizing = ElementSizing.FitToChildren;
            ElementBounds campo = ElementBounds.Fixed(0, 36, 320, 32);
            ElementBounds cancelar = ElementBounds.Fixed(0, 84, 130, 28);
            ElementBounds guardar = ElementBounds.Fixed(190, 84, 130, 28);
            fondo.WithChildren(campo, cancelar, guardar);

            SingleComposer = capi.Gui.CreateCompo("baculoviaje-nombre", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(fondo)
                .AddDialogTitleBar(DialogTitle, () => TryClose())
                .BeginChildElements(fondo)
                .AddTextInput(campo, null, CairoFont.TextInput(), "nombre")
                .AddSmallButton(Lang.Get("Cancel"), TryClose, cancelar)
                .AddSmallButton(Lang.Get("Save"), Aceptar, guardar)
                .EndChildElements()
                .Compose();
            GuiElementTextInput entrada = SingleComposer.GetTextInput("nombre");
            entrada.SetMaxLength(ItemBaculo.MaxLetras);
            entrada.SetValue(inicial);
            base.OnGuiOpened();
            SingleComposer.FocusElement(entrada.TabIndex);
        }

        bool Aceptar()
        {
            string nombre = SingleComposer.GetTextInput("nombre").GetText();
            TryClose();
            alAceptar(nombre);
            return true;
        }

        public override void OnKeyDown(KeyEvent args)
        {
            if (args.KeyCode == (int)GlKeys.Enter || args.KeyCode == (int)GlKeys.KeypadEnter)
            {
                args.Handled = true;
                Aceptar();
                return;
            }
            base.OnKeyDown(args);
        }
    }
}
