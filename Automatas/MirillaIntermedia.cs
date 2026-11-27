using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Automatas
{
    internal static class MirillaIntermedia
    {
        public static void RedirigirDelegadas(List<CambioOptimizacion> codigo)
        {
            var funciones = codigo.Select((c, i) => (c.Despues, i)).Where(x => x.Despues.Operacion == "FUNCION")
                .ToDictionary(x => x.Despues.Destino.Simbolo, x => x.i);
            List<Cuadruplo> Parametros(int inicio) => codigo.Skip(inicio + 1).Select(c => c.Despues)
                .TakeWhile(q => q.Operacion == "PARAMETRO" && q.FuncionContenedora == codigo[inicio].Despues.Destino.Simbolo).ToList();

            var delegadas = new Dictionary<Simbolo, (OperandoIntermedio Destino, int Fin)>();
            foreach (var par in funciones)
            {
                int i = par.Value;
                var parametros = Parametros(i);
                var cuerpo = codigo.Skip(i + parametros.Count + 1).Select(c => c.Despues)
                    .TakeWhile(q => q.FuncionContenedora == par.Key && q.Operacion != "FIN_FUNCION").ToList();
                int fin = i + parametros.Count + 1 + cuerpo.Count;
                if (fin >= codigo.Count || codigo[fin].Despues.Operacion != "FIN_FUNCION" ||
                    codigo[fin].Despues.Destino.Simbolo != par.Key) continue;

                int n = parametros.Count;
                if (cuerpo.Count < 2 * n + 2 || cuerpo.Count > 2 * n + (par.Key.Tipo == "VAC" ? 3 : 2)) continue;
                var llamada = cuerpo[2 * n];
                if (llamada.Operacion != "LLAMAR" || !funciones.TryGetValue(llamada.Fuente1.Simbolo, out int otro) ||
                    codigo[i].Despues.Fuente1?.Simbolo != codigo[otro].Despues.Fuente1?.Simbolo ||
                    par.Key.Tipo != llamada.TipoResultado || llamada.Fuente2.Texto != Numero(n)) continue;
                var otros = Parametros(otro);
                if (otros.Count != n) continue;
                bool exacta = true;
                for (int p = 0; p < n; p++)
                {
                    var copia = cuerpo[p];
                    var arg = cuerpo[n + p];
                    var parametro = parametros[p].Destino;
                    if (copia.Operacion != "=" || copia.Destino?.EsTemporal != true || copia.Fuente1.Simbolo != parametro.Simbolo ||
                        copia.TipoResultado != parametro.Tipo || copia.Destino.Tipo != parametro.Tipo ||
                        arg.Operacion != "ARGUMENTO" || arg.Fuente1 != copia.Destino || arg.Destino.Texto != Numero(p) ||
                        otros[p].Destino.Tipo != parametro.Tipo) { exacta = false; break; }
                }
                if (!exacta || cuerpo.Skip(2 * n + 1).Any(q => q.Operacion != "RETORNO" || q.Fuente1 != llamada.Destino) ||
                    (par.Key.Tipo != "VAC" && llamada.Destino?.EsTemporal != true)) continue;
                delegadas.Add(par.Key, (llamada.Fuente1, fin));
            }

            var directos = new Dictionary<Simbolo, OperandoIntermedio>();
            foreach (var origen in delegadas.Keys)
            {
                var vistos = new HashSet<Simbolo> { origen };
                var destino = delegadas[origen].Destino;
                while (delegadas.TryGetValue(destino.Simbolo, out var siguiente) && vistos.Add(destino.Simbolo))
                    destino = siguiente.Destino;
                if (!delegadas.ContainsKey(destino.Simbolo)) directos.Add(origen, destino);
            }
            foreach (var c in codigo)
            {
                var q = c.Despues;
                if (q.Operacion == "LLAMAR" && (q.FuncionContenedora == null || !directos.ContainsKey(q.FuncionContenedora)) &&
                    directos.TryGetValue(q.Fuente1.Simbolo, out var destino))
                    c.Reescribir(q.Operacion, q.Destino, destino, q.Fuente2, "Mirilla: llamada directa sin intermediaria");
            }
            // No hay valores de tipo función: toda referencia ejecutable al cuerpo es LLAMAR.
            foreach (var origen in directos.Keys)
                for (int i = funciones[origen]; i <= delegadas[origen].Fin; i++)
                    codigo[i].Eliminar("Mirilla: función delegada sin llamadas");
        }

        private static string Numero(int n) => n.ToString(CultureInfo.InvariantCulture);

        public static bool SimplificarSaltos(List<CambioOptimizacion> codigo)
        {
            bool cambio = false;
            var activos = codigo.Where(c => c.Despues != null).ToList();
            foreach (var c in activos)
            {
                var q = c.Despues;
                if (q.Operacion != "SALTO_FALSO" || !EvaluadorConstanteIntermedio.Booleano(q.Fuente1, out bool valor)) continue;
                if (valor) c.Eliminar("Mirilla: condición siempre verdadera");
                else c.Reescribir("SALTO", q.Destino, null, null, "Mirilla: condición siempre falsa");
                cambio = true;
            }
            var flujo = new FlujoOptimizacion(codigo);
            var alcanzables = flujo.Alcanzables();
            foreach (var b in flujo.Bloques.Where(b => !alcanzables.Contains(b)))
                foreach (var c in b.Codigo.Where(c => c.Despues.Operacion != "ETIQUETA" && c.Despues.Operacion != "FIN_FUNCION"))
                { c.Eliminar("Flujo global: código inalcanzable"); cambio = true; }
            activos = codigo.Where(c => c.Despues != null).ToList();
            for (int i = 0; i + 1 < activos.Count; i++)
            {
                var q = activos[i].Despues;
                var sig = activos[i + 1].Despues;
                if (q.Operacion == "SALTO" && sig.Operacion == "ETIQUETA" &&
                    q.FuncionContenedora == sig.FuncionContenedora && q.Destino.Texto == sig.Destino.Texto)
                { activos[i].Eliminar("Mirilla: salto a la etiqueta siguiente"); cambio = true; }
            }
            return cambio;
        }
    }
}
