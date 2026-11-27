using System.Collections.Generic;
using System.Linq;

namespace Automatas
{
    internal sealed class BloqueOptimizacion
    {
        public List<CambioOptimizacion> Codigo { get; } = new List<CambioOptimizacion>();
        public HashSet<BloqueOptimizacion> Entradas { get; } = new HashSet<BloqueOptimizacion>();
        public HashSet<BloqueOptimizacion> Salidas { get; } = new HashSet<BloqueOptimizacion>();
        public Cuadruplo Inicio => Codigo[0].Despues;
        public Cuadruplo Fin => Codigo[Codigo.Count - 1].Despues;
        public BloqueOptimizacion Siguiente { get; set; }
        public bool EsRaiz { get; set; }
    }

    internal sealed class FlujoOptimizacion
    {
        public List<BloqueOptimizacion> Bloques { get; } = new List<BloqueOptimizacion>();

        public FlujoOptimizacion(IEnumerable<CambioOptimizacion> codigo)
        {
            BloqueOptimizacion bloque = null;
            var etiquetas = new Dictionary<(Simbolo, string), BloqueOptimizacion>();
            bool inicioIni = true;
            foreach (var entrada in codigo)
            {
                var q = entrada.Despues;
                if (q == null) continue;
                if (bloque == null || bloque.Fin.FuncionContenedora != q.FuncionContenedora ||
                    q.Operacion == "ETIQUETA" || q.Operacion == "FUNCION")
                {
                    bloque = new BloqueOptimizacion { EsRaiz = q.Operacion == "FUNCION" ||
                        (inicioIni && q.FuncionContenedora == null) };
                    if (Bloques.Count > 0) Bloques[Bloques.Count - 1].Siguiente = bloque;
                    Bloques.Add(bloque);
                }
                if (q.FuncionContenedora == null) inicioIni = false;
                bloque.Codigo.Add(entrada);
                if (q.Operacion == "ETIQUETA") etiquetas.Add((q.FuncionContenedora, q.Destino.Texto), bloque);
                if (!OptimizadorCodigoIntermedio.EsCalculo(q.Operacion) && q.Operacion != "ETIQUETA" &&
                    q.Operacion != "ARGUMENTO" && q.Operacion != "PARAMETRO") bloque = null;
            }
            foreach (var b in Bloques)
            {
                var q = b.Fin;
                if (EsSalto(q) && etiquetas.TryGetValue((q.FuncionContenedora, q.Destino.Texto), out var destino))
                    Enlazar(b, destino);
                if (q.Operacion != "SALTO" && q.Operacion != "RETORNO" && q.Operacion != "FIN_FUNCION" &&
                    b.Siguiente != null && b.Siguiente.Inicio.FuncionContenedora == q.FuncionContenedora &&
                    b.Siguiente.Inicio.Operacion != "FUNCION") Enlazar(b, b.Siguiente);
            }
        }

        private static void Enlazar(BloqueOptimizacion a, BloqueOptimizacion b)
        { a.Salidas.Add(b); b.Entradas.Add(a); }

        public static bool EsSalto(Cuadruplo q) => q.Operacion == "SALTO" || q.Operacion == "SALTO_FALSO";
        public static object Ubicacion(OperandoIntermedio o) => (object)o?.Simbolo ??
            (o?.EsTemporal == true ? o : null);

        public HashSet<BloqueOptimizacion> Alcanzables()
        {
            var visitados = new HashSet<BloqueOptimizacion>();
            var cola = new Queue<BloqueOptimizacion>(Bloques.Where(b => b.EsRaiz));
            while (cola.Count != 0)
            {
                var b = cola.Dequeue();
                if (visitados.Add(b)) foreach (var s in b.Salidas) cola.Enqueue(s);
            }
            return visitados;
        }

