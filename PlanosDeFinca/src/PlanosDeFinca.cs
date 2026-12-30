using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace PlanosDeFinca
{
    /// <summary>Un plano ya marcado en el mundo. X, Y, Z es la esquina noroeste a la altura del suelo.</summary>
    public class Marcado
    {
        Plano fijo;
        public Marcado() { }
        public Marcado(Plano fijo) { this.fijo = fijo; }

        public string Plano;
        public int X, Y, Z, Giro;

        Plano girado;
        int giroHecho = -1;

        public Plano Forma()
        {
            if (girado == null || giroHecho != Giro) { girado = (fijo ?? Catalogo.Dame(Plano))?.Girado(Giro); giroHecho = Giro; }
            return girado;
        }

        public BlockPos Pos(Pieza p) { return new BlockPos(X + p.X, Y + p.Y, Z + p.Z, 0); }
    }

    public class Estilo
    {
        public string Madera = "oak", Tejado = "thatch", Pared = "daub-brownlight-normal", Roca = "granite";

        public string Codigo(string plantilla)
        {
            return plantilla.Replace("{p}", Pared).Replace("{m}", Madera).Replace("{t}", Tejado).Replace("{r}", Roca);
        }
    }

    public class Guardado
    {
        public List<Marcado> Marcados = new List<Marcado>();
        public int Activo = -1;
        public bool PorCapas = true;
        public Estilo Estilo = new Estilo();
    }

    /// <summary>Qué bloques valen para cada pieza. El plano pide una forma; el jugador elige el material.</summary>
    public static class Reglas
    {
        static readonly Dictionary<string, string> grupos = new Dictionary<string, string>
        {
            ["cobblestone"] = "piedra", ["stonebricks"] = "piedra", ["drystone"] = "piedra", ["rockpolished"] = "piedra", ["agedstonebricks"] = "piedra",
            ["crackedstonebricks"] = "piedra", ["mossycobble"] = "piedra", ["mossycobblestone"] = "piedra", ["lichencobble"] = "piedra", ["claybricks"] = "piedra", ["mudbrick"] = "piedra",
            ["planks"] = "tablas", ["agedwallpaperplanks"] = "tablas",
            ["debarkedlog"] = "poste", ["log"] = "poste",
            ["glass"] = "vidrio", ["glasspane"] = "vidrio", ["glassslab"] = "vidrio",
            ["stonepathfullblock"] = "camino", ["stonepath"] = "camino", ["stonepathslab"] = "camino", ["packeddirt"] = "camino",
            ["roughhewnfence"] = "cerca", ["woodenfence"] = "cerca", ["wattle"] = "cerca", ["drystonefence"] = "cerca", ["fencebamboo"] = "cerca",
            ["woodenfencegate"] = "porton", ["roughhewnfencegate"] = "porton", ["wattlegate"] = "porton", ["fencebamboogate"] = "porton",
            ["lantern"] = "luz", ["torch"] = "luz", ["torchholder"] = "luz", ["paperlantern"] = "luz",
            ["fruitingbushcutting"] = "bayas", ["fruitingbush"] = "bayas",
            ["claybrickchimney"] = "remate", ["chest"] = "cofre", ["labeledchest"] = "cofre", ["trunk"] = "cofre",
            ["bloomerybase"] = "horno", ["bloomerychimney"] = "hornochimenea"
        };

        // Lo que se puede usar como pared: cualquier bloque macizo de construcción.
        static readonly HashSet<string> paredes = new HashSet<string> { "daub", "plaster", "tablas", "piedra" };
        // Piezas cuya orientación importa de verdad.
        static readonly HashSet<string> orientadas = new HashSet<string> { "poste", "helvehammerbase", "windmillrotor", "woodenaxle", "woodentoggle" };

        static string Primera(string ruta)
        {
            int i = ruta.IndexOf('-');
            return i < 0 ? ruta : ruta.Substring(0, i);
        }

        /// <summary>Los planos copiados llevan el código completo (dominio:ruta); los de fábrica, solo la ruta.</summary>
        static bool EsCopiada(string pieza) { return pieza.Contains(':'); }
        static string Ruta(string pieza) { return pieza.Substring(pieza.IndexOf(':') + 1); }

        static readonly HashSet<string> lados = new HashSet<string> { "north", "east", "south", "west", "up", "down", "ns", "we", "ew", "ud" };

        /// <summary>Posiciones del código que dicen hacia dónde mira el bloque.</summary>
        static List<int> Giros(string[] t)
        {
            var l = new List<int>();
            for (int i = 1; i < t.Length; i++) if (lados.Contains(t[i])) l.Add(i);
            return l;
        }

        /// <summary>En lo copiado importa el giro de vigas, tejados, escalones, losas y demás bloques sin entidad. En tablas, piedra, cercas o vidrio, no.</summary>
        static bool GiroDistinto(string pieza, Block b, out string[] arreglado)
        {
            arreglado = null;
            string g = Grupo(pieza);
            if (b.EntityClass != null && !orientadas.Contains(g) || g != "poste" && grupos.ContainsValue(g)) return false;
            string[] a = Ruta(pieza).Split('-'), t = b.Code.Path.Split('-');
            List<int> ga = Giros(a), gt = Giros(t);
            if (ga.Count != gt.Count) return false;
            bool distinto = false;
            for (int i = 0; i < ga.Count; i++) if (a[ga[i]] != t[gt[i]]) { t[gt[i]] = a[ga[i]]; distinto = true; }
            if (distinto) arreglado = t;
            return distinto;
        }

        /// <summary>Grupo de material de una pieza del plano; sirve también para su nombre en pantalla.</summary>
        public static string Grupo(string ruta)
        {
            if (ruta == "{p}") return "pared";
            ruta = Ruta(ruta);
            string p = Primera(ruta);
            if (p == "trough") return ruta.Contains("large") ? "comederogrande" : "comedero";
            if (p == "water") return "agua";
            if (grupos.TryGetValue(p, out string g)) return g;
            return p.EndsWith("stairs") ? "escalones" : p.EndsWith("slab") || p.EndsWith("slabs") ? "losas" : p;
        }

        static string Orientacion(string ruta)
        {
            string[] t = ruta.Split('-');
            return ruta.StartsWith("slantedroofing") ? (t.Length > 3 ? t[t.Length - 2] : "") : t[t.Length - 1];
        }

        public static bool MismoGrupo(string pieza, Block bloque)
        {
            if (bloque?.Code == null || bloque.Id == 0) return false;
            string g = Grupo(pieza), b = Grupo(bloque.Code.Path);
            if (g == "pared") return paredes.Contains(b);
            if (g == "agua") return bloque.LiquidCode == "water";
            return g == b;
        }

        static bool ImportaOrientacion(string pieza) { return pieza.StartsWith("slantedroofing") || orientadas.Contains(Grupo(pieza)); }

        public static bool Vale(string pieza, Block bloque)
        {
            if (EsCopiada(pieza)) return MismoGrupo(pieza, bloque) && !GiroDistinto(pieza, bloque, out _);
            return MismoGrupo(pieza, bloque) && (!ImportaOrientacion(pieza) || Orientacion(pieza) == Orientacion(bloque.Code.Path));
        }

        /// <summary>Código del mismo bloque, con el mismo material, girado como pide el plano; null si no hace falta o no se puede.</summary>
        public static AssetLocation Enderezado(string pieza, Block bloque)
        {
            if (!MismoGrupo(pieza, bloque) || Vale(pieza, bloque) || bloque.EntityClass != null) return null;
            if (EsCopiada(pieza)) return GiroDistinto(pieza, bloque, out string[] bien) ? new AssetLocation(bloque.Code.Domain, string.Join("-", bien)) : null;
            string[] t = bloque.Code.Path.Split('-');
            int i = pieza.StartsWith("slantedroofing") ? t.Length - 2 : t.Length - 1;
            if (i < 1) return null;
            t[i] = Orientacion(pieza);
            return new AssetLocation(bloque.Code.Domain, string.Join("-", t));
        }

        static readonly HashSet<EnumBlockMaterial> terreno = new HashSet<EnumBlockMaterial> { EnumBlockMaterial.Soil, EnumBlockMaterial.Gravel, EnumBlockMaterial.Sand, EnumBlockMaterial.Stone, EnumBlockMaterial.Leaves, EnumBlockMaterial.Ore };

        /// <summary>Terreno o árboles que estorban dentro del edificio. No señala nada construido por el jugador.</summary>
        public static bool Estorba(Block b)
        {
            if (b.Id == 0 || b.Replaceable >= 6000) return false;
            string p = Primera(b.Code.Path);
            if (p == "log") return b.Code.Path.StartsWith("log-grown");
            if (p == "farmland" || p == "packeddirt" || p == "stonepath" || p == "strawbedding" || grupos.ContainsKey(p) || p == "forge" || p == "quern") return false;
            return terreno.Contains(b.BlockMaterial) && (p == "soil" || p == "rock" || p == "gravel" || p == "sand" || p.StartsWith("leaves") || p == "ore" || p == "forestfloor" || p == "peat" || p == "rawclay" || p == "looseboulders");
        }
    }

    public enum Estado { Falta, Hecha, Ocupada, Labrar }

    /// <summary>Compara el plano con el mundo.</summary>
    public class Revision
    {
        public Estado[] Estados;
        public int Capas, CapaActual, Total, Hechas;
        /// <summary>Terreno por quitar en la capa que toca.</summary>
        public List<BlockPos> Estorbos = new List<BlockPos>();
        public Dictionary<string, int[]> Materiales = new Dictionary<string, int[]>();
        public Dictionary<string, string> Ejemplo = new Dictionary<string, string>();
        public bool Completa => Hechas == Total;
        /// <summary>Piezas que faltan por posición; se prepara la primera vez que se pide.</summary>
        public Dictionary<(int, int, int), string> Faltantes;

        /// <summary>Devuelve null si alguna parte de la zona no está cargada.</summary>
        public static Revision Hacer(IWorldAccessor mundo, IBlockAccessor ba, Marcado m)
        {
            Plano plano = m.Forma();
            if (plano == null) return null;
            var r = new Revision { Estados = new Estado[plano.Piezas.Count], Capas = plano.Alto, CapaActual = plano.Alto };
            var ocupadas = new HashSet<(int, int, int)>();
            var pos = new BlockPos(0);
            for (int x = 0; x <= plano.Ancho + 31; x += 32) for (int z = 0; z <= plano.Fondo + 31; z += 32)
                    if (ba.GetChunkAtBlockPos(pos.Set(m.X + Math.Min(x, plano.Ancho), m.Y, m.Z + Math.Min(z, plano.Fondo))) == null) return null;

            for (int i = 0; i < plano.Piezas.Count; i++)
            {
                Pieza p = plano.Piezas[i];
                pos.Set(m.X + p.X, m.Y + p.Y, m.Z + p.Z);
                ocupadas.Add((p.X, p.Y, p.Z));
                string grupo = Reglas.Grupo(p.Codigo);
                Block b = grupo == "agua" ? ba.GetBlock(pos, BlockLayersAccess.Fluid) : ba.GetBlock(pos);
                if (grupo != "agua" && !Reglas.Vale(p.Codigo, b)) b = Copia.Base(mundo, ba, pos, b);
                Estado e;
                if (Reglas.Vale(p.Codigo, b)) e = Estado.Hecha;
                else
                {
                    if (grupo == "agua") b = ba.GetBlock(pos);
                    e = b.Id == 0 || b.Replaceable >= 6000 ? Estado.Falta : grupo == "farmland" && b.Code.Path.StartsWith("soil") ? Estado.Labrar : Estado.Ocupada;
                }
                r.Estados[i] = e;
                if (p.Parte) continue;
                r.Total++;
                if (!r.Materiales.TryGetValue(grupo, out int[] c)) { r.Materiales[grupo] = c = new int[2]; r.Ejemplo[grupo] = p.Codigo; }
                c[0]++;
                if (e == Estado.Hecha) { r.Hechas++; c[1]++; }
                else if (p.Y < r.CapaActual) r.CapaActual = p.Y;
            }
            if (r.CapaActual >= 1 && r.CapaActual < plano.Alto)
                for (int x = 0; x < plano.Ancho; x++) for (int z = 0; z < plano.Fondo; z++)
                        if (!ocupadas.Contains((x, r.CapaActual, z)) && Reglas.Estorba(ba.GetBlock(pos.Set(m.X + x, m.Y + r.CapaActual, m.Z + z)))) r.Estorbos.Add(pos.Copy());
            return r;
        }
    }

    /// <summary>Distribución de la finca entera alrededor del patio; medidas desde la esquina noroeste.</summary>
    public static class Finca
    {
        public const int Ancho = 62, Fondo = 48;
        public static readonly (string id, int x, int z)[] Sitios =
        {
            ("molino", 4, 2), ("casa", 21, 0), ("despensa", 38, 3), ("granero", 49, 0),
            ("herreria", 0, 18), ("patio", 23, 17), ("corral", 38, 16), ("invernadero", 55, 17),
            ("curtiduria", 0, 31), ("cultivos", 16, 31), ("frutales", 32, 31)
        };
    }

    [ProtoContract]
    public class ActivoPacket
    {
        [ProtoMember(1)] public string Plano;
        [ProtoMember(2)] public int X;
        [ProtoMember(3)] public int Y;
        [ProtoMember(4)] public int Z;
        [ProtoMember(5)] public int Giro;
        /// <summary>Contenido del plano cuando es propio: el servidor no tiene el archivo del jugador.</summary>
        [ProtoMember(6)] public byte[] Datos;
    }

    public class PlanosSystem : ModSystem
    {
        const int MaxEnvio = 400 * 1024;
        const string Canal = "planosdefinca", Tecla = "planosdefinca-menu";
        const int ResaltePiezas = 93411, ResalteContornos = 93412, ResalteCopia = 93413;

        // ---------- Servidor: endereza las piezas al colocarlas ----------
        class Activo { public Marcado M; public Dictionary<BlockPos, string> Celdas = new Dictionary<BlockPos, string>(); }
        readonly Dictionary<string, Activo> activos = new Dictionary<string, Activo>();
        ICoreServerAPI sapi;

        public override void Start(ICoreAPI api)
        {
            api.Network.RegisterChannel(Canal).RegisterMessageType<ActivoPacket>().RegisterMessageType<ConstruirPacket>().RegisterMessageType<ConstruidoPacket>();
        }

        public override void AssetsFinalize(ICoreAPI api) { Copia.PrepararGiros(api.World); }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Network.GetChannel(Canal).SetMessageHandler<ActivoPacket>((jugador, p) => FijarActivo(jugador.PlayerUID, p));
            api.Network.GetChannel(Canal).SetMessageHandler<ConstruirPacket>((jugador, p) => api.Network.GetChannel(Canal).SendPacket(Construir(jugador, p), jugador));
            api.Event.PlayerDisconnect += j => { activos.Remove(j.PlayerUID); fotos.Remove(j.PlayerUID); };
            api.Event.DidPlaceBlock += (jugador, anterior, sel, pila) => { if (sel != null) Enderezar(jugador.PlayerUID, sel.Position); };
        }

        /// <summary>El plano que manda un jugador, o null si no se puede usar.</summary>
        Marcado Recibir(ActivoPacket p)
        {
            Plano propio = null;
            if (p.Datos != null && p.Datos.Length > 0)
            {
                if (p.Datos.Length > MaxEnvio) return null;
                try { propio = ArchivoPlano.Descomprimir(p.Datos).Plano("propio", c => sapi.World.GetBlock(new AssetLocation(c)) != null, new List<string>()); }
                catch (Exception e) { sapi.Logger.Warning("[planosdefinca] Plano propio no válido: {0}", e.Message); return null; }
            }
            var m = new Marcado(propio) { Plano = p.Plano ?? "", X = p.X, Y = p.Y, Z = p.Z, Giro = p.Giro };
            return m.Forma() == null ? null : m;
        }

        /// <summary>Lo que había antes de la última construcción de cada jugador.</summary>
        readonly Dictionary<string, Foto> fotos = new Dictionary<string, Foto>();

        /// <summary>Construye de una vez lo que pide un jugador en creativo, o deshace lo último que construyó.</summary>
        public ConstruidoPacket Construir(IServerPlayer jugador, ConstruirPacket p)
        {
            string uid = jugador.PlayerUID;
            System.Func<string, ConstruidoPacket> no = clave => new ConstruidoPacket { Clave = clave, PuedeDeshacer = fotos.ContainsKey(uid) };
            if (jugador.WorldData.CurrentGameMode != EnumGameMode.Creative) return no("construir-creativo");
            if (p.Obras == null || p.Obras.Count == 0)
            {
                if (!fotos.TryGetValue(uid, out Foto vieja)) return no("deshacer-nada");
                fotos.Remove(uid);
                vieja.Restaurar(sapi.World);
                return new ConstruidoPacket { Clave = "deshecho" };
            }
            if (p.Obras.Count > Finca.Sitios.Length) return no("construir-error");

            // Primero se comprueba todo; si algo falla no se toca ningún bloque.
            IBlockAccessor ba = sapi.World.BlockAccessor;
            var obras = new List<(Marcado m, List<BlockPos> zona)>();
            foreach (ActivoPacket o in p.Obras)
            {
                Marcado m = o == null ? null : Recibir(o);
                if (m == null) return no("construir-error");
                List<BlockPos> zona = Constructor.Zona(m);
                foreach (BlockPos pos in zona)
                {
                    if (pos.Y < 1 || pos.Y >= ba.MapSizeY || ba.GetChunkAtBlockPos(pos) == null) return no("construir-lejos");
                    if (sapi.World.Claims.TestAccess(jugador, pos, EnumBlockAccessFlags.BuildOrBreak) != EnumWorldAccessResponse.Granted) return no("construir-ajeno");
                }
                obras.Add((m, zona));
            }
            var estilo = new Estilo();
            if (p.Madera != null) estilo.Madera = p.Madera;
            if (p.Tejado != null) estilo.Tejado = p.Tejado;
            if (p.Pared != null) estilo.Pared = p.Pared;
            if (p.Roca != null) estilo.Roca = p.Roca;

            var ocupado = new HashSet<BlockPos>(obras.SelectMany(o => o.zona));
            List<BlockPos> estorbos = obras.SelectMany(o => Constructor.EstorbosAspas(sapi.World, o.m, estilo)).Distinct()
                .Where(q => !ocupado.Contains(q) && sapi.World.Claims.TestAccess(jugador, q, EnumBlockAccessFlags.BuildOrBreak) == EnumWorldAccessResponse.Granted).ToList();

            var foto = new Foto();
            var r = new ConstruidoPacket { Clave = "construido", PuedeDeshacer = true };
            foreach (BlockPos pos in estorbos) { foto.Guardar(ba, pos); r.Quitados++; }
            foreach (var (m, zona) in obras) foreach (BlockPos pos in zona) { foto.Guardar(ba, pos); if (ba.GetBlock(pos).Id != 0) r.Quitados++; }
            fotos[uid] = foto;
            try
            {
                Constructor.Vaciar(sapi.World, estorbos);
                foreach (var (m, zona) in obras) r.Puestos += Constructor.Levantar(sapi.World, m, estilo, zona);
                foreach (var (m, zona) in obras) if (!Constructor.PonerAspas(sapi.World, m, estilo)) r.AspasCortas = true;
            }
            catch (Exception e)
            {
                sapi.Logger.Error("[planosdefinca] No se pudo terminar la construcción: {0}", e);
                r.Clave = "construir-error";
            }
            return r;
        }

        public void FijarActivo(string uid, ActivoPacket p)
        {
            activos.Remove(uid);
            Marcado m = Recibir(p);
            if (m == null) return;
            var a = new Activo { M = m };
            foreach (Pieza pieza in m.Forma().Piezas) a.Celdas[m.Pos(pieza)] = pieza.Codigo;
            activos[uid] = a;
        }

        public void Enderezar(string uid, BlockPos pos)
        {
            if (!activos.TryGetValue(uid, out Activo a) || !a.Celdas.TryGetValue(pos, out string pieza)) return;
            AssetLocation codigo = Reglas.Enderezado(pieza, sapi.World.BlockAccessor.GetBlock(pos));
            Block bueno = codigo == null ? null : sapi.World.GetBlock(codigo);
            if (bueno != null) sapi.World.BlockAccessor.ExchangeBlock(bueno.Id, pos);
        }

        // ---------- Cliente ----------
        ICoreClientAPI capi;
        public Guardado Datos = new Guardado();
        public Revision Ultima;
        Silueta silueta;
        PanelObra panel;
        DialogoPlanos menu;
        string firmaSilueta = "";
        bool avisadoCompleto;

        /// <summary>Plano que se está colocando y todavía sigue a la mirada.</summary>
        public Marcado Colocando { get; private set; }
        bool colocandoFinca;

        public bool PuedeDeshacer { get; private set; }

        /// <summary>En creativo se construye de una vez, si el servidor también tiene el mod.</summary>
        public bool ConstruyeEntero => capi.World.Player.WorldData.CurrentGameMode == EnumGameMode.Creative && capi.Network.GetChannel(Canal).Connected;

        /// <summary>Manda construir las obras; sin ninguna, deshace la última construcción.</summary>
        public void MandarConstruir(IEnumerable<Marcado> obras)
        {
            Estilo e = Datos.Estilo;
            var p = new ConstruirPacket { Madera = e.Madera, Tejado = e.Tejado, Pared = e.Pared, Roca = e.Roca };
            foreach (Marcado m in obras)
            {
                ActivoPacket a = Paquete(m);
                if (a == null) { capi.ShowChatMessage(Lang.Get("planosdefinca:construir-grande")); return; }
                p.Obras.Add(a);
            }
            capi.Network.GetChannel(Canal).SendPacket(p);
        }

        /// <summary>El plano listo para enviar, o null si es demasiado grande.</summary>
        ActivoPacket Paquete(Marcado m)
        {
            byte[] datos = null;
            if (m.Plano.StartsWith(Biblioteca.Prefijo)) { datos = ArchivoPlano.De(Catalogo.Dame(m.Plano), "").Comprimido(); if (datos.Length > MaxEnvio) return null; }
            return new ActivoPacket { Plano = datos == null ? m.Plano : "", X = m.X, Y = m.Y, Z = m.Z, Giro = m.Giro, Datos = datos };
        }

        public Marcado Actual => Datos.Activo >= 0 && Datos.Activo < Datos.Marcados.Count ? Datos.Marcados[Datos.Activo] : null;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            api.Network.GetChannel(Canal).SetMessageHandler<ConstruidoPacket>(r =>
            {
                PuedeDeshacer = r.PuedeDeshacer;
                capi.ShowChatMessage(Lang.Get("planosdefinca:" + r.Clave, r.Puestos, r.Quitados) + (r.AspasCortas ? " " + Lang.Get("planosdefinca:aspas-cortas") : ""));
            });
            api.Input.RegisterHotKey(Tecla, Lang.Get("planosdefinca:tecla"), GlKeys.I, HotkeyType.GUIOrOtherControls);
            api.Input.SetHotKeyHandler(Tecla, _ => { AlternarMenu(); return true; });
            api.Event.LevelFinalize += AlEntrar;
            api.Event.LeaveWorld += () => silueta?.Dispose();
            api.Event.MouseDown += AlPulsarRaton;
            api.Event.KeyDown += AlPulsarTecla;
        }

        /// <summary>Carpeta de planos propios, la misma para todos los mundos.</summary>
        public string Carpeta;

        public void LeerPropios(bool todo)
        {
            try { Biblioteca.Leer(capi.World, Carpeta, todo); }
            catch (Exception e) { capi.Logger.Warning("[planosdefinca] No se pudo leer {0}: {1}", Carpeta, e.Message); }
        }

        public static string Titulo(string id)
        {
            return id.StartsWith(Biblioteca.Prefijo) ? Biblioteca.Busca(id)?.Nombre ?? id.Substring(Biblioteca.Prefijo.Length) : Lang.Get("planosdefinca:plano-" + id);
        }

        string Archivo => "planosdefinca-" + capi.World.SavegameIdentifier + ".json";

        void AlEntrar()
        {
            try { Datos = capi.LoadModConfig<Guardado>(Archivo) ?? new Guardado(); }
            catch (Exception e) { capi.Logger.Warning("[planosdefinca] No se pudieron leer los planos marcados: {0}", e.Message); Datos = new Guardado(); }
            Copia.PrepararGiros(capi.World);
            Carpeta = capi.GetOrCreateDataPath("PlanosDeFinca");
            LeerPropios(true);
            Marcado activo = Actual;
            Datos.Marcados.RemoveAll(m => Catalogo.Dame(m.Plano) == null);
            Datos.Activo = Datos.Marcados.IndexOf(activo);
            silueta = new Silueta(capi);
            panel = new PanelObra(capi);
            menu = new DialogoPlanos(capi, this);
            capi.Event.RegisterRenderer(silueta, EnumRenderStage.Opaque, "planosdefinca");
            capi.Event.RegisterGameTickListener(_ => Revisar(), 400);
            capi.Event.RegisterGameTickListener(_ => SeguirMirada(), 30);
            capi.Event.RegisterGameTickListener(_ => Senalar(), 150);
            AvisarServidor();
            Contornos();
        }

        public void Guardar()
        {
            capi.StoreModConfig(Datos, Archivo);
        }

        void AvisarServidor()
        {
            Marcado m = Actual;
            var canal = capi.Network.GetChannel(Canal);
            if (!canal.Connected) return;
            canal.SendPacket((m == null ? null : Paquete(m)) ?? new ActivoPacket());
        }

        /// <summary>Tras cualquier cambio en los planos marcados.</summary>
        public void Cambio()
        {
            avisadoCompleto = false;
            firmaSilueta = "";
            Guardar();
            AvisarServidor();
            Contornos();
            Revisar();
        }

        void AlternarMenu()
        {
            if (menu == null) return;
            if (Colocando != null || Copiando != null && Copiando.Paso < 2) { Cancelar(); return; }
            if (menu.IsOpened()) menu.TryClose(); else menu.TryOpen();
        }

        public void Activar(int i) { Datos.Activo = i; Cambio(); }

        public void Quitar(int i)
        {
            if (i < 0 || i >= Datos.Marcados.Count) return;
            Datos.Marcados.RemoveAt(i);
            if (Datos.Activo == i) Datos.Activo = -1; else if (Datos.Activo > i) Datos.Activo--;
            Cambio();
        }

        // ---------- Colocar ----------
        public void EmpezarAColocar(string id)
        {
            if (Copiando != null) Cancelar();
            colocandoFinca = id == "finca";
            Colocando = new Marcado { Plano = colocandoFinca ? "patio" : id };
            firmaSilueta = "";
            menu.TryClose();
            capi.ShowChatMessage(Lang.Get((colocandoFinca ? "planosdefinca:colocar-finca" : "planosdefinca:colocar") + (ConstruyeEntero ? "-creativo" : "")));
        }

        // ---------- Copiar ----------
        public class Seleccion
        {
            /// <summary>0: falta la primera esquina; 1: falta la segunda; 2: caja lista para guardar.</summary>
            public int Paso;
            public BlockPos A, B;
            public Plano Plano;
        }

        public Seleccion Copiando { get; private set; }

        public void EmpezarACopiar()
        {
            Colocando = null;
            Copiando = new Seleccion();
            firmaSilueta = "";
            OcultarTodo();
            menu.TryClose();
            capi.ShowChatMessage(Lang.Get("planosdefinca:copiar"));
        }

        BlockSelection Mirada()
        {
            var ent = capi.World.Player.Entity;
            BlockSelection sel = null; EntitySelection nada = null;
            capi.World.RayTraceForSelection(ent.Pos.XYZ.Add(ent.LocalEyePos), ent.Pos.Pitch, ent.Pos.Yaw, 60, ref sel, ref nada, (p, b) => b.Replaceable < 6000, e => false);
            return sel;
        }

        void SeguirCopia()
        {
            BlockSelection sel = Mirada();
            if (Copiando.Paso == 1 && sel != null) { Copiando.B = sel.Position.Copy(); MarcoCopia(); }
            string medida = Copiando.Paso == 1 && Copiando.B != null ? "\n" + Lang.Get("planosdefinca:panel-medida", Math.Abs(Copiando.B.X - Copiando.A.X) + 1, Math.Abs(Copiando.B.Z - Copiando.A.Z) + 1) : "";
            panel.Mostrar(Lang.Get("planosdefinca:panel-copiar-" + (Copiando.Paso + 1)) + medida);
        }

        void PulsarCopia()
        {
            BlockSelection sel = Mirada();
            if (sel == null) return;
            Seleccion s = Copiando;
            if (s.Paso == 0) { s.A = sel.Position.Copy(); s.Paso = 1; return; }
            BlockPos a = s.A, b = sel.Position;
            if (Math.Abs(a.X - b.X) >= Copia.MaxLado || Math.Abs(a.Z - b.Z) >= Copia.MaxLado) { capi.ShowChatMessage(Lang.Get("planosdefinca:copiar-grande", Copia.MaxLado)); return; }
            s.A = new BlockPos(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z), 0);
            s.B = new BlockPos(Math.Max(a.X, b.X), 0, Math.Max(a.Z, b.Z), 0);
            s.B.Y = Copia.Techo(capi.World, capi.World.BlockAccessor, s.A.X, s.A.Y, s.A.Z, s.B.X, s.B.Z);
            s.Paso = 2;
            panel.Mostrar(null);
            Recopiar();
            menu.Abrir("copiar");
        }

        /// <summary>Vuelve a leer la caja marcada; se llama también al cambiar su piso o su techo.</summary>
        public void Recopiar()
        {
            Seleccion s = Copiando;
            s.Plano = Copia.Extraer(capi.World, capi.World.BlockAccessor, s.A.X, s.A.Y, s.A.Z, s.B.X, s.B.Y, s.B.Z);
            MarcoCopia();
        }

        public void AjustarCopia(int piso, int techo)
        {
            int a = Copiando.A.Y + piso, b = Copiando.B.Y + techo;
            if (a < 1 || b >= capi.World.BlockAccessor.MapSizeY || a > b || b - a >= Copia.MaxLado) return;
            Copiando.A.Y = a; Copiando.B.Y = b;
            Recopiar();
        }

        public string GuardarCopia(string nombre)
        {
            string id;
            try { id = Biblioteca.Guardar(capi.World, Carpeta, Copiando.Plano, nombre); }
            catch (Exception e)
            {
                capi.Logger.Warning("[planosdefinca] No se pudo guardar el plano: {0}", e.Message);
                capi.ShowChatMessage(Lang.Get("planosdefinca:copiar-error"));
                return null;
            }
            capi.ShowChatMessage(Lang.Get("planosdefinca:copiar-guardado", Titulo(id)));
            Cancelar();
            return id;
        }

        public void CancelarCopia() { Cancelar(); }

        public void QuitarPropio(Biblioteca.Entrada e)
        {
            try { Biblioteca.Quitar(capi.World, Carpeta, e); }
            catch (Exception x) { capi.Logger.Warning("[planosdefinca] No se pudo quitar el plano: {0}", x.Message); capi.ShowChatMessage(Lang.Get("planosdefinca:copiar-error")); return; }
            Marcado activo = Actual;
            if (Datos.Marcados.RemoveAll(m => m.Plano == e.Id) == 0) return;
            Datos.Activo = Datos.Marcados.IndexOf(activo);
            Cambio();
        }

        /// <summary>Aristas de la caja que se está copiando.</summary>
        void MarcoCopia()
        {
            var pos = new List<BlockPos>(); var col = new List<int>();
            Seleccion s = Copiando;
            if (s?.A != null && s.B != null)
            {
                int x0 = Math.Min(s.A.X, s.B.X), x1 = Math.Max(s.A.X, s.B.X), z0 = Math.Min(s.A.Z, s.B.Z), z1 = Math.Max(s.A.Z, s.B.Z);
                int y0 = Math.Min(s.A.Y, s.B.Y), y1 = s.Paso == 2 ? s.B.Y : y0;
                x1 = Math.Min(x1, x0 + Copia.MaxLado - 1); z1 = Math.Min(z1, z0 + Copia.MaxLado - 1);
                int azul = ColorUtil.ToRgba(90, 240, 170, 70);
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                        {
                            int bordes = (x == x0 || x == x1 ? 1 : 0) + (y == y0 || y == y1 ? 1 : 0) + (z == z0 || z == z1 ? 1 : 0);
                            if (bordes >= 2) { pos.Add(new BlockPos(x, y, z, 0)); col.Add(azul); }
                        }
            }
            capi.World.HighlightBlocks(capi.World.Player, ResalteCopia, pos, col, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary, 1f);
        }

        void Cancelar()
        {
            Colocando = null;
            Copiando = null;
            MarcoCopia();
            firmaSilueta = "";
            Contornos();
            Revisar();
        }

        void SeguirMirada()
        {
            if (Copiando != null && Copiando.Paso < 2) { SeguirCopia(); return; }
            if (Colocando == null) return;
            BlockSelection sel = Mirada();
            if (sel == null) return;
            Plano f = Colocando.Forma();
            int x = sel.Position.X - f.Ancho / 2, z = sel.Position.Z - f.Fondo / 2;
            if (colocandoFinca)
            {
                var patio = Finca.Sitios.First(s => s.id == "patio");
                Colocando.Giro = 0;
                if (x != Colocando.X || z != Colocando.Z) { Colocando.X = x; Colocando.Z = z; Contornos(ConstruirFinca(x - patio.x, z - patio.z)); }
            }
            Colocando.X = x; Colocando.Y = sel.Position.Y; Colocando.Z = z;
            string firma = "colocando" + Colocando.Plano + Colocando.Giro;
            if (firma != firmaSilueta) { firmaSilueta = firma; silueta.Rehacer(f, Datos.Estilo, i => true); }
            silueta.Mover(Colocando);
            panel.Mostrar(Titulo(colocandoFinca ? "finca" : Colocando.Plano) + "\n" + Lang.Get((colocandoFinca ? "planosdefinca:panel-colocar-finca" : "planosdefinca:panel-colocar") + (ConstruyeEntero ? "-creativo" : "")));
        }

        public List<Marcado> ConstruirFinca(int x0, int z0)
        {
            var l = new List<Marcado>();
            foreach (var s in Finca.Sitios)
            {
                Plano p = Catalogo.Dame(s.id);
                var m = new Marcado { Plano = s.id, X = x0 + s.x, Z = z0 + s.z };
                var alturas = new List<int>();
                for (int i = 0; i <= 2; i++) for (int j = 0; j <= 2; j++) alturas.Add(Suelo(m.X + i * (p.Ancho - 1) / 2, m.Z + j * (p.Fondo - 1) / 2));
                alturas.Sort();
                m.Y = alturas[alturas.Count / 2];
                l.Add(m);
            }
            return l;
        }

        /// <summary>Altura del suelo sin contar árboles ni plantas.</summary>
        int Suelo(int x, int z)
        {
            var ba = capi.World.BlockAccessor;
            var pos = new BlockPos(x, 0, z, 0);
            for (pos.Y = ba.GetRainMapHeightAt(pos); pos.Y > 1; pos.Y--)
            {
                Block b = ba.GetBlock(pos);
                if (b.Id != 0 && b.SideSolid[BlockFacing.UP.Index] && b.BlockMaterial != EnumBlockMaterial.Leaves && b.BlockMaterial != EnumBlockMaterial.Wood && b.BlockMaterial != EnumBlockMaterial.Plant) break;
            }
            return pos.Y;
        }

        void AlPulsarRaton(MouseEvent e)
        {
            if (e.Handled || !capi.Input.MouseGrabbed) return;
            if (Copiando != null && Copiando.Paso < 2)
            {
                if (e.Button != EnumMouseButton.Left) return;
                e.Handled = true;
                PulsarCopia();
                return;
            }
            if (Colocando == null) return;
            if (e.Button == EnumMouseButton.Right)
            {
                e.Handled = true;
                if (!colocandoFinca) Colocando.Giro = (Colocando.Giro + 1) % 4;
            }
            else if (e.Button == EnumMouseButton.Left)
            {
                e.Handled = true;
                if (Colocando.Y == 0) return;
                if (ConstruyeEntero)
                {
                    var patio = Finca.Sitios.First(s => s.id == "patio");
                    MandarConstruir(colocandoFinca ? ConstruirFinca(Colocando.X - patio.x, Colocando.Z - patio.z) : new List<Marcado> { Colocando });
                    Cancelar();
                    return;
                }
                if (colocandoFinca)
                {
                    var patio = Finca.Sitios.First(s => s.id == "patio");
                    Datos.Marcados.AddRange(ConstruirFinca(Colocando.X - patio.x, Colocando.Z - patio.z));
                    Datos.Activo = Datos.Marcados.FindLastIndex(m => m.Plano == "casa");
                }
                else
                {
                    Datos.Marcados.Add(Colocando);
                    Datos.Activo = Datos.Marcados.Count - 1;
                }
                Colocando = null;
                Cambio();
                capi.ShowChatMessage(Lang.Get(colocandoFinca ? "planosdefinca:marcada-finca" : "planosdefinca:marcado"));
            }
        }

        void AlPulsarTecla(KeyEvent e)
        {
            if (Colocando == null && (Copiando == null || Copiando.Paso == 2) || e.KeyCode != (int)GlKeys.Escape) return;
            e.Handled = true;
            Cancelar();
        }

        // ---------- Seguimiento de la obra ----------
        void Revisar()
        {
            if (Colocando != null || Copiando != null || silueta == null) return;
            Marcado m = Actual;
            Ultima = null;
            if (m != null)
            {
                Plano f = m.Forma();
                Vec3d yo = capi.World.Player.Entity.Pos.XYZ;
                double dx = m.X + f.Ancho / 2.0 - yo.X, dz = m.Z + f.Fondo / 2.0 - yo.Z;
                if (dx * dx + dz * dz < 96 * 96) Ultima = Revision.Hacer(capi.World, capi.World.BlockAccessor, m);
            }
            if (Ultima == null) { OcultarTodo(); return; }

            Plano plano = m.Forma();
            Revision r = Ultima;
            System.Func<int, bool> visible = i => !Datos.PorCapas || plano.Piezas[i].Y == r.CapaActual;
            var firma = new StringBuilder().Append(m.Plano).Append(m.X).Append(',').Append(m.Y).Append(',').Append(m.Z).Append(m.Giro).Append(Datos.PorCapas).Append(r.CapaActual)
                .Append(Datos.Estilo.Codigo("{m}{t}{p}{r}"));
            foreach (Estado e in r.Estados) firma.Append((int)e);
            foreach (BlockPos p in r.Estorbos) firma.Append(p.X * 31 + p.Z);
            if (firma.ToString() != firmaSilueta)
            {
                firmaSilueta = firma.ToString();
                silueta.Rehacer(plano, Datos.Estilo, i => r.Estados[i] == Estado.Falta && visible(i));
                var pos = new List<BlockPos>(); var col = new List<int>();
                int rojo = ColorUtil.ToRgba(90, 40, 40, 230), ambar = ColorUtil.ToRgba(80, 40, 170, 240), verde = ColorUtil.ToRgba(70, 90, 200, 90);
                for (int i = 0; i < r.Estados.Length; i++)
                    if (visible(i) && (r.Estados[i] == Estado.Ocupada || r.Estados[i] == Estado.Labrar)) { pos.Add(m.Pos(plano.Piezas[i])); col.Add(r.Estados[i] == Estado.Labrar ? verde : ambar); }
                foreach (BlockPos p in r.Estorbos) { pos.Add(p); col.Add(rojo); }
                capi.World.HighlightBlocks(capi.World.Player, ResaltePiezas, pos, col, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary, 1f);
            }
            silueta.Mover(m);
            if (r.Completa && !avisadoCompleto) { avisadoCompleto = true; capi.ShowChatMessage(Lang.Get("planosdefinca:terminado", Titulo(m.Plano))); }
            menu?.AlRevisar();
        }

        void OcultarTodo()
        {
            if (firmaSilueta == "nada") return;
            firmaSilueta = "nada";
            silueta.Vaciar();
            panel.Mostrar(null);
            capi.World.HighlightBlocks(capi.World.Player, ResaltePiezas, new List<BlockPos>(), new List<int>(), EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary, 1f);
        }

        /// <summary>Marco en el suelo de cada plano marcado, para ver la distribución sin tenerlos activos.</summary>
        void Contornos(List<Marcado> otros = null)
        {
            var pos = new List<BlockPos>(); var col = new List<int>();
            var lista = otros ?? Datos.Marcados;
            for (int i = 0; i < lista.Count; i++)
            {
                Marcado m = lista[i]; Plano f = m.Forma();
                int c = otros == null && i == Datos.Activo ? ColorUtil.ToRgba(60, 90, 220, 120) : ColorUtil.ToRgba(60, 220, 170, 90);
                for (int x = 0; x < f.Ancho; x++) for (int z = 0; z < f.Fondo; z++)
                        if (x == 0 || z == 0 || x == f.Ancho - 1 || z == f.Fondo - 1) { pos.Add(new BlockPos(m.X + x, m.Y, m.Z + z, 0)); col.Add(c); }
            }
            capi.World.HighlightBlocks(capi.World.Player, ResalteContornos, pos, col, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Arbitrary, 1f);
        }

        /// <summary>Panel de la obra: capa, avance, lo que falta en la capa y la pieza a la que se mira.</summary>
        void Senalar()
        {
            Marcado m = Actual; Revision r = Ultima;
            if (Colocando != null || Copiando != null || m == null || r == null) return;
            Plano f = m.Forma();
            var t = new StringBuilder(Titulo(m.Plano));
            if (r.Completa) { panel.Mostrar(t.Append('\n').Append(Lang.Get("planosdefinca:panel-completo")).ToString()); return; }
            t.Append('\n').Append(Lang.Get("planosdefinca:panel-avance", r.CapaActual + 1, r.Capas, r.Hechas * 100 / Math.Max(1, r.Total)));
            var faltan = new Dictionary<string, int>(); var ejemplos = new Dictionary<string, string>(); int quitar = r.Estorbos.Count;
            for (int i = 0; i < f.Piezas.Count; i++)
            {
                Pieza p = f.Piezas[i];
                if (p.Y != r.CapaActual || p.Parte || r.Estados[i] == Estado.Hecha) continue;
                string g = Reglas.Grupo(p.Codigo);
                faltan[g] = (faltan.TryGetValue(g, out int n) ? n : 0) + 1;
                ejemplos[g] = p.Codigo;
                if (r.Estados[i] == Estado.Ocupada) quitar++;
            }
            foreach (var k in faltan.OrderByDescending(k => k.Value).Take(5)) t.Append("\n  ").Append(k.Value).Append(" × ").Append(Nombre(capi, ejemplos[k.Key]));
            if (faltan.Count > 5) t.Append("\n  …");
            if (quitar > 0) t.Append('\n').Append(Lang.Get("planosdefinca:panel-quitar", quitar));
            string mirada = PiezaMirada(m, f, r);
            if (mirada != null) t.Append("\n\n").Append(Lang.Get("planosdefinca:panel-aqui", mirada));
            panel.Mostrar(t.ToString());
        }

        string PiezaMirada(Marcado m, Plano f, Revision r)
        {
            var falta = r.Faltantes;
            if (falta == null) falta = r.Faltantes = new Dictionary<(int, int, int), string>();
            if (falta.Count == 0) for (int i = 0; i < f.Piezas.Count; i++)
                if (r.Estados[i] == Estado.Falta && (!Datos.PorCapas || f.Piezas[i].Y == r.CapaActual)) falta[(m.X + f.Piezas[i].X, m.Y + f.Piezas[i].Y, m.Z + f.Piezas[i].Z)] = f.Piezas[i].Codigo;
            var ent = capi.World.Player.Entity;
            Vec3d ojo = ent.Pos.XYZ.Add(ent.LocalEyePos);
            Vec3f d = ent.Pos.GetViewVector();
            double fin = 6;
            BlockSelection sel = capi.World.Player.CurrentBlockSelection;
            if (sel != null) fin = Math.Min(fin, sel.FullPosition.DistanceTo(ojo) + 0.05);
            for (double k = 0.3; k < fin; k += 0.1)
                if (falta.TryGetValue(((int)Math.Floor(ojo.X + d.X * k), (int)Math.Floor(ojo.Y + d.Y * k), (int)Math.Floor(ojo.Z + d.Z * k)), out string codigo)) return Nombre(capi, codigo);
            return null;
        }

        /// <summary>Nombre del grupo de una pieza; si es un bloque sin nombre propio en el mod, el que le da el juego.</summary>
        public static string Nombre(ICoreClientAPI capi, string pieza)
        {
            string clave = "planosdefinca:pieza-" + Reglas.Grupo(pieza);
            if (Lang.HasTranslation(clave, false, false)) return Lang.Get(clave);
            Block b = capi.World.GetBlock(new AssetLocation(pieza));
            return b == null ? pieza : new ItemStack(b).GetName();
        }

        /// <summary>Cuántas unidades útiles para un grupo lleva encima el jugador.</summary>
        public int Llevo(string ejemplo)
        {
            int n = 0;
            foreach (string nombre in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
            {
                IInventory inv = capi.World.Player.InventoryManager.GetOwnInventory(nombre);
                if (inv == null) continue;
                foreach (ItemSlot s in inv) if (s?.Itemstack?.Block != null && Reglas.MismoGrupo(ejemplo, s.Itemstack.Block)) n += s.StackSize;
            }
            return n;
        }

        public override void Dispose()
        {
            silueta?.Dispose();
        }
    }

    /// <summary>Dibuja las piezas que faltan, algo más pequeñas y translúcidas.</summary>
    public class Silueta : IRenderer
    {
        readonly ICoreClientAPI capi;
        readonly Matrixf matriz = new Matrixf();
        MultiTextureMeshRef malla;
        BlockPos origen = new BlockPos(0);

        public Silueta(ICoreClientAPI capi) { this.capi = capi; }

        public double RenderOrder => 0.85;
        public int RenderRange => 999;

        public void Mover(Marcado m) { origen = new BlockPos(m.X, m.Y, m.Z, 0); }

        public void Vaciar() { malla?.Dispose(); malla = null; }

        public void Rehacer(Plano plano, Estilo estilo, System.Func<int, bool> cuales)
        {
            Vaciar();
            MeshData total = null;
            var centro = new Vec3f(0.5f, 0.5f, 0.5f);
            for (int i = 0; i < plano.Piezas.Count; i++)
            {
                if (!cuales(i)) continue;
                Pieza p = plano.Piezas[i];
                MeshData una = Malla(p.Codigo.EndsWith("water-still-7") ? "glass-blue" : estilo.Codigo(p.Codigo));
                if (una == null) continue;
                una = una.Clone();
                int giro = p.Giro;
                // Un cofre copiado guarda su giro completo; la malla del bloque ya trae el suyo y se descuenta.
                Block cofre = p.PorGiro ? capi.World.GetBlock(new AssetLocation(p.Codigo)) : null;
                if (cofre?.EntityClass == "GenericTypedContainer") giro -= (int)cofre.Shape.rotateY;
                if (giro != 0) una.Rotate(centro, 0, giro * GameMath.DEG2RAD, 0);
                una.Scale(centro, 0.94f, 0.94f, 0.94f);
                una.Translate(p.X, p.Y, p.Z);
                if (total == null) total = una; else total.AddMeshData(una);
            }
            if (total != null) malla = capi.Render.UploadMultiTextureMesh(total);
        }

        MeshData Malla(string codigo)
        {
            foreach (string c in new[] { codigo, "planks-oak-ns" })
            {
                Block b = capi.World.GetBlock(new AssetLocation(c));
                if (b == null || b.Id == 0) continue;
                MeshData m = capi.TesselatorManager.GetDefaultBlockMesh(b);
                if (m != null && m.VerticesCount > 0) return m;
            }
            return null;
        }

        public void OnRenderFrame(float dt, EnumRenderStage etapa)
        {
            if (malla == null) return;
            IRenderAPI r = capi.Render;
            Vec3d cam = capi.World.Player.Entity.CameraPos;
            r.GlToggleBlend(true);
            IStandardShaderProgram s = r.PreparedStandardShader(origen.X, origen.Y + 2, origen.Z);
            s.RgbaTint = new Vec4f(1, 1, 1, 0.62f);
            s.RgbaLightIn = new Vec4f(1, 1, 1, 1);
            s.ExtraGlow = 40;
            s.ModelMatrix = matriz.Identity().Translate(origen.X - cam.X, origen.Y - cam.Y, origen.Z - cam.Z).Values;
            s.ViewMatrix = r.CameraMatrixOriginf;
            s.ProjectionMatrix = r.CurrentProjectionMatrix;
            r.RenderMultiTextureMesh(malla, "tex");
            s.ExtraGlow = 0;
            s.Stop();
        }

        public void Dispose() { Vaciar(); }
    }

    /// <summary>Texto fijo a la izquierda de la pantalla mientras hay una obra activa.</summary>
    public class PanelObra : HudElement
    {
        string texto;

        public PanelObra(ICoreClientAPI capi) : base(capi) { }

        public void Mostrar(string nuevo)
        {
            if (nuevo == texto) return;
            texto = nuevo;
            if (string.IsNullOrEmpty(texto)) { TryClose(); return; }
            int lineas = texto.Split('\n').Length;
            ElementBounds caja = ElementBounds.Fixed(0, 0, 330, lineas * 21 + 6);
            ElementBounds fondo = ElementBounds.Fill.WithFixedPadding(10);
            fondo.BothSizing = ElementSizing.FitToChildren;
            fondo.WithChildren(caja);
            SingleComposer = capi.Gui.CreateCompo("planosdefinca-panel", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.LeftMiddle).WithFixedAlignmentOffset(12, -60))
                .AddGameOverlay(fondo).BeginChildElements(fondo)
                .AddStaticText(texto, CairoFont.WhiteSmallText(), caja)
                .EndChildElements().Compose();
            if (!IsOpened()) TryOpen();
        }

        public override bool Focusable => false;
        public override bool ShouldReceiveKeyboardEvents() { return false; }
        public override bool ShouldReceiveMouseEvents() { return false; }
    }

    /// <summary>Menú con cuatro pestañas: catálogo, obras marcadas, materiales y estilo.</summary>
    public class DialogoPlanos : GuiDialogGeneric
    {
        static readonly string[] Pestanas = { "planos", "mios", "obras", "materiales", "estilo" };
        static readonly string[] Maderas = { "oak", "pine", "birch", "maple", "larch", "acacia", "walnut", "redwood", "baldcypress", "kapok", "aged" };
        static readonly string[] Tejados = { "thatch", "agedthatch", "oak", "pine", "redwood", "walnut", "redclay", "brownclay", "orangeclay", "grayclay", "slate", "sod" };
        static readonly string[] Paredes = { "daub-brownlight-normal", "daub-tan-normal", "daub-yellow-normal", "daub-ash-normal", "plaster-plain", "planks-{m}-ud", "cobblestone-{r}", "mudbrick-light" };
        static readonly string[] Rocas = { "granite", "andesite", "basalt", "limestone", "sandstone", "chalk", "slate", "claystone" };

        readonly PlanosSystem sistema;
        string pestana = "planos", elegido = "casa", firma = "", mio, nombre = "";
        int hoja;
        int porQuitar = -1;

        public DialogoPlanos(ICoreClientAPI capi, PlanosSystem sistema) : base(Lang.Get("planosdefinca:titulo"), capi) { this.sistema = sistema; }

        static string T(string clave, params object[] a) { return Lang.Get("planosdefinca:" + clave, a); }

        public override void OnGuiOpened()
        {
            porQuitar = -1;
            if (pestana == "materiales" && sistema.Ultima == null) pestana = "planos";
            if (sistema.Copiando != null) pestana = "copiar"; else if (pestana == "copiar") pestana = "mios";
            sistema.LeerPropios(false);
            Componer();
            base.OnGuiOpened();
        }

        /// <summary>Se rehace fuera del clic que lo pide, para no soltar la ventana que lo está atendiendo.</summary>
        bool Luego(Action antes)
        {
            antes?.Invoke();
            capi.Event.EnqueueMainThreadTask(() => { if (IsOpened()) Componer(); }, "planosdefinca-menu");
            return true;
        }

        public void AlRevisar()
        {
            if (IsOpened() && pestana == "materiales" && Firmar() != firma) Componer();
        }

        string Firmar()
        {
            Revision r = sistema.Ultima;
            return r == null ? "" : string.Join("|", r.Materiales.Select(k => k.Key + k.Value[0] + "," + k.Value[1] + "," + sistema.Llevo(r.Ejemplo[k.Key])));
        }

        void Componer()
        {
            const double ancho = 700;
            ElementBounds fondo = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            fondo.BothSizing = ElementSizing.FitToChildren;
            var hijos = new List<ElementBounds>();
            System.Func<double, double, double, double, ElementBounds> caja = (x, y, w, h) => { var b = ElementBounds.Fixed(x, y, w, h); hijos.Add(b); return b; };
            GuiComposer c = capi.Gui.CreateCompo("planosdefinca-menu", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(fondo).AddDialogTitleBar(DialogTitle, () => TryClose()).BeginChildElements(fondo);
            for (int i = 0; i < Pestanas.Length; i++)
            {
                string p = Pestanas[i];
                c.AddSmallButton((p == pestana ? "• " : "") + T("pestana-" + p), () => Luego(() => { if (pestana == "copiar") sistema.CancelarCopia(); pestana = p; porQuitar = -1; }), caja(i * 141, 34, 136, 28), EnumButtonStyle.Normal);
            }
            switch (pestana)
            {
                case "planos": PaginaPlanos(c, caja); break;
                case "mios": PaginaMios(c, caja, ancho); break;
                case "copiar": PaginaCopiar(c, caja, ancho); break;
                case "obras": PaginaObras(c, caja, ancho); break;
                case "materiales": PaginaMateriales(c, caja, ancho); break;
                default: PaginaEstilo(c, caja, ancho); break;
            }
            fondo.WithChildren(hijos.ToArray());
            SingleComposer = c.EndChildElements().Compose();
            if (pestana == "copiar") SingleComposer.GetTextInput("nombre")?.SetValue(nombre);
        }

        public void Abrir(string cual)
        {
            pestana = cual;
            nombre = "";
            if (IsOpened()) Luego(null); else TryOpen();
        }

        static string Limpio(string texto) { return texto.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); }

        void PaginaMios(GuiComposer c, System.Func<double, double, double, double, ElementBounds> caja, double ancho)
        {
            const int porHoja = 10;
            CairoFont letra = CairoFont.WhiteSmallText();
            var l = Biblioteca.Todas();
            int hojas = Math.Max(1, (l.Count + porHoja - 1) / porHoja);
            hoja = Math.Min(hoja, hojas - 1);
            if (l.All(e => e.Id != mio)) mio = l.FirstOrDefault()?.Id;
            double y = 78;
            foreach (var e in l.Skip(hoja * porHoja).Take(porHoja))
            {
                string id = e.Id;
                c.AddSmallButton((id == mio ? "• " : "") + Corto(e.Nombre), () => Luego(() => { mio = id; porQuitar = -1; }), caja(0, y, 230, 27), EnumButtonStyle.Small);
                y += 32;
            }
            if (hojas > 1)
            {
                c.AddSmallButton("<", () => Luego(() => hoja = Math.Max(0, hoja - 1)), caja(0, 400, 40, 27), EnumButtonStyle.Small);
                c.AddStaticText(hoja + 1 + " / " + hojas, letra, caja(90, 404, 60, 24));
                c.AddSmallButton(">", () => Luego(() => hoja++), caja(190, 400, 40, 27), EnumButtonStyle.Small);
            }
            var u = Biblioteca.Busca(mio);
            var t = new StringBuilder();
            if (u == null) t.Append(T("mios-vacio"));
            else
            {
                t.Append("<strong>").Append(Limpio(u.Nombre)).Append("</strong><br>");
                if (u.Error != null) t.Append(T("mios-error", Limpio(u.Error)));
                else
                {
                    t.Append(T("medidas", u.Plano.Ancho, u.Plano.Fondo, u.Plano.Alto, u.Plano.Piezas.Count(q => !q.Parte)));
                    t.Append("<br><br>").Append(Resumen(u.Plano));
                    if (u.Faltan.Count > 0) t.Append("<br>").Append(T("mios-faltan", u.Faltan.Count, Limpio(string.Join(", ", u.Faltan.Take(4))) + (u.Faltan.Count > 4 ? "…" : "")));
                }
            }
            c.AddRichtext(t.ToString(), letra, caja(250, 80, 450, 300));
            if (u?.Plano != null) c.AddSmallButton(T(sistema.ConstruyeEntero ? "boton-construir" : "boton-colocar"), () => { sistema.EmpezarAColocar(u.Id); return true; }, caja(250, 400, 220, 28), EnumButtonStyle.Normal);
            if (u != null) c.AddSmallButton(T(porQuitar == 0 ? "boton-seguro" : "boton-quitar"), () => Luego(() => { if (porQuitar == 0) { porQuitar = -1; sistema.QuitarPropio(u); } else porQuitar = 0; }), caja(480, 400, 130, 28), EnumButtonStyle.Small);
            c.AddSmallButton(T("boton-copiar"), () => { sistema.EmpezarACopiar(); return true; }, caja(0, 444, 270, 30), EnumButtonStyle.Normal);
            c.AddSmallButton(T("boton-carpeta"), () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(sistema.Carpeta) { UseShellExecute = true }); } catch (Exception) { capi.ShowChatMessage(sistema.Carpeta); } return true; }, caja(280, 444, 200, 30), EnumButtonStyle.Small);
            c.AddSmallButton(T("boton-actualizar"), () => Luego(() => sistema.LeerPropios(false)), caja(490, 444, 210, 30), EnumButtonStyle.Small);
            if (sistema.ConstruyeEntero && sistema.PuedeDeshacer) BotonDeshacer(c, caja(0, 484, 270, 30));
        }

        static string Corto(string s) { return s.Length > 24 ? s.Substring(0, 23) + "…" : s; }

        /// <summary>Los materiales más usados de un plano.</summary>
        string Resumen(Plano p)
        {
            var g = p.Piezas.Where(q => !q.Parte).GroupBy(q => Reglas.Grupo(q.Codigo)).OrderByDescending(k => k.Count()).ToList();
            return string.Join("<br>", g.Take(7).Select(k => k.Count() + " × " + Limpio(PlanosSystem.Nombre(capi, k.First().Codigo)))) + (g.Count > 7 ? "<br>…" : "");
        }

        void PaginaCopiar(GuiComposer c, System.Func<double, double, double, double, ElementBounds> caja, double ancho)
        {
            CairoFont letra = CairoFont.WhiteSmallText();
            Plano p = sistema.Copiando.Plano;
            bool cabe = p != null && p.Piezas.Count <= Copia.MaxPiezas;
            var t = new StringBuilder("<strong>").Append(T("copiar-titulo")).Append("</strong><br>");
            if (p == null) t.Append(T("copiar-nada"));
            else if (!cabe) t.Append(T("copiar-muchas", p.Piezas.Count, Copia.MaxPiezas));
            else t.Append(T("medidas", p.Ancho, p.Fondo, p.Alto, p.Piezas.Count(q => !q.Parte))).Append("<br><br>").Append(Resumen(p)).Append("<br><br>").Append(T("copiar-omite"));
            c.AddRichtext(t.ToString(), letra, caja(0, 78, ancho, 260));
            double x = 0;
            foreach (var (clave, piso, techo) in new[] { ("piso-abajo", -1, 0), ("piso-arriba", 1, 0), ("techo-arriba", 0, 1), ("techo-abajo", 0, -1) })
            {
                c.AddSmallButton(T(clave), () => Luego(() => sistema.AjustarCopia(piso, techo)), caja(x, 346, 170, 27), EnumButtonStyle.Small);
                x += 176;
            }
            c.AddStaticText(T("copiar-nombre"), letra, caja(0, 393, 80, 25));
            c.AddTextInput(caja(85, 388, 330, 30), v => nombre = v, CairoFont.WhiteSmallText(), "nombre");
            if (cabe) c.AddSmallButton(T("boton-guardar"), () => Luego(() => { string id = sistema.GuardarCopia(nombre); if (id != null) { mio = id; hoja = 0; pestana = "mios"; } }), caja(430, 388, 130, 30), EnumButtonStyle.Normal);
            c.AddSmallButton(T("boton-cancelar"), () => Luego(() => { sistema.CancelarCopia(); pestana = "mios"; }), caja(570, 388, 130, 30), EnumButtonStyle.Small);
        }

        void BotonDeshacer(GuiComposer c, ElementBounds donde)
        {
            if (sistema.ConstruyeEntero && sistema.PuedeDeshacer) c.AddSmallButton(T("boton-deshacer"), () => { sistema.MandarConstruir(new Marcado[0]); return TryClose(); }, donde, EnumButtonStyle.Small);
        }

        void PaginaPlanos(GuiComposer c, System.Func<double, double, double, double, ElementBounds> caja)
        {
            double y = 78;
            foreach (string id in new[] { "finca" }.Concat(Catalogo.Ids))
            {
                string este = id;
                c.AddSmallButton((id == elegido ? "• " : "") + T("plano-" + id), () => Luego(() => elegido = este), caja(0, y, 230, 27), EnumButtonStyle.Small);
                y += 32;
            }
            var t = new StringBuilder();
            t.Append("<strong>").Append(T("plano-" + elegido)).Append("</strong><br>");
            if (elegido == "finca") t.Append(T("medidas-finca", Finca.Ancho, Finca.Fondo));
            else { Plano p = Catalogo.Dame(elegido); t.Append(T("medidas", p.Ancho, p.Fondo, p.Alto, p.Piezas.Count(q => !q.Parte))); }
            t.Append("<br><br>").Append(T("desc-" + elegido));
            c.AddRichtext(t.ToString(), CairoFont.WhiteSmallText(), caja(250, 80, 450, 330));
            c.AddSmallButton(T(sistema.ConstruyeEntero ? "boton-construir" : "boton-colocar"), () => { sistema.EmpezarAColocar(elegido); return true; }, caja(250, 428, 220, 30), EnumButtonStyle.Normal);
            BotonDeshacer(c, caja(480, 428, 220, 30));
        }

        void PaginaObras(GuiComposer c, System.Func<double, double, double, double, ElementBounds> caja, double ancho)
        {
            CairoFont letra = CairoFont.WhiteSmallText();
            var l = sistema.Datos.Marcados;
            double y = 78;
            if (l.Count == 0) { c.AddStaticText(T("obras-vacio"), letra, caja(0, y, ancho, 50)); return; }
            Vec3d yo = capi.World.Player.Entity.Pos.XYZ;
            // Las más cercanas primero; caben catorce en pantalla.
            foreach (int i in Enumerable.Range(0, l.Count).OrderBy(k => k == sistema.Datos.Activo ? -1 : Dist(l[k], yo)).Take(14))
            {
                int n = i;
                c.AddSmallButton((i == sistema.Datos.Activo ? "• " : "") + Corto(PlanosSystem.Titulo(l[i].Plano)), () => Luego(() => sistema.Activar(n)), caja(0, y, 260, 27), EnumButtonStyle.Small);
                c.AddStaticText(T("distancia", (int)Dist(l[i], yo)), letra, caja(275, y + 4, 120, 24));
                c.AddSmallButton(T(porQuitar == i ? "boton-seguro" : "boton-quitar"), () => Luego(() => { if (porQuitar == n) { porQuitar = -1; sistema.Quitar(n); } else porQuitar = n; }), caja(410, y, 130, 27), EnumButtonStyle.Small);
                y += 31;
            }
            Marcado m = sistema.Actual;
            if (m == null) return;
            y += 10;
            c.AddStaticText(T("mover", PlanosSystem.Titulo(m.Plano)), letra, caja(0, y, ancho, 24)); y += 28;
            double x = 0;
            foreach (var (clave, dx, dy, dz) in new[] { ("norte", 0, 0, -1), ("sur", 0, 0, 1), ("oeste", -1, 0, 0), ("este", 1, 0, 0), ("arriba", 0, 1, 0), ("abajo", 0, -1, 0) })
            {
                c.AddSmallButton(T("mover-" + clave), () => { m.X += dx; m.Y += dy; m.Z += dz; sistema.Cambio(); return true; }, caja(x, y, 84, 27), EnumButtonStyle.Small);
                x += 88;
            }
            c.AddSmallButton(T("girar"), () => { m.Giro = (m.Giro + 1) % 4; sistema.Cambio(); return true; }, caja(x, y, 84, 27), EnumButtonStyle.Small);
            y += 36;
            c.AddSmallButton(T(sistema.Datos.PorCapas ? "ver-todo" : "ver-capas"), () => Luego(() => { sistema.Datos.PorCapas = !sistema.Datos.PorCapas; sistema.Cambio(); }), caja(0, y, 260, 27), EnumButtonStyle.Small);
            c.AddSmallButton(T("ocultar"), () => Luego(() => sistema.Activar(-1)), caja(270, y, 260, 27), EnumButtonStyle.Small);
        }

        static double Dist(Marcado m, Vec3d yo)
        {
            Plano f = m.Forma();
            double dx = m.X + f.Ancho / 2.0 - yo.X, dz = m.Z + f.Fondo / 2.0 - yo.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        void PaginaMateriales(GuiComposer c, System.Func<double, double, double, double, ElementBounds> caja, double ancho)
        {
            Revision r = sistema.Ultima;
            CairoFont letra = CairoFont.WhiteSmallText();
            firma = Firmar();
            if (r == null) { c.AddStaticText(T("materiales-vacio"), letra, caja(0, 78, ancho, 50)); return; }
            c.AddStaticText(T("materiales-titulo", PlanosSystem.Titulo(sistema.Actual.Plano), r.Hechas, r.Total), letra, caja(0, 76, ancho, 24));
            var filas = r.Materiales.OrderBy(k => k.Value[0] == k.Value[1]).ThenByDescending(k => k.Value[0] - k.Value[1]).Take(44).ToList();
            int mitad = Math.Max(14, (filas.Count + 1) / 2);
            for (int col = 0; col < 2; col++)
            {
                var t = new StringBuilder();
                foreach (var k in filas.Skip(col * mitad).Take(mitad))
                {
                    int falta = k.Value[0] - k.Value[1];
                    string nombre = Limpio(PlanosSystem.Nombre(capi, r.Ejemplo[k.Key]));
                    t.Append(Enlace(r.Ejemplo[k.Key], nombre)).Append(": ");
                    t.Append(falta == 0 ? "<font color=\"#8fd68f\">" + T("material-listo") + "</font>" : T("material-falta", falta, sistema.Llevo(r.Ejemplo[k.Key]))).Append("<br>");
                }
                if (t.Length > 0) c.AddRichtext(t.ToString(), letra, caja(col * 355, 106, 345, mitad * 24));
            }
            c.AddStaticText(T("materiales-pie"), CairoFont.WhiteDetailText(), caja(0, 112 + mitad * 24, ancho, 40));
        }

        /// <summary>Enlace a la página del manual de la pieza, donde está su receta.</summary>
        string Enlace(string plantilla, string nombre)
        {
            string g = Reglas.Grupo(plantilla);
            if (g == "agua" || g == "farmland") return nombre;
            Block b = capi.World.GetBlock(new AssetLocation(sistema.Datos.Estilo.Codigo(plantilla)));
            if (b == null) return nombre;
            ItemStack[] suelta = b.GetDrops(capi.World, new BlockPos(0), null, 1);
            ItemStack pila = suelta != null && suelta.Length == 1 && suelta[0].Block != null ? suelta[0] : new ItemStack(b);
            bool directo = b.EntityClass == null;
            return "<a href=\"handbook" + (directo ? "://block-" + pila.Block.Code.ToShortString() : "search://" + pila.GetName().Replace("\"", "")) + "\">" + nombre + "</a>";
        }

        void PaginaEstilo(GuiComposer c, System.Func<double, double, double, double, ElementBounds> caja, double ancho)
        {
            CairoFont letra = CairoFont.WhiteSmallText();
            Estilo e = sistema.Datos.Estilo;
            c.AddStaticText(T("estilo-texto"), letra, caja(0, 78, ancho, 70));
            double y = 160;
            Action<string, string[], string, Action<string>> fila = (clave, valores, actual, poner) =>
            {
                c.AddStaticText(T("estilo-" + clave), letra, caja(0, y + 5, 200, 25));
                c.AddDropDown(valores, valores.Select(v => T("mat-" + v.Replace("{m}", "x").Replace("{r}", "x"))).ToArray(), Math.Max(0, Array.IndexOf(valores, actual)), (v, s) => { poner(v); sistema.Cambio(); }, caja(210, y, 300, 28), "lista-" + clave);
                y += 42;
            };
            fila("madera", Maderas, e.Madera, v => e.Madera = v);
            fila("pared", Paredes, e.Pared, v => e.Pared = v);
            fila("tejado", Tejados, e.Tejado, v => e.Tejado = v);
            fila("roca", Rocas, e.Roca, v => e.Roca = v);
        }
    }
}