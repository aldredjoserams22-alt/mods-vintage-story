using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace PlanosDeFinca
{
    /// <summary>Forma en que un plano propio se guarda en disco. No depende de ningún mundo: los bloques van por nombre.</summary>
    public class ArchivoPlano
    {
        public int Formato = 1;
        public string Nombre;
        public int Ancho, Fondo, Alto;
        public string[] Codigos;
        /// <summary>Cinco números por pieza: x, y, z, índice en Codigos y giro (más 1000 si es Parte, más 2000 si gira por entidad).</summary>
        public int[] Piezas;

        public static ArchivoPlano De(Plano p, string nombre)
        {
            var codigos = p.Piezas.Select(q => q.Codigo).Distinct().ToList();
            var indice = new Dictionary<string, int>();
            for (int i = 0; i < codigos.Count; i++) indice[codigos[i]] = i;
            var n = new List<int>(p.Piezas.Count * 5);
            foreach (Pieza q in p.Piezas) { n.Add(q.X); n.Add(q.Y); n.Add(q.Z); n.Add(indice[q.Codigo]); n.Add(q.Giro + (q.Parte ? 1000 : 0) + (q.PorGiro ? 2000 : 0)); }
            return new ArchivoPlano { Nombre = nombre, Ancho = p.Ancho, Fondo = p.Fondo, Alto = p.Alto, Codigos = codigos.ToArray(), Piezas = n.ToArray() };
        }

        /// <summary>Reconstruye el plano. Las piezas cuyo bloque no exista en este mundo se dejan fuera y se anotan en faltan.</summary>
        public Plano Plano(string id, System.Func<string, bool> existe, ICollection<string> faltan)
        {
            if (Codigos == null || Piezas == null || Piezas.Length % 5 != 0 || Piezas.Length / 5 > Copia.MaxPiezas) throw new FormatException("contenido incompleto o demasiado grande");
            if (Ancho < 1 || Fondo < 1 || Alto < 1 || Ancho > Copia.MaxLado || Fondo > Copia.MaxLado || Alto > Copia.MaxLado) throw new FormatException("medidas no válidas");
            bool[] vale = Codigos.Select(c => c != null && c.Contains(':') && existe(c)).ToArray();
            var p = new Plano { Id = id, Ancho = Ancho, Fondo = Fondo, Alto = Alto };
            for (int i = 0; i < Piezas.Length; i += 5)
            {
                int c = Piezas[i + 3], g = Piezas[i + 4];
                if (c < 0 || c >= Codigos.Length || g < 0 || Piezas[i] < 0 || Piezas[i + 1] < 0 || Piezas[i + 2] < 0 || Piezas[i] >= Ancho || Piezas[i + 1] >= Alto || Piezas[i + 2] >= Fondo) throw new FormatException("pieza fuera del plano");
                if (!vale[c]) { if (!faltan.Contains(Codigos[c])) faltan.Add(Codigos[c]); continue; }
                p.Piezas.Add(new Pieza { X = Piezas[i], Y = Piezas[i + 1], Z = Piezas[i + 2], Codigo = Codigos[c], Giro = g % 1000, Parte = g / 1000 % 2 == 1, PorGiro = g / 2000 == 1 });
            }
            return p;
        }

        public byte[] Comprimido()
        {
            using (var salida = new MemoryStream())
            {
                using (var z = new GZipStream(salida, CompressionLevel.Fastest, true)) { byte[] b = Encoding.UTF8.GetBytes(JsonUtil.ToString(this)); z.Write(b, 0, b.Length); }
                return salida.ToArray();
            }
        }

        /// <summary>Lee lo que manda un jugador; corta si al descomprimir crece más de lo razonable.</summary>
        public static ArchivoPlano Descomprimir(byte[] datos)
        {
            using (var z = new GZipStream(new MemoryStream(datos), CompressionMode.Decompress)) using (var salida = new MemoryStream())
            {
                var trozo = new byte[8192];
                for (int n; (n = z.Read(trozo, 0, trozo.Length)) > 0;)
                {
                    salida.Write(trozo, 0, n);
                    if (salida.Length > 4 * 1024 * 1024) throw new FormatException("plano demasiado grande");
                }
                return JsonUtil.FromString<ArchivoPlano>(Encoding.UTF8.GetString(salida.ToArray()));
            }
        }
    }

    /// <summary>Convierte construcciones del mundo, o archivos de WorldEdit, en planos.</summary>
    public static class Copia
    {
        public const int MaxLado = 64, MaxPiezas = 20000;

        // Naturaleza, efectos y montones de objetos: no son parte de la construcción.
        static readonly HashSet<string> ajeno = new HashSet<string>((
            "mantle meta multiblock creativeblock creativeglow creativelight slopetestobj vertexeater aquatic coral reefblock reefledge reefstructure seashell bonyremains carcass drycarcass " +
            "wildvine wildvinestatic crop cropprop deadcrop tallgrass tallfern tallplant fern ferntree flower mushroom sapling seaweed aquaticplant waterlily hanginglichen herb bigberrybush smallberrybush " +
            "bamboo bambooleaves leaves leavesbranchy leavesbranchystatic leavesnarrow barrelcactus saguarocactus silvertorchcactus pumpkin snowlayer snowblock looseboulders looseflints looseores loosestones loosestick knappingsurface " +
            "stalagsection meteorite ore rock crackedrock soil forestfloor gravel sand sandwavy peat rawclay muddygravel sludgygravel dirtygravel bonysoil caveart overlay attachingplant decorlore mosslayertinted oxidation paint " +
            "precipitate scribbles symbols transition wallscribbles fire ember spiderweb wildbeehive glowworms locustnest crystal crystallayer saltpeter termitemound boilingwater lava saltwater rapidwater rivulet ice lakeice glacierice packedglacierice " +
            "charcoalpile charcoalpit coalpile firewoodpile ingotpile platepile plankpile peatpile metalpartpile groundstorage curdbundle lootvessel rottenlog devgrowth devastationgrowth devastatedsoil drock " +
            "hotspringbacteria hotspringbacteriasmooth basereturnteleporter corpsereturnteleporter statictranslocator teleporterbase claypot clayform dirtyclaypot").Split(' '));

        static bool Ajeno(string ruta)
        {
            int i = ruta.IndexOf('-');
            return ajeno.Contains(i < 0 ? ruta : ruta.Substring(0, i)) || ruta.StartsWith("log-grown") || ruta.StartsWith("fruittree-") && !ruta.Contains("cutting") && !ruta.Contains("stem");
        }

        /// <summary>Código con el que un bloque entra en el plano, o null si no es construcción.</summary>
        public static string Codigo(IWorldAccessor mundo, Block b)
        {
            if (b?.Code == null || b.Id == 0) return null;
            string ruta = b.Code.Path;
            if (b.IsLiquid() || ruta.StartsWith("water-")) return ruta == "water-still-7" ? "game:water-still-7" : null;
            if (Ajeno(ruta)) return null;
            int i = ruta.LastIndexOf('-');
            if (i > 0 && ruta.Substring(i + 1).StartsWith("snow"))
            {
                var limpio = new AssetLocation(b.Code.Domain, ruta.Substring(0, i) + "-free");
                if (mundo.GetBlock(limpio) != null) return limpio.ToString();
            }
            return b.Code.Domain + ":" + ruta;
        }

        static bool EsParte(string codigo) { return (codigo.Contains(":bed-") || codigo.Contains(":trough-")) && codigo.Contains("-head-"); }

        /// <summary>El bloque del que está hecho uno tallado con cincel; los demás se devuelven tal cual.</summary>
        public static Block Base(IWorldAccessor mundo, IBlockAccessor ba, BlockPos pos, Block b)
        {
            if (!(b is BlockMicroBlock)) return b;
            var e = ba.GetBlockEntity(pos) as BlockEntityMicroBlock;
            if (e?.BlockIds == null || e.BlockIds.Length == 0) return b;
            return mundo.GetBlock(e.GetMajorityMaterialId(null)) ?? b;
        }

        static readonly string[] angulos = { "MeshAngle", "MeshAngleRad", "MeshAngleY", "RotateYRad", "rotateY" };

        /// <summary>Giro guardado en la entidad del bloque (cofres, puertas, estantes…); null si no lleva.</summary>
        static int? GiroDe(BlockEntity e)
        {
            if (e == null || e is BlockEntityMicroBlock) return null;
            const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (object o in new object[] { e }.Concat(e.Behaviors ?? new List<BlockEntityBehavior>()))
                foreach (string n in angulos)
                {
                    object v = null;
                    try { v = o.GetType().GetProperty(n, f)?.GetValue(o) ?? o.GetType().GetField(n, f)?.GetValue(o); } catch (Exception) { }
                    if (v is float r && !float.IsNaN(r)) return (((int)Math.Round(r * GameMath.RAD2DEG) % 360) + 360) % 360;
                }
            return null;
        }

        /// <summary>Lo contrario de GiroDe: pone el giro, en radianes, en la entidad o en uno de sus comportamientos.</summary>
        public static void PonerGiro(object o, float giro)
        {
            const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (string n in angulos)
            {
                PropertyInfo p = o.GetType().GetProperty(n, f);
                if (p != null && p.CanWrite && p.PropertyType == typeof(float)) { p.SetValue(o, giro); return; }
                FieldInfo c = o.GetType().GetField(n, f);
                if (c != null && c.FieldType == typeof(float)) { c.SetValue(o, giro); return; }
            }
        }

        /// <summary>Primera capa sin nada construido por encima del suelo, contando huecos de hasta tres capas.</summary>
        public static int Techo(IWorldAccessor mundo, IBlockAccessor ba, int x0, int y0, int z0, int x1, int z1)
        {
            int ultimo = y0;
            var pos = new BlockPos(0);
            for (int y = y0; y < y0 + MaxLado && y < ba.MapSizeY && y - ultimo <= 4; y++)
                for (int x = x0; x <= x1 && ultimo < y; x++) for (int z = z0; z <= z1; z++)
                        if (Codigo(mundo, ba.GetBlock(pos.Set(x, y, z))) != null) { ultimo = y; break; }
            return ultimo;
        }

        /// <summary>Copia la caja. Recorta los bordes vacíos a los lados, pero no abajo: la capa y0 es el suelo. Null si no hay nada o falta terreno por cargar.</summary>
        public static Plano Extraer(IWorldAccessor mundo, IBlockAccessor ba, int x0, int y0, int z0, int x1, int y1, int z1)
        {
            var p = new Plano();
            var pos = new BlockPos(0);
            for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
                    {
                        pos.Set(x, y, z);
                        if (y == y0 && ba.GetChunkAtBlockPos(pos) == null) return null;
                        Block b = ba.GetBlock(pos);
                        string c = Codigo(mundo, Base(mundo, ba, pos, b));
                        // Un tallado de piedra natural sigue siendo construcción.
                        if (c == null && b is BlockMicroBlock) c = b.Code.ToString();
                        int? giro = null;
                        if (c == null) c = Codigo(mundo, ba.GetBlock(pos, BlockLayersAccess.Fluid));
                        else if (!(b is BlockMicroBlock)) giro = GiroDe(ba.GetBlockEntity(pos));
                        if (c != null) p.Piezas.Add(new Pieza { X = x - x0, Y = y - y0, Z = z - z0, Codigo = c, Giro = giro ?? 0, PorGiro = giro != null, Parte = EsParte(c) });
                    }
            return Ajustar(p);
        }

        static Plano Ajustar(Plano p)
        {
            if (p.Piezas.Count == 0) return null;
            int mx = p.Piezas.Min(q => q.X), mz = p.Piezas.Min(q => q.Z);
            foreach (Pieza q in p.Piezas) { q.X -= mx; q.Z -= mz; }
            p.Ancho = p.Piezas.Max(q => q.X) + 1; p.Fondo = p.Piezas.Max(q => q.Z) + 1; p.Alto = p.Piezas.Max(q => q.Y) + 1;
            return p;
        }

        /// <summary>Lee una construcción exportada con WorldEdit.</summary>
        public static Plano DeEsquema(IWorldAccessor mundo, string json, ICollection<string> faltan)
        {
            var e = JsonUtil.FromString<BlockSchematic>(json);
            if (e?.BlockCodes == null || e.Indices == null || e.BlockIds == null || e.Indices.Count != e.BlockIds.Count) throw new FormatException("no es un archivo de construcción");
            if (e.SizeX > MaxLado || e.SizeY > MaxLado || e.SizeZ > MaxLado) throw new FormatException("mide " + e.SizeX + " × " + e.SizeZ + " × " + e.SizeY + "; el máximo es " + MaxLado + " por lado");
            var codigos = new Dictionary<int, string>();
            foreach (var par in e.BlockCodes)
            {
                Block b = mundo.GetBlock(par.Value);
                if (b != null) codigos[par.Key] = Codigo(mundo, b);
                else if (!Ajeno(par.Value.Path) && !faltan.Contains(par.Value.ToString())) faltan.Add(par.Value.ToString());
            }
            var p = new Plano();
            var celdas = new Dictionary<uint, Pieza>();
            for (int i = 0; i < e.Indices.Count; i++)
            {
                uint n = e.Indices[i];
                if (!codigos.TryGetValue(e.BlockIds[i], out string c) || c == null) continue;
                if (c.StartsWith("game:chiseledblock") || c.StartsWith("game:microblock")) c = BaseDeEsquema(mundo, e, n) ?? c;
                // El agua va en otra capa del archivo: cede el sitio a un bloque sólido.
                if (celdas.ContainsKey(n) && c == "game:water-still-7") continue;
                celdas[n] = new Pieza { X = (int)(n & 1023), Y = (int)(n >> 20 & 1023), Z = (int)(n >> 10 & 1023), Codigo = c, Parte = EsParte(c) };
            }
            p.Piezas.AddRange(celdas.Values.OrderBy(q => q.Y).ThenBy(q => q.Z).ThenBy(q => q.X));
            if (p.Piezas.Count > MaxPiezas) throw new FormatException("tiene demasiadas piezas (" + p.Piezas.Count + ")");
            return Ajustar(p) ?? throw new FormatException("no tiene bloques de construcción que existan en este mundo");
        }

        static string BaseDeEsquema(IWorldAccessor mundo, BlockSchematic e, uint n)
        {
            if (e.BlockEntities == null || !e.BlockEntities.TryGetValue(n, out string datos)) return null;
            try
            {
                int[] ids = (e.DecodeBlockEntityData(datos)["materials"] as IntArrayAttribute)?.value;
                if (ids == null || ids.Length == 0 || !e.BlockCodes.TryGetValue(ids[0], out AssetLocation c)) return null;
                Block b = mundo.GetBlock(c);
                return b == null ? null : Codigo(mundo, b);
            }
            catch (Exception) { return null; }
        }

        static readonly ConcurrentDictionary<string, string> giros = new ConcurrentDictionary<string, string>();

        /// <summary>Hace que los planos propios giren cada bloque como lo gira el juego.</summary>
        public static void PrepararGiros(IWorldAccessor mundo)
        {
            giros.Clear();
            Plano.GirarDelJuego = codigo => giros.GetOrAdd(codigo, c =>
            {
                var sitio = new AssetLocation(c);
                // El juego gira al revés algunas uniones de cerca; estas las gira el propio mod.
                if (sitio.Path.StartsWith("roughhewnfence-") || sitio.Path.StartsWith("woodenfence-"))
                {
                    string cerca = sitio.Domain + ":" + Plano.GirarCodigo(sitio.Path);
                    if (mundo.GetBlock(new AssetLocation(cerca)) != null) return cerca;
                }
                AssetLocation r = null;
                try { r = mundo.GetBlock(sitio)?.GetRotatedBlockCode(90); } catch (Exception) { }
                if (r != null && !r.Equals(sitio) && mundo.GetBlock(r) != null) return r.Domain + ":" + r.Path;
                string otro = sitio.Domain + ":" + Plano.GirarCodigo(sitio.Path);
                return mundo.GetBlock(new AssetLocation(otro)) != null ? otro : c;
            });
        }
    }

    /// <summary>Planos propios. Viven en una carpeta común a todos los mundos.</summary>
    public static class Biblioteca
    {
        public const string Prefijo = "propio:";

        public class Entrada
        {
            public string Id, Archivo, Nombre, Error;
            public Plano Plano;
            public List<string> Faltan = new List<string>();
            public DateTime Fecha;
            public long Tamano;
        }

        static readonly Dictionary<string, Entrada> entradas = new Dictionary<string, Entrada>();

        public static List<Entrada> Todas() { lock (entradas) return entradas.Values.OrderBy(e => e.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList(); }

        public static Entrada Busca(string id) { lock (entradas) return id != null && entradas.TryGetValue(id, out Entrada e) ? e : null; }

        /// <summary>Relee la carpeta. Con todo = true olvida lo leído antes: otro mundo puede tener otros bloques.</summary>
        public static void Leer(IWorldAccessor mundo, string carpeta, bool todo)
        {
            lock (entradas)
            {
                if (todo) entradas.Clear();
                var vistos = new HashSet<string>();
                foreach (FileInfo f in new DirectoryInfo(carpeta).GetFiles("*.json"))
                {
                    string id = Prefijo + f.Name;
                    vistos.Add(id);
                    if (entradas.TryGetValue(id, out Entrada vieja) && vieja.Fecha == f.LastWriteTimeUtc && vieja.Tamano == f.Length) continue;
                    var e = new Entrada { Id = id, Archivo = f.FullName, Nombre = Path.GetFileNameWithoutExtension(f.Name), Fecha = f.LastWriteTimeUtc, Tamano = f.Length };
                    try
                    {
                        if (f.Length > 30 * 1024 * 1024) throw new FormatException("el archivo es demasiado grande");
                        string texto = File.ReadAllText(f.FullName);
                        if (texto.Contains("\"BlockCodes\"")) e.Plano = Copia.DeEsquema(mundo, texto, e.Faltan);
                        else
                        {
                            var a = JsonUtil.FromString<ArchivoPlano>(texto) ?? throw new FormatException("está vacío");
                            e.Plano = a.Plano(id, c => mundo.GetBlock(new AssetLocation(c)) != null, e.Faltan);
                            if (e.Plano.Piezas.Count == 0) throw new FormatException("ninguno de sus bloques existe en este mundo");
                            if (!string.IsNullOrWhiteSpace(a.Nombre)) e.Nombre = a.Nombre;
                        }
                        e.Plano.Id = id;
                    }
                    catch (Exception x) { e.Plano = null; e.Error = x is FormatException ? x.Message : "no se puede leer"; }
                    entradas[id] = e;
                }
                foreach (string id in entradas.Keys.Where(k => !vistos.Contains(k)).ToList()) entradas.Remove(id);
            }
        }

        /// <summary>Guarda sin pisar nunca otro plano. Devuelve el identificador.</summary>
        public static string Guardar(IWorldAccessor mundo, string carpeta, Plano p, string nombre)
        {
            nombre = (nombre ?? "").Trim();
            if (nombre.Length > 40) nombre = nombre.Substring(0, 40).Trim();
            string archivo = new string(nombre.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '.' ? '-' : c).ToArray()).Trim(' ', '-');
            if (archivo == "") archivo = "plano";
            string final = archivo;
            for (int i = 2; File.Exists(Path.Combine(carpeta, final + ".json")); i++) final = archivo + " " + i;
            if (final != archivo) nombre += final.Substring(archivo.Length);
            File.WriteAllText(Path.Combine(carpeta, final + ".json"), JsonUtil.ToString(ArchivoPlano.De(p, nombre)));
            Leer(mundo, carpeta, false);
            return Prefijo + final + ".json";
        }

        /// <summary>No borra el archivo: lo aparta en la subcarpeta «quitados».</summary>
        public static void Quitar(IWorldAccessor mundo, string carpeta, Entrada e)
        {
            string aparte = Directory.CreateDirectory(Path.Combine(carpeta, "quitados")).FullName, nombre = Path.GetFileNameWithoutExtension(e.Archivo), final = nombre;
            for (int i = 2; File.Exists(Path.Combine(aparte, final + ".json")); i++) final = nombre + " " + i;
            File.Move(e.Archivo, Path.Combine(aparte, final + ".json"));
            Leer(mundo, carpeta, false);
        }
    }
}