using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace PlanosDeFinca
{
    /// <summary>Lo que pide un jugador en creativo: levantar estas obras o, si no hay ninguna, deshacer la última.</summary>
    [ProtoContract]
    public class ConstruirPacket
    {
        [ProtoMember(1)] public List<ActivoPacket> Obras = new List<ActivoPacket>();
        [ProtoMember(2)] public string Madera;
        [ProtoMember(3)] public string Tejado;
        [ProtoMember(4)] public string Pared;
        [ProtoMember(5)] public string Roca;
    }

    /// <summary>Lo que contesta el servidor. Clave es el texto que se enseña.</summary>
    [ProtoContract]
    public class ConstruidoPacket
    {
        [ProtoMember(1)] public string Clave;
        [ProtoMember(2)] public int Puestos;
        [ProtoMember(3)] public int Quitados;
        [ProtoMember(4)] public bool PuedeDeshacer;
        [ProtoMember(5)] public bool AspasCortas;
    }

    /// <summary>Cómo estaba una zona antes de construir, con el contenido de cofres y demás.</summary>
    public class Foto
    {
        struct Celda { public BlockPos Pos; public int Solido, Fluido; public byte[] Entidad; }
        readonly List<Celda> celdas = new List<Celda>();

        public void Guardar(IBlockAccessor ba, BlockPos pos)
        {
            var c = new Celda { Pos = pos.Copy(), Solido = ba.GetBlock(pos, BlockLayersAccess.Solid).Id, Fluido = ba.GetBlock(pos, BlockLayersAccess.Fluid).Id };
            BlockEntity e = ba.GetBlockEntity(pos);
            if (e != null)
            {
                var arbol = new TreeAttribute();
                e.ToTreeAttributes(arbol);
                c.Entidad = arbol.ToBytes();
            }
            celdas.Add(c);
        }

        public void Restaurar(IWorldAccessor mundo)
        {
            Constructor.Vaciar(mundo, celdas.Select(c => c.Pos));
            IBulkBlockAccessor obra = mundo.GetBlockAccessorBulkUpdate(true, true);
            foreach (Celda c in celdas)
            {
                if (c.Solido != 0) obra.SetBlock(c.Solido, c.Pos);
                if (c.Fluido != 0) obra.SetBlock(c.Fluido, c.Pos, BlockLayersAccess.Fluid);
            }
            obra.Commit();
            foreach (Celda c in celdas)
            {
                if (c.Entidad == null) continue;
                BlockEntity e = mundo.BlockAccessor.GetBlockEntity(c.Pos);
                if (e == null) continue;
                e.FromTreeAttributes(TreeAttribute.CreateFromBytes(c.Entidad), mundo);
                e.HistoryStateRestore();
                e.MarkDirty(true);
            }
        }
    }

    /// <summary>Levanta un plano entero de una vez.</summary>
    public static class Constructor
    {
        const BindingFlags Todo = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Celdas que cambian: las del plano y, por encima del suelo, todo el hueco del edificio.</summary>
        public static List<BlockPos> Zona(Marcado m)
        {
            Plano f = m.Forma();
            var l = new List<BlockPos>();
            for (int y = 1; y < f.Alto; y++) for (int z = 0; z < f.Fondo; z++) for (int x = 0; x < f.Ancho; x++) l.Add(new BlockPos(m.X + x, m.Y + y, m.Z + z, 0));
            foreach (Pieza p in f.Piezas) if (p.Y == 0) l.Add(m.Pos(p));
            return l;
        }

        public static void Vaciar(IWorldAccessor mundo, IEnumerable<BlockPos> zona)
        {
            IBulkBlockAccessor obra = mundo.GetBlockAccessorBulkUpdate(true, true);
            foreach (BlockPos p in zona)
            {
                if (mundo.BlockAccessor.GetBlock(p, BlockLayersAccess.Solid).Id != 0) obra.SetBlock(0, p);
                if (mundo.BlockAccessor.GetBlock(p, BlockLayersAccess.Fluid).Id != 0) obra.SetBlock(0, p, BlockLayersAccess.Fluid);
            }
            obra.Commit();
        }

        /// <summary>Vacía la zona y pone todas las piezas. Devuelve cuántas puso.</summary>
        public static int Levantar(IWorldAccessor mundo, Marcado m, Estilo estilo, List<BlockPos> zona)
        {
            Vaciar(mundo, zona);
            var puestas = new List<(Pieza pieza, BlockPos pos, float giro)>();
            // El rotor va al final: al colocarse recorre los ejes y forma con ellos la red del molino.
            foreach (bool rotor in new[] { false, true })
            {
                IBulkBlockAccessor obra = mundo.GetBlockAccessorBulkUpdate(true, true);
                foreach (Pieza p in m.Forma().Piezas)
                {
                    Block b = mundo.GetBlock(new AssetLocation(estilo.Codigo(p.Codigo)));
                    if (b == null || b.Id == 0 || b.Code.Path.StartsWith("windmillrotor") != rotor) continue;
                    BlockPos pos = m.Pos(p);
                    if (b.ForFluidsLayer) { obra.SetBlock(b.Id, pos, BlockLayersAccess.Fluid); puestas.Add((p, pos, 0)); continue; }
                    float giro = p.Giro;
                    // El juego pone siempre «chest-east» y dibuja el cofre solo con el giro de su entidad.
                    if (!p.PorGiro && b.Code.Path.StartsWith("chest-"))
                    {
                        Block este = mundo.GetBlock(new AssetLocation(b.Code.Domain, "chest-east"));
                        if (este != null) { giro = b.Shape.rotateY; b = este; }
                    }
                    obra.SetBlock(b.Id, pos, Pila(mundo, b));
                    puestas.Add((p, pos, giro));
                }
                obra.Commit();
            }
            foreach (var (pieza, pos, giro) in puestas) Girar(mundo, pos, giro);
            foreach (var (pieza, pos, giro) in puestas) Rematar(mundo, pos);
            return puestas.Count(q => !q.pieza.Parte);
        }

        /// <summary>El bloque tal como sale del menú creativo, para que cofres, faroles o esquejes sepan de qué tipo son.</summary>
        static ItemStack Pila(IWorldAccessor mundo, Block b)
        {
            string tipo = b.Attributes?["defaultType"].AsString();
            ItemStack primera = null;
            if (b.CreativeInventoryStacks != null)
                foreach (JsonItemStack j in b.CreativeInventoryStacks.Where(t => t.Stacks != null).SelectMany(t => t.Stacks))
                {
                    if (j.ResolvedItemstack == null) j.Resolve(mundo, "planosdefinca", false);
                    ItemStack s = j.ResolvedItemstack;
                    if (s?.Block?.Id != b.Id) continue;
                    if (primera == null) primera = s;
                    if (tipo != null && s.Attributes.GetString("type") == tipo) { primera = s; break; }
                }
            return primera?.Clone() ?? new ItemStack(b);
        }

        static void Girar(IWorldAccessor mundo, BlockPos pos, float grados)
        {
            BlockEntity e = mundo.BlockAccessor.GetBlockEntity(pos);
            if (e == null) return;
            // Un tallado sin material sería invisible.
            if (e is BlockEntityMicroBlock tallado) { if (tallado.BlockIds == null || tallado.BlockIds.Length == 0) tallado.WasPlaced(mundo.GetBlock(new AssetLocation("rock-granite")), null); return; }
            foreach (object o in new object[] { e }.Concat(e.Behaviors))
            {
                // Las trampillas de los planos van tumbadas.
                if (o is BEBehaviorTrapDoor trampilla) { trampilla.AttachedFace = BlockFacing.UP.Index; trampilla.RotDeg = (int)grados; }
                if (grados != 0) Copia.PonerGiro(o, grados * GameMath.DEG2RAD);
            }
        }

        /// <summary>Con todo ya puesto y girado: segunda mitad de las puertas, hojas dobles y aviso a los clientes.</summary>
        static void Rematar(IWorldAccessor mundo, BlockPos pos)
        {
            BlockEntity e = mundo.BlockAccessor.GetBlockEntity(pos);
            if (e == null) return;
            var puerta = e.GetBehavior<BEBehaviorDoor>();
            if (puerta != null)
            {
                Metodo(puerta, "SetupRotationsAndColSelBoxes", true);
                e.Block.GetBehavior<BlockBehaviorDoor>()?.placeMultiblockParts(mundo, pos);
            }
            var trampilla = e.GetBehavior<BEBehaviorTrapDoor>();
            if (trampilla != null) Metodo(trampilla, "SetupRotationsAndColSelBoxes", true);
            e.MarkDirty(true);
        }

        static object Metodo(object o, string nombre, params object[] a) { return o.GetType().GetMethod(nombre, Todo)?.Invoke(o, a); }

        // ---------- Aspas ----------
        const int MaxAspas = 5;
        static readonly string[] terreno = { "soil-", "forestfloor", "rock-", "crackedrock-", "gravel-", "sand-", "muddygravel", "rawclay-", "peat-", "ore-", "looseboulders-", "log-grown-", "leaves-", "leavesbranchy-", "bamboo-grown", "snowblock", "snowlayer" };

        static IEnumerable<(Pieza pieza, Block bloque)> Rotores(IWorldAccessor mundo, Marcado m, Estilo estilo)
        {
            foreach (Pieza p in m.Forma().Piezas)
            {
                if (!p.Codigo.Contains("windmillrotor")) continue;
                Block b = mundo.GetBlock(new AssetLocation(estilo.Codigo(p.Codigo)));
                if (b != null && b.Id != 0) yield return (p, b);
            }
        }

        static int Largo(Block rotor) { return Math.Min(MaxAspas, rotor.Attributes?["sailedShapes"]["maxLength"].AsInt() ?? 0); }

        /// <summary>Terreno y árboles que frenarían las aspas. Lo construido no se toca: ahí se ponen aspas más cortas.</summary>
        public static List<BlockPos> EstorbosAspas(IWorldAccessor mundo, Marcado m, Estilo estilo)
        {
            var l = new List<BlockPos>();
            foreach (var (pieza, rotor) in Rotores(mundo, m, estilo))
            {
                BlockPos centro = m.Pos(pieza);
                string lado = rotor.Variant["side"];
                bool alZ = lado == "west" || lado == "east";
                int radio = Largo(rotor) + 1;
                for (int d = -radio; d <= radio; d++) for (int y = -radio; y <= radio; y++)
                {
                    if (Math.Abs(d) == radio && Math.Abs(y) == radio) continue;
                    var pos = new BlockPos(centro.X + (alZ ? 0 : d), centro.Y + y, centro.Z + (alZ ? d : 0), 0);
                    if (pos.Y < 1 || pos.Y >= mundo.BlockAccessor.MapSizeY || mundo.BlockAccessor.GetChunkAtBlockPos(pos) == null) continue;
                    string codigo = mundo.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid).Code?.Path;
                    if (codigo != null && terreno.Any(t => codigo.StartsWith(t))) l.Add(pos);
                }
            }
            return l;
        }

        /// <summary>Pone a cada rotor las aspas más largas que quepan. Devuelve false si alguno quedó con menos de las que admite.</summary>
        public static bool PonerAspas(IWorldAccessor mundo, Marcado m, Estilo estilo)
        {
            bool todas = true;
            foreach (var (pieza, bloque) in Rotores(mundo, m, estilo))
            {
                BlockPos pos = m.Pos(pieza);
                BlockEntity e = mundo.BlockAccessor.GetBlockEntity(pos);
                object rotor = e?.Behaviors.FirstOrDefault(c => c.GetType().Name == "BEBehaviorWindmillRotor");
                FieldInfo campo = rotor?.GetType().GetField("sailLength", Todo);
                if (campo == null) { todas = false; continue; }
                int largo = 0, tope = Largo(bloque);
                // La misma regla que usa el juego cuando las pone un jugador.
                while (largo < tope && Metodo(rotor, "obstructed", largo + 2) is bool choca && !choca) largo++;
                campo.SetValue(rotor, largo);
                mundo.Api.ModLoader.GetModSystem<ModSystemWindTurbulence>()?.SetTurbulence(pos, largo * 1.5f);
                e.MarkDirty(true);
                if (largo < tope) todas = false;
            }
            return todas;
        }
    }
}
