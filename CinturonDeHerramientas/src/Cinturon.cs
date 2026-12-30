using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace CinturonHerramientas
{
    // ===================== Qué cabe en cada espacio =====================
    public static class Reglas
    {
        // 0 cinturón, 1 carcaj, 2-5 herramientas, 6 cuerpo a cuerpo, 7 distancia, 8-9 flechas, 10-12 lanzas de repuesto
        public const int Total = 13, Primero = 2, Ultimo = 7, Cuerpo = 6, Distancia = 7, Flechas = 8, Repuesto = 10;
        public const string Clave = "cinturonherramientas";

        public static bool EsCinturon(ItemStack s) { return s?.Collectible?.Code != null && s.Collectible.Code.Domain == Clave && s.Collectible.Code.Path == "cinturon"; }

        public static bool EsCarcaj(ItemStack s)
        {
            if (s?.Collectible == null) return false;
            IHeldBag bolsa = s.Collectible.GetCollectibleInterface<IHeldBag>();
            if (bolsa == null) return false;
            return bolsa.GetStorageFlags(s) == EnumItemStorageFlags.Arrow;
        }

        public static bool EsFlecha(ItemStack s) { return s?.Collectible != null && (s.Collectible.GetStorageFlags(s) & EnumItemStorageFlags.Arrow) != 0; }

        static EnumTool? Tipo(ItemStack s) { return s.Collectible.Tool; }

        public static bool EsCuerpo(ItemStack s)
        {
            if (s?.Collectible == null || s.Collectible.MaxStackSize != 1) return false;
            switch (Tipo(s))
            {
                case EnumTool.Sword: case EnumTool.Spear: case EnumTool.Pike: case EnumTool.Club: case EnumTool.Mace: case EnumTool.Warhammer:
                case EnumTool.Poleaxe: case EnumTool.Halberd: case EnumTool.Polearm: case EnumTool.Staff: return true;
            }
            string c = s.Collectible.Code.Path;
            return c.StartsWith("club") || c.StartsWith("blade") || c.StartsWith("cleaver");
        }

        public static bool EsDistancia(ItemStack s)
        {
            if (s?.Collectible == null || s.Collectible.MaxStackSize != 1) return false;
            switch (Tipo(s))
            {
                case EnumTool.Bow: case EnumTool.Sling: case EnumTool.Crossbow: case EnumTool.Firearm: case EnumTool.Javelin: case EnumTool.Spear: return true;
            }
            return false;
        }

        public static bool EsLanza(ItemStack s) { return EsDistancia(s) && (Tipo(s) == EnumTool.Spear || Tipo(s) == EnumTool.Javelin); }

        public static bool EsHerramienta(ItemStack s)
        {
            if (s?.Item == null || s.Collectible.MaxStackSize != 1 || EsCinturon(s)) return false;
            if (EsCuerpo(s) || EsDistancia(s) || Tipo(s) == EnumTool.Shield) return false;
            if (Tipo(s) != null) return true;
            JsonObject a = s.ItemAttributes;
            if (s.Collectible.GetCollectibleInterface<IHeldBag>() != null || s.Collectible.HasBehavior<CollectibleBehaviorWearable>() || s.Collectible is ItemShield) return false;
            if (a != null && (a["clothescategory"].Exists || a["attachableToEntity"].Exists)) return false;
            string c = s.Collectible.Code.Path;
            if (c.Contains("shield")) return false;
            // Utensilios sin tipo propio: caña, plomada, cazamariposas, báculo de viaje...
            return s.Collectible.GetMaxDurability(s) > 1 || c.Contains("staff") || c.Contains("baculo") || c.StartsWith("plumbandsquare") || c.StartsWith("solderingiron") || c.StartsWith("inkandquill");
        }

        public static bool Acepta(int i, ItemStack s)
        {
            if (s == null) return false;
            if (i == 0) return EsCinturon(s);
            if (i == 1) return EsCarcaj(s);
            if (i < 6) return EsHerramienta(s);
            if (i == 6) return EsCuerpo(s);
            if (i == 7) return EsDistancia(s);
            return i < Repuesto ? EsFlecha(s) : EsLanza(s);
        }
    }

    public class EspacioCinturon : ItemSlot
    {
        readonly int num;
        public EspacioCinturon(InventarioCinturon inv, int i) : base(inv) { num = i; }
        InventarioCinturon Cinto { get { return (InventarioCinturon)inventory; } }

        public override EnumItemStorageFlags StorageType { get { return (EnumItemStorageFlags)int.MaxValue; } }
        bool Admite(ItemSlot o) { return o?.Itemstack != null && Cinto.Activo(num) && Cinto.Cabe(num, o.Itemstack); }
        public override bool CanHold(ItemSlot o) { return Admite(o) && base.CanHold(o); }
        public override bool CanTakeFrom(ItemSlot o, EnumMergePriority p = EnumMergePriority.AutoMerge) { return Admite(o) && base.CanTakeFrom(o, p); }
        // El cinturón no se quita con cosas colgando, ni el carcaj con flechas dentro.
        public override bool CanTake() { return base.CanTake() && Cinto.SePuedeQuitar(num); }
    }

    /// <summary>
    /// Inventario propio del jugador. No es de los que guarda el juego: así, si un día se quita el mod,
    /// la partida abre igual. El contenido se guarda en los datos de mod del jugador.
    /// </summary>
    public class InventarioCinturon : InventoryBase
    {
        readonly ItemSlot[] espacios;
        readonly string uid;
        /// <summary>Por cada herramienta, en qué lugar de la barra anda mientras está fuera (-1 = guardada).</summary>
        public int[] Fuera = Enumerable.Repeat(-1, Reglas.Total).ToArray();

        public InventarioCinturon(string uid, ICoreAPI api) : base(Reglas.Clave, uid, api)
        {
            this.uid = uid;
            espacios = new ItemSlot[Reglas.Total];
            for (int i = 0; i < espacios.Length; i++) espacios[i] = new EspacioCinturon(this, i);
            baseWeight = -0.5f;
            Refrescar();
        }

        public override int Count { get { return espacios.Length; } }
        public override ItemSlot this[int i] { get { return i < 0 || i >= espacios.Length ? null : espacios[i]; } set { espacios[i] = value; } }

        public bool ConCinturon { get { return !espacios[0].Empty; } }
        public bool ConCarcaj { get { return !espacios[1].Empty; } }
        /// <summary>Lanzas arrojadas desde el cinturón que todavía no se recogen.</summary>
        public int Lanzadas;
        public readonly HashSet<ItemSlot> Ajenas = new HashSet<ItemSlot>();
        /// <summary>Flechas de una versión anterior que ya no caben: se entregan al entrar.</summary>
        public readonly List<ItemStack> Sobrante = new List<ItemStack>();

        public IEnumerable<ItemSlot> Flechas { get { return espacios.Skip(Reglas.Flechas).Take(Reglas.Repuesto - Reglas.Flechas); } }
        public IEnumerable<ItemSlot> Repuestos { get { return espacios.Skip(Reglas.Repuesto); } }
        /// <summary>Si lo que se sacó de ese espacio de arma fue una lanza.</summary>
        public readonly bool[] SalioLanza = new bool[Reglas.Total];

        bool LanzaEn(int i) { return Reglas.EsLanza(espacios[i].Itemstack) || Fuera[i] >= 0 && SalioLanza[i]; }
        /// <summary>En cuál de los dos espacios de arma va la lanza (0 = en ninguno).</summary>
        public int LugarLanza { get { return LanzaEn(Reglas.Distancia) ? Reglas.Distancia : LanzaEn(Reglas.Cuerpo) ? Reglas.Cuerpo : 0; } }
        /// <summary>Los repuestos sirven mientras haya una lanza en cualquiera de los dos espacios de arma.</summary>
        public bool ConLanza { get { return LugarLanza > 0; } }

        /// <summary>Una lanza vale de cerca y de lejos, pero solo ocupa uno de los dos espacios: el otro queda para otra arma.</summary>
        public bool Cabe(int i, ItemStack s)
        {
            if (!Reglas.Acepta(i, s)) return false;
            if (i != Reglas.Cuerpo && i != Reglas.Distancia || !Reglas.EsLanza(s)) return true;
            return !LanzaEn(i == Reglas.Cuerpo ? Reglas.Distancia : Reglas.Cuerpo);
        }

        public bool Activo(int i)
        {
            if (i < 2) return true;
            if (i < Reglas.Flechas) return ConCinturon;
            return i < Reglas.Repuesto ? ConCarcaj : ConCinturon && ConLanza;
        }
        public bool SePuedeQuitar(int i)
        {
            if (i == 0) return espacios.Skip(2).Take(6).Concat(Repuestos).All(e => e.Empty);
            if (i == 1) return Flechas.All(e => e.Empty);
            return true;
        }

        public void Refrescar() { for (int i = 2; i < espacios.Length; i++) espacios[i].DrawUnavailable = !Activo(i); }

        public override void OnItemSlotModified(ItemSlot slot) { Refrescar(); base.OnItemSlotModified(slot); }
        public override bool CanPlayerAccess(IPlayer p, EntityPos pos) { return p.PlayerUID == uid; }
        public override bool HasOpened(IPlayer p) { return p.PlayerUID == uid; }

        /// <summary>Con Mayús+clic solo se acomodan solos el cinturón, el carcaj y las flechas.</summary>
        public override float GetSuitability(ItemSlot origen, ItemSlot destino, bool junta)
        {
            int i = GetSlotId(destino);
            return i < 2 || i >= Reglas.Flechas && i < Reglas.Repuesto ? base.GetSuitability(origen, destino, junta) + 6 : 0.1f;
        }

        public override void FromTreeAttributes(ITreeAttribute t)
        {
            ItemSlot[] leidos = SlotsFromTreeAttributes(t);
            bool vieja = t.GetInt("version", 1) < 2;
            Sobrante.Clear();
            for (int i = 0; i < Math.Max(leidos.Length, espacios.Length); i++)
            {
                ItemStack s = i < leidos.Length ? leidos[i].Itemstack : null;
                // Antes había 10 espacios de flechas (8 al 17).
                bool cabe = i < espacios.Length && !(vieja && i >= Reglas.Repuesto);
                if (i < espacios.Length) espacios[i].Itemstack = cabe ? s : null;
                if (!cabe && s != null) Sobrante.Add(s);
            }
            for (int i = 0; i < Fuera.Length; i++) { Fuera[i] = t.GetInt("fuera" + i, -1); SalioLanza[i] = t.GetBool("lanza" + i); }
            Refrescar();
        }
        public override void ToTreeAttributes(ITreeAttribute t)
        {
            SlotsToTreeAttributes(espacios, t);
            t.SetInt("version", 2);
            for (int i = 0; i < Fuera.Length; i++) if (Fuera[i] >= 0) { t.SetInt("fuera" + i, Fuera[i]); t.SetBool("lanza" + i, SalioLanza[i]); }
        }

        public byte[] Bytes() { var t = new TreeAttribute(); ToTreeAttributes(t); return t.ToBytes(); }
        public void DeBytes(byte[] b) { if (b == null || b.Length == 0) return; var t = new TreeAttribute(); t.FromBytes(b); FromTreeAttributes(t); }
    }

    [ProtoContract] public class MsgContenido { [ProtoMember(1)] public byte[] Datos; }
    [ProtoContract] public class MsgCambiar { [ProtoMember(1)] public int Espacio; [ProtoMember(2)] public int Barra; }
    [ProtoContract] public class MsgRecoger { }

    // ===================== El sistema =====================
    public class CinturonSystem : ModSystem
    {
        ICoreServerAPI sapi;
        ICoreClientAPI capi;
        IServerNetworkChannel canalS;
        IClientNetworkChannel canalC;
        readonly Dictionary<string, InventarioCinturon> porJugador = new Dictionary<string, InventarioCinturon>();
        public InventarioCinturon Mio;
        PanelCinturon panel;
        BarraCinturon barra;
        DibujoCinturon dibujo;

        public override void Start(ICoreAPI api)
        {
            api.Network.RegisterChannel(Reglas.Clave).RegisterMessageType<MsgContenido>().RegisterMessageType<MsgCambiar>().RegisterMessageType<MsgRecoger>();
        }

        const int Siguiente = -5;

        // ---------- Servidor ----------
        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            canalS = api.Network.GetChannel(Reglas.Clave);
            canalS.SetMessageHandler<MsgCambiar>((p, m) => { if (m.Espacio == Siguiente) Pasar(p, m.Barra); else Cambiar(p, m.Espacio, m.Barra); });
            canalS.SetMessageHandler<MsgRecoger>((p, m) => Recoger(p));
            api.Event.PlayerNowPlaying += Entra;
            api.Event.PlayerDisconnect += p => porJugador.Remove(p.PlayerUID);
            api.Event.PlayerDeath += Muere;
            api.Event.RegisterGameTickListener(RevisarMochilas, 1000);
            api.Event.RegisterGameTickListener(dt => { foreach (IPlayer p in sapi.World.AllOnlinePlayers) if (p.Entity != null) RevisarLanzas((IServerPlayer)p); }, 200);
            api.Event.OnEntitySpawn += Lanzo;
        }

        public InventarioCinturon De(IPlayer p) { porJugador.TryGetValue(p.PlayerUID, out InventarioCinturon i); return i; }

        void Entra(IServerPlayer p)
        {
            var inv = new InventarioCinturon(p.PlayerUID, sapi);
            try { inv.DeBytes(p.GetModdata(Reglas.Clave)); }
            catch (Exception e) { Mod.Logger.Error("No se pudo leer el cinturon de {0}: {1}", p.PlayerName, e); }
            porJugador[p.PlayerUID] = inv;
            p.InventoryManager.OpenInventory(inv);
            ItemStack[] sobra = inv.Sobrante.ToArray();
            inv.Sobrante.Clear();
            if (sobra.Length > 0) { p.SetModdata(Reglas.Clave, inv.Bytes()); foreach (ItemStack s in sobra) Entregar(p, s); }
            inv.SlotModified += i => { if (i == 1) VaciarCarcaj(p, inv); Guardar(p, inv); };
            canalS.SendPacket(new MsgContenido { Datos = inv.Bytes() }, p);
            Mostrar(p, inv);
        }

        void Guardar(IServerPlayer p, InventarioCinturon inv)
        {
            p.SetModdata(Reglas.Clave, inv.Bytes());
            Mostrar(p, inv);
        }

        /// <summary>Lo que los demás ven: se manda junto con el personaje.</summary>
        void Mostrar(IServerPlayer p, InventarioCinturon inv)
        {
            if (p.Entity == null) return;
            var t = new TreeAttribute();
            for (int i = 0; i <= Reglas.Ultimo; i++)
                if (Reglas.Acepta(i, inv[i].Itemstack)) t.SetItemstack("e" + i, inv[i].Itemstack.Clone());
            ItemSlot f = inv.Flechas.FirstOrDefault(e => !e.Empty);
            if (f != null)
            {
                ItemStack una = f.Itemstack.Clone(); una.StackSize = 1; t.SetItemstack("flecha", una);
                t.SetInt("flechas", inv.Flechas.Sum(e => e.StackSize));
            }
            int r = 0;
            foreach (ItemSlot e in inv.Repuestos) if (!e.Empty) t.SetItemstack("r" + r++, e.Itemstack.Clone());
            for (int i = Reglas.Primero; i <= Reglas.Ultimo; i++) if (inv.Fuera[i] >= 0) { t.SetInt("fuera" + i, inv.Fuera[i]); t.SetBool("lanza" + i, inv.SalioLanza[i]); }
            t.SetInt("haz", inv.LugarLanza);
            t.SetBool("mochila", LlevaMochila(p));
            p.Entity.WatchedAttributes[Reglas.Clave] = t;
            p.Entity.WatchedAttributes.MarkPathDirty(Reglas.Clave);
        }

        static bool LlevaMochila(IPlayer p)
        {
            IInventory m = p.InventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
            if (m == null) return false;
            for (int i = 0; i < 4 && i < m.Count; i++)
                if (m[i]?.Itemstack != null && !Reglas.EsCarcaj(m[i].Itemstack) && m[i].Itemstack.ItemAttributes?["attachableToEntity"]["categoryCode"].AsString() == "backpack") return true;
            return false;
        }

        void RevisarMochilas(float dt)
        {
            foreach (IPlayer q in sapi.World.AllOnlinePlayers)
            {
                var p = q as IServerPlayer; InventarioCinturon inv;
                if (p?.Entity == null || (inv = De(p)) == null) continue;
                ITreeAttribute t = p.Entity.WatchedAttributes.GetTreeAttribute(Reglas.Clave);
                if (t == null || t.GetBool("mochila") != LlevaMochila(p)) Mostrar(p, inv);
            }
        }

        /// <summary>Si el carcaj traía flechas dentro, pasan a los espacios del panel.</summary>
        void VaciarCarcaj(IServerPlayer p, InventarioCinturon inv)
        {
            ItemStack c = inv[1].Itemstack;
            IHeldBag bolsa = c?.Collectible.GetCollectibleInterface<IHeldBag>();
            if (bolsa == null || bolsa.IsEmpty(c)) return;
            ItemStack[] dentro = bolsa.GetContents(c, sapi.World);
            bolsa.Clear(c);
            foreach (ItemStack s in dentro ?? new ItemStack[0])
            {
                if (s == null || s.StackSize <= 0) continue;
                var d = new DummySlot(s);
                MeterFlechas(d, inv);
                if (!d.Empty) Entregar(p, d.Itemstack);
            }
            inv[1].MarkDirty();
        }

        void MeterFlechas(ItemSlot de, InventarioCinturon inv)
        {
            for (int vuelta = 0; vuelta < 2; vuelta++)
                for (int i = Reglas.Flechas; i < Reglas.Repuesto && !de.Empty; i++)
                    if (inv[i].Empty == (vuelta == 1) && de.TryPutInto(sapi.World, inv[i], de.StackSize) > 0) inv[i].MarkDirty();
        }

        void Recoger(IServerPlayer p)
        {
            InventarioCinturon inv = De(p);
            if (inv == null || !inv.ConCarcaj) return;
            foreach (string n in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
            {
                IInventory de = p.InventoryManager.GetOwnInventory(n);
                if (de == null) continue;
                foreach (ItemSlot e in de.ToArray())
                {
                    if (e == null || e.Empty || e == p.InventoryManager.ActiveHotbarSlot || !Reglas.EsFlecha(e.Itemstack)) continue;
                    int antes = e.StackSize;
                    MeterFlechas(e, inv);
                    if (e.StackSize != antes) e.MarkDirty();
                }
            }
        }

        void Entregar(IServerPlayer p, ItemStack s)
        {
            if (s == null || s.StackSize <= 0) return;
            if (!p.InventoryManager.TryGiveItemstack(s, true) || s.StackSize > 0)
                if (s.StackSize > 0) sapi.World.SpawnItemEntity(s, p.Entity.Pos.XYZ.Add(0, 0.5, 0));
        }

        static void Intercambiar(ItemSlot a, ItemSlot b)
        {
            ItemStack x = a.Itemstack;
            a.Itemstack = b.Itemstack; b.Itemstack = x;
            a.MarkDirty(); b.MarkDirty();
        }

        /// <summary>
        /// Saca o guarda lo del espacio i. Lo que había en la mano espera en ese espacio del cinturón
        /// y vuelve a su lugar al guardar: nunca se pierde nada ni hace falta un hueco libre.
        /// </summary>
        public void Cambiar(IServerPlayer p, int i, int h)
        {
            InventarioCinturon inv = De(p);
            if (inv == null || i < Reglas.Primero || i > Reglas.Ultimo || h < 0 || h > 9 || !p.Entity.Alive) return;
            if (!inv.ConCinturon) { p.SendIngameError("sincinturon", Lang.GetL(p.LanguageCode, Reglas.Clave + ":sincinturon")); return; }
            IInventory bar = p.InventoryManager.GetHotbarInventory();
            if (bar == null || h >= bar.Count) return;
            p.Entity.TryStopHandAction(true, EnumItemUseCancelReason.ChangeSlot);

            int f = inv.Fuera[i];
            if (f >= 0)
            {
                bool regresa = Reglas.Acepta(i, bar[f].Itemstack);
                Devolver(p, inv, bar, i);
                if (regresa && f == h) { Guardar(p, inv); return; }
            }
            // En la mano hay otra herramienta del cinturón: primero vuelve a su sitio.
            for (int j = Reglas.Primero; j <= Reglas.Ultimo; j++) if (j != i && inv.Fuera[j] == h) Devolver(p, inv, bar, j);

            if (Reglas.Acepta(i, inv[i].Itemstack))
            {
                Intercambiar(inv[i], bar[h]);
                inv.Fuera[i] = h;
                inv.SalioLanza[i] = Reglas.EsLanza(bar[h].Itemstack);
            }
            else if (inv[i].Empty && inv.Cabe(i, bar[h].Itemstack)) Intercambiar(inv[i], bar[h]);
            else p.SendIngameError("nada", Lang.GetL(p.LanguageCode, Reglas.Clave + ":nada"));
            Guardar(p, inv);
        }

        void Devolver(IServerPlayer p, InventarioCinturon inv, IInventory bar, int i)
        {
            int f = inv.Fuera[i];
            inv.Fuera[i] = -1;
            if (Reglas.Acepta(i, bar[f].Itemstack)) { Intercambiar(inv[i], bar[f]); return; }
            // La herramienta ya no está (se rompió, se lanzó o la moviste): solo regresa lo que esperaba.
            if (inv[i].Empty || Reglas.Acepta(i, inv[i].Itemstack)) return;
            if (bar[f].Empty) { Intercambiar(inv[i], bar[f]); return; }
            ItemStack s = inv[i].Itemstack;
            inv[i].Itemstack = null; inv[i].MarkDirty();
            Entregar(p, s);
        }

        /// <summary>Tabulador: guarda lo que se trae y saca lo del siguiente espacio que tenga algo.</summary>
        public void Pasar(IServerPlayer p, int h)
        {
            InventarioCinturon inv = De(p);
            if (inv == null || !inv.ConCinturon) return;
            int actual = Reglas.Primero - 1, cuantos = Reglas.Ultimo - Reglas.Primero + 1;
            for (int i = Reglas.Primero; i <= Reglas.Ultimo; i++) if (inv.Fuera[i] == h) actual = i;
            for (int k = 1; k <= cuantos; k++)
            {
                int i = Reglas.Primero + GameMath.Mod(actual - Reglas.Primero + k, cuantos);
                if (i == actual || !Reglas.Acepta(i, inv[i].Itemstack)) continue;
                Cambiar(p, i, h);
                return;
            }
        }

        // ---------- Lanzas ----------
        void Lanzo(Entity e)
        {
            var tiro = e as IProjectile;
            var quien = tiro?.FiredBy as EntityPlayer;
            if (quien == null || !Reglas.EsLanza(tiro.ProjectileStack)) return;
            InventarioCinturon inv;
            if (quien.Player == null || (inv = De(quien.Player)) == null) return;
            var p = (IServerPlayer)quien.Player;
            int l = inv.LugarLanza;
            if (l > 0 && inv.Fuera[l] == p.InventoryManager.ActiveHotbarSlotNumber)
            {
                // Se apunta qué lanzas ya traía aparte, para no confundirlas con las que recoja.
                inv.Ajenas.Clear();
                foreach (ItemSlot s in Sueltas(p)) if (Reglas.EsLanza(s.Itemstack)) inv.Ajenas.Add(s);
                inv.Lanzadas = Math.Min(4, inv.Lanzadas + 1);
                RevisarLanzas(p);
            }
            // El cliente adivina de dónde sale la siguiente lanza y puede fallar: se le manda lo que hay de verdad.
            foreach (ItemSlot s in Sueltas(p).Concat(inv).Where(e => Reglas.EsLanza(e.Itemstack)).ToArray()) s.MarkDirty();
        }

        static IEnumerable<ItemSlot> Sueltas(IServerPlayer p)
        {
            foreach (string n in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
                foreach (ItemSlot e in p.InventoryManager.GetOwnInventory(n) ?? Enumerable.Empty<ItemSlot>()) if (e != null) yield return e;
        }

        static void Mover(ItemSlot de, ItemSlot a)
        {
            a.Itemstack = de.Itemstack; de.Itemstack = null;
            a.MarkDirty(); de.MarkDirty();
        }

        public void RevisarLanzas(IServerPlayer p)
        {
            InventarioCinturon inv = De(p);
            IInventory bar = p.InventoryManager.GetHotbarInventory();
            if (inv == null || bar == null || !inv.ConCinturon || !p.Entity.Alive || p.InventoryManager.MouseItemSlot?.Empty == false) return;
            if (inv.Lanzadas > 0) Rejuntar(p, inv, bar);
            ItemSlot sig = inv.Repuestos.FirstOrDefault(e => !e.Empty);
            if (sig == null) return;
            int l = inv.LugarLanza;
            if (l > 0)
            {
                // La que se traía en la mano ya no está: pasa la siguiente.
                if (inv.Fuera[l] >= 0 && bar[inv.Fuera[l]].Empty) Mover(sig, bar[inv.Fuera[l]]);
                return;
            }
            int libre = new[] { Reglas.Distancia, Reglas.Cuerpo }.FirstOrDefault(i => inv[i].Empty && inv.Fuera[i] < 0);
            if (libre > 0) Mover(sig, inv[libre]);
            else
                // Los dos espacios tienen ya otra arma: las lanzas vuelven al inventario.
                foreach (ItemSlot e in inv.Repuestos)
                {
                    if (e.Empty) continue;
                    ItemStack s = e.Itemstack;
                    e.Itemstack = null; e.MarkDirty();
                    Entregar(p, s);
                }
        }

        /// <summary>Las lanzas arrojadas que se recogen vuelven al cinturón. Solo esas: las demás que traigas no se tocan.</summary>
        void Rejuntar(IServerPlayer p, InventarioCinturon inv, IInventory bar)
        {
            int l = inv.LugarLanza;
            bool falta = l > 0 ? inv.Fuera[l] >= 0 && bar[inv.Fuera[l]].Empty : inv[Reglas.Distancia].Empty || inv[Reglas.Cuerpo].Empty;
            if (!falta && (l == 0 || inv.Repuestos.All(e => !e.Empty))) { inv.Lanzadas = 0; return; }
            foreach (string n in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
            {
                IInventory de = p.InventoryManager.GetOwnInventory(n);
                for (int i = 0; de != null && i < de.Count; i++)
                {
                    if (inv.Lanzadas <= 0) return;
                    ItemSlot e = de[i];
                    if (e == null || e.Empty || e == p.InventoryManager.ActiveHotbarSlot || !Reglas.EsLanza(e.Itemstack)) continue;
                    if (de == bar && inv.Fuera.Contains(i) || inv.Ajenas.Contains(e)) continue;
                    ItemSlot libre = inv.Repuestos.FirstOrDefault(q => q.Empty);
                    if (libre == null) return;
                    Mover(e, libre);
                    inv.Lanzadas--;
                }
            }
        }

        void Muere(IServerPlayer p, DamageSource d)
        {
            InventarioCinturon inv = De(p);
            if (inv == null || p.Entity.Properties.Server?.Attributes?.GetBool("keepContents") == true) return;
            inv.DropAll(p.Entity.Pos.XYZ.Add(0, 0.3, 0));
            for (int i = 0; i < inv.Fuera.Length; i++) inv.Fuera[i] = -1;
            inv.Lanzadas = 0;
            Guardar(p, inv);
        }

        // ---------- Cliente ----------
        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            canalC = api.Network.GetChannel(Reglas.Clave);
            canalC.SetMessageHandler<MsgContenido>(Llega);
            api.Input.RegisterHotKey("cinturoncambiar", Lang.Get(Reglas.Clave + ":tecla-cambiar"), GlKeys.V, HotkeyType.CharacterControls);
            api.Input.RegisterHotKey("cinturonpanel", Lang.Get(Reglas.Clave + ":tecla-panel"), GlKeys.V, HotkeyType.GUIOrOtherControls, true);
            // Primero en la lista: con el cinturón puesto gana al historial del chat, que comparte el Tabulador.
            api.Input.RegisterHotKeyFirst("cinturonsiguiente", Lang.Get(Reglas.Clave + ":tecla-siguiente"), GlKeys.Tab, HotkeyType.CharacterControls);
            api.Input.SetHotKeyHandler("cinturonsiguiente", k => PedirSiguiente(k.KeyCode));
            api.Event.KeyUp += e => { if (e.KeyCode == abajo) abajo = -1; };
            api.Event.RegisterGameTickListener(LeerFuera, 100);
            api.Input.SetHotKeyHandler("cinturoncambiar", k => { if (Mio == null) return false; if (!barra.IsOpened()) barra.Empezar(); return true; });
            api.Input.SetHotKeyHandler("cinturonpanel", k => { if (panel == null) return false; panel.Toggle(); return true; });
            dibujo = new DibujoCinturon(api);
            api.Event.LevelFinalize += Enganchar;
            api.Event.RegisterGameTickListener(MirarFlechas, 1000);
        }

        void Llega(MsgContenido m)
        {
            bool nuevo = Mio == null;
            if (nuevo) Mio = new InventarioCinturon(capi.World.Player.PlayerUID, capi);
            Mio.DeBytes(m.Datos);
            capi.World.Player.InventoryManager.OpenInventory(Mio);
            if (!nuevo) return;
            panel = new PanelCinturon(capi, Mio);
            barra = new BarraCinturon(capi, Mio, i => canalC.SendPacket(new MsgCambiar { Espacio = i, Barra = capi.World.Player.InventoryManager.ActiveHotbarSlotNumber }));
            Enganchar();
        }

        int abajo = -1;
        bool PedirSiguiente(int codigo)
        {
            if (Mio == null || !Mio.ConCinturon || capi.Gui.OpenedGuis.Any(g => g.DialogType == EnumDialogType.Dialog)) return false;
            // Al dejar la tecla apretada el teclado la repite; solo cuenta la primera.
            bool[] t = capi.Input.KeyboardKeyStateRaw;
            if (abajo == codigo && codigo >= 0 && codigo < t.Length && t[codigo]) return true;
            abajo = codigo;
            canalC.SendPacket(new MsgCambiar { Espacio = Siguiente, Barra = capi.World.Player.InventoryManager.ActiveHotbarSlotNumber });
            return true;
        }

        void LeerFuera(float dt)
        {
            ITreeAttribute t = Mio == null ? null : capi.World.Player?.Entity?.WatchedAttributes.GetTreeAttribute(Reglas.Clave);
            if (t == null) return;
            bool antes = Mio.ConLanza;
            for (int i = Reglas.Primero; i <= Reglas.Ultimo; i++) { Mio.Fuera[i] = t.GetInt("fuera" + i, -1); Mio.SalioLanza[i] = t.GetBool("lanza" + i); }
            Mio.Refrescar();
            if (antes != Mio.ConLanza) panel.Rehacer();
        }

        bool enganchado;
        /// <summary>El panel se abre y se cierra junto con el inventario normal.</summary>
        void Enganchar()
        {
            if (enganchado || panel == null) return;
            GuiDialog inv = capi.Gui.LoadedGuis.FirstOrDefault(g => g.ToggleKeyCombinationCode == "inventorydialog");
            if (inv == null) return;
            enganchado = true;
            inv.OnOpened += () => panel.TryOpen(false);
            inv.OnClosed += () => panel.TryClose();
        }

        void MirarFlechas(float dt)
        {
            if (Mio == null || !Mio.ConCarcaj || !capi.World.Player.Entity.Alive || capi.Gui.OpenedGuis.Any(g => g.DialogType == EnumDialogType.Dialog)) return;
            IPlayerInventoryManager im = capi.World.Player.InventoryManager;
            foreach (string n in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
                foreach (ItemSlot e in im.GetOwnInventory(n) ?? Enumerable.Empty<ItemSlot>())
                {
                    if (e == null || e.Empty || e == im.ActiveHotbarSlot || !Reglas.EsFlecha(e.Itemstack)) continue;
                    if (!Mio.Flechas.Any(q => q.Empty || q.GetRemainingSlotSpace(e.Itemstack) > 0 && q.Itemstack.Equals(capi.World, e.Itemstack, GlobalConstants.IgnoredStackAttributes))) continue;
                    canalC.SendPacket(new MsgRecoger());
                    return;
                }
        }

        public override void Dispose() { dibujo?.Dispose(); base.Dispose(); }
    }

    // ===================== Panel junto al inventario =====================
    public class PanelCinturon : GuiDialog
    {
        readonly InventarioCinturon inv;
        bool conC, conF, conL;
        public PanelCinturon(ICoreClientAPI capi, InventarioCinturon inv) : base(capi) { this.inv = inv; inv.SlotModified += i => { if (IsOpened() && (conC != inv.ConCinturon || conF != inv.ConCarcaj || conL != inv.ConLanza)) Armar(); }; }
        public override string ToggleKeyCombinationCode { get { return null; } }
        public override bool PrefersUngrabbedMouse { get { return true; } }

        public void Rehacer() { if (IsOpened()) Armar(); }

        void Armar()
        {
            conC = inv.ConCinturon; conF = inv.ConCarcaj; conL = inv.ConLanza;
            Action<object> manda = o => capi.Network.SendPacketClient(o);
            CairoFont letra = CairoFont.WhiteSmallText();
            double c = GuiElementPassiveItemSlot.unscaledSlotSize + GuiElementItemSlotGridBase.unscaledSlotPadding, y = 26, ancho = c * 5;
            ElementBounds fondo = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            fondo.BothSizing = ElementSizing.FitToChildren;
            ElementBounds dlg = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.LeftMiddle).WithFixedAlignmentOffset(GuiStyle.DialogToScreenPadding, 0);
            GuiComposer g = capi.Gui.CreateCompo("cinturonpanel", dlg).AddShadedDialogBG(fondo).AddDialogTitleBar(Lang.Get(Reglas.Clave + ":titulo"), () => TryClose()).BeginChildElements(fondo);
            Action<string, int[], int> fila = (t, nums, col) =>
            {
                g.AddStaticText(Lang.Get(Reglas.Clave + ":" + t), letra, ElementBounds.Fixed(0, y, ancho, 20)); y += 21;
                int filas = (nums.Length + col - 1) / col;
                g.AddItemSlotGrid(inv, manda, col, nums, ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, y, col, filas), t); y += filas * c + 6;
            };
            fila("puesto", new[] { 0, 1 }, 2);
            fila("herramientas", new[] { 2, 3, 4, 5 }, 4);
            fila("armas", new[] { 6, 7 }, 2);
            fila("repuesto", new[] { 10, 11, 12 }, 3);
            fila("flechas", new[] { 8, 9 }, 2);
            SingleComposer = g.EndChildElements().Compose();
        }

        public override void OnGuiOpened() { Armar(); base.OnGuiOpened(); }
    }

    // ===================== Barra para elegir (mantener V) =====================
    public class BarraCinturon : HudElement
    {
        readonly InventarioCinturon inv;
        readonly Action<int> usar;
        int elegido = Reglas.Primero, tecla;
        public BarraCinturon(ICoreClientAPI capi, InventarioCinturon inv, Action<int> usar) : base(capi)
        {
            this.inv = inv; this.usar = usar;
            capi.Event.KeyDown += Tecla;
            capi.Event.MouseWheelMove += Rueda;
        }
        public override string ToggleKeyCombinationCode { get { return null; } }
        public override bool ShouldReceiveMouseEvents() { return false; }
        public override double DrawOrder { get { return 0.9; } }

        public void Empezar()
        {
            tecla = capi.Input.GetHotKeyByCode("cinturoncambiar").CurrentMapping.KeyCode;
            for (int i = Reglas.Primero; i <= Reglas.Ultimo; i++) if (inv.Fuera[i] == capi.World.Player.InventoryManager.ActiveHotbarSlotNumber && Afuera(i) != null) elegido = i;
            // Con el espacio elegido sin nada que hacer, se empieza en el primero que tenga algo.
            if (!Util(elegido)) for (int i = Reglas.Primero; i <= Reglas.Ultimo; i++) if (Util(i)) { elegido = i; break; }
            Armar();
            TryOpen(false);
        }

        /// <summary>La herramienta de ese espacio que anda en la barra, si está fuera del cinturón.</summary>
        ItemStack Afuera(int i)
        {
            int f = inv.Fuera[i];
            ItemStack s = f < 0 ? null : capi.World.Player.InventoryManager.GetHotbarItemstack(f);
            return Reglas.Acepta(i, s) ? s : null;
        }

        bool Util(int i)
        {
            return !inv[i].Empty || Afuera(i) != null || inv.Cabe(i, capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack);
        }

        void Armar()
        {
            double ancho = 6 * (GuiElementPassiveItemSlot.unscaledSlotSize + GuiElementItemSlotGridBase.unscaledSlotPadding);
            ElementBounds dlg = ElementBounds.Fixed(EnumDialogArea.CenterBottom, 0, -130, ancho + 20, 118);
            ElementBounds fondo = ElementBounds.Fixed(0, 0, ancho + 20, 118);
            GuiComposer g = capi.Gui.CreateCompo("cinturonbarra", dlg).AddShadedDialogBG(fondo, false).BeginChildElements(ElementBounds.Fixed(10, 6, ancho, 106));
            CairoFont medio = CairoFont.WhiteSmallText().WithOrientation(EnumTextOrientation.Center);
            g.AddDynamicText("", medio, ElementBounds.Fixed(0, 0, ancho, 22), "nombre");
            for (int i = 0; i < 6; i++) g.AddStaticText((i + 1).ToString(), CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center), ElementBounds.Fixed(i * 51, 74, 48, 16));
            g.AddItemSlotGrid(inv, o => { }, 6, new[] { 2, 3, 4, 5, 6, 7 }, ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, 24, 6, 1), "espacios");
            g.AddStaticText(Lang.Get(Reglas.Clave + ":ayuda"), CairoFont.WhiteDetailText().WithFontSize(12).WithOrientation(EnumTextOrientation.Center), ElementBounds.Fixed(0, 90, ancho, 16));
            SingleComposer = g.EndChildElements().Compose();
            Marcar();
        }

        void Marcar()
        {
            SingleComposer.GetSlotGrid("espacios").HighlightSlot(elegido);
            ItemStack s = inv[elegido].Itemstack, mano = capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack;
            string t = Afuera(elegido) != null ? Lang.Get(Reglas.Clave + ":guardar", Afuera(elegido).GetName()) : Reglas.Acepta(elegido, s) ? s.GetName() : inv.Cabe(elegido, mano) ? Lang.Get(Reglas.Clave + ":guardar", mano.GetName()) : Lang.Get(Reglas.Clave + ":vacio");
            int mas = elegido == inv.LugarLanza ? inv.Repuestos.Count(q => !q.Empty) : 0;
            SingleComposer.GetDynamicText("nombre").SetNewText(mas > 0 ? t + " x" + (mas + 1) : t);
        }

        void Tecla(KeyEvent e)
        {
            if (!IsOpened()) return;
            if (e.KeyCode == (int)GlKeys.Escape) { e.Handled = true; TryClose(); return; }
            int n = e.KeyCode - (int)GlKeys.Number1;
            if (n < 0 || n > 5) return;
            e.Handled = true;
            elegido = Reglas.Primero + n;
            Soltar();
        }

        void Rueda(MouseWheelEventArgs e)
        {
            if (!IsOpened() || e.delta == 0) return;
            e.SetHandled(true);
            elegido = Reglas.Primero + GameMath.Mod(elegido - Reglas.Primero - Math.Sign(e.delta), 6);
            Marcar();
        }

        void Soltar() { TryClose(); usar(elegido); }

        public override void OnRenderGUI(float dt)
        {
            base.OnRenderGUI(dt);
            bool[] t = capi.Input.KeyboardKeyStateRaw;
            if (IsOpened() && (tecla < 0 || tecla >= t.Length || !t[tecla])) Soltar();
        }
    }

    // ===================== Dibujo en la cintura y la espalda =====================
    /// <summary>
    /// Dibuja lo que cuelga del cinturón siguiendo los movimientos del torso. Cada objeto se endereza con su propia
    /// forma de sostenerse en la mano, así sirve también para herramientas de otros mods.
    /// </summary>
    public class DibujoCinturon : IRenderer
    {
        public class Medida { public float[] Gira; public Vec3f Centro, Medio; public float Escala; public bool Voltea; }
        class Colgado { public int Lugar, Extra; public DummySlot Espacio; }
        class Visto { public List<Colgado> Cosas = new List<Colgado>(); public long Leido; public bool Mochila; }

        readonly ICoreClientAPI capi;
        readonly Dictionary<long, Visto> vistos = new Dictionary<long, Visto>();
        readonly Dictionary<string, Medida> medidas = new Dictionary<string, Medida>();
        readonly Dictionary<string, MultiTextureMeshRef> puestos = new Dictionary<string, MultiTextureMeshRef>();
        readonly Matrixf m = new Matrixf();
        /// <summary>Centro del carcaj en la espalda y hacia dónde apunta su boca (arriba, al hombro izquierdo).</summary>
        static readonly Vec3f Carcaj = new Vec3f(6f, 1.6f, 3.4f), Boca = new Vec3f(0, 0.85f, 0.527f);
        public double RenderOrder { get { return 0.5; } }
        public int RenderRange { get { return 60; } }

        public DibujoCinturon(ICoreClientAPI capi)
        {
            this.capi = capi;
            capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "cinturon");
            capi.Event.RegisterRenderer(this, EnumRenderStage.ShadowFar, "cinturon");
            capi.Event.RegisterRenderer(this, EnumRenderStage.ShadowNear, "cinturon");
        }

        public void OnRenderFrame(float dt, EnumRenderStage etapa)
        {
            EntityPlayer yo = capi.World.Player?.Entity;
            if (yo == null) return;
            foreach (IPlayer p in capi.World.AllOnlinePlayers)
            {
                EntityPlayer e = p.Entity;
                if (e == null || p.WorldData?.CurrentGameMode == EnumGameMode.Spectator) continue;
                if (e == yo ? etapa == EnumRenderStage.Opaque && capi.World.Player.CameraMode == EnumCameraMode.FirstPerson : !e.IsRendered) continue;
                if (e.Pos.DistanceTo(yo.Pos) > RenderRange) continue;
                var r = e.Properties.Client?.Renderer as EntityShapeRenderer;
                IAnimator a = e.AnimManager?.Animator;
                if (r?.ModelMat == null || a == null) continue;
                Visto v = Leer(e);
                if (v.Cosas.Count == 0) continue;
                ElementPose cadera = a.GetPosebyName("LowerTorso"), pecho = a.GetPosebyName("UpperTorso");
                if (cadera == null || pecho == null) continue;
                foreach (Colgado c in v.Cosas)
                    try { Dibujar(e, r, c, v, cadera, pecho, etapa, dt); }
                    catch (Exception x) { capi.Logger.Warning("[cinturonherramientas] No pude dibujar {0}: {1}", c.Espacio.Itemstack?.Collectible.Code, x); c.Espacio.Itemstack = null; }
            }
        }

        Visto Leer(EntityPlayer e)
        {
            if (!vistos.TryGetValue(e.EntityId, out Visto v)) vistos[e.EntityId] = v = new Visto { Leido = -1000 };
            if (capi.ElapsedMilliseconds - v.Leido < 250) return v;
            v.Leido = capi.ElapsedMilliseconds;
            v.Cosas.Clear();
            ITreeAttribute t = e.WatchedAttributes.GetTreeAttribute(Reglas.Clave);
            if (t == null) return v;
            v.Mochila = t.GetBool("mochila");
            for (int i = 0; i <= Reglas.Ultimo + 1; i++)
            {
                ItemStack s = t.GetItemstack(i > Reglas.Ultimo ? "flecha" : "e" + i);
                if (s == null || !s.ResolveBlockOrItem(capi.World) || s.Collectible == null) continue;
                int cuantas = i > Reglas.Ultimo ? GameMath.Clamp((t.GetInt("flechas") + 15) / 16, 1, 4) : 1;
                for (int k = 0; k < cuantas; k++) v.Cosas.Add(new Colgado { Lugar = i + k, Espacio = new DummySlot(s) });
            }
            for (int k = 0; k < 3; k++)
            {
                ItemStack s = t.GetItemstack("r" + k);
                if (s != null && s.ResolveBlockOrItem(capi.World) && s.Collectible != null) v.Cosas.Add(new Colgado { Lugar = t.GetInt("haz") == Reglas.Cuerpo ? Reglas.Cuerpo : Reglas.Distancia, Extra = k + 1, Espacio = new DummySlot(s) });
            }
            return v;
        }

        void Dibujar(EntityPlayer e, EntityShapeRenderer r, Colgado c, Visto v, ElementPose cadera, ElementPose pecho, EnumRenderStage etapa, float dt)
        {
            ItemStack s = c.Espacio.Itemstack;
            if (s == null) return;
            bool abajo = c.Lugar == 0 || c.Lugar >= 2 && c.Lugar < 6;
            m.Set(r.ModelMat).Mul((abajo ? cadera : pecho).AnimModelMatrix);
            MultiTextureMeshRef malla; ItemRenderInfo info = null;
            float fondo = v.Mochila ? 4.6f : 0;
            if (c.Lugar < 2)
            {
                malla = Puesto(s, c.Lugar);
                if (malla == null) return;
                if (c.Lugar == 1) Colocar(medidas["carcaj"], new Vec3f(Carcaj.X + fondo, Carcaj.Y, Carcaj.Z), Boca, new Vec3f(1, 0, 0), 1.15f);
            }
            else
            {
                info = capi.Render.GetItemStackRenderInfo(c.Espacio, EnumItemRenderTarget.HandTp, dt);
                malla = info?.ModelRef;
                if (malla == null || malla.Disposed) return;
                Medida d = Medir(s, info);
                if (d == null) return;
                float largo = d.Medio.X * 32 * d.Escala;
                if (abajo)
                {
                    int n = c.Lugar - 2; bool izq = n < 2; bool atras = n % 2 == 1;
                    float esc = Math.Min(d.Escala, d.Escala * 11 / largo), alto = d.Medio.X * 16 * esc;
                    Colocar(d, new Vec3f(atras ? 4.1f : 1.3f, 2.2f - alto, izq ? 7.2f + n * 0.5f : -1.2f - (n - 2) * 0.5f), new Vec3f(0, 1, 0), new Vec3f(0, 0, izq ? 1 : -1), esc);
                }
                else if (c.Lugar < 8)
                {
                    bool cuerpo = c.Lugar == 6;
                    float esc = Math.Min(d.Escala, d.Escala * 26 / largo);
                    // La hoja hacia abajo y el mango asomando por el hombro; lanzas y arcos, con la punta arriba.
                    float y = d.Voltea ? -0.8f : 0.8f;
                    // Las lanzas de repuesto van en haz, a los lados de la primera.
                    float corre = c.Extra == 0 ? 0 : (c.Extra % 2 == 1 ? 1.5f : -1.5f) * ((c.Extra + 1) / 2);
                    Colocar(d, new Vec3f((cuerpo ? 7.4f : 8.2f) + fondo, 1.4f - 0.6f * corre, 3f + (cuerpo ? -0.8f : 0.8f) * corre), new Vec3f(0, y, d.Voltea == cuerpo ? 0.6f : -0.6f), new Vec3f(1, 0, 0), esc);
                }
                else
                {
                    int k = c.Lugar - 8;
                    // Con la punta adentro y las plumas asomando por la boca del carcaj.
                    float lado = (k - 1.5f) * 0.6f, fuera = 2.6f - (k % 2) * 0.5f;
                    var donde = new Vec3f(Carcaj.X + fondo + (k % 2 - 0.5f) * 0.4f, Carcaj.Y + Boca.Y * fuera - Boca.Z * lado, Carcaj.Z + Boca.Z * fuera + Boca.Y * lado);
                    Colocar(d, donde, new Vec3f(0, -Boca.Y, -Boca.Z), new Vec3f(1, 0, 0), d.Escala * Math.Min(1, 9 / largo));
                }
            }
            Pintar(e, malla, s, info, etapa);
        }

        /// <summary>Lleva el centro del objeto a un punto del cuerpo (en pixeles del modelo) con su largo hacia L y su cara plana hacia N.</summary>
        void Colocar(Medida d, Vec3f pos, Vec3f L, Vec3f N, float esc)
        {
            L = L.Clone().Normalize(); N = N.Clone().Normalize();
            Vec3f A = N.Cross(L);
            m.Translate(pos.X / 16f, pos.Y / 16f, pos.Z / 16f);
            m.Mul(new float[] { L.X, L.Y, L.Z, 0, A.X, A.Y, A.Z, 0, N.X, N.Y, N.Z, 0, 0, 0, 0, 1 });
            m.Scale(esc, esc, esc);
            m.Translate(-d.Centro.X, -d.Centro.Y, -d.Centro.Z);
            m.Mul(d.Gira);
        }

        public Medida Medir(ItemStack s, ItemRenderInfo info)
        {
            string clave = s.Collectible.Code.ToString();
            if (medidas.TryGetValue(clave, out Medida d)) return d;
            capi.Tesselator.TesselateItem(s.Item, out MeshData malla);
            d = Medir(malla, info?.Transform?.Rotation ?? new FastVec3f(), info?.Transform?.ScaleXYZ.X ?? 1);
            if (d != null) d.Voltea = s.Collectible.Tool == EnumTool.Sword || s.Collectible.Code.Path.StartsWith("cleaver");
            return medidas[clave] = d;
        }

        public static Medida Medir(MeshData malla, FastVec3f rot, float escala)
        {
            if (malla == null || malla.VerticesCount == 0) return null;
            // Lo más largo queda sobre X y lo más delgado sobre Z.
            Vec3f t = Caja(malla, new Matrixf().Identity().Values, 1).Medio;
            var eje = new Vec3f(1, 0, 0);
            var g = new Matrixf().Identity();
            if (t.Y > t.X && t.Y >= t.Z) { g.RotateZDeg(-90); eje.Set(0, 1, 0); }
            else if (t.Z > t.X && t.Z > t.Y) { g.RotateYDeg(90); eje.Set(0, 0, 1); }
            Vec3f u = Caja(malla, g.Values, 1).Medio;
            if (u.Y < u.Z) g = new Matrixf().Identity().RotateXDeg(90).Mul(g.Values);
            // Todas las herramientas se sostienen con la punta hacia +X de la mano: de ahí sale cuál lado es el mango.
            float[] mano = new Matrixf().Identity().RotateXDeg(rot.X).RotateYDeg(rot.Y).RotateZDeg(rot.Z).Values;
            if (mano[0] * eje.X + mano[4] * eje.Y + mano[8] * eje.Z < 0) g = new Matrixf().Identity().RotateZDeg(180).Mul(g.Values);
            return Caja(malla, g.Values, escala);
        }

        static Medida Caja(MeshData malla, float[] g, float escala)
        {
            var min = new Vec3f(1e9f, 1e9f, 1e9f); var max = new Vec3f(-1e9f, -1e9f, -1e9f);
            for (int i = 0; i < malla.VerticesCount; i++)
            {
                float x = malla.xyz[i * 3], y = malla.xyz[i * 3 + 1], z = malla.xyz[i * 3 + 2];
                float a = g[0] * x + g[4] * y + g[8] * z, b = g[1] * x + g[5] * y + g[9] * z, c = g[2] * x + g[6] * y + g[10] * z;
                min.X = Math.Min(min.X, a); min.Y = Math.Min(min.Y, b); min.Z = Math.Min(min.Z, c);
                max.X = Math.Max(max.X, a); max.Y = Math.Max(max.Y, b); max.Z = Math.Max(max.Z, c);
            }
            return new Medida { Gira = g, Escala = escala, Centro = new Vec3f((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2), Medio = new Vec3f((max.X - min.X) / 2, (max.Y - min.Y) / 2, (max.Z - min.Z) / 2) };
        }

        MultiTextureMeshRef Puesto(ItemStack s, int lugar)
        {
            string clave = s.Collectible.Code.ToString();
            if (puestos.TryGetValue(clave, out MultiTextureMeshRef r)) return r;
            string forma = lugar == 0 ? s.Item.Shape.Base.ToString() : s.ItemAttributes?["attachableToEntity"]["attachedShape"]["base"].AsString() ?? s.Item.Shape.Base.ToString();
            Shape f = Shape.TryGet(capi, AssetLocation.Create(forma, s.Collectible.Code.Domain).WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
            if (f == null) return puestos[clave] = null;
            capi.Tesselator.TesselateShape(s.Item, f, out MeshData malla);
            if (lugar == 1) medidas["carcaj"] = Caja(malla, new Matrixf().Identity().RotateZDeg(-135).Values, 1);
            return puestos[clave] = capi.Render.UploadMultiTextureMesh(malla);
        }

        void Pintar(EntityPlayer e, MultiTextureMeshRef malla, ItemStack s, ItemRenderInfo info, EnumRenderStage etapa)
        {
            IRenderAPI rapi = capi.Render;
            if (etapa != EnumRenderStage.Opaque)
            {
                float[] mvp = Mat4f.Mul(new float[16], rapi.CurrentModelviewMatrix, m.Values);
                Mat4f.Mul(mvp, rapi.CurrentProjectionMatrix, mvp);
                rapi.CurrentActiveShader.UniformMatrix("mvpMatrix", mvp);
                rapi.CurrentActiveShader.Uniform("origin", new Vec3f());
                rapi.RenderMultiTextureMesh(malla, "tex2d");
                return;
            }
            rapi.GlDisableCullFace();
            IStandardShaderProgram p = rapi.PreparedStandardShader((int)e.Pos.X, (int)(e.Pos.Y + 1), (int)e.Pos.Z);
            p.DontWarpVertices = 2;
            p.AddRenderFlags = 0;
            p.NormalShaded = 1;
            p.AlphaTest = info?.AlphaTest ?? 0.05f;
            p.DamageEffect = info?.DamageEffect ?? 0;
            p.ViewMatrix = rapi.CameraMatrixOriginf;
            p.ModelMatrix = m.Values;
            rapi.RenderMultiTextureMesh(malla, "tex");
            p.DamageEffect = 0;
            p.Stop();
            rapi.GlEnableCullFace();
        }

        public void Dispose()
        {
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
            capi.Event.UnregisterRenderer(this, EnumRenderStage.ShadowFar);
            capi.Event.UnregisterRenderer(this, EnumRenderStage.ShadowNear);
            foreach (MultiTextureMeshRef r in puestos.Values) r?.Dispose();
            puestos.Clear();
        }
    }
}
