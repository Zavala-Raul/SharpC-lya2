using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Automatas
{
    internal sealed class CambioOptimizacion
    {
        public CambioOptimizacion(Cuadruplo antes) { Antes = Despues = antes; }
        public Cuadruplo Antes { get; }
        public Cuadruplo Despues { get; set; }
        public List<string> Reglas { get; } = new List<string>();

        public void Reescribir(string op, OperandoIntermedio destino, OperandoIntermedio a, OperandoIntermedio b, string regla)
        {
            Despues = new Cuadruplo(destino, a, b, op, Despues.TipoResultado,
                Antes.PosicionToken, Antes.Linea, Antes.FuncionContenedora);
            Reglas.Add(regla);
        }

        public void Eliminar(string regla) { Despues = null; Reglas.Add(regla); }
    }

    internal sealed class ResultadoOptimizacion
    {
        public ResultadoOptimizacion(ResultadoCodigoIntermedio original, ResultadoCodigoIntermedio optimizado,
            List<CambioOptimizacion> cambios)
        { Original = original; Optimizado = optimizado; Cambios = cambios.AsReadOnly(); }

        public ResultadoCodigoIntermedio Original { get; }
        public ResultadoCodigoIntermedio Optimizado { get; }
        public IReadOnlyList<CambioOptimizacion> Cambios { get; }
    }

    internal sealed class OptimizadorCodigoIntermedio
    {
        public ResultadoOptimizacion Optimizar(ResultadoCodigoIntermedio original)
        {
            var cambios = new List<CambioOptimizacion>();
            if (original.Errores.Count != 0) return new ResultadoOptimizacion(original, original, cambios);

            var codigo = original.Instrucciones.Select(q => new CambioOptimizacion(q)).ToList();
            var ordenOriginal = codigo.ToList();
            MirillaIntermedia.RedirigirDelegadas(codigo);
            bool cambioDeFlujo;
            do
            {
                var flujo = new FlujoOptimizacion(codigo);
                foreach (var par in flujo.ConstantesDeEntrada())
                {
                    new ValoresLocales(par.Value).Reescribir(par.Key.Codigo);
                }
                cambioDeFlujo = MirillaIntermedia.SimplificarSaltos(codigo);
            } while (cambioDeFlujo);
            new FlujoOptimizacion(codigo).EliminarCopiasMuertas();
            InvariantesDeCiclo.Mover(codigo);
            var salida = codigo.Where(c => c.Despues != null).Select(c => c.Despues).ToList();
            cambios.AddRange(ordenOriginal.Where(c => c.Reglas.Count != 0));
            var optimizado = new ResultadoCodigoIntermedio(salida, new List<(int, string)>(),
                original.Expresiones.ToList());
            return new ResultadoOptimizacion(original, optimizado, cambios);
        }

        internal static bool EsCalculo(string op)
        {
            switch (op)
            {
                case "=": case "!": case "+": case "-": case "*": case "/": case "^":
                case "==": case "<>": case "<": case ">": case "<=": case ">=": case "&&": case "||":
                    return true;
                default: return false;
            }
        }

        private sealed class ValoresLocales
        {
            private int siguiente;
            private readonly Dictionary<object, int> versiones = new Dictionary<object, int>();
            private readonly Dictionary<object, OperandoIntermedio> constantes;
            private readonly HashSet<object> deEntrada;
            private readonly Dictionary<(string, string), int> literales = new Dictionary<(string, string), int>();
            private readonly Dictionary<(string, int, int), (OperandoIntermedio Destino, int Version)> expresiones =
                new Dictionary<(string, int, int), (OperandoIntermedio, int)>();

            public ValoresLocales(Dictionary<object, OperandoIntermedio> entrada)
            {
                constantes = new Dictionary<object, OperandoIntermedio>(entrada);
                deEntrada = new HashSet<object>(entrada.Keys);
            }

            private static object Ubicacion(OperandoIntermedio o) => FlujoOptimizacion.Ubicacion(o);

            private int Version(OperandoIntermedio o)
            {
                if (o == null) return 0;
                var ubicacion = Ubicacion(o);
                if (ubicacion != null)
                {
                    if (!versiones.TryGetValue(ubicacion, out int v)) versiones.Add(ubicacion, v = ++siguiente);
                    return v;
                }
                var clave = (o.Tipo, o.Texto);
                if (!literales.TryGetValue(clave, out int literal)) literales.Add(clave, literal = ++siguiente);
                return literal;
            }

            private OperandoIntermedio Propagar(OperandoIntermedio o, bool variables)
            {
                var clave = Ubicacion(o);
                return clave != null && (variables || o.EsTemporal) && constantes.TryGetValue(clave, out var literal)
                    ? literal : o;
            }

            public void Reescribir(List<CambioOptimizacion> bloque)
            {
                foreach (var cambio in bloque)
                {
                    var q = cambio.Despues;
                    bool calculo = EsCalculo(q.Operacion);
                    bool usaValores = calculo || q.Operacion == "SALTO_FALSO" || q.Operacion == "RETORNO" ||
                        q.Operacion == "ARGUMENTO" || q.Operacion == "IMP" || q.Operacion == "FONCOL" ||
                        q.Operacion == "TXTCOL" || q.Operacion == "SLTLN" || q.Operacion == "POS" || q.Operacion == "IMPREP";
                    bool propagarVariables = calculo || q.Operacion == "SALTO_FALSO";
                    var a = usaValores ? Propagar(q.Fuente1, propagarVariables) : q.Fuente1;
                    var b = usaValores ? Propagar(q.Fuente2, propagarVariables) : q.Fuente2;
                    string op = q.Operacion;
                    if (a != q.Fuente1 || b != q.Fuente2)
                        cambio.Reglas.Add((a != q.Fuente1 && deEntrada.Contains(Ubicacion(q.Fuente1))) ||
                            (b != q.Fuente2 && deEntrada.Contains(Ubicacion(q.Fuente2)))
                            ? "Flujo global: propagación de constantes" : "Propagación de constantes");

                    (string, int, int)? expresion = null;
                    if (calculo && op != "=" && EvaluadorConstanteIntermedio.Plegar(q.TipoResultado, op, a, b, out var valor))
                    {
                        op = "="; a = valor; b = null;
                        cambio.Reglas.Add("Plegado de constantes");
                    }
                    else if (calculo && EvaluadorConstanteIntermedio.Identidad(q.TipoResultado, op, a, b, out valor))
                    {
                        op = "="; a = valor; b = null;
                        cambio.Reglas.Add("Identidad entera");
                    }
                    else if (q.Destino?.Tipo == q.TipoResultado && Ubicacion(q.Destino) != null &&
                        EvaluadorConstanteIntermedio.EsEnteroSeguro(a) && EvaluadorConstanteIntermedio.EsEnteroSeguro(b) &&
                        ((q.TipoResultado == "ENT" && (op == "+" || op == "-" || op == "*")) ||
                         (q.TipoResultado == "BOOL" && EvaluadorConstanteIntermedio.EsComparacion(op))))
                    {
                        // Versiones leídas antes de escribir, incluso para t1 = t1 + ...
                        expresion = (op, Version(a), Version(b));
                        if (expresiones.TryGetValue(expresion.Value, out var previa) && Version(previa.Destino) == previa.Version)
                        {
                            op = "="; a = previa.Destino; b = null;
                            cambio.Reglas.Add("Subexpresión común local");
                        }
                    }

                    if (op != q.Operacion || a != q.Fuente1 || b != q.Fuente2)
                        cambio.Despues = new Cuadruplo(q.Destino, a, b, op, q.TipoResultado,
                            q.PosicionToken, q.Linea, q.FuncionContenedora);

                    if (!calculo && q.Operacion != "PARAMETRO") continue;
                    var destino = Ubicacion(q.Destino);
                    if (destino == null) continue;
                    versiones[destino] = ++siguiente;
                    constantes.Remove(destino);
                    deEntrada.Remove(destino);
                    if (op == "=" && a.Tipo == q.TipoResultado && q.TipoResultado == q.Destino.Tipo &&
                        EvaluadorConstanteIntermedio.EsConstante(a)) constantes[destino] = a;
                    if (expresion.HasValue) expresiones[expresion.Value] = (q.Destino, siguiente);
                }
            }
        }
    }

    internal static class EvaluadorConstanteIntermedio
    {
        internal static bool Entero(OperandoIntermedio o, out int valor)
        {
            valor = 0;
            return o?.Tipo == "ENT" && o.Simbolo == null && !o.EsTemporal &&
                int.TryParse(o.Texto, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out valor);
        }

        internal static bool Booleano(OperandoIntermedio o, out bool valor)
        {
            valor = o?.Texto == "VDD";
            return o?.Tipo == "BOOL" && o.Simbolo == null && !o.EsTemporal && (valor || o.Texto == "FALS");
        }

        public static bool EsConstante(OperandoIntermedio o) => Entero(o, out _) || Booleano(o, out _);
        public static bool EsEnteroSeguro(OperandoIntermedio o) =>
            o?.Tipo == "ENT" && (o.EsTemporal || o.Simbolo != null || Entero(o, out _));
        private static OperandoIntermedio Bool(bool b) => OperandoIntermedio.Literal(b ? "VDD" : "FALS", "BOOL");

        public static bool EsComparacion(string op) => op == "==" || op == "<>" || op == "<" ||
            op == "<=" || op == ">" || op == ">=";

        public static bool Plegar(string tipo, string op, OperandoIntermedio a, OperandoIntermedio b,
            out OperandoIntermedio valor)
        {
            valor = null;
            if (tipo == "BOOL" && Booleano(a, out bool p))
            {
                if (op == "!" && b == null) valor = Bool(!p);
                else if (Booleano(b, out bool q))
                    switch (op)
                    {
                        case "&&": valor = Bool(p & q); break;
                        case "||": valor = Bool(p | q); break;
                        case "==": valor = Bool(p == q); break;
                        case "<>": valor = Bool(p != q); break;
                    }
                return valor != null;
            }
            if (!Entero(a, out int x) || !Entero(b, out int y)) return false;
            if (tipo == "BOOL")
            {
                switch (op)
                {
                    case "==": valor = Bool(x == y); break;
                    case "<>": valor = Bool(x != y); break;
                    case "<": valor = Bool(x < y); break;
                    case "<=": valor = Bool(x <= y); break;
                    case ">": valor = Bool(x > y); break;
                    case ">=": valor = Bool(x >= y); break;
                }
                return valor != null;
            }
            if (tipo != "ENT") return false;
            try
            {
                int n;
                checked
                {
                    switch (op)
                    {
                        case "+": n = x + y; break;
                        case "-": n = x - y; break;
                        case "*": n = x * y; break;
                        case "/" when y != 0: n = x / y; break;
                        default: return false;
                    }
                }
                valor = OperandoIntermedio.Literal(n.ToString(CultureInfo.InvariantCulture), "ENT");
                return true;
            }
            catch (OverflowException) { return false; }
        }

        public static bool Identidad(string tipo, string op, OperandoIntermedio a, OperandoIntermedio b,
            out OperandoIntermedio valor)
        {
            valor = null;
            if (tipo != "ENT" || a?.Tipo != "ENT" || b?.Tipo != "ENT") return false;
            if (Entero(b, out int y) && ((y == 0 && (op == "+" || op == "-")) ||
                (y == 1 && (op == "*" || op == "/")))) valor = a;
            else if (Entero(a, out int x) && ((x == 0 && op == "+") || (x == 1 && op == "*"))) valor = b;
            return EsEnteroSeguro(valor);
        }
    }
}
