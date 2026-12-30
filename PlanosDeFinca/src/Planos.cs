using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanosDeFinca
{
    /// <summary>Una pieza del plano. X crece al este, Z al sur; la capa 0 es el propio suelo.</summary>
    public class Pieza
    {
        public int X, Y, Z;
        /// <summary>Código del bloque con comodines: {m} madera, {t} tejado, {p} pared, {r} roca.</summary>
        public string Codigo;
        /// <summary>Segunda mitad de algo que se coloca de una vez (cama, comedero): se dibuja, no se cuenta.</summary>
        public bool Parte;
        /// <summary>Giro del dibujo en grados, para bloques cuya orientación no va en el código (puertas).</summary>
        public int Giro;
        /// <summary>El giro lo lleva la entidad del bloque y no su código: al girar el plano, el código no cambia.</summary>
        public bool PorGiro;
    }

    public class Plano
    {
        public string Id;
        public int Ancho, Fondo, Alto;
        public List<Pieza> Piezas = new List<Pieza>();

        static readonly string[] Lados = { "north", "east", "south", "west" };
        static readonly HashSet<string> Engranes = new HashSet<string> { "en", "nw", "ws", "es", "nu", "nd", "eu", "ed", "su", "sd", "wu", "wd" };

        /// <summary>Copia girada en cuartos de vuelta, en el sentido de las agujas del reloj visto desde arriba.</summary>
        public Plano Girado(int cuartos)
        {
            cuartos = ((cuartos % 4) + 4) % 4;
            Plano p = this;
            for (int i = 0; i < cuartos; i++) p = p.UnCuarto();
            return p;
        }

        Plano UnCuarto()
        {
            var r = new Plano { Id = Id, Ancho = Fondo, Fondo = Ancho, Alto = Alto };
            foreach (Pieza a in Piezas)
            {
                string codigo = a.PorGiro ? a.Codigo : GirarCodigo(a.Codigo);
                // Si el código ya cambia de lado, el dibujo sale girado; girarlo otra vez lo dejaría mal.
                r.Piezas.Add(new Pieza { X = Fondo - 1 - a.Z, Y = a.Y, Z = a.X, Codigo = codigo, Parte = a.Parte, PorGiro = a.PorGiro, Giro = codigo == a.Codigo ? (a.Giro + 270) % 360 : a.Giro });
            }
            return r;
        }

        public static System.Func<string, string> GirarDelJuego;

        public static string GirarCodigo(string codigo)
        {
            // Los planos propios llevan el código completo, con dominio: los gira el juego.
            if (codigo.Contains(':')) return GirarDelJuego == null ? codigo : GirarDelJuego(codigo);
            string[] t = codigo.Split('-');
            bool cerca = t[0] == "woodenfence" || t[0] == "roughhewnfence";
            bool porton = t[0].EndsWith("fencegate");
            for (int i = 1; i < t.Length; i++)
            {
                int l = Array.IndexOf(Lados, t[i]);
                if (l >= 0) t[i] = Lados[(l + 1) % 4];
                else if (t[i] == "ns") t[i] = cerca ? "ew" : t[0] == "glasspane" ? "ew" : "we";
                else if (t[i] == "we" || t[i] == "ew") t[i] = "ns";
                else if (porton && i == 2) t[i] = t[i] == "n" ? "w" : "n";
                else if (cerca && i == 2 && t[i] != "empty") t[i] = Ordenar(GirarLetras(t[i]));
                else if (t[0] == "angledgears" && i == 1)
                {
                    string g = GirarLetras(t[i]);
                    t[i] = Engranes.Contains(g) || g.Length < 2 ? g : "" + g[1] + g[0];
                }
            }
            return string.Join("-", t);
        }

        static string GirarLetras(string s)
        {
            const string rueda = "nesw";
            return new string(s.Select(c => rueda.IndexOf(c) < 0 ? c : rueda[(rueda.IndexOf(c) + 1) % 4]).ToArray());
        }

        static string Ordenar(string s)
        {
            return new string("nesw".Where(c => s.IndexOf(c) >= 0).ToArray());
        }
    }

    /// <summary>Herramientas para levantar un plano por partes: muros, tejados, postes.</summary>
    class Obra
    {
        const string Poste = "debarkedlog-{m}-ud", VigaX = "debarkedlog-{m}-we", VigaZ = "debarkedlog-{m}-ns";
        public const string Zocalo = "cobblestone-{r}", Pared = "{p}", Vidrio = "glass-plain", Tabla = "planks-{m}-ns";
        public const string Camino = "stonepathfullblock", Agua = "water-still-7", Tierra = "farmland-dry-medium";

        readonly Dictionary<(int, int, int), Pieza> celdas = new Dictionary<(int, int, int), Pieza>();

        public Obra Pon(int x, int y, int z, string codigo, int giro = 0, bool parte = false)
        {
            celdas[(x, y, z)] = new Pieza { X = x, Y = y, Z = z, Codigo = codigo, Giro = giro, Parte = parte };
            return this;
        }

        public bool Hay(int x, int y, int z) { return celdas.ContainsKey((x, y, z)); }

        public void Quita(int x0, int y0, int z0, int x1, int y1, int z1)
        {
            for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++) celdas.Remove((x, y, z));
        }

        public void Caja(int x0, int y0, int z0, int x1, int y1, int z1, string codigo)
        {
            for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++) Pon(x, y, z, codigo);
        }

        public void Columna(int x, int z, int y0, int y1) { Caja(x, y0, z, x, y1, z, Poste); }
        public void VigaEO(int x0, int x1, int y, int z) { Caja(x0, y, z, x1, y, z, VigaX); }
        public void VigaNS(int x, int y, int z0, int z1) { Caja(x, y, z0, x, y, z1, VigaZ); }

        /// <summary>Cuatro muros: zócalo de piedra, pared, viga arriba y postes donde se indique.</summary>
        public void Muros(int x0, int z0, int x1, int z1, int alto, int[] postesX, int[] postesZ, string pared = Pared, int zocalo = 1)
        {
            for (int y = 1; y < alto; y++)
            {
                string m = y <= zocalo ? Zocalo : pared;
                Caja(x0, y, z0, x1, y, z0, m); Caja(x0, y, z1, x1, y, z1, m);
                Caja(x0, y, z0, x0, y, z1, m); Caja(x1, y, z0, x1, y, z1, m);
            }
            VigaEO(x0, x1, alto, z0); VigaEO(x0, x1, alto, z1);
            VigaNS(x0, alto, z0 + 1, z1 - 1); VigaNS(x1, alto, z0 + 1, z1 - 1);
            foreach (int x in postesX) { Columna(x, z0, 1, alto - 1); Columna(x, z1, 1, alto - 1); }
            foreach (int z in postesZ) { Columna(x0, z, 1, alto - 1); Columna(x1, z, 1, alto - 1); }
            foreach (int x in new[] { x0, x1 }) foreach (int z in new[] { z0, z1 }) Columna(x, z, 1, alto);
        }

        /// <summary>Tejado a dos aguas con la cumbrera de este a oeste. El primer escalón va en la altura y.</summary>
        public void TejadoEO(int x0, int z0, int x1, int z1, int y, string hastial = Pared, bool alero = true)
        {
            int medio = (z1 - z0) / 2, zc = z0 + medio;
            for (int i = 0; i < medio; i++) foreach (int x in new[] { x0, x1 }) Caja(x, y, z0 + i + 1, x, y + i, z1 - i - 1, hastial);
            for (int i = 0; i < medio; i++) foreach (int x in new[] { x0, x1 }) Quita(x, y + i, z0, x, y + i, z0 + i);
            for (int i = 0; i < medio; i++) foreach (int x in new[] { x0, x1 }) Quita(x, y + i, z1 - i, x, y + i, z1);
            for (int i = alero ? -1 : 0; i < medio; i++)
            {
                Caja(x0 - 1, y + i, z0 + i, x1 + 1, y + i, z0 + i, "slantedroofing-{t}-south-free");
                Caja(x0 - 1, y + i, z1 - i, x1 + 1, y + i, z1 - i, "slantedroofing-{t}-north-free");
            }
            Caja(x0 - 1, y + medio, zc, x1 + 1, y + medio, zc, "slantedroofingridge-{t}-we-free");
        }

        /// <summary>Igual que el anterior, con la cumbrera de norte a sur.</summary>
        public void TejadoNS(int x0, int z0, int x1, int z1, int y, string hastial = Pared)
        {
            int medio = (x1 - x0) / 2, xc = x0 + medio;
            for (int i = 0; i < medio; i++) foreach (int z in new[] { z0, z1 }) Caja(x0 + i + 1, y + i, z, x1 - i - 1, y + i, z, hastial);
            for (int i = -1; i < medio; i++)
            {
                Caja(x0 + i, y + i, z0 - 1, x0 + i, y + i, z1 + 1, "slantedroofing-{t}-east-free");
                Caja(x1 - i, y + i, z0 - 1, x1 - i, y + i, z1 + 1, "slantedroofing-{t}-west-free");
            }
            Caja(xc, y + medio, z0 - 1, xc, y + medio, z1 + 1, "slantedroofingridge-{t}-ns-free");
        }

        /// <summary>Tejado a cuatro aguas para una torre cuadrada.</summary>
        public void TejadoTorre(int x0, int z0, int x1, int z1, int y)
        {
            int medio = (x1 - x0) / 2;
            for (int i = -1; i < medio; i++)
            {
                int a = x0 + i, b = x1 - i, c = z0 + i, d = z1 - i, h = y + i;
                Caja(a + 1, h, c, b - 1, h, c, "slantedroofing-{t}-south-free");
                Caja(a + 1, h, d, b - 1, h, d, "slantedroofing-{t}-north-free");
                Caja(a, h, c + 1, a, h, d - 1, "slantedroofing-{t}-east-free");
                Caja(b, h, c + 1, b, h, d - 1, "slantedroofing-{t}-west-free");
                Pon(a, h, c, "slantedroofingcornerouter-{t}-east-free");
                Pon(b, h, c, "slantedroofingcornerouter-{t}-south-free");
                Pon(b, h, d, "slantedroofingcornerouter-{t}-west-free");
                Pon(a, h, d, "slantedroofingcornerouter-{t}-north-free");
            }
            Pon(x0 + medio, y + medio, z0 + medio, "slantedroofingtip-{t}-free");
        }

        public void Cama(int x, int y, int z, int dx, int dz)
        {
            // La cabecera queda en la dirección (dx, dz) desde los pies.
            string lado = dx > 0 ? "west" : dx < 0 ? "east" : dz > 0 ? "north" : "south";
            Pon(x, y, z, "bed-wood-feet-" + lado).Pon(x + dx, y, z + dz, "bed-wood-head-" + lado, 0, true);
        }

        public void Comedero(int x, int y, int z)
        {
            Pon(x, y, z, "trough-genericwood-large-feet-west").Pon(x + 1, y, z, "trough-genericwood-large-head-west", 0, true);
        }

        public void Cercado(int x0, int z0, int x1, int z1)
        {
            Caja(x0, 1, z0, x1, 1, z0, "roughhewnfence"); Caja(x0, 1, z1, x1, 1, z1, "roughhewnfence");
            Caja(x0, 1, z0, x0, 1, z1, "roughhewnfence"); Caja(x1, 1, z0, x1, 1, z1, "roughhewnfence");
        }

        public void Farol(int x, int z)
        {
            Pon(x, 1, z, "woodenfence").Pon(x, 2, z, "woodenfence").Pon(x, 3, z, "lantern-small-up");
        }

        /// <summary>Cierra el plano: une las cercas entre sí y lleva la esquina a (0,0).</summary>
        public Plano Terminar(string id)
        {
            foreach (Pieza p in celdas.Values)
            {
                if (p.Codigo != "woodenfence" && p.Codigo != "roughhewnfence") continue;
                string u = "";
                if (Une(p.X, p.Y, p.Z - 1)) u += "n";
                if (Une(p.X + 1, p.Y, p.Z)) u += "e";
                if (Une(p.X, p.Y, p.Z + 1)) u += "s";
                if (Une(p.X - 1, p.Y, p.Z)) u += "w";
                p.Codigo += "-{m}-" + (u == "" ? "empty" : u) + "-free";
            }
            int mx = celdas.Values.Min(p => p.X), mz = celdas.Values.Min(p => p.Z);
            var plano = new Plano { Id = id };
            foreach (Pieza p in celdas.Values.OrderBy(p => p.Y).ThenBy(p => p.Z).ThenBy(p => p.X)) { p.X -= mx; p.Z -= mz; plano.Piezas.Add(p); }
            plano.Ancho = plano.Piezas.Max(p => p.X) + 1;
            plano.Fondo = plano.Piezas.Max(p => p.Z) + 1;
            plano.Alto = plano.Piezas.Max(p => p.Y) + 1;
            return plano;
        }

        bool Une(int x, int y, int z)
        {
            if (!celdas.TryGetValue((x, y, z), out Pieza p)) return false;
            string c = p.Codigo;
            return c.StartsWith("woodenfence") || c.StartsWith("roughhewnfence") || c.StartsWith("debarkedlog") || c.StartsWith("cobblestone") || c.StartsWith("planks") || c == Pared;
        }
    }

    public static class Catalogo
    {
        public static readonly string[] Ids = { "casa", "despensa", "herreria", "molino", "curtiduria", "granero", "corral", "cultivos", "frutales", "invernadero", "patio" };

        static readonly Dictionary<string, Plano> hechos = new Dictionary<string, Plano>();

        public static Plano Dame(string id)
        {
            if (id == null) return null;
            if (id.StartsWith(Biblioteca.Prefijo)) return Biblioteca.Busca(id)?.Plano;
            // En un mundo de un jugador, cliente y servidor comparten esta clase desde hilos distintos.
            lock (hechos) return Hacer(id);
        }

        static Plano Hacer(string id)
        {
            if (hechos.TryGetValue(id, out Plano p)) return p;
            switch (id)
            {
                case "casa": p = Casa(); break;
                case "despensa": p = Despensa(); break;
                case "herreria": p = Herreria(); break;
                case "molino": p = Molino(); break;
                case "curtiduria": p = Curtiduria(); break;
                case "granero": p = Granero(); break;
                case "corral": p = Corral(); break;
                case "cultivos": p = Cultivos(); break;
                case "frutales": p = Frutales(); break;
                case "invernadero": p = Invernadero(); break;
                case "patio": p = Patio(); break;
                default: return null;
            }
            return hechos[id] = p;
        }

        static Plano Casa()
        {
            var o = new Obra();
            // Ala de la cocina, más baja que la casa.
            o.Caja(0, 0, 7, 4, 0, 11, Obra.Tabla);
            o.Muros(0, 7, 4, 11, 4, new[] { 0, 4 }, new int[0]);
            o.Quita(1, 1, 7, 3, 4, 7);
            o.TejadoNS(0, 8, 4, 11, 5);
            o.Quita(1, 5, 8, 3, 5, 8); o.Quita(2, 6, 8, 2, 6, 8);
            o.Caja(2, 2, 11, 2, 3, 11, Obra.Vidrio);
            o.Caja(0, 2, 9, 0, 3, 9, Obra.Vidrio);
            // Cuerpo principal.
            o.Caja(0, 0, 0, 12, 0, 6, Obra.Tabla);
            o.Muros(0, 0, 12, 6, 5, new[] { 4 }, new[] { 3 });
            o.Columna(8, 0, 1, 4); o.Columna(7, 6, 1, 4); o.Columna(9, 6, 1, 4);
            o.Caja(1, 5, 1, 11, 5, 5, Obra.Tabla);
            o.VigaNS(4, 5, 1, 5); o.VigaNS(8, 5, 1, 5);
            o.TejadoEO(0, 0, 12, 6, 6);
            o.Pon(0, 7, 3, Obra.Vidrio); o.Pon(12, 7, 3, Obra.Vidrio);
            // Encuentro de los dos tejados.
            o.Quita(0, 5, 7, 4, 5, 7);
            o.Pon(-1, 4, 7, "slantedroofing-{t}-east-free").Pon(0, 5, 7, "slantedroofing-{t}-east-free").Pon(1, 6, 7, "slantedroofing-{t}-east-free");
            o.Pon(4, 5, 7, "slantedroofing-{t}-west-free").Pon(3, 6, 7, "slantedroofing-{t}-west-free");
            o.Pon(2, 7, 7, "slantedroofingridge-{t}-ns-free").Pon(2, 7, 6, "slantedroofingridge-{t}-ns-free");
            // Techo de la cocina: con él y la trampilla la planta baja queda cerrada y guarda el calor.
            o.Caja(1, 4, 7, 3, 4, 10, Obra.Tabla);
            // Porche bajo la misma caída del tejado.
            o.Caja(5, 0, 7, 12, 0, 8, Obra.Tabla);
            o.Caja(5, 4, 8, 13, 4, 8, "slantedroofing-{t}-north-free");
            o.Caja(5, 3, 9, 13, 3, 9, "slantedroofing-{t}-north-free");
            foreach (int x in new[] { 6, 10, 12 }) o.Columna(x, 8, 1, 3);
            o.Pon(11, 1, 8, "woodenfence"); o.Pon(12, 1, 7, "woodenfence");
            // Puerta, paso a la cocina y ventanas.
            o.Quita(8, 1, 6, 8, 2, 6);
            o.Pon(8, 1, 6, "door-solid-{m}");
            o.Quita(1, 1, 6, 3, 3, 6);
            foreach (int x in new[] { 2, 6, 10 }) o.Caja(x, 2, 0, x, 3, 0, Obra.Vidrio);
            o.Caja(5, 2, 6, 5, 3, 6, Obra.Vidrio); o.Caja(11, 2, 6, 11, 3, 6, Obra.Vidrio);
            // Hogar de piedra y chimenea.
            o.Caja(12, 1, 2, 12, 3, 4, Obra.Zocalo); o.Caja(13, 1, 2, 13, 3, 4, Obra.Zocalo);
            o.Quita(12, 1, 3, 12, 2, 3); o.Pon(12, 1, 3, "firepit-cold"); o.Pon(12, 0, 3, Obra.Zocalo);
            o.Caja(13, 4, 3, 13, 10, 3, Obra.Zocalo); o.Pon(13, 11, 3, "claybrickchimney-four-red-ns");
            // Escalera a la buhardilla y muebles.
            o.Quita(1, 5, 1, 1, 5, 1);
            for (int y = 1; y <= 5; y++) o.Pon(1, y, 1, "ladder-wood-{m}-north");
            o.Pon(1, 6, 1, "trapdoor-solid-{m}-1");
            o.Cama(11, 1, 1, -1, 0);
            o.Pon(9, 1, 1, "chest-south").Pon(6, 1, 3, "table-normal").Pon(5, 1, 3, "chair-plain", 270).Pon(7, 1, 3, "chair-plain", 90);
            o.Pon(1, 1, 10, "clayoven-east").Pon(3, 1, 10, "storagevessel-red-fired").Pon(3, 1, 9, "storagevessel-red-fired").Pon(1, 1, 8, "barrel");
            o.Pon(3, 4, 3, "lantern-small-down").Pon(9, 4, 3, "lantern-small-down").Pon(10, 2, 7, "torchholder-brass-empty-north");
            return o.Terminar("casa");
        }

        static Plano Despensa()
        {
            // Bodega de piedra: hueco interior de 5x5x3, dentro del límite de 7x7x7 del juego.
            var o = new Obra();
            o.Caja(0, 0, 0, 6, 0, 6, Obra.Zocalo);
            o.Muros(0, 0, 6, 6, 4, new int[0], new int[0], Obra.Zocalo);
            o.Caja(0, 1, 0, 0, 4, 0, Obra.Zocalo); o.Caja(6, 1, 0, 6, 4, 0, Obra.Zocalo); o.Caja(0, 1, 6, 0, 4, 6, Obra.Zocalo); o.Caja(6, 1, 6, 6, 4, 6, Obra.Zocalo);
            o.Caja(0, 4, 0, 6, 4, 6, Obra.Zocalo);
            o.TejadoEO(0, 0, 6, 6, 5, "planks-{m}-ud");
            o.Quita(3, 1, 6, 3, 2, 6);
            o.Pon(3, 1, 6, "door-solid-{m}");
            o.Caja(2, 0, 7, 4, 0, 8, Obra.Camino);
            foreach (int x in new[] { 1, 3, 5 }) o.Pon(x, 1, 1, "storagevessel-red-fired");
            foreach (int z in new[] { 2, 3, 4 }) { o.Pon(1, 1, z, "storagevessel-red-fired"); o.Pon(1, 2, z, "shelf-normal-west"); o.Pon(5, 2, z, "shelf-normal-east"); }
            o.Pon(5, 1, 3, "barrel").Pon(5, 1, 4, "barrel");
            o.Farol(1, 8);
            return o.Terminar("despensa");
        }

        static Plano Herreria()
        {
            var o = new Obra();
            // Nave de trabajo, de piedra y abierta al sur.
            o.Caja(4, 0, 0, 14, 0, 6, Obra.Zocalo);
            o.Muros(4, 0, 14, 6, 5, new[] { 9 }, new int[0], Obra.Zocalo);
            o.Quita(5, 1, 6, 8, 4, 6); o.Quita(10, 1, 6, 13, 4, 6);
            o.TejadoEO(4, 0, 14, 6, 6, "planks-{m}-ud");
            foreach (int x in new[] { 7, 11 }) o.Caja(x, 2, 0, x, 3, 0, Obra.Vidrio);
            // Torre del molino.
            o.Quita(0, 1, 0, 3, 20, 6);
            o.Caja(0, 0, 0, 4, 0, 4, Obra.Zocalo);
            o.Muros(0, 0, 4, 4, 11, new int[0], new int[0], Obra.Pared, 5);
            o.VigaEO(1, 3, 6, 0); o.VigaEO(1, 3, 6, 4); o.VigaNS(0, 6, 1, 3); o.VigaNS(4, 6, 1, 3);
            o.TejadoTorre(0, 0, 4, 4, 12);
            o.Caja(1, 7, 1, 3, 7, 3, Obra.Tabla);
            o.Quita(1, 7, 3, 1, 7, 3);
            o.Caja(2, 9, 0, 2, 9, 0, Obra.Vidrio); o.Caja(2, 9, 4, 2, 9, 4, Obra.Vidrio);
            // Rotor al oeste, eje hasta el centro y bajada al suelo.
            o.Pon(-2, 8, 2, "windmillrotor-wood-west");
            for (int x = -1; x <= 1; x++) o.Pon(x, 8, 2, "woodenaxle-we");
            o.Pon(2, 8, 2, "angledgears-wd");
            for (int y = 2; y <= 7; y++) o.Pon(2, y, 2, "woodenaxle-ud");
            o.Columna(2, 1, 1, 7);
            o.Pon(2, 1, 2, "angledgears-eu").Pon(3, 1, 2, "woodenaxle-we").Pon(4, 1, 2, "woodenaxle-we");
            // Martillo pilón: palanca, base y yunque a tres bloques.
            o.Pon(5, 1, 2, "woodentoggle-we").Pon(5, 1, 1, "helvehammerbase-south").Pon(5, 1, 4, "anvil-copper");
            for (int y = 1; y <= 7; y++) o.Pon(1, y, 3, "ladder-wood-{m}-south");
            o.Quita(3, 1, 4, 3, 2, 4); o.Pon(3, 1, 4, "door-solid-{m}");
            // Fragua, yunque de mano y guardado.
            o.Pon(9, 1, 1, "forge").Pon(10, 1, 1, "forge").Pon(9, 1, 3, "anvil-copper").Pon(12, 1, 1, "barrel").Pon(13, 1, 1, "chest-south").Pon(13, 1, 3, "chest-west");
            o.Pon(13, 2, 2, "toolrack-east").Pon(13, 2, 4, "toolrack-east").Pon(9, 2, 5, "torchholder-brass-empty-south").Pon(10, 3, 1, "moldrack-normal-north");
            // Horno de fundición, al aire libre.
            o.Caja(16, 0, 2, 18, 0, 4, Obra.Zocalo); o.Pon(17, 1, 3, "bloomerybase-west").Pon(17, 2, 3, "bloomerychimney");
            o.Farol(15, 7);
            return o.Terminar("herreria");
        }

        static Plano Molino()
        {
            var o = new Obra();
            o.Caja(0, 0, 0, 6, 0, 6, Obra.Zocalo);
            o.Muros(0, 0, 6, 6, 12, new[] { 3 }, new[] { 3 }, Obra.Pared, 5);
            // Base de piedra maciza y torre de madera encima.
            o.Caja(0, 1, 0, 0, 5, 6, Obra.Zocalo); o.Caja(6, 1, 0, 6, 5, 6, Obra.Zocalo); o.Caja(0, 1, 0, 6, 5, 0, Obra.Zocalo); o.Caja(0, 1, 6, 6, 5, 6, Obra.Zocalo);
            o.VigaEO(0, 6, 6, 0); o.VigaEO(0, 6, 6, 6); o.VigaNS(0, 6, 1, 5); o.VigaNS(6, 6, 1, 5);
            o.TejadoTorre(0, 0, 6, 6, 13);
            o.Caja(1, 6, 1, 5, 6, 5, Obra.Tabla);
            // Tejadillo sobre la puerta.
            o.Quita(3, 1, 6, 3, 2, 6); o.Pon(3, 1, 6, "door-solid-{m}");
            o.Caja(2, 3, 7, 4, 3, 7, "slantedroofing-{t}-north-free");
            o.Caja(2, 0, 7, 4, 0, 7, Obra.Camino);
            foreach (int z in new[] { 0, 6 }) foreach (int x in new[] { 1, 5 }) o.Caja(x, 8, z, x, 9, z, Obra.Vidrio);
            foreach (int x in new[] { 0, 6 }) o.Pon(x, 3, 2, Obra.Vidrio);
            o.Caja(6, 8, 2, 6, 9, 2, Obra.Vidrio); o.Caja(6, 8, 4, 6, 9, 4, Obra.Vidrio);
            // Rotor, ejes y molino de mano.
            o.Pon(-2, 10, 3, "windmillrotor-wood-west");
            for (int x = -1; x <= 2; x++) o.Pon(x, 10, 3, "woodenaxle-we");
            o.VigaEO(1, 2, 9, 3);
            o.Pon(3, 10, 3, "angledgears-wd");
            for (int y = 2; y <= 9; y++) o.Pon(3, y, 3, "woodenaxle-ud");
            o.Columna(3, 2, 2, 9);
            o.Pon(3, 1, 3, "quern-granite"); o.Pon(3, 1, 2, "crate");
            for (int y = 1; y <= 6; y++) o.Pon(5, y, 5, "ladder-wood-{m}-south");
            o.Pon(1, 1, 1, "storagevessel-red-fired").Pon(2, 1, 1, "storagevessel-red-fired").Pon(5, 1, 1, "chest-south").Pon(1, 1, 3, "chest-east").Pon(1, 1, 5, "hay-normal-ud");
            o.Pon(5, 2, 3, "torchholder-brass-empty-east");
            return o.Terminar("molino");
        }

        static Plano Curtiduria()
        {
            var o = new Obra();
            o.Caja(0, 0, 0, 10, 0, 4, Obra.Zocalo);
            o.Muros(0, 0, 10, 4, 4, new[] { 5 }, new int[0], "planks-{m}-ud");
            o.Quita(1, 1, 4, 4, 3, 4); o.Quita(6, 1, 4, 9, 3, 4);
            o.TejadoEO(0, 0, 10, 4, 5, "planks-{m}-ud");
            o.Caja(3, 2, 0, 3, 3, 0, Obra.Vidrio); o.Caja(7, 2, 0, 7, 3, 0, Obra.Vidrio);
            for (int x = 1; x <= 6; x++) o.Pon(x, 1, 1, "barrel");
            o.Pon(8, 1, 1, "table-normal").Pon(9, 1, 1, "chest-south").Pon(9, 1, 3, "chest-west").Pon(9, 2, 2, "toolrack-east").Pon(5, 2, 3, "torchholder-brass-empty-south");
            // Pila de agua a ras del suelo para llenar los barriles.
            o.Caja(2, 0, 6, 8, 0, 9, Obra.Zocalo); o.Caja(3, 0, 7, 7, 0, 8, Obra.Agua);
            o.Caja(2, 1, 9, 8, 1, 9, "woodenfence");
            return o.Terminar("curtiduria");
        }

        static Plano Granero()
        {
            var o = new Obra();
            o.Caja(0, 0, 0, 10, 0, 10, Obra.Tabla);
            o.Muros(0, 0, 10, 10, 5, new[] { 3, 7 }, new[] { 5 }, "planks-{m}-ud");
            o.TejadoNS(0, 0, 10, 10, 6, "planks-{m}-ud");
            foreach (int z in new[] { 0, 10 }) { o.VigaEO(1, 9, 6, z); o.Columna(5, z, 7, 9); }
            o.Quita(4, 1, 10, 6, 4, 10);
            o.Caja(4, 0, 11, 6, 0, 12, Obra.Camino);
            o.Caja(5, 8, 10, 5, 8, 10, Obra.Vidrio); o.Caja(5, 8, 0, 5, 8, 0, Obra.Vidrio);
            foreach (int z in new[] { 3, 8 }) foreach (int x in new[] { 0, 10 }) o.Caja(x, 2, z, x, 3, z, Obra.Vidrio);
            // Pajar a media altura al fondo.
            o.Caja(1, 5, 1, 9, 5, 4, Obra.Tabla); o.VigaEO(1, 9, 5, 5);
            o.Columna(3, 5, 1, 4); o.Columna(7, 5, 1, 4);
            o.Quita(9, 5, 1, 9, 5, 1);
            for (int y = 1; y <= 5; y++) o.Pon(9, y, 1, "ladder-wood-{m}-north");
            o.Caja(2, 6, 2, 4, 6, 3, "hay-normal-ud"); o.Caja(3, 7, 2, 4, 7, 3, "hay-normal-ud"); o.Pon(6, 6, 3, "hay-normal-ud");
            for (int z = 1; z <= 4; z++) o.Pon(1, 1, z, "chest-east");
            for (int z = 6; z <= 9; z++) { o.Pon(1, 1, z, "storagevessel-red-fired"); o.Pon(9, 1, z, "crate"); }
            o.Pon(9, 2, 6, "crate").Pon(9, 2, 7, "crate").Pon(4, 1, 1, "chest-south").Pon(5, 1, 1, "chest-south").Pon(6, 1, 1, "chest-south");
            o.Pon(3, 3, 6, "torchholder-brass-empty-north").Pon(7, 3, 6, "torchholder-brass-empty-north");
            return o.Terminar("granero");
        }

        static Plano Corral()
        {
            var o = new Obra();
            o.Cercado(0, 0, 14, 12);
            // División: gallinero a la izquierda, ganado a la derecha.
            for (int z = 1; z <= 11; z++) o.Pon(6, 1, z, "roughhewnfence");
            o.Pon(3, 1, 12, "woodenfencegate-{m}-n-closed-left-free"); o.Pon(10, 1, 12, "woodenfencegate-{m}-n-closed-left-free"); o.Pon(6, 1, 8, "woodenfencegate-{m}-w-closed-left-free");
            // Cobertizo común pegado al fondo.
            for (int x = 1; x <= 13; x++) for (int z = 1; z <= 3; z++) o.Pon(x, 0, z, "strawbedding");
            foreach (int x in new[] { 1, 5, 9, 13 }) { o.Columna(x, 1, 1, 3); o.Columna(x, 5, 1, 2); }
            for (int x = 2; x <= 12; x++) if (!o.Hay(x, 1, 1)) o.Caja(x, 1, 1, x, 3, 1, "planks-{m}-ud");
            o.VigaEO(1, 13, 4, 1);
            o.Caja(0, 5, 1, 14, 5, 1, "slantedroofingridge-{t}-we-free");
            o.Caja(0, 4, 0, 14, 4, 0, "slantedroofing-{t}-south-free");
            for (int i = 0; i < 4; i++) o.Caja(0, 4 - i, 2 + i, 14, 4 - i, 2 + i, "slantedroofing-{t}-north-free");
            o.Quita(0, 1, 5, 14, 1, 5); o.Quita(0, 2, 4, 14, 2, 5); o.Quita(0, 3, 3, 14, 3, 3); o.Quita(0, 4, 2, 14, 4, 2);
            o.Caja(0, 4, 2, 14, 4, 2, "slantedroofing-{t}-north-free"); o.Caja(0, 3, 3, 14, 3, 3, "slantedroofing-{t}-north-free");
            foreach (int x in new[] { 1, 5, 9, 13 }) o.Columna(x, 3, 1, 2);
            o.Pon(0, 1, 5, "roughhewnfence").Pon(14, 1, 5, "roughhewnfence").Pon(6, 1, 5, "roughhewnfence");
            foreach (int x in new[] { 2, 3, 4 }) o.Pon(x, 1, 2, "henbox");
            o.Pon(2, 1, 8, "trough-genericwood-small-we").Pon(4, 1, 8, "trough-genericwood-small-we");
            o.Comedero(8, 1, 7); o.Comedero(11, 1, 7); o.Pon(12, 1, 2, "hay-normal-ud");
            return o.Terminar("corral");
        }

        static Plano Cultivos()
        {
            // El agua moja la tierra cercana: ninguna parcela queda a más de dos bloques de un canal.
            var o = new Obra();
            o.Cercado(0, 0, 12, 14);
            for (int z = 1; z <= 13; z++)
            {
                foreach (int x in new[] { 1, 2, 4, 5, 7, 8, 10, 11 }) o.Pon(x, 0, z, z == 7 ? Obra.Camino : Obra.Tierra);
                foreach (int x in new[] { 3, 9 }) o.Pon(x, 0, z, z == 7 ? Obra.Camino : Obra.Agua);
                o.Pon(6, 0, z, Obra.Camino);
            }
            o.Pon(6, 0, 14, Obra.Camino);
            o.Pon(6, 1, 14, "woodenfencegate-{m}-n-closed-left-free");
            foreach (int x in new[] { 5, 7 }) o.Columna(x, 14, 1, 3);
            o.Caja(4, 4, 14, 8, 4, 14, "slantedroofingridge-{t}-we-free");
            foreach (int x in new[] { 0, 12 }) foreach (int z in new[] { 0, 14 }) o.Farol(x, z);
            return o.Terminar("cultivos");
        }

        static Plano Frutales()
        {
            var o = new Obra();
            o.Cercado(0, 0, 18, 16);
            // Árboles separados para que las copas no se estorben.
            foreach (int x in new[] { 3, 9, 15 }) o.Pon(x, 1, 3, "fruittree-cutting");
            foreach (int x in new[] { 3, 15 }) o.Pon(x, 1, 13, "fruittree-cutting");
            // Bayas en hileras con pasillo a los dos lados.
            string[] bayas = { "blackberry", "redcurrant", "blueberry", "raspberry" };
            for (int f = 0; f < 4; f++) for (int x = 2; x <= 7; x++) o.Pon(x, 1, f < 2 ? 6 + f : 7 + f, "fruitingbushcutting-" + bayas[f] + "-free");
            // Colmenas rodeadas de flores.
            for (int x = 11; x <= 16; x++) for (int z = 6; z <= 10; z++)
                {
                    if ((z == 7 || z == 9) && (x == 12 || x == 15)) o.Pon(x, 1, z, "skep-reed-empty-east");
                    else if ((x + z) % 2 == 0) o.Pon(x, 1, z, (x + z) % 4 == 0 ? "flower-cornflower-free" : "flower-wilddaisy-free");
                }
            for (int z = 5; z <= 16; z++) o.Pon(9, 0, z, Obra.Camino);
            o.Pon(9, 1, 16, "woodenfencegate-{m}-n-closed-left-free");
            foreach (int x in new[] { 8, 10 }) o.Columna(x, 16, 1, 3);
            o.Caja(7, 4, 16, 11, 4, 16, "slantedroofingridge-{t}-we-free");
            foreach (int x in new[] { 0, 18 }) o.Farol(x, 16);
            return o.Terminar("frutales");
        }

        static Plano Invernadero()
        {
            // Más de la mitad del techo es de vidrio y todo queda cerrado: el juego suma 5 grados.
            var o = new Obra();
            o.Muros(0, 0, 6, 10, 4, new[] { 3 }, new[] { 5 }, Obra.Vidrio);
            for (int z = 0; z <= 10; z++)
            {
                string t = z % 5 == 0 ? "planks-{m}-ns" : Obra.Vidrio;
                o.Pon(1, 5, z, t).Pon(5, 5, z, t).Pon(2, 6, z, t).Pon(4, 6, z, t).Pon(3, 7, z, "debarkedlog-{m}-ns");
            }
            foreach (int z in new[] { 0, 10 }) { o.Caja(2, 5, z, 4, 5, z, Obra.Vidrio); o.Pon(3, 6, z, Obra.Vidrio); o.Pon(3, 5, z, "debarkedlog-{m}-ud"); }
            o.Quita(3, 1, 10, 3, 2, 10); o.Pon(3, 1, 10, "door-solid-{m}");
            for (int z = 1; z <= 9; z++)
            {
                o.Pon(3, 0, z, Obra.Camino);
                foreach (int x in new[] { 1, 2, 4, 5 }) o.Pon(x, 0, z, (x == 2 || x == 4) && (z == 3 || z == 7) ? Obra.Agua : Obra.Tierra);
            }
            o.Caja(2, 0, 10, 4, 0, 11, Obra.Camino);
            return o.Terminar("invernadero");
        }

        static Plano Patio()
        {
            var o = new Obra();
            for (int x = 0; x <= 12; x++) for (int z = 0; z <= 10; z++)
                    if (Math.Abs(x - 6) <= 1 || Math.Abs(z - 5) <= 1 || (Math.Abs(x - 6) <= 3 && Math.Abs(z - 5) <= 3)) o.Pon(x, 0, z, Obra.Camino);
            // Pozo techado.
            o.Caja(5, 0, 4, 7, 1, 6, Obra.Zocalo);
            o.Pon(6, 0, 5, Obra.Agua).Pon(6, 1, 5, Obra.Agua);
            foreach (int x in new[] { 5, 7 }) { o.Columna(x, 4, 2, 3); o.Columna(x, 6, 2, 3); }
            o.Caja(4, 4, 4, 8, 4, 4, "slantedroofing-{t}-south-free"); o.Caja(4, 4, 6, 8, 4, 6, "slantedroofing-{t}-north-free");
            o.Caja(4, 5, 5, 8, 5, 5, "slantedroofingridge-{t}-we-free");
            o.VigaEO(5, 7, 4, 5);
            foreach (int x in new[] { 1, 11 }) foreach (int z in new[] { 1, 9 })
                {
                    o.Farol(x, z);
                    int dx = x < 6 ? 1 : -1, dz = z < 5 ? 1 : -1;
                    o.Pon(x + dx, 1, z, "flower-cornflower-free").Pon(x, 1, z + dz, "flower-wilddaisy-free").Pon(x - dx, 1, z, "flower-wilddaisy-free").Pon(x, 1, z - dz, "flower-cornflower-free");
                }
            return o.Terminar("patio");
        }
    }
}