        public Dictionary<BloqueOptimizacion, Dictionary<object, OperandoIntermedio>> ConstantesDeEntrada()
        {
            var entradas = new Dictionary<BloqueOptimizacion, Dictionary<object, OperandoIntermedio>>();
            var salidas = new Dictionary<BloqueOptimizacion, Dictionary<object, OperandoIntermedio>>();
            var pendientes = new Queue<BloqueOptimizacion>(Bloques.Where(b => b.EsRaiz));
            var enCola = new HashSet<BloqueOptimizacion>(pendientes);
            while (pendientes.Count != 0)
            {
                var b = pendientes.Dequeue(); enCola.Remove(b);
                var entrada = new Dictionary<object, OperandoIntermedio>();
                if (!b.EsRaiz)
                {
                    var previas = b.Entradas.Where(salidas.ContainsKey).Select(p => salidas[p]).ToList();
                    foreach (var par in previas[0])
                        if (previas.All(p => p.TryGetValue(par.Key, out var o) && Igual(o, par.Value)))
                            entrada.Add(par.Key, par.Value);
                }
                entradas[b] = entrada;
                var estado = new Dictionary<object, OperandoIntermedio>(entrada);
                foreach (var cambio in b.Codigo) Transferir(cambio.Despues, estado);
                if (salidas.TryGetValue(b, out var anterior) && anterior.Count == estado.Count &&
                    estado.All(p => anterior.TryGetValue(p.Key, out var o) && Igual(p.Value, o))) continue;
                salidas[b] = estado;
                foreach (var s in b.Salidas) if (enCola.Add(s)) pendientes.Enqueue(s);
            }
            return entradas;
        }

        private static bool Igual(OperandoIntermedio a, OperandoIntermedio b) => a.Tipo == b.Tipo && a.Texto == b.Texto;

        private static void Transferir(Cuadruplo q, Dictionary<object, OperandoIntermedio> estado)
        {
            OperandoIntermedio Valor(OperandoIntermedio o)
            {
                var clave = Ubicacion(o);
                return clave != null && estado.TryGetValue(clave, out var v) ? v : o;
            }
            // Las llamadas pueden modificar variables visibles, pero no los temporales de este marco.
            if (q.Operacion == "LLAMAR")
                foreach (var clave in estado.Keys.OfType<Simbolo>().ToList()) estado.Remove(clave);
            var destino = Ubicacion(q.Destino);
            if (destino == null) return;
            var a = Valor(q.Fuente1);
            var b = Valor(q.Fuente2);
            OperandoIntermedio constante = q.Operacion == "=" ? a : null;
            if (OptimizadorCodigoIntermedio.EsCalculo(q.Operacion) && q.Operacion != "=")
                EvaluadorConstanteIntermedio.Plegar(q.TipoResultado, q.Operacion, a, b, out constante);
            estado.Remove(destino);
            if (constante?.Tipo == q.TipoResultado && q.Destino.Tipo == q.TipoResultado &&
                EvaluadorConstanteIntermedio.EsConstante(constante)) estado[destino] = constante;
        }

        public void EliminarCopiasMuertas()
        {
            var entradas = Bloques.ToDictionary(b => b, b => new HashSet<OperandoIntermedio>());
            HashSet<OperandoIntermedio> VivosSalida(BloqueOptimizacion b) =>
                new HashSet<OperandoIntermedio>(b.Salidas.SelectMany(s => entradas[s]));
            var cola = new Queue<BloqueOptimizacion>(Bloques.AsEnumerable().Reverse());
            var enCola = new HashSet<BloqueOptimizacion>(cola);
            while (cola.Count != 0)
            {
                var b = cola.Dequeue(); enCola.Remove(b);
                var vivos = VivosSalida(b);
                RecorrerInverso(b, vivos, false);
                if (entradas[b].SetEquals(vivos)) continue;
                entradas[b] = vivos;
                foreach (var p in b.Entradas) if (enCola.Add(p)) cola.Enqueue(p);
            }
            foreach (var b in Bloques) RecorrerInverso(b, VivosSalida(b), true);
        }

        private static void RecorrerInverso(BloqueOptimizacion b, HashSet<OperandoIntermedio> vivos, bool aplicar)
        {
            for (int i = b.Codigo.Count - 1; i >= 0; i--)
            {
                var cambio = b.Codigo[i];
                var q = cambio.Despues;
                if (q.Destino?.EsTemporal == true && !vivos.Remove(q.Destino) && q.Operacion == "=" &&
                    q.Fuente1.Tipo == q.TipoResultado && q.Destino.Tipo == q.TipoResultado &&
                    (Ubicacion(q.Fuente1) != null || EvaluadorConstanteIntermedio.EsConstante(q.Fuente1)))
                {
                    if (aplicar) { cambio.Despues = null; cambio.Reglas.Add("Copia temporal sin uso"); }
                    continue;
                }
                if (q.Fuente1?.EsTemporal == true) vivos.Add(q.Fuente1);
                if (q.Fuente2?.EsTemporal == true) vivos.Add(q.Fuente2);
            }
        }
    }
}
