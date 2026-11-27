using System.Collections.Generic;
using System.Linq;

namespace Automatas
{
    internal static class InvariantesDeCiclo
    {
        public static void Mover(List<CambioOptimizacion> codigo)
        {
            while (MoverUnaVez(codigo)) { }
        }

        private static bool MoverUnaVez(List<CambioOptimizacion> codigo)
        {
            var flujo = new FlujoOptimizacion(codigo);
            var alcanzables = flujo.Alcanzables();
            var indices = flujo.Bloques.Select((b, i) => (b, i)).ToDictionary(x => x.b, x => x.i);
            if (!alcanzables.Any(b => b.Salidas.Any(s => indices[s] <= indices[b]))) return false;
            var dominadores = flujo.Bloques.Where(alcanzables.Contains).ToDictionary(b => b, b => b.EsRaiz
                ? new HashSet<BloqueOptimizacion> { b }
                : new HashSet<BloqueOptimizacion>(alcanzables.Where(p => p.Inicio.FuncionContenedora == b.Inicio.FuncionContenedora)));
            bool cambio;
            do
            {
                cambio = false;
                foreach (var b in dominadores.Keys.ToList().Where(b => !b.EsRaiz))
                {
                    var previos = b.Entradas.Where(alcanzables.Contains).ToList();
                    var d = new HashSet<BloqueOptimizacion>(dominadores[previos[0]]);
                    foreach (var p in previos.Skip(1)) d.IntersectWith(dominadores[p]);
                    d.Add(b);
                    if (!d.SetEquals(dominadores[b])) { dominadores[b] = d; cambio = true; }
                }
            } while (cambio);

            var ciclos = new Dictionary<BloqueOptimizacion, HashSet<BloqueOptimizacion>>();
            foreach (var origen in dominadores.Keys)
                foreach (var cabecera in origen.Salidas.Where(dominadores[origen].Contains))
                {
                    if (!ciclos.TryGetValue(cabecera, out var cuerpo))
                        ciclos.Add(cabecera, cuerpo = new HashSet<BloqueOptimizacion> { cabecera });
                    var pendientes = new Stack<BloqueOptimizacion>();
                    pendientes.Push(origen);
                    while (pendientes.Count != 0)
                    {
                        var b = pendientes.Pop();
                        if (cuerpo.Add(b)) foreach (var p in b.Entradas.Where(alcanzables.Contains)) pendientes.Push(p);
                    }
                }

            foreach (var par in ciclos.OrderBy(p => p.Value.Count))
            {
                var cabecera = par.Key;
                var cuerpo = par.Value;
                if (cabecera.EsRaiz || cabecera.Inicio.Operacion != "ETIQUETA") continue;
                var externos = cabecera.Entradas.Where(p => !cuerpo.Contains(p)).ToList();
                if (externos.Count != 1 || !alcanzables.Contains(externos[0])) continue;
                var previo = externos[0];
                bool antesDelSalto = previo.Fin.Operacion == "SALTO";
                if (previo.Salidas.Count != 1 || (!antesDelSalto && (previo.Siguiente != cabecera ||
                    FlujoOptimizacion.EsSalto(previo.Fin)))) continue;

                var marco = flujo.Bloques.Where(b => b.Inicio.FuncionContenedora == cabecera.Inicio.FuncionContenedora)
                    .SelectMany(b => b.Codigo.Select(c => (Bloque: b, Cambio: c, Q: c.Despues))).ToList();
                var definiciones = marco.Where(x => FlujoOptimizacion.Ubicacion(x.Q.Destino) != null)
                    .ToLookup(x => FlujoOptimizacion.Ubicacion(x.Q.Destino));
                var usos = marco.SelectMany(x => new[] { x.Q.Fuente1, x.Q.Fuente2 }.Where(o => o?.EsTemporal == true)
                    .Select(o => (Temporal: o, x.Bloque, x.Cambio))).ToLookup(x => x.Temporal);
                bool hayLlamada = cuerpo.Any(b => b.Fin.Operacion == "LLAMAR");
                var movidos = new HashSet<CambioOptimizacion>();
                var insercion = antesDelSalto ? previo.Codigo.Last() : cabecera.Codigo[0];

                bool Estable(OperandoIntermedio o)
                {
                    var lugar = FlujoOptimizacion.Ubicacion(o);
                    if (lugar == null) return EvaluadorConstanteIntermedio.EsEnteroSeguro(o);
                    var defs = definiciones[lugar];
                    if ((o.Simbolo != null && hayLlamada) || defs.Any(x => cuerpo.Contains(x.Bloque) && !movidos.Contains(x.Cambio)))
                        return false;
                    return defs.Any(x => movidos.Contains(x.Cambio) || (dominadores[previo].Contains(x.Bloque) &&
                        (!antesDelSalto || x.Cambio != insercion)));
                }

                bool progreso;
                do
                {
                    progreso = false;
                    foreach (var x in marco.Where(x => cuerpo.Contains(x.Bloque)))
                    {
                        var q = x.Q;
                        if (movidos.Contains(x.Cambio) || q.Destino?.EsTemporal != true || q.Destino.Tipo != q.TipoResultado ||
                            definiciones[q.Destino].Count() != 1 || !EsTotal(q) || !Estable(q.Fuente1) || !Estable(q.Fuente2)) continue;
                        if (usos[q.Destino].Any(u => !cuerpo.Contains(u.Bloque) || !dominadores[u.Bloque].Contains(x.Bloque) ||
                            (u.Bloque == x.Bloque && x.Bloque.Codigo.IndexOf(u.Cambio) <= x.Bloque.Codigo.IndexOf(x.Cambio)))) continue;
                        codigo.Remove(x.Cambio);
                        codigo.Insert(codigo.IndexOf(insercion), x.Cambio);
                        x.Cambio.Reglas.Add("Ciclo: invariante movido antes de " + cabecera.Inicio.Destino.Texto);
                        movidos.Add(x.Cambio);
                        progreso = true;
                    }
                } while (progreso);
                if (movidos.Count != 0) return true;
            }
            return false;
        }

        private static bool EsTotal(Cuadruplo q)
        {
            var a = q.Fuente1;
            var b = q.Fuente2;
            if (!EvaluadorConstanteIntermedio.EsEnteroSeguro(a) || !EvaluadorConstanteIntermedio.EsEnteroSeguro(b)) return false;
            if (q.TipoResultado == "BOOL") return EvaluadorConstanteIntermedio.EsComparacion(q.Operacion);
            if (q.TipoResultado != "ENT") return false;
            var lugar = FlujoOptimizacion.Ubicacion(a);
            return (q.Operacion == "*" && ((EvaluadorConstanteIntermedio.Entero(a, out int x) && x == 0) ||
                    (EvaluadorConstanteIntermedio.Entero(b, out int y) && y == 0))) ||
                (q.Operacion == "-" && lugar != null && lugar == FlujoOptimizacion.Ubicacion(b)) ||
                (q.Operacion == "/" && EvaluadorConstanteIntermedio.Entero(b, out int divisor) && divisor != 0 && divisor != -1);
        }
    }
}
